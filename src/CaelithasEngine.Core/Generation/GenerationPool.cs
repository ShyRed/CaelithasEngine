using System.Diagnostics.CodeAnalysis;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Core.Generation;

/// <summary>The first key of the Generation pool's order: every request of a higher band runs before any of a lower one,
/// whatever their priorities.</summary>
/// <remarks>
/// The values leave room between them for bands added later, such as a Ladder's coarse rungs ahead of its fine ones
/// (docs/design/progressive-content.md). A priority compares only with others in its band, so every front end that puts
/// work in a band uses that band's scale: in Ground, a distance over its kind's reach, negated, as Surface Chunks take
/// theirs; a game may put the content the player stands among there too, beside the Surface Chunks.
/// </remarks>
[SuppressMessage("Design", "CA1008:Enums should have zero value", Justification = "Bands are spaced on purpose; there is no neutral one.")]
public enum GenerationBand
{
    /// <summary>Visual Output that waits on nothing but its Recipe: meshes, materials, Impostor inputs. It comes after everything that is placed, however
    /// far: what stands near the player, such as a person or a house, belongs in <see cref="Placement"/> with its distance over a reach, negated.</summary>
    Assets = 100,

    /// <summary>A whole body's Bake: behind the ground and all that is placed on it, ahead of what is only drawn. A game that
    /// asks for fine materials in <see cref="Placement"/>, as the sample's forest does, puts those ahead of a Bake
    /// too. All of that holds for the further threads of a Bake; its first one goes ahead of all but the ground, so that it
    /// always goes on.</summary>
    Bodies = 175,

    /// <summary>Placements and other Gameplay Output that content stands on, such as a Scatter Node's points.</summary>
    Placement = 200,

    /// <summary>The ground itself, Surface Chunks, which everything placed stands on, and what a game puts beside them,
    /// such as the nearest Scatter Nodes and their coarsest meshes.</summary>
    Ground = 300,
}

/// <summary>How a <see cref="GenerationPool"/> runs.</summary>
public sealed record GenerationPoolOptions
{
    /// <summary>Threads that run requests in play; above zero.</summary>
    public int Threads { get; init; } = 2;

    /// <summary>Threads that run requests while <see cref="GenerationPool.Boosted"/>, in menus and while paused; at least
    /// <see cref="Threads"/>. Null for as many as <see cref="Threads"/>.</summary>
    public int? BoostedThreads { get; init; }

    /// <summary>Threads kept for the Ground band's own lanes, such as Surface Chunks': any other request, in any band,
    /// starts a run only while other requests hold fewer than the rest, so a Surface Chunk never waits for a long
    /// Generator run to end. The Ground band's own lanes may use every thread, but never hold the rest back: while other
    /// requests hold fewer than the rest, a free thread takes the best request by band and priority, so a game's Ground
    /// request ahead of the queued Surface Chunks runs next. Default 0; fewer than <see cref="Threads"/>.</summary>
    public int GroundThreads { get; init; }

    /// <summary>The most threads that runs which take several (<see cref="GenerationOptions.Team"/>), such as a body's Bake,
    /// hold together in play; never the kept ones. Null for half of the threads that aren't kept, 1 to 4.</summary>
    public int? TeamThreads { get; init; }

    /// <summary>The same while <see cref="GenerationPool.Boosted"/>. Null for all that aren't kept.</summary>
    public int? BoostedTeamThreads { get; init; }

    /// <summary>The threads' priority: below normal in a game, so they never starve the tick; normal in tests.</summary>
    public ThreadPriority Priority { get; init; } = ThreadPriority.BelowNormal;

    /// <summary>Measures <see cref="GenerationPool.BusyTime"/> and times when unused memory goes; it decides nothing about the runs.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;
}

