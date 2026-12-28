using System.Diagnostics.CodeAnalysis;
using Brutal.JoltApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Physics;

/// <summary>How far ground is kept to collide with.</summary>
public sealed record GroundColliderOptions
{
    /// <summary>How far around each Character there is ground, in metres. A Surface Chunk is let go once it is half as far
    /// again away.</summary>
    /// <remarks>One takes a worker some 3 ms and 125 KiB, and there are 4 to 9 around somebody at the default. Who moves
    /// fast needs more, so that a chunk is there before they are.</remarks>
    public double Reach { get; init; } = 64;
}

/// <summary>The ground of an Orbital Body in a Physics Scene: a collision mesh for each Surface Chunk around its
/// Characters, which comes and goes with them. From <see cref="PhysicsScene.AddGround(IExactGround, GenerationPool, GroundColliderOptions)"/>.</summary>
/// <remarks>
/// <para>
/// It is made of exact ground only, at the one level that things stand on (<see cref="CubeSphere.ContactLevel"/>), on the
/// Generation pool's threads. It asks nobody to make exact ground: whoever needs some does (<see cref="GroundAhead"/>).
/// </para>
/// <para>
/// Where a chunk isn't there yet a Character is held (<see cref="Footing.Waiting"/>), and nobody walks in, so nobody falls through. Where it never
/// can be, <see cref="StateAt"/> says so.
/// </para>
/// <para>Owned by the scene's thread.</para>
/// </remarks>
public sealed partial class GroundColliders
{
    // The most built at once and the most taken in by one call: more would only wait in a queue of their own.
    private const int MostWorks = 4;

    // Room for the Nodes of one Character's reach. A longer reach than that is refused.
    private const int MostNodes = 256;

    private readonly PhysicsScene _scene;
    private readonly IExactGround _ground;
    private readonly GenerationLane _lane;
    private readonly ILogger _logger;
    private readonly double _reach;
    private readonly int _level;
    private readonly Dictionary<NodeId, Chunk> _chunks = [];
    private readonly HashSet<NodeId> _failed = [];
    private readonly Work[] _works = new Work[MostWorks];
    private bool _isLacking;

