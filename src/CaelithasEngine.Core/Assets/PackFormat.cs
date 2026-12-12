using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Numerics;
using System.Text;

namespace CaelithasEngine.Core.Assets;

/// <summary>How a Pack entry's bytes are stored.</summary>
public enum PackCompression
{
    /// <summary>As they are, so a range (such as one KTX2 mip) reads straight from the Pack.</summary>
    Stored = 0,

    /// <summary>One Zstandard frame, read whole.</summary>
    Zstandard = 1,
}

/// <summary>One Asset in a Pack: where its bytes lie and how they are stored.</summary>
/// <param name="Offset">The first stored byte, from the start of the Pack; a multiple of the Pack's alignment.</param>
/// <param name="StoredLength">The bytes in the Pack.</param>
/// <param name="Length">The Asset's bytes once read.</param>
/// <param name="Compression">How the bytes are stored.</param>
/// <param name="Hash">The first 128 bits of the SHA-256 of the Asset's bytes, little-endian.</param>
public readonly record struct PackEntry(long Offset, long StoredLength, long Length, PackCompression Compression, UInt128 Hash);

// The .cpack layout (docs/adr/0024-packs-are-our-own-format.md), version 1, little-endian:
//   header, 64 bytes: magic "CPACK\r\n\x1A", u32 version, u32 alignment, u32 entry count, u32 names length,
//                     u64 table of contents offset, u64 its stored length, u64 file length, 16 zero bytes;
//   entry data, each entry starting on the alignment (entries may overlap: every one lies inside the entry data);
//   table of contents, one Zstandard frame, last in the file: entry records in ordinal name order, then the names.
//   entry record, 48 bytes: u64 offset, u64 stored length, u64 length, u32 name offset, u16 name length,
//                           u8 compression, u8 zero, 16-byte hash.
internal readonly record struct PackLayout(int Alignment, int EntryCount, int NamesLength, long TocOffset, int TocStoredLength);

/// <summary>Reads and writes the parts of a Pack that are not entry data. Parsing never throws: it reports problems.</summary>
internal static class PackFormat
{
    public const int HeaderLength = 64;
    public const int RecordLength = 48;
    public const int Version = 1;
    public const int MinAlignment = 16;
    public const int MaxAlignment = 65536;

    // Bounds what a damaged header can make the reader allocate.
    public const int MaxEntries = 1 << 20;
    public const int MaxNamesLength = 64 << 20;

    // The zstd level for the table of contents and compressed entries: cooking is offline, so the smallest output.
    public const int CompressionLevel = 19;

    public static ReadOnlySpan<byte> Magic => "CPACK\r\n\u001A"u8;

    public static bool TryReadHeader(ReadOnlySpan<byte> header, long fileLength, out PackLayout layout, [NotNullWhen(false)] out string? problem)
    {
        layout = default;
        if (header.Length < HeaderLength || !header[..Magic.Length].SequenceEqual(Magic))
        {
            problem = "is not a Pack (.cpack): its first bytes are not the Pack header.";
            return false;
        }

        var version = U32(header, 8);
        var alignment = U32(header, 12);
        var entries = U32(header, 16);
        var names = U32(header, 20);
        var tocOffset = U64(header, 24);
        var tocStored = U64(header, 32);
        var recorded = U64(header, 40);
        problem = version != Version ? $"has Pack format version {version}; this engine reads version {Version}. Cook the Pack again."
            : recorded != (ulong)fileLength ? $"has a length of {fileLength} bytes, but its header records {recorded}: the file is cut short or was changed. Cook the Pack again."
            : !BitOperations.IsPow2(alignment) || alignment is < MinAlignment or > MaxAlignment ? $"has an alignment of {alignment}; it must be a power of two from {MinAlignment} to {MaxAlignment}."
            : entries > MaxEntries || names > MaxNamesLength ? $"has a table of contents of {entries} entries and {names} name bytes, more than a Pack may hold ({MaxEntries} and {MaxNamesLength})."
            : tocOffset < HeaderLength || tocOffset > (ulong)fileLength || tocStored is 0 or > int.MaxValue || tocStored != (ulong)fileLength - tocOffset ? $"has its table of contents at {tocOffset}, {tocStored} bytes long, which is not the end of the {fileLength}-byte file."
            : null;
        if (problem is not null)
        {
            return false;
        }

        layout = new PackLayout((int)alignment, (int)entries, (int)names, (long)tocOffset, (int)tocStored);
        return true;
    }

