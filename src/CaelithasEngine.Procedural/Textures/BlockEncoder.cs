using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Textures;

/// <summary>Encodes texture levels into BC7, BC5 and BC6H blocks with caelithas_texenc, the same bytes on every OS.</summary>
/// <remarks>
/// <para>
/// The encoder is our native library over bc7enc_rdo (BC7 at uber level 4, all 64 partitions, linear weights, no RDO;
/// BC5 with rgbcx's high-quality BC4) and DirectXTex (BC6H), built without fused multiply-adds or SIMD maths
/// (<c>docs/design/asset-cook.md</c>). It ships in <c>runtimes/&lt;rid&gt;/native/</c> of this package.
/// </para>
/// <para>
/// A level whose side is not a multiple of 4 repeats its last column and row into the missing texels, as a sampler
/// clamping to the edge would read them. Each block's bytes depend only on its texels, so threading does not change the
/// output. The first call loads the library; a missing one throws <see cref="InvalidOperationException"/>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var blocks = BlockEncoder.Encode(Ktx2Format.Bc7Srgb, 256, 256, rgba);
/// </code>
/// </example>
public static unsafe class BlockEncoder
{
    /// <summary>Encodes an RGBA8 level as BC7 or BC5 (from R and G).</summary>
    /// <param name="format">BC7 (sRGB or unorm: the same blocks) or BC5 unorm.</param>
    /// <param name="width">Texels across.</param>
    /// <param name="height">Texels down.</param>
    /// <param name="rgba">RGBA8 texels, row by row.</param>
    /// <param name="parallel">Encode block rows on the thread pool, as Cook does; <c>false</c> on a Generation thread.</param>
    public static byte[] Encode(Ktx2Format format, int width, int height, byte[] rgba, bool parallel = true)
    {
        if (parallel)
        {
            return Encode(format, width, height, rgba, new ParallelOptions());
        }

        Texenc.EnsureReady();
        var (across, down) = ((width + 3) / 4, (height + 3) / 4);
        var output = new byte[across * down * 16];
        for (var by = 0; by < down; by++)
        {
            EncodeRow(format, width, height, rgba, by, across, output);
        }

        return output;
    }

    // Inside a Generator: others get in between rows of blocks (GenContext.For).
    internal static byte[] Encode(Ktx2Format format, int width, int height, byte[] rgba, in GenContext context)
    {
        const int Blocks = 256;
        Texenc.EnsureReady();
        var (across, down) = ((width + 3) / 4, (height + 3) / 4);
        var output = new byte[across * down * 16];
        context.For(down, Math.Max(1, Blocks / across), (from, to) =>
        {
            for (var by = from; by < to; by++)
            {
                EncodeRow(format, width, height, rgba, by, across, output);
            }
        });
        return output;
    }

    /// <summary>Encodes an RGBA8 level as BC7 or BC5 (from R and G), its block rows where <paramref name="options"/> say,
    /// such as on a game's own low-priority threads while it plays.</summary>
    /// <param name="format">BC7 (sRGB or unorm: the same blocks) or BC5 unorm.</param>
    /// <param name="width">Texels across.</param>
    /// <param name="height">Texels down.</param>
    /// <param name="rgba">RGBA8 texels, row by row.</param>
    /// <param name="options">The scheduler, the most block rows at once, and a token that cancels between rows.</param>
    /// <exception cref="OperationCanceledException"><paramref name="options"/>' token was cancelled.</exception>
    public static byte[] Encode(Ktx2Format format, int width, int height, byte[] rgba, ParallelOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Texenc.EnsureReady();
        var (across, down) = ((width + 3) / 4, (height + 3) / 4);
        var output = new byte[across * down * 16];
        Parallel.For(0, down, options, by => EncodeRow(format, width, height, rgba, by, across, output));
        return output;
    }

