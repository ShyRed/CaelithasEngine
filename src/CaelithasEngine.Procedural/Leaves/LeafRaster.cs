using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Procedural.Leaves;

/// <summary>The atlas's maps as the raster fills them, before the gaps between leaves are dilated.</summary>
internal sealed class LeafMaps(int size)
{
    public int Size { get; } = size;

    public float[] Albedo { get; } = new float[size * size * 4];

    public float[] Back { get; } = new float[size * size * 3];

    public float[] Normal { get; } = new float[size * size * 2];

    public float[] Height { get; } = Filled(size * size, 0.5f);

    public float[] Thickness { get; } = new float[size * size];

    public float[] Transmittance { get; } = new float[size * size * 3];

    public float[] Roughness { get; } = new float[size * size * 2];

    private static float[] Filled(int length, float value)
    {
        var array = new float[length];
        Array.Fill(array, value);
        return array;
    }
}

/// <summary>
/// Draws one leaf into its atlas cell: coverage from the outline, veins from the vein graph, and from both the
/// colours, relief, thickness, transmittance and roughness, per texel.
/// </summary>
/// <remarks>
/// Colours follow N5a's research (docs/research/nature-leaf-generator.md): the lower face paler than the upper, veins
/// lighter and less translucent than the blade, a petiole-to-tip gradient, per-leaf hue and brightness, yellowing with
/// age at the margin and tip, necrotic spots with a yellow halo, and some insect holes. Lines thinner than a texel are
/// drawn with their width as their strength, so they fade instead of aliasing.
/// </remarks>
[VisualOutput]
internal sealed class LeafRaster
{
    // Vein strengths by order (midrib, secondary, tertiary, veinlet) in the upper face's colour, the lower face's
    // colour, the transmittance and the thickness.
    private static readonly double[] FrontContrast = [0.8, 0.65, 0.4, 0.22];
    private static readonly double[] BackContrast = [0.95, 0.85, 0.55, 0.32];
    private static readonly double[] Shadow = [0.8, 0.65, 0.4, 0.25];
    private static readonly double[] Thick = [1.0, 0.75, 0.55, 0.45];
    private static readonly double[] Relief = [1.0, 0.55, 0.25, 0.12];

    // A senescent leaf's albedo and transmittance: chlorophyll gone, carotenoids left.
    private static readonly double3 Yellow = new(0.19, 0.17, 0.03);
    private static readonly double3 YellowThrough = new(0.16, 0.14, 0.02);
    private static readonly double3 Necrotic = new(0.045, 0.028, 0.012);

    private readonly LeafRecipe _recipe;
    private readonly LeafOutline _outline;
    private readonly double _bend;
    private readonly double _scale;
    private readonly double _u0;
    private readonly double _vTip;
    private readonly double _texel;
    private readonly double3 _hue;
    private readonly double _age;
    private readonly (double X, double Y, double R)[] _spots;
    private readonly (double X, double Y, double R, double P1, double P2)[] _holes;
    private readonly NoiseKey _mottle;
    private readonly NoiseKey _patches;

    // The vein segments, every one of which Draw takes to the texels it reaches.
    private readonly List<Segment> _segments = [];

    // The distance to the midrib or a secondary, coarsely sampled for the blade's bulges.
    private readonly double[] _major;
    private readonly int _majorColumns, _majorRows;
    private readonly double _majorCell;
    private readonly double _halfSpacing;
    private readonly double _majorLeft;

