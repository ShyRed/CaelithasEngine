namespace CaelithasEngine.Testing;

/// <summary>
/// LDR-FLIP: how different two sRGB pictures look to a person flipping between them, per pixel from 0 (the same) to 1
/// (as far apart as the metric goes). Tests use it for perceptual drift bounds on pictures of Visual Output, such as
/// Preview Contact Sheets (ADR 0029).
/// </summary>
/// <remarks>
/// <para>
/// Written from Andersson et al., "FLIP: A Difference Evaluator for Alternating Images" (Proc. ACM CGIT 3(2), 2020),
/// following NVIDIA's reference implementation (BSD-3-Clause, <c>notices/FLIP-LICENSE.txt</c>): the colour pipeline
/// filters both pictures by contrast sensitivity in YCxCz, compares them by HyAB distance in Hunt-adjusted L*a*b*, and
/// the feature pipeline compares their edges and points on luminance. The reference's constants and its default
/// viewing condition, a 0.7 m wide 3840-pixel monitor seen from 0.7 m (<see cref="DefaultPixelsPerDegree"/>), are kept.
/// </para>
/// <para>
/// Every filter is separable, as in the reference's C++ version, and the edges repeat outward. Work is in
/// <see cref="float"/>: the result is for bounds, never for hashing.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var map = Flip.Compare(locked.Pixels, fresh.Pixels, width, height);
/// Assert.True(map.Mean &lt;= 0.003 &amp;&amp; map.Percentile(0.99) &lt;= 0.02, $"FLIP mean {map.Mean}");
/// </code>
/// </example>
public static class Flip
{
    /// <summary>FLIP's default viewing condition: 3840 pixels across a 0.7 m monitor seen from 0.7 m, about 67 pixels per degree.</summary>
    public const double DefaultPixelsPerDegree = 0.7 * (3840.0 / 0.7) * (Math.PI / 180.0);

    private const float ColourExponent = 0.7f; // qc
    private const float FeatureExponent = 0.5f; // qf
    private const float ColourCut = 0.4f; // pc
    private const float ColourCutError = 0.95f; // pt
    private const float FeatureWidth = 0.082f; // w, degrees between a human edge filter's peak and trough

    // D65 white, and linear sRGB to XYZ and back, as in the reference.
    private const float WhiteX = 0.950428545f;
    private const float WhiteZ = 1.088900371f;

    private static readonly float[] Linear = SrgbToLinearTable();
    private static readonly float MaxColourError = MathF.Pow(HyAb(HuntLab(0, 1, 0), HuntLab(0, 0, 1)), ColourExponent);

    /// <summary>Compares two pictures of one size, 8-bit sRGB RGBA rows from the top; alpha is not read.</summary>
    /// <param name="reference">The picture the test is held to, <paramref name="width"/> × <paramref name="height"/> × 4 bytes.</param>
    /// <param name="test">The picture under test, the same size.</param>
    /// <param name="width">Pixels across.</param>
    /// <param name="height">Pixels down.</param>
    /// <param name="pixelsPerDegree">The viewing condition: pixels per degree of visual angle.</param>
    /// <returns>The error of every pixel.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A size or <paramref name="pixelsPerDegree"/> is not positive.</exception>
    /// <exception cref="ArgumentException">A picture's length is not <paramref name="width"/> × <paramref name="height"/> × 4.</exception>
    public static FlipErrorMap Compare(ReadOnlySpan<byte> reference, ReadOnlySpan<byte> test, int width, int height, double pixelsPerDegree = DefaultPixelsPerDegree)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (!(pixelsPerDegree > 0) || double.IsInfinity(pixelsPerDegree))
        {
            throw new ArgumentOutOfRangeException(nameof(pixelsPerDegree), pixelsPerDegree, "Pixels per degree must be positive and finite.");
        }

