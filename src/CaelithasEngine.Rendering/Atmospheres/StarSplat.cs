using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Rendering.Atmospheres;

// The CPU twin of sky-objects.slang's star splat, in float as the GPU does (docs/research/sky-objects.md, section 4).
// A star is a circular Gaussian of standard deviation sigma pixels, integrated over each pixel of the square block of
// (2R + 1)² pixels around the pixel that holds it, R = ceil(3 sigma). Per axis, pixel i's share is
// C(i + 1) - C(i) with C(t) = erf((t - p) / (sigma √2)) / 2; the shares are normalised over the block, so a star
// gives exactly its light whatever its sub-pixel position, and its centroid stays at the star. The vertex shader
// snaps its quad to the block's pixel edges and works out the normalisation; the fragment shader writes one share.
internal static class StarSplat
{
    // A moving star's peak pixel swings between a pixel's centre and its corner: 1.4 times at 0.8 px, 2 times at 0.5.
    public const float MinSigma = 0.8f;

    // Bright stars grow up to this, so their splats keep to 17 × 17 pixels.
    public const float MaxSigma = 2.5f;

    // The block's half width in pixels beyond the star's own.
    [HotPath]
    public static int Radius(float sigma) => (int)MathF.Ceiling(3 * sigma);

    // Writes each pixel's share of the star's light into weights, (2R + 1)² row by row, and returns the block's first
    // pixel. position is in pixels: pixel (i, j) covers [i, i + 1) × [j, j + 1).
    [HotPath]
    public static int2 Write(float2 position, float sigma, Span<float> weights)
    {
        var radius = Radius(sigma);
        var side = (2 * radius) + 1;
        if (weights.Length < side * side)
        {
            throw new ArgumentException($"A splat of sigma {sigma} needs {side * side} weights; there are {weights.Length}.", nameof(weights));
        }

        var origin = new int2((int)MathF.Floor(position.X) - radius, (int)MathF.Floor(position.Y) - radius);
        var scale = 1f / (sigma * MathF.Sqrt(2f));
        var totalX = Cumulative(origin.X + side, position.X, scale) - Cumulative(origin.X, position.X, scale);
        var totalY = Cumulative(origin.Y + side, position.Y, scale) - Cumulative(origin.Y, position.Y, scale);
        var norm = 1f / (totalX * totalY);
        for (var j = 0; j < side; j++)
        {
            var shareY = Cumulative(origin.Y + j + 1, position.Y, scale) - Cumulative(origin.Y + j, position.Y, scale);
            for (var i = 0; i < side; i++)
            {
                var shareX = Cumulative(origin.X + i + 1, position.X, scale) - Cumulative(origin.X + i, position.X, scale);
                weights[(j * side) + i] = shareX * shareY * norm;
            }
        }

        return origin;
    }

    // How much of a sun or moon rho pixels in radius the pass draws as a disc: none below 2 pixels, all above 3. A
    // smaller disc drawn by coverage alone is up to 12% off its light at 1 pixel and flickers as it moves.
    [HotPath]
    public static float DiscWeight(float rho) => Math.Clamp(rho - 2f, 0f, 1f);

    // The rest is a splat of the PSF widened by the disc's own spread, rho / 2 per axis.
    [HotPath]
    public static float DiscSigma(float rho) => MathF.Sqrt((MinSigma * MinSigma) + (0.25f * rho * rho));

    // The block's half width for a disc: its splat's, or past every pixel the disc touches.
    [HotPath]
    public static int DiscRadius(float rho) => Math.Max(Radius(DiscSigma(rho)), (int)MathF.Ceiling(rho + 1f));

    // Writes each pixel's share of a disc's light, rho pixels in radius at position, as the pass draws it: DiscWeight
    // of it as a disc whose pixels each take the part they cover, ramping over one pixel at its edge (sky-objects.slang,
    // coverage), the rest as a splat of DiscSigma. (2 DiscRadius + 1)² weights, row by row; returns the block's first pixel.
    [HotPath]
    public static int2 WriteDisc(float2 position, float rho, Span<float> weights)
    {
        var radius = DiscRadius(rho);
        var side = (2 * radius) + 1;
        if (weights.Length < side * side)
        {
            throw new ArgumentException($"A disc of {rho} pixels needs {side * side} weights; there are {weights.Length}.", nameof(weights));
        }

        weights[..(side * side)].Clear();
        var origin = new int2((int)MathF.Floor(position.X) - radius, (int)MathF.Floor(position.Y) - radius);
        var disc = DiscWeight(rho);
        if (disc < 1)
        {
            var sigma = DiscSigma(rho);
            var inner = Radius(sigma);
            var innerSide = (2 * inner) + 1;
            Span<float> splat = stackalloc float[innerSide * innerSide];
            Write(position, sigma, splat);
            var offset = radius - inner;
            for (var j = 0; j < innerSide; j++)
            {
                for (var i = 0; i < innerSide; i++)
                {
                    weights[((j + offset) * side) + i + offset] += splat[(j * innerSide) + i] * (1 - disc);
                }
            }
        }

        if (disc > 0)
        {
            // The ramp counts the area 1 + 1 / (12 rho²) times over; the pass divides that out.
            var area = MathF.PI * rho * rho * (1f + (1f / (12f * rho * rho)));
            for (var j = 0; j < side; j++)
            {
                for (var i = 0; i < side; i++)
                {
                    var dx = origin.X + i + 0.5f - position.X;
                    var dy = origin.Y + j + 0.5f - position.Y;
                    var cover = Math.Clamp(rho - MathF.Sqrt((dx * dx) + (dy * dy)) + 0.5f, 0f, 1f);
                    weights[(j * side) + i] += disc * cover / area;
                }
            }
        }

        return origin;
    }

    // The Gaussian's mass below edge along one axis, less a half: erf((edge - centre) / (sigma √2)) / 2.
    [HotPath]
    public static float Cumulative(float edge, float centre, float scale) => 0.5f * Erf((edge - centre) * scale);

    // Abramowitz and Stegun 7.1.26: within 1.5e-7 of erf, odd.
    [HotPath]
    public static float Erf(float x)
    {
        var a = MathF.Abs(x);
        var t = 1f / (1f + (0.3275911f * a));
        var poly = t * (0.254829592f + (t * (-0.284496736f + (t * (1.421413741f + (t * (-1.453152027f + (t * 1.061405429f))))))));
        var y = 1f - (poly * MathF.Exp(-a * a));
        return x < 0 ? -y : y;
    }
}