    public LeafRaster(in LeafRecipe recipe, LeafOutline outline, LeafVenation veins, Seed seed, int size, int cells, int cell)
    {
        _recipe = recipe;
        _outline = outline;
        _bend = 0.6 * outline.HalfWidth * LeafOutline.Signed(seed.At(20)) * 0.25;
        _hue = new double3(
            1 + (recipe.Variation * LeafOutline.Signed(seed.At(21))),
            1 + (0.5 * recipe.Variation * LeafOutline.Signed(seed.At(22))),
            1 + (recipe.Variation * LeafOutline.Signed(seed.At(23))))
            * (1 + (recipe.Variation * LeafOutline.Signed(seed.At(24))));
        var a = seed.At(25).ToUnitDouble();
        _age = recipe.Age * a * a;
        _mottle = NoiseKey.From(seed.At(26));
        _patches = NoiseKey.From(seed.At(27));

        // Necrotic spots: eight chances, so their mean count is the Recipe's.
        var spots = new List<(double, double, double)>();
        for (var i = 0; i < 8; i++)
        {
            var key = seed.At(40 + (ulong)i);
            if (key.At(0).ToUnitDouble() * 8 >= recipe.Blemishes)
            {
                continue;
            }

            var t = 0.1 + (0.8 * key.At(1).ToUnitDouble());
            var right = key.At(2).ToUnitDouble() < 0.5;
            var x = (right ? 1 : -1) * (0.15 + (0.7 * key.At(3).ToUnitDouble())) * outline.Edge(t, right);
            var r = 0.004 + (0.018 * key.At(4).ToUnitDouble() * key.At(4).ToUnitDouble());
            spots.Add((x, t, r));
        }

        _spots = [.. spots];

        // Insect holes: on a share of the leaves, one to three, ragged, away from the midrib.
        var holes = new List<(double, double, double, double, double)>();
        if (seed.At(50).ToUnitDouble() < recipe.Holes)
        {
            var count = 1 + (int)(3 * seed.At(51).ToUnitDouble());
            for (var i = 0; i < count; i++)
            {
                var key = seed.At(52 + (ulong)i);
                var t = 0.15 + (0.65 * key.At(0).ToUnitDouble());
                var right = key.At(1).ToUnitDouble() < 0.5;
                var x = (right ? 1 : -1) * (0.3 + (0.4 * key.At(2).ToUnitDouble())) * outline.Edge(t, right);
                var r = (0.01 + (0.03 * key.At(3).ToUnitDouble())) * Math.Min(1, 4 * outline.HalfWidth);
                holes.Add((x, t, r, 2 * Math.PI * key.At(4).ToUnitDouble(), 2 * Math.PI * key.At(5).ToUnitDouble()));
            }
        }

        _holes = [.. holes];

        // Placement: upright in the cell inside a gutter of 1/64 of it, centred, petiole at the bottom.
        var (xMin, xMax) = (0.0, 0.0);
        for (var k = 0; k <= 256; k++)
        {
            var t = k / 256.0;
            var b = Bend(t);
            xMin = Math.Min(xMin, b - Math.Max(outline.Smooth(t, false), outline.StalkRadius));
            xMax = Math.Max(xMax, b + Math.Max(outline.Smooth(t, true), outline.StalkRadius));
        }

        var height = 1 + outline.Petiole;
        var side = 1.0 / cells;
        var gutter = side / 64;
        var usable = side - (2 * gutter);
        _scale = usable / Math.Max(height, xMax - xMin);
        var (column, row) = (cell % cells, cell / cells);
        _u0 = (column * side) + gutter + ((usable - ((xMax - xMin) * _scale)) / 2) - (xMin * _scale);
        _vTip = (row * side) + gutter + ((usable - (height * _scale)) / 2);
        _texel = 1.0 / (size * _scale);

        for (var i = 0; i < veins.Count; i++)
        {
            var p = veins.Parent(i);
            if (p >= 0)
            {
                // At a junction the child's own radius runs to its parent, so a secondary does not swell to the midrib's.
                AddSegment(veins, p, i, veins.Order(p) == veins.Order(i) ? veins.Radius(p) : veins.Radius(i), veins.Radius(i), veins.Order(i));
            }
        }

        var joins = veins.Joins;
        for (var j = 0; j + 1 < joins.Count; j += 2)
        {
            var (a0, b0) = (joins[j], joins[j + 1]);
            var r = Math.Min(veins.Radius(a0), veins.Radius(b0));
            AddSegment(veins, a0, b0, r, r, Math.Max(veins.Order(a0), veins.Order(b0)));
        }

        // The bulges between secondaries peak half a spacing from them.
        _halfSpacing = 0.5 * 0.7 / Math.Max(2, veins.SecondaryPairs + 1) * DetMath.Sin(Math.Clamp(recipe.SecondaryAngle, 0.3, 1.4));
        _majorCell = Math.Max(0.004, 2 * _texel);
        _majorColumns = (int)Math.Ceiling((xMax - xMin + 0.02) / _majorCell) + 1;
        _majorRows = (int)Math.Ceiling((1.02 + 0.02) / _majorCell) + 1;
        _majorLeft = xMin - 0.01;
        _major = Distances(_segments.FindAll(static segment => segment.Order <= 1));
    }

