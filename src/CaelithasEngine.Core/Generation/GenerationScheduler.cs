using System.Buffers;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Core.Generation;

/// <summary>Takes a Generator's finished output on the owner thread, such as a renderer that uploads a mesh.</summary>
/// <typeparam name="TRecipe">The Generator's Recipe.</typeparam>
/// <typeparam name="TOutput">The Generator's output.</typeparam>
public interface IGenerationSink<TRecipe, TOutput>
    where TRecipe : IRecipe
{
    /// <summary>Takes in the output of one requested Recipe, once, however many requesters shared it.</summary>
    /// <param name="key">The Recipe's key, as in the requests' <see cref="GenerationRequest.Key"/>.</param>
    /// <param name="recipe">The Recipe.</param>
    /// <param name="output">What the Generator produced, or what an earlier run stored in the Asset Cache.</param>
    void Integrate(UInt128 key, in TRecipe recipe, TOutput output);

    /// <summary>Hears how a run went, just before <see cref="Integrate"/>. Does nothing unless a sink wants it.</summary>
    /// <param name="key">The Recipe's key.</param>
    /// <param name="run">Its times: for reports only, as they differ from run to run.</param>
    void Ran(UInt128 key, in GenerationRun run)
    {
    }
}

/// <summary>How one run of a Generator went, for reports and budgets.</summary>
/// <param name="IsFromCache">The output was read from the Asset Cache.</param>
/// <param name="Time">From its start on a thread to its end, waiting for others included.</param>
/// <param name="LongestStretch">The longest the Generator went without letting more urgent work in: between two chunks of
/// <see cref="GenContext.For"/> or pause points (<see cref="GenContext.PausePoint"/>).</param>
public readonly record struct GenerationRun(bool IsFromCache, TimeSpan Time, TimeSpan LongestStretch);

/// <summary>Turns a Generator's output into bytes for the Asset Cache and back.</summary>
/// <remarks>
/// <see cref="Read"/> of what <see cref="Write"/> wrote must give output equal to the original. Change the byte layout
/// only with a Generator <see cref="Generator{TRecipe,TOutput}.Version"/> bump, which changes every key. Both run on
/// Generation threads.
/// </remarks>
/// <typeparam name="TOutput">The Generator's output.</typeparam>
public interface IOutputCodec<TOutput>
{
    /// <summary>Writes <paramref name="output"/> as bytes.</summary>
    void Write(TOutput output, IBufferWriter<byte> writer);

    /// <summary>Reads output back from what <see cref="Write"/> wrote.</summary>
    TOutput Read(ReadOnlySpan<byte> bytes);
}

/// <summary>How a <see cref="GenerationScheduler"/> runs.</summary>
public sealed record GenerationOptions
{
    /// <summary>Generation threads, each running one Generator at a time, when the scheduler makes its own
    /// <see cref="GenerationPool"/>; unused on a shared one.</summary>
    public int Threads { get; init; } = 2;

    /// <summary>The threads' priority when the scheduler makes its own pool: below normal in a game, so they never starve
    /// the tick; normal in tests.</summary>
    public ThreadPriority Priority { get; init; } = ThreadPriority.BelowNormal;

    /// <summary>The band its requests run in on the pool. Default <see cref="GenerationBand.Assets"/>.</summary>
    public GenerationBand Band { get; init; } = GenerationBand.Assets;

    /// <summary>Whether its runs may take several of the pool's threads (<see cref="GenContext.For"/>), for long work such as a
    /// body's Bake. One such run goes at a time over the whole pool, the most urgent, on up to
    /// <see cref="GenerationPoolOptions.TeamThreads"/>. It gives them back while work that ranks ahead waits, all but its
    /// own thread, which goes ahead of everything but the ground. (In a pool with a single thread that isn't kept, a new
    /// run waits its turn by band.)</summary>
    public bool Team { get; init; }

    /// <summary>
    /// The band a Ladder's coarse rungs run in (<see cref="GeneratorRequests{TRecipe,TOutput}.RequestLadder"/>), ahead of
    /// <see cref="Band"/>'s fine requests; null for 50 above <see cref="Band"/>, which from <see cref="GenerationBand.Bodies"/>
    /// is already ahead of <see cref="GenerationBand.Placement"/>. A game may
    /// name a higher band, such as Ground for the coarse forms its nearest content needs at once. A priority set on a
    /// Ladder applies to every rung, so both bands' priorities must share a scale.
    /// </summary>
    public GenerationBand? CoarseBand { get; init; }

