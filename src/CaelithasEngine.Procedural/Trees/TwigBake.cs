using System.Numerics;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Leaves;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>
/// Bakes twigs orthographically into the 2 × 2 Leaf Cluster atlas on the CPU: each leaf a bent, folded strip textured by
/// its leaf from the Leaf Generator's atlas, each needle a strip turned to the front, each shoot a tapered cylinder.
/// </summary>
/// <remarks>
/// <para>
/// Per cell, a depth buffer at two samples a texel each way (one above 512 texels a cell) keeps the nearest leaf's
/// fragment, the product of every leaf's transparency for coverage, and the count of leaves over each sample. A leaf
/// that shows less than <see cref="TwigRecipe.DropBelow"/> of itself is dropped and the cell drawn again, as SpeedTree's
/// overlap removal does. The resolve averages the samples: the face that shows (upper or lower), a normal unified
/// towards an outward dome with each leaf's own and its veins a little, thickness and transmittance through every
/// layer, then occlusion from the depth (horizons within 2.5 cm, and depth below the twig's front), and dilates the
/// colours into the cell's empty texels.
/// </para>
/// <para>
/// Edges follow a fixed tie rule, so a sample on an edge two triangles share is drawn once. Only exact arithmetic is
/// used: Preview's checked-in previews match on every OS.
/// </para>
/// </remarks>
[VisualOutput]
internal sealed class TwigBake
{
    // Rows along a leaf's strip, and a needle's; two columns either side of the midrib.
    private const int LeafRows = 8;
    private const int NeedleRows = 2;

    // Occlusion: horizons within this many metres, in eight directions of six steps; depth below the twig's front over
    // this share of the card's side darkens by DepthShade.
    private const double HorizonReach = 0.025;
    private const double DepthSpan = 0.08;
    private const double DepthShade = 0.3;

    private static ReadOnlySpan<double> DirectionsX => [1, 0.7071067811865476, 0, -0.7071067811865476, -1, -0.7071067811865476, 0, 0.7071067811865476];

    private static ReadOnlySpan<double> DirectionsY => [0, 0.7071067811865476, 1, 0.7071067811865476, 0, -0.7071067811865476, -1, -0.7071067811865476];

    private readonly TwigRecipe _recipe;
    private readonly LeafBundle _leaves;
    private readonly LeafCell[] _cells;
    private readonly double3 _meanThrough;
    private readonly double _cosFold;
    private readonly double _sinFold;
    private readonly double _tanBulge;
    private readonly int _cellPx;
    private readonly int _ss;
    private readonly int _n;
    private readonly double _gutter;

    // The samples inside the gutter: from _inner to _n - 1 - _inner each way.
    private readonly int _inner;

    // The samples of one cell.
    private readonly float[] _depth;
    private readonly int[] _top;
    private readonly float[] _u;
    private readonly float[] _v;
    private readonly float[] _nx;
    private readonly float[] _ny;
    private readonly float[] _nz;
    private readonly float[] _clear;
    private readonly byte[] _layers;

    // The strips' vertices, one cell's at a time.
    private readonly List<Vertex> _vertices = [];

    // The cell's texels, for occlusion.
    private readonly double[] _texelDepth;
    private readonly bool[] _filled;

    private TwigBake(in TwigRecipe recipe, LeafBundle leaves)
    {
        _recipe = recipe;
        _leaves = leaves;
        _cells = new LeafCell[leaves.Leaves.Count];
        for (var c = 0; c < _cells.Length; c++)
        {
            _cells[c] = LeafCell.Of(leaves, c);
        }

        _meanThrough = MeanThrough(leaves);
        (_cosFold, _sinFold) = (DetMath.Cos(recipe.Fold), DetMath.Sin(recipe.Fold));
        _tanBulge = DetMath.Sin(recipe.Bulge) / DetMath.Cos(recipe.Bulge);
        _cellPx = recipe.Size / 2;
        _ss = _cellPx <= 512 ? 2 : 1;
        _n = _cellPx * _ss;
        _gutter = recipe.Side / 64;
        _inner = (int)Math.Ceiling(_n / 64.0);
        var samples = _n * _n;
        _depth = new float[samples];
        _top = new int[samples];
        _u = new float[samples];
        _v = new float[samples];
        _nx = new float[samples];
        _ny = new float[samples];
        _nz = new float[samples];
        _clear = new float[samples];
        _layers = new byte[samples];
        _texelDepth = new double[_cellPx * _cellPx];
        _filled = new bool[_cellPx * _cellPx];
    }

