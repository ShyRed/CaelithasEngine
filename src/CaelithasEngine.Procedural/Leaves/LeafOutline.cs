using System.Numerics;
using System.Runtime.Intrinsics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Leaves;

/// <summary>
/// One leaf's blade outline in its own frame: +Y along the midrib from the blade's base (0) to its tip (1), X across,
/// the petiole from −<see cref="Petiole"/> to 0. Units are blade lengths.
/// </summary>
/// <remarks>
/// The smooth half-width is a superellipse from the base to the widest point and a tapered superellipse from there to
/// the tip, tabulated at <see cref="Samples"/> + 1 points. The margin then moves in from it, on each side, by rounded
/// lobes and forward-pointing serrate teeth whose tips sit at the secondaries' ends, as in Bilsborough et al. 2011's
/// model, where a tooth forms where a vein meets the margin (docs/research/nature-leaf-generator.md). Until
/// <see cref="Margin"/> has run, only the smooth outline can be read: <see cref="LeafVenation"/> calls it once, as the
/// secondaries place the teeth.
/// </remarks>
[VisualOutput]
internal sealed class LeafOutline
{
    public const int Samples = 2048;

    private readonly double[] _smooth = new double[Samples + 1];
    private readonly double[] _right = new double[Samples + 1];
    private readonly double[] _left = new double[Samples + 1];
    private readonly double[] _offsetRight = new double[Samples + 1];
    private readonly double[] _offsetLeft = new double[Samples + 1];

    // Each sample's shift along the margin, in blade lengths of arc, and the margin's arc length: a tooth's point leans
    // towards the leaf's tip, which an offset across the margin alone cannot draw.
    private readonly double[] _shiftRight = new double[Samples + 1];
    private readonly double[] _shiftLeft = new double[Samples + 1];
    private readonly double[] _arcRight = new double[Samples + 1];
    private readonly double[] _arcLeft = new double[Samples + 1];

    public LeafOutline(in LeafRecipe recipe, Seed seed)
    {
        Aspect = Between(recipe.Aspect.Min, recipe.Aspect.Max, seed.At(0));
        HalfWidth = 0.5 / Aspect;
        Petiole = Between(recipe.Petiole.Min, recipe.Petiole.Max, seed.At(1));
        var widest = Math.Clamp(recipe.WidestAt + (0.04 * Signed(seed.At(2))), 0.1, 0.9);
        RightScale = 1 + (recipe.Asymmetry * Signed(seed.At(3)));
        LeftScale = 2 - RightScale;
        StalkRadius = 0.009;
        for (var k = 0; k <= Samples; k++)
        {
            var t = (double)k / Samples;
            double h;
            if (t < widest)
            {
                var u = 1 - (t / widest);
                h = HalfWidth * Root(1 - Power(u, recipe.BaseRoundness), recipe.BaseRoundness);
            }
            else
            {
                var v = (t - widest) / (1 - widest);
                var shoulder = 1 - Power(v, recipe.TipShoulder);
                h = shoulder <= 0 ? 0 : HalfWidth * DetMath.Pow(shoulder, recipe.TipAcumen / recipe.TipShoulder);

                // A drawn-out point: the sides curve in near the tip only.
                if (recipe.TipPoint > 0)
                {
                    h *= Power(1 - v, recipe.TipPoint * v * v * v);
                }
            }

            _smooth[k] = h;
        }
    }

    /// <summary>The blade's length over its widest width before the margin moves in.</summary>
    public double Aspect { get; }

    /// <summary>The widest half-width, before asymmetry.</summary>
    public double HalfWidth { get; }

    /// <summary>The petiole's length.</summary>
    public double Petiole { get; }

    /// <summary>The petiole's half-width.</summary>
    public double StalkRadius { get; }

    public double RightScale { get; }

    public double LeftScale { get; }

    /// <summary>The smooth half-width at <paramref name="t"/> on one side, before lobes and teeth.</summary>
    public double Smooth(double t, bool right) => Sample(_smooth, t) * (right ? RightScale : LeftScale);

    /// <summary>The margin's distance from the midrib at <paramref name="t"/> on one side.</summary>
    public double Edge(double t, bool right) => Sample(right ? _right : _left, t);

    /// <summary>
    /// The outline as a polygon in the leaf's frame, petiole included, from the petiole's base up the right side, over
    /// the tip and down the left; the last point joins the first. Empty until <see cref="Margin"/> has run.
    /// </summary>
    public double2[] Contour { get; private set; } = [];

