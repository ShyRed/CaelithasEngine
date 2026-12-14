using System.Buffers.Binary;
using System.IO.Compression;

namespace CaelithasEngine.Core.Assets;

/// <summary>The colour types <see cref="Png.Write"/> writes, with their PNG colour-type numbers.</summary>
public enum PngColour
{
    /// <summary>Truecolour: red, green and blue samples.</summary>
    Rgb = 2,

    /// <summary>Truecolour with alpha: red, green, blue and alpha samples, alpha not premultiplied.</summary>
    Rgba = 6,
}

/// <summary>The size and sample layout of an image for <see cref="Png.Write"/>.</summary>
/// <param name="Width">Pixels across, at least 1.</param>
/// <param name="Height">Pixels down, at least 1.</param>
/// <param name="Colour">Which samples each pixel has.</param>
/// <param name="BitDepth">8 or 16 bits a sample; 16-bit samples are big-endian.</param>
public readonly record struct PngFormat(int Width, int Height, PngColour Colour, int BitDepth = 8)
{
    /// <summary>Bytes in one row of pixels.</summary>
    public int RowBytes => Width * (Colour == PngColour.Rgba ? 4 : 3) * (BitDepth / 8);
}

/// <summary>An ancillary chunk, such as <c>sRGB</c> or <c>cICP</c>, written between the header and the pixels.</summary>
/// <param name="Type">Four ASCII letters.</param>
/// <param name="Data">The chunk's data.</param>
public readonly record struct PngChunk(string Type, byte[] Data);

/// <summary>How hard <see cref="Png.Write"/> deflates the pixels.</summary>
public enum PngCompression
{
    /// <summary>Deflate quickly, as screenshots want.</summary>
    Fastest,

    /// <summary>Deflate as small as the runtime can, for files kept in a repository.</summary>
    Smallest,

    /// <summary>
    /// Store the pixels uncompressed, so the file's bytes depend only on the image: use it where a file's own hash
    /// matters, such as a texture inside a GLB.
    /// </summary>
    None,
}

/// <summary>How <see cref="Png.Write"/> writes the file.</summary>
public sealed record PngOptions
{
    /// <summary>Chunks to write before the pixels, such as colour information.</summary>
    public IReadOnlyList<PngChunk> Chunks { get; init; } = [];

    /// <summary>How hard to deflate the pixels.</summary>
    public PngCompression Compression { get; init; } = PngCompression.Fastest;
}

/// <summary>
/// A minimal PNG writer (PNG Third Edition): truecolour with or without alpha, 8 or 16 bits, no interlacing, filter
/// type 0 on every row, one <c>IDAT</c> chunk.
/// </summary>
/// <remarks>
/// Compressed output comes from <see cref="ZLibStream"/>, whose bytes may change between runtimes: hash a PNG's
/// pixels, never its file, unless it was written with <see cref="PngCompression.None"/>. Shared by screenshots
/// and the Preview tool (docs/research/screenshots.md says why it is our own).
/// </remarks>
/// <example>
/// <code>
/// using var file = File.Create("albedo.png");
/// Png.Write(file, new PngFormat(256, 256, PngColour.Rgba), rgba);
/// </code>
/// </example>
public static class Png
{
    private const int MaxStoredBlock = 65_535;

