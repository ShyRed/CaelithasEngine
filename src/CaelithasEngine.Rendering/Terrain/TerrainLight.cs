using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasEngine.Rendering.Terrain;

// Where finished Light Tiles go: LightPool, or a test's list.
internal interface ILightUploads
{
    // Copies a Light Tile's normals, TerrainLight.Texels of them, for upload into a slot. They are reused once this returns.
    void Write(int slot, ReadOnlySpan<uint> normals);
}

// Which Light Tile a Node is lit by, and how much: Own of its own tile, 0 without one, and Coarser of its parent's. OwnLost and CoarserLost:
// how much of that tile is gone at each edge, by NodeEdges' order, as the Node beside it shows less of its own or has none.
internal readonly record struct NodeLight(int Slot, double Own, double Coarser, float4 OwnLost = default, float4 CoarserLost = default);

// The Light Tiles of one terrain (TerrainOptions.LightTiles): the normals of a drawn Node at half the spacing of its points, for the light alone.
//
// A Node takes each normal from its points on both sides, so what is narrower than some four of them shows in its outline and not in its light: a wall of
// ribs is lit like soap. The finer normals are those of its four children, so a worker builds these and keeps nothing else of them. As that costs four
// times the Node, only ground that says it is rough is asked (ISurface.NodeError against the spacing), after the Node itself is there and in a band
// behind everything that stands on it; and a tile whose light hardly differs is thrown away and not made again while the Node is in use.
//
// No seam where Nodes of two levels meet: at the end of its morph a Node whose parent has a tile is lit by its own points' normals, not its parent's, and
// those are what the parent's tile holds. Where a Node with a tile meets one of its level that shows less of its own, or has none, the
// tile fades to as much along that edge: so both are lit alike there at every moment, also while one comes in.
//
// Owned by the main thread, but for the builds. Allocates nothing once its table has grown to what is in view.
internal sealed partial class TerrainLight : IDisposable
{
    public const int Quads = 2 * SurfaceChunk.Quads;
    public const int Samples = Quads + 1;
    public const int Texels = Samples * Samples;

    // A Node's ground is asked for a tile where its error is more than this share of its points' spacing. Found on seven views of steep mountains: none
    // of the Nodes whose light was off by over 3 degrees lay below 0.3.
    private const double LeastRough = 0.2;

    // A tile stays where its light differs from the Node's by at least this, as a root mean square in radians: 3 degrees.
    private const double LeastGain = 0.05;

    // Whether tiles of a level are worth making is asked of the ground itself: once so many of them have been made, and not one in so many gained, no more
    // of that level are. Its error alone can't tell: on a cratered moon every Node from 42 m between points down to 3 m is rough by it, and none gains.
    private const int Tries = 32;
    private const int OneIn = 16;

    // Tiles being made at once, each some 0.4 MB.
    private const int Builds = 16;

    // How long a tile takes to come in, in seconds, and in Frames at most, for a clock that stands still.
    private const double ComesIn = 0.4;
    private const double ComesInFrames = 60;

    // Nodes remembered, and after how many Frames out of use the rest are forgotten once there are more.
    private const int MostNodes = 4_096;
    private const long Forgotten = 600;

    // Frames to wait once every slot is in use.
    private const int AgainAfter = 60;

    private const int NoSlot = -1;

    private readonly ILightUploads _uploads;
    private readonly GenerationLane _lane;
    private readonly ILogger _logger;
    private readonly int _most;
    private readonly Dictionary<NodeId, Entry> _nodes = new(MostNodes);
    private readonly NodeId[] _slotNode;
    private readonly bool[] _slotTaken;
    private readonly Build[] _free = new Build[Builds];
    private readonly (NodeId Node, double Priority)[] _wanted = new (NodeId, double)[Builds];
    private int _freeCount;
    private int _wantedCount;
    private readonly int[] _tried = new int[NodeId.MaxLevel + 1];
    private readonly int[] _gained = new int[NodeId.MaxLevel + 1];
    private ISurface _surface;
    private IGroundStep? _step;
    private double _toCome;
    private double _clock;
    private bool _shownInFull = true;
    private long _frame;

    // No more are made before this Frame, as there was no room.
    private long _fullUntil;
    private bool _disposed;

    // most: how many it may take in a Frame.
    public TerrainLight(ISurface surface, int slots, int most, ILightUploads uploads, GenerationPool pool, ILogger? logger = null)
    {
        (_surface, _uploads, _most) = (surface, uploads, most);
        _logger = logger ?? NullLogger.Instance;
        _slotNode = new NodeId[slots];
        _slotTaken = new bool[slots];
        for (var i = 0; i < Builds; i++)
        {
            _free[_freeCount++] = new Build();
        }

        // Behind the ground, what stands on it and a Bake: the Node is there, only plainer.
        _lane = pool.AddLane(GenerationBand.Assets);
    }