    /// <summary>
    /// Moves the margin in from the smooth outline: tooth tips at <paramref name="rightTips"/> and
    /// <paramref name="leftTips"/> (ascending blade positions, usually the secondaries' ends), rounded sinuses between
    /// them <paramref name="lobe"/> deep, and serrate teeth <paramref name="tooth"/> deep with <paramref name="minor"/>
    /// smaller teeth between, all as shares of the half-width. Minor teeth sit only between the first
    /// <paramref name="veined"/> tips of a side, the veins' ends; the small teeth past them towards the tip are simple.
    /// Each interval's depths vary by up to a quarter, from <paramref name="seed"/>.
    /// </summary>
    public void Margin(ReadOnlySpan<double> rightTips, ReadOnlySpan<double> leftTips, (int Right, int Left) veined, double lobe, double tooth, int minor, double minorDepth, Seed seed)
    {
        // A tooth where the outline turns more sharply than the tooth is deep, such as a rhombic leaf's shoulder,
        // would fold the margin over: the margin is entire there.
        var depth = (lobe + tooth) * HalfWidth;
        var keptRight = Sharp(rightTips, ref veined.Right, depth);
        var keptLeft = Sharp(leftTips, ref veined.Left, depth);
        Offsets(true, keptRight, veined.Right, lobe, tooth, minor, minorDepth, seed.At(0));
        Offsets(false, keptLeft, veined.Left, lobe, tooth, minor, minorDepth, seed.At(1));
        for (var k = 0; k <= Samples; k++)
        {
            var right = _smooth[k] * RightScale;
            var left = _smooth[k] * LeftScale;
            _right[k] = Math.Max(right - _offsetRight[k], 0.15 * right);
            _left[k] = Math.Max(left - _offsetLeft[k], 0.15 * left);
        }

        var line = new Polyline((2 * Samples) + 8);
        line.Add(new double2(StalkRadius, -Petiole));
        line.Add(new double2(StalkRadius, 0));
        Side(line, true);
        line.Add(new double2(0, 1));
        Side(line, false);
        line.Add(new double2(-StalkRadius, 0));
        line.Add(new double2(-StalkRadius, -Petiole));
        var points = line.ToArray();
        Contour = points;

        // The edge tables follow the outline: at each sample, the innermost crossing on that side; where none is
        // found, the offset straight across.
        var (right0, left0) = ((double[])_right.Clone(), (double[])_left.Clone());
        Array.Fill(_right, double.MaxValue);
        Array.Fill(_left, double.MaxValue);
        for (var i = 0; i + 1 < points.Length; i++)
        {
            var (a, b) = (points[i], points[i + 1]);
            if (a.X * b.X <= 0 || Math.Max(a.Y, b.Y) < 0)
            {
                continue;
            }

            var table = a.X > 0 ? _right : _left;
            var k0 = Math.Max(0, (int)Math.Ceiling(Math.Min(a.Y, b.Y) * Samples));
            var k1 = Math.Min(Samples, (int)Math.Floor(Math.Max(a.Y, b.Y) * Samples));
            for (var k = k0; k <= k1; k++)
            {
                var y = (double)k / Samples;
                var x = a.Y == b.Y ? Math.Min(Math.Abs(a.X), Math.Abs(b.X)) : Math.Abs(a.X + ((y - a.Y) / (b.Y - a.Y) * (b.X - a.X)));
                table[k] = Math.Min(table[k], x);
            }
        }

        for (var k = 0; k <= Samples; k++)
        {
            _right[k] = _right[k] == double.MaxValue ? right0[k] : _right[k];
            _left[k] = _left[k] == double.MaxValue ? left0[k] : _left[k];
        }
    }

    /// <summary>The tooth tips on one side: local minima of the margin's inward offset with a sinus on either side deeper than <paramref name="least"/>.</summary>
    public int Teeth(bool right, double least)
    {
        var offset = right ? _offsetRight : _offsetLeft;
        var count = 0;
        var k = 1;
        while (k < Samples)
        {
            // A tip, or the end of the entire margin below the first tip or above the last.
            if ((offset[k] <= offset[k - 1] && offset[k] < offset[k + 1]) || (offset[k] < offset[k - 1] && offset[k] <= offset[k + 1]))
            {
                // A tip: a sinus on either side must be deep enough to count.
                var deepest = 0.0;
                for (var j = k - 1; j >= 0 && offset[j] >= offset[j + 1]; j--)
                {
                    deepest = Math.Max(deepest, offset[j] - offset[k]);
                }

                for (var j = k + 1; j <= Samples && offset[j] >= offset[j - 1]; j++)
                {
                    deepest = Math.Max(deepest, offset[j] - offset[k]);
                }

                if (deepest >= least)
                {
                    count++;
                }
            }

            k++;
        }

        return count;
    }