    private static readonly uint[] CrcTable = CreateCrcTable();

    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>Writes <paramref name="pixels"/> as a PNG file.</summary>
    /// <param name="destination">Where the file goes.</param>
    /// <param name="format">The image's size and samples.</param>
    /// <param name="pixels">Rows top to bottom, <see cref="PngFormat.RowBytes"/> each, no filter bytes.</param>
    /// <param name="options">Extra chunks and compression; the defaults when null.</param>
    /// <exception cref="ArgumentException">The size, bit depth or pixel count does not fit the format, or a chunk type is not four letters.</exception>
    public static void Write(Stream destination, in PngFormat format, ReadOnlySpan<byte> pixels, PngOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (format.Width < 1 || format.Height < 1 || format.BitDepth is not (8 or 16) || format.Colour is not (PngColour.Rgb or PngColour.Rgba))
        {
            throw new ArgumentException($"A PNG of {format.Width} x {format.Height}, {format.Colour}, {format.BitDepth} bits cannot be written: sizes start at 1, depths are 8 or 16.", nameof(format));
        }

        var rowBytes = format.RowBytes;
        if (pixels.Length != (long)rowBytes * format.Height)
        {
            throw new ArgumentException($"{format.Width} x {format.Height} pixels of {format.Colour} take {(long)rowBytes * format.Height} bytes, not {pixels.Length}.", nameof(pixels));
        }

        options ??= new PngOptions();
        destination.Write(Signature);
        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, format.Width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], format.Height);
        header[8] = (byte)format.BitDepth;
        header[9] = (byte)format.Colour;
        header[10] = 0; // deflate
        header[11] = 0; // adaptive filtering
        header[12] = 0; // no interlace
        WriteChunk(destination, "IHDR", header);
        foreach (var chunk in options.Chunks)
        {
            WriteChunk(destination, chunk.Type, chunk.Data);
        }

        var stored = options.Compression == PngCompression.None;
        using (var compressed = new MemoryStream(stored ? pixels.Length + format.Height + 64 : pixels.Length / 4))
        {
            if (!stored)
            {
                var level = options.Compression == PngCompression.Smallest ? CompressionLevel.SmallestSize : CompressionLevel.Fastest;
                using var zlib = new ZLibStream(compressed, level, leaveOpen: true);
                for (var y = 0; y < format.Height; y++)
                {
                    zlib.WriteByte(0); // filter type 0: the row as it is
                    zlib.Write(pixels.Slice(y * rowBytes, rowBytes));
                }
            }
            else
            {
                WriteStored(compressed, pixels, rowBytes, format.Height);
            }

            WriteChunk(destination, "IDAT", compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        }

        WriteChunk(destination, "IEND", []);
    }

    // A zlib stream (RFC 1950) of stored deflate blocks (RFC 1951, section 3.2.4): the filtered rows, uncompressed.
    private static void WriteStored(Stream destination, ReadOnlySpan<byte> pixels, int rowBytes, int height)
    {
        var total = (long)(rowBytes + 1) * height;
        destination.WriteByte(0x78); // deflate, 32 KiB window
        destination.WriteByte(0x01); // no dictionary, fastest; 0x7801 is a multiple of 31
        Span<byte> blockHeader = stackalloc byte[5];
        uint a = 1, b = 0;
        var row = -1; // -1 stands for the filter byte before each row
        var y = 0;
        var x = 0;
        for (var written = 0L; written < total;)
        {
            var length = (int)Math.Min(MaxStoredBlock, total - written);
            written += length;
            blockHeader[0] = written == total ? (byte)1 : (byte)0;
            BinaryPrimitives.WriteUInt16LittleEndian(blockHeader[1..], (ushort)length);
            BinaryPrimitives.WriteUInt16LittleEndian(blockHeader[3..], (ushort)~length);
            destination.Write(blockHeader);
            while (length > 0)
            {
                if (row < 0)
                {
                    destination.WriteByte(0);
                    b = (b + a) % 65_521;
                    row = 0;
                    x = 0;
                    length--;
                    continue;
                }

                var take = Math.Min(length, rowBytes - x);
                var part = pixels.Slice((y * rowBytes) + x, take);
                destination.Write(part);
                foreach (var value in part)
                {
                    a = (a + value) % 65_521;
                    b = (b + a) % 65_521;
                }

                x += take;
                length -= take;
                if (x == rowBytes)
                {
                    row = -1;
                    y++;
                }
            }
        }

        Span<byte> adler = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(adler, (b << 16) | a);
        destination.Write(adler);
    }

    private static void WriteChunk(Stream destination, string type, ReadOnlySpan<byte> data)
    {
        if (type is not { Length: 4 })
        {
            throw new ArgumentException($"A PNG chunk type has four letters, not '{type}'.", nameof(type));
        }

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
