using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Core.Generation;

/// <summary>The requests for one Generator on a <see cref="GenerationScheduler"/>, merged by Recipe key.</summary>
/// <remarks>
/// <para>
/// Each <see cref="Request"/> adds one requester to its Recipe's run; each <see cref="Withdraw"/> takes one away, and
/// the last one cancels the run. Requesters of one Recipe share its run and its one <see cref="IGenerationSink{TRecipe,TOutput}.Integrate"/>,
/// at the highest priority any of them asked for, until <see cref="SetPriority"/> sets it outright. Once integrated,
/// the Recipe is no longer requested: asking again runs it again, or reads the Asset Cache.
/// </para>
/// <para>
/// A Generator that throws is logged once and never integrated, and <see cref="Request"/> refuses its Recipe until
/// <see cref="Withdraw"/> forgets the failure, so a broken Recipe costs one run, not one per Frame. Every member
/// belongs to the scheduler's owner thread.
/// </para>
/// </remarks>
/// <typeparam name="TRecipe">The Generator's Recipe.</typeparam>
/// <typeparam name="TOutput">The Generator's output.</typeparam>
public sealed class GeneratorRequests<TRecipe, TOutput> : GenerationJob.IRequests
    where TRecipe : IRecipe
{
    private readonly GenerationScheduler _scheduler;
    private readonly IGenerationSink<TRecipe, TOutput> _sink;
    private readonly IOutputCodec<TOutput>? _codec;
    private readonly bool _inline;
    private readonly Dictionary<UInt128, Job> _requested = [];
    private readonly HashSet<UInt128> _failed = [];
    private readonly List<Job> _free = [];
    private readonly List<Job> _ending = [];

    internal GeneratorRequests(
        GenerationScheduler scheduler, Generator<TRecipe, TOutput> generator, IGenerationSink<TRecipe, TOutput> sink, IOutputCodec<TOutput>? codec, bool inline)
    {
        _scheduler = scheduler;
        Generator = generator;
        _sink = sink;
        _codec = codec;
        _inline = inline;
    }

    /// <summary>The Generator these requests run.</summary>
    public Generator<TRecipe, TOutput> Generator { get; }

    /// <summary>Recipes requested and not yet integrated or withdrawn.</summary>
    public int Requested => _requested.Count;

    /// <summary>Whether the Recipe with <paramref name="key"/> is requested and not yet integrated or withdrawn.</summary>
    public bool IsRequested(UInt128 key) => _requested.ContainsKey(key);

    /// <summary>Whether the Generator threw for the Recipe with <paramref name="key"/>: <see cref="Request"/> refuses it
    /// until <see cref="Withdraw"/>.</summary>
    public bool HasFailed(UInt128 key) => _failed.Contains(key);

    /// <summary>Asks for a Recipe's output, or joins the run already asked for, raising its priority if this one is higher.</summary>
    /// <param name="recipe">The Recipe.</param>
    /// <param name="priority">Higher runs sooner, such as the projected size: the content's size over its distance.</param>
    /// <param name="key">The Recipe's key (<see cref="Generator{TRecipe,TOutput}.Key"/>), for <see cref="Withdraw"/>,
    /// <see cref="SetPriority"/> and the sink.</param>
    /// <returns>False when the Generator failed for this Recipe; nothing was requested.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The priority is not a finite number.</exception>
    /// <exception cref="ObjectDisposedException">The scheduler is disposed.</exception>
    [HotPath]
    public bool Request(in TRecipe recipe, float priority, out UInt128 key)
    {
        _scheduler.ThrowIfDisposed();
        ThrowIfNotFinite(priority);
        key = Generator.Key(recipe);
        if (_requested.TryGetValue(key, out var job))
        {
            job.Requesters++;
            if (priority > job.Priority)
            {
                Move(job, priority);
            }

            return true;
        }

        if (_failed.Contains(key))
        {
            return false;
        }

        Reclaim();
        job = Rent();
        job.Start(key, recipe, priority);
        _requested.Add(key, job);
        if (_inline)
        {
            job.RunInline(_scheduler.OwnerScratch);
            _scheduler.AddInline(job);
        }
        else
        {
            job.Request = _scheduler.Threads.Enqueue(job, priority, bytes: 0);
        }

        return true;
    }

    /// <summary>Sets a requested Recipe's priority, raising or lowering it, for every requester.</summary>
    /// <returns>False when the Recipe is not requested.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The priority is not a finite number.</exception>
    [HotPath]
    public bool SetPriority(UInt128 key, float priority)
    {
        ThrowIfNotFinite(priority);
        if (!_requested.TryGetValue(key, out var job))
        {
            return false;
        }

        Move(job, priority);
        return true;
    }

    /// <summary>Takes one requester away from a Recipe; the last one cancels its run, so it is never integrated or
    /// cached. For a failed Recipe, forgets the failure.</summary>
    /// <returns>False when the Recipe was neither requested nor failed, or was already integrated.</returns>
    [HotPath]
    public bool Withdraw(UInt128 key)
    {
        if (!_requested.TryGetValue(key, out var job))
        {
            return _failed.Remove(key);
        }

        if (--job.Requesters > 0)
        {
            return true;
        }

        _requested.Remove(key);
        Cancel(job);
        return true;
    }

    void GenerationJob.IRequests.WithdrawAll()
    {
        foreach (var job in _requested.Values)
        {
            Cancel(job);
        }

        _requested.Clear();
    }

    private static void ThrowIfNotFinite(float priority)
    {
        if (!float.IsFinite(priority))
        {
            throw new ArgumentOutOfRangeException(nameof(priority), priority, "A priority must be a finite number: higher runs sooner.");
        }
    }

    private void Move(Job job, float priority)
    {
        job.Priority = priority;
        if (!_inline)
        {
            _scheduler.Threads.SetPriority(job.Request, priority);
        }
    }

    private void Cancel(Job job)
    {
        if (_inline)
        {
            _scheduler.RemoveInline(job);
            Return(job);
            return;
        }

        // Queued or finished, it ends now; running, it ends at its next stage edge or ThrowIfCancelled.
        _scheduler.Threads.Cancel(job.Request);
        if (job.HasEnded)
        {
            Return(job);
            return;
        }

        job.CancelRun();
        _ending.Add(job);
    }

    private Job Rent()
    {
        if (_free.Count == 0)
        {
            return new Job(this);
        }

        var job = _free[^1];
        _free.RemoveAt(_free.Count - 1);
        return job;
    }

    private void Return(Job job)
    {
        job.Clear();
        _free.Add(job);
    }

    /// <summary>Takes back cancelled runs that have ended.</summary>
    private void Reclaim()
    {
        for (var i = _ending.Count - 1; i >= 0; i--)
        {
            var job = _ending[i];
            if (job.HasEnded)
            {
                _ending[i] = _ending[^1];
                _ending.RemoveAt(_ending.Count - 1);
                Return(job);
            }
        }
    }

    /// <summary>One Recipe's run: owner-thread fields until enqueued, then the worker's until it finishes or ends.</summary>
    [SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "A CancellationTokenSource with no timer or registration holds nothing to release, and a Generation thread may still read it.")]
    private sealed class Job(GeneratorRequests<TRecipe, TOutput> owner) : GenerationJob
    {
        private CancellationTokenSource _cancellation = new();
        private ArrayBufferWriter<byte>? _bytes;
        private byte[]? _cached;
        private int _ended;

        public UInt128 Key { get; private set; }

        public TRecipe Recipe { get; private set; } = default!;

        public float Priority { get; set; }

        public int Requesters { get; set; }

        public StreamingRequest Request { get; set; }

        public TOutput? Output { get; private set; }

        /// <summary>What the Generator or codec threw, if it did: the Recipe is not integrated.</summary>
        public Exception? Failure { get; private set; }

        /// <summary>A cancelled run has ended, and no thread touches the job any more.</summary>
        public bool HasEnded => Volatile.Read(ref _ended) != 0;

        private AssetCache? Cache => owner._codec is null ? null : owner._scheduler.Cache;

        public void Start(UInt128 key, in TRecipe recipe, float priority)
        {
            // Rare: a cancel raced the run's end and hit the source after it was reset.
            if (_cancellation.IsCancellationRequested)
            {
                _cancellation = new CancellationTokenSource();
            }

            Key = key;
            Recipe = recipe;
            Priority = priority;
            Requesters = 1;
            Volatile.Write(ref _ended, 0);
        }

        public void CancelRun() => Volatile.Read(ref _cancellation).Cancel();

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failing Generator is logged at Integration, as on the Generation threads.")]
        public void RunInline(GenScratch scratch)
        {
            try
            {
                scratch.Reset();
                Output = owner.Generator.Generate(Recipe, new GenContext(scratch));
            }
            catch (Exception exception)
            {
                Failure = exception;
            }
        }

        // Stage 1 on a Generation thread: the Asset Cache, so a hit skips the Generator.
        public override void Read()
        {
            _cached = Cache is { IsEnabled: true } cache && cache.TryRead(GenerationScheduler.CacheKey(owner.Generator, Key), out var bytes)
                ? bytes
                : null;
        }

        // Stage 2: decode a hit, or generate and store the output. Exceptions stay here: one that escapes ends the process.
        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "An exception escaping a Generation thread ends the process; the owner logs it instead.")]
        public override void Decode()
        {
            try
            {
                if (_cached is not null && TryDecodeCached())
                {
                    return;
                }

                var scratch = owner._scheduler.RentScratch();
                try
                {
                    scratch.Reset();
                    Output = owner.Generator.Generate(Recipe, new GenContext(scratch, _cancellation.Token));
                }
                finally
                {
                    owner._scheduler.ReturnScratch(scratch);
                }

                // Only finished output of a run nobody withdrew; the cache's rename means no reader sees half of it.
                if (Cache is { IsEnabled: true } cache && !_cancellation.IsCancellationRequested)
                {
                    _bytes ??= new ArrayBufferWriter<byte>();
                    _bytes.ResetWrittenCount();
                    owner._codec!.Write(Output, _bytes);
                    cache.Write(GenerationScheduler.CacheKey(owner.Generator, Key), _bytes.WrittenSpan);
                }
            }
            catch (Exception exception)
            {
                Output = default;
                Failure = exception;
            }
        }

        public override void Cancelled()
        {
            _cached = null;
            Output = default;
            Failure = null;

            // A source cancelled while it ran can't be reset: replace it here, off the owner thread.
            if (!_cancellation.TryReset())
            {
                Volatile.Write(ref _cancellation, new CancellationTokenSource());
            }

            Volatile.Write(ref _ended, 1);
        }

        public override bool Deliver()
        {
            owner._requested.Remove(Key);
            if (Failure is null)
            {
                owner._sink.Integrate(Key, Recipe, Output!);
                return true;
            }

            // Off the hot path: a failure allocates its log entry and its place in the failed set.
            owner._failed.Add(Key);
            GenerationScheduler.LogFailed(
                owner._scheduler.Logger, Failure, owner.Generator.Id, Key.ToString("x32", CultureInfo.InvariantCulture));
            return false;
        }

        public override void Recycle() => owner.Return(this);

        public void Clear()
        {
            Recipe = default!;
            Output = default;
            Failure = null;
            _cached = null;
        }

        // An entry that no longer decodes is regenerated rather than failed: the cache is disposable.
        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Any codec failure means regenerate.")]
        private bool TryDecodeCached()
        {
            try
            {
                Output = owner._codec!.Read(_cached);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                _cached = null;
            }
        }
    }
}
