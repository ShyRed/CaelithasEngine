using System.Buffers.Binary;
using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Output;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Screenshots;

/// <summary>One Frame's output image as the swapchain held it, ready to write as PNG.</summary>
/// <remarks>
/// <para>
/// SDR (8-bit formats, and 10-bit with <see cref="OutputEncoding.Srgb"/>) becomes an sRGB PNG with <c>cICP</c> 1/13/0/1
/// and an <c>sRGB</c> chunk, 8 bits per channel from 8-bit formats and 16 from 10-bit ones. HDR becomes a 16-bit PNG
/// in Rec. 2020 with the PQ curve, <c>cICP</c> 9/16/0/1, and a <c>cLLI</c> chunk measured on the image. HDR10 pixels
/// keep their PQ values; scRGB pixels (1.0 = 80 nits) are converted to Rec. 2020 and encoded with PQ. Alpha is dropped:
/// the swapchain is opaque.
/// </para>
/// <para>
/// Immutable: it keeps its own copy of the pixels, so a worker can encode it while the main thread renders. Encoding allocates the whole image twice
/// (filtered rows, compressed data): it is for Scripted Runs and bug reports, not every Frame.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// using var file = File.Create("out/menu.png");
/// new Screenshot(size, VkFormat.B8G8R8A8UNorm, OutputEncoding.Srgb, pixels).WritePng(file);
/// </code>
/// </example>
public sealed class Screenshot
{
    private readonly ReadOnlyMemory<byte> _pixels;

    /// <summary>Copies tightly packed pixels in a swapchain format.</summary>
    /// <param name="size">The width and height in pixels.</param>
    /// <param name="format">The swapchain format the pixels are in, such as <see cref="VkFormat.B8G8R8A8UNorm"/>.</param>
    /// <param name="encoding">What the final pass wrote into them.</param>
    /// <param name="pixels">Rows top to bottom, with no padding between them.</param>
    /// <exception cref="ArgumentException">The format, the encoding and the byte count do not fit together.</exception>
    public Screenshot(int2 size, VkFormat format, OutputEncoding encoding, ReadOnlyMemory<byte> pixels)
        : this(size, format, encoding, pixels, copy: true)
    {
    }

