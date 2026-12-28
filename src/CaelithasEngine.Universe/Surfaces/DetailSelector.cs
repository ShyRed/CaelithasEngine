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
/// The result is a pure function of the <see cref="ISurface"/>, the <see cref="DetailView"/> and, on the way through a step
/// (<see cref="Expect"/>), of <see cref="Weight"/>: the
/// selector owns only scratch and a cache of bounds (below), sized once by its capacity, so <see cref="Select"/>
/// allocates nothing. It belongs to one thread.
/// </para>
/// <para>
/// Selection walks the six face quadtrees level by level, so the selected Nodes come out coarsest first. A Node splits
/// while the camera is within its <see cref="DetailView.NodeReach"/>, its level's on ordinary ground, of its bounding sphere
/// (<see cref="CubeSphere.Bounds"/> of the higher of <see cref="ISurface.Bounds"/> and
/// <see cref="ISurface.LiquidBounds"/>, or of the ground alone for a camera under the liquid or a view that
/// <see cref="DetailView.IgnoresLiquid"/>), its level is coarser than
/// <see cref="DetailView.FinestLevel"/> unless its ground is rougher, and all four Nodes of its level beside it exist. That
/// one rule is the balancing pass: a split Node's children then border Nodes at most one level coarser, and a Node held
/// back by it shows up with a coarser edge. An <see cref="IDetailGate"/> may refuse a split too, such as a renderer's
/// for a Node out of view or whose children are not resident; balancing then works as for any Node that does not split.
/// Each Node knows its same-level neighbours, across its edges and its corners, from its parent's, and its corner
/// directions from its parent's, so balancing needs no search and a split costs five new directions.
/// </para>
/// <para>
/// Each selected Node says how far it is on its way to the coarser grid: it morphs by the reach of the Node whose split drew
/// it (<see cref="SelectedNode.MorphEnd"/>), so it is there when that Node takes over. Where two of a level differ in that,
/// their shared edge takes the smaller, by which both are held to their errors.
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
/// only for the Nodes it has not seen. What a Node knows of rougher ground around it is kept beside its sphere. Because <see cref="ISurface"/> is pure, the cache never changes what is selected.
/// </para>
/// </remarks>
[Deterministic]
public sealed class DetailSelector
{
    private const int NoNode = -1;

    // Across a corner of the cube, where three Nodes meet and not four.
    private const int Nowhere = -2;

