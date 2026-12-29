using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Scatter;

/// <summary>
/// How much of a layer's density holds below steeper ground (<see cref="ScatterBelow"/>), on a grid of each Node's own.
/// </summary>
/// <remarks>
/// A Node's grid is worked out from the ground around that Node alone, in one fixed order. A candidate asks the grid of the
/// Node it lies in, whichever Node is being placed, so both sides of a Node's, a face's or a Bake Region's edge get the same
/// bits, however far uphill the rule looks. Grids are kept from Node to Node, so a caller walking on works out only new ones.
/// Owned by one thread.
/// </remarks>
[Deterministic]
internal sealed class ScatterUphill
{
    // Points of the ground read along a Node's side, less one: every 5 m or closer. A cliff narrower than that may be missed.
    private const int Quads = 16;

    // Points of the grid along a Node's side, less one. The share between them is interpolated.
    private const int Steps = 8;

    private readonly Dictionary<NodeId, ISurface> _surfaces = [];
    private readonly Dictionary<NodeId, Relief> _reliefs = [];
    private readonly Dictionary<(NodeId Node, double Cosine, double Reach), float[]> _shares = [];
    private readonly Stack<Relief> _freeReliefs = [];
    private readonly Stack<float[]> _freeShares = [];

    // The keys of the two above in the order they came, as a dictionary has none.
    private readonly List<NodeId> _reliefNodes = [];
    private readonly List<(NodeId Node, double Cosine, double Reach)> _shareKeys = [];
    private object? _source;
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
    /// <param name="rings">The rings of Nodes that reach spans.</param>
    public double Share(NodeId node, double x, double y, double cosine, double reach, int rings)
    {
        if (!_shares.TryGetValue((node, cosine, reach), out var share))
        {
            share = _freeShares.TryPop(out var free) ? free : new float[(Steps + 1) * (Steps + 1)];
            Work(node, cosine, reach, rings, share);
            _shares.Add((node, cosine, reach), share);
            _shareKeys.Add((node, cosine, reach));
        }

        var i = Math.Min((int)(x * Steps), Steps - 1);
        var j = Math.Min((int)(y * Steps), Steps - 1);
        var (tx, ty) = ((x * Steps) - i, (y * Steps) - j);
        var at = (j * (Steps + 1)) + i;
        var low = share[at] + ((share[at + 1] - share[at]) * tx);
        var high = share[at + Steps + 1] + ((share[at + Steps + 2] - share[at + Steps + 1]) * tx);
        return low + ((high - low) * ty);
    }

    private void Begin(object source, NodeId centre, int rings)
    {
        if (!ReferenceEquals(source, _source))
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
            _source = source;
        }

        _surfaces.Clear();
        (_everywhere, _centre, _rings) = (null, centre, rings);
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

    // The largest share any steeper point that lies higher gives, falling evenly with the distance to it.
    private void Work(NodeId node, double cosine, double reach, int rings, float[] share)
    {
        Array.Clear(share);
        var own = ReliefOf(node);
        for (var dy = -rings; dy <= rings; dy++)
        {
            for (var dx = -rings; dx <= rings; dx++)
            {
                if (!TryNode(node, dx, dy, out var other))
                {
                    continue;
                }

                var relief = ReliefOf(other);
                if (relief.Steepest > cosine)
                {
                    continue;
                }

                for (var q = 0; q < Relief.Count; q++)
                {
                    if (relief.Cosines[q] > cosine)
                    {
                        continue;
                    }

                    for (var j = 0; j <= Steps; j++)
                    {
                        for (var i = 0; i <= Steps; i++)
                        {
                            var p = ((j * (Quads + 1)) + i) * (Quads / Steps);
                            if (relief.Heights[q] <= own.Heights[p])
                            {
                                continue;
                            }

                            var way = relief.Points[q] - own.Points[p];
                            var square = (way.X * way.X) + (way.Y * way.Y) + (way.Z * way.Z);
                            if (square < reach * reach)
                            {
                                var at = (j * (Steps + 1)) + i;
                                share[at] = Math.Max(share[at], (float)(1 - (Math.Sqrt(square) / reach)));
                            }
                        }
                    }
                }
            }
        }
    }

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
            _isAtCorner = !(ScatterUphill.TryNode(centre, -rings, -rings, out _) && ScatterUphill.TryNode(centre, rings, -rings, out _)
                && ScatterUphill.TryNode(centre, -rings, rings, out _) && ScatterUphill.TryNode(centre, rings, rings, out _));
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
                if (!ScatterUphill.TryNode(_centre, (slot % 3) - 1, (slot / 3) - 1, out from))
                {
                    node = default;
                    return false;
                }
            }

            return ScatterUphill.TryNode(from, (index % side) - _rings, (index / side) - _rings, out node);
        }
    }

    private Relief ReliefOf(NodeId node)
    {
        if (_reliefs.TryGetValue(node, out var relief))
        {
            return relief;
        }

        relief = _freeReliefs.TryPop(out var free) ? free : new Relief();
        relief.Read(_everywhere ?? _surfaces[node], node);
        _reliefs.Add(node, relief);
        _reliefNodes.Add(node);
        return relief;
    }

    // A Node's ground as a grid of points: where each lies on the body's sphere, how high, and the cosine of its slope.
    private sealed class Relief
    {
        public const int Count = (Quads + 1) * (Quads + 1);

        public readonly double3[] Points = new double3[Count];
        public readonly double[] Heights = new double[Count];
        public readonly double[] Cosines = new double[Count];

        // The least cosine, so that level Nodes are passed over at once.
        public double Steepest { get; private set; }

        public void Read(ISurface surface, NodeId node)
        {
            Steepest = 1;
            for (var j = 0; j <= Quads; j++)
            {
                for (var i = 0; i <= Quads; i++)
                {
                    var up = CubeSphere.LatticeDirection(node, i, j, Quads);
                    var sample = surface.Sample(up);
                    var at = (j * (Quads + 1)) + i;
                    var cosine = (sample.Normal.X * up.X) + (sample.Normal.Y * up.Y) + (sample.Normal.Z * up.Z);
                    (Points[at], Heights[at], Cosines[at]) = (up * surface.Radius, sample.Height, cosine);
                    Steepest = Math.Min(Steepest, cosine);
                }
            }
        }
    }
}