    /// <summary>Grows and bakes the four cells of <paramref name="recipe"/>'s atlas.</summary>
    public static TwigBundle Draw(in TwigRecipe recipe, in GenContext context)
    {
        var leafSize = Math.Clamp(recipe.Size, 64, 1024);
        var leaves = new LeafGenerator().Generate(
            recipe.Leaves with { Seed = recipe.Seed.At(7), Size = leafSize, Cells = TwigGrowth.LeafCells }, context);
        var bake = new TwigBake(recipe, leaves);
        var size = recipe.Size;
        var maps = new Maps(size);
        var shapes = new TwigShape[4];
        var height = recipe.Side - (2 * bake._gutter);
        for (var cell = 0; cell < 4; cell++)
        {
            context.ThrowIfCancelled();
            var growth = TwigGrowth.Grow(recipe, recipe.Seed.At((ulong)cell), cell == 3 ? recipe.Fan : 1, height);
            shapes[cell] = bake.Cell(growth, maps, cell, context);
        }

        return new TwigBundle(size, maps.Albedo, maps.Normal, maps.Height, maps.Occlusion, maps.Roughness, maps.Thickness, maps.Transmittance, shapes);
    }

    // One cell: lays out the strips, fits the twig, draws it (twice if leaves drop), resolves, shades and dilates.
    private TwigShape Cell(TwigGrowth growth, Maps maps, int cell, in GenContext context)
    {
        var leaves = growth.Leaves;
        var stems = growth.Stems;
        var strips = new Strip[leaves.Count];
        var capacity = 0;
        foreach (var leaf in leaves)
        {
            capacity += 3 * ((leaf.Needle ? NeedleRows : LeafRows) + 1);
        }

        var vertices = _vertices;
        vertices.Clear();
        if (vertices.Capacity < capacity)
        {
            // Exactly: a dense cell's are tens of MB, which EnsureCapacity could double.
            vertices.Capacity = capacity;
        }

        for (var i = 0; i < leaves.Count; i++)
        {
            strips[i] = leaves[i].Needle ? LayNeedle(leaves[i], vertices) : Lay(leaves[i], vertices);
        }

        // Fit: shrink about the base until the twig is inside the cell's gutter, and lift it if anything hangs below.
        var (minY, maxY, wide) = (0.0, 0.0, 0.0);
        foreach (var v in vertices)
        {
            (minY, maxY, wide) = (Math.Min(minY, v.Y), Math.Max(maxY, v.Y), Math.Max(wide, Math.Abs(v.X)));
        }

        // A shoot's round end below the base is cut at the gutter, so it does not lift the twig.
        foreach (var s in stems)
        {
            var r = Math.Max(s.RadiusA, s.RadiusB);
            minY = Math.Min(minY, Math.Min(s.A.Y, s.B.Y));
            maxY = Math.Max(maxY, Math.Max(s.A.Y, s.B.Y) + r);
            wide = Math.Max(wide, Math.Max(Math.Abs(s.A.X), Math.Abs(s.B.X)) + r);
        }

        var side = _recipe.Side;
        var fit = Math.Min(1, Math.Min(((0.5 * side) - _gutter) / Math.Max(wide, 1e-9), (side - (2 * _gutter)) / Math.Max(maxY - minY, 1e-9)));
        var lift = -minY;
        var stemList = new List<TwigStem>(stems);
        if (lift > 0)
        {
            var first = stems[0];
            stemList.Add(new TwigStem(new TwigVec(0, -lift, 0), first.A, first.RadiusA, first.RadiusA, first.AgeA, first.AgeA));
        }

        // To samples: x and y from metres, z in the same units so depths and normals compare.
        var toSample = fit * _n / side;
        var placed = CollectionsMarshal.AsSpan(vertices);
        foreach (ref var v in placed)
        {
            v = v with { X = SampleX(v.X, toSample), Y = SampleY(v.Y + lift, toSample), Z = v.Z * toSample };
        }

        var shoots = new Stem[stemList.Count];
        for (var i = 0; i < shoots.Length; i++)
        {
            var s = stemList[i];
            shoots[i] = new Stem(
                SampleX(s.A.X, toSample), SampleY(s.A.Y + lift, toSample), s.A.Z * toSample, SampleX(s.B.X, toSample), SampleY(s.B.Y + lift, toSample), s.B.Z * toSample,
                s.RadiusA * toSample, s.RadiusB * toSample, s.AgeA, s.AgeB);
        }

        // Draw; drop the leaves that hardly show and draw again.
        var drawn = new int[leaves.Count];
        var visible = new int[leaves.Count];
        var shown = new uint[leaves.Count];
        for (var i = 0; i < leaves.Count; i++)
        {
            shown[i] = strips[i].Drawn ? uint.MaxValue >> (32 - (4 * strips[i].Rows)) : 0;
        }

        Draw(placed, strips, shoots, shown, drawn, context);
        Count(visible);
        var drops = 0;
        for (var i = 0; i < leaves.Count; i++)
        {
            if (strips[i].Drawn && drawn[i] > 0 && visible[i] < _recipe.DropBelow * drawn[i])
            {
                shown[i] = 0;
                drops++;
            }
        }

        if (drops > 0)
        {
            Array.Clear(drawn);
            Draw(placed, strips, shoots, shown, drawn, context);
        }

        context.ThrowIfCancelled();
        var (coverage, layers) = Resolve(maps, cell, strips);
        Shade(maps, cell);
        Dilate(maps, cell);
        return new TwigShape(leaves.Count, drops, growth.Shoots, growth.ShootLength, coverage, layers, fit);

        double SampleX(double x, double scale) => (x * scale) + (0.5 * _n);

        double SampleY(double y, double scale) => _n - (((y * scale) + (_gutter * _n / side)));
    }

