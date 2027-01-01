namespace CaelithasEngine.Procedural.Textures;

/// <summary>What a texture holds, which decides its mips, block format and colour space.</summary>
public enum TextureKind
{
    /// <summary>
    /// sRGB colour with straight alpha: filtered in linear light, weighted by alpha, encoded BC7 sRGB. Where every texel
    /// averaged is transparent, the plain average of their colours is kept, so no colour bleeds to black.
    /// </summary>
    Colour,

    /// <summary>Linear data such as roughness or ambient occlusion: filtered as stored, encoded BC7 unorm.</summary>
    Data,

    /// <summary>A tangent-space normal map: averaged as vectors and renormalised, X and Y encoded BC5 unorm.</summary>
    Normal,

    /// <summary>High dynamic range colour in linear light: encoded BC6H unsigned float.</summary>
    Hdr,

    /// <summary>
    /// A DirectX-style (+Y down) normal map: its green channel is flipped to OpenGL style (+Y up), then it cooks as
    /// <see cref="Normal"/>.
    /// </summary>
    NormalDirectX,
}

/// <summary>One mip level as RGBA float texels, row by row.</summary>
/// <param name="Width">Its width in texels.</param>
/// <param name="Height">Its height in texels.</param>
/// <param name="Texels">RGBA per texel, in the working form of its kind.</param>
/// <param name="Straight">For colour only: the linear RGB not weighted by alpha, for texels whose alpha averaged to 0.</param>
public sealed record MipLevel(int Width, int Height, float[] Texels, float[]? Straight = null);

/// <summary>
/// Builds a full mip chain down to 1 × 1 with a box filter, the same bytes on every OS: float arithmetic in a fixed
/// order, no fused multiply-adds, no C runtime maths (docs/research/texture-import.md).
/// </summary>
/// <remarks>
/// Each level halves each side, rounding down. An even side averages texel pairs; an odd side of 2n + 1 texels takes
/// three texels per output with weights (n − x, n, x + 1) / (2n + 1), so every source texel counts equally. Colour is
/// filtered premultiplied in linear light; normals are renormalised after each level.
/// <para>
/// With a coverage reference, colour keeps its alpha-tested coverage down the chain (Castaño 2010): each level's alpha
/// is scaled so the share of texels above the reference equals level 0's. Levels are halved from the unscaled level
/// above, so the scales do not compound.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var level0 = TextureMips.FromBytes(TextureKind.Colour, 256, 256, rgba);
/// var chain = TextureMips.Chain(TextureKind.Colour, level0, coverageReference: 0.5f);
/// var bytes = TextureMips.ToBytes(TextureKind.Colour, chain[3]);
/// </code>
/// </example>
public static class TextureMips
{
    // The largest finite half float: BC6H can hold nothing larger.
    private const float MaxHalf = 65504f;

    /// <summary>The width <see cref="Even"/> takes unless told otherwise: what is wider than about a sixteenth of the tile goes.</summary>
    public const double EvenWidth = 0.06;

    /// <summary>Turns decoded RGBA8 texels into level 0 in the working form of <paramref name="kind"/>.</summary>
    public static MipLevel FromBytes(TextureKind kind, int width, int height, ReadOnlySpan<byte> rgba)
    {
        var texels = new float[width * height * 4];
        var straight = kind == TextureKind.Colour ? new float[texels.Length] : null;
        for (var i = 0; i < texels.Length; i += 4)
        {
            switch (kind)
            {
                case TextureKind.Colour:
                    var alpha = rgba[i + 3] / 255f;
                    for (var c = 0; c < 3; c++)
                    {
                        straight![i + c] = Srgb.ToLinear(rgba[i + c]);
                        texels[i + c] = straight[i + c] * alpha;
                    }

                    texels[i + 3] = alpha;
                    break;
                case TextureKind.Normal or TextureKind.NormalDirectX:
                    texels[i] = (rgba[i] * (2f / 255f)) - 1f;
                    texels[i + 1] = kind == TextureKind.Normal ? (rgba[i + 1] * (2f / 255f)) - 1f : 1f - (rgba[i + 1] * (2f / 255f));
                    texels[i + 2] = (rgba[i + 2] * (2f / 255f)) - 1f;
                    texels[i + 3] = 1f;
                    break;
                default:
                    for (var c = 0; c < 4; c++)
                    {
                        texels[i + c] = rgba[i + c] / 255f;
                    }

                    break;
            }
        }

        var level = new MipLevel(width, height, texels, straight);
        if (IsNormal(kind))
        {
            Normalise(level);
        }

        return level;
    }