    /// <summary>The widest width across both sides, margin included.</summary>
    public double Width()
    {
        var widest = 0.0;
        for (var k = 0; k <= Samples; k++)
        {
            widest = Math.Max(widest, _right[k] + _left[k]);
        }

        return widest;
    }

    // The tips where the smooth outline's radius of curvature is at least three times the teeth's depth.
    private double[] Sharp(ReadOnlySpan<double> tips, ref int veined, double depth)
    {
        var kept = new List<double>(tips.Length);
        var veinedKept = 0;
        for (var i = 0; i < tips.Length; i++)
        {
            var k = Math.Clamp((int)Math.Round(tips[i] * Samples), 1, Samples - 1);
            var slope = (_smooth[k + 1] - _smooth[k - 1]) * Samples / 2;
            var bend = Math.Abs(_smooth[k + 1] - (2 * _smooth[k]) + _smooth[k - 1]) * Samples * Samples;
            var norm = Math.Sqrt(1 + (slope * slope));
            if (bend * 3 * depth <= norm * norm * norm)
            {
                kept.Add(tips[i]);
                veinedKept += i < veined ? 1 : 0;
            }
        }

        veined = veinedKept;
        return [.. kept];
    }

    // One side's margin, base to tip on the right and tip to base on the left: the smooth outline moved in along its
    // normal by the offset and along itself by the shift, so teeth keep their shape where the margin runs at a slant
    // and lean towards the tip. Below the blade's width the petiole's edge runs up into it.
    private void Side(Polyline points, bool right)
    {
        var scale = right ? RightScale : LeftScale;
        var (offset, shift, arc) = right ? (_offsetRight, _shiftRight, _arcRight) : (_offsetLeft, _shiftLeft, _arcLeft);
        var sign = right ? 1.0 : -1.0;
        var first = points.Count - 1;
        for (var i = 1; i < Samples; i++)
        {
            var k = right ? i : Samples - i;
            var t = (double)k / Samples;
            if (t < 0.2 && _smooth[k] * scale <= StalkRadius)
            {
                points.Add(new double2(sign * StalkRadius, t));
                continue;
            }

            // Where on the smooth outline this sample's point sits, after its shift along the margin.
            var at = shift[k] == 0 ? t : Along(arc, arc[k] + shift[k]);
            var n = Math.Clamp((int)Math.Round(at * Samples), 1, Samples - 1);
            var h = Sample(_smooth, at) * scale;
            var slope = (_smooth[n + 1] - _smooth[n - 1]) * scale * Samples / 2;
            var norm = Math.Sqrt(1 + (slope * slope));

            // An inward offset past the outline's radius of curvature would fold it over at a sharp corner.
            var bend = Math.Abs(_smooth[n + 1] - (2 * _smooth[n]) + _smooth[n - 1]) * scale * Samples * Samples;
            var radius = bend > 0 ? norm * norm * norm / bend : double.MaxValue;
            var o = Math.Min(Math.Min(offset[k], 0.85 * h), 0.8 * radius);
            points.AddUnlooped(new double2(sign * Math.Max(h - (o / norm), at < 0.2 ? StalkRadius : 0), at + (o * slope / norm)), first);
        }
    }

    // The blade position at arc length s along one side's smooth margin.
    private static double Along(double[] arc, double s)
    {
        if (s <= 0)
        {
            return 0;
        }

        if (s >= arc[Samples])
        {
            return 1;
        }

        var (low, high) = (0, Samples);
        while (high - low > 1)
        {
            var mid = (low + high) / 2;
            (low, high) = arc[mid] <= s ? (mid, high) : (low, mid);
        }

        return (low + ((s - arc[low]) / (arc[high] - arc[low]))) / Samples;
    }