    // A leaf's strip, rows along its midrib and three columns: its left edge, its midrib and its right edge, over the
    // box of its outline in the leaf atlas. A leaf bends down towards its tip and folds along its midrib.
    private Strip Lay(in TwigLeaf leaf, List<Vertex> vertices)
    {
        var cell = _cells[leaf.Cell];
        var metres = cell.MetresPerUnit * leaf.Scale;
        var forward = leaf.Forward;
        var up = leaf.Up;
        var across = TwigVec.Cross(forward, up);
        var start = vertices.Count;
        var length = Math.Max((cell.BaseV - cell.Top) * metres, 1e-9);
        var position = leaf.Base;
        var b = 0.0;
        TwigVec point0;
        Span<double> columns = [cell.Left, cell.BaseU, cell.Right];
        for (var k = 0; k <= LeafRows; k++)
        {
            var v = cell.Bottom + ((cell.Top - cell.Bottom) * k / LeafRows);
            var along = (cell.BaseV - v) * metres;
            TwigVec normal;
            if (along <= 0)
            {
                // Below the petiole's base: straight back along the petiole.
                point0 = leaf.Base + (forward * along);
                normal = up;
            }
            else
            {
                // Along the bending midrib from the last row at or above the base.
                var from = Math.Max(b, 0);
                var middle = Bend(0.5 * (from + along), length, leaf.Droop);
                position += ((forward * DetMath.Cos(middle)) - (up * DetMath.Sin(middle))) * (along - from);
                var angle = Bend(along, length, leaf.Droop);
                normal = (up * DetMath.Cos(angle)) + (forward * DetMath.Sin(angle));
                point0 = position;
                b = along;
            }

            foreach (var u in columns)
            {
                var a = (u - cell.BaseU) * metres;
                var point = point0 + (across * (a * _cosFold)) + (normal * (Math.Abs(a) * _sinFold));
                var n = a < 0 ? (normal * _cosFold) + (across * _sinFold) : a > 0 ? (normal * _cosFold) - (across * _sinFold) : normal;
                vertices.Add(new Vertex(point.X, point.Y, point.Z, u, v, n.X, n.Y, n.Z));
            }
        }

        return new Strip(start, LeafRows, true, across, forward);
    }

    // A needle's strip: rows and columns as a leaf's, but turned about its own axis to face the front and straight, so
    // every row has the same three normals.
    private Strip LayNeedle(in TwigLeaf leaf, List<Vertex> vertices)
    {
        var forward = leaf.Forward;
        var start = vertices.Count;
        var sideways = TwigVec.Cross(forward, TwigVec.Front);
        if (sideways.Length < 0.2)
        {
            // Pointing at the front or away: too short in the picture to draw.
            return new Strip(start, 0, false, default, default);
        }

        var cell = _cells[leaf.Cell];
        var metres = cell.MetresPerUnit * leaf.Scale;
        var across = sideways.Unit(new TwigVec(1, 0, 0));
        var up = TwigVec.Cross(across, forward);
        var halfWidth = Math.Max(Math.Max(cell.BaseU - cell.Left, cell.Right - cell.BaseU) * metres, 1e-9);
        var (left, right) = ((cell.Left - cell.BaseU) * metres, (cell.Right - cell.BaseU) * metres);
        var (toLeft, toRight) = (across * left, across * right);
        var normalLeft = (up + (across * (0.9 * left / halfWidth))).Unit(up);
        var normal = up.Unit(up);
        var normalRight = (up + (across * (0.9 * right / halfWidth))).Unit(up);
        var position = leaf.Base;
        var from = 0.0;
        for (var k = 0; k <= NeedleRows; k++)
        {
            var v = cell.Bottom + ((cell.Top - cell.Bottom) * k / NeedleRows);
            var along = (cell.BaseV - v) * metres;
            var middle = leaf.Base + (forward * along);
            if (along > 0)
            {
                // From row to row, as a leaf's.
                position += forward * (along - from);
                (middle, from) = (position, along);
            }

            var (a, b) = (middle + toLeft, middle + toRight);
            vertices.Add(new Vertex(a.X, a.Y, a.Z, cell.Left, v, normalLeft.X, normalLeft.Y, normalLeft.Z));
            vertices.Add(new Vertex(middle.X, middle.Y, middle.Z, cell.BaseU, v, normal.X, normal.Y, normal.Z));
            vertices.Add(new Vertex(b.X, b.Y, b.Z, cell.Right, v, normalRight.X, normalRight.Y, normalRight.Z));
        }

        return new Strip(start, NeedleRows, true, across, forward);
    }

    // The blade's bend at a distance along it: none at the base, the leaf's droop at its tip, growing as the square.
    private static double Bend(double along, double length, double droop)
    {
        var t = Math.Clamp(along / length, 0, 1);
        return droop * t * t;
    }