        var count = checked(width * height);
        if (reference.Length != count * 4 || test.Length != count * 4)
        {
            throw new ArgumentException($"Both pictures must hold {width} × {height} RGBA pixels, {count * 4} bytes; they hold {reference.Length} and {test.Length}.", nameof(test));
        }

        var filters = new Filters(pixelsPerDegree);
        var a = Prepare(reference, width, height, filters);
        var b = Prepare(test, width, height, filters);
        var cut = ColourCut * MaxColourError;
        var errors = new float[count];
        for (var p = 0; p < count; p++)
        {
            var dl = a.L[p] - b.L[p];
            var da = a.A[p] - b.A[p];
            var db = a.B[p] - b.B[p];
            var colour = MathF.Pow(MathF.Abs(dl) + MathF.Sqrt((da * da) + (db * db)), ColourExponent);
            colour = colour < cut
                ? (ColourCutError / cut) * colour
                : ColourCutError + (((colour - cut) / (MaxColourError - cut)) * (1f - ColourCutError));
            var feature = MathF.Max(MathF.Abs(a.Edge[p] - b.Edge[p]), MathF.Abs(a.Point[p] - b.Point[p]));
            feature = MathF.Pow(feature / MathF.Sqrt(2f), FeatureExponent);
            errors[p] = MathF.Pow(colour, 1f - feature);
        }