    private Screenshot(int2 size, VkFormat format, OutputEncoding encoding, ReadOnlyMemory<byte> pixels, bool copy)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.X, nameof(size));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Y, nameof(size));
        var bytes = BytesPerPixel(format, encoding);
        if (pixels.Length != (long)size.X * size.Y * bytes)
        {
            throw new ArgumentException(
                $"A {size.X} x {size.Y} {format} image holds {(long)size.X * size.Y * bytes} bytes, not {pixels.Length}.", nameof(pixels));
        }

        Size = size;
        Format = format;
        Encoding = encoding;
        _pixels = copy ? pixels.ToArray() : pixels;
    }

    /// <summary>The width and height in pixels.</summary>
    public int2 Size { get; }

    /// <summary>The swapchain format of the pixels.</summary>
    public VkFormat Format { get; }

    /// <summary>What the final pass wrote: the sRGB curve, PQ or scRGB.</summary>
    public OutputEncoding Encoding { get; }

    /// <summary>Whether the image is HDR, and so becomes a 16-bit PQ PNG.</summary>
    public bool IsHdr => Encoding is OutputEncoding.Pq or OutputEncoding.ScRgb;

    /// <summary>Writes the image as a PNG: 8-bit sRGB in SDR, 16-bit PQ with <c>cICP</c> and <c>cLLI</c> in HDR.</summary>
    public void WritePng(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var width = Size.X;
        var height = Size.Y;
        var deep = Format is not (VkFormat.B8G8R8A8UNorm or VkFormat.B8G8R8A8SRGB or VkFormat.R8G8B8A8UNorm or VkFormat.R8G8B8A8SRGB
            or VkFormat.A8B8G8R8UNormPack32 or VkFormat.A8B8G8R8SRGBPack32);
        var sampleBytes = deep ? 2 : 1;
        var stride = width * 3 * sampleBytes;
        var rows = new byte[height * stride];
        var pixels = _pixels.Span;
        var source = BytesPerPixel(Format, Encoding);
        var maxNits = 0.0;
        var sumNits = 0.0;
        for (var y = 0; y < height; y++)
        {
            var row = rows.AsSpan(y * stride, stride);
            for (var x = 0; x < width; x++)
            {
                var pixel = pixels.Slice(((y * width) + x) * source, source);
                if (!deep)
                {
                    var red = Format is VkFormat.B8G8R8A8UNorm or VkFormat.B8G8R8A8SRGB ? 2 : 0;
                    row[x * 3] = pixel[red];
                    row[(x * 3) + 1] = pixel[1];
                    row[(x * 3) + 2] = pixel[2 - red];
                    continue;
                }

                var rgb = Deep(pixel);
                var out16 = row.Slice(x * 6, 6);
                BinaryPrimitives.WriteUInt16BigEndian(out16, (ushort)rgb.X);
                BinaryPrimitives.WriteUInt16BigEndian(out16[2..], (ushort)rgb.Y);
                BinaryPrimitives.WriteUInt16BigEndian(out16[4..], (ushort)rgb.Z);
                if (IsHdr)
                {
                    var nits = PqNits.Table[Math.Max(rgb.X, Math.Max(rgb.Y, rgb.Z))];
                    maxNits = Math.Max(maxNits, nits);
                    sumNits += nits;
                }
            }
        }

        var format = new PngFormat(width, height, PngColour.Rgb, deep ? 16 : 8);
        if (IsHdr)
        {
            var light = new byte[8];
            BinaryPrimitives.WriteUInt32BigEndian(light, (uint)Math.Round(maxNits * 10000.0));
            BinaryPrimitives.WriteUInt32BigEndian(light.AsSpan(4), (uint)Math.Round(sumNits / ((double)width * height) * 10000.0));
            Png.Write(destination, format, rows, new PngOptions { Chunks = [new("cICP", [9, 16, 0, 1]), new("cLLI", light)] });
        }
        else
        {
            Png.Write(destination, format, rows, new PngOptions { Chunks = [new("cICP", [1, 13, 0, 1]), new("sRGB", [0])] });
        }
    }

    // One 10-bit or FP16 pixel as three 16-bit samples.
    private int3 Deep(ReadOnlySpan<byte> pixel)
    {
        if (Format == VkFormat.R16G16B16A16SFloat)
        {
            var scRgb = new float3(
                (float)BinaryPrimitives.ReadHalfLittleEndian(pixel),
                (float)BinaryPrimitives.ReadHalfLittleEndian(pixel[2..]),
                (float)BinaryPrimitives.ReadHalfLittleEndian(pixel[4..]));
            var nits = OutputColor.Multiply(OutputColor.Rec709To2020, scRgb) * 80f;
            return new int3(Quantize(OutputColor.PqEncode(nits.X)), Quantize(OutputColor.PqEncode(nits.Y)), Quantize(OutputColor.PqEncode(nits.Z)));
        }

        var word = BinaryPrimitives.ReadUInt32LittleEndian(pixel);
        var low = Widen(word & 1023);
        var middle = Widen((word >> 10) & 1023);
        var high = Widen((word >> 20) & 1023);
        return Format == VkFormat.A2R10G10B10UNormPack32 ? new int3(high, middle, low) : new int3(low, middle, high);
    }

    // 10 bits to 16, rounded to nearest: 1023 is 65535.
    private static int Widen(uint value) => (int)(((value * 65535u) + 511u) / 1023u);

    private static int Quantize(float signal) => (int)MathF.Round(Math.Clamp(signal, 0f, 1f) * 65535f);

    // Nits for each 16-bit PQ sample, built on the first HDR screenshot: one table instead of two powers per pixel.
    private static class PqNits
    {
        public static readonly double[] Table = Build();

        private static double[] Build()
        {
            var table = new double[65536];
            for (var i = 0; i < table.Length; i++)
            {
                table[i] = PqToNits(i / 65535.0);
            }

            return table;
        }
    }

    // The PQ EOTF (SMPTE ST 2084): a signal in [0, 1] to absolute nits.
    private static double PqToNits(double signal)
    {
        const double m1 = 2610.0 / 16384.0;
        const double m2 = 2523.0 / 4096.0 * 128.0;
        const double c1 = 3424.0 / 4096.0;
        const double c2 = 2413.0 / 4096.0 * 32.0;
        const double c3 = 2392.0 / 4096.0 * 32.0;
        var e = Math.Pow(signal, 1.0 / m2);
        return 10000.0 * Math.Pow(Math.Max(e - c1, 0.0) / (c2 - (c3 * e)), 1.0 / m1);
    }

    // Takes the pixels without a copy: the readback hands over an array nothing else holds.
    internal static Screenshot Adopt(int2 size, VkFormat format, OutputEncoding encoding, byte[] pixels) =>
        new(size, format, encoding, pixels, copy: false);

    internal static int BytesPerPixel(VkFormat format, OutputEncoding encoding) => (format, encoding) switch
    {
        // A8B8G8R8 packs into a little-endian word, so its bytes lie R, G, B, A like R8G8B8A8.
        (VkFormat.B8G8R8A8UNorm or VkFormat.R8G8B8A8UNorm or VkFormat.A8B8G8R8UNormPack32, OutputEncoding.Srgb) => 4,
        (VkFormat.B8G8R8A8SRGB or VkFormat.R8G8B8A8SRGB or VkFormat.A8B8G8R8SRGBPack32, OutputEncoding.SrgbByFormat) => 4,
        (VkFormat.A2B10G10R10UNormPack32 or VkFormat.A2R10G10B10UNormPack32, OutputEncoding.Srgb or OutputEncoding.Pq) => 4,
        (VkFormat.R16G16B16A16SFloat, OutputEncoding.ScRgb) => 8,
        _ => throw new ArgumentException(
            $"A screenshot can't be taken from {format} holding {encoding}. Swapchains use 8-bit sRGB, 10-bit sRGB or PQ, or FP16 scRGB.",
            nameof(format)),
    };
}