    private void Clear()
    {
        Array.Fill(_depth, float.NegativeInfinity);
        Array.Fill(_top, -1);
        Array.Fill(_clear, 1f);
        Array.Clear(_layers);
    }

    // Every shoot, then every leaf, into the samples. A leaf's bits in `shown` are its triangles still to draw, and each
    // that touches no sample is cleared, so drawing again skips it.
    private void Draw(ReadOnlySpan<Vertex> placed, Strip[] strips, Stem[] shoots, uint[] shown, int[] drawn, in GenContext context)
    {
        Clear();
        for (var i = 0; i < shoots.Length; i++)
        {
            DrawStem(shoots[i], i);
        }

        for (var i = 0; i < strips.Length; i++)
        {
            if ((i & 255) == 0)
            {
                context.ThrowIfCancelled();
            }

            // Row by row, left half then right, two triangles each.
            for (var left = shown[i]; left != 0; left &= left - 1)
            {
                var t = BitOperations.TrailingZeroCount(left);
                var a = strips[i].Start + ((t >> 2) * 3) + ((t >> 1) & 1);
                var (b, c, d) = (a + 1, a + 3, a + 4);
                var touched = false;
                drawn[i] += (t & 1) == 0
                    ? Triangle(placed[a], placed[b], placed[d], i, ref touched)
                    : Triangle(placed[a], placed[d], placed[c], i, ref touched);
                if (!touched)
                {
                    shown[i] &= ~(1u << t);
                }
            }
        }
    }

    // The samples where each leaf is the nearest.
    private void Count(int[] visible)
    {
        foreach (var top in _top)
        {
            if (top >= 0)
            {
                visible[top]++;
            }
        }
    }

