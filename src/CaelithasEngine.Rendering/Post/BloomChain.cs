using Brutal.Numerics;

namespace CaelithasEngine.Rendering.Post;

// The bloom pass's maths on the CPU (docs/design/hdr-output.md, "Bloom"): engine/shaders/bloom.slang and the final
// pass's mix do the same, and the tests pin this twin. Call of Duty: Advanced Warfare's chain (Jimenez 2014):
//   - down: level k is half of level k - 1 (rounded up), level 0 half of the scene. Each texel takes 13 bilinear taps
//     of the level above at offsets of 0, ±1 and ±2 of its texels, read as five 2 x 2 boxes: the inner box weighs 0.5,
//     the four corner boxes 0.125 each, so the weights sum to 1. On level 0 only, each box is first weighted by
//     1 / (1 + luminance) (Karis's average), so a lone hot pixel cannot flicker; its taps lose NaN, infinity and
//     negative channels and may pass a soft threshold;
//   - up: each level enters divided by the level count N, so no stored sum is brighter than the brightest level and an
//     FP16 sky at the 32,768 cap cannot overflow: the last level is its down texel over N, level k its down texel over
//     N plus a 3 x 3 tent (1 2 1 / 2 4 2 / 1 2 1 over 16) of bilinear taps of level k + 1, one of its texels apart. The
//     shader takes it in four taps, and a down step from exactly twice the size shares its taps between texels;
//   - the bloom is a tent of level 0 at the scene's pixels, so a flat image stays flat and an impulse's energy is
//     kept: both the 13 taps and the tent are symmetric, so each parity of texels gets the same share.
// With halfStorage, every level is rounded to FP16 as the pass's rgba16f images store it.
// Not a hot path: tests and tools only.
internal static class BloomChain
{
    // The smallest level is at least this many pixels high: a constant blur radius in angle at any resolution.
    private const int SmallestLevelHeight = 16;

    // The most levels the pass allocates.
    public const int MaxLevels = 8;

    // How many levels a Scene Target this many pixels high gets: 6 at 1080p and 1440p, 7 at 2160p, at least 1.
    public static int Levels(int height) =>
        Math.Clamp(31 - int.LeadingZeroCount(Math.Max(height / SmallestLevelHeight, 1)), 1, MaxLevels);

    // A level's size: half the one above, rounded up.
    public static int2 Half(int2 size) => new((size.X + 1) / 2, (size.Y + 1) / 2);

    // The bloom, before the mix: the chain's sum over levels, divided by their count, at the scene's size.
    public static float3[] Bloom(ReadOnlySpan<float3> scene, int2 size, int levels, Prefilter prefilter, bool karis, bool halfStorage = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(levels, 1);
        var sizes = new int2[levels];
        var chain = new float3[levels][];
        var source = scene.ToArray();
        var sourceSize = size;
        for (var k = 0; k < levels; k++)
        {
            sizes[k] = Half(sourceSize);
            chain[k] = Store(Down(source, sourceSize, sizes[k], prefilter, first: k == 0, karis: karis && k == 0), halfStorage);
            source = chain[k];
            sourceSize = sizes[k];
        }

        var share = 1f / levels;
        for (var k = levels - 1; k >= 0; k--)
        {
            var up = k + 1 < levels ? Tent(chain[k + 1], sizes[k + 1], sizes[k]) : null;
            for (var i = 0; i < chain[k].Length; i++)
            {
                chain[k][i] = (chain[k][i] * share) + (up is null ? default : up[i]);
            }

            Store(chain[k], halfStorage);
        }

        return Tent(chain[0], sizes[0], size);
    }

    // Rounds a level to FP16, as an rgba16f image stores it, when asked: past 65,504 that is infinity.
    private static float3[] Store(float3[] level, bool halfStorage)
    {
        if (halfStorage)
        {
            for (var i = 0; i < level.Length; i++)
            {
                var c = level[i];
                level[i] = new float3((float)(Half)c.X, (float)(Half)c.Y, (float)(Half)c.Z);
            }
        }

        return level;
    }

    // The final pass's mix: energy kept without a threshold (Karis's average on level 0 aside), scene · (1 − s) + bloom · s; added with one, as only the
    // light past it blooms.
    public static float3 Mix(float3 scene, float3 bloom, float strength, bool thresholded) =>
        (scene * (thresholded ? 1f : 1f - strength)) + (bloom * strength);

    // One down step: 13 bilinear taps of the level above per texel.
    private static float3[] Down(float3[] source, int2 sourceSize, int2 size, Prefilter prefilter, bool first, bool karis)
    {
        var result = new float3[size.X * size.Y];
        var texel = new float2(1f / sourceSize.X, 1f / sourceSize.Y);
        Span<float3> taps = stackalloc float3[13];
        for (var y = 0; y < size.Y; y++)
        {
            for (var x = 0; x < size.X; x++)
            {
                var uv = new float2((x + 0.5f) / size.X, (y + 0.5f) / size.Y);
                for (var t = 0; t < 13; t++)
                {
                    var offset = TapOffsets[t];
                    var tap = Sample(source, sourceSize, new float2(uv.X + (offset.X * texel.X), uv.Y + (offset.Y * texel.Y)));
                    taps[t] = first ? prefilter.Apply(tap) : tap;
                }

                result[(y * size.X) + x] = Combine(taps, karis);
            }
        }

        return result;
    }

