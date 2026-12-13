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