    /// <summary>Encodes an RGBA float level (linear, at most the largest half float) as BC6H unsigned float.</summary>
    public static byte[] EncodeHdr(int width, int height, float[] rgba)
    {
        Texenc.EnsureReady();
        var (across, down) = ((width + 3) / 4, (height + 3) / 4);
        var output = new byte[across * down * 16];
        Parallel.For(0, down, by =>
        {
            var texels = new float[across * 64];
            for (var bx = 0; bx < across; bx++)
            {
                for (var t = 0; t < 16; t++)
                {
                    var source = ((Math.Min((by * 4) + (t / 4), height - 1) * width) + Math.Min((bx * 4) + (t % 4), width - 1)) * 4;
                    Array.Copy(rgba, source, texels, (bx * 64) + (t * 4), 4);
                }
            }

            fixed (float* input = texels)
            fixed (byte* blocks = &output[by * across * 16])
            {
                Texenc.Bc6h(input, across, blocks);
            }
        });
        return output;
    }

    /// <summary>Decodes BC7 or BC5 blocks back to an RGBA8 level (BC5 gives R, G, 0, 255), for PSNR checks.</summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="format"/> is not BC7 or BC5, or <paramref name="blocks"/> holds fewer than 16 bytes for each 4 × 4
    /// block of the level.
    /// </exception>
    public static byte[] Decode(Ktx2Format format, int width, int height, ReadOnlySpan<byte> blocks)
    {
        if (format is not (Ktx2Format.Bc7Srgb or Ktx2Format.Bc7Unorm or Ktx2Format.Bc5Unorm))
        {
            throw new ArgumentException($"{format} is not BC7 or BC5.", nameof(format));
        }

        var (across, down) = BlockGrid(width, height, blocks);
        Texenc.EnsureReady();
        var texels = new byte[across * down * 64];
        fixed (byte* input = blocks)
        fixed (byte* output = texels)
        {
            if (format is Ktx2Format.Bc5Unorm)
            {
                Texenc.DecodeBc5(input, across * down, output);
            }
            else
            {
                Texenc.DecodeBc7(input, across * down, output);
            }
        }

        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var block = ((y / 4 * across) + (x / 4)) * 64;
                Array.Copy(texels, block + ((((y % 4) * 4) + (x % 4)) * 4), rgba, ((y * width) + x) * 4, 4);
            }
        }

        return rgba;
    }

    /// <summary>Decodes BC6H blocks back to an RGBA float level, for PSNR checks.</summary>
    /// <exception cref="ArgumentException"><paramref name="blocks"/> holds fewer than 16 bytes for each 4 × 4 block.</exception>
    public static float[] DecodeHdr(int width, int height, ReadOnlySpan<byte> blocks)
    {
        var (across, down) = BlockGrid(width, height, blocks);
        Texenc.EnsureReady();
        var texels = new float[across * down * 64];
        fixed (byte* input = blocks)
        fixed (float* output = texels)
        {
            Texenc.DecodeBc6h(input, across * down, output);
        }

        var rgba = new float[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var block = ((y / 4 * across) + (x / 4)) * 64;
                Array.Copy(texels, block + ((((y % 4) * 4) + (x % 4)) * 4), rgba, ((y * width) + x) * 4, 4);
            }
        }

        return rgba;
    }

    // The native decoders read 16 bytes for every block, so a short span would be read past its end.
    private static (int Across, int Down) BlockGrid(int width, int height, ReadOnlySpan<byte> blocks)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        var (across, down) = ((width + 3) / 4, (height + 3) / 4);
        var needed = (long)across * down * 16;
        if (blocks.Length < needed)
        {
            throw new ArgumentException($"A {width} x {height} level needs {needed} bytes of blocks, but {blocks.Length} were given.", nameof(blocks));
        }

        return (across, down);
    }

    private static void EncodeRow(Ktx2Format format, int width, int height, byte[] rgba, int by, int across, byte[] output)
    {
        var texels = new byte[across * 64];
        for (var bx = 0; bx < across; bx++)
        {
            for (var t = 0; t < 16; t++)
            {
                var source = ((Math.Min((by * 4) + (t / 4), height - 1) * width) + Math.Min((bx * 4) + (t % 4), width - 1)) * 4;
                Array.Copy(rgba, source, texels, (bx * 64) + (t * 4), 4);
            }
        }

        fixed (byte* input = texels)
        fixed (byte* blocks = &output[by * across * 16])
        {
            if (format is Ktx2Format.Bc5Unorm)
            {
                Texenc.Bc5(input, across, blocks);
            }
            else
            {
                Texenc.Bc7(input, across, blocks);
            }
        }
    }
}
