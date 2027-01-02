using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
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

    /// <summary>What stands on the ground: each chunk brings it along, as one body for each set of layers. Nothing at
    /// first.</summary>
    public IReadOnlyList<IGroundColliderSource> Sources { get; init; } = [];

    /// <summary>How slippery its Surface Classes are: <see cref="GroundFriction.Default"/> at first, <see cref="GroundFriction.Firm"/> for ground that
    /// holds everywhere.</summary>
    /// <remarks>Where the ground has a class that is, a chunk takes a worker about a millisecond more.</remarks>
    public GroundFriction Friction { get; init; } = GroundFriction.Default;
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
    // The most built at once: more would only wait in a queue of their own.
    private const int MostWorks = 4;

    // How far above the ground's exact height whoever it came over is put, in metres: the mesh is flat between its samples. They fall the rest.
    private const double Above = 0.05;

    // How far down something may be that carries who is below the ground, and the ball that feels for it, in metres.
    private const double Deepest = 1_000;
    private const float Foot = 0.1f;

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
    private readonly IGroundColliderSource[] _sources;
    private readonly bool[] _hasSaid;
    private bool _isLacking;

    // Whether chunks may be left that nobody is near.
    private bool _isUntidy;

    internal GroundColliders(PhysicsScene scene, IExactGround ground, GenerationPool pool, GroundColliderOptions options, ILogger logger)
    {
        _level = Math.Max(CubeSphere.ContactLevel(ground.Radius), ground.CoarsestLevel);
        var side = Math.PI / 2 * ground.Radius / (1L << _level);
        if (!(options.Reach > 0 && options.Reach <= 5 * side))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Reach, $"The reach is above 0 and at most five Surface Chunks, which is {5 * side:F0} m on this body.");
        }

        ArgumentNullException.ThrowIfNull(options.Friction);
        (_scene, _ground, _reach, _logger) = (scene, ground, options.Reach, logger);
        _sources = [.. options.Sources];
        _hasSaid = new bool[_sources.Length];
        _lane = pool.AddLane(GenerationBand.Ground);
        for (var i = 0; i < _works.Length; i++)
        {
            _works[i] = new Work(_sources, options.Friction);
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

    /// <summary>How much hold the ground gives below a position, as a coefficient of friction: positive infinity where it holds whatever is asked
    /// (<see cref="GroundFriction"/>), and where there is no ground to collide with yet.</summary>
    /// <remarks>It allocates nothing. For a game's own things on the ground, such as a sledge or a ball.</remarks>
    /// <exception cref="ArgumentException">The position is in another frame than the scene.</exception>
    public double FrictionAt(in UniversePosition position) => 1 / SlipAt(_scene.PlaceOf(position));

    internal double Radius => _ground.Radius;

    // One over the friction below a place: 0 where the ground holds.
    [HotPath]
    internal double SlipAt(double3 place)
    {
        var face = CubeSphere.FaceOf(place, out var s, out var t);
        var size = 1L << _level;
        var (x, y) = ((long)Math.Min(s * size, size - 1), (long)Math.Min(t * size, size - 1));
        return _chunks.TryGetValue(new NodeId(face, _level, (int)x, (int)y), out var chunk) && chunk.Slip is { } slip ? slip.At((s * size) - x, (t * size) - y) : 0;
    }

    [HotPath]
    internal bool Carries(double3 place) => _chunks.ContainsKey(NodeAt(place));

    // For whoever was put somewhere before its ground was there: a place on that ground, if they are below it with nothing under them, as in a mine; else the place itself. Ground is a skin, and
    // below it they would fall for ever.
    [HotPath]
    internal double3 OutOfGround(double3 place, DefaultObjectLayerFilter filter)
    {
        var distance = place.Length();
        if (!_chunks.TryGetValue(NodeAt(place), out var chunk) || !(distance > 0))
        {
            return place;
        }

        var up = place / distance;
        var ground = Radius + chunk.Surface.Sample(up).Height;
        return distance < ground && _scene.FeelDown(place, up, 0, Deepest, Foot, filter) is null ? up * (ground + Above) : place;
    }

    [HotPath]
    internal LiquidSample LiquidAt(double3 place) => _chunks.TryGetValue(NodeAt(place), out var chunk) && chunk.HasLiquid
        ? chunk.Surface.SampleLiquid(place / place.Length())
        : LiquidSample.None;

    /// <summary>Takes in what is built, asks for what is lacking and lets go of what is far from everybody.</summary>
    /// <remarks>At most one chunk comes and one goes in a call: that is a body or a few each, whatever stands on it, but Jolt frees all
    /// of a forest's shapes at once. In a second that is still sixty chunks.</remarks>
    [HotPath]
    internal void Update()
    {
        if (_lane.TryTakeFinished(out var request, out var finished))
        {
            TakeIn((Work)finished);
            _lane.Release(request);
        }

        if (_isLacking || !HasSurveyedAll())
        {
            SurveyAll();
        }

        if (_isUntidy)
        {
            LetOneGo();
        }
    }

    private void SurveyAll()
    {
        (_isLacking, _isUntidy) = (false, true);
        foreach (var character in _scene.Characters)
        {
            character.SurveyedAt = character.Place;
            Survey(character.Place);
        }

        foreach (var body in _scene.LongBodies)
        {
            body.SurveyedAt = body.Place;
            Survey(body.Place);
        }
    }

    private void LetOneGo()
    {
        foreach (var (node, chunk) in _chunks)
        {
            if (!IsNear(node, 1.5 * _reach))
            {
                for (var i = 0; i < chunk.Count; i++)
                {
                    _scene.DestroyBody(chunk.Bodies[i]);
                }

                _chunks.Remove(node);
                return;
            }
        }

        _isUntidy = false;
    }

    /// <summary>Has the next <see cref="Update"/> look at everything again, as somebody left.</summary>
    internal void LookAgain() => _isLacking = true;

    /// <summary>Puts every chunk's body where it is seen from the scene's new origin.</summary>
    internal void Replace(BodyInterface bodies)
    {
        foreach (var chunk in _chunks.Values)
        {
            for (var i = 0; i < chunk.Count; i++)
            {
                bodies.SetPosition(chunk.Bodies[i], _scene.ToLocal(chunk.Centre), Activation.DontActivate);
            }
        }
    }

    internal void Dispose()
    {
        foreach (var work in _works)
        {
            if (work.IsBusy)
            {
                // It ends its own shapes, on whichever thread lets go of it.
                _lane.Cancel(work.Request);
            }
            else
            {
                work.Dispose();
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

        foreach (var body in _scene.LongBodies)
        {
            if (!(double3.Distance(body.Place, body.SurveyedAt) < _reach / 8))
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

        foreach (var body in _scene.LongBodies)
        {
            if (DistanceTo(node, body.Place) <= reach)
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

        if (free is not null && _ground.StateOf(node) == GroundState.Exact && AreSourcesReady(node))
        {
            free.Start(node, _ground);
            free.Request = _lane.Enqueue(free, Priority(distance));
        }
    }

    private bool AreSourcesReady(NodeId node)
    {
        foreach (var source in _sources)
        {
            if (source.StateOf(node, _ground) == GroundState.Missing)
            {
                return false;
            }
        }

        return true;
    }

    private void TakeIn(Work work)
    {
        var failure = work.Failure;
        if (failure is null && work.Shape is { } shape && IsNear(work.Node, 1.5 * _reach))
        {
            failure = TryAddChunk(work, shape);
        }

        if (failure is not null)
        {
            // Off the hot path: a failure allocates its log entry and its place in the failed set.
            _failed.Add(work.Node);
            LogFailed(_logger, failure, work.Node);
        }

        if (work.SourceFailure is { } said && !_hasSaid[work.FailedSource])
        {
            _hasSaid[work.FailedSource] = true;
            LogSourceFailed(_logger, said, _sources[work.FailedSource].GetType().Name, work.Node);
        }

        work.Clear();
        work.IsBusy = false;
    }

    // A full scene ends like a mesh that can't be made: said once and not tried again.
    private InvalidOperationException? TryAddChunk(Work work, Shape shape)
    {
        var (bodies, count) = (default(ChunkBodies), 0);
        try
        {
            // Counted only once it is there: what throws has made nothing, and 0 is somebody else's body.
            bodies[count] = _scene.CreateStatic(shape, work.Centre, floatQuat.Identity, Layers.Ground);
            count++;
            foreach (var (things, layers) in work.Things)
            {
                bodies[count] = _scene.CreateStatic(things, work.Centre, floatQuat.Identity, layers);
                count++;
            }

            _chunks.Add(work.Node, new Chunk(bodies, count, work.Centre, work.Surface!, work.HasLiquid, work.Slip));
            return null;
        }
        catch (InvalidOperationException exception)
        {
            // Whole or not at all.
            for (var i = 0; i < count; i++)
            {
                _scene.DestroyBody(bodies[i]);
            }

            return exception;
        }
    }

    [LoggerMessage(1, LogLevel.Error, "The ground of {Node} can't be collided with: it has no mesh. Characters are held there")]
    private static partial void LogFailed(ILogger logger, Exception exception, NodeId node);

    [LoggerMessage(2, LogLevel.Error, "{Source} can't say what stands on {Node}, so nothing of it is in the way there. This is said once")]
    private static partial void LogSourceFailed(ILogger logger, Exception exception, string source, NodeId node);

    // The first body is the ground, the others what stands on it.
    private readonly record struct Chunk(ChunkBodies Bodies, int Count, double3 Centre, ISurface Surface, bool HasLiquid, ChunkSlip? Slip);

    [InlineArray(1 + ChunkColliders.MostLayerSets)]
    private struct ChunkBodies
    {
        private uint _first;
    }

    /// <summary>One Surface Chunk, its mesh and what stands on it being made, with their buffers.</summary>
    private sealed class Work(IGroundColliderSource[] sources, GroundFriction friction) : IStreamingWork
    {
        private readonly GroundMesh _mesh = new();
        private readonly ChunkColliders _colliders = new();
        private readonly (Shape Shape, LayerMask Layers)[] _things = new (Shape, LayerMask)[ChunkColliders.MostLayerSets];
        private int _thingCount;
        private SurfaceChunk? _chunk;
        private IExactGround? _ground;

        // Both the owner's.
        public bool IsBusy { get; set; }

        public StreamingRequest Request { get; set; }

        public NodeId Node { get; private set; }

        public Shape? Shape { get; private set; }

        public ReadOnlySpan<(Shape Shape, LayerMask Layers)> Things => _things.AsSpan(0, _thingCount);

        public Exception? SourceFailure { get; private set; }

        public int FailedSource { get; private set; }

        public double3 Centre { get; private set; }

        public ISurface? Surface { get; private set; }

        public bool HasLiquid { get; private set; }

        public ChunkSlip? Slip { get; private set; }

        public Exception? Failure { get; private set; }

        public void Start(NodeId node, IExactGround ground) => (IsBusy, Node, _ground) = (true, node, ground);

        // Bodies hold on to their shapes themselves. Whoever keeps the Surface keeps its region's memory.
        public void Clear()
        {
            Shape?.Dispose();
            foreach (var (shape, _) in Things)
            {
                shape.Dispose();
            }

            (Shape, Surface, Slip, Failure, SourceFailure, _ground, _thingCount) = (null, null, null, null, null, null, 0);
        }

        public void Dispose()
        {
            Clear();
            _colliders.Dispose();
        }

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

                if (!Collect())
                {
                    return;
                }

                _chunk ??= new SurfaceChunk();
                surface.Build(Node, _chunk);
                HasLiquid = surface.LiquidBounds(Node).Max > surface.Bounds(Node).Min;
                Slip = ChunkSlip.Of(surface, _chunk, friction);

                // Whatever throws from here on, Clear lets go of what is made.
                Shape = _mesh.Build(_chunk, out var centre);
                (Centre, Surface) = (centre, surface);
                _colliders.Build(centre, _things, ref _thingCount);
            }
            catch (Exception exception)
            {
                Failure = exception;
            }
        }

        // Only when the scene ends: nobody takes the shapes any more.
        public void Cancelled() => Dispose();

        // False if a source lacks something after all. One that throws adds nothing, and the others still do.
        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A game's own rule that fails must not end the process, nor hold a Character for ever.")]
        private bool Collect()
        {
            _colliders.CutTo(0);
            for (var i = 0; i < sources.Length; i++)
            {
                var before = _colliders.Count;
                try
                {
                    if (sources[i].StateOf(Node, _ground!) != GroundState.Failed && !sources[i].TryCollect(Node, _ground!, _colliders))
                    {
                        return false;
                    }
                }
                catch (Exception exception)
                {
                    _colliders.CutTo(before);
                    (SourceFailure, FailedSource) = (exception, i);
                }
            }

            return true;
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
