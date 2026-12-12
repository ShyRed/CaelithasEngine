using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace CaelithasEngine.Rendering.Tests.Screenshots;

// A PNG decoder written apart from the engine's writer, for tests: it checks the signature, every chunk's CRC (bit by
// bit, not by table), the chunk order, and undoes all five filters, so a writer bug cannot cancel itself out.
// Truecolour only (colour type 2 and 6), 8 or 16 bits, no interlacing: what screenshots use.
internal sealed class PngImage
{
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    private PngImage(int width, int height, int bitDepth, int channels, ushort[] samples, List<(string Type, byte[] Data)> chunks)
    {
        Width = width;
        Height = height;
        BitDepth = bitDepth;
        Channels = channels;
        Samples = samples;
        Chunks = chunks;
    }

    public int Width { get; }

    public int Height { get; }

    public int BitDepth { get; }

    public int Channels { get; }

    // Row-major, Channels samples per pixel, each 0..255 or 0..65535.
    public ushort[] Samples { get; }

    public IReadOnlyList<(string Type, byte[] Data)> Chunks { get; }

    public int Max => (1 << BitDepth) - 1;

    public byte[] Chunk(string type)
    {
        foreach (var (name, data) in Chunks)
        {
            if (name == type)
            {
                return data;
            }
        }

        throw new InvalidOperationException($"The PNG has no {type} chunk; it has {string.Join(", ", Chunks.Select(c => c.Type))}.");
    }

    public ushort Sample(int x, int y, int channel) => Samples[(((y * Width) + x) * Channels) + channel];

    public static PngImage Read(string path) => Read(File.ReadAllBytes(path));

    public static PngImage Read(byte[] png)
    {
        if (!png.AsSpan(0, 8).SequenceEqual(Signature))
        {
            throw new InvalidDataException("Not a PNG: the signature is wrong.");
        }

        var chunks = new List<(string Type, byte[] Data)>();
        var position = 8;
        while (position < png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(position));
            var type = Encoding.ASCII.GetString(png, position + 4, 4);
            var data = png.AsSpan(position + 8, length).ToArray();
            var crc = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(position + 8 + length));
            if (crc != Crc(png.AsSpan(position + 4, 4 + length)))
            {
                throw new InvalidDataException($"Chunk {type} has a wrong CRC.");
            }

            chunks.Add((type, data));
            position += 12 + length;
        }

        if (chunks[0].Type != "IHDR" || chunks[^1].Type != "IEND")
        {
            throw new InvalidDataException("A PNG starts with IHDR and ends with IEND.");
        }

        var firstData = chunks.FindIndex(c => c.Type == "IDAT");
        var lastData = chunks.FindLastIndex(c => c.Type == "IDAT");
        for (var i = firstData; i <= lastData; i++)
        {
            if (chunks[i].Type != "IDAT")
            {
                throw new InvalidDataException("IDAT chunks must be consecutive.");
            }
        }

        foreach (var colour in new[] { "cICP", "sRGB", "cLLI", "mDCV", "gAMA", "cHRM", "iCCP" })
        {
            var at = chunks.FindIndex(c => c.Type == colour);
            if (at > firstData)
            {
                throw new InvalidDataException($"{colour} must come before IDAT.");
            }
        }

        var header = chunks[0].Data;
        var width = BinaryPrimitives.ReadInt32BigEndian(header);
        var height = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4));
        int bitDepth = header[8];
        int colourType = header[9];
        if ((colourType != 2 && colourType != 6) || (bitDepth != 8 && bitDepth != 16) || header[10] != 0 || header[11] != 0 || header[12] != 0)
        {
            throw new InvalidDataException($"This test decoder reads truecolour only, not colour type {colourType} at {bitDepth} bits.");
        }

        var channels = colourType == 2 ? 3 : 4;
        using var compressed = new MemoryStream();
        foreach (var (type, data) in chunks)
        {
            if (type == "IDAT")
            {
                compressed.Write(data);
            }
        }

        compressed.Position = 0;
        using var inflated = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionMode.Decompress))
        {
            zlib.CopyTo(inflated);
        }

        var raw = inflated.ToArray();
        var pixelBytes = channels * bitDepth / 8;
        var stride = width * pixelBytes;
        if (raw.Length != height * (stride + 1))
        {
            throw new InvalidDataException($"The image data holds {raw.Length} bytes, not {height} rows of {stride + 1}.");
        }

        var rows = new byte[height * stride];
        for (var y = 0; y < height; y++)
        {
            var filter = raw[y * (stride + 1)];
            var line = raw.AsSpan((y * (stride + 1)) + 1, stride);
            var current = rows.AsSpan(y * stride, stride);
            var previous = y == 0 ? new byte[stride] : rows.AsSpan((y - 1) * stride, stride);
            for (var i = 0; i < stride; i++)
            {
                int a = i >= pixelBytes ? current[i - pixelBytes] : 0;
                int b = previous[i];
                int c = i >= pixelBytes ? previous[i - pixelBytes] : 0;
                var predictor = filter switch
                {
                    0 => 0,
                    1 => a,
                    2 => b,
                    3 => (a + b) / 2,
                    4 => Paeth(a, b, c),
                    _ => throw new InvalidDataException($"Row {y} has filter type {filter}."),
                };
                current[i] = (byte)(line[i] + predictor);
            }
        }

        var samples = new ushort[width * height * channels];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = bitDepth == 8 ? rows[i] : BinaryPrimitives.ReadUInt16BigEndian(rows.AsSpan(i * 2));
        }

        return new PngImage(width, height, bitDepth, channels, samples, chunks);
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    // CRC-32 as PNG defines it (ISO 3309), one bit at a time.
    private static uint Crc(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in bytes)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return ~crc;
    }
}
