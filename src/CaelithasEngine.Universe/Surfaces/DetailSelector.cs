using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>
/// Selects the Nodes to draw for one camera: CDLOD's quadtree selection by screen-space error, balanced so every Node's
/// neighbours are at most one level away.
/// </summary>
/// <remarks>
/// <para>
/// The result is a pure function of the <see cref="ISurface"/> and the <see cref="DetailView"/>: the selector owns only
/// scratch and a cache of bounds (below), sized once by its capacity, so <see cref="Select"/> allocates nothing. It
/// belongs to one thread.
/// </para>
/// <para>
/// Selection walks the six face quadtrees level by level, so the selected Nodes come out coarsest first. A Node splits
/// while the camera is within its level's <see cref="DetailView.Reach"/> of its bounding sphere
/// (<see cref="CubeSphere.Bounds"/> of the higher of <see cref="ISurface.Bounds"/> and
/// <see cref="ISurface.LiquidBounds"/>, or of the ground alone for a camera under the liquid or a view that
/// <see cref="DetailView.IgnoresLiquid"/>), its level is coarser than
/// <see cref="DetailView.FinestLevel"/>, and all four Nodes of its level beside it exist. That
/// one rule is the balancing pass: a split Node's children then border Nodes at most one level coarser, and a Node held
/// back by it shows up with a coarser edge. An <see cref="IDetailGate"/> may refuse a split too, such as a renderer's
/// for a Node out of view or whose children are not resident; balancing then works as for any Node that does not split.
/// Each Node knows its same-level neighbours from its parent's, and its corner
/// directions from its parent's, so balancing needs no search and a split costs five new directions.
/// </para>
/// <para>
/// The selected Nodes always cover the sphere exactly once. Selection does not cull by frustum or horizon; the
/// renderer does. When a level would not fit the capacity, no Node of that level splits and
/// <see cref="Truncated"/> is set.
/// </para>
/// <para>
/// A real Surface's bounds cost about as much as one sample of its ground, and selection asks for thousands. So the
/// selector keeps each Node's bounding sphere between selections, in a four-way set-associative cache of four times its
/// capacity, keyed by Node and dropped when the Surface changes. A camera that moves a little between Frames then pays
/// only for the Nodes it has not seen. Because <see cref="ISurface"/> is pure, the cache never changes what is selected.
/// </para>
/// </remarks>
[Deterministic]
public sealed class DetailSelector
{
    private const int NoNode = -1;

    private readonly SelectedNode[] _selected;
    private readonly int[] _firstChild;
    private readonly SphereCache _spheres;
    private Level _level;
    private Level _next;