    public static bool TryReadIndex(
        in PackLayout layout,
        ReadOnlySpan<byte> storedToc,
        [NotNullWhen(true)] out AssetName[]? names,
        [NotNullWhen(true)] out PackEntry[]? entries,
        [NotNullWhen(false)] out string? problem)
    {
        names = null;
        entries = null;
        var toc = new byte[(layout.EntryCount * RecordLength) + layout.NamesLength];
        if (!ZstandardDecoder.TryDecompress(storedToc, toc, out var written) || written != toc.Length)
        {
            problem = $"has a damaged table of contents: it does not decode to the {toc.Length} bytes its header records.";
            return false;
        }

        var nameBytes = toc.AsSpan(layout.EntryCount * RecordLength);
        var foundNames = new AssetName[layout.EntryCount];
        var foundEntries = new PackEntry[layout.EntryCount];
        for (var i = 0; i < layout.EntryCount; i++)
        {
            var record = toc.AsSpan(i * RecordLength, RecordLength);
            var nameOffset = U32(record, 24);
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(record[28..]);
            if (nameOffset > (uint)nameBytes.Length || nameLength > nameBytes.Length - nameOffset
                || !AssetName.TryParse(Encoding.Latin1.GetString(nameBytes.Slice((int)nameOffset, nameLength)), out var name))
            {
                problem = $"has a table of contents whose entry {i} has no valid Asset name.";
                return false;
            }

            var offset = U64(record, 0);
            var stored = U64(record, 8);
            var length = U64(record, 16);
            var compression = record[30];
            var previous = i > 0 ? foundNames[i - 1].Value : null;
            problem = string.Equals(previous, name.Value, StringComparison.Ordinal) ? $"has a table of contents that names '{name}' twice."
                : previous is not null && string.CompareOrdinal(previous, name.Value) > 0 ? $"has a table of contents with '{name}' after '{previous}', out of name order."
                : compression > (byte)PackCompression.Zstandard || record[31] != 0 ? $"has a table of contents whose entry '{name}' has unknown compression {compression}."
                : offset < HeaderLength || offset % (ulong)layout.Alignment != 0 ? $"has a table of contents whose entry '{name}' starts at {offset}, not on the {layout.Alignment}-byte alignment after the header."
                : offset > (ulong)layout.TocOffset || stored > (ulong)layout.TocOffset - offset ? $"has a table of contents whose entry '{name}' runs past the entry data."
                : compression == (byte)PackCompression.Stored && stored != length ? $"has a table of contents whose stored entry '{name}' is {stored} bytes stored but {length} long."
                : length > (ulong)Array.MaxLength || stored > (ulong)Array.MaxLength ? $"has a table of contents whose entry '{name}' is {Math.Max(length, stored)} bytes, larger than an Asset may be."
                : null;
            if (problem is not null)
            {
                return false;
            }

            foundNames[i] = name;
            foundEntries[i] = new PackEntry((long)offset, (long)stored, (long)length, (PackCompression)compression, BinaryPrimitives.ReadUInt128LittleEndian(record[32..]));
        }

        names = foundNames;
        entries = foundEntries;
        problem = null;
        return true;
    }

    public static void WriteHeader(Span<byte> header, in PackLayout layout, long fileLength)
    {
        header.Clear();
        Magic.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], Version);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..], (uint)layout.Alignment);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], (uint)layout.EntryCount);
        BinaryPrimitives.WriteUInt32LittleEndian(header[20..], (uint)layout.NamesLength);
        BinaryPrimitives.WriteInt64LittleEndian(header[24..], layout.TocOffset);
        BinaryPrimitives.WriteInt64LittleEndian(header[32..], layout.TocStoredLength);
        BinaryPrimitives.WriteInt64LittleEndian(header[40..], fileLength);
    }

    public static void WriteRecord(Span<byte> record, in PackEntry entry, int nameOffset, int nameLength)
    {
        record.Clear();
        BinaryPrimitives.WriteInt64LittleEndian(record, entry.Offset);
        BinaryPrimitives.WriteInt64LittleEndian(record[8..], entry.StoredLength);
        BinaryPrimitives.WriteInt64LittleEndian(record[16..], entry.Length);
        BinaryPrimitives.WriteInt32LittleEndian(record[24..], nameOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(record[28..], (ushort)nameLength);
        record[30] = (byte)entry.Compression;
        BinaryPrimitives.WriteUInt128LittleEndian(record[32..], entry.Hash);
    }

    private static uint U32(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);

    private static ulong U64(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt64LittleEndian(bytes[offset..]);
}