    /// <summary>Scratch memory per Generation thread (<see cref="GenScratch"/>): one call's memory budget. Default 16 MiB.</summary>
    public int ScratchBytes { get; init; } = 16 << 20;

    /// <summary>Owner-thread time one <see cref="GenerationScheduler.Integrate"/> may spend; above zero. The first
    /// output of a call always fits.</summary>
    public TimeSpan IntegrationBudget { get; init; } = TimeSpan.FromMilliseconds(1);
}

/// <summary>
/// The Generation Scheduler: runs Generators on a <see cref="GenerationPool"/>'s threads, best priority first, merges requests for one
/// Recipe, serves output from the Asset Cache when an earlier run stored it, and hands output to the owner thread within
/// a per-Frame budget. A withdrawn request is never integrated and never cached.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Add{TRecipe,TOutput}"/> gives a <see cref="GeneratorRequests{TRecipe,TOutput}"/> per Generator; all of
/// them share one lane of the pool, in <see cref="GenerationOptions.Band"/>, and so one priority order with every other
/// front end on it, such as Surface Chunks. A game passes the host's pool, <c>game.Generation</c>; without one the
/// scheduler makes its own with <see cref="GenerationOptions.Threads"/>. Each request runs as two stages on a Generation thread:
/// read the Asset Cache, then generate and write the cache, and a withdrawn request stops at the edge between them or at
/// the Generator's next <see cref="GenContext.ThrowIfCancelled"/>. The cache entry is written only after the Generator
/// returns and only if nobody withdrew the request, through the cache's temporary file and rename, so a cancelled run
/// leaves no entry, partial or whole. A withdrawal that lands after that check leaves a complete, valid entry.
/// </para>
/// <para>
/// Owner thread: <see cref="Integrate"/>, <see cref="Add{TRecipe,TOutput}"/> and every <c>GeneratorRequests</c> member belong to one
/// thread, typically the render thread. Requesting, raising, withdrawing and integrating allocate nothing once the
/// requests in flight have been as many before. Surface Chunks have their own front end (<c>SurfaceChunkScheduler</c>
/// in Universe), because they reuse buffers the owner hands back and are never cached, on the same pool.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var logger = game.Logging.CreateLogger("MyGame.Trees");                    // hears of a Generator that throws
/// using var generation = new GenerationScheduler(cache: game.Assets.Cache, logger: logger, pool: game.Generation);
/// var trees = generation.Add(new TreeGenerator(), treeUploader, TreeBundleCodec.Instance);
///
/// trees.Request(oak, priority: (float)(oak.Height / distance), out var request); // nearer and larger first
/// trees.Withdraw(request);                                                   // the chunk that wanted it unloaded
/// generation.Integrate();                                                    // once a Frame, at most 1 ms
/// </code>
/// </example>
public sealed partial class GenerationScheduler : IDisposable
{
    // A Bake's largest stage works with about 33 MB, so two bodies taking turns just about fit.
    private const long MostWorkingBytesKept = 64L << 20;

    private readonly GenBlockPool _blocks = new(MostWorkingBytesKept);
    private readonly GenerationPool? _ownPool;
    private readonly GenerationLane _lane;
    private readonly TimeProvider _time;
    private readonly long _budgetTicks;
    private readonly int _scratchBytes;
    private readonly Lock _scratchGate = new();
    private readonly Stack<GenWorkspace> _workspaces = new();
    private readonly List<GenerationJob> _inline = [];
    private readonly List<GenerationJob.IRequests> _generators = [];
    private GenScratch? _ownerScratch;
    private bool _disposed;

