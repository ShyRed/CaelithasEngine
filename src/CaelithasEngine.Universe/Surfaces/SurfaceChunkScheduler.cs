using System.Diagnostics.CodeAnalysis;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>Takes built Surface Chunks on the owner thread, such as a renderer that uploads them.</summary>
public interface ISurfaceChunkSink
{
    /// <summary>Takes in one built Surface Chunk, its liquid included (<see cref="SurfaceChunk.Liquid"/>). Copy what is needed: the buffer is reused once this returns.</summary>
    void Integrate(SurfaceChunk chunk);
}

/// <summary>How a <see cref="SurfaceChunkScheduler"/> runs.</summary>
public sealed record SurfaceChunkOptions
{
    /// <summary>Surface Chunks in flight at once, from request to integration: one buffer each.</summary>
    public int Chunks { get; init; } = 64;

    /// <summary>Generation threads, each building one Surface Chunk at a time, when the scheduler makes its own
    /// <see cref="GenerationPool"/>; unused on a shared one.</summary>
    public int Threads { get; init; } = 2;

    /// <summary>The threads' priority when the scheduler makes its own pool: below normal in a game, so they never starve
    /// the tick; normal in tests.</summary>
    public ThreadPriority Priority { get; init; } = ThreadPriority.BelowNormal;

    /// <summary>Owner-thread time one <see cref="SurfaceChunkScheduler.Integrate"/> may spend per Frame; above zero.
    /// The first Surface Chunk of a call always fits.</summary>
    public TimeSpan IntegrationBudget { get; init; } = TimeSpan.FromMilliseconds(1);

    /// <summary>The most Surface Chunks one <see cref="SurfaceChunkScheduler.Integrate"/> takes in.</summary>
    public int MaxIntegrations { get; init; } = 8;
}

/// <summary>
/// The Generation front end for one Surface's Chunks: builds requested Nodes on a <see cref="GenerationPool"/>'s
/// threads, nearest first and ahead of every other band, and hands them to the owner thread within a per-Frame budget.
/// A cancelled Node is never integrated.
/// </summary>
/// <remarks>
/// <para>
/// It runs on one lane of a <see cref="GenerationPool"/> in <see cref="GenerationBand.Ground"/>, so a Surface Chunk runs
/// before any Placement or Assets request, with a request's priority the negated distance: the nearest Node runs first,
/// and a request made again with a new distance moves until a thread picks it. A game passes the host's pool,
/// <c>game.Generation</c>; without one the scheduler makes its own with <see cref="SurfaceChunkOptions.Threads"/>. Building is the request's decode stage; a Surface's <see cref="ISurface.Build"/> is pure, so a worker
/// gets only the Node and a buffer and returns the filled buffer through the scheduler's finished queue.
/// </para>
/// <para>
/// All members belong to one owner thread, typically the render thread: <see cref="Request"/> and <see cref="Cancel"/>
/// as selection changes, then <see cref="Integrate"/> once per Frame. Each request holds one of
/// <see cref="SurfaceChunkOptions.Chunks"/> buffers until it is integrated or cancelled; a cancelled build that is
/// running gives its buffer back when it ends. Requesting, cancelling and integrating allocate nothing.
/// </para>
/// <para>
/// A build that throws is logged once and never integrated, and its Node is not built again: <see cref="Request"/>
/// refuses it until <see cref="Cancel"/> forgets the failure, so a broken Node costs one build, not one per Frame. A
/// sink that throws still gets the buffer back; the exception reaches the caller of <see cref="Integrate"/>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// foreach (var selected in selector.Select(surface, view))
/// {
///     chunks.Request(selected.Node, distance: DistanceTo(selected.Node));
/// }
///
/// chunks.Cancel(nodeNoLongerSelected);
/// chunks.Integrate(tilePool); // at most 1 ms and 8 Surface Chunks
/// </code>
/// </example>
public sealed partial class SurfaceChunkScheduler : IDisposable
{
    private ISurface _surface;
    private IGroundStep? _step;
    private readonly GenerationPool? _ownPool;
    private readonly GenerationLane _streaming;
    private readonly TimeProvider _time;
    private readonly long _budgetTicks;
    private readonly int _maxIntegrations;
    private readonly Dictionary<NodeId, Build> _requested;
    private readonly HashSet<NodeId> _failed = [];
    private readonly ILogger _logger;
    private readonly Build[] _free;
    private readonly Build[] _ending;
    private int _freeCount;
    private int _endingCount;
    private bool _disposed;