/// <summary>
/// The Generation pool: one set of below-normal threads for every kind of generated content, Generators, Surface Chunks
/// and Scatter Nodes alike, with one priority order, so they never compete for cores as separate pools would.
/// </summary>
/// <remarks>
/// <para>
/// Each front end takes a <see cref="GenerationLane"/>: its requests run by band (<see cref="GenerationBand"/>), then by
/// priority, highest first, across every lane, and each lane gets back only its own finished requests. A Generator's run
/// gives its thread to a request of a higher band only at its pause points (<see cref="GenContext.PausePoint"/>) and goes on
/// afterwards; other work never does, so <see cref="GenerationPoolOptions.GroundThreads"/> keeps threads that only the Ground band's own lanes may take, such as Surface Chunks'. The host makes
/// one, <c>game.Generation</c>, sized by its core split (<see cref="Hosting.WorkerOptions"/>); its threads start with the
/// first request. <see cref="GenerationScheduler"/> and <c>SurfaceChunkScheduler</c> make their own when given none.
/// </para>
/// <para>
/// <b>Throttle:</b> while the Authority has catch-up Ticks pending it holds the pool: no thread starts a new request, and
/// one running pauses at its next stage edge, between reading the Asset Cache and generating. Nothing running is
/// cancelled, so no work is wasted. <b>Idle boost:</b> in menus and while the client is paused, the owner sets
/// <see cref="Boosted"/> and <see cref="GenerationPoolOptions.BoostedThreads"/> run instead of
/// <see cref="GenerationPoolOptions.Threads"/>.
/// </para>
/// <para>
/// Threads: <see cref="Boosted"/> belongs to the client's main thread, holding to the Authority thread; both are safe
/// from any thread and allocate nothing.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var chunks = game.Generation.AddLane(GenerationBand.Ground);
/// var request = chunks.Enqueue(build, priority: (float)-distance); // nearer first, ahead of every Assets request
/// game.Generation.Boosted = game.Ui.Current is not null;           // a menu or the pause Screen shows
/// </code>
/// </example>
public sealed class GenerationPool : IDisposable
{
    private readonly StreamingScheduler _scheduler;
    private readonly int _threads;
    private readonly int _boostedThreads;
    private bool _boosted;
    private bool _disposed;

    /// <summary>Makes the pool; its threads start with the first request.</summary>
    /// <param name="options">Threads in play and boosted, and their priority; the defaults when null.</param>
    /// <exception cref="ArgumentOutOfRangeException">No threads, or fewer boosted threads than threads in play.</exception>
    public GenerationPool(GenerationPoolOptions? options = null)
    {
        options ??= new GenerationPoolOptions();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Threads);
        var boosted = options.BoostedThreads ?? options.Threads;
        ArgumentOutOfRangeException.ThrowIfLessThan(boosted, options.Threads, nameof(options.BoostedThreads));
        ArgumentOutOfRangeException.ThrowIfNegative(options.GroundThreads, nameof(options.GroundThreads));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(options.GroundThreads, options.Threads, nameof(options.GroundThreads));
        Blocks = new GenBlockPool(options.Time);
        _threads = options.Threads;
        Priority = options.Priority;
        _boostedThreads = boosted;
        _scheduler = new StreamingScheduler(new StreamingOptions
        {
            Threads = boosted,
            Priority = options.Priority,
            ThreadName = "Generation",
            StartsOnFirstRequest = true,
            Time = options.Time,
        })
        {
            Active = options.Threads,
        };
        _scheduler.Keep(options.GroundThreads, (int)GenerationBand.Ground);
        GroundThreads = options.GroundThreads;
        TeamThreads = TeamShare(options.TeamThreads, Math.Clamp((options.Threads - options.GroundThreads) / 2, 1, 4), options.Threads, nameof(options.TeamThreads));
        BoostedTeamThreads = TeamShare(options.BoostedTeamThreads, boosted - options.GroundThreads, boosted, nameof(options.BoostedTeamThreads));
        _scheduler.TeamLimit = TeamThreads;

