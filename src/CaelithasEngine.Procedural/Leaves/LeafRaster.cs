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
[Deterministic]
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
    private readonly LeafVenation _veins;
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

    // Segments: endpoints, radii at each end, order (0 to 3), in a grid over the leaf's frame.
    private readonly List<double> _ax = [], _ay = [], _bx = [], _by = [], _ra = [], _rb = [];
    private readonly List<int> _so = [];
    private readonly int[] _cellHead;
    private readonly List<int> _cellNext = [], _cellItem = [];
    private readonly double _gridLeft, _gridBottom, _gridCell;
    private readonly int _gridColumns, _gridRows;
    private readonly int[] _edgeHead;
    private readonly List<int> _edgeNext = [], _edgeItem = [];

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
        _veins = veins;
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

        // The vein segments, gridded with a reach that covers their width, a texel and the areoles' shading.
        var reach = LeafVenation.Midrib + (2 * _texel) + (0.6 * recipe.VeinletSpacing);
        _gridCell = Math.Max(0.01, reach);
        _gridLeft = xMin - reach;
        _gridBottom = -outline.Petiole - reach;
        _gridColumns = (int)Math.Ceiling((xMax - xMin + (2 * reach)) / _gridCell) + 1;
        _gridRows = (int)Math.Ceiling((height + (2 * reach)) / _gridCell) + 1;
        _cellHead = new int[_gridColumns * _gridRows];
        Array.Fill(_cellHead, -1);
        for (var i = 0; i < veins.Count; i++)
        {
            var p = veins.Parent(i);
            if (p >= 0)
            {
                // At a junction the child's own radius runs to its parent, so a secondary does not swell to the midrib's.
                AddSegment(p, i, veins.Order(p) == veins.Order(i) ? veins.Radius(p) : veins.Radius(i), veins.Radius(i), veins.Order(i), reach);
            }
        }

        var joins = veins.Joins;
        for (var j = 0; j + 1 < joins.Count; j += 2)
        {
            var (a0, b0) = (joins[j], joins[j + 1]);
            var r = Math.Min(veins.Radius(a0), veins.Radius(b0));
            AddSegment(a0, b0, r, r, Math.Max(veins.Order(a0), veins.Order(b0)), reach);
        }

        // The outline's segments, in the same grid, each in the cells within two texels of it.
        _edgeHead = new int[_gridColumns * _gridRows];
        Array.Fill(_edgeHead, -1);
        var contour = outline.Contour;
        for (var k = 0; k < contour.Length; k++)
        {
            var (from, to) = (contour[k], contour[(k + 1) % contour.Length]);
            var margin = 2 * _texel;
            var c0 = Math.Clamp((int)Math.Floor((Math.Min(from.X, to.X) - margin - _gridLeft) / _gridCell), 0, _gridColumns - 1);
            var c1 = Math.Clamp((int)Math.Floor((Math.Max(from.X, to.X) + margin - _gridLeft) / _gridCell), 0, _gridColumns - 1);
            var r0 = Math.Clamp((int)Math.Floor((Math.Min(from.Y, to.Y) - margin - _gridBottom) / _gridCell), 0, _gridRows - 1);
            var r1 = Math.Clamp((int)Math.Floor((Math.Max(from.Y, to.Y) + margin - _gridBottom) / _gridCell), 0, _gridRows - 1);
            for (var r = r0; r <= r1; r++)
            {
                for (var c = c0; c <= c1; c++)
                {
                    _edgeItem.Add(k);
                    _edgeNext.Add(_edgeHead[(r * _gridColumns) + c]);
                    _edgeHead[(r * _gridColumns) + c] = _edgeItem.Count - 1;
                }
            }
        }

        // The bulges between secondaries peak half a spacing from them.
        _halfSpacing = 0.5 * 0.7 / Math.Max(2, veins.SecondaryPairs + 1) * DetMath.Sin(Math.Clamp(recipe.SecondaryAngle, 0.3, 1.4));
        _majorCell = Math.Max(0.004, 2 * _texel);
        _majorColumns = (int)Math.Ceiling((xMax - xMin + 0.02) / _majorCell) + 1;
        _majorRows = (int)Math.Ceiling((1.02 + 0.02) / _majorCell) + 1;
        _major = new double[_majorColumns * _majorRows];
        var majors = new List<int>();
        for (var i = 0; i < _so.Count; i++)
        {
            if (_so[i] <= 1)
            {
                majors.Add(i);
            }
        }

        for (var r = 0; r < _majorRows; r++)
        {
            for (var c = 0; c < _majorColumns; c++)
            {
                var (x, y) = (xMin - 0.01 + (c * _majorCell), -0.01 + (r * _majorCell));
                var nearest = double.MaxValue;
                foreach (var s in majors)
                {
                    nearest = Math.Min(nearest, SegmentDistance(s, x, y, out _));
                }

                _major[(r * _majorColumns) + c] = nearest;
            }
        }

        _majorLeft = xMin - 0.01;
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
        Span<double> mask = stackalloc double[4];
        Span<double> ridge = stackalloc double[4];
        var crossings = new List<double>();
        for (var j = 0; j < side; j++)
        {
            context.ThrowIfCancelled();
            var rowY = 1 - ((((y0 + j + 0.5) / size) - _vTip) / _scale);
            Crossings(rowY, crossings);
            for (var i = 0; i < side; i++)
            {
                var u = (x0 + i + 0.5) / size;
                var y = rowY;
                var x = ((u - _u0) / _scale) - Bend(y);
                var edge = Inside(x, y, crossings);
                var marginDistance = MarginDistance(x, y);
                var hole = Hole(x, y);
                var coverage = Math.Clamp(0.5 + (Math.Min(edge, hole) / _texel), 0, 1);
                if (coverage <= 0)
                {
                    continue;
                }

                var texel = ((y0 + j) * size) + x0 + i;
                mask.Clear();
                ridge.Clear();
                var gap = Veins(x, y, mask, ridge);
                var stalk = y < 0;
                var t = Math.Clamp(y, 0, 1);
                Shade(texel, maps, x, y, t, stalk, marginDistance, hole, gap, mask, ridge, coverage);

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

    // The midrib's sideways bow: a gentle curve, zero at both ends.
    private double Bend(double y) => _bend * 4 * Math.Clamp(y, 0, 1) * (1 - Math.Clamp(y, 0, 1));

    // Signed distance in blade lengths to the outline, positive inside, exact within two texels and clamped beyond:
    // inside by the row's crossings, distance from the outline's segments near the point.
    private double Inside(double x, double y, List<double> crossings)
    {
        var inside = false;
        foreach (var c in crossings)
        {
            inside ^= c < x;
        }

        var reach = 2 * _texel;
        var nearest = reach;
        var column = Math.Clamp((int)Math.Floor((x - _gridLeft) / _gridCell), 0, _gridColumns - 1);
        var row = Math.Clamp((int)Math.Floor((y - _gridBottom) / _gridCell), 0, _gridRows - 1);
        var contour = _outline.Contour;
        for (var e = _edgeHead[(row * _gridColumns) + column]; e >= 0; e = _edgeNext[e])
        {
            var k = _edgeItem[e];
            var a = contour[k];
            var b = contour[(k + 1) % contour.Length];
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var length = (dx * dx) + (dy * dy);
            var along = length > 0 ? Math.Clamp((((x - a.X) * dx) + ((y - a.Y) * dy)) / length, 0, 1) : 0;
            var (px, py) = (a.X + (dx * along) - x, a.Y + (dy * along) - y);
            nearest = Math.Min(nearest, Math.Sqrt((px * px) + (py * py)));
        }

        return inside ? nearest : -nearest;
    }

    // Where the outline crosses the row at y, as x positions.
    private void Crossings(double y, List<double> crossings)
    {
        crossings.Clear();
        var contour = _outline.Contour;
        for (var k = 0; k < contour.Length; k++)
        {
            var a = contour[k];
            var b = contour[(k + 1) % contour.Length];
            if ((a.Y <= y) != (b.Y <= y))
            {
                crossings.Add(a.X + ((y - a.Y) / (b.Y - a.Y) * (b.X - a.X)));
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

    // Each order's line coverage and cross-section, and the distance to the nearest vein's edge.
    private double Veins(double x, double y, Span<double> mask, Span<double> ridge)
    {
        var gap = double.MaxValue;
        var c = Math.Clamp((int)Math.Floor((x - _gridLeft) / _gridCell), 0, _gridColumns - 1);
        var r = Math.Clamp((int)Math.Floor((y - _gridBottom) / _gridCell), 0, _gridRows - 1);
        for (var e = _cellHead[(r * _gridColumns) + c]; e >= 0; e = _cellNext[e])
        {
            var s = _cellItem[e];
            var d = SegmentDistance(s, x, y, out var along);
            var radius = _ra[s] + ((_rb[s] - _ra[s]) * along);
            gap = Math.Min(gap, d - radius);
            var o = _so[s];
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

            mask[o] = Math.Max(mask[o], cover);
            var reach = Math.Max(radius, 0.75 * _texel);
            var q = 1 - ((d * d) / (reach * reach));
            if (q > 0)
            {
                ridge[o] = Math.Max(ridge[o], Math.Sqrt(q) * Math.Min(1, width / _texel));
            }
        }

        return Math.Max(0, gap);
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

    private void AddSegment(int from, int to, double radiusFrom, double radiusTo, byte order, double reach)
    {
        var s = _ax.Count;
        _ax.Add(_veins.X(from));
        _ay.Add(_veins.Y(from));
        _bx.Add(_veins.X(to));
        _by.Add(_veins.Y(to));
        _ra.Add(radiusFrom);
        _rb.Add(radiusTo);
        _so.Add(Math.Clamp(order - 1, 0, 3));
        var c0 = Math.Clamp((int)Math.Floor((Math.Min(_ax[s], _bx[s]) - reach - _gridLeft) / _gridCell), 0, _gridColumns - 1);
        var c1 = Math.Clamp((int)Math.Floor((Math.Max(_ax[s], _bx[s]) + reach - _gridLeft) / _gridCell), 0, _gridColumns - 1);
        var r0 = Math.Clamp((int)Math.Floor((Math.Min(_ay[s], _by[s]) - reach - _gridBottom) / _gridCell), 0, _gridRows - 1);
        var r1 = Math.Clamp((int)Math.Floor((Math.Max(_ay[s], _by[s]) + reach - _gridBottom) / _gridCell), 0, _gridRows - 1);
        for (var r = r0; r <= r1; r++)
        {
            for (var c = c0; c <= c1; c++)
            {
                _cellItem.Add(s);
                _cellNext.Add(_cellHead[(r * _gridColumns) + c]);
                _cellHead[(r * _gridColumns) + c] = _cellItem.Count - 1;
            }
        }
    }

    private double SegmentDistance(int s, double x, double y, out double along)
    {
        var (dx, dy) = (_bx[s] - _ax[s], _by[s] - _ay[s]);
        var length = (dx * dx) + (dy * dy);
        along = length > 0 ? Math.Clamp((((x - _ax[s]) * dx) + ((y - _ay[s]) * dy)) / length, 0, 1) : 0;
        var (px, py) = (_ax[s] + (dx * along) - x, _ay[s] + (dy * along) - y);
        return Math.Sqrt((px * px) + (py * py));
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
}