    /// <summary>The atlas position of a point in the leaf's frame.</summary>
    public double2 ToAtlas(double x, double y) => new(_u0 + ((x + Bend(y)) * _scale), _vTip + ((1 - y) * _scale));

    /// <summary>Metres per atlas unit, for a blade <paramref name="length"/> metres long.</summary>
    public double MetresPerUnit(double length) => length / _scale;

    /// <summary>Fills the cell's texels of every map.</summary>
    public void Draw(LeafMaps maps, int cells, int cell, in GenContext context)
    {
        var size = maps.Size;
        var side = size / cells;
        var (x0, y0) = (cell % cells * side, cell / cells * side);
        var relief = new double[side * side];
        var reliefMax = (_recipe.Undulation * _outline.HalfWidth) + ((_recipe.VeinRelief + 1) * LeafVenation.Midrib) + 1e-9;
        var contour = _outline.Contour;
        var edges = EdgeRows(contour, size, side, y0);
        var veins = VeinRows(size, side, y0);
        var row = new Texel[side];
        var crossings = new List<double>();
        for (var j = 0; j < side; j++)
        {
            context.ThrowIfCancelled();
            var rowY = 1 - ((((y0 + j + 0.5) / size) - _vTip) / _scale);
            row.AsSpan().Fill(new Texel(2 * _texel));
            Outline(row, contour, edges.Advance(j), rowY, x0, size, crossings);
            var (first, last) = (side, -1);
            for (var i = 0; i < side; i++)
            {
                ref var at = ref row[i];
                at.X = ((((x0 + i + 0.5) / size) - _u0) / _scale) - Bend(rowY);
                at.Hole = Hole(at.X, rowY);

                // Signed: inside where the outline crosses the row an odd number of times to the left.
                var inside = false;
                foreach (var c in crossings)
                {
                    inside ^= c < at.X;
                }

                at.Coverage = Math.Clamp(0.5 + (Math.Min(inside ? at.Edge : -at.Edge, at.Hole) / _texel), 0, 1);
                if (at.Coverage > 0)
                {
                    (first, last) = (Math.Min(first, i), i);
                }
            }

            Veins(row, first, last, veins.Advance(j), rowY, x0, size);
            for (var i = first; i <= last; i++)
            {
                ref readonly var at = ref row[i];
                if (at.Coverage <= 0)
                {
                    continue;
                }

                var (x, y) = (at.X, rowY);
                var texel = ((y0 + j) * size) + x0 + i;
                ReadOnlySpan<double> mask = at.Mask;
                ReadOnlySpan<double> ridge = at.Ridge;
                var stalk = y < 0;
                var t = Math.Clamp(y, 0, 1);
                Shade(texel, maps, x, y, t, stalk, MarginDistance(x, y), at.Hole, Math.Max(0, at.Gap), mask, ridge, at.Coverage);

                // The upper face's relief, in blade lengths: bulges between the secondaries, veins sunk in, the
                // petiole round.
                var h = 0.0;
                if (stalk)
                {
                    h = LeafVenation.Midrib * ridge[0];
                }
                else
                {
                    var q = Math.Clamp(Major(x, y) / _halfSpacing, 0, 1);
                    var bulge = q * q * (3 - (2 * q));
                    var sunk = 0.0;
                    for (var o = 0; o < 4; o++)
                    {
                        sunk = Math.Max(sunk, ridge[o] * Relief[o]);
                    }

                    h = (_recipe.Undulation * _outline.HalfWidth * bulge) - (_recipe.VeinRelief * LeafVenation.Midrib * sunk);
                }

                relief[(j * side) + i] = h;
                maps.Height[texel] = (float)Math.Clamp(0.5 + (0.5 * h / reliefMax), 0, 1);
            }
        }

        // Normals from the relief by central differences, in blade lengths per texel; rows run down, +Y points up.
        for (var j = 0; j < side; j++)
        {
            for (var i = 0; i < side; i++)
            {
                var texel = ((y0 + j) * size) + x0 + i;
                if (maps.Albedo[(texel * 4) + 3] <= 0)
                {
                    continue;
                }

                var sx = (relief[(j * side) + Math.Min(side - 1, i + 1)] - relief[(j * side) + Math.Max(0, i - 1)]) / (2 * _texel);
                var sy = (relief[(Math.Min(side - 1, j + 1) * side) + i] - relief[(Math.Max(0, j - 1) * side) + i]) / (2 * _texel);
                var length = Math.Sqrt((sx * sx) + (sy * sy) + 1);
                maps.Normal[texel * 2] = (float)(-sx / length);
                maps.Normal[(texel * 2) + 1] = (float)(sy / length);
            }
        }
    }