    // Whether segments ab and cd cross, and where.
    private static bool Cross(double2 a, double2 b, double2 c, double2 d, out double2 at)
    {
        var (rx, ry, sx, sy) = (b.X - a.X, b.Y - a.Y, d.X - c.X, d.Y - c.Y);
        var denominator = (rx * sy) - (ry * sx);
        at = default;
        if (denominator == 0)
        {
            return false;
        }

        var u = (((c.X - a.X) * sy) - ((c.Y - a.Y) * sx)) / denominator;
        var v = (((c.X - a.X) * ry) - ((c.Y - a.Y) * rx)) / denominator;
        if (u <= 0 || u >= 1 || v <= 0 || v >= 1)
        {
            return false;
        }

        at = new double2(a.X + (rx * u), a.Y + (ry * u));
        return true;
    }

    // The inward offset and the shift along one side's margin, from the tooth tips.
    private void Offsets(bool right, ReadOnlySpan<double> tips, int veined, double lobe, double tooth, int minor, double minorDepth, Seed seed)
    {
        var (offset, shift, arc) = right ? (_offsetRight, _shiftRight, _arcRight) : (_offsetLeft, _shiftLeft, _arcLeft);
        Array.Clear(offset);
        Array.Clear(shift);

        // Teeth are spaced and shaped along the margin's length, not the midrib's, so they keep their shape where the
        // margin runs at a slant (Side).
        var scale = right ? RightScale : LeftScale;
        arc[0] = 0;
        for (var k = 1; k <= Samples; k++)
        {
            var dh = (_smooth[k] - _smooth[k - 1]) * scale;
            arc[k] = arc[k - 1] + Math.Sqrt((1.0 / Samples / Samples) + (dh * dh));
        }

        if (tips.Length < 2 || (lobe <= 0 && tooth <= 0))
        {
            return;
        }

        Span<double> at = stackalloc double[tips.Length];
        for (var i = 0; i < tips.Length; i++)
        {
            var x = Math.Clamp(tips[i], 0, 1) * Samples;
            var k = Math.Min((int)x, Samples - 1);
            at[i] = arc[k] + ((arc[k + 1] - arc[k]) * (x - k));
        }

        for (var k = 0; k <= Samples; k++)
        {
            var s = arc[k];
            if (s <= at[0] || s >= at[^1])
            {
                continue;
            }

            var i = 0;
            while (s > at[i + 1])
            {
                i++;
            }

            var interval = at[i + 1] - at[i];
            var phi = (s - at[i]) / interval;

            // The first interval grows in from the entire base, so the teeth do not start with a step; each interval's
            // depth varies a little, as real teeth do.
            var ramp = (i == 0 ? 0.35 + (0.65 * phi) : 1) * (1 + (0.25 * Signed(seed.At((ulong)i))));

            // Rounded sinuses: deeper lobes have narrower sinuses and broader lobes.
            var wave = DetMath.Sin(Math.PI * phi);
            var lobes = lobe * Power(wave * wave, 0.5 + (3 * lobe));

            // Serrate teeth: each interval is one primary tooth, from tip i's short concave back edge into the sinus
            // to tip i+1 along a long convex front edge. A doubly serrate margin carries minor teeth on that front
            // edge, their tips on the primary's outline, so the tips rise to the primary's point along one envelope.
            var (along, inward) = Serration(phi, PrimarySinus, PrimaryLean);
            var teeth = tooth * inward;
            var minors = i + 1 < veined ? minor : 0;
            if (minors > 0 && phi > PrimarySinus)
            {
                var r = (phi - PrimarySinus) / (1 - PrimarySinus) * (minors + 1);
                var m = Math.Min((int)r, minors);
                var u = r - m;
                var (minorAlong, minorInward) = Serration(u, MinorSinus, MinorLean);
                teeth += minorDepth * tooth * minorInward;
                along += (minorAlong - u) * (1 - PrimarySinus) / (minors + 1);
            }

            // Smaller towards the tip and base, where the blade narrows.
            var taper = Math.Sqrt(_smooth[k] / HalfWidth);
            offset[k] = HalfWidth * taper * ramp * (lobes + teeth);
            shift[k] = tooth > 0 ? (along - phi) * interval : 0;
        }
    }

    // Where a primary tooth's sinus sits in its interval, and how far back under its point: a negative lean
    // undercuts, so the point overhangs the sinus and leans towards the leaf's tip. A minor tooth is the same,
    // smaller and more hooked.
    private const double PrimarySinus = 0.12;
    private const double PrimaryLean = -0.05;
    private const double MinorSinus = 0.18;
    private const double MinorLean = -0.1;