    // The 13 taps as five boxes: the four corner boxes weigh 0.125 each, the inner one 0.5; Karis weighs each box by
    // 1 / (1 + luminance) as well.
    public static float3 Combine(ReadOnlySpan<float3> taps, bool karis)
    {
        var sum = default(float3);
        var weights = 0f;
        for (var b = 0; b < 5; b++)
        {
            var box = (taps[Boxes[b * 4]] + taps[Boxes[(b * 4) + 1]] + taps[Boxes[(b * 4) + 2]] + taps[Boxes[(b * 4) + 3]]) * 0.25f;
            var weight = (b == 4 ? 0.5f : 0.125f) / (karis ? 1f + Luminance(box) : 1f);
            sum += box * weight;
            weights += weight;
        }

        return sum * (1f / weights);
    }

    // A 3 x 3 tent of bilinear taps of the coarser level, one of its texels apart, at each pixel of size.
    private static float3[] Tent(float3[] coarse, int2 coarseSize, int2 size)
    {
        var result = new float3[size.X * size.Y];
        var texel = new float2(1f / coarseSize.X, 1f / coarseSize.Y);
        for (var y = 0; y < size.Y; y++)
        {
            for (var x = 0; x < size.X; x++)
            {
                var uv = new float2((x + 0.5f) / size.X, (y + 0.5f) / size.Y);
                var sum = default(float3);
                for (var j = -1; j <= 1; j++)
                {
                    for (var i = -1; i <= 1; i++)
                    {
                        var weight = (2 - Math.Abs(i)) * (2 - Math.Abs(j)) / 16f;
                        sum += Sample(coarse, coarseSize, new float2(uv.X + (i * texel.X), uv.Y + (j * texel.Y))) * weight;
                    }
                }

                result[(y * size.X) + x] = sum;
            }
        }

        return result;
    }

    // A bilinear sample with clamp-to-edge addressing, as the pass's sampler takes it.
    private static float3 Sample(float3[] image, int2 size, float2 uv)
    {
        var x = (uv.X * size.X) - 0.5f;
        var y = (uv.Y * size.Y) - 0.5f;
        var x0 = (int)MathF.Floor(x);
        var y0 = (int)MathF.Floor(y);
        var fx = x - x0;
        var fy = y - y0;
        var top = Lerp(Texel(image, size, x0, y0), Texel(image, size, x0 + 1, y0), fx);
        var bottom = Lerp(Texel(image, size, x0, y0 + 1), Texel(image, size, x0 + 1, y0 + 1), fx);
        return Lerp(top, bottom, fy);
    }

    private static float3 Texel(float3[] image, int2 size, int x, int y) =>
        image[(Math.Clamp(y, 0, size.Y - 1) * size.X) + Math.Clamp(x, 0, size.X - 1)];

    private static float3 Lerp(float3 a, float3 b, float t) => a + ((b - a) * t);

    private static float Luminance(float3 c) => (0.2126f * c.X) + (0.7152f * c.Y) + (0.0722f * c.Z);

    // The taps, in texels of the level above: the centre; the inner square at ±1; the edge midpoints and corners at ±2.
    private static ReadOnlySpan<int> TapOffsetsFlat =>
    [
        0, 0,
        -1, -1, 1, -1, -1, 1, 1, 1,
        -2, -2, 0, -2, 2, -2,
        -2, 0, 2, 0,
        -2, 2, 0, 2, 2, 2,
    ];

    private static readonly int2[] TapOffsets = BuildOffsets();

    // Each box's four taps: the corner boxes share the centre and the edge midpoints, the inner box is the ±1 square.
    private static ReadOnlySpan<int> Boxes =>
    [
        5, 6, 8, 0,     // top left: (-2,-2), (0,-2), (-2,0), the centre
        6, 7, 0, 9,     // top right
        8, 0, 10, 11,   // bottom left
        0, 9, 11, 12,   // bottom right
        1, 2, 3, 4,     // inner: the ±1 square
    ];

    private static int2[] BuildOffsets()
    {
        var flat = TapOffsetsFlat;
        var offsets = new int2[13];
        for (var t = 0; t < 13; t++)
        {
            offsets[t] = new int2(flat[t * 2], flat[(t * 2) + 1]);
        }

        return offsets;
    }

    // The soft threshold the first level's taps pass, on a tap's brightest channel: nothing below threshold − knee,
    // a quadratic ramp across the knee, then the excess over the threshold. None lets everything through.
    internal readonly record struct Prefilter(float Threshold, float Knee)
    {
        public static Prefilter None => default;

        // Also zeroes NaN, infinity and negative channels, which would otherwise spread over the whole image.
        public float3 Apply(float3 c)
        {
            if (!(c.X >= 0f && c.Y >= 0f && c.Z >= 0f && c.X <= 65504f && c.Y <= 65504f && c.Z <= 65504f))
            {
                return default;
            }

            if (!(Threshold > 0f))
            {
                return c;
            }

            var brightest = MathF.Max(c.X, MathF.Max(c.Y, c.Z));
            var knee = MathF.Max(Knee, 1e-4f);
            var soft = Math.Clamp(brightest - Threshold + knee, 0f, 2f * knee);
            soft = soft * soft / (4f * knee);
            return c * (MathF.Max(soft, brightest - Threshold) / MathF.Max(brightest, 1e-4f));
        }
    }
}
