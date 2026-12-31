using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Terrain;

/// <summary>How high the ground lies around a place on average, for what gathers in hollows or is blown off ridges (<see cref="SurfaceClass.Hollow"/>).</summary>
/// <remarks>
/// <para>
/// The ground is read in the middle of each cell of one grid on the body, whose cells are half to all of the reach wide, whatever Node asks. Means are
/// worked out at the cells' corners and blended between. So a place gets the same answer from every Node, large or small, and from both sides of an edge.
/// </para>
/// <para>One reach each. Heights are kept from Node to Node, so a caller walking on reads only new ground. Owned by one thread.</para>
/// </remarks>
[Deterministic]
internal sealed class HollowGround
{
    // Heights before all are let go of. A Node reads some hundred.
    private const int Kept = 4_000;

    // Cells of a Node's side at most, and of what lies around it: a cell is at least half as wide as the reach, less towards a cube's corners.
    private const int MostCells = SurfaceChunk.Quads / 2;
    private const int Around = 4;
    private const int Side = MostCells + (2 * Around);

    // Heights are summed as whole parts of a metre and weights as whole parts of one, so that the order doesn't matter: each face counts its own way.
    private const double Parts = 1 << 10;
    private const double Shares = 1 << 20;

    private readonly double _reach;
    private readonly Dictionary<NodeId, float> _heights = new(Kept * 2);

    // The cells around what is asked for now: their middles and heights, in rows. A height that is NaN isn't read yet, infinity is a gap past a cube's corner.
    private readonly double3[] _middles = new double3[Side * Side];
    private readonly float[] _tops = new float[Side * Side];

    // The means at the corners of the cells in the middle of it; NaN where not worked out yet.
    private readonly double[] _means = new double[(MostCells + 1) * (MostCells + 1)];

    // Not held, as a thread may keep this for longer than a body lasts.
    private readonly WeakReference<object?> _source = new(null);

    private ISurface? _surface;
    private NodeId _first;
    private int _cells;

    public HollowGround(double reach) => _reach = reach;

    /// <summary>How far around a place the mean goes, in metres.</summary>
    public double Reach => _reach;

    /// <summary>The level whose Nodes are the grid's cells for a reach.</summary>
    public static int LevelOf(double radius, double reach)
    {
        var level = 0;
        while (Math.PI / 2 * radius / (1L << level) > reach && level < NodeId.MaxLevel - 1)
        {
            level++;
        }

        return level;
    }

    /// <summary>How far from a place, in metres, the ground may lie that is read for it.</summary>
    public static double Reads(double radius, double reach) => reach + (Math.PI * radius / (1L << LevelOf(radius, reach)));

    /// <summary>How much of its hollows a Node of a level shows: none where fewer than two of its points lie in a cell, all from eight on, and a part in between.</summary>
    /// <param name="cells">The grid's level (<see cref="LevelOf"/>).</param>
    /// <param name="level">The Node's.</param>
    public static double Shown(int cells, int level) => Math.Clamp((Log(MostCells) + 1 - (cells - level)) / 3.0, 0, 1);

    /// <summary>One Surface answers for a Node's ground, whose heights are taken where they are the grid's. <see cref="Release"/> it afterwards.</summary>
    [HotPath]
    public void Use(ISurface surface, NodeId node, SurfaceChunk? chunk = null)
    {
        var level = LevelOf(surface.Radius, _reach);
        var finer = level - node.Level;
        var first = finer >= 0 ? new NodeId(node.Face, level, node.X << finer, node.Y << finer) : new NodeId(node.Face, level, node.X >> -finer, node.Y >> -finer);
        var cells = 1 << Math.Max(0, finer);
        var isSame = _source.TryGetTarget(out var last) && ReferenceEquals(surface, last);
        _surface = surface;
        if (isSame && first == _first && cells == _cells)
        {
            return;
        }

        if (!isSame || _heights.Count > Kept)
        {
            _heights.Clear();
            _source.SetTarget(surface);
        }

        (_first, _cells) = (first, cells);
        _tops.AsSpan().Fill(float.NaN);
        _means.AsSpan().Fill(double.NaN);
        if (chunk is null || finer < 1)
        {
            return;
        }

        var apart = SurfaceChunk.Quads / cells;
        ReadOnlySpan<float> heights = chunk.Heights;
        for (var k = 0; k < cells * cells; k++)
        {
            var (i, j) = (k % cells, k / cells);
            var at = ((j + Around) * Side) + i + Around;
            _tops[at] = heights[SurfaceChunk.IndexOf((i * apart) + (apart / 2), (j * apart) + (apart / 2))];
            _middles[at] = CubeSphere.LatticeDirection(new NodeId(first.Face, first.Level, first.X + i, first.Y + j), 1, 1, 2);
        }
    }