        return new FlipErrorMap(width, height, errors);
    }

    // One picture's Hunt-adjusted L*a*b* after contrast-sensitivity filtering, and its edge and point strengths.
    private static Prepared Prepare(ReadOnlySpan<byte> rgba, int width, int height, Filters filters)
    {
        var count = width * height;
        var y = new float[count];
        var cx = new float[count];
        var cz = new float[count];
        var luminance = new float[count];
        for (var p = 0; p < count; p++)
        {
            var (r, g, b) = (Linear[rgba[p * 4]], Linear[rgba[(p * 4) + 1]], Linear[rgba[(p * 4) + 2]]);
            var (x, yy, z) = ToXyz(r, g, b);
            (x, z) = (x / WhiteX, z / WhiteZ);
            y[p] = (116f * yy) - 16f;
            cx[p] = 500f * (x - yy);
            cz[p] = 200f * (yy - z);
            luminance[p] = yy;
        }

        var scratch = new float[count];
        var fy = Blur(y, filters.Achromatic, width, height, scratch);
        var fcx = Blur(cx, filters.RedGreen, width, height, scratch);
        var fcz = Blur(cz, filters.BlueYellowNarrow, width, height, scratch);
        var wide = Blur(cz, filters.BlueYellowWide, width, height, scratch);
        for (var p = 0; p < count; p++)
        {
            // Back to linear sRGB, clamped to the displayable box, then to Hunt-adjusted L*a*b*.
            var yy = (fy[p] + 16f) / 116f;
            var x = WhiteX * ((fcx[p] / 500f) + yy);
            var z = WhiteZ * (yy - ((fcz[p] + wide[p]) / 200f));
            var r = Math.Clamp((3.241003275f * x) - (1.537398934f * yy) - (0.498615861f * z), 0f, 1f);
            var g = Math.Clamp((-0.969224334f * x) + (1.875930071f * yy) + (0.041554224f * z), 0f, 1f);
            var b = Math.Clamp((0.055639423f * x) - (0.204011202f * yy) + (1.057148933f * z), 0f, 1f);
            (fy[p], fcx[p], fcz[p]) = HuntLab(r, g, b);
        }

        // Edges are the first derivative of a Gaussian, points the second, along x and along y. The targets reuse
        // buffers already read for the last time: wide and cz above, then each Along once its X is made.
        var smooth = Horizontal(luminance, filters.Feature, width, height, new float[count]);
        var edgeAlong = Horizontal(luminance, filters.Edge, width, height, new float[count]);
        var pointAlong = Horizontal(luminance, filters.Point, width, height, new float[count]);
        var edgeX = Vertical(edgeAlong, filters.Feature, width, height, wide);
        var pointX = Vertical(pointAlong, filters.Feature, width, height, cz);
        var edgeY = Vertical(smooth, filters.Edge, width, height, edgeAlong);
        var pointY = Vertical(smooth, filters.Point, width, height, pointAlong);
        for (var p = 0; p < count; p++)
        {
            edgeX[p] = MathF.Sqrt((edgeX[p] * edgeX[p]) + (edgeY[p] * edgeY[p]));
            pointX[p] = MathF.Sqrt((pointX[p] * pointX[p]) + (pointY[p] * pointY[p]));
        }

        return new Prepared(fy, fcx, fcz, edgeX, pointX);
    }

    private static float[] Blur(float[] source, float[] kernel, int width, int height, float[] scratch) =>
        Vertical(Horizontal(source, kernel, width, height, scratch), kernel, width, height, new float[source.Length]);

    // Correlates each row with the kernel, repeating the edge pixels outward.
    private static float[] Horizontal(float[] source, float[] kernel, int width, int height, float[] target)
    {
        var radius = kernel.Length / 2;
        for (var y = 0; y < height; y++)
        {
            var row = y * width;
            for (var x = 0; x < width; x++)
            {
                var sum = 0f;
                for (var k = -radius; k <= radius; k++)
                {
                    sum += kernel[k + radius] * source[row + Math.Clamp(x + k, 0, width - 1)];
                }

                target[row + x] = sum;
            }
        }

        return target;
    }

    private static float[] Vertical(float[] source, float[] kernel, int width, int height, float[] target)
    {
        var radius = kernel.Length / 2;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var sum = 0f;
                for (var k = -radius; k <= radius; k++)
                {
                    sum += kernel[k + radius] * source[(Math.Clamp(y + k, 0, height - 1) * width) + x];
                }

                target[(y * width) + x] = sum;
            }
        }

        return target;
    }

    private static (float X, float Y, float Z) ToXyz(float r, float g, float b) => (
        (r * (10135552f / 24577794f)) + (g * (8788810f / 24577794f)) + (b * (4435075f / 24577794f)),
        (r * (2613072f / 12288897f)) + (g * (8788810f / 12288897f)) + (b * (887015f / 12288897f)),
        (r * (1425312f / 73733382f)) + (g * (8788810f / 73733382f)) + (b * (70074185f / 73733382f)));

    // CIE L*a*b* of a linear sRGB colour, its a* and b* scaled by L*/100 (the Hunt effect: colour fades in the dark).
    private static (float L, float A, float B) HuntLab(float r, float g, float b)
    {
        var (x, y, z) = ToXyz(r, g, b);
        var (fx, fy, fz) = (LabCurve(x / WhiteX), LabCurve(y), LabCurve(z / WhiteZ));
        var l = (116f * fy) - 16f;
        return (l, 0.01f * l * 500f * (fx - fy), 0.01f * l * 200f * (fy - fz));
    }

    private static float LabCurve(float t)
    {
        const float delta = 6f / 29f;
        return t > delta * delta * delta ? MathF.Cbrt(t) : (t / (3f * delta * delta)) + (4f / 29f);
    }

    private static float HyAb((float L, float A, float B) p, (float L, float A, float B) q) =>
        MathF.Abs(p.L - q.L) + MathF.Sqrt(((p.A - q.A) * (p.A - q.A)) + ((p.B - q.B) * (p.B - q.B)));

    private static float[] SrgbToLinearTable()
    {
        var table = new float[256];
        for (var i = 0; i < table.Length; i++)
        {
            var c = i / 255f;
            table[i] = c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        }

        return table;
    }

    private sealed record Prepared(float[] L, float[] A, float[] B, float[] Edge, float[] Point);

    // The one-dimensional halves of FLIP's filters at one viewing condition.
    private sealed class Filters
    {
        public Filters(double pixelsPerDegree)
        {
            // Contrast sensitivity: Gaussians in visual angle, wide enough for the widest (blue-yellow's b = 0.04).
            var radius = (int)Math.Ceiling(3.0 * Math.Sqrt(0.04 / (2.0 * Math.PI * Math.PI)) * pixelsPerDegree);
            Achromatic = Normalised(Csf(radius, pixelsPerDegree, 1.0, 0.0047));
            RedGreen = Normalised(Csf(radius, pixelsPerDegree, 1.0, 0.0053));

            // Blue-yellow is a sum of two Gaussians: each 1D half carries the square root of its weight, and both
            // share one scale so the 2D sum of their products is 1.
            var narrow = Csf(radius, pixelsPerDegree, Math.Sqrt(34.1 * Math.Sqrt(Math.PI / 0.04)), 0.04, sqrtWeight: true);
            var wide = Csf(radius, pixelsPerDegree, Math.Sqrt(13.5 * Math.Sqrt(Math.PI / 0.025)), 0.025, sqrtWeight: true);
            var scale = 1.0 / Math.Sqrt((Sum(narrow) * Sum(narrow)) + (Sum(wide) * Sum(wide)));
            BlueYellowNarrow = Scaled(narrow, scale);
            BlueYellowWide = Scaled(wide, scale);

            // Edge and point detectors: a Gaussian of 0.5 w degrees and its derivatives, each sign summing to ±1.
            var deviation = 0.5 * FeatureWidth * pixelsPerDegree;
            var featureRadius = (int)Math.Ceiling(3.0 * deviation);
            var gauss = new double[(2 * featureRadius) + 1];
            var edge = new double[gauss.Length];
            var point = new double[gauss.Length];
            for (var i = -featureRadius; i <= featureRadius; i++)
            {
                var g = Math.Exp(-(i * i) / (2.0 * deviation * deviation));
                gauss[i + featureRadius] = g;
                edge[i + featureRadius] = -i * g;
                point[i + featureRadius] = (((double)(i * i) / (deviation * deviation)) - 1.0) * g;
            }

            Feature = Normalised(gauss);
            Edge = SignNormalised(edge);
            Point = SignNormalised(point);
        }

        public float[] Achromatic { get; }

        public float[] RedGreen { get; }

        public float[] BlueYellowNarrow { get; }

        public float[] BlueYellowWide { get; }

        public float[] Feature { get; }

        public float[] Edge { get; }

        public float[] Point { get; }

        private static double[] Csf(int radius, double pixelsPerDegree, double weight, double b, bool sqrtWeight = false)
        {
            var taps = new double[(2 * radius) + 1];
            for (var i = -radius; i <= radius; i++)
            {
                var x = i / pixelsPerDegree;
                var shape = Math.Exp(-(Math.PI * Math.PI * x * x) / b);
                taps[i + radius] = sqrtWeight ? weight * shape : weight * Math.Sqrt(Math.PI / b) * shape;
            }

            return taps;
        }

        private static float[] Normalised(double[] taps) => Scaled(taps, 1.0 / Sum(taps));

        private static double Sum(double[] taps)
        {
            var sum = 0.0;
            foreach (var t in taps)
            {
                sum += t;
            }

            return sum;
        }

        private static float[] SignNormalised(double[] taps)
        {
            double positive = 0, negative = 0;
            foreach (var t in taps)
            {
                (positive, negative) = t > 0 ? (positive + t, negative) : (positive, negative - t);
            }

            var result = new float[taps.Length];
            for (var i = 0; i < taps.Length; i++)
            {
                result[i] = (float)(taps[i] > 0 ? taps[i] / positive : taps[i] / negative);
            }

            return result;
        }

        private static float[] Scaled(double[] taps, double scale)
        {
            var result = new float[taps.Length];
            for (var i = 0; i < taps.Length; i++)
            {
                result[i] = (float)(taps[i] * scale);
            }

            return result;
        }
    }
}

