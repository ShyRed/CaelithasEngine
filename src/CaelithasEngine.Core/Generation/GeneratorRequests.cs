using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Core.Generation;

/// <summary>One requester's hold on a Recipe's run: a small value, safe to keep after the run ends.</summary>
/// <remarks>Each <see cref="GeneratorRequests{TRecipe,TOutput}.Request"/> gives its own, so withdrawing it twice, or
/// after its run was integrated, touches nobody else's request.</remarks>
/// <param name="Key">The Recipe's key (<see cref="Generator{TRecipe,TOutput}.Key"/>), as the sink receives it.</param>
/// <param name="Slot">The requester's slot.</param>
/// <param name="Generation">Tells this requester from later ones in the same slot.</param>
public readonly record struct GenerationRequest(UInt128 Key, int Slot, int Generation);

/// <summary>One requester's hold on a Ladder's rungs (<see cref="GeneratorRequests{TRecipe,TOutput}.RequestLadder"/>):
/// a small value, safe to keep after its last rung ends.</summary>
/// <param name="Slot">The Ladder's slot.</param>
/// <param name="Generation">Tells this Ladder from later ones in the same slot.</param>
public readonly record struct LadderRequest(int Slot, int Generation);

/// <summary>The requests for one Generator on a <see cref="GenerationScheduler"/>, merged by Recipe key.</summary>
/// <remarks>
/// <para>
/// Each <see cref="Request"/> adds a requester to its Recipe's run and gives it a <see cref="GenerationRequest"/>;
/// <see cref="Withdraw(GenerationRequest)"/> takes that requester away, and the last one cancels the run. Requesters of one Recipe share
/// its run and its one <see cref="IGenerationSink{TRecipe,TOutput}.Integrate"/>, at the highest priority any of them
/// asked for, until <see cref="SetPriority(GenerationRequest, float)"/> sets it outright. Integration ends every requester of the run: a later
/// <see cref="Withdraw(GenerationRequest)"/> of theirs returns false and touches nothing, and asking again starts a new run or reads the
/// Asset Cache.
/// </para>
/// <para>
/// A Generator that throws is logged once and never integrated, and <see cref="Request"/> refuses its Recipe until
/// every requester of the failed run has withdrawn, so a broken Recipe costs one run, not one per Frame. Every member
/// belongs to the scheduler's owner thread.
/// </para>
/// <para>
/// A <b>Ladder</b> (ADR 0031) asks for one Asset as a few Recipes, coarse to fine, such as a material at 64² and then
/// 1024² (<see cref="RequestLadder"/>). Each rung is an ordinary request with its own key. Every coarse rung, and the
/// only rung of a one-rung Ladder, runs in <see cref="GenerationOptions.CoarseBand"/>, ahead of every fine rung and
/// every request of the scheduler's band, then by priority; the finest runs in the band. A rung that integrates withdraws the coarser
/// rungs still held, so the sink never takes a coarser rung after a finer one, and nothing coarse is cached once a
/// finer rung exists.
/// </para>
/// </remarks>
/// <typeparam name="TRecipe">The Generator's Recipe.</typeparam>
/// <typeparam name="TOutput">The Generator's output.</typeparam>
public sealed class GeneratorRequests<TRecipe, TOutput> : GenerationJob.IRequests
    where TRecipe : IRecipe
{
    private const int InitialRequesters = 64;

    /// <summary>The most rungs a Ladder has.</summary>
    public const int MaxRungs = 4;

    private readonly GenerationScheduler _scheduler;
    private readonly IGenerationSink<TRecipe, TOutput> _sink;
    private readonly IOutputCodec<TOutput>? _codec;
    private readonly bool _inline;
    private readonly Dictionary<UInt128, Job> _requested = [];
    private readonly Dictionary<UInt128, Job> _failed = [];
    private readonly List<Job> _free = [];
    private readonly List<Job> _ending = [];
    private Requester[] _requesters = new Requester[InitialRequesters];
    private int[] _freeRequesters = new int[InitialRequesters];
    private int _freeRequesterCount;
    private Ladder[] _ladders = [];
    private readonly Stack<int> _freeLadders = new();
    private readonly List<(int Ladder, int Rung)> _landed = [];

    internal GeneratorRequests(
        GenerationScheduler scheduler, Generator<TRecipe, TOutput> generator, IGenerationSink<TRecipe, TOutput> sink, IOutputCodec<TOutput>? codec, bool inline)
    {
        _scheduler = scheduler;
        Generator = generator;
        _sink = sink;
        _codec = codec;
        _inline = inline;
        AddFreeRequesters(0, InitialRequesters);
    }

    /// <summary>The Generator these requests run.</summary>
    public Generator<TRecipe, TOutput> Generator { get; }

    /// <summary>Recipes requested and not yet integrated or withdrawn.</summary>
    public int Requested => _requested.Count;

    /// <summary>Whether the Recipe with <paramref name="key"/> is requested and not yet integrated or withdrawn.</summary>
    public bool IsRequested(UInt128 key) => _requested.ContainsKey(key);

    /// <summary>Whether the Generator threw for the Recipe with <paramref name="key"/>: <see cref="Request"/> refuses it
    /// until every requester of the failed run has withdrawn.</summary>
    public bool HasFailed(UInt128 key) => _failed.ContainsKey(key);

    /// <summary>Asks for a Recipe's output, or joins the run already asked for, raising its priority and band if these are higher.</summary>
    /// <param name="recipe">The Recipe.</param>
    /// <param name="priority">Higher runs sooner, such as the projected size: the content's size over its distance.</param>
    /// <param name="request">This requester's hold on the run, for <see cref="Withdraw(GenerationRequest)"/> and <see cref="SetPriority(GenerationRequest, float)"/>;
    /// its <see cref="GenerationRequest.Key"/> is what the sink receives.</param>
    /// <returns>False when the Generator failed for this Recipe; nothing was requested.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The priority is not a finite number.</exception>
    /// <exception cref="ObjectDisposedException">The scheduler is disposed.</exception>
    [HotPath]
    public bool Request(in TRecipe recipe, float priority, out GenerationRequest request)
    {
        _scheduler.ThrowIfDisposed();
        ThrowIfNotFinite(priority);
        return RequestCore(recipe, priority, (int)_scheduler.Lane.Band, out request);
    }

    /// <summary>
    /// Asks for one Asset as a Ladder: <paramref name="rungs"/>, coarse to fine, each requested as by
    /// <see cref="Request"/> and integrated as its own Recipe. The coarse rungs run ahead of every fine rung of the
    /// lane's band; a rung that integrates withdraws the coarser ones still held.
    /// </summary>
    /// <param name="rungs">One to <see cref="MaxRungs"/> Recipes, coarsest first, such as a material at 64², then 1024².</param>
    /// <param name="priority">Higher runs sooner within each rung's band, such as the projected size.</param>
    /// <param name="request">The hold on every rung, for <see cref="SetPriority(LadderRequest, float)"/> and
    /// <see cref="Withdraw(LadderRequest)"/>.</param>
    /// <returns>False when the Generator failed for every rung; nothing was requested.</returns>
    /// <exception cref="ArgumentOutOfRangeException">No rungs, more than <see cref="MaxRungs"/>, or a priority that is not
    /// a finite number.</exception>
    /// <exception cref="ObjectDisposedException">The scheduler is disposed.</exception>
    /// <example>
    /// <code>
    /// materials.RequestLadder([bark with { Size = 64 }, bark], priority, out var ladder);
    /// </code>
    /// </example>
    [HotPath]
    public bool RequestLadder(ReadOnlySpan<TRecipe> rungs, float priority, out LadderRequest request)
    {
        _scheduler.ThrowIfDisposed();
        ThrowIfNotFinite(priority);
        ArgumentOutOfRangeException.ThrowIfZero(rungs.Length, nameof(rungs));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rungs.Length, MaxRungs, nameof(rungs));
        var slot = RentLadder();
        ref var ladder = ref _ladders[slot];
        ladder.Count = rungs.Length;
        var any = false;
        for (var i = 0; i < rungs.Length; i++)
        {
            // Every rung but the finest runs ahead; a Ladder of one rung too, as that rung is also its coarsest.
            var coarse = i < rungs.Length - 1 || rungs.Length == 1;
            if (RequestCore(rungs[i], priority, coarse ? _scheduler.CoarseBand : (int)_scheduler.Lane.Band, out var rung))
            {
                any = true;
                ref var requester = ref _requesters[rung.Slot];
                requester.Ladder = slot;
                requester.Rung = i;
            }

            ladder.Rungs![i] = rung;
        }

        if (!any)
        {
            ReturnLadder(slot);
            request = default;
            return false;
        }

        request = new LadderRequest(slot, ladder.Generation);
        return true;
    }

    /// <summary>Sets the priority of every rung of a Ladder still held.</summary>
    /// <returns>False when every rung ended: integrated, withdrawn or failed.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The priority is not a finite number.</exception>
    [HotPath]
    public bool SetPriority(LadderRequest request, float priority)
    {
        ThrowIfNotFinite(priority);
        if (!IsCurrent(request))
        {
            return false;
        }

        var set = false;
        ref var ladder = ref _ladders[request.Slot];
        for (var i = 0; i < ladder.Count; i++)
        {
            set |= SetPriority(ladder.Rungs![i], priority);
        }

        return set;
    }

    /// <summary>Withdraws every rung of a Ladder still held, as <see cref="Withdraw(GenerationRequest)"/> does each.</summary>
    /// <returns>False when the Ladder had ended already.</returns>
    [HotPath]
    public bool Withdraw(LadderRequest request)
    {
        if (!IsCurrent(request))
        {
            return false;
        }

        ref var ladder = ref _ladders[request.Slot];
        for (var i = 0; i < ladder.Count; i++)
        {
            Withdraw(ladder.Rungs![i]);
        }

        ReturnLadder(request.Slot);
        return true;
    }

    private bool RequestCore(in TRecipe recipe, float priority, int band, out GenerationRequest request)
    {
        var key = Generator.Key(recipe);
        if (_requested.TryGetValue(key, out var job))
        {
            request = Hold(job);
            if (priority > job.Priority || band > job.Band)
            {
                // It rises with whoever waits for it, also in the middle of its run, or it would sleep behind what it holds up.
                job.Band = Math.Max(band, job.Band);
                Move(job, Math.Max(priority, job.Priority));
            }

            return true;
        }

        if (_failed.ContainsKey(key))
        {
            request = default;
            return false;
        }

        Reclaim();
        job = Rent();
        job.Start(key, recipe, priority);
        job.Band = band;
        _requested.Add(key, job);
        request = Hold(job);
        if (_inline)
        {
            job.RunInline(_scheduler.OwnerScratch);
            _scheduler.AddInline(job);
        }
        else
        {
            job.Request = _scheduler.Lane.Enqueue(job, priority, band);
        }

        return true;
    }

    /// <summary>Sets the priority of a request's run, raising or lowering it, for every requester.</summary>
    /// <returns>False when the request was withdrawn, its run integrated, or the run failed.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The priority is not a finite number.</exception>
    [HotPath]
    public bool SetPriority(GenerationRequest request, float priority)
    {
        ThrowIfNotFinite(priority);
        if (!TryGetJob(request, out var job) || job.HasFailed)
        {
            return false;
        }

        Move(job, priority);
        return true;
    }

    /// <summary>Takes a requester away from its Recipe's run; the last one cancels the run, so it is never integrated
    /// or cached, or, for a failed run, forgets the failure.</summary>
    /// <returns>False when the request was already withdrawn, or its run was integrated.</returns>
    [HotPath]
    public bool Withdraw(GenerationRequest request)
    {
        if (!TryGetJob(request, out var job))
        {
            return false;
        }

        Release(request.Slot);
        job.Holders.Remove(request.Slot);
        if (job.Holders.Count > 0)
        {
            return true;
        }

        if (job.HasFailed)
        {
            _failed.Remove(job.Key);
            Return(job);
            return true;
        }

        _requested.Remove(job.Key);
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
            _scheduler.Lane.SetPriority(job.Request, priority, job.Band);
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
        _scheduler.Lane.Cancel(job.Request);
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

    private GenerationRequest Hold(Job job)
    {
        if (_freeRequesterCount == 0)
        {
            GrowRequesters();
        }

        var slot = _freeRequesters[--_freeRequesterCount];
        _requesters[slot].Job = job;
        job.Holders.Add(slot);
        return new GenerationRequest(job.Key, slot, _requesters[slot].Generation);
    }

    private void Release(int slot)
    {
        ref var requester = ref _requesters[slot];
        requester.Job = null;
        requester.Ladder = -1;
        requester.Generation++;
        _freeRequesters[_freeRequesterCount++] = slot;
    }

    private bool TryGetJob(GenerationRequest request, [NotNullWhen(true)] out Job? job)
    {
        if ((uint)request.Slot < (uint)_requesters.Length && _requesters[request.Slot].Generation == request.Generation
            && _requesters[request.Slot].Job is { } held && held.Key == request.Key)
        {
            job = held;
            return true;
        }

        job = null;
        return false;
    }

    // Allocates only when more requesters are alive than ever before.
    private void GrowRequesters()
    {
        var old = _requesters.Length;
        Array.Resize(ref _requesters, old * 2);
        Array.Resize(ref _freeRequesters, old * 2);
        AddFreeRequesters(old, old * 2);
    }

    private void AddFreeRequesters(int from, int to)
    {
        for (var i = to - 1; i >= from; i--)
        {
            _requesters[i].Ladder = -1;
            _freeRequesters[_freeRequesterCount++] = i;
        }
    }

    /// <summary>Integration ends every requester of the run; a Ladder rung among them withdraws its Ladder's coarser
    /// rungs still held.</summary>
    private void ReleaseAll(Job job)
    {
        foreach (var slot in job.Holders)
        {
            ref var requester = ref _requesters[slot];
            if (requester.Ladder >= 0)
            {
                _landed.Add((requester.Ladder, requester.Rung));
            }

            Release(slot);
        }

        job.Holders.Clear();
        foreach (var (slot, rung) in _landed)
        {
            ref var ladder = ref _ladders[slot];
            for (var i = 0; i < rung; i++)
            {
                Withdraw(ladder.Rungs![i]);
            }

            EndIfDone(slot);
        }

        _landed.Clear();
    }

    private bool IsCurrent(LadderRequest request) =>
        (uint)request.Slot < (uint)_ladders.Length && _ladders[request.Slot].Generation == request.Generation && _ladders[request.Slot].Count > 0;

    // A Ladder none of whose rungs is still held ends.
    private void EndIfDone(int slot)
    {
        ref var ladder = ref _ladders[slot];
        if (ladder.Count == 0)
        {
            return;
        }

        for (var i = 0; i < ladder.Count; i++)
        {
            if (TryGetJob(ladder.Rungs![i], out _))
            {
                return;
            }
        }

        ReturnLadder(slot);
    }

    // Allocates only when more Ladders are alive than ever before.
    private int RentLadder()
    {
        if (_freeLadders.TryPop(out var slot))
        {
            return slot;
        }

        slot = _ladders.Length;
        Array.Resize(ref _ladders, Math.Max(4, slot * 2));
        // Generations start at 1, so a default LadderRequest never names a live Ladder.
        for (var i = _ladders.Length - 1; i > slot; i--)
        {
            _ladders[i] = new Ladder { Rungs = new GenerationRequest[MaxRungs], Generation = 1 };
            _freeLadders.Push(i);
        }

        _ladders[slot] = new Ladder { Rungs = new GenerationRequest[MaxRungs], Generation = 1 };
        return slot;
    }

    private void ReturnLadder(int slot)
    {
        ref var ladder = ref _ladders[slot];
        ladder.Count = 0;
        ladder.Generation++;
        Array.Clear(ladder.Rungs!);
        _freeLadders.Push(slot);
    }

    /// <summary>One requester's slot: the run it holds, and how many requesters had the slot before.</summary>
    private struct Requester
    {
        public Job? Job;
        public int Generation;

        // The Ladder this requester is a rung of, and which rung, coarsest 0; -1 for a lone request.
        public int Ladder;
        public int Rung;
    }

    /// <summary>One Ladder's rungs, coarsest first, while any is held.</summary>
    private struct Ladder
    {
        public GenerationRequest[]? Rungs;
        public int Count;
        public int Generation;
    }

    /// <summary>One Recipe's run: owner-thread fields until enqueued, then the worker's until it finishes or ends.</summary>
    [SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "A CancellationTokenSource with no timer or registration holds nothing to release, and a Generation thread may still read it.")]
    private sealed class Job(GeneratorRequests<TRecipe, TOutput> owner) : GenerationJob
    {
        private CancellationTokenSource _cancellation = new();
        private byte[]? _cached;
        private long _started;
        private GenerationRun _run;
        private int _ended;

        public UInt128 Key { get; private set; }

        public TRecipe Recipe { get; private set; } = default!;

        public float Priority { get; set; }

        /// <summary>The highest band it was asked for in.</summary>
        public int Band { get; set; }

        /// <summary>The requester slots holding this run.</summary>
        public List<int> Holders { get; } = [];

        /// <summary>The run failed and waits for its requesters to withdraw.</summary>
        public bool HasFailed { get; private set; }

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
            HasFailed = false;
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
            _started = owner._scheduler.Time.GetTimestamp();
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
                    _run = new GenerationRun(true, owner._scheduler.Time.GetElapsedTime(_started), TimeSpan.Zero);
                    return;
                }

                var workspace = owner._scheduler.RentWorkspace();
                try
                {
                    Run?.Begin();
                    try
                    {
                        Output = owner.Generator.Generate(Recipe, new GenContext(workspace.Scratch, Run, workspace.Memory, _cancellation.Token));
                        Run?.End();
                    }
                    finally
                    {
                        workspace.Memory.EndRun();
                        workspace.Scratch.Release();
                    }

                    _run = new GenerationRun(false, owner._scheduler.Time.GetElapsedTime(_started), Run?.LongestStretch ?? TimeSpan.Zero);

                    // Only finished output of a run nobody withdrew; the cache's rename means no reader sees half of it.
                    if (Cache is { IsEnabled: true } cache && !_cancellation.IsCancellationRequested)
                    {
                        workspace.Bytes.ResetWrittenCount();
                        owner._codec!.Write(Output, workspace.Bytes);
                        cache.Write(GenerationScheduler.CacheKey(owner.Generator, Key), workspace.Bytes.WrittenSpan);
                    }
                }
                finally
                {
                    owner._scheduler.ReturnWorkspace(workspace);
                }
            }
            catch (Exception exception)
            {
                Output = default;
                Failure = exception;
            }
            finally
            {
                Leave();
            }
        }

        public override void Cancelled()
        {
            // At once: a Recipe may carry a whole Body Map, and the job waits here until the next request.
            Recipe = default!;
            _cached = null;
            Leave();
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
                owner.ReleaseAll(this);
                owner._sink.Ran(Key, _run);
                owner._sink.Integrate(Key, Recipe, Output!);
                return true;
            }

            // Off the hot path: a failure allocates its log entry and its place in the failed set. Its requesters keep
            // holding the job until each withdraws.
            HasFailed = true;
            owner._failed.Add(Key, this);
            GenerationScheduler.LogFailed(
                owner._scheduler.Logger, Failure, owner.Generator.Id, Key.ToString("x32", CultureInfo.InvariantCulture));
            return false;
        }

        public override void Recycle()
        {
            if (!HasFailed)
            {
                owner.Return(this);
            }
        }

        public void Clear()
        {
            Holders.Clear();
            Recipe = default!;
            Output = default;
            Failure = null;
            _cached = null;
            _run = default;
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
