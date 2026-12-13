using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Cook.Textures;

/// <summary>Cuts a level into 4 × 4 blocks and encodes them with caelithas_texenc, one block row per task.</summary>
/// <remarks>
/// A level whose side is not a multiple of 4 repeats its last column and row into the missing texels, as a sampler
/// clamping to the edge would read them. Each block's bytes depend only on its texels, so threading does not change the
/// output.
/// </remarks>
internal static unsafe class TextureBlocks
{
    /// <summary>Encodes an RGBA8 level as BC7 or BC5.</summary>
    public static byte[] Encode(Ktx2Format format, int width, int height, byte[] rgba)
    {
        Texenc.EnsureReady();
        var (across, down) = ((width + 3) / 4, (height + 3) / 4);
        var output = new byte[across * down * 16];
        Parallel.For(0, down, by =>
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
        });
        return output;
    }

    /// <summary>Encodes an RGBA float level as BC6H unsigned float.</summary>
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
    public static byte[] Decode(Ktx2Format format, int width, int height, ReadOnlySpan<byte> blocks)
    {
        Texenc.EnsureReady();
        var (across, down) = ((width + 3) / 4, (height + 3) / 4);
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
    public static float[] DecodeHdr(int width, int height, ReadOnlySpan<byte> blocks)
    {
        Texenc.EnsureReady();
        var (across, down) = ((width + 3) / 4, (height + 3) / 4);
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
}