    /// <summary>A selector that returns at most <paramref name="capacity"/> Nodes.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is under 6, one Node per face.</exception>
    public DetailSelector(int capacity = 4096)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 6);
        Capacity = capacity;
        _selected = new SelectedNode[capacity];
        _firstChild = new int[capacity];
        _level = new Level(capacity);
        _next = new Level(capacity);
        _spheres = new SphereCache(capacity);
    }

    /// <summary>The most Nodes one selection returns.</summary>
    public int Capacity { get; }

    /// <summary>Whether the last selection stopped refining because it reached <see cref="Capacity"/>.</summary>
    public bool Truncated { get; private set; }

    /// <summary>The Nodes to draw for a view, coarsest level first. Valid until the next call.</summary>
    /// <param name="surface">The Surface whose Nodes to select.</param>
    /// <param name="view">The camera and the error it accepts.</param>
    /// <param name="gate">Decides whether each Node that error would split may split; every such Node may when
    /// null.</param>
    /// <exception cref="ArgumentOutOfRangeException">The view's projection scale or pixel error is not positive, its
    /// finest level is outside 0 to <see cref="NodeId.MaxLevel"/>, or the Surface returned a height range that is empty
    /// or reaches the body's centre.</exception>
    [HotPath]
    public ReadOnlySpan<SelectedNode> Select(ISurface surface, in DetailView view, IDetailGate? gate = null)
    {
        ArgumentNullException.ThrowIfNull(surface);
        if (!(view.ProjectionScale > 0) || !(view.PixelError > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(view), view, "Expected a positive projection scale and pixel error.");
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)view.MaxLevel, (uint)NodeId.MaxLevel, nameof(view));

        Truncated = false;
        _spheres.Begin(surface, view.IgnoresLiquid || Submerged(surface, view.Camera));
        var count = 6;
        for (var face = 0; face < 6; face++)
        {
            var node = new NodeId(face, 0, 0, 0);
            _level.Nodes[face] = node;
            for (var k = 0; k < 4; k++)
            {
                _level.Neighbours[(face * 4) + k] = node.Neighbour(Edge(k)).Face;
                _level.Corners[(face * 4) + k] = CubeSphere.Lattice(node, k & 1, k >> 1, 1);
            }
        }

        var selected = 0;
        var radius = surface.Radius;
        var finest = view.FinestLevel(surface);
        for (var level = 0; count > 0; level++)
        {
            var splits = DecideSplits(surface, view, gate, level, level < finest, count, radius);
            if (selected + count + (3 * splits) > Capacity)
            {
                _firstChild.AsSpan(0, count).Fill(NoNode);
                splits = 0;
                Truncated = true;
            }

            var children = 0;
            for (var i = 0; i < count; i++)
            {
                if (_firstChild[i] != NoNode)
                {
                    _firstChild[i] = children;
                    children += 4;
                }
            }

            for (var i = 0; i < count; i++)
            {
                if (_firstChild[i] == NoNode)
                {
                    _selected[selected++] = Leaf(i);
                }
                else
                {
                    AddChildren(i);
                }
            }

            (_level, _next) = (_next, _level);
            count = children;
        }

        return _selected.AsSpan(0, selected);
    }

    // Whether the camera is under the liquid there: what it sees of a Node is then its ground.
    private static bool Submerged(ISurface surface, double3 camera)
    {
        var length = Math.Sqrt(double3.Dot(camera, camera));
        return length > 0 && surface.SampleLiquid(camera * (1 / length)).Level > length - surface.Radius;
    }

    private static NodeEdges Edge(int edge) => (NodeEdges)(1 << edge);

    private static int ChildIndex(NodeId node) => (node.X & 1) | ((node.Y & 1) << 1);

    /// <summary>Marks the Nodes of this level that split, in <see cref="_firstChild"/>, and counts them.</summary>
    private int DecideSplits(ISurface surface, in DetailView view, IDetailGate? gate, int level, bool deeper, int count, double radius)
    {
        var splits = 0;
        var reach = view.Reach(surface, level);
        var neighbours = _level.Neighbours;
        for (var i = 0; i < count; i++)
        {
            var split = deeper
                && neighbours[i * 4] != NoNode
                && neighbours[(i * 4) + 1] != NoNode
                && neighbours[(i * 4) + 2] != NoNode
                && neighbours[(i * 4) + 3] != NoNode
                && Within(surface, i, radius, view.Camera, reach, out var sphere)
                && (gate is null || gate.MaySplit(_level.Nodes[i], new NodeBounds(sphere.Centre, Math.Sqrt(sphere.RadiusSquared))));
            _firstChild[i] = split ? 0 : NoNode;
            splits += split ? 1 : 0;
        }

        return splits;
    }

    /// <summary>
    /// Whether <paramref name="camera"/> is nearer than <paramref name="reach"/> to the Node's bounding sphere: the same
    /// sphere as <see cref="CubeSphere.Bounds"/>, from the Node's cached directions, compared without its square root.
    /// </summary>
    private bool Within(ISurface surface, int i, double radius, double3 camera, double reach, out Entry within)
    {
        var node = _level.Nodes[i];
        ref var sphere = ref _spheres.Find(node, out var found);
        if (!found)
        {
            var heights = surface.Bounds(node);
            CubeSphere.CheckHeights(heights, radius);

            // What is seen of a Node is the higher of its ground and its liquid, or the ground alone from under the liquid.
            // Over a deep sea that is a thin sphere at its level, not one on the sea floor that the view's edge misses.
            if (!_spheres.GroundOnly)
            {
                var liquid = surface.LiquidBounds(node);
                heights = new HeightRange(Math.Max(heights.Min, liquid.Min), Math.Max(heights.Max, liquid.Max));
                CubeSphere.CheckHeights(heights, radius);
            }

            var corners = _level.Corners.AsSpan(i * 4, 4);
            (sphere.Centre, sphere.RadiusSquared) = CubeSphere.Sphere(
                corners[0], corners[1], corners[2], corners[3], radius + heights.Min, radius + heights.Max);
            _spheres.Keep(ref sphere);
        }

        within = sphere;
        var beyond = double3.Distance(camera, sphere.Centre) - reach;
        return beyond <= 0 || beyond * beyond < sphere.RadiusSquared;
    }

    private SelectedNode Leaf(int i)
    {
        var coarser = NodeEdges.None;
        var finer = NodeEdges.None;
        for (var edge = 0; edge < 4; edge++)
        {
            var neighbour = _level.Neighbours[(i * 4) + edge];
            if (neighbour == NoNode)
            {
                coarser |= Edge(edge);
            }
            else if (_firstChild[neighbour] != NoNode)
            {
                finer |= Edge(edge);
            }
        }

        return new SelectedNode(_level.Nodes[i], coarser, finer);
    }

    /// <summary>Adds a split Node's children to the next level, with their directions and same-level neighbours.</summary>
    private void AddChildren(int i)
    {
        var node = _level.Nodes[i];

        // The parent's 3 by 3 half-grid of directions, row by row: its corners, edge midpoints and centre.
        Span<double3> grid = stackalloc double3[9];
        var corners = _level.Corners.AsSpan(i * 4, 4);
        grid[0] = corners[0];
        grid[1] = CubeSphere.Lattice(node, 1, 0, 2);
        grid[2] = corners[1];
        grid[3] = CubeSphere.Lattice(node, 0, 1, 2);
        grid[4] = CubeSphere.Lattice(node, 1, 1, 2);
        grid[5] = CubeSphere.Lattice(node, 2, 1, 2);
        grid[6] = corners[2];
        grid[7] = CubeSphere.Lattice(node, 1, 2, 2);
        grid[8] = corners[3];

        for (var c = 0; c < 4; c++)
        {
            var child = node.ChildUnchecked(c);
            var k = _firstChild[i] + c;
            var origin = ((c >> 1) * 3) + (c & 1);
            _next.Nodes[k] = child;
            _next.Corners[k * 4] = grid[origin];
            _next.Corners[(k * 4) + 1] = grid[origin + 1];
            _next.Corners[(k * 4) + 2] = grid[origin + 3];
            _next.Corners[(k * 4) + 3] = grid[origin + 4];

            for (var edge = 0; edge < 4; edge++)
            {
                // A child's edge on its parent's edge looks into the parent's neighbour; the others into a sibling.
                var onParentEdge = (edge >> 1) == 0 ? (c & 1) == (edge & 1) : (c >> 1) == (edge & 1);
                var owner = onParentEdge ? _level.Neighbours[(i * 4) + edge] : i;
                if (owner == NoNode || _firstChild[owner] == NoNode)
                {
                    _next.Neighbours[(k * 4) + edge] = NoNode;
                    continue;
                }

                // On one face the child across differs in the edge's axis bit; across a face edge the axes turn.
                var across = _level.Nodes[owner].Face == node.Face
                    ? c ^ (1 << (edge >> 1))
                    : ChildIndex(child.Neighbour(Edge(edge)));
                _next.Neighbours[(k * 4) + edge] = _firstChild[owner] + across;
            }
        }
    }

    /// <summary>
    /// Bounding spheres of Nodes seen in earlier selections of one Surface: four ways per set, the least recently used
    /// replaced. Entries of an earlier Surface are stale by their epoch, so a Surface change clears nothing.
    /// </summary>
    private sealed class SphereCache
    {
        private const int Ways = 4;

        private readonly Entry[] _entries;
        private readonly int _mask;
        private ISurface? _surface;
        private uint _epoch;
        private uint _selection;

        public SphereCache(int capacity)
        {
            var sets = (int)BitOperations.RoundUpToPowerOf2((uint)capacity);
            _entries = new Entry[sets * Ways];
            _mask = sets - 1;
        }

        /// <summary>Whether this selection's spheres hold the ground alone. Both kinds stay cached side by side, as Views
        /// above and under the liquid may take turns.</summary>
        public bool GroundOnly { get; private set; }

        /// <summary>Starts a selection of <paramref name="surface"/>.</summary>
        public void Begin(ISurface surface, bool groundOnly)
        {
            GroundOnly = groundOnly;
            if (!ReferenceEquals(surface, _surface))
            {
                // Epoch 0 marks entries never kept. When the count wraps, entries of old epochs are cleared.
                _surface = surface;
                if (++_epoch == 0)
                {
                    Array.Clear(_entries);
                    _epoch = 1;
                }
            }

            _selection++;
        }

        /// <summary>The Node's entry: its sphere if <paramref name="found"/>, otherwise a slot to write it into.</summary>
        public ref Entry Find(NodeId node, out bool found)
        {
            var hash = ((ulong)(uint)node.X * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)node.Y * 0xC2B2AE3D27D4EB4FUL)
                ^ ((ulong)((node.Face << 5) | node.Level) * 0x165667B19E3779F9UL);
            var set = (int)((hash >> 32) & (uint)_mask) * Ways;
            var victim = set;
            for (var way = set; way < set + Ways; way++)
            {
                ref var entry = ref _entries[way];
                if (entry.Holds(node, _epoch, GroundOnly))
                {
                    entry.Used = _selection;
                    found = true;
                    return ref entry;
                }

                // Replace a stale entry, else the one used least recently.
                ref var worst = ref _entries[victim];
                if (worst.Epoch == _epoch && (entry.Epoch != _epoch || entry.Used < worst.Used))
                {
                    victim = way;
                }
            }

            // Stale until kept, in case the Surface throws before the sphere is written.
            ref var slot = ref _entries[victim];
            slot.Node = node;
            slot.GroundOnly = GroundOnly;
            slot.Epoch = 0;
            slot.Used = _selection;
            found = false;
            return ref slot;
        }

        /// <summary>Marks an entry <see cref="Find"/> did not find as written.</summary>
        public void Keep(ref Entry entry) => entry.Epoch = _epoch;
    }

    /// <summary>One cached Node's bounding sphere.</summary>
    private struct Entry
    {
        public NodeId Node;
        public uint Epoch;
        public uint Used;
        public bool GroundOnly;
        public double3 Centre;
        public double RadiusSquared;

        public readonly bool Holds(NodeId node, uint epoch, bool groundOnly) =>
            Epoch == epoch && GroundOnly == groundOnly && Node.X == node.X && Node.Y == node.Y && Node.Face == node.Face && Node.Level == node.Level;
    }

    /// <summary>One level's Nodes: ids, corner directions and same-level neighbour indices.</summary>
    private sealed class Level(int capacity)
    {
        public NodeId[] Nodes { get; } = new NodeId[capacity];

        /// <summary>Four per Node, by <c>(j &lt;&lt; 1) | i</c> for lattice corner <c>(i, j)</c>.</summary>
        public double3[] Corners { get; } = new double3[capacity * 4];

        /// <summary>Four per Node, by edge bit; <see cref="NoNode"/> where a coarser Node covers that side.</summary>
        public int[] Neighbours { get; } = new int[capacity * 4];
    }
}