    // The distance from each point of the coarse grid to the nearest of these segments, tile by tile. No point of a tile
    // is farther than `reach` from its middle, so a segment nearest to one of them is at most twice that farther from the
    // middle than the middle's own nearest: only those are tested. The allowance for rounding is over 1e-5 of the blade's
    // length, a distance's own error about 1e-15.
    private double[] Distances(List<Segment> segments)
    {
        const int Tile = 8;
        var distances = new double[_majorColumns * _majorRows];
        var fromMiddle = new double[segments.Count];
        var near = new List<Segment>(segments.Count);
        var reach = 0.5 * (Tile - 1) * Math.Sqrt(2) * _majorCell;
        for (var top = 0; top < _majorRows; top += Tile)
        {
            for (var left = 0; left < _majorColumns; left += Tile)
            {
                var middle = PointAt(left + (0.5 * (Tile - 1)), top + (0.5 * (Tile - 1)));
                var nearest = double.MaxValue;
                for (var s = 0; s < fromMiddle.Length; s++)
                {
                    fromMiddle[s] = segments[s].SquaredDistance(middle.X, middle.Y, out _);
                    nearest = Math.Min(nearest, fromMiddle[s]);
                }

                var limit = Math.Sqrt(nearest) + (2.001 * reach);
                near.Clear();
                for (var s = 0; s < fromMiddle.Length; s++)
                {
                    if (fromMiddle[s] <= limit * limit)
                    {
                        near.Add(segments[s]);
                    }
                }

                for (var r = top; r < Math.Min(top + Tile, _majorRows); r++)
                {
                    for (var c = left; c < Math.Min(left + Tile, _majorColumns); c++)
                    {
                        var (x, y) = PointAt(c, r);
                        nearest = double.MaxValue;
                        foreach (ref readonly var segment in CollectionsMarshal.AsSpan(near))
                        {
                            nearest = Math.Min(nearest, segment.SquaredDistance(x, y, out _));
                        }

                        distances[(r * _majorColumns) + c] = Math.Sqrt(nearest);
                    }
                }
            }
        }

        return distances;
    }

    // A point of the coarse grid in the leaf's frame.
    private (double X, double Y) PointAt(double column, double row) => (_majorLeft + (column * _majorCell), -0.01 + (row * _majorCell));

    // The midrib's sideways bow: a gentle curve, zero at both ends.
    private double Bend(double y) => _bend * 4 * Math.Clamp(y, 0, 1) * (1 - Math.Clamp(y, 0, 1));