    /// <summary>Turns decoded RGB float texels (Radiance HDR) into level 0: negatives and NaN become 0, the rest is capped at the largest half float.</summary>
    public static MipLevel FromFloats(int width, int height, ReadOnlySpan<float> rgb)
    {
        var texels = new float[width * height * 4];
        for (var t = 0; t < width * height; t++)
        {
            for (var c = 0; c < 3; c++)
            {
                var value = rgb[(t * 3) + c];
                texels[(t * 4) + c] = value > 0f ? Math.Min(value, MaxHalf) : 0f; // NaN fails the test too
            }

            texels[(t * 4) + 3] = 1f;
        }

        return new MipLevel(width, height, texels);
    }

    /// <summary>
    /// Evens out a tiling colour or normal map: what is brighter, darker or tilted over about <paramref name="width"/> of the tile
    /// comes to the tile's mean brightness, or level, and what is finer stays. Hue stays too.
    /// </summary>
    /// <remarks>
    /// A tile's broad light and dark places, and its broad slopes in the light, are what draws a grid once it repeats many times in view. This takes them out
    /// for good, so nothing more is read while drawing. It costs the contrast of anything wider than
    /// <paramref name="width"/>, so a surface whose repeat is hidden in another way, such as by hex tiling, looks better without it
    /// (docs/design/texture-repeat.md). The tile's edges are taken as meeting, as they do when it repeats. Transparent texels
    /// don't count. Exact on every OS, as the rest of the chain.
    /// </remarks>
    /// <param name="kind">What the texels hold: colour or normals.</param>
    /// <param name="level0">The first level, as <see cref="FromBytes"/> gives it.</param>
    /// <param name="width">How wide the finest thing is that is evened out, in tiles: <see cref="EvenWidth"/> unless there is a reason.</param>
    /// <exception cref="ArgumentException">Another kind, of which nobody sees light and dark.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The width isn't over 0 and at most half a tile.</exception>
    public static MipLevel Even(TextureKind kind, MipLevel level0, double width = EvenWidth)
    {
        ArgumentNullException.ThrowIfNull(level0);
        if (!(width > 0 && width <= 0.5))
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "A width is a share of the tile, over 0 and at most 0.5.");
        }

        if (IsNormal(kind))
        {
            return Level(level0, width);
        }

        if (kind != TextureKind.Colour)
        {
            throw new ArgumentException($"Only colour and normals are evened out, not {kind}.", nameof(kind));
        }

        // Light and alpha apart, so that what is transparent weighs nothing.
        var (texels, count) = (level0.Texels, level0.Width * level0.Height);
        var (light, alpha) = (new double[count], new double[count]);
        double allLight = 0, allAlpha = 0;
        for (var t = 0; t < count; t++)
        {
            light[t] = (0.2126 * texels[t * 4]) + (0.7152 * texels[(t * 4) + 1]) + (0.0722 * texels[(t * 4) + 2]);
            alpha[t] = texels[(t * 4) + 3];
            (allLight, allAlpha) = (allLight + light[t], allAlpha + alpha[t]);
        }

        if (!(allLight > 0))
        {
            return level0;
        }

        Blur(light, level0.Width, level0.Height, width);
        Blur(alpha, level0.Width, level0.Height, width);
        var mean = allLight / allAlpha;
        var (even, straight) = (new float[texels.Length], new float[texels.Length]);
        for (var t = 0; t < count; t++)
        {
            // A black place has nothing to lift, and no place is lifted more than fourfold.
            var factor = (float)(alpha[t] > 0 ? Math.Min(mean * alpha[t] / Math.Max(light[t], 1e-9), 4) : 1);
            for (var c = 0; c < 3; c++)
            {
                even[(t * 4) + c] = Math.Min(texels[(t * 4) + c] * factor, texels[(t * 4) + 3]);
                straight[(t * 4) + c] = Math.Min(level0.Straight![(t * 4) + c] * factor, 1f);
            }

            even[(t * 4) + 3] = texels[(t * 4) + 3];
        }

        return new MipLevel(level0.Width, level0.Height, even, straight);
    }

    /// <summary>The full chain from level 0 down to 1 × 1, level 0 first.</summary>
    /// <param name="kind">What the texels hold.</param>
    /// <param name="level0">The first level, in the working form of <paramref name="kind"/>.</param>
    /// <param name="coverageReference">For colour only: the alpha-test cut-off whose coverage every level keeps, such
    /// as 0.5; <c>null</c> to filter alpha plainly.</param>
    /// <param name="evenWidth">Evens the tile out first (<see cref="Even"/>), from this width on. Levels whose texels are as wide as
    /// that hold the mean alone: what is left in them is the tile's repeat.</param>
    /// <exception cref="ArgumentException">A coverage reference for another kind than colour, or outside (0, 1).</exception>
    public static List<MipLevel> Chain(TextureKind kind, MipLevel level0, float? coverageReference = null, double? evenWidth = null)
    {
        if (coverageReference is { } check && (kind != TextureKind.Colour || !(check > 0f && check < 1f)))
        {
            throw new ArgumentException(
                $"A coverage reference ({check}) needs colour texels and a cut-off between 0 and 1, such as 0.5.", nameof(coverageReference));
        }

        level0 = evenWidth is { } from ? Even(kind, level0, from) : level0;
        var chain = new List<MipLevel> { level0 };
        var coverage = coverageReference is { } reference ? Coverage(level0.Texels, reference) : 0f;
        var level = level0;
        while (level.Width > 1 || level.Height > 1)
        {
            level = Halve(level);
            if (IsNormal(kind))
            {
                Normalise(level);
            }

            chain.Add(coverageReference is { } cutOff ? KeepCoverage(level, cutOff, coverage) : level);
        }

        if (evenWidth is { } width)
        {
            var mean = chain[^1];
            for (var i = 1; i < chain.Count - 1; i++)
            {
                if (Math.Max(chain[i].Width, chain[i].Height) * width <= 1)
                {
                    Fill(chain[i].Texels, mean.Texels);
                    Fill(chain[i].Straight, mean.Straight);
                }
            }
        }

        return chain;

        static void Fill(float[]? texels, float[]? with)
        {
            for (var i = 0; i < (texels?.Length ?? 0); i++)
            {
                texels![i] = with![i % 4];
            }
        }
    }

    /// <summary>The share of texels whose alpha is above <paramref name="reference"/>.</summary>
    /// <param name="texels">RGBA texels.</param>
    /// <param name="reference">The alpha-test cut-off.</param>
    public static float Coverage(ReadOnlySpan<float> texels, float reference)
    {
        var above = 0;
        for (var i = 3; i < texels.Length; i += 4)
        {
            if (texels[i] > reference)
            {
                above++;
            }
        }

        return above / (float)(texels.Length / 4);
    }

    /// <summary>Turns a level back into RGBA8 for an 8-bit block format.</summary>
    public static byte[] ToBytes(TextureKind kind, MipLevel level)
    {
        var texels = level.Texels;
        var bytes = new byte[texels.Length];
        for (var i = 0; i < texels.Length; i += 4)
        {
            switch (kind)
            {
                case TextureKind.Colour:
                    var alpha = texels[i + 3];
                    for (var c = 0; c < 3; c++)
                    {
                        bytes[i + c] = Srgb.FromLinear(alpha > 0f ? texels[i + c] / alpha : level.Straight![i + c]);
                    }

                    bytes[i + 3] = Unorm(alpha);
                    break;
                case TextureKind.Normal or TextureKind.NormalDirectX:
                    for (var c = 0; c < 3; c++)
                    {
                        bytes[i + c] = Unorm((texels[i + c] + 1f) * 0.5f);
                    }

                    bytes[i + 3] = 255;
                    break;
                default:
                    for (var c = 0; c < 4; c++)
                    {
                        bytes[i + c] = Unorm(texels[i + c]);
                    }

                    break;
            }
        }

        return bytes;
    }

    // A copy of a colour level with its alpha scaled by reference / a, where a is the cut-off at which the level's
    // coverage matches `coverage`, found by 24 bisection steps. Premultiplied colour is scaled alike.
    private static MipLevel KeepCoverage(MipLevel level, float reference, float coverage)
    {
        var (low, high) = (0f, 1f);
        for (var step = 0; step < 24; step++)
        {
            var middle = (low + high) * 0.5f;
            if (Coverage(level.Texels, middle) > coverage)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        var scale = reference / Math.Max(high, 1f / 4096f);
        var texels = (float[])level.Texels.Clone();
        for (var i = 0; i < texels.Length; i += 4)
        {
            var alpha = texels[i + 3];
            var scaled = Math.Min(alpha * scale, 1f);
            if (alpha > 0f)
            {
                var factor = scaled / alpha;
                texels[i] *= factor;
                texels[i + 1] *= factor;
                texels[i + 2] *= factor;
            }

            texels[i + 3] = scaled;
        }

        return level with { Texels = texels };
    }

    // Normals less their own broad tilt.
    private static MipLevel Level(MipLevel level0, double width)
    {
        var (texels, count) = ((float[])level0.Texels.Clone(), level0.Width * level0.Height);
        var (x, y) = (new double[count], new double[count]);
        for (var t = 0; t < count; t++)
        {
            (x[t], y[t]) = (texels[t * 4], texels[(t * 4) + 1]);
        }

        Blur(x, level0.Width, level0.Height, width);
        Blur(y, level0.Width, level0.Height, width);
        for (var t = 0; t < count; t++)
        {
            texels[t * 4] -= (float)x[t];
            texels[(t * 4) + 1] -= (float)y[t];
        }

        var level = new MipLevel(level0.Width, level0.Height, texels);
        Normalise(level);
        return level;
    }

    // Three box filters in each direction, near a Gaussian whose standard deviation is half the width. The sides meet.
    private static void Blur(double[] values, int width, int height, double share)
    {
        var line = new double[Math.Max(width, height)];
        for (var pass = 0; pass < 3; pass++)
        {
            for (var y = 0; y < height; y++)
            {
                Box(values, y * width, 1, width, share, line);
            }

            for (var x = 0; x < width; x++)
            {
                Box(values, x, width, height, share, line);
            }
        }
    }

    private static void Box(double[] values, int start, int stride, int count, double share, double[] line)
    {
        var reach = Math.Min((int)(share * count * 0.5), (count - 1) / 2);
        for (var i = 0; i < count; i++)
        {
            line[i] = values[start + (i * stride)];
        }

        var sum = line[0];
        for (var k = 1; k <= reach; k++)
        {
            sum += line[k] + line[count - k];
        }

        for (var i = 0; i < count; i++)
        {
            values[start + (i * stride)] = sum / ((2 * reach) + 1);
            sum += line[(i + reach + 1) % count] - line[(i - reach + count) % count];
        }
    }

    private static bool IsNormal(TextureKind kind) => kind is TextureKind.Normal or TextureKind.NormalDirectX;

    private static byte Unorm(float value) => (byte)Math.Clamp((int)((value * 255f) + 0.5f), 0, 255);

    private static MipLevel Halve(MipLevel source)
    {
        var width = Math.Max(1, source.Width / 2);
        var height = Math.Max(1, source.Height / 2);
        return new MipLevel(
            width, height, Halve(source.Texels, source.Width, source.Height), source.Straight is null ? null : Halve(source.Straight, source.Width, source.Height));
    }

    private static float[] Halve(float[] source, int sourceWidth, int sourceHeight)
    {
        var width = Math.Max(1, sourceWidth / 2);
        var height = Math.Max(1, sourceHeight / 2);
        var across = new float[width * sourceHeight * 4];
        for (var y = 0; y < sourceHeight; y++)
        {
            Filter(source, y * sourceWidth * 4, 4, sourceWidth, across, y * width * 4, 4, width);
        }

        var result = new float[width * height * 4];
        for (var x = 0; x < width; x++)
        {
            Filter(across, x * 4, width * 4, sourceHeight, result, x * 4, width * 4, height);
        }

        return result;
    }

    // One row or column of RGBA texels, from `count` to `outCount` (count / 2, or 1), strides in floats.
    private static void Filter(float[] source, int start, int stride, int count, float[] target, int targetStart, int targetStride, int outCount)
    {
        for (var x = 0; x < outCount; x++)
        {
            var o = targetStart + (x * targetStride);
            if (count == 1)
            {
                Array.Copy(source, start, target, o, 4);
            }
            else if (count % 2 == 0)
            {
                var a = start + (2 * x * stride);
                var b = a + stride;
                for (var c = 0; c < 4; c++)
                {
                    target[o + c] = (source[a + c] + source[b + c]) * 0.5f;
                }
            }
            else
            {
                var n = outCount;
                var wa = (n - x) / (float)count;
                var wb = n / (float)count;
                var wc = (x + 1) / (float)count;
                var a = start + (2 * x * stride);
                var b = a + stride;
                var d = b + stride;
                for (var c = 0; c < 4; c++)
                {
                    target[o + c] = (source[a + c] * wa) + (source[b + c] * wb) + (source[d + c] * wc);
                }
            }
        }
    }

    // Unit length again; a vector that averaged out to nothing points straight out of the surface.
    private static void Normalise(MipLevel level)
    {
        var t = level.Texels;
        for (var i = 0; i < t.Length; i += 4)
        {
            var length = MathF.Sqrt((t[i] * t[i]) + (t[i + 1] * t[i + 1]) + (t[i + 2] * t[i + 2]));
            if (length > 1e-6f)
            {
                t[i] /= length;
                t[i + 1] /= length;
                t[i + 2] /= length;
            }
            else
            {
                (t[i], t[i + 1], t[i + 2]) = (0f, 0f, 1f);
            }
        }
    }
}
