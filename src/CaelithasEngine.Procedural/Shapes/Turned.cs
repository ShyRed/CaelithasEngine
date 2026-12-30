using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>Surfaces for a <see cref="Sheet"/> that are turned round an axis, as on a lathe or a potter's wheel.</summary>
[Deterministic]
public static class Turned
{
    /// <summary>A line turned round +Y.</summary>
    /// <remarks>
    /// Along counts its points and around the radians from +X towards −Z. The line runs smoothly through its points. One given twice makes a sharp corner: put both numbers into
    /// <see cref="Sheet.Keep"/>. A line that goes up outside, over the brim and down again inside makes a vessel without a <see cref="Sheet.Thickness"/>.
    /// </remarks>
    /// <param name="points">Two or more: how far from the axis, and how high. Upwards the outer side looks away from the axis.</param>
    /// <exception cref="ArgumentException">There are fewer than two, or one lies three times in one place.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A radius is negative, or something isn't finite.</exception>
    /// <example>
    /// <code>
    /// var post = Turned.Line([(0.02f, 0), (0.03f, 0.05f), (0.018f, 0.1f), (0.025f, 0.4f)]);
    /// mesh.Lay(new Sheet { Rows = 12, Columns = 10, End = _ => 3 }, post);
    /// </code>
    /// </example>
    public static SheetSurface Line(params ReadOnlySpan<(float Radius, float Height)> points)
    {
        if (points.Length < 2)
        {
            throw new ArgumentException($"A line has two points at least, not {points.Length}.", nameof(points));
        }

        var last = points.Length - 1;
        var (values, slopes, lengths) = (new (double R, double H)[last + 1], new (double R, double H)[last + 1], new double[last]);
        for (var i = 0; i <= last; i++)
        {
            var (radius, height) = points[i];
            if (!(radius >= 0) || !float.IsFinite(radius + height))
            {
                throw new ArgumentOutOfRangeException(nameof(points), points[i], $"Point {i}: the radius is 0 or more, and both numbers are finite.");
            }

            values[i] = (radius, height);
            if (i > 0)
            {
                var (r, h) = (values[i].R - values[i - 1].R, values[i].H - values[i - 1].H);
                lengths[i - 1] = Math.Sqrt((r * r) + (h * h));
                if (i > 1 && lengths[i - 1] == 0 && lengths[i - 2] == 0)
                {
                    throw new ArgumentException($"Point {i} lies in one place with the two before it; twice makes a corner.", nameof(points));
                }
            }
        }

        // The slope at each point is that of the parabola through it and its neighbours, up to a corner and no further.
        for (var i = 0; i <= last; i++)
        {
            var (before, after) = (i > 0 && lengths[i - 1] > 0, i < last && lengths[i] > 0);
            slopes[i] = (before, after) switch
            {
                (true, true) => Mix(Rise(i - 1), Rise(i), lengths[i] / (lengths[i - 1] + lengths[i])),
                (false, true) => i + 1 < last && lengths[i + 1] > 0 ? Mix(Rise(i), Rise(i + 1), 1 + (lengths[i] / (lengths[i] + lengths[i + 1]))) : Rise(i),
                (true, false) => i > 1 && lengths[i - 2] > 0 ? Mix(Rise(i - 1), Rise(i - 2), 1 + (lengths[i - 1] / (lengths[i - 1] + lengths[i - 2]))) : Rise(i - 1),
                _ => (0, 0),
            };
        }

        return (along, around) =>
        {
            var t = Math.Clamp((double)along, 0, last);
            var i = Math.Min((int)t, last - 1);
            var (s, length, p, q, m, n) = (t - i, lengths[i], values[i], values[i + 1], slopes[i], slopes[i + 1]);
            var (s2, s3) = (s * s, s * s * s);
            var (h00, h10, h01, h11) = ((2 * s3) - (3 * s2) + 1, (s3 - (2 * s2) + s) * length, (3 * s2) - (2 * s3), (s3 - s2) * length);
            var radius = Math.Max((h00 * p.R) + (h10 * m.R) + (h01 * q.R) + (h11 * n.R), 0);
            var height = (h00 * p.H) + (h10 * m.H) + (h01 * q.H) + (h11 * n.H);
            var (sin, cos) = (DetMath.Sin(around), DetMath.Cos(around));
            return new Vector3((float)(radius * cos), (float)height, (float)(-radius * sin));
        };

        (double R, double H) Rise(int i) => ((values[i + 1].R - values[i].R) / lengths[i], (values[i + 1].H - values[i].H) / lengths[i]);

        // As much of the first, the rest of the second.
        static (double R, double H) Mix((double R, double H) a, (double R, double H) b, double share)
            => ((share * a.R) + ((1 - share) * b.R), (share * a.H) + ((1 - share) * b.H));
    }
}