    // A serrate tooth from one point (0) to the next (1): where along it (the point at 0 and 1, the sinus at
    // `lean`) and how far in (1 at the sinus) each step lies. The back edge drops from the point to the sinus,
    // slightly concave; the front edge rises from the sinus to the next point, convex, and meets it at an angle, so
    // with the undercut each point is acute and leans forward.
    private static (double Along, double Inward) Serration(double w, double sinus, double lean)
    {
        if (w < sinus)
        {
            var q = w / sinus;
            return (lean * q, Math.Sqrt(q) * (1.5 - (0.5 * q)));
        }

        var r = (w - sinus) / (1 - sinus);
        return (lean + ((1 - lean) * r), (1 - r) * (1 - (0.45 * r)));
    }

    // The outline as it is drawn, its coordinates in arrays of their own so the loop check reads four segments at once.
    private sealed class Polyline(int capacity)
    {
        private readonly double[] _x = new double[capacity];
        private readonly double[] _y = new double[capacity];

        public int Count { get; private set; }

        public void Add(double2 p)
        {
            (_x[Count], _y[Count]) = (p.X, p.Y);
            Count++;
        }

        // Adds a margin point; where its segment crosses one of the side's recent segments, the loop between them is cut
        // out at the crossing, so a tooth's undercut never folds the outline over itself.
        public void AddUnlooped(double2 p, int first)
        {
            var last = At(Count - 1);
            for (var j = LastCandidate(last, p, Count - 3, Math.Max(first, Count - 400)); j >= 0; j = LastCandidate(last, p, j - 1, Math.Max(first, Count - 400)))
            {
                if (Cross(At(j), At(j + 1), last, p, out var at))
                {
                    Count = j + 1;
                    Add(at);
                    break;
                }
            }

            Add(p);
        }

        public double2[] ToArray()
        {
            var points = new double2[Count];
            for (var i = 0; i < points.Length; i++)
            {
                points[i] = At(i);
            }

            return points;
        }

        private double2 At(int i) => new(_x[i], _y[i]);

        // The last segment from `from` down to `to` that Cross could find crossing cd, or −1. It is Cross's test in the
        // same arithmetic without the divisions: for doubles, 0 < n / d < 1 needs n and d of one sign and |n| < |d|.
        private int LastCandidate(double2 c, double2 d, int from, int to)
        {
            var (cx, cy) = (Vector256.Create(c.X), Vector256.Create(c.Y));
            var (sx, sy) = (Vector256.Create(d.X - c.X), Vector256.Create(d.Y - c.Y));
            var sign = Vector256.Create(-0.0);
            var j = from;
            for (; j - 3 >= to; j -= 4)
            {
                var ax = Vector256.Create(_x.AsSpan(j - 3, 4));
                var ay = Vector256.Create(_y.AsSpan(j - 3, 4));
                var rx = Vector256.Create(_x.AsSpan(j - 2, 4)) - ax;
                var ry = Vector256.Create(_y.AsSpan(j - 2, 4)) - ay;
                var denominator = (rx * sy) - (ry * sx);
                var flip = denominator & sign;
                var size = denominator ^ flip;
                var (px, py) = (cx - ax, cy - ay);
                var u = ((px * sy) - (py * sx)) ^ flip;
                var v = ((px * ry) - (py * rx)) ^ flip;
                var crossing = Vector256.GreaterThan(u, Vector256<double>.Zero) & Vector256.LessThan(u, size)
                    & Vector256.GreaterThan(v, Vector256<double>.Zero) & Vector256.LessThan(v, size);
                var found = crossing.ExtractMostSignificantBits();
                if (found != 0)
                {
                    return j - 3 + BitOperations.Log2(found);
                }
            }

            // The last three or fewer, left to Cross itself.
            return j >= to ? j : -1;
        }
    }

    private static double Sample(double[] table, double t)
    {
        if (t <= 0)
        {
            return table[0];
        }

        if (t >= 1)
        {
            return table[Samples];
        }

        var x = t * Samples;
        var k = Math.Min((int)x, Samples - 1);
        var f = x - k;
        return table[k] + ((table[k + 1] - table[k]) * f);
    }

    private static double Power(double x, double y) => x <= 0 ? 0 : x >= 1 ? 1 : DetMath.Pow(x, y);

    private static double Root(double x, double n) => x <= 0 ? 0 : DetMath.Pow(x, 1 / n);

    internal static double Between(double min, double max, Seed seed) => min + ((max - min) * seed.ToUnitDouble());

    internal static double Signed(Seed seed) => (2 * seed.ToUnitDouble()) - 1;
}