    // Tiles on the GPU, for tests and the Debug View.
    public int Shown { get; private set; }

    // Tiles being made, and one more while any still comes in: 0 once what is in view has the light it will have.
    public int Making => Builds - _freeCount + (_shownInFull ? 0 : 1);

    // Before a Frame's first Of. A step of the ground (TerrainStreamer.ChangeTo) takes away what no longer fits: a Node that differs loses its tile as its
    // ground goes over, and gets another once it is there.
    [HotPath]
    public void BeginFrame(ISurface surface, IGroundStep? step, double toCome, double clock)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _frame++;
        _wantedCount = 0;
        _shownInFull = true;
        (_clock, _toCome) = (clock, step is null ? 0 : toCome);
        if (ReferenceEquals(step, _step) && (step is not null || ReferenceEquals(surface, _surface)))
        {
            return;
        }

        // The one that was going on is over. Another ground than it led to came while the terrain wasn't drawn: then nothing is sure to fit.
        var next = step?.Before ?? surface;
        if (!ReferenceEquals(next, _surface))
        {
            Forget(ReferenceEquals(_step?.After, next) ? _step : null);
        }

        (_surface, _step) = (next, step);
    }

    // The light of a Node about to be drawn, and asks for its tile, and its parent's, where there is none yet. distance: from the eye, in metres.
    [HotPath]
    public NodeLight Of(in TerrainNode node, double distance)
    {
        var own = Share(node.Node, distance, node.IsStep, out var slot);
        if (node.Coarser is not { } coarser)
        {
            return new NodeLight(slot, own, 0, Lost(node.Node, own));
        }

        // The parent isn't drawn here, but beside: there its tile has to be, or this Node would end its morph in light the other doesn't have.
        var parent = node.Node.Parent;
        var theirs = Share(parent, 2 * distance, coarser.IsStep, out _);
        return new NodeLight(slot, own, theirs, Lost(node.Node, own), Lost(parent, theirs) * Outer(node.Node));
    }

    // 1 for each of a Node's edges that lies on its parent's.
    private static float4 Outer(NodeId node) => new((node.X & 1) == 0 ? 1 : 0, node.X & 1, (node.Y & 1) == 0 ? 1 : 0, node.Y & 1);

    // How much of a Node's tile, of which share shows, is gone at each edge: what the Node across it, in use or the parent of one that is, shows less.
    private float4 Lost(NodeId node, double share)
    {
        if (share <= 0)
        {
            return default;
        }

        return new float4(Across(NodeEdges.MinX), Across(NodeEdges.MaxX), Across(NodeEdges.MinY), Across(NodeEdges.MaxY));

        float Across(NodeEdges edge) => _nodes.TryGetValue(node.Neighbour(edge), out var beside) ? (float)Math.Max(1 - (ShownOf(beside) / share), 0) : 0;
    }

    // How much of a tile has come in.
    private double ShownOf(in Entry entry) => entry.State == State.Shown ? Math.Clamp(Math.Max((_clock - entry.Since) / ComesIn, (_frame - entry.From) / ComesInFrames), 0, 1) : 0;

    // Whether it is worth asking a Surface at all: whether any Node of it may be rough enough for a tile, by its level's error or by its own. No Node is rougher than the one above it.
    public static bool MayGain(ISurface surface)
    {
        for (var face = 0; face < 6; face++)
        {
            for (var level = 0; level < NodeId.MaxLevel; level++)
            {
                if (surface.NodeError(new NodeId(face, 0, 0, 0), level) > LeastRough * DetailView.Spacing(surface.Radius, level))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // After a Frame's last Of: asks for the nearest of what was missing, and takes in what is done.
    [HotPath]
    public void EndFrame(bool integrate, int gridStep)
    {
        var wanted = _wanted.AsSpan(0, _wantedCount);
        wanted.Sort(static (a, b) => a.Priority.CompareTo(b.Priority));
        foreach (var (node, priority) in wanted)
        {
            if (_freeCount == 0)
            {
                break;
            }

            var build = _free[--_freeCount];
            build.Start(node, _surface, gridStep);
            build.Request = _lane.Enqueue(build, (float)-priority);
            CollectionsMarshal.GetValueRefOrAddDefault(_nodes, node, out _).State = State.Asked;
        }

        for (var taken = 0; integrate && taken < _most && _lane.TryTakeFinished(out var request, out var work); taken++)
        {
            var build = (Build)work;
            Take(build);
            _lane.Release(request);
            _free[_freeCount++] = build;
        }

        if (_nodes.Count > MostNodes)
        {
            foreach (var (node, entry) in _nodes)
            {
                if (entry.State is State.Plain or State.Missing && _frame - entry.Used > Forgotten)
                {
                    _nodes.Remove(node);
                }
            }
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _lane.Dispose();
        }
    }

    // How much of a Node's tile shows.
    private double Share(NodeId node, double distance, bool isStep, out int slot)
    {
        slot = NoSlot;
        ref var entry = ref CollectionsMarshal.GetValueRefOrAddDefault(_nodes, node, out var isKnown);
        if (!isKnown)
        {
            entry.Rough = RoughnessOf(node);
            entry.State = entry.Rough > LeastRough ? State.Missing : State.Plain;
        }

        entry.Used = _frame;
        if (entry.State == State.Shown)
        {
            slot = entry.Slot;
            var share = ShownOf(entry);
            _shownInFull &= share >= 1;
            return share * (isStep ? _toCome : 1);
        }

        if (entry.State == State.Missing && _tried[node.Level] >= Tries && _gained[node.Level] * OneIn < _tried[node.Level])
        {
            entry.State = State.Plain;
        }

        if (entry.State == State.Missing && _frame >= _fullUntil && (_step is null || !_step.Differs(node)))
        {
            // The nearest for its size first, and of those as near the roughest.
            Want(node, distance / (DetailView.Spacing(_surface.Radius, node.Level) * entry.Rough));
        }

        return 0;
    }

    // A Node's error in spacings of its points; 0 for one too small to have children.
    private double RoughnessOf(NodeId node) =>
        node.Level < NodeId.MaxLevel ? _surface.NodeError(node, node.Level) / DetailView.Spacing(_surface.Radius, node.Level) : 0;

    // Keeps the best of a Frame's, as many as can be made at once.
    private void Want(NodeId node, double priority)
    {
        var worst = 0;
        for (var i = 0; i < _wantedCount; i++)
        {
            if (_wanted[i].Node == node)
            {
                _wanted[i].Priority = Math.Min(_wanted[i].Priority, priority);
                return;
            }

            worst = _wanted[i].Priority > _wanted[worst].Priority ? i : worst;
        }

        if (_wantedCount < _wanted.Length)
        {
            _wanted[_wantedCount++] = (node, priority);
        }
        else if (priority < _wanted[worst].Priority)
        {
            _wanted[worst] = (node, priority);
        }
    }

    private void Take(Build build)
    {
        ref var entry = ref CollectionsMarshal.GetValueRefOrNullRef(_nodes, build.Node);
        if (System.Runtime.CompilerServices.Unsafe.IsNullRef(ref entry) || entry.State != State.Asked)
        {
            return;
        }

        if (!ReferenceEquals(build.Surface, _surface) || (_step is not null && _step.Differs(build.Node)))
        {
            // Other ground came meanwhile.
            entry.State = State.Missing;
            return;
        }

        if (build.Failure is { } failure)
        {
            LogBuildFailed(_logger, failure, build.Node);
        }

        _tried[build.Node.Level]++;
        _gained[build.Node.Level] += build.Failure is null && build.Gain >= LeastGain ? 1 : 0;
        if (build.Failure is not null || build.Gain < LeastGain)
        {
            entry.State = State.Plain;
            return;
        }

        var slot = TakeSlot();
        if (slot == NoSlot)
        {
            // All are in use.
            (entry.State, _fullUntil) = (State.Missing, _frame + AgainAfter);
            return;
        }

        (entry.State, entry.Slot, entry.Since, entry.From) = (State.Shown, slot, _clock, _frame);
        (_slotNode[slot], _slotTaken[slot]) = (build.Node, true);
        Shown++;
        _shownInFull = false;
        _uploads.Write(slot, build.Normals);
    }

    // A free slot, else that of the Node longest out of use.
    private int TakeSlot()
    {
        var (oldest, used) = (NoSlot, _frame - 1);
        for (var slot = 0; slot < _slotNode.Length; slot++)
        {
            if (!_slotTaken[slot])
            {
                return slot;
            }

            var last = _nodes[_slotNode[slot]].Used;
            (oldest, used) = last < used ? (slot, last) : (oldest, used);
        }

        if (oldest != NoSlot)
        {
            Free(oldest);
            _nodes.Remove(_slotNode[oldest]);
        }

        return oldest;
    }

    private void Free(int slot)
    {
        _slotTaken[slot] = false;
        Shown--;
    }

    // What a step changed, or everything: also what was found plain, as other ground may be rough.
    private void Forget(IGroundStep? step)
    {
        Array.Clear(_tried);
        Array.Clear(_gained);
        foreach (var (node, entry) in _nodes)
        {
            if (step is not null && !step.Differs(node))
            {
                continue;
            }

            if (entry.State == State.Shown)
            {
                Free(entry.Slot);
            }

            // What is being made comes back to nothing.
            _nodes.Remove(node);
        }
    }

    [LoggerMessage(1, LogLevel.Error, "The finer light of {Node} could not be made; it is lit by its own points")]
    private static partial void LogBuildFailed(ILogger logger, Exception exception, NodeId node);

    // Missing: rough, and not asked for yet. Asked: being made. Plain: not rough, or its tile showed nothing new.
    private enum State : byte
    {
        Missing,
        Asked,
        Plain,
        Shown,
    }

    private struct Entry
    {
        public State State;
        public int Slot;
        public double Rough;
        public double Since;
        public long From;
        public long Used;
    }

    // One tile being made on a Generation thread.
    private sealed class Build : IStreamingWork
    {
        private readonly SurfaceChunk _chunk = new();
        private readonly uint[] _normals = new uint[Texels];

        public ReadOnlySpan<uint> Normals => _normals;

        public NodeId Node { get; private set; }

        public ISurface Surface { get; private set; } = null!;

        public StreamingRequest Request { get; set; }

        public Exception? Failure { get; private set; }

        // By how much the Node's own light is off, as a root mean square in radians.
        public double Gain { get; private set; }

        public void Start(NodeId node, ISurface surface, int gridStep)
        {
            (Node, Surface, Failure, Gain) = (node, surface, null, 0);
            _chunk.GridStep = gridStep;
        }

        public void Read()
        {
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "An exception escaping a Streaming thread ends the process; the owner leaves the tile out instead.")]
        public void Decode()
        {
            try
            {
                var (off, count) = (0.0, 0);
                for (var c = 0; c < 4; c++)
                {
                    var child = Node.Child(c);
                    Surface.Build(child, _chunk);
                    var first = ((((int)child.Y & 1) * Samples) + ((int)child.X & 1)) * SurfaceChunk.Quads;
                    var normals = _chunk.Normals;
                    for (var j = 0; j < SurfaceChunk.Samples; j++)
                    {
                        for (var i = 0; i < SurfaceChunk.Samples; i++)
                        {
                            _normals[first + (j * Samples) + i] = Pack(SurfaceChunk.DecodeNormal(normals[SurfaceChunk.IndexOf(i, j)]));
                        }
                    }

                    off += Off(_chunk, ref count);
                }

                Gain = Math.Sqrt(off / count);
            }
            catch (Exception exception)
            {
                Failure = exception;
            }
        }

        public void Cancelled()
        {
        }

        // The squares of the angles between a child's normals and those the Node draws in the same places: half way between two of its points, each
        // from the points beside it.
        private static double Off(SurfaceChunk chunk, ref int count)
        {
            var points = chunk.Points;
            var normals = chunk.Normals;
            var sum = 0.0;
            for (var j = 4; j < SurfaceChunk.Quads - 4; j += 6)
            {
                for (var i = 4; i < SurfaceChunk.Quads - 6; i += 6)
                {
                    var middle = Coarse(points, i, j) + Coarse(points, i + 2, j);
                    var fine = SurfaceChunk.DecodeNormal(normals[SurfaceChunk.IndexOf(i + 1, j)]);
                    sum += Math.Max(2 - (2 * double3.Dot(middle, fine) / middle.Length()), 0);
                    count++;
                }
            }

            return sum;

            static double3 Coarse(Span<double3> points, int i, int j)
            {
                var normal = double3.Cross(
                    points[SurfaceChunk.IndexOf(i + 2, j)] - points[SurfaceChunk.IndexOf(i - 2, j)],
                    points[SurfaceChunk.IndexOf(i, j + 2)] - points[SurfaceChunk.IndexOf(i, j - 2)]);
                return normal * (1 / normal.Length());
            }
        }

        // Ten bits an axis, signed, x lowest: 0.1 degrees, and three times as quick to blend in the shader as SurfaceChunk.EncodeNormal's.
        private static uint Pack(double3 normal) => Bits(normal.X) | (Bits(normal.Y) << 10) | (Bits(normal.Z) << 20);

        private static uint Bits(double value) => (uint)(int)Math.Round(value * 511) & 1023u;
    }
}