    /// <summary>Takes a lane of <paramref name="pool"/> for <paramref name="surface"/>, or makes a pool of its own.</summary>
    /// <param name="surface">The Surface whose Chunks to build.</param>
    /// <param name="options">Buffers, threads of its own pool and the integration budget; the defaults when null.</param>
    /// <param name="time">Measures the integration budget; the system clock when null.</param>
    /// <param name="logger">Hears of builds that throw; nobody when null.</param>
    /// <param name="pool">The pool to build on, such as <c>game.Generation</c>; a pool of its own, disposed with it, when
    /// null.</param>
    /// <exception cref="ArgumentOutOfRangeException">No buffers, no threads, no integrations, or a budget of zero or
    /// less.</exception>
    public SurfaceChunkScheduler(ISurface surface, SurfaceChunkOptions? options = null, TimeProvider? time = null, ILogger? logger = null, GenerationPool? pool = null)
    {
        ArgumentNullException.ThrowIfNull(surface);
        options ??= new SurfaceChunkOptions();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Chunks);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.MaxIntegrations);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.IntegrationBudget, TimeSpan.Zero);
        _surface = surface;
        _logger = logger ?? NullLogger.Instance;
        _time = time ?? TimeProvider.System;
        _budgetTicks = (long)(options.IntegrationBudget.TotalSeconds * _time.TimestampFrequency);
        _maxIntegrations = options.MaxIntegrations;
        _requested = new Dictionary<NodeId, Build>(options.Chunks);
        _free = new Build[options.Chunks];
        _ending = new Build[options.Chunks];
        for (var i = 0; i < options.Chunks; i++)
        {
            _free[_freeCount++] = new Build();
        }

        if (pool is null)
        {
            _ownPool = new GenerationPool(new GenerationPoolOptions { Threads = options.Threads, Priority = options.Priority });
            pool = _ownPool;
        }

        _streaming = pool.AddLane(GenerationBand.Ground);
    }

    /// <summary>The Surface whose Chunks this scheduler builds.</summary>
    public ISurface Surface => _surface;

    /// <summary>Builds another Surface from now on. What is requested already is still built from the last one: cancel the
    /// Nodes that differ.</summary>
    /// <param name="surface">The Surface.</param>
    /// <param name="step">The step that leads to it, while that isn't over: the Nodes that differ are then built with how they
    /// were before (<see cref="SurfaceChunk.IsStep"/>).</param>
    public void Follow(ISurface surface, IGroundStep? step = null)
    {
        ArgumentNullException.ThrowIfNull(surface);
        (_surface, _step) = (surface, step);
        if (step is not null)
        {
            // Other ground: what failed may be built now.
            _failed.Clear();
        }
    }

    /// <summary>The <see cref="SurfaceChunk.GridStep"/> of what is requested from now on, 1 by default.</summary>
    public int GridStep { get; set; } = 1;

    /// <summary>Nodes requested and not yet integrated or cancelled.</summary>
    public int Requested => _requested.Count;

    /// <summary>What the pool holds now, over all its lanes: queued, building, and built but not yet integrated.</summary>
    public StreamingStats Stats => _streaming.Pool.Stats;

    /// <summary>Whether a Node is requested and not yet integrated or cancelled.</summary>
    public bool IsRequested(NodeId node) => _requested.ContainsKey(node);

    /// <summary>Whether a Node's build threw: <see cref="Request"/> refuses it until <see cref="Cancel"/>.</summary>
    public bool HasFailed(NodeId node) => _failed.Contains(node);

    /// <summary>Asks for a Node's Surface Chunk, or moves a pending request to a new distance.</summary>
    /// <param name="node">The Node.</param>
    /// <param name="distance">How far the camera is from it, in metres: nearer builds sooner.</param>
    /// <returns>False when every buffer is taken, so the caller asks again in a later Frame, or when the Node's build
    /// failed.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The distance is not a finite number.</exception>
    /// <exception cref="ObjectDisposedException">The scheduler is disposed.</exception>
    [HotPath]
    public bool Request(NodeId node, double distance)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!double.IsFinite(distance))
        {
            throw new ArgumentOutOfRangeException(nameof(distance), distance, "Expected a finite distance.");
        }

        var priority = (float)-distance;
        if (_requested.TryGetValue(node, out var pending))
        {
            _streaming.SetPriority(pending.Request, priority);
            return true;
        }

        Reclaim();
        if (_freeCount == 0 || _failed.Contains(node))
        {
            return false;
        }

        var build = _free[--_freeCount];
        build.Start(node, _surface, _step, GridStep);
        build.Request = _streaming.Enqueue(build, priority);
        _requested.Add(node, build);
        return true;
    }

    /// <summary>Withdraws a Node's request, so its Surface Chunk is never integrated, or forgets that its build
    /// failed.</summary>
    /// <returns>False when the Node was neither requested nor failed, or was already integrated.</returns>
    [HotPath]
    public bool Cancel(NodeId node)
    {
        if (!_requested.Remove(node, out var build))
        {
            return _failed.Remove(node);
        }

        _streaming.Cancel(build.Request);
        _ending[_endingCount++] = build;
        return true;
    }

    /// <summary>
    /// Hands built Surface Chunks to <paramref name="sink"/>, nearest first among those done, until the integration
    /// budget or the most integrations per call is reached.
    /// </summary>
    /// <returns>How many Surface Chunks the sink took.</returns>
    /// <exception cref="ObjectDisposedException">The scheduler is disposed.</exception>
    [HotPath]
    public int Integrate(ISurfaceChunkSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ObjectDisposedException.ThrowIf(_disposed, this);
        Reclaim();
        var start = _time.GetTimestamp();
        var integrated = 0;
        while (integrated < _maxIntegrations
            && (integrated == 0 || _time.GetTimestamp() - start < _budgetTicks)
            && TryTake(out var request, out var build))
        {
            _requested.Remove(build.Node);
            try
            {
                if (build.Failure is null)
                {
                    integrated++;
                    sink.Integrate(build.Chunk);
                }
                else
                {
                    // Off the hot path: a failure allocates its log entry and its place in the failed set.
                    _failed.Add(build.Node);
                    LogBuildFailed(_logger, build.Failure, build.Node);
                }
            }
            finally
            {
                _streaming.Release(request);
                _free[_freeCount++] = build;
            }
        }

        return integrated;
    }

    /// <summary>Cancels every request, then, on a pool of its own, stops the threads once their builds end. On a shared
    /// pool a build already going ends on its own and gives its buffer back to nobody.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var build in _requested.Values)
        {
            _streaming.Cancel(build.Request);
        }

        _requested.Clear();
        _streaming.Dispose();
        _ownPool?.Dispose();
    }

    private bool TryTake(out StreamingRequest request, [NotNullWhen(true)] out Build? build)
    {
        if (_streaming.TryTakeFinished(out request, out var work))
        {
            build = (Build)work;
            return true;
        }

        build = null;
        return false;
    }

    /// <summary>Returns the buffers of cancelled builds that have ended.</summary>
    private void Reclaim()
    {
        for (var i = _endingCount - 1; i >= 0; i--)
        {
            var build = _ending[i];
            if (build.HasEnded)
            {
                _ending[i] = _ending[--_endingCount];
                _ending[_endingCount] = null!;
                _free[_freeCount++] = build;
            }
        }
    }

    [LoggerMessage(1, LogLevel.Error, "Building the Surface Chunk of {Node} failed; it is not requested again until cancelled")]
    private static partial void LogBuildFailed(ILogger logger, Exception exception, NodeId node);

    /// <summary>One buffer and the Node being built into it.</summary>
    private sealed class Build : IStreamingWork
    {
        private ISurface? _surface;
        private IGroundStep? _step;
        private int _ended;

        public SurfaceChunk Chunk { get; } = new();

        public NodeId Node { get; private set; }

        public StreamingRequest Request { get; set; }

        /// <summary>What <see cref="ISurface.Build"/> threw, if it did: the Node is not integrated.</summary>
        public Exception? Failure { get; private set; }

        /// <summary>A cancelled build has ended, and no thread touches it any more.</summary>
        public bool HasEnded => Volatile.Read(ref _ended) != 0;

        public void Start(NodeId node, ISurface surface, IGroundStep? step, int gridStep)
        {
            Node = node;
            (_surface, _step) = (surface, step);
            Chunk.GridStep = gridStep;
            Failure = null;
            Volatile.Write(ref _ended, 0);
        }

        public void Read()
        {
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "An exception escaping a Streaming thread ends the process; the owner skips the Node instead.")]
        public void Decode()
        {
            try
            {
                if (_step is { } step && step.Differs(Node))
                {
                    Chunk.BuildStep(step, Node);
                    Chunk.BuildClasses(step.After);
                }
                else
                {
                    _surface!.Build(Node, Chunk);
                    Chunk.BuildLiquid(_surface);
                    Chunk.BuildClasses(_surface);
                }

                Chunk.MeasureSparseGrid();
            }
            catch (Exception exception)
            {
                Failure = exception;
            }
        }

        public void Cancelled() => Volatile.Write(ref _ended, 1);
    }
}
