using System.Buffers.Binary;
using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Rendering.Screenshots;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Tests.Screenshots;

public sealed class ScreenshotTests
{
    private const int Width = 7;
    private const int Height = 5;

    // ITU-R BT.2087, written here apart from the engine's copy, in double precision.
    private static readonly double[,] Rec709To2020 =
    {
        { 0.6274039, 0.3292830, 0.0433131 },
        { 0.0690973, 0.9195404, 0.0113623 },
        { 0.0163914, 0.0880133, 0.8955953 },
    };

    // Each swapchain format a final pass can write, with random pixels, decoded by a separate PNG reader.
    [Theory]
    [InlineData(VkFormat.B8G8R8A8UNorm, OutputEncoding.Srgb)]
    [InlineData(VkFormat.B8G8R8A8SRGB, OutputEncoding.SrgbByFormat)]
    [InlineData(VkFormat.R8G8B8A8UNorm, OutputEncoding.Srgb)]
    [InlineData(VkFormat.A8B8G8R8UNormPack32, OutputEncoding.Srgb)]
    [InlineData(VkFormat.A8B8G8R8SRGBPack32, OutputEncoding.SrgbByFormat)]
    [InlineData(VkFormat.A2B10G10R10UNormPack32, OutputEncoding.Srgb)]
    [InlineData(VkFormat.A2B10G10R10UNormPack32, OutputEncoding.Pq)]
    [InlineData(VkFormat.A2R10G10B10UNormPack32, OutputEncoding.Pq)]
    [InlineData(VkFormat.R16G16B16A16SFloat, OutputEncoding.ScRgb)]
    public void WritePng_EachSwapchainFormat_DecodesToItsPixelsWith8BitSrgbOr16BitPqAndTheirColourChunks(
        VkFormat format, OutputEncoding encoding)
    {
        var random = new Random(12);
        var bytesPerPixel = format == VkFormat.R16G16B16A16SFloat ? 8 : 4;
        var pixels = new byte[Width * Height * bytesPerPixel];
        if (format == VkFormat.R16G16B16A16SFloat)
        {
            // scRGB: 0 to 125 (10000 nits), a few below zero (colours outside Rec. 709) and one over the PQ range.
            for (var i = 0; i < Width * Height * 4; i++)
            {
                var value = i == 5 ? 400f : (float)((random.NextDouble() * 126.0) - 1.0);
                BinaryPrimitives.WriteHalfLittleEndian(pixels.AsSpan(i * 2), (Half)value);
            }
        }
        else
        {
            random.NextBytes(pixels);
        }

        // The screenshot keeps its own copy: the caller's buffer is cleared before the encode.
        var screenshot = new Screenshot(new int2(Width, Height), format, encoding, pixels);
        var source = pixels.ToArray();
        Array.Clear(pixels);
        using var stream = new MemoryStream();
        screenshot.WritePng(stream);
        var png = PngImage.Read(stream.ToArray());

        var hdr = encoding is OutputEncoding.Pq or OutputEncoding.ScRgb;
        var deep = format is VkFormat.A2B10G10R10UNormPack32 or VkFormat.A2R10G10B10UNormPack32 or VkFormat.R16G16B16A16SFloat;
        Assert.Equal((Width, Height, deep ? 16 : 8, 3), (png.Width, png.Height, png.BitDepth, png.Channels));
        Assert.Equal(hdr ? [9, 16, 0, 1] : [1, 13, 0, 1], png.Chunk("cICP"));
        var maxNits = 0.0;
        var sumNits = 0.0;
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var expected = Expected(format, encoding, source.AsSpan((((y * Width) + x) * bytesPerPixel), bytesPerPixel));
                var tolerance = format == VkFormat.R16G16B16A16SFloat ? 2 : 0;
                var brightest = 0.0;
                for (var c = 0; c < 3; c++)
                {
                    var actual = png.Sample(x, y, c);
                    Assert.True(
                        Math.Abs(actual - expected[c]) <= tolerance,
                        $"{format} {encoding} pixel ({x}, {y}) channel {c}: {actual}, expected {expected[c]}");
                    brightest = Math.Max(brightest, PqToNits(expected[c] / 65535.0));
                }

                maxNits = Math.Max(maxNits, brightest);
                sumNits += brightest;
            }
        }

        if (hdr)
        {
            // Content light levels as CTA-861.3 defines them, in 0.0001 nits: the brightest channel of the brightest
            // pixel, and the frame's mean of each pixel's brightest channel.
            var light = png.Chunk("cLLI");
            Assert.Equal(maxNits, BinaryPrimitives.ReadUInt32BigEndian(light) / 10000.0, maxNits * 1e-3);
            Assert.Equal(sumNits / (Width * Height), BinaryPrimitives.ReadUInt32BigEndian(light.AsSpan(4)) / 10000.0, maxNits * 1e-3);
        }
        else
        {
            Assert.Equal([0], png.Chunk("sRGB"));
        }
    }

    // The samples the PNG must hold for one source pixel.
    private static int[] Expected(VkFormat format, OutputEncoding encoding, ReadOnlySpan<byte> pixel)
    {
        switch (format)
        {
            case VkFormat.B8G8R8A8UNorm or VkFormat.B8G8R8A8SRGB:
                return [pixel[2], pixel[1], pixel[0]];
            case VkFormat.R8G8B8A8UNorm or VkFormat.A8B8G8R8UNormPack32 or VkFormat.A8B8G8R8SRGBPack32:
                return [pixel[0], pixel[1], pixel[2]];
            case VkFormat.A2B10G10R10UNormPack32 or VkFormat.A2R10G10B10UNormPack32:
                var word = BinaryPrimitives.ReadUInt32LittleEndian(pixel);
                int[] channels = [(int)(word & 1023), (int)((word >> 10) & 1023), (int)((word >> 20) & 1023)];
                if (format == VkFormat.A2R10G10B10UNormPack32)
                {
                    (channels[0], channels[2]) = (channels[2], channels[0]);
                }

                return [.. channels.Select(v => (int)Math.Round(v * 65535.0 / 1023.0))];
            default:
                double[] linear =
                [
                    (double)BinaryPrimitives.ReadHalfLittleEndian(pixel),
                    (double)BinaryPrimitives.ReadHalfLittleEndian(pixel[2..]),
                    (double)BinaryPrimitives.ReadHalfLittleEndian(pixel[4..]),
                ];
                var result = new int[3];
                for (var row = 0; row < 3; row++)
                {
                    var nits = 80.0 * ((Rec709To2020[row, 0] * linear[0]) + (Rec709To2020[row, 1] * linear[1]) + (Rec709To2020[row, 2] * linear[2]));
                    result[row] = (int)Math.Round(NitsToPq(nits) * 65535.0);
                }

                Assert.Equal(OutputEncoding.ScRgb, encoding);
                return result;
        }
    }

    // SMPTE ST 2084 in double precision.
    private const double M1 = 2610.0 / 16384.0;
    private const double M2 = 2523.0 / 4096.0 * 128.0;
    private const double C1 = 3424.0 / 4096.0;
    private const double C2 = 2413.0 / 4096.0 * 32.0;
    private const double C3 = 2392.0 / 4096.0 * 32.0;

    private static double NitsToPq(double nits)
    {
        var p = Math.Pow(Math.Clamp(nits / 10000.0, 0.0, 1.0), M1);
        return Math.Pow((C1 + (C2 * p)) / (1.0 + (C3 * p)), M2);
    }

    private static double PqToNits(double signal)
    {
        var e = Math.Pow(signal, 1.0 / M2);
        return 10000.0 * Math.Pow(Math.Max(e - C1, 0.0) / (C2 - (C3 * e)), 1.0 / M1);
    }
}