        int TeamShare(int? wanted, int standard, int threads, string name)
        {
            var share = wanted ?? standard;
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(share, name);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(share, threads - options.GroundThreads, name);
            return share;
        }
    }

    /// <summary>The working memory and scratch of every run on the pool.</summary>
    internal GenBlockPool Blocks { get; }

    /// <summary>Threads that run requests in play.</summary>
    public int Threads => _threads;

    /// <summary>Threads kept for the Ground band's own lanes (<see cref="GenerationPoolOptions.GroundThreads"/>).</summary>
    public int GroundThreads { get; private set; }

    /// <summary>The most threads that runs which take several hold together in play
    /// (<see cref="GenerationPoolOptions.TeamThreads"/>).</summary>
    public int TeamThreads { get; }

    /// <summary>The same while <see cref="Boosted"/>.</summary>
    public int BoostedTeamThreads { get; }

    /// <summary>Threads that run requests while <see cref="Boosted"/>: every thread the pool made.</summary>
    public int BoostedThreads => _boostedThreads;

    /// <summary>The threads' priority (<see cref="GenerationPoolOptions.Priority"/>): work that should yield to Generation
    /// runs below it.</summary>
    public ThreadPriority Priority { get; }

    /// <summary>Whether the pool runs <see cref="BoostedThreads"/> rather than <see cref="Threads"/>: set it in menus and
    /// while the client is paused. A thread past the limit when it is cleared finishes its request first; the Ground
    /// band's own lanes still get <see cref="GroundThreads"/> threads meanwhile.</summary>
    public bool Boosted
    {
        get => Volatile.Read(ref _boosted);
        set
        {
            if (Volatile.Read(ref _boosted) != value)
            {
                Volatile.Write(ref _boosted, value);
                _scheduler.Active = value ? _boostedThreads : _threads;
                _scheduler.TeamLimit = value ? BoostedTeamThreads : TeamThreads;
            }
        }
    }

    /// <summary>Whether the pool is held: no new request starts, as while the Authority catches up.</summary>
    public bool IsHeld => _scheduler.Held;

    /// <summary>What the pool holds now, over every lane: queued, running, and finished but not yet taken.</summary>
    public StreamingStats Stats => _scheduler.Stats;

    /// <summary>Thread time spent running requests since the pool was made, over every lane. Its growth over a Frame,
    /// divided by the Frame's length, is how many threads were busy, as a measurement records.</summary>
    public TimeSpan BusyTime => _scheduler.BusyTime;

    internal StreamingScheduler Scheduler => _scheduler;

    /// <summary>A lane for one front end, whose requests run in <paramref name="band"/>.</summary>
    /// <exception cref="ObjectDisposedException">The pool is disposed.</exception>
    public GenerationLane AddLane(GenerationBand band) => AddLane(band, team: false);

    // A team lane's work may run on several threads (GenerationOptions.Team); it never takes the kept ones.
    internal GenerationLane AddLane(GenerationBand band, bool team)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new GenerationLane(this, _scheduler.AddLane(kept: band == GenerationBand.Ground && !team, team), band);
    }

    /// <summary>Holds or releases the pool: while held, no thread starts a request, and one running pauses at its next
    /// stage edge.</summary>
    [HotPath]
    internal void Hold(bool held) => _scheduler.Held = held;

    /// <summary>Runs what is still queued, then stops the threads. Cancel the requests first: every front end does when
    /// disposed.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _scheduler.Dispose();
        Blocks.Dispose();
    }
}

/// <summary>One front end's requests on a <see cref="GenerationPool"/>, and the finished ones it alone takes back.</summary>
/// <remarks>
/// Its requests run in its <see cref="Band"/>, by priority (higher sooner), among every lane's. Work runs as
/// <see cref="IStreamingWork"/> does on a <see cref="StreamingScheduler"/>: read, then decode, on one Generation thread,
/// and a cancelled request stops at the next stage edge. All members belong to one owner thread, which takes finished
/// requests with <see cref="TryTakeFinished"/> and ends each with <see cref="Release"/>. Allocates nothing while the
/// pool's requests in flight fit its capacity. Dispose it once its front end ends, after cancelling its requests, so the
/// pool reuses its place.
/// </remarks>
public sealed class GenerationLane : IDisposable
{
    // How far above its scheduler's band a Ladder's coarse rung runs by default (GenerationOptions.CoarseBand): half the
    // room the bands left, so an Assets scheduler's coarse rungs run between Assets and Placement.
    internal const int CoarseRung = 50;