/// <summary>A <see cref="Flip"/> comparison: the error of every pixel, from 0 to 1, and its statistics.</summary>
public sealed class FlipErrorMap
{
    private readonly float[] _errors;
    private float[]? _sorted;

    internal FlipErrorMap(int width, int height, float[] errors)
    {
        Width = width;
        Height = height;
        _errors = errors;
        var sum = 0.0;
        var max = 0f;
        foreach (var e in errors)
        {
            sum += e;
            max = MathF.Max(max, e);
        }

        Mean = sum / errors.Length;
        Max = max;
    }

    /// <summary>Pixels across.</summary>
    public int Width { get; }

    /// <summary>Pixels down.</summary>
    public int Height { get; }

    /// <summary>Each pixel's error, rows from the top.</summary>
    public ReadOnlySpan<float> Errors => _errors;

    /// <summary>The mean error over every pixel: FLIP's headline number.</summary>
    public double Mean { get; }

    /// <summary>The largest error of any pixel.</summary>
    public float Max { get; }

    /// <summary>The error that <paramref name="fraction"/> of the pixels are at or below (nearest rank).</summary>
    /// <param name="fraction">From 0 to 1, such as 0.99.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="fraction"/> is outside 0 to 1.</exception>
    public float Percentile(double fraction)
    {
        if (!(fraction is >= 0 and <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(fraction), fraction, "A percentile is a fraction from 0 to 1.");
        }

        if (_sorted is null)
        {
            var sorted = (float[])_errors.Clone();
            Array.Sort(sorted);
            _sorted = sorted;
        }

        var rank = (int)Math.Ceiling(fraction * _sorted.Length);
        return _sorted[Math.Max(rank, 1) - 1];
    }
}