    // The outline's segments by the first and last row they matter to: coverage is a ramp half a texel to either side of
    // the outline, so a texel farther off is all in or all out, whatever the exact distance.
    private RowSpans EdgeRows(double2[] contour, int size, int side, int y0)
    {
        var rows = new RowSpans(side, contour.Length);
        for (var k = 0; k < contour.Length; k++)
        {
            var (a, b) = (contour[k], contour[(k + 1) % contour.Length]);
            rows.Add(k, FirstAt(RowAt(Math.Max(a.Y, b.Y) + EdgeReach, size, y0)), LastAt(RowAt(Math.Min(a.Y, b.Y) - EdgeReach, size, y0)));
        }

        return rows;
    }

    // The veins' segments by the first and last row within their reach.
    private RowSpans VeinRows(int size, int side, int y0)
    {
        var rows = new RowSpans(side, _segments.Count);
        for (var s = 0; s < _segments.Count; s++)
        {
            var v = _segments[s];
            rows.Add(s, FirstAt(RowAt(Math.Max(v.Ay, v.By) + v.Reach, size, y0)), LastAt(RowAt(Math.Min(v.Ay, v.By) - v.Reach, size, y0)));
        }

        return rows;
    }

    // Half a texel, and a little for rounding.
    private double EdgeReach => 0.500001 * _texel;

    // Where y in the leaf's frame lies among the cell's rows, a whole number at a row of texels' centres. The reaches'
    // allowance for rounding is worth hundreds of thousands of times this sum's own error.
    private double RowAt(double y, int size, int y0) => ((_vTip + ((1 - y) * _scale)) * size) - y0 - 0.5;

    // Where x lies among the cell's columns, at a row's bend.
    private double ColumnAt(double x, double bend, int size, int x0) => ((_u0 + ((x + bend) * _scale)) * size) - x0 - 0.5;

    private static int FirstAt(double position) => (int)Math.Ceiling(position);

    private static int LastAt(double position) => (int)Math.Floor(position);

    // The distance from a row's texels to the outline, exact within half a texel of it, and where it crosses the row.
    private void Outline(Texel[] row, double2[] contour, ReadOnlySpan<int> near, double y, int x0, int size, List<double> crossings)
    {
        crossings.Clear();
        var bend = Bend(y);
        foreach (var k in near)
        {
            var a = contour[k];
            var b = contour[(k + 1) % contour.Length];
            if ((a.Y <= y) != (b.Y <= y))
            {
                crossings.Add(a.X + ((y - a.Y) / (b.Y - a.Y) * (b.X - a.X)));
            }

            var from = Math.Max(0, FirstAt(ColumnAt(Math.Min(a.X, b.X) - EdgeReach, bend, size, x0)));
            var to = Math.Min(row.Length - 1, LastAt(ColumnAt(Math.Max(a.X, b.X) + EdgeReach, bend, size, x0)));
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var length = (dx * dx) + (dy * dy);
            for (var i = from; i <= to; i++)
            {
                var x = ((((x0 + i + 0.5) / size) - _u0) / _scale) - bend;
                var along = length > 0 ? Math.Clamp((((x - a.X) * dx) + ((y - a.Y) * dy)) / length, 0, 1) : 0;
                var (px, py) = (a.X + (dx * along) - x, a.Y + (dy * along) - y);
                row[i].Edge = Math.Min(row[i].Edge, Math.Sqrt((px * px) + (py * py)));
            }
        }
    }

    // The distance in from the margin, across the blade: for shading, not coverage.
    private double MarginDistance(double x, double y) =>
        y < 0 ? _outline.StalkRadius - Math.Abs(x) : _outline.Edge(Math.Min(y, 1), x >= 0) - Math.Abs(x);

    // Signed distance to the nearest insect hole's ragged edge, positive outside every hole.
    private double Hole(double x, double y)
    {
        var nearest = double.MaxValue;
        foreach (var (hx, hy, r, p1, p2) in _holes)
        {
            var (dx, dy) = (x - hx, y - hy);
            var d = Math.Sqrt((dx * dx) + (dy * dy));
            if (d > 1.5 * r)
            {
                nearest = Math.Min(nearest, d - (1.3 * r));
                continue;
            }

            var angle = DetMath.Atan2(dy, dx);
            var ragged = r * (1 + (0.18 * DetMath.Sin((3 * angle) + p1)) + (0.1 * DetMath.Sin((5 * angle) + p2)));
            nearest = Math.Min(nearest, d - ragged);
        }

        return nearest;
    }

