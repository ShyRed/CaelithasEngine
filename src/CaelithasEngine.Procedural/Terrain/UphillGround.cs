using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Terrain;

/// <summary>
/// How near a place lies below steeper ground, from 1 right at its foot down to 0 at a rule's reach, on a grid of each Node's own.
/// </summary>
/// <remarks>
/// <para>
/// What lies there and what covers the ground there ask it alike (<see cref="ScatterBelow"/>, <see cref="SurfaceClass.Below"/>), so
/// stones and gravel lie in the same places.
/// </para>
/// <para>
/// A Node's grid is worked out from the ground around that Node alone. A place asks the grid of the Node it lies in, whichever Node is
/// being made, so both sides of a Node's, a face's or a Bake Region's edge get the same bits, however far uphill the rule looks. Only
/// the points of a grid that are asked for are worked out, and only ground within their reach is read: at every fourth point first, and
/// in full where that comes near the slope the rule asks for. Grids are kept from Node to Node, so a caller walking on works out only new ones. Owned by one thread.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class UphillGround
{
    /// <summary>The farthest a rule may reach, in metres.</summary>
    public const double MaxReach = 200;

    /// <summary>Points of the ground read along a Node's side, less one: every 5 to 8 m where things are placed. A cliff narrower than that
    /// may be missed.</summary>
    public const int Quads = 16;

    /// <summary>Points of a grid along a Node's side, less one, where things are placed. The share between them is interpolated.</summary>
    public const int Steps = 8;

    // How much steeper ground may be between the points looked at first than at any of them. Where things are placed no point lies farther than 7 to
    // 11 m from one of those, and the ground's own detail ends at waves of some 40 m, over a fourth of which a slope hardly turns by that much. It is
    // no proof: against the full reading, 25,600 shares on hills, on a volcano's gullies and on mountains with six times the height differed in none
    // (2026-12-29). Ground with finer detail needs that check again.
    private const double Margin = 15 * (Math.PI / 180);

    // The same for ground under a height, in metres: a shore as steep as rock drops by less from one of those points to the next.
    private const double HeightMargin = 12;

    private static readonly double CosMargin = DetMath.Cos(Margin);
    private static readonly double SinMargin = DetMath.Sin(Margin);

    // From here on a slope less the margin is level ground.
    private static readonly double NoSlope = CosMargin;

    // Nodes kept for Surfaces asked anywhere, before all are let go of.
    private const int Kept = 64;

    private readonly Dictionary<NodeId, ISurface> _surfaces = [];
    private readonly Dictionary<NodeId, Relief> _reliefs = [];
    private readonly Dictionary<(NodeId Node, double Cosine, double Reach, int Steps, double Sea), float[]> _shares = [];
    private readonly Stack<Relief> _freeReliefs = [];
    private readonly Stack<float[]> _freeShares = [];

    // The keys of the two above in the order they came, as a dictionary has none.
    private readonly List<NodeId> _reliefNodes = [];
    private readonly List<(NodeId Node, double Cosine, double Reach, int Steps, double Sea)> _shareKeys = [];

    // Not held, as a thread may keep this for longer than a body lasts.
    private readonly WeakReference<object?> _source = new(null);

    private ISurface? _everywhere;
    private NodeId _centre;
    private int _rings = -1;

    /// <summary>The Node <paramref name="dx"/> columns and <paramref name="dy"/> rows from another, folded across a face edge;
    /// false in the gap past a cube corner.</summary>
    public static bool TryNode(NodeId node, int dx, int dy, out NodeId found)
    {
        var there = CubeLattice.Fold(node.Face, (long)node.X + dx, (long)node.Y + dy, 1L << node.Level, out var face, out var x, out var y, out _);
        found = there ? new NodeId(face, node.Level, (int)x, (int)y) : default;
        return there;
    }

    /// <summary>The rings of Nodes a rule's reach spans, wherever on a body they lie.</summary>
    public static int Rings(double radius, int level, double reach) => (int)Math.Ceiling(reach / LeastSide(radius, level));

    /// <summary>How far from a place, in metres, the ground may lie that a rule reads: its reach and a tile across, half a Node's side at most.</summary>
    public static double Reads(double radius, int level, double reach) => reach + (Math.PI / 4 * radius / (1L << level));

    /// <summary>A Node's side where it is smallest, in metres.</summary>
    public static double LeastSide(double radius, int level)
    {
        var scale = 1.0 / (1L << level);
        return (CubeLattice.MinStretch - (CubeLattice.StretchSlope * 1.5 * scale)) * radius * scale;
    }

    /// <summary>One Surface answers for whatever is asked next, wherever that lies. <see cref="Release"/> it afterwards.</summary>
    public void Use(ISurface surface)
    {
        Begin(surface, default, -1);
        _everywhere = surface;
        if (_reliefNodes.Count > Kept || _shareKeys.Count > Kept)
        {
            Forget();
        }
    }

    /// <summary>One Surface answers for all ground around <paramref name="centre"/>.</summary>
    public void Use(ISurface surface, NodeId centre)
    {
        Begin(surface, centre, -1);
        _everywhere = surface;
    }

    /// <summary>Takes a body's exact ground for so many rings of Nodes around <paramref name="centre"/>; false if some isn't there.</summary>
    public bool TryUse(IExactGround ground, NodeId centre, int rings)
    {
        Begin(ground, centre, rings);
        var around = new Around(centre, rings);
        for (var i = 0; i < around.Count; i++)
        {
            if (around.TryNode(i, out var node))
            {
                if (!ground.TryGround(node, out var surface))
                {
                    Release();
                    return false;
                }

                _surfaces[node] = surface;
            }
        }

        return true;
    }

    /// <summary>No ground is taken until the next one, so that an earlier Node's or body's never answers for it.</summary>
    public void Release()
    {
        _surfaces.Clear();
        (_everywhere, _rings) = (null, -1);
    }

    /// <summary>Before <paramref name="centre"/> is placed: lets go of what lies farther than <paramref name="rings"/> from it.</summary>
    /// <exception cref="InvalidOperationException">Exact ground was taken for another Node or for fewer rings.</exception>
    public void Prepare(NodeId centre, int rings)
    {
        if (_centre != centre || (_everywhere is null && _rings < rings))
        {
            throw new InvalidOperationException("A layer looks uphill past the Nodes around: build its ground with ScatterGround.TryBuild(ground, node, scatter).");
        }

        for (var i = _reliefNodes.Count - 1; i >= 0; i--)
        {
            if (!IsNear(_reliefNodes[i], rings) && _reliefs.Remove(_reliefNodes[i], out var relief))
            {
                _freeReliefs.Push(relief);
                _reliefNodes.RemoveAt(i);
            }
        }

        for (var i = _shareKeys.Count - 1; i >= 0; i--)
        {
            if (!IsNear(_shareKeys[i].Node, 1) && _shares.Remove(_shareKeys[i], out var share))
            {
                _freeShares.Push(share);
                _shareKeys.RemoveAt(i);
            }
        }
    }

    /// <summary>The share of the density at a point of <paramref name="node"/>, from 0 to 1.</summary>
    /// <param name="node">The Node the point lies in.</param>
    /// <param name="x">The point along the Node's own <c>s</c>, from 0 to 1.</param>
    /// <param name="y">The point along <c>t</c>.</param>
    /// <param name="cosine">The cosine of the slope that counts as steeper ground.</param>
    /// <param name="reach">How far from it the share falls to none, in metres.</param>
    /// <param name="rings">The rings of Nodes that reach spans (<see cref="Rings"/>).</param>
    /// <param name="steps">Points of the grid along the Node's side, less one: a power of two up to <see cref="Quads"/>.</param>
    /// <param name="sea">Asks for ground under this height instead of steeper ground above, if it is a number.</param>
    public double Share(NodeId node, double x, double y, double cosine, double reach, int rings, int steps = Steps, double sea = double.NaN)
    {
        if (!_shares.TryGetValue((node, cosine, reach, steps, sea), out var share))
        {
            share = _freeShares.TryPop(out var free) ? free : new float[(Quads + 1) * (Quads + 1)];
            Array.Fill(share, float.NaN);
            _shares.Add((node, cosine, reach, steps, sea), share);
            _shareKeys.Add((node, cosine, reach, steps, sea));
        }

        var i = Math.Min((int)(x * steps), steps - 1);
        var j = Math.Min((int)(y * steps), steps - 1);
        var (tx, ty) = ((x * steps) - i, (y * steps) - j);
        var low = At(i, j) + ((At(i + 1, j) - At(i, j)) * tx);
        var high = At(i, j + 1) + ((At(i + 1, j + 1) - At(i, j + 1)) * tx);
        return low + ((high - low) * ty);

        float At(int column, int row)
        {
            ref var at = ref share[(row * (steps + 1)) + column];
            if (float.IsNaN(at))
            {
                at = Work(node, column * (Quads / steps), row * (Quads / steps), cosine, reach, rings, sea);
            }

            return at;
        }
    }

    private void Begin(object source, NodeId centre, int rings)
    {
        if (!_source.TryGetTarget(out var last) || !ReferenceEquals(source, last))
        {
            Forget();
            _source.SetTarget(source);
        }

        _surfaces.Clear();
        (_everywhere, _centre, _rings) = (null, centre, rings);
    }

    private void Forget()
    {
        foreach (var node in _reliefNodes)
        {
            _freeReliefs.Push(_reliefs[node]);
        }

        foreach (var key in _shareKeys)
        {
            _freeShares.Push(_shares[key]);
        }

        _reliefs.Clear();
        _shares.Clear();
        _reliefNodes.Clear();
        _shareKeys.Clear();
    }

    private bool IsNear(NodeId node, int rings)
    {
        var around = new Around(_centre, rings);
        for (var i = 0; i < around.Count; i++)
        {
            if (around.TryNode(i, out var near) && near == node)
            {
                return true;
            }
        }

        return false;
    }

    // The largest share any steeper point that lies higher gives a point of a Node, falling evenly with the distance to it.
    private float Work(NodeId node, int column, int row, double cosine, double reach, int rings, double sea)
    {
        // The cosine of a slope less steep by the margin.
        var near = cosine >= NoSlope ? 1 : (cosine * CosMargin) + (Math.Sqrt(1 - (cosine * cosine)) * SinMargin);
        var (share, own, height) = (0f, ReliefOf(node), double.NaN);
        var point = CubeSphere.LatticeDirection(node, column, row, Quads) * SurfaceOf(node).Radius;
        for (var dy = -rings; dy <= rings; dy++)
        {
            for (var dx = -rings; dx <= rings; dx++)
            {
                if (!TryNode(node, dx, dy, out var other))
                {
                    continue;
                }

                var (relief, surface) = (ReliefOf(other), SurfaceOf(other));
                for (var tile = 0; tile < Relief.Tiles * Relief.Tiles; tile++)
                {
                    // Not where none of it lies within the reach, or nearer than what gives as much already.
                    var (middle, across) = relief.Rounds[tile];
                    var within = across + (reach * (1 - share));
                    if (Square(middle - point) >= within * within || !(double.IsNaN(sea) ? relief.ComesNear(surface, other, tile, near) : relief.ComesUnder(surface, other, tile, sea + HeightMargin)))
                    {
                        continue;
                    }

                    var (left, right, bottom, top) = Relief.Span(tile);
                    for (var j = bottom; j < top; j++)
                    {
                        for (var i = left; i < right; i++)
                        {
                            var q = relief.Read(surface, other, i, j);
                            var square = Square(relief.Points[q] - point);
                            if (!(square < reach * reach && (double.IsNaN(sea) ? relief.Cosines[q] <= cosine : relief.Heights[q] < sea)))
                            {
                                continue;
                            }

                            if (!double.IsNaN(sea))
                            {
                                share = Math.Max(share, (float)(1 - (Math.Sqrt(square) / reach)));
                                continue;
                            }

                            height = double.IsNaN(height) ? own.Heights[own.Read(SurfaceOf(node), node, column, row)] : height;
                            share = relief.Heights[q] > height ? Math.Max(share, (float)(1 - (Math.Sqrt(square) / reach))) : share;
                        }
                    }
                }
            }
        }

        return share;

        static double Square(double3 way) => (way.X * way.X) + (way.Y * way.Y) + (way.Z * way.Z);
    }

    private ISurface SurfaceOf(NodeId node) => _everywhere ?? _surfaces[node];

    /// <summary>The Nodes whose ground placing one Node reads: so many rings around it, less one around each of its neighbours.</summary>
    /// <remarks>Near a cube corner the rings leave a gap, and some of a neighbour's own rings lie past it: there each neighbour's
    /// are gone through, and some Nodes come more than once.</remarks>
    public readonly struct Around
    {
        private readonly NodeId _centre;
        private readonly int _rings;
        private readonly bool _isAtCorner;

        /// <summary>The Nodes around <paramref name="centre"/>, in so many rings, from 1.</summary>
        public Around(NodeId centre, int rings)
        {
            _isAtCorner = !(UphillGround.TryNode(centre, -rings, -rings, out _) && UphillGround.TryNode(centre, rings, -rings, out _)
                && UphillGround.TryNode(centre, -rings, rings, out _) && UphillGround.TryNode(centre, rings, rings, out _));
            (_centre, _rings) = (centre, _isAtCorner ? rings - 1 : rings);
        }

        /// <summary>How many places to ask <see cref="TryNode"/> for.</summary>
        public int Count => ((2 * _rings) + 1) * ((2 * _rings) + 1) * (_isAtCorner ? 9 : 1);

        /// <summary>The Node at a place from 0; false where there is none.</summary>
        public bool TryNode(int index, out NodeId node)
        {
            var side = (2 * _rings) + 1;
            var from = _centre;
            if (_isAtCorner)
            {
                (var slot, index) = Math.DivRem(index, side * side);
                if (!UphillGround.TryNode(_centre, (slot % 3) - 1, (slot / 3) - 1, out from))
                {
                    node = default;
                    return false;
                }
            }

            return UphillGround.TryNode(from, (index % side) - _rings, (index / side) - _rings, out node);
        }
    }

    private Relief ReliefOf(NodeId node)
    {
        if (_reliefs.TryGetValue(node, out var relief))
        {
            return relief;
        }

        relief = _freeReliefs.TryPop(out var free) ? free : new Relief();
        relief.Clear(node, SurfaceOf(node).Radius);
        _reliefs.Add(node, relief);
        _reliefNodes.Add(node);
        return relief;
    }

    // A Node's ground as a grid of points, each read when it is first asked for: where it lies on the body's sphere, how high, and the cosine of its
    // slope.
    private sealed class Relief
    {
        // Along a Node's side.
        public const int Tiles = 4;

        private const int TileQuads = Quads / Tiles;
        private const int Count = (Quads + 1) * (Quads + 1);

        public readonly double3[] Points = new double3[Count];
        public readonly double[] Heights = new double[Count];

        // NaN for a point that isn't read yet.
        public readonly double[] Cosines = new double[Count];

        // Each tile's middle on the body's sphere, and how far from it all its points lie at most, in metres.
        public readonly (double3 Middle, double Across)[] Rounds = new (double3, double)[Tiles * Tiles];

        // A tile's points: each belongs to one, the Node's last ones to its last tiles.
        public static (int Left, int Right, int Bottom, int Top) Span(int tile)
        {
            var (i, j) = (tile % Tiles, tile / Tiles);
            return (i * TileQuads, ((i + 1) * TileQuads) + (i == Tiles - 1 ? 1 : 0), j * TileQuads, ((j + 1) * TileQuads) + (j == Tiles - 1 ? 1 : 0));
        }

        // For another Node, of which nothing is read yet.
        public void Clear(NodeId node, double radius)
        {
            Array.Fill(Cosines, double.NaN);
            for (var tile = 0; tile < Rounds.Length; tile++)
            {
                Rounds[tile] = Round(node, tile, radius);
            }
        }

        // Whether a tile is as steep as this at its middle or a corner.
        public bool ComesNear(ISurface surface, NodeId node, int tile, double cosine)
        {
            var (i, j) = (tile % Tiles * TileQuads, tile / Tiles * TileQuads);
            return Cosines[Read(surface, node, i + (TileQuads / 2), j + (TileQuads / 2))] <= cosine
                || Cosines[Read(surface, node, i, j)] <= cosine || Cosines[Read(surface, node, i + TileQuads, j)] <= cosine
                || Cosines[Read(surface, node, i, j + TileQuads)] <= cosine || Cosines[Read(surface, node, i + TileQuads, j + TileQuads)] <= cosine;
        }

        // Whether a tile lies under a height at its middle or a corner.
        public bool ComesUnder(ISurface surface, NodeId node, int tile, double height)
        {
            var (i, j) = (tile % Tiles * TileQuads, tile / Tiles * TileQuads);
            return Heights[Read(surface, node, i + (TileQuads / 2), j + (TileQuads / 2))] < height
                || Heights[Read(surface, node, i, j)] < height || Heights[Read(surface, node, i + TileQuads, j)] < height
                || Heights[Read(surface, node, i, j + TileQuads)] < height || Heights[Read(surface, node, i + TileQuads, j + TileQuads)] < height;
        }

        // A point's place in the arrays, read.
        public int Read(ISurface surface, NodeId node, int column, int row)
        {
            var at = (row * (Quads + 1)) + column;
            if (double.IsNaN(Cosines[at]))
            {
                var up = CubeSphere.LatticeDirection(node, column, row, Quads);
                var sample = surface.Sample(up);
                (Points[at], Heights[at]) = (up * surface.Radius, sample.Height);
                Cosines[at] = (sample.Normal.X * up.X) + (sample.Normal.Y * up.Y) + (sample.Normal.Z * up.Z);
            }

            return at;
        }

        private static (double3 Middle, double Across) Round(NodeId node, int tile, double radius)
        {
            var (i, j) = (tile % Tiles * TileQuads, tile / Tiles * TileQuads);
            var middle = CubeSphere.LatticeDirection(node, i + (TileQuads / 2), j + (TileQuads / 2), Quads);
            var square = 0.0;
            for (var corner = 0; corner < 4; corner++)
            {
                var way = CubeSphere.LatticeDirection(node, i + (corner % 2 * TileQuads), j + (corner / 2 * TileQuads), Quads) - middle;
                square = Math.Max(square, (way.X * way.X) + (way.Y * way.Y) + (way.Z * way.Z));
            }

            // A little more, as a large Node's cells are not quite square.
            return (middle * radius, Math.Sqrt(square) * radius * 1.05);
        }
    }
}