    private readonly SelectedNode[] _selected;
    private readonly int[] _firstChild;
    private readonly double[] _reach;
    private readonly double[] _start;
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
        _reach = new double[capacity];
        _start = new double[capacity];
        _level = new Level(capacity);
        _next = new Level(capacity);
        _spheres = new SphereCache(capacity);
    }

    /// <summary>The most Nodes one selection returns.</summary>
    public int Capacity { get; }

    /// <summary>Whether the last selection stopped refining because it reached <see cref="Capacity"/>.</summary>
    public bool Truncated { get; private set; }

    /// <summary>Gets ready for a step of the Surface, so that selecting from the ground after it costs hardly more than before:
    /// spheres of Nodes the step doesn't change stay, and <see cref="Warm"/> works out the others ahead of time.
    /// What Nodes know of rougher ground (<see cref="ISurface.NodeError"/>) is asked for anew, now and once the step is over.</summary>
    public void Expect(IGroundStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        _spheres.Expect(step);
    }

    /// <summary>How far the ground is on its way to the one after the expected step, 0 to 1: Nodes and the ground under the
    /// camera are then judged by where they are, between before and after it. Select from the ground before the step meanwhile.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not between 0 and 1.</exception>
    public double Weight
    {
        get;
        set => field = value is >= 0 and <= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "Expected a share between 0 and 1.");
    }

    /// <summary>Works out a Node's bounding sphere for the ground after the expected step. About as much work as one sample
    /// of it. Does nothing without one.</summary>
    [HotPath]
    public void Warm(NodeId node)
    {
        if (_spheres.Expected is not { } surface)
        {
            return;
        }

        ref var sphere = ref _spheres.FindExpected(node, out var found);
        if (!found)
        {
            WorkOut(surface, node, ref sphere);
        }
    }

    private void WorkOut(ISurface surface, NodeId node, ref Entry sphere)
    {
        var heights = SeenHeights(surface, node, surface.Radius);
        (sphere.Centre, sphere.RadiusSquared) = CubeSphere.Sphere(
            CubeSphere.Lattice(node, 0, 0, 1), CubeSphere.Lattice(node, 1, 0, 1), CubeSphere.Lattice(node, 0, 1, 1), CubeSphere.Lattice(node, 1, 1, 1),
            surface.Radius + heights.Min, surface.Radius + heights.Max);
        _spheres.KeepExpected(ref sphere);
    }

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
                _level.Diagonals[(face * 4) + k] = Nowhere;
            }
        }

        var selected = 0;
        var radius = surface.Radius;
        var clearance = view.Clearance(surface, Weight > 0 ? _spheres.Expected : null, Weight);
        var finest = view.FinestLevelAt(surface, clearance);

        // From where to where all Nodes of a level morph, where none is rough: by the reach of the level above.
        var (start, end) = (double.PositiveInfinity, double.PositiveInfinity);
        var isRough = _spheres.IsRough;
        if (isRough)
        {
            _level.MorphStarts.AsSpan(0, count).Fill(start);
            _level.MorphEnds.AsSpan(0, count).Fill(end);
        }

        for (var level = 0; count > 0; level++)
        {
            var reach = level < finest ? view.Reach(surface, level) : 0;
            var splits = DecideSplits(surface, view, gate, isRough ? level < view.MaxLevel : reach > 0, reach, clearance, count, radius);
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
                    _selected[selected++] = isRough ? MixedLeaf(i) : Leaf(i, start, end);
                }
                else
                {
                    AddChildren(i, isRough);
                }
            }

            (_level, _next) = (_next, _level);
            count = children;
            (start, end) = (DetailView.MorphStartOf(reach), reach);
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

    private static NodeCorners Corner(int corner) => (NodeCorners)(1 << corner);

    // The two edges that meet at a corner.
    private static NodeEdges EdgesAt(int corner) => Edge(corner & 1) | Edge(2 + (corner >> 1));

    private static int ChildIndex(NodeId node) => (node.X & 1) | ((node.Y & 1) << 1);

    /// <summary>Marks the Nodes of this level that split, in <see cref="_firstChild"/>, and counts them.</summary>
    private int DecideSplits(ISurface surface, in DetailView view, IDetailGate? gate, bool deeper, double ordinary, double clearance, int count, double radius)
    {
        var splits = 0;
        var ordinaryStart = DetailView.MorphStartOf(ordinary);
        var isRough = _spheres.IsRough;
        var neighbours = _level.Neighbours;
        for (var i = 0; i < count; i++)
        {
            var (reach, start) = (ordinary, ordinaryStart);
            var split = deeper
                && neighbours[i * 4] != NoNode
                && neighbours[(i * 4) + 1] != NoNode
                && neighbours[(i * 4) + 2] != NoNode
                && neighbours[(i * 4) + 3] != NoNode
                && Within(surface, i, radius, view, clearance, ref reach, ref start, out var sphere)
                && (gate is null || gate.MaySplit(_level.Nodes[i], new NodeBounds(sphere.Centre, Math.Sqrt(sphere.RadiusSquared)), reach));
            _firstChild[i] = split ? 0 : NoNode;
            if (isRough)
            {
                (_reach[i], _start[i]) = (reach, start);
            }

            splits += split ? 1 : 0;
        }

        return splits;
    }

    // Whether the camera is nearer than its reach to the Node's bounding sphere: the same sphere as CubeSphere.Bounds, from the
    // Node's cached directions, compared without its square root.
    // reach: its level's, 0 where that splits no Node; then the Node's own, if its ground or that around it is rougher. start: from
    // where its children morph then.
    private bool Within(ISurface surface, int i, double radius, in DetailView view, double clearance, ref double reach, ref double start, out (double3 Centre, double RadiusSquared) within)
    {
        var node = _level.Nodes[i];
        ref var sphere = ref _spheres.Find(node, out var found);
        if (!found)
        {
            // Its sphere waits until it is needed: what doesn't split anyway never needs one.
            sphere.RadiusSquared = double.NaN;
            _spheres.Keep(ref sphere);
        }

        if (_spheres.IsRough)
        {
            if (sphere.Stage != _spheres.Stage)
            {
                sphere.Rough = RoughGround.Of(surface, _spheres.Expected, node);
                sphere.Stage = _spheres.Stage;
            }

            if (sphere.Rough.IsAny)
            {
                var (farther, later) = view.RoughReach(radius, node.Level, sphere.Rough, clearance);
                if (farther > reach)
                {
                    (reach, start) = (farther, later);
                }
            }
        }

        if (reach == 0)
        {
            within = default;
            return false;
        }

        if (double.IsNaN(sphere.RadiusSquared))
        {
            var heights = SeenHeights(surface, node, radius);
            var corners = _level.Corners.AsSpan(i * 4, 4);
            (sphere.Centre, sphere.RadiusSquared) = CubeSphere.Sphere(
                corners[0], corners[1], corners[2], corners[3], radius + heights.Min, radius + heights.Max);
        }

        within = (sphere.Centre, sphere.RadiusSquared);
        if (Weight > 0 && _spheres.Expected is { } next)
        {
            ref var after = ref _spheres.FindExpected(node, out var isThere);
            if (!isThere)
            {
                // Not warmed, as the step doesn't change it, or gone from the cache since.
                if (_spheres.DiffersAhead(node))
                {
                    WorkOut(next, node, ref after);
                }
                else
                {
                    (after.Centre, after.RadiusSquared) = within;
                    _spheres.KeepExpected(ref after);
                }
            }

            // Every point lies between its two places by the same share, and so does a sphere around all of them.
            var radiusBetween = double.Lerp(Math.Sqrt(within.RadiusSquared), Math.Sqrt(after.RadiusSquared), Weight);
            within.Centre += (after.Centre - within.Centre) * Weight;
            within.RadiusSquared = radiusBetween * radiusBetween;
        }

        var beyond = double3.Distance(view.Camera, within.Centre) - reach;
        return beyond <= 0 || beyond * beyond < within.RadiusSquared;
    }

    // What is seen of a Node is the higher of its ground and its liquid, or the ground alone from under the liquid. Over a
    // deep sea that is a thin sphere at its level, not one on the sea floor that the view's edge misses.
    private HeightRange SeenHeights(ISurface surface, NodeId node, double radius)
    {
        var heights = surface.Bounds(node);
        CubeSphere.CheckHeights(heights, radius);
        if (!_spheres.GroundOnly)
        {
            var liquid = surface.LiquidBounds(node);
            heights = new HeightRange(Math.Max(heights.Min, liquid.Min), Math.Max(heights.Max, liquid.Max));
            CubeSphere.CheckHeights(heights, radius);
        }

        return heights;
    }

    private SelectedNode Leaf(int i, double start, double end)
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

        var (coarserCorners, finerCorners) = CornersOf(i, coarser, finer);
        return new SelectedNode(_level.Nodes[i], coarser, finer, start, end, NodeEdges.None, new double4(end), coarserCorners, finerCorners, NodeCorners.None, new double4(end));
    }

    // A corner belongs to all Nodes that meet there. Where one of them is coarser, the others go onto its grid; else where one is finer, that
    // one comes onto theirs and they stay.
    private (NodeCorners Coarser, NodeCorners Finer) CornersOf(int i, NodeEdges coarser, NodeEdges finer)
    {
        var (toCoarser, toFiner) = (NodeCorners.None, NodeCorners.None);
        for (var corner = 0; corner < 4; corner++)
        {
            var edges = EdgesAt(corner);
            var across = _level.Diagonals[(i * 4) + corner];
            if ((coarser & edges) != 0 || across == NoNode)
            {
                toCoarser |= Corner(corner);
            }
            else if ((finer & edges) != 0 || (across >= 0 && _firstChild[across] != NoNode))
            {
                toFiner |= Corner(corner);
            }
        }

        return (toCoarser, toFiner);
    }

    // Where Nodes may be rough, each has its own range.
    private SelectedNode MixedLeaf(int i)
    {
        var coarser = NodeEdges.None;
        var finer = NodeEdges.None;
        var mixed = NodeEdges.None;
        var (start, end) = (_level.MorphStarts[i], _level.MorphEnds[i]);
        var ends = new double4(end);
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
            else if (_level.MorphEnds[neighbour] != end || _level.MorphStarts[neighbour] != start)
            {
                mixed |= Edge(edge);
                ends[edge] = Math.Min(end, _level.MorphEnds[neighbour]);
            }
        }

        var (coarserCorners, finerCorners) = CornersOf(i, coarser, finer);
        var mixedCorners = NodeCorners.None;
        var cornerEnds = new double4(end);
        for (var corner = 0; corner < 4; corner++)
        {
            if (((coarserCorners | finerCorners) & Corner(corner)) != 0)
            {
                continue;
            }

            // All that meet here are of this level.
            Span<int> others = [_level.Neighbours[(i * 4) + (corner & 1)], _level.Neighbours[(i * 4) + 2 + (corner >> 1)], _level.Diagonals[(i * 4) + corner]];
            foreach (var other in others)
            {
                if (other >= 0 && (_level.MorphEnds[other] != end || _level.MorphStarts[other] != start))
                {
                    mixedCorners |= Corner(corner);
                    cornerEnds[corner] = Math.Min(cornerEnds[corner], _level.MorphEnds[other]);
                }
            }
        }

        return new SelectedNode(_level.Nodes[i], coarser, finer, start, end, mixed, ends, coarserCorners, finerCorners, mixedCorners, cornerEnds);
    }

    /// <summary>Adds a split Node's children to the next level, with their directions and same-level neighbours.</summary>
    private void AddChildren(int i, bool isRough)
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
            if (isRough)
            {
                (_next.MorphStarts[k], _next.MorphEnds[k]) = (_start[i], _reach[i]);
            }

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

                _next.Neighbours[(k * 4) + edge] = ChildAcross(node, owner, c, edge);
            }

            for (var corner = 0; corner < 4; corner++)
            {
                _next.Diagonals[(k * 4) + corner] = DiagonalOf(i, c, corner);
            }
        }
    }

    // The child of the split Node `owner` that lies across an edge from node's child c.
    private int ChildAcross(NodeId node, int owner, int c, int edge)
    {
        // On one face the child across differs in the edge's axis bit; across a face edge the axes turn.
        var across = _level.Nodes[owner].Face == node.Face
            ? c ^ (1 << (edge >> 1))
            : ChildIndex(node.ChildUnchecked(c).Neighbour(Edge(edge)));
        return _firstChild[owner] + across;
    }

    // The Node of the next level across a corner of Node i's child c.
    private int DiagonalOf(int i, int c, int corner)
    {
        var differs = c ^ corner;
        if (differs == 3)
        {
            // The parent's middle, where its children meet.
            return _firstChild[i] + corner;
        }

        if (differs != 0)
        {
            // The middle of a parent's edge: across it from the sibling beside.
            var edge = differs == 2 ? c & 1 : 2 + (c >> 1);
            var beside = _level.Neighbours[(i * 4) + edge];
            return beside == NoNode || _firstChild[beside] == NoNode ? NoNode : ChildAcross(_level.Nodes[i], beside, corner, edge);
        }

        var diagonal = _level.Diagonals[(i * 4) + corner];
        if (diagonal < 0 || _firstChild[diagonal] == NoNode)
        {
            return diagonal == Nowhere ? Nowhere : NoNode;
        }

        // The child at the parent's own corner. Another face's axes may lie any way round.
        if (_level.Nodes[diagonal].Face == _level.Nodes[i].Face)
        {
            return _firstChild[diagonal] + (c ^ 3);
        }

        var here = _level.Corners[(i * 4) + corner];
        var (nearest, most) = (0, double.NegativeInfinity);
        for (var q = 0; q < 4; q++)
        {
            var near = double3.Dot(_level.Corners[(diagonal * 4) + q], here);
            (nearest, most) = near > most ? (q, near) : (nearest, most);
        }

        return _firstChild[diagonal] + nearest;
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

        // The step ahead: spheres of the Surface after it have an epoch of their own, which becomes this one's when that
        // Surface is selected from.
        private IGroundStep? _ahead;
        private uint _aheadEpoch;

        // The step behind: what it didn't change is taken over from the epoch before it as it is asked for.
        private IGroundStep? _behind;
        private uint _behindEpoch;
        private uint _lastEpoch;
        private uint _selection;

        public SphereCache(int capacity)
        {
            var sets = (int)BitOperations.RoundUpToPowerOf2((uint)capacity);
            _entries = new Entry[sets * Ways];
            _mask = sets - 1;
        }

        /// <summary>Another number for every Surface and every step ahead of it: what entries know of rougher ground is of this
        /// stage or worked out again.</summary>
        public uint Stage { get; private set; } = 1;

        /// <summary>Whether any Node of the Surface or of the one after the step ahead may be rougher than its level
        /// (<see cref="DetailView.IsRoughAnywhere"/>). Without, nothing is asked of any Node.</summary>
        public bool IsRough { get; private set; }

        /// <summary>Whether this selection's spheres hold the ground alone. Both kinds stay cached side by side, as Views
        /// above and under the liquid may take turns.</summary>
        public bool GroundOnly { get; private set; }

        /// <summary>Starts a selection of <paramref name="surface"/>.</summary>
        public void Begin(ISurface surface, bool groundOnly)
        {
            GroundOnly = groundOnly;
            if (!ReferenceEquals(surface, _surface))
            {
                if (!TryPassStep(surface))
                {
                    (_ahead, _behind, _aheadEpoch, _behindEpoch) = (null, null, 0, 0);
                    _epoch = NextEpoch();
                    _surface = surface;
                    IsRough = DetailView.IsRoughAnywhere(surface);
                    Stage++;
                }
            }

            _selection++;
        }

        /// <summary>The Surface after the step ahead, null without one.</summary>
        public ISurface? Expected => _ahead?.After;

        /// <summary>Keeps spheres of the Surface after a step from now on, beside those of the one before.</summary>
        public void Expect(IGroundStep step)
        {
            // The last step may have ended without a selection since.
            TryPassStep(step.Before);
            _aheadEpoch = NextEpoch();
            _ahead = step;
            IsRough |= DetailView.IsRoughAnywhere(step.After, step.Before);
            Stage++;
        }

        // Goes over to the Surface after the step ahead, if this is it.
        private bool TryPassStep(ISurface surface)
        {
            if (_ahead is null || !ReferenceEquals(surface, _ahead.After) || !ReferenceEquals(_surface, _ahead.Before))
            {
                return false;
            }

            (_behind, _behindEpoch) = (_ahead, _epoch);
            (_epoch, _surface) = (_aheadEpoch, surface);
            (_ahead, _aheadEpoch) = (null, 0);
            IsRough = DetailView.IsRoughAnywhere(surface);
            Stage++;
            return true;
        }

        /// <summary><see cref="Find(NodeId, out bool)"/> among the spheres of the Surface after the step ahead.</summary>
        public ref Entry FindExpected(NodeId node, out bool found) => ref Claim(node, _aheadEpoch, out found);

        /// <summary>Whether the step ahead changes a Node.</summary>
        public bool DiffersAhead(NodeId node) => _ahead!.Differs(node);

        /// <summary><see cref="Keep"/> for an entry of <see cref="FindExpected"/>.</summary>
        public void KeepExpected(ref Entry entry) => entry.Epoch = _aheadEpoch;

        // Epoch 0 marks entries never kept. When the count wraps, entries of old epochs are cleared.
        private uint NextEpoch()
        {
            if (++_lastEpoch == 0)
            {
                Array.Clear(_entries);
                (_epoch, _aheadEpoch, _behindEpoch, _lastEpoch) = (0, 0, 0, 1);
            }

            return _lastEpoch;
        }

        /// <summary>The Node's entry: its sphere if <paramref name="found"/>, otherwise a slot to write it into.</summary>
        public ref Entry Find(NodeId node, out bool found)
        {
            if (_behindEpoch != 0)
            {
                // Looked for first, as claiming a slot could take the very entry.
                var set = SetOf(node);
                for (var way = set; way < set + Ways; way++)
                {
                    ref var entry = ref _entries[way];
                    if (entry.Holds(node, _epoch, GroundOnly))
                    {
                        break;
                    }

                    if (entry.Holds(node, _behindEpoch, GroundOnly))
                    {
                        // Of no use if it differs: then it is never looked at again.
                        entry.Epoch = _behind!.Differs(node) ? 0 : _epoch;
                        break;
                    }
                }
            }

            return ref Claim(node, _epoch, out found);
        }

        private int SetOf(NodeId node)
        {
            var hash = ((ulong)(uint)node.X * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)node.Y * 0xC2B2AE3D27D4EB4FUL)
                ^ ((ulong)((node.Face << 5) | node.Level) * 0x165667B19E3779F9UL);
            return (int)((hash >> 32) & (uint)_mask) * Ways;
        }

        // The Node's entry of an epoch, or one that may go for it.
        private ref Entry Claim(NodeId node, uint epoch, out bool found)
        {
            var set = SetOf(node);
            var victim = set;
            for (var way = set; way < set + Ways; way++)
            {
                ref var entry = ref _entries[way];
                if (entry.Holds(node, epoch, GroundOnly))
                {
                    entry.Used = _selection;
                    found = true;
                    return ref entry;
                }

                // Replace a stale entry, else the one used least recently.
                ref var worst = ref _entries[victim];
                if (IsLive(worst) && (!IsLive(entry) || entry.Used < worst.Used))
                {
                    victim = way;
                }
            }

            // Stale until kept, in case the Surface throws before the sphere is written.
            ref var slot = ref _entries[victim];
            slot.Node = node;
            slot.GroundOnly = GroundOnly;
            slot.Epoch = 0;
            slot.Stage = 0;
            slot.Used = _selection;
            found = false;
            return ref slot;
        }

        private bool IsLive(in Entry entry) => entry.Epoch != 0 && (entry.Epoch == _epoch || entry.Epoch == _aheadEpoch || entry.Epoch == _behindEpoch);

        /// <summary>Marks an entry <see cref="Find(NodeId, out bool)"/> did not find as written.</summary>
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

        /// <summary>NaN until the sphere is worked out.</summary>
        public double RadiusSquared;
        public RoughGround Rough;
        public uint Stage;

        public readonly bool Holds(NodeId node, uint epoch, bool groundOnly) =>
            Epoch == epoch && GroundOnly == groundOnly && Node.X == node.X && Node.Y == node.Y && Node.Face == node.Face && Node.Level == node.Level;
    }

    /// <summary>One level's Nodes: ids, corner directions and same-level neighbour indices.</summary>
    private sealed class Level(int capacity)
    {
        public NodeId[] Nodes { get; } = new NodeId[capacity];

        /// <summary>Where each Node's morph starts.</summary>
        public double[] MorphStarts { get; } = new double[capacity];

        /// <summary>Where each Node's morph ends: the reach of the Node it was split from.</summary>
        public double[] MorphEnds { get; } = new double[capacity];

        /// <summary>Four per Node, by <c>(j &lt;&lt; 1) | i</c> for lattice corner <c>(i, j)</c>.</summary>
        public double3[] Corners { get; } = new double3[capacity * 4];

        /// <summary>Four per Node, by edge bit; <see cref="NoNode"/> where a coarser Node covers that side.</summary>
        public int[] Neighbours { get; } = new int[capacity * 4];

        /// <summary>Four per Node, across each corner; <see cref="NoNode"/> where a coarser Node covers that place, <see cref="Nowhere"/> where
        /// there is none.</summary>
        public int[] Diagonals { get; } = new int[capacity * 4];
    }
}