    // Each order's line coverage and cross-section, and the distance to the nearest vein's edge, for the row's texels from
    // `first` to `last`. All are minima and maxima, so the segments' order does not matter.
    private void Veins(Texel[] row, int first, int last, ReadOnlySpan<int> near, double y, int x0, int size)
    {
        var bend = Bend(y);
        var segments = CollectionsMarshal.AsSpan(_segments);
        foreach (var s in near)
        {
            ref readonly var v = ref segments[s];
            var from = Math.Max(first, FirstAt(ColumnAt(Math.Min(v.Ax, v.Bx) - v.Reach, bend, size, x0)));
            var to = Math.Min(last, LastAt(ColumnAt(Math.Max(v.Ax, v.Bx) + v.Reach, bend, size, x0)));
            for (var i = from; i <= to; i++)
            {
                ref var at = ref row[i];
                var d = Math.Sqrt(v.SquaredDistance(at.X, y, out var along));
                var radius = v.Ra + ((v.Rb - v.Ra) * along);
                at.Gap = Math.Min(at.Gap, d - radius);
                double cover;
                var width = 2 * radius;
                if (width >= _texel)
                {
                    cover = Math.Clamp(0.5 + ((radius - d) / _texel), 0, 1);
                }
                else
                {
                    cover = width / _texel * Math.Clamp(1.5 - (d / _texel * 2), 0, 1);
                }

                at.Mask[v.Order] = Math.Max(at.Mask[v.Order], cover);
                var reach = Math.Max(radius, 0.75 * _texel);
                var q = 1 - ((d * d) / (reach * reach));
                if (q > 0)
                {
                    at.Ridge[v.Order] = Math.Max(at.Ridge[v.Order], Math.Sqrt(q) * Math.Min(1, width / _texel));
                }
            }
        }
    }