    private readonly GenerationPool _pool;
    private readonly int _lane;
    private bool _disposed;

    internal GenerationLane(GenerationPool pool, int lane, GenerationBand band)
    {
        _pool = pool;
        _lane = lane;
        Band = band;
    }

    /// <summary>The band this lane's requests run in.</summary>
    public GenerationBand Band { get; }

    /// <summary>The pool the lane runs on.</summary>
    public GenerationPool Pool => _pool;

    /// <summary>Queues <paramref name="work"/> in the lane's band.</summary>
    /// <param name="work">The work; the pool keeps it until the request ends.</param>
    /// <param name="priority">Higher runs sooner within the band.</param>
    /// <exception cref="ArgumentOutOfRangeException">The priority is not a finite number.</exception>
    /// <exception cref="ObjectDisposedException">The pool or the lane is disposed.</exception>
    [HotPath]
    public StreamingRequest Enqueue(IStreamingWork work, float priority) => Enqueue(work, priority, (int)Band);

    /// <summary>Queues <paramref name="work"/> in another band than the lane's, such as a forest's nearest Nodes in the
    /// Ground band beside the Surface Chunks they stand on (docs/design/progressive-content.md). Its priority must then be
    /// on that band's scale. It never takes the threads kept for the Ground band's own lanes.</summary>
    /// <param name="work">The work; the pool keeps it until the request ends.</param>
    /// <param name="priority">Higher runs sooner within <paramref name="band"/>.</param>
    /// <param name="band">The band it runs in; it still finishes into this lane.</param>
    /// <exception cref="ArgumentOutOfRangeException">The priority is not a finite number.</exception>
    /// <exception cref="ObjectDisposedException">The pool or the lane is disposed.</exception>
    [HotPath]
    public StreamingRequest Enqueue(IStreamingWork work, float priority, GenerationBand band) => Enqueue(work, priority, (int)band);

    // A request in a band by its number, such as a Ladder's coarse rung (GenerationOptions.CoarseBand).
    [HotPath]
    internal StreamingRequest Enqueue(IStreamingWork work, float priority, int band)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _pool.Scheduler.Enqueue(work, _lane, band, priority);
    }

    /// <summary>Raises or lowers a queued request's priority.</summary>
    /// <returns>False when a thread already picked it, or it ended.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The priority is not a finite number.</exception>
    [HotPath]
    public bool SetPriority(StreamingRequest request, float priority) => _pool.Scheduler.SetPriority(request, band: null, priority);

    // Moves a request to another band as well. One that runs gives way by its new band from then on.
    [HotPath]
    internal bool SetPriority(StreamingRequest request, float priority, int band) => _pool.Scheduler.SetPriority(request, band, priority);

    /// <summary>Cancels a request, so it never finishes; its work's <see cref="IStreamingWork.Cancelled"/> runs once,
    /// now when it is not running, or on its thread at the next stage edge.</summary>
    /// <returns>False when it already ended.</returns>
    [HotPath]
    public bool Cancel(StreamingRequest request) => _pool.Scheduler.Cancel(request);

    /// <summary>Takes one of this lane's finished requests, in the order they finished.</summary>
    /// <exception cref="ObjectDisposedException">The lane is disposed.</exception>
    [HotPath]
    public bool TryTakeFinished(out StreamingRequest request, [NotNullWhen(true)] out IStreamingWork? work)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _pool.Scheduler.TakeFinished(_lane, out request, out work);
    }

    /// <summary>Ends a request taken with <see cref="TryTakeFinished"/>.</summary>
    /// <exception cref="InvalidOperationException">The request was not taken, or already ended.</exception>
    [HotPath]
    public void Release(StreamingRequest request) => _pool.Scheduler.Release(request);

    /// <summary>Gives the lane back to the pool, which reuses it once its last request ended. Cancel its requests
    /// first.</summary>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _pool.Scheduler.RemoveLane(_lane);
        }
    }
}