/// <summary>
/// How far a <see cref="Flip"/> comparison may go and still pass: a cap on its mean and on its 99th and 99.9th
/// percentiles. <see cref="Drift"/> is the Drift Bound.
/// </summary>
/// <param name="Mean">The most the mean error may be.</param>
/// <param name="Percentile99">The most the 99th percentile may be.</param>
/// <param name="Percentile999">The most the 99.9th percentile may be.</param>
/// <example>
/// <code>
/// var map = Flip.Compare(golden.Pixels, shot.Pixels, width, height);
/// Assert.True(FlipBound.Drift.Holds(map), FlipBound.Drift.Describe(map));
/// </code>
/// </example>
public readonly record struct FlipBound(double Mean, double Percentile99, double Percentile999)
{
    /// <summary>
    /// The Drift Bound: a mean of at most 0.003, a 99th percentile of at most 0.02 and a 99.9th of at most 0.05. It
    /// passes what float maths moves on another machine and fails a look change over more than a few pixels.
    /// </summary>
    public static FlipBound Drift => new(0.003, 0.02, 0.05);

    /// <summary>Whether <paramref name="map"/> stays within every cap.</summary>
    /// <param name="map">The comparison.</param>
    /// <returns>True when its mean and both percentiles are at most their caps.</returns>
    public bool Holds(FlipErrorMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        return map.Mean <= Mean && map.Percentile(0.99) <= Percentile99 && map.Percentile(0.999) <= Percentile999;
    }

    /// <summary>The comparison's numbers beside this bound's, for a failure message.</summary>
    /// <param name="map">The comparison.</param>
    /// <returns>Such as "FLIP mean 0.00120, 99th percentile 0.0100, 99.9th 0.0300, max 0.2000; the bound is 0.003, 0.02 and 0.05".</returns>
    public string Describe(FlipErrorMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        return string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"FLIP mean {map.Mean:0.00000}, 99th percentile {map.Percentile(0.99):0.0000}, 99.9th {map.Percentile(0.999):0.0000}, max {map.Max:0.0000}; the bound is {Mean}, {Percentile99} and {Percentile999}");
    }
}