    internal GroundColliders(PhysicsScene scene, IExactGround ground, GenerationPool pool, GroundColliderOptions options, ILogger logger)
    {
        _level = Math.Max(CubeSphere.ContactLevel(ground.Radius), ground.CoarsestLevel);
        var side = Math.PI / 2 * ground.Radius / (1L << _level);
        if (!(options.Reach > 0 && options.Reach <= 5 * side))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Reach, $"The reach is above 0 and at most five Surface Chunks, which is {5 * side:F0} m on this body.");
        }

        (_scene, _ground, _reach, _logger) = (scene, ground, options.Reach, logger);
        _lane = pool.AddLane(GenerationBand.Ground);
        for (var i = 0; i < _works.Length; i++)
        {
            _works[i] = new Work();
        }
    }

    /// <summary>How many Surface Chunks can be collided with now.</summary>
    public int Count => _chunks.Count;

    /// <summary><see cref="Readiness.Placed"/> once all ground within reach of every Character is there or never can be, else
    /// <see cref="Readiness.None"/>.</summary>
    public Readiness Readiness => _isLacking || !HasSurveyedAll() ? Readiness.None : Readiness.Placed;

    /// <summary>Whether there is ground to collide with below a position: <see cref="GroundState.Failed"/> where there never
    /// will be, so choose another place.</summary>
    /// <exception cref="ArgumentException">The position is in another frame than the scene.</exception>
    public GroundState StateAt(in UniversePosition position)
    {
        var node = NodeAt(_scene.PlaceOf(position));
        return _chunks.ContainsKey(node) ? GroundState.Exact
            : _failed.Contains(node) || _ground.StateOf(node) == GroundState.Failed ? GroundState.Failed
            : GroundState.Missing;
    }

    internal double Radius => _ground.Radius;

    [HotPath]
    internal bool Carries(double3 place) => _chunks.ContainsKey(NodeAt(place));

    [HotPath]
    internal LiquidSample LiquidAt(double3 place) => _chunks.TryGetValue(NodeAt(place), out var chunk) && chunk.HasLiquid
        ? chunk.Surface.SampleLiquid(place / place.Length())
        : LiquidSample.None;

    /// <summary>Takes in what is built, asks for what is lacking and lets go of what is far from everybody.</summary>
    [HotPath]
    internal void Update()
    {
        for (var i = 0; i < MostWorks && _lane.TryTakeFinished(out var request, out var finished); i++)
        {
            TakeIn((Work)finished);
            _lane.Release(request);
        }

        if (!_isLacking && HasSurveyedAll())
        {
            return;
        }

        _isLacking = false;
        foreach (var character in _scene.Characters)
        {
            character.SurveyedAt = character.Place;
            Survey(character.Place);
        }

        foreach (var (node, chunk) in _chunks)
        {
            if (!IsNear(node, 1.5 * _reach))
            {
                _scene.DestroyBody(chunk.Body);
                _chunks.Remove(node);
            }
        }
    }

    /// <summary>Has the next <see cref="Update"/> look at everything again, as somebody left.</summary>
    internal void LookAgain() => _isLacking = true;

    /// <summary>Puts every chunk's body where it is seen from the scene's new origin.</summary>
    internal void Replace(BodyInterface bodies)
    {
        foreach (var chunk in _chunks.Values)
        {
            bodies.SetPosition(chunk.Body, _scene.ToLocal(chunk.Centre), Activation.DontActivate);
        }
    }

    internal void Dispose()
    {
        foreach (var work in _works)
        {
            if (work.IsBusy)
            {
                _lane.Cancel(work.Request);
            }
        }

        _lane.Dispose();
    }

    // Whether nobody has gone far since their ground was last looked after.
    private bool HasSurveyedAll()
    {
        foreach (var character in _scene.Characters)
        {
            // Not a number before the first time, which isn't below anything.
            if (!(double3.Distance(character.Place, character.SurveyedAt) < _reach / 8))
            {
                return false;
            }
        }

        return true;
    }

    private NodeId NodeAt(double3 place) => CubeSphere.NodeAt(place, _level);

    private bool IsNear(NodeId node, double reach)
    {
        foreach (var character in _scene.Characters)
        {
            if (DistanceTo(node, character.Place) <= reach)
            {
                return true;
            }
        }

        return false;
    }

    // Along the ground, never more than it is: both are looked at on the sphere of the body's radius.
    private double DistanceTo(NodeId node, double3 place) =>
        CubeSphere.Bounds(node, Radius, new HeightRange(0, 0)).DistanceTo(place * (Radius / place.Length()));

    // Goes outward from the Node below a place, so the nearest are asked for first.
    private void Survey(double3 place)
    {
        Span<NodeId> nodes = stackalloc NodeId[MostNodes];
        nodes[0] = NodeAt(place);
        var count = 1;
        for (var next = 0; next < count; next++)
        {
            var node = nodes[next];
            Want(node, DistanceTo(node, place));
            for (var edge = 1; edge <= (int)NodeEdges.MaxY; edge <<= 1)
            {
                var beside = node.Neighbour((NodeEdges)edge);
                if (count < MostNodes && !nodes[..count].Contains(beside) && DistanceTo(beside, place) <= _reach)
                {
                    nodes[count++] = beside;
                }
            }
        }
    }

    // On the scale of the terrain's own requests in this band, which is the distance over a Node's reach: 0 to 1 for what is near and
    // seen, more for the rest. So ground to stand on comes between the near ground to look at, and before all that is far.
    private float Priority(double distance) => (float)-(distance / _reach);

    private void Want(NodeId node, double distance)
    {
        if (_chunks.ContainsKey(node) || _failed.Contains(node) || _ground.StateOf(node) == GroundState.Failed)
        {
            return;
        }

        _isLacking = true;
        Work? free = null;
        foreach (var work in _works)
        {
            if (work.IsBusy && work.Node == node)
            {
                _lane.SetPriority(work.Request, Priority(distance));
                return;
            }

            free = work.IsBusy ? free : work;
        }

        if (free is not null && _ground.StateOf(node) == GroundState.Exact)
        {
            free.Start(node, _ground);
            free.Request = _lane.Enqueue(free, Priority(distance));
        }
    }

    private void TakeIn(Work work)
    {
        var failure = work.Failure;
        if (work.Shape is { } shape)
        {
            using (shape)
            {
                if (IsNear(work.Node, 1.5 * _reach))
                {
                    failure = TryAddChunk(work, shape);
                }
            }
        }

        if (failure is not null)
        {
            // Off the hot path: a failure allocates its log entry and its place in the failed set.
            _failed.Add(work.Node);
            LogFailed(_logger, failure, work.Node);
        }

        work.Clear();
        work.IsBusy = false;
    }

    // A full scene ends like a mesh that can't be made: said once and not tried again.
    private InvalidOperationException? TryAddChunk(Work work, Shape shape)
    {
        try
        {
            var body = _scene.CreateStatic(shape, work.Centre, floatQuat.Identity, Layers.Ground);
            _chunks.Add(work.Node, new Chunk(body, work.Centre, work.Surface!, work.HasLiquid));
            return null;
        }
        catch (InvalidOperationException exception)
        {
            return exception;
        }
    }

    [LoggerMessage(1, LogLevel.Error, "The ground of {Node} can't be collided with: it has no mesh. Characters are held there")]
    private static partial void LogFailed(ILogger logger, Exception exception, NodeId node);

    private readonly record struct Chunk(uint Body, double3 Centre, ISurface Surface, bool HasLiquid);

    /// <summary>One Surface Chunk and its mesh being made, with their buffers.</summary>
    private sealed class Work : IStreamingWork
    {
        private readonly GroundMesh _mesh = new();
        private SurfaceChunk? _chunk;
        private IExactGround? _ground;

        // Both the owner's.
        public bool IsBusy { get; set; }

        public StreamingRequest Request { get; set; }

        public NodeId Node { get; private set; }

        public Shape? Shape { get; private set; }

        public double3 Centre { get; private set; }

        public ISurface? Surface { get; private set; }

        public bool HasLiquid { get; private set; }

        public Exception? Failure { get; private set; }

        public void Start(NodeId node, IExactGround ground) => (IsBusy, Node, _ground) = (true, node, ground);

        // Whoever keeps the Surface keeps its region's memory.
        public void Clear() => (Shape, Surface, Failure, _ground) = (null, null, null, null);

        public void Read()
        {
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "An exception escaping a Generation thread ends the process; the owner holds the Node back instead.")]
        public void Decode()
        {
            try
            {
                if (!_ground!.TryGround(Node, out var surface))
                {
                    // Let go of between the owner's question and now: it asks again.
                    return;
                }

                if (surface.IsForLookingOnly)
                {
                    throw new InvalidOperationException($"The exact ground of {Node} is only for looking at. Its IExactGround must give out ground that never changes.");
                }

                _chunk ??= new SurfaceChunk();
                surface.Build(Node, _chunk);
                HasLiquid = surface.LiquidBounds(Node).Max > surface.Bounds(Node).Min;

                // Last, so that nothing after it can throw and leave it behind.
                Shape = _mesh.Build(_chunk, out var centre);
                (Centre, Surface) = (centre, surface);
            }
            catch (Exception exception)
            {
                Failure = exception;
            }
        }

        // Only when the scene ends: nobody takes the shape any more.
        public void Cancelled()
        {
            Shape?.Dispose();
            Clear();
        }
    }
}

/// <summary>A Surface that is exact everywhere from the start, such as one that isn't baked.</summary>
internal sealed class WholeGround(ISurface surface) : IExactGround
{
    public double Radius => surface.Radius;

    public int CoarsestLevel => 0;

    public GroundState StateOf(NodeId node) => GroundState.Exact;

    public bool TryGround(NodeId node, [NotNullWhen(true)] out ISurface? ground)
    {
        ground = surface;
        return true;
    }
}