    private void Shade(int texel, LeafMaps maps, double x, double y, double t, bool stalk, double margin, double hole, double gap, ReadOnlySpan<double> mask, ReadOnlySpan<double> ridge, double coverage)
    {
        var r = _recipe;
        double3 front, back, through;
        double thickness, roughFront, roughBack;
        if (stalk)
        {
            var s = r.Stalk * _hue;
            front = s;
            back = s * 1.1;
            through = r.Transmittance * 0.25;
            thickness = 1;
            roughFront = r.FrontRoughness + 0.1;
            roughBack = r.BackRoughness;
        }
        else
        {
            // Petiole-to-tip: the base a little lighter and yellower, the tip a little darker.
            var gradient = new double3(1 + (0.14 * (1 - t)), 1 + (0.08 * (1 - t)), 1 - (0.05 * (1 - t))) * (1 - (0.06 * t));
            var n1 = GradientNoise.Sample(_mottle, new double3(x * 22, y * 22, 0));
            var n2 = GradientNoise.Sample(_mottle, new double3(x * 70, y * 70, 3.5));
            var mottle = 1 + (0.06 * n1) + (0.03 * n2);

            // Areoles a touch darker in their middle than at the veinlets.
            var areole = 1 - (0.07 * Math.Clamp(gap / (0.5 * r.VeinletSpacing), 0, 1));
            front = r.Front * _hue * gradient * (mottle * areole);
            back = r.Back * _hue * gradient * (1 + (0.6 * (mottle - 1)));

            var veinFront = r.Vein * _hue * gradient;
            var veinBack = veinFront * Ratio(r.Back, r.Front) * 1.1;
            var (mf, mb, shadow, thick, rough) = (0.0, 0.0, 0.0, 0.35, 0.0);
            for (var o = 0; o < 4; o++)
            {
                mf = Math.Max(mf, mask[o] * FrontContrast[o]);
                mb = Math.Max(mb, mask[o] * BackContrast[o]);
                shadow = Math.Max(shadow, mask[o] * Shadow[o]);
                thick = Math.Max(thick, 0.35 + (ridge[o] * (Thick[o] - 0.35)));
                rough = Math.Max(rough, mask[o]);
            }

            front = Lerp(front, veinFront, mf);
            back = Lerp(back, veinBack, mb);
            through = r.Transmittance * _hue * (1 - shadow);

            // Thinner, so more translucent, towards the margin.
            var rim = Math.Clamp(margin / 0.02, 0, 1);
            thickness = thick * (0.75 + (0.25 * rim));
            through *= 1 + (0.25 * (1 - rim));

            // Age: yellowing from the margin and tip, in patches.
            var patch = 0.5 + (0.5 * GradientNoise.Sample(_patches, new double3(x * 8, y * 8, 0)));
            var ageMask = Math.Clamp(_age * ((0.8 * (1 - Math.Clamp(margin / (0.25 * _outline.HalfWidth), 0, 1))) + (0.5 * Smooth(0.65, 1, t)) + (0.6 * patch) - 0.25), 0, 1);
            front = Lerp(front, Yellow * (1 - (0.4 * mf)), ageMask);
            back = Lerp(back, Yellow * 1.1, ageMask);
            through = Lerp(through, YellowThrough, 0.7 * ageMask);

            // Necrotic spots with a yellow halo, and a brown rim around insect holes.
            var necrosis = 0.0;
            var halo = 0.0;
            foreach (var (sx, sy, sr) in _spots)
            {
                var d = Math.Sqrt(((x - sx) * (x - sx)) + ((y - sy) * (y - sy))) / sr;
                necrosis = Math.Max(necrosis, Math.Clamp((1.1 - d) / 0.25, 0, 1));
                halo = Math.Max(halo, Math.Clamp((1.9 - d) / 0.8, 0, 1));
            }

            if (_holes.Length > 0)
            {
                necrosis = Math.Max(necrosis, Math.Clamp(1 - ((hole - _texel) / (0.006 + _texel)), 0, 1));
            }

            front = Lerp(Lerp(front, Yellow * 0.8, 0.5 * halo), Necrotic, necrosis);
            back = Lerp(Lerp(back, Yellow, 0.4 * halo), Necrotic * 1.4, necrosis);
            through = Lerp(through, Necrotic * 0.5, necrosis);
            thickness = Lerp(thickness, 0.3, necrosis);
            roughFront = r.FrontRoughness + (0.08 * rough) + (0.3 * necrosis);
            roughBack = r.BackRoughness + (0.1 * necrosis);
        }

        maps.Albedo[texel * 4] = Unit(front.X);
        maps.Albedo[(texel * 4) + 1] = Unit(front.Y);
        maps.Albedo[(texel * 4) + 2] = Unit(front.Z);
        maps.Albedo[(texel * 4) + 3] = (float)coverage;
        maps.Back[texel * 3] = Unit(back.X);
        maps.Back[(texel * 3) + 1] = Unit(back.Y);
        maps.Back[(texel * 3) + 2] = Unit(back.Z);
        maps.Transmittance[texel * 3] = Unit(through.X);
        maps.Transmittance[(texel * 3) + 1] = Unit(through.Y);
        maps.Transmittance[(texel * 3) + 2] = Unit(through.Z);
        maps.Thickness[texel] = Unit(thickness);
        maps.Roughness[texel * 2] = Unit(roughFront);
        maps.Roughness[(texel * 2) + 1] = Unit(roughBack);
    }

    // The coarse distance to the midrib or a secondary, bilinear.
    private double Major(double x, double y)
    {
        var fx = Math.Clamp((x - _majorLeft) / _majorCell, 0, _majorColumns - 1.001);
        var fy = Math.Clamp((y + 0.01) / _majorCell, 0, _majorRows - 1.001);
        var (c, r) = ((int)fx, (int)fy);
        var (u, v) = (fx - c, fy - r);
        var a = _major[(r * _majorColumns) + c];
        var b = _major[(r * _majorColumns) + c + 1];
        var d = _major[((r + 1) * _majorColumns) + c];
        var e = _major[((r + 1) * _majorColumns) + c + 1];
        return ((a + ((b - a) * u)) * (1 - v)) + ((d + ((e - d) * u)) * v);
    }

