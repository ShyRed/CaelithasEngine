using System.Buffers.Binary;
using System.IO.Compression;

namespace CaelithasEngine.Rendering.Screenshots;

// A minimal PNG writer (PNG Third Edition): truecolour, 8 or 16 bits, no interlacing, filter type 0 on every row,
// one IDAT chunk. Colour chunks go between IHDR and IDAT. See docs/research/screenshots.md for why it is our own.
internal static class Png
{
    private static readonly uint[] CrcTable = CreateCrcTable();

    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    // Writes a truecolour PNG. rows holds height rows of width RGB pixels with one filter byte (0) before each row,
    // samples big-endian. colourChunks are (type, data) pairs written before the image data.
    public static void Write(Stream destination, int width, int height, int bitDepth, byte[] rows, ReadOnlySpan<(string Type, byte[] Data)> colourChunks)
    {
        destination.Write(Signature);
        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = (byte)bitDepth;
        header[9] = 2; // truecolour
        header[10] = 0; // deflate
        header[11] = 0; // adaptive filtering
        header[12] = 0; // no interlace
        WriteChunk(destination, "IHDR", header);
        foreach (var (type, data) in colourChunks)
        {
            WriteChunk(destination, type, data);
        }

        using (var compressed = new MemoryStream(rows.Length / 4))
        {
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
            {
                zlib.Write(rows);
            }

            WriteChunk(destination, "IDAT", compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        }

        WriteChunk(destination, "IEND", []);
    }

    private static void WriteChunk(Stream destination, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> prefix = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(prefix, data.Length);
        for (var i = 0; i < 4; i++)
        {
            prefix[4 + i] = (byte)type[i];
        }

        destination.Write(prefix);
        destination.Write(data);
        var crc = Crc(0xFFFFFFFFu, prefix[4..]);
        crc = Crc(crc, data) ^ 0xFFFFFFFFu;
        Span<byte> suffix = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(suffix, crc);
        destination.Write(suffix);
    }

    // CRC-32 over the chunk type and data (ISO 3309, as PNG section 5.5 defines it).
    private static uint Crc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
        {
            crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (var n = 0u; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