    /// <summary>Takes a lane of <paramref name="pool"/>, or makes a pool of its own.</summary>
    /// <param name="options">Threads of its own pool, scratch memory, the band and the integration budget; the defaults
    /// when null.</param>
    /// <param name="cache">Stores the output of Generators added with a codec; nothing is cached when null.</param>
    /// <param name="time">Measures the integration budget; the system clock when null.</param>
    /// <param name="logger">Hears of Generators that throw; nobody when null.</param>
    /// <param name="pool">The pool to run on, such as <c>game.Generation</c>; a pool of its own, disposed with it, when
    /// null.</param>
    /// <exception cref="ArgumentOutOfRangeException">No threads, negative scratch memory, a budget of zero or less, or a
    /// coarse band below the band.</exception>
    public GenerationScheduler(GenerationOptions? options = null, AssetCache? cache = null, TimeProvider? time = null, ILogger? logger = null, GenerationPool? pool = null)
    {
        options ??= new GenerationOptions();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Threads);
        ArgumentOutOfRangeException.ThrowIfNegative(options.ScratchBytes);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.IntegrationBudget, TimeSpan.Zero);
        if (options.CoarseBand is { } low && low < options.Band)
        {
            throw new ArgumentOutOfRangeException(nameof(options), low, "A Ladder's coarse rungs run ahead of its fine ones: CoarseBand is at least Band.");
        }
        Cache = cache;
        Logger = logger ?? NullLogger.Instance;
        _time = time ?? TimeProvider.System;
        _budgetTicks = (long)(options.IntegrationBudget.TotalSeconds * _time.TimestampFrequency);
        _scratchBytes = options.ScratchBytes;
        if (pool is null)
        {
            _ownPool = new GenerationPool(new GenerationPoolOptions { Threads = options.Threads, Priority = options.Priority });
            pool = _ownPool;
        }

        _lane = pool.AddLane(options.Band, options.Team);
        CoarseBand = options.CoarseBand is { } coarse ? (int)coarse : (int)options.Band + GenerationLane.CoarseRung;
    }

    /// <summary>What the pool holds now, over all its lanes: queued, running, and finished but not yet integrated.</summary>
    public StreamingStats Stats => _lane.Pool.Stats;

    internal AssetCache? Cache { get; }

    internal TimeProvider Time => _time;

    internal ILogger Logger { get; }

    internal GenerationLane Lane => _lane;

    // The band a Ladder's coarse rungs run in, by number.
    internal int CoarseBand { get; }

    /// <summary>The Asset Cache key a Generator's output for the Recipe with <paramref name="key"/> is stored under.</summary>
    /// <remarks>The Generator's <see cref="Generator{TRecipe,TOutput}.CacheSection"/>, its id and version as producer, and
    /// <paramref name="key"/> as the hash.</remarks>
    public static AssetCacheKey CacheKey<TRecipe, TOutput>(Generator<TRecipe, TOutput> generator, UInt128 key)
        where TRecipe : IRecipe
    {
        ArgumentNullException.ThrowIfNull(generator);
        return new AssetCacheKey(generator.CacheSection, generator.Id, generator.Version, key);
    }

    /// <summary>Takes requests for <paramref name="generator"/>, whose output goes to <paramref name="sink"/>.</summary>
    /// <param name="generator">The Generator.</param>
    /// <param name="sink">Takes the output on the owner thread.</param>
    /// <param name="codec">Stores the output in the Asset Cache; not cached when null.</param>
    /// <param name="inline">Runs the Generator inside <see cref="GeneratorRequests{TRecipe,TOutput}.Request"/> on the
    /// owner thread, for Generators cheaper than about 0.5 ms; the output still waits for <see cref="Integrate"/>.</param>
    /// <exception cref="ArgumentException">Inline with a codec: the owner thread never reads or writes the
    /// cache.</exception>
    /// <exception cref="ObjectDisposedException">The scheduler is disposed.</exception>
    public GeneratorRequests<TRecipe, TOutput> Add<TRecipe, TOutput>(
        Generator<TRecipe, TOutput> generator, IGenerationSink<TRecipe, TOutput> sink, IOutputCodec<TOutput>? codec = null, bool inline = false)
        where TRecipe : IRecipe
    {
        ArgumentNullException.ThrowIfNull(generator);
        ArgumentNullException.ThrowIfNull(sink);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (inline && codec is not null)
        {
            throw new ArgumentException(
                "An inline Generator runs on the owner thread, which never touches the disk: give it no codec, or run it on the Generation threads.",
                nameof(codec));
        }

        if (inline)
        {
            _ownerScratch ??= new GenScratch(_scratchBytes);
        }

        var requests = new GeneratorRequests<TRecipe, TOutput>(this, generator, sink, codec, inline);
        _generators.Add(requests);
        return requests;
    }

    /// <summary>Hands finished output to the sinks, until the integration budget is spent: inline output first, in the
    /// order requested, then the Generation threads' output in the order it finished.</summary>
    /// <returns>How many outputs the sinks took. A failed Generator is logged and not counted.</returns>
    /// <exception cref="ObjectDisposedException">The scheduler is disposed.</exception>
    [HotPath]
    public int Integrate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var start = _time.GetTimestamp();
        var integrated = 0;
        var taken = 0;

        // Failures count against the budget too: logging one is not free.
        while ((taken == 0 || _time.GetTimestamp() - start < _budgetTicks) && TryTake(out var request, out var job, out var threaded))
        {
            taken++;
            try
            {
                if (job.Deliver())
                {
                    integrated++;
                }
            }
            finally
            {
                if (threaded)
                {
                    _lane.Release(request);
                }

                job.Recycle();
            }
        }

        return integrated;
    }

    /// <summary>Withdraws every request, then, on a pool of its own, stops the threads once their runs end. On a shared
    /// pool a run already going ends at its next stage edge and is never integrated.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var requests in _generators)
        {
            requests.WithdrawAll();
        }

        _inline.Clear();
        _lane.Dispose();
        _ownPool?.Dispose();
    }

    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    internal GenScratch OwnerScratch => _ownerScratch!;

    internal void AddInline(GenerationJob job) => _inline.Add(job);

    internal void RemoveInline(GenerationJob job) => _inline.Remove(job);

    // At most one per Generation thread is taken at once, so there are never more workspaces than threads, and each
    // keeps only its own largest cache entry's bytes. Only as many as the pool runs in play are kept: those a boost
    // made, as in a menu, go once returned, so a 64 MiB scratch costs its threads in play, not every core (#189).
    internal GenWorkspace RentWorkspace()
    {
        lock (_scratchGate)
        {
            if (_workspaces.TryPop(out var workspace))
            {
                return workspace;
            }
        }

        return new GenWorkspace(new GenScratch(_scratchBytes), new ArrayBufferWriter<byte>(), new GenWorkingMemory(_blocks));
    }

    internal void ReturnWorkspace(GenWorkspace workspace)
    {
        lock (_scratchGate)
        {
            if (_workspaces.Count < _lane.Pool.Threads)
            {
                _workspaces.Push(workspace);
            }
        }
    }

    [LoggerMessage(1, LogLevel.Error, "The Generator {Generator} failed for the Recipe {Key}; it is not run again until withdrawn")]
    internal static partial void LogFailed(ILogger logger, Exception exception, string generator, string key);

    private bool TryTake(out StreamingRequest request, out GenerationJob job, out bool threaded)
    {
        // Inline output is ready first, in the order requested: it was generated when it was requested.
        if (_inline.Count > 0)
        {
            job = _inline[0];
            _inline.RemoveAt(0);
            request = default;
            threaded = false;
            return true;
        }

        threaded = true;
        if (_lane.TryTakeFinished(out request, out var work))
        {
            job = (GenerationJob)work;
            return true;
        }

        job = null!;
        return false;
    }
}

/// <summary>What one Generation thread uses for a run: scratch memory, the buffer a cache entry is encoded into, and what the
/// run holds of the scheduler's working memory.</summary>
internal sealed record GenWorkspace(GenScratch Scratch, ArrayBufferWriter<byte> Bytes, GenWorkingMemory Memory);

/// <summary>One request's run, owned by its Generator's requests and reused once it ends.</summary>
internal abstract class GenerationJob : IPausableWork
{
    /// <summary>What the scheduler needs of a Generator's requests it does not know the types of.</summary>
    internal interface IRequests
    {
        void WithdrawAll();
    }

    // The run on a thread of the pool; null while none does, as inline.
    protected PoolRun? Run { get; private set; }

    public void Join(PoolRun run) => Run = run;

    protected void Leave() => Run = null;

    public abstract void Read();

    public abstract void Decode();

    public abstract void Cancelled();

    /// <summary>Gives the output to the sink, or records the failure, on the owner thread.</summary>
    /// <returns>Whether the sink took output.</returns>
    public abstract bool Deliver();

    /// <summary>Returns the job to its free list, on the owner thread.</summary>
    public abstract void Recycle();
}