    // A segment reaches the texels it can change: those its line or its ridge covers, up to three quarters of a texel or
    // half a texel past its edge, and those whose gap to it is under half a veinlet spacing, past which an areole is no
    // darker. A little more allows for rounding.
    private void AddSegment(LeafVenation veins, int from, int to, double radiusFrom, double radiusTo, byte order)
    {
        var reach = Math.Max(0.75 * _texel, Math.Max(radiusFrom, radiusTo) + (0.5 * Math.Max(_texel, _recipe.VeinletSpacing)));
        _segments.Add(new Segment(
            veins.X(from), veins.Y(from), veins.X(to), veins.Y(to), radiusFrom, radiusTo, 1.000001 * reach, Math.Clamp(order - 1, 0, 3)));
    }

    private static double3 Ratio(double3 a, double3 b) => new(a.X / Math.Max(b.X, 1e-6), a.Y / Math.Max(b.Y, 1e-6), a.Z / Math.Max(b.Z, 1e-6));

    private static double3 Lerp(double3 a, double3 b, double t) => a + ((b - a) * t);

    private static double Lerp(double a, double b, double t) => a + ((b - a) * t);

    private static double Smooth(double from, double to, double x)
    {
        var q = Math.Clamp((x - from) / (to - from), 0, 1);
        return q * q * (3 - (2 * q));
    }

    private static float Unit(double value) => (float)Math.Clamp(value, 0, 1);

    /// <summary>A stretch of vein: its ends, its radius at each, how far from it a texel can change, and its order, 0 to 3.</summary>
    private readonly record struct Segment(double Ax, double Ay, double Bx, double By, double Ra, double Rb, double Reach, int Order)
    {
        public double SquaredDistance(double x, double y, out double along)
        {
            var (dx, dy) = (Bx - Ax, By - Ay);
            var length = (dx * dx) + (dy * dy);
            along = length > 0 ? Math.Clamp((((x - Ax) * dx) + ((y - Ay) * dy)) / length, 0, 1) : 0;
            var (px, py) = (Ax + (dx * along) - x, Ay + (dy * along) - y);
            return (px * px) + (py * py);
        }
    }

    /// <summary>What a row gathers for one texel before it is shaded.</summary>
    private struct Texel(double edge)
    {
        public double X;
        public double Edge = edge;
        public double Hole;
        public double Coverage;
        public double Gap = double.MaxValue;
        public Orders Mask;
        public Orders Ridge;
    }

    /// <summary>A value for each vein order.</summary>
    [InlineArray(4)]
    private struct Orders
    {
        private double _first;
    }

    /// <summary>Segments by the rows they reach: <see cref="Advance"/> gives each row's, from row 0 down.</summary>
    private sealed class RowSpans
    {
        private readonly int[] _head;
        private readonly int[] _next;
        private readonly int[] _last;
        private readonly int[] _active;
        private int _count;

        public RowSpans(int rows, int segments)
        {
            _head = new int[rows];
            Array.Fill(_head, -1);
            _next = new int[segments];
            _last = new int[segments];
            _active = new int[segments];
        }

        public void Add(int segment, int first, int last)
        {
            if (last < 0 || first >= _head.Length || last < first)
            {
                return;
            }

            first = Math.Max(first, 0);
            _last[segment] = last;
            _next[segment] = _head[first];
            _head[first] = segment;
        }

        public ReadOnlySpan<int> Advance(int row)
        {
            var kept = 0;
            for (var i = 0; i < _count; i++)
            {
                if (_last[_active[i]] >= row)
                {
                    _active[kept++] = _active[i];
                }
            }

            for (var s = _head[row]; s >= 0; s = _next[s])
            {
                _active[kept++] = s;
            }

            _count = kept;
            return _active.AsSpan(0, kept);
        }
    }
}