    // A tapered cylinder with round ends: each sample within its radius of its axis, the nearer surface's depth.
    private void DrawStem(in Stem s, int index)
    {
        var reach = Math.Max(s.RadiusA, s.RadiusB);
        var x0 = Math.Max(_inner, (int)Math.Floor(Math.Min(s.Ax, s.Bx) - reach));
        var x1 = Math.Min(_n - 1 - _inner, (int)Math.Ceiling(Math.Max(s.Ax, s.Bx) + reach));
        var y0 = Math.Max(_inner, (int)Math.Floor(Math.Min(s.Ay, s.By) - reach));
        var y1 = Math.Min(_n - 1 - _inner, (int)Math.Ceiling(Math.Max(s.Ay, s.By) + reach));
        var (dx, dy) = (s.Bx - s.Ax, s.By - s.Ay);
        var squared = (dx * dx) + (dy * dy);
        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                var (px, py) = (x + 0.5 - s.Ax, y + 0.5 - s.Ay);
                var t = squared > 0 ? Math.Clamp(((px * dx) + (py * dy)) / squared, 0, 1) : 0;
                var (ex, ey) = (px - (t * dx), py - (t * dy));
                var distance = Math.Sqrt((ex * ex) + (ey * ey));
                var radius = s.RadiusA + ((s.RadiusB - s.RadiusA) * t);
                if (radius <= 0 || distance > radius)
                {
                    continue;
                }

                var rise = Math.Sqrt((radius * radius) - (distance * distance));
                var z = s.Az + ((s.Bz - s.Az) * t) + rise;
                var i = (y * _n) + x;
                _clear[i] = 0;
                if (z > _depth[i])
                {
                    _depth[i] = (float)z;
                    _top[i] = -2 - index;
                    _u[i] = (float)(s.AgeA + ((s.AgeB - s.AgeA) * t));
                    _v[i] = 0;
                    _nx[i] = (float)(ex / radius);
                    _ny[i] = (float)(-ey / radius);
                    _nz[i] = (float)(rise / radius);
                }
            }
        }
    }

    // One triangle of a leaf's strip: each sample inside it, alpha-tested against the leaf's coverage. Returns the
    // samples it covered with at least half coverage, and sets touched if it changed any.
    private int Triangle(in Vertex a, in Vertex b0, in Vertex c0, int leaf, ref bool touched)
    {
        var area = Edge(a.X, a.Y, b0.X, b0.Y, c0.X, c0.Y);
        if (Math.Abs(area) < 1e-12)
        {
            return 0;
        }

        // One winding, so a shared edge runs opposite ways in its two triangles and the tie rule draws it once.
        ref readonly var b = ref area > 0 ? ref b0 : ref c0;
        ref readonly var c = ref area > 0 ? ref c0 : ref b0;
        area = Math.Abs(area);
        var (left, right) = (Math.Min(a.X, Math.Min(b.X, c.X)) - 0.5, Math.Max(a.X, Math.Max(b.X, c.X)) - 0.5);
        var (top, bottom) = (Math.Min(a.Y, Math.Min(b.Y, c.Y)) - 0.5, Math.Max(a.Y, Math.Max(b.Y, c.Y)) - 0.5);
        int x0, x1, y0, y1;
        if (area > 1e-5 && right - left < 64 && bottom - top < 64)
        {
            // Only the samples inside the triangle's box: most needles at 64² hold none. None past it could pass the edge
            // tests: a thousandth of a sample outside, one of them is at most -0.001 / (2 * 64) of the area, so -8e-11,
            // and their rounding on a triangle this size is under 3e-12.
            (x0, x1) = ((int)Math.Ceiling(left - 0.001), (int)Math.Floor(right + 0.001));
            (y0, y1) = ((int)Math.Ceiling(top - 0.001), (int)Math.Floor(bottom + 0.001));
        }
        else
        {
            (x0, x1) = ((int)Math.Floor(left), (int)Math.Ceiling(right));
            (y0, y1) = ((int)Math.Floor(top), (int)Math.Ceiling(bottom));
        }

        (x0, x1) = (Math.Max(_inner, x0), Math.Min(_n - 1 - _inner, x1));
        (y0, y1) = (Math.Max(_inner, y0), Math.Min(_n - 1 - _inner, y1));
        var covered = 0;
        var albedo = _leaves.Albedo;
        var size = _leaves.Size;
        for (var y = y0; y <= y1; y++)
        {
            var py = y + 0.5;
            for (var x = x0; x <= x1; x++)
            {
                var px = x + 0.5;
                var w0 = Edge(b.X, b.Y, c.X, c.Y, px, py);
                if (!Inside(w0, c.X - b.X, c.Y - b.Y))
                {
                    continue;
                }

                var w1 = Edge(c.X, c.Y, a.X, a.Y, px, py);
                if (!Inside(w1, a.X - c.X, a.Y - c.Y))
                {
                    continue;
                }

                var w2 = Edge(a.X, a.Y, b.X, b.Y, px, py);
                if (!Inside(w2, b.X - a.X, b.Y - a.Y))
                {
                    continue;
                }

                var (l0, l1, l2) = (w0 / area, w1 / area, w2 / area);
                var u = (l0 * a.U) + (l1 * b.U) + (l2 * c.U);
                var v = (l0 * a.V) + (l1 * b.V) + (l2 * c.V);
                var alpha = Sample(albedo, size, 4, 3, u, v);
                if (alpha < 1.0 / 255)
                {
                    continue;
                }

                var i = (y * _n) + x;
                _clear[i] *= (float)(1 - alpha);
                touched = true;
                if (alpha < 0.5)
                {
                    continue;
                }

                covered++;
                _layers[i] = (byte)Math.Min(255, _layers[i] + 1);
                var z = (l0 * a.Z) + (l1 * b.Z) + (l2 * c.Z);
                if (z > _depth[i])
                {
                    _depth[i] = (float)z;
                    _top[i] = leaf;
                    _u[i] = (float)u;
                    _v[i] = (float)v;
                    _nx[i] = (float)((l0 * a.NX) + (l1 * b.NX) + (l2 * c.NX));
                    _ny[i] = (float)((l0 * a.NY) + (l1 * b.NY) + (l2 * c.NY));
                    _nz[i] = (float)((l0 * a.NZ) + (l1 * b.NZ) + (l2 * c.NZ));
                }
            }
        }

        return covered;
    }

    // Twice the signed area of (a, b, p): which side of the edge a to b the point p is on. It is worked out from the
    // edge's lower endpoint (by y, then x) and negated for the other direction, so an edge two triangles share gives
    // exactly opposite values in each and the tie rule draws a sample on it once.
    private static double Edge(double ax, double ay, double bx, double by, double px, double py) =>
        ay < by || (ay == by && ax <= bx)
            ? ((bx - ax) * (py - ay)) - ((by - ay) * (px - ax))
            : -(((ax - bx) * (py - by)) - ((ay - by) * (px - bx)));

    // Inside an edge, or on it when the edge runs one of two ways: a sample on an edge two triangles share is in one,
    // unless a strip folds over itself in the picture, where both of its triangles turn the same way.
    private static bool Inside(double w, double dx, double dy) => w > 0 || (w == 0 && (dy > 0 || (dy == 0 && dx < 0)));

    // The texels of one cell from its samples. Normals are in the card's tangent space: x right, y up, z to the front.
    private (double Coverage, double Layers) Resolve(Maps maps, int cell, Strip[] strips)
    {
        var r = _recipe;
        var size = r.Size;
        var (ox, oy) = ((cell % 2) * _cellPx, (cell / 2) * _cellPx);
        var side = r.Side;
        var toMetres = side / _n;
        var (coverageSum, layerSum, layerCount) = (0.0, 0.0, 0);
        var leafAlbedo = _leaves.Albedo;
        var leafSize = _leaves.Size;
        for (var ty = 0; ty < _cellPx; ty++)
        {
            for (var tx = 0; tx < _cellPx; tx++)
            {
                var (clear, count, depth) = (0.0, 0, 0.0);
                double cr = 0, cg = 0, cb = 0, nx = 0, ny = 0, nz = 0, rough = 0, thick = 0, tr = 0, tg = 0, tb = 0;
                for (var j = 0; j < _ss; j++)
                {
                    for (var i = 0; i < _ss; i++)
                    {
                        var (sx, sy) = ((tx * _ss) + i, (ty * _ss) + j);
                        var s = (sy * _n) + sx;
                        clear += _clear[s];
                        var top = _top[s];
                        if (top == -1)
                        {
                            continue;
                        }

                        count++;
                        depth += _depth[s];

                        // The dome: tilted outwards from the card's middle, by the bulge at its edge.
                        var (mx, my) = (((sx + 0.5) / _n) - 0.5, 0.5 - ((sy + 0.5) / _n));
                        var dome = new TwigVec(2 * mx * _tanBulge, 2 * my * _tanBulge, 1).Unit(TwigVec.Front);
                        var own = new TwigVec(_nx[s], _ny[s], _nz[s]).Unit(TwigVec.Front);
                        TwigVec normal;
                        if (top >= 0)
                        {
                            var (u, v) = (_u[s], _v[s]);
                            var back = own.Z < 0;
                            if (back)
                            {
                                own = -own;
                                cr += Sample(_leaves.BackAlbedo, leafSize, 3, 0, u, v);
                                cg += Sample(_leaves.BackAlbedo, leafSize, 3, 1, u, v);
                                cb += Sample(_leaves.BackAlbedo, leafSize, 3, 2, u, v);
                            }
                            else
                            {
                                cr += Sample(leafAlbedo, leafSize, 4, 0, u, v);
                                cg += Sample(leafAlbedo, leafSize, 4, 1, u, v);
                                cb += Sample(leafAlbedo, leafSize, 4, 2, u, v);
                            }

                            // The veins' relief in the leaf's own frame: atlas x across the blade, atlas y to its tip.
                            var strip = strips[top];
                            var detailX = Sample(_leaves.Normal, leafSize, 2, 0, u, v);
                            var detailY = Sample(_leaves.Normal, leafSize, 2, 1, u, v);
                            var detail = (strip.Across * detailX) + (strip.Forward * detailY);
                            detail = back ? new TwigVec(-detail.X, -detail.Y, 0) : new TwigVec(detail.X, detail.Y, 0);
                            own = (own + (detail * 0.8)).Unit(own);
                            normal = ((dome * r.Unify) + (own * (1 - r.Unify))).Unit(TwigVec.Front);
                            rough += Sample(_leaves.Roughness, leafSize, 2, back ? 1 : 0, u, v);
                            var layers = Math.Max(1, (int)_layers[s]);
                            thick += Math.Min(1, Sample(_leaves.Thickness, leafSize, 1, 0, u, v) + (0.3 * (layers - 1)));
                            var (fr, fg, fb) = (1.0, 1.0, 1.0);
                            for (var l = 1; l < Math.Min(layers, 4); l++)
                            {
                                (fr, fg, fb) = (fr * _meanThrough.X, fg * _meanThrough.Y, fb * _meanThrough.Z);
                            }

                            tr += Sample(_leaves.Transmittance, leafSize, 3, 0, u, v) * fr;
                            tg += Sample(_leaves.Transmittance, leafSize, 3, 1, u, v) * fg;
                            tb += Sample(_leaves.Transmittance, leafSize, 3, 2, u, v) * fb;
                            layerSum += layers;
                            layerCount++;
                        }
                        else
                        {
                            var age = Math.Clamp(_u[s], 0, 1);
                            cr += r.Shoot.X + ((r.Wood.X - r.Shoot.X) * age);
                            cg += r.Shoot.Y + ((r.Wood.Y - r.Shoot.Y) * age);
                            cb += r.Shoot.Z + ((r.Wood.Z - r.Shoot.Z) * age);
                            normal = ((dome * (0.5 * r.Unify)) + (own * (1 - (0.5 * r.Unify)))).Unit(TwigVec.Front);
                            rough += 0.7;
                            thick += 1;
                        }

                        nx += normal.X;
                        ny += normal.Y;
                        nz += normal.Z;
                    }
                }

                var texel = ((oy + ty) * size) + ox + tx;
                var local = (ty * _cellPx) + tx;
                var coverage = 1 - (clear / (_ss * _ss));
                coverageSum += coverage;
                maps.Albedo[(texel * 4) + 3] = (float)coverage;
                _filled[local] = count > 0;
                if (count == 0)
                {
                    continue;
                }

                var w = 1.0 / count;
                maps.Albedo[texel * 4] = (float)(cr * w);
                maps.Albedo[(texel * 4) + 1] = (float)(cg * w);
                maps.Albedo[(texel * 4) + 2] = (float)(cb * w);
                var n = new TwigVec(nx, ny, nz).Unit(TwigVec.Front);
                maps.Normal[texel * 2] = (float)n.X;
                maps.Normal[(texel * 2) + 1] = (float)n.Y;
                var z = depth * w * toMetres;
                _texelDepth[local] = z;
                maps.Height[texel] = (float)Math.Clamp(0.5 + (2 * z / side), 0, 1);
                maps.Roughness[texel] = (float)(rough * w);
                maps.Thickness[texel] = (float)(thick * w);
                maps.Transmittance[texel * 3] = (float)(tr * w);
                maps.Transmittance[(texel * 3) + 1] = (float)(tg * w);
                maps.Transmittance[(texel * 3) + 2] = (float)(tb * w);
            }
        }

        return (coverageSum / (_cellPx * _cellPx), layerCount > 0 ? layerSum / layerCount : 0);
    }

    // Occlusion from the texels' depth: the horizons around each within the reach, and its depth below the twig's front.
    private void Shade(Maps maps, int cell)
    {
        var r = _recipe;
        var size = r.Size;
        var (ox, oy) = ((cell % 2) * _cellPx, (cell / 2) * _cellPx);
        var metresPerTexel = r.Side / _cellPx;
        var reach = Math.Max(2, HorizonReach / metresPerTexel);
        var front = double.NegativeInfinity;
        for (var t = 0; t < _filled.Length; t++)
        {
            if (_filled[t])
            {
                front = Math.Max(front, _texelDepth[t]);
            }
        }

        var span = DepthSpan * r.Side;
        for (var ty = 0; ty < _cellPx; ty++)
        {
            for (var tx = 0; tx < _cellPx; tx++)
            {
                var local = (ty * _cellPx) + tx;
                var texel = ((oy + ty) * size) + ox + tx;
                if (!_filled[local])
                {
                    maps.Occlusion[texel] = 1;
                    continue;
                }

                var z = _texelDepth[local];
                var occluded = 0.0;
                for (var d = 0; d < 8; d++)
                {
                    var steepest = 0.0;
                    for (var k = 1; k <= 6; k++)
                    {
                        var distance = reach * k / 6;
                        var x = (int)Math.Floor(tx + 0.5 + (DirectionsX[d] * distance));
                        var y = (int)Math.Floor(ty + 0.5 - (DirectionsY[d] * distance));
                        if (x < 0 || y < 0 || x >= _cellPx || y >= _cellPx || !_filled[(y * _cellPx) + x])
                        {
                            continue;
                        }

                        steepest = Math.Max(steepest, (_texelDepth[(y * _cellPx) + x] - z) / (distance * metresPerTexel));
                    }

                    occluded += steepest / Math.Sqrt(1 + (steepest * steepest));
                }

                var horizon = 1 - (0.85 * occluded / 8);
                var deep = 1 - (DepthShade * Math.Clamp((front - z) / span, 0, 1));
                maps.Occlusion[texel] = (float)(horizon * deep);
            }
        }
    }

    // Gives the cell's empty texels the mean of their filled neighbours, pass by pass, then the cell's mean: every map
    // but coverage, so mips do not bleed the background into the leaves (SpeedTree's streak colours).
    private void Dilate(Maps maps, int cell)
    {
        var size = _recipe.Size;
        var (ox, oy) = ((cell % 2) * _cellPx, (cell / 2) * _cellPx);
        var filled = _filled;
        var next = (bool[])filled.Clone();
        var passes = Math.Max(2, _cellPx / 32);
        Span<int> texels = stackalloc int[4];
        for (var pass = 0; pass < passes; pass++)
        {
            var changed = false;
            for (var y = 0; y < _cellPx; y++)
            {
                for (var x = 0; x < _cellPx; x++)
                {
                    var t = (y * _cellPx) + x;
                    if (filled[t])
                    {
                        continue;
                    }

                    var count = 0;
                    foreach (var (dx, dy) in (ReadOnlySpan<(int, int)>)[(-1, 0), (1, 0), (0, -1), (0, 1)])
                    {
                        var (nx, ny) = (x + dx, y + dy);
                        if (nx >= 0 && ny >= 0 && nx < _cellPx && ny < _cellPx && filled[(ny * _cellPx) + nx])
                        {
                            texels[count] = ((oy + ny) * size) + ox + nx;
                            count++;
                        }
                    }

                    if (count == 0)
                    {
                        continue;
                    }

                    var texel = ((oy + y) * size) + ox + x;
                    foreach (var (map, stride, channels) in maps.Dilated)
                    {
                        for (var c = 0; c < channels; c++)
                        {
                            var sum = 0.0;
                            for (var k = 0; k < count; k++)
                            {
                                sum += map[(texels[k] * stride) + c];
                            }

                            map[(texel * stride) + c] = (float)(sum / count);
                        }
                    }

                    next[t] = true;
                    changed = true;
                }
            }

            next.CopyTo(filled, 0);
            if (!changed)
            {
                break;
            }
        }

        // The rest: the cell's mean, or a flat normal and a mid-grey if the cell is empty.
        Span<double> mean = stackalloc double[4];
        foreach (var (map, stride, channels) in maps.Dilated)
        {
            mean.Clear();
            var count = 0;
            for (var t = 0; t < filled.Length; t++)
            {
                if (filled[t])
                {
                    count++;
                    var texel = (((oy + (t / _cellPx)) * size) + ox + (t % _cellPx)) * stride;
                    for (var c = 0; c < channels; c++)
                    {
                        mean[c] += map[texel + c];
                    }
                }
            }

            for (var t = 0; t < filled.Length; t++)
            {
                if (!filled[t])
                {
                    var texel = (((oy + (t / _cellPx)) * size) + ox + (t % _cellPx)) * stride;
                    for (var c = 0; c < channels; c++)
                    {
                        map[texel + c] = count > 0 ? (float)(mean[c] / count) : 0.5f;
                    }
                }
            }
        }
    }

    // A map of the leaf atlas at (u, v) in atlas units, bilinear, clamped at the atlas's edges.
    private static double Sample(float[] map, int size, int stride, int channel, double u, double v)
    {
        var x = (u * size) - 0.5;
        var y = (v * size) - 0.5;
        var fx = Math.Floor(x);
        var fy = Math.Floor(y);
        var (tx, ty) = (x - fx, y - fy);
        var x0 = Math.Clamp((int)fx, 0, size - 1);
        var y0 = Math.Clamp((int)fy, 0, size - 1);
        var x1 = Math.Min(x0 + 1, size - 1);
        var y1 = Math.Min(y0 + 1, size - 1);
        var a = map[(((y0 * size) + x0) * stride) + channel];
        var b = map[(((y0 * size) + x1) * stride) + channel];
        var c = map[(((y1 * size) + x0) * stride) + channel];
        var d = map[(((y1 * size) + x1) * stride) + channel];
        var top = a + ((b - a) * tx);
        var bottom = c + ((d - c) * tx);
        return top + ((bottom - top) * ty);
    }

    // The leaves' mean transmittance over their fully covered texels: what each layer below the nearest lets through.
    private static double3 MeanThrough(LeafBundle leaves)
    {
        var (r, g, b, count) = (0.0, 0.0, 0.0, 0);
        for (var t = 0; t < leaves.Size * leaves.Size; t++)
        {
            if (leaves.Albedo[(t * 4) + 3] >= 1)
            {
                r += leaves.Transmittance[t * 3];
                g += leaves.Transmittance[(t * 3) + 1];
                b += leaves.Transmittance[(t * 3) + 2];
                count++;
            }
        }

        return count > 0 ? new double3(r / count, g / count, b / count) : new double3(0.1, 0.1, 0.1);
    }

    /// <summary>One leaf of the leaf atlas: the box of its outline and its petiole's base, in atlas units, and its scale.</summary>
    private readonly record struct LeafCell(double Left, double Right, double Top, double Bottom, double BaseU, double BaseV, double MetresPerUnit)
    {
        public static LeafCell Of(LeafBundle leaves, int cell)
        {
            var shape = leaves.Leaves[cell];
            var (left, right, top, bottom) = (double.MaxValue, double.MinValue, double.MaxValue, double.MinValue);
            foreach (var p in shape.Contour)
            {
                (left, right) = (Math.Min(left, p.X), Math.Max(right, p.X));
                (top, bottom) = (Math.Min(top, p.Y), Math.Max(bottom, p.Y));
            }

            // A texel and a half around the outline, so its antialiased edge is inside the strip.
            var margin = 1.5 / leaves.Size;
            var root = shape.Veins.Points[0];
            return new LeafCell(
                left - margin, right + margin, top - margin, Math.Max(bottom, root.Y) + margin, Math.Clamp(root.X, left, right), root.Y, shape.MetresPerUnit);
        }
    }

    /// <summary>A strip's first vertex and rows, whether it is drawn, and its leaf's frame at the base.</summary>
    private readonly record struct Strip(int Start, int Rows, bool Drawn, TwigVec Across, TwigVec Forward);

    /// <summary>A vertex of a strip in samples (x right, y down, z to the front), its leaf atlas position and its upper face's normal.</summary>
    private readonly record struct Vertex(double X, double Y, double Z, double U, double V, double NX, double NY, double NZ);

    /// <summary>A shoot's piece in samples, its radii and its wood's age at both ends.</summary>
    private readonly record struct Stem(double Ax, double Ay, double Az, double Bx, double By, double Bz, double RadiusA, double RadiusB, double AgeA, double AgeB);

    /// <summary>The atlas's float maps.</summary>
    private sealed class Maps
    {
        public Maps(int size)
        {
            var texels = size * size;
            Albedo = new float[texels * 4];
            Normal = new float[texels * 2];
            Height = new float[texels];
            Occlusion = new float[texels];
            Roughness = new float[texels];
            Thickness = new float[texels];
            Transmittance = new float[texels * 3];
            Dilated = [(Albedo, 4, 3), (Normal, 2, 2), (Height, 1, 1), (Occlusion, 1, 1), (Roughness, 1, 1), (Thickness, 1, 1), (Transmittance, 3, 3)];
        }

        public float[] Albedo { get; }

        public float[] Normal { get; }

        public float[] Height { get; }

        public float[] Occlusion { get; }

        public float[] Roughness { get; }

        public float[] Thickness { get; }

        public float[] Transmittance { get; }

        public (float[] Map, int Stride, int Channels)[] Dilated { get; }
    }
}