    /// <summary>No ground is taken until the next one, so that it isn't held.</summary>
    public void Release() => _surface = null;

    /// <summary>The mean height of the ground around a place of the Node in use.</summary>
    /// <param name="s">Where on the face, from 0 to 1.</param>
    /// <param name="t">The other way.</param>
    [HotPath]
    public double Mean(double s, double t)
    {
        double across = 1L << _first.Level;
        var (x, y) = ((s * across) - _first.X, (t * across) - _first.Y);
        var (i, j) = (Math.Clamp((int)Math.Floor(x), 0, _cells - 1), Math.Clamp((int)Math.Floor(y), 0, _cells - 1));
        var low = At(i, j) + ((At(i + 1, j) - At(i, j)) * (x - i));
        var high = At(i, j + 1) + ((At(i + 1, j + 1) - At(i, j + 1)) * (x - i));
        return low + ((high - low) * (y - j));
    }

    private static int Log(int powerOfTwo) => System.Numerics.BitOperations.Log2((uint)powerOfTwo);

    private double At(int i, int j)
    {
        ref var mean = ref _means[(j * (MostCells + 1)) + i];
        return double.IsNaN(mean) ? mean = Work(i, j) : mean;
    }

    // The mean at a corner of a cell, of all middles within the reach: the nearer, the more it counts.
    private double Work(int i, int j)
    {
        // The corner as the cell on its lower left has it, or the one on its right at the window's own edge.
        var corner = CubeSphere.LatticeDirection(new NodeId(_first.Face, _first.Level, _first.X + Math.Max(0, i - 1), _first.Y + Math.Max(0, j - 1)), i > 0 ? 1 : 0, j > 0 ? 1 : 0, 1);
        var (sum, weights) = (0L, 0L);
        for (var dy = -Around; dy < Around; dy++)
        {
            for (var dx = -Around; dx < Around; dx++)
            {
                var at = ((j + dy + Around) * Side) + i + dx + Around;
                if (float.IsNaN(_tops[at]))
                {
                    Read(at, i + dx, j + dy);
                }

                if (float.IsPositiveInfinity(_tops[at]))
                {
                    return WorkAtCubeCorner(corner);
                }

                Add(corner, _middles[at], _tops[at], ref sum, ref weights);
            }
        }

        return sum / (Parts * weights);
    }

    // By a corner of the cube some of the ground around lies past two edges, where a face has no cells: there the three faces are gone through in full.
    private double WorkAtCubeCorner(double3 corner)
    {
        var size = 1 << _first.Level;
        var (sum, weights) = (0L, 0L);
        for (var face = 0; face < 6; face++)
        {
            for (var k = 0; k < 16 * Around * Around; k++)
            {
                // A square at each of a face's four corners; those far away are out of reach.
                var (i, j) = (k % (4 * Around), k / (4 * Around));
                var cell = new NodeId(face, _first.Level, i < 2 * Around ? i : size - (4 * Around) + i, j < 2 * Around ? j : size - (4 * Around) + j);
                var middle = CubeSphere.LatticeDirection(cell, 1, 1, 2);
                if (double3.Dot(middle, corner) > 0.9)
                {
                    Add(corner, middle, IsNear(corner, middle) ? HeightOf(cell, middle) : 0, ref sum, ref weights);
                }
            }
        }

        return sum / (Parts * weights);
    }

    private bool IsNear(double3 corner, double3 middle) => NearOf(corner, middle) > 0;

    private double NearOf(double3 corner, double3 middle)
    {
        var scale = _surface!.Radius / _reach;
        var (x, y, z) = ((middle.X - corner.X) * scale, (middle.Y - corner.Y) * scale, (middle.Z - corner.Z) * scale);
        return 1 - ((x * x) + (y * y) + (z * z));
    }

    private void Add(double3 corner, double3 middle, float height, ref long sum, ref long weights)
    {
        var near = NearOf(corner, middle);
        if (near > 0)
        {
            var weight = (long)Math.Round(near * near * Shares);
            sum += weight * (long)Math.Round(height * Parts);
            weights += weight;
        }
    }

    private void Read(int at, int dx, int dy)
    {
        if (!UphillGround.TryNode(_first, dx, dy, out var cell))
        {
            _tops[at] = float.PositiveInfinity;
            return;
        }

        _middles[at] = CubeSphere.LatticeDirection(cell, 1, 1, 2);
        _tops[at] = HeightOf(cell, _middles[at]);
    }

    private float HeightOf(NodeId cell, double3 middle)
    {
        if (!_heights.TryGetValue(cell, out var height))
        {
            height = (float)_surface!.Sample(middle).Height;
            _heights[cell] = height;
        }

        return height;
    }
}
