using System.Buffers.Binary;
using System.IO.Compression;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Preview;

/// <summary>Pictures to and from PNG: written with Core's <see cref="Png"/>, read back only for <c>--check</c>.</summary>
internal static class PngFiles
{
    /// <summary>
    /// The PNG of <paramref name="image"/>: RGB when it is opaque, RGBA otherwise. Checked-in previews deflate as small
    /// as they can; <see cref="PngCompression.None"/> makes the bytes depend only on the picture (for GLB textures).
    /// </summary>
    public static byte[] Encode(RgbaImage image, PngCompression compression = PngCompression.Smallest)
    {
        ArgumentNullException.ThrowIfNull(image);
        using var stream = new MemoryStream();
        var options = new PngOptions { Compression = compression, Chunks = [new("sRGB", [0])] };
        if (image.IsOpaque)
        {
            Png.Write(stream, new PngFormat(image.Width, image.Height, PngColour.Rgb), image.ToRgb(), options);
        }
        else
        {
            Png.Write(stream, new PngFormat(image.Width, image.Height, PngColour.Rgba), image.Pixels, options);
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Reads an 8-bit RGB or RGBA PNG without interlacing, any filter, as <see cref="Encode"/> and most tools write it.
    /// </summary>
    /// <exception cref="InvalidDataException">The bytes are not such a PNG.</exception>
    public static RgbaImage Decode(ReadOnlySpan<byte> png)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        if (!png.StartsWith(signature))
        {
            throw new InvalidDataException("Not a PNG file.");
        }

        int width = 0, height = 0, channels = 0;
        using var idat = new MemoryStream();
        for (var offset = 8; offset + 12 <= png.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png[offset..]);
            if (length < 0 || offset + 12L + length > png.Length)
            {
                throw new InvalidDataException("A PNG chunk runs past the end of the file.");
            }

            var type = png.Slice(offset + 4, 4);
            var data = png.Slice(offset + 8, length);
            if (type.SequenceEqual("IHDR"u8))
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                channels = data[9] switch { 2 => 3, 6 => 4, _ => 0 };
                if (data[8] != 8 || channels == 0 || data[12] != 0 || width is < 1 or > 1 << 14 || height is < 1 or > 1 << 14)
                {
                    throw new InvalidDataException("Only 8-bit RGB or RGBA PNGs without interlacing are read.");
                }
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                idat.Write(data);
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                break;
            }

            offset += 12 + length;
        }

        if (channels == 0)
        {
            throw new InvalidDataException("The PNG has no header.");
        }

        var stride = width * channels;
        var raw = new byte[(stride + 1) * height];
        idat.Position = 0;
        using (var zlib = new ZLibStream(idat, CompressionMode.Decompress))
        {
            zlib.ReadExactly(raw);
        }

        var image = new RgbaImage(width, height);
        var previous = new byte[stride];
        var current = new byte[stride];
        for (var y = 0; y < height; y++)
        {
            var row = raw.AsSpan((y * (stride + 1)) + 1, stride);
            Unfilter(raw[y * (stride + 1)], row, previous, current, channels);
            for (var x = 0; x < width; x++)
            {
                var alpha = channels == 4 ? current[(x * 4) + 3] : (byte)255;
                image.Set(x, y, new Rgba(current[x * channels], current[(x * channels) + 1], current[(x * channels) + 2], alpha));
            }

            (previous, current) = (current, previous);
        }

        return image;
    }

    // PNG section 9: the five filter types, undone with the row above.
    private static void Unfilter(byte filter, ReadOnlySpan<byte> row, ReadOnlySpan<byte> above, Span<byte> output, int bpp)
    {
        for (var i = 0; i < row.Length; i++)
        {
            int left = i >= bpp ? output[i - bpp] : 0, up = above[i], upLeft = i >= bpp ? above[i - bpp] : 0;
            output[i] = filter switch
            {
                0 => row[i],
                1 => (byte)(row[i] + left),
                2 => (byte)(row[i] + up),
                3 => (byte)(row[i] + ((left + up) / 2)),
                4 => (byte)(row[i] + Paeth(left, up, upLeft)),
                _ => throw new InvalidDataException($"Unknown PNG filter type {filter}."),
            };
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
