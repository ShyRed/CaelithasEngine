using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using CaelithasEngine.Core.Assets;
using CsCheck;

namespace CaelithasEngine.Core.Tests.Assets;

// Serial: holds an allocation test (docs/design/testing-and-ci.md).
[Collection(SerialTests.Name)]
public sealed class PackSourceTests : IDisposable
{
    private static readonly Gen<(string Name, byte[] Content, PackCompression Compression)[]> Entries = Gen.Select(
        Gen.Int[0, 60],
        Gen.Byte.Array[0, 600],
        Gen.Enum<PackCompression>(),
        (id, content, compression) => ($"folder{id % 4}/asset{id}.bin", content, compression)).Array[0, 30];

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    // Whatever goes in comes back: every name is listed and found, its bytes read whole or a range at a time, and
    // each entry starts on the pack's alignment, so a KTX2 mip inside it keeps its own alignment.
    [Fact]
    public void RoundTrip_AnyEntries_ReadsBackEveryEntryAligned()
    {
        Gen.Select(Entries, Gen.OneOf(Gen.Const(16), Gen.Const(4096))).Sample((entries, alignment) =>
        {
            var unique = entries.DistinctBy(entry => entry.Name).ToArray();
            var path = _folder.Combine($"{Guid.NewGuid():N}.cpack");
            using (var file = File.Create(path))
            {
                var writer = new PackWriter(file, alignment);
                foreach (var (name, content, compression) in unique)
                {
                    writer.Add(AssetName.Parse(name), content, compression);
                }

                writer.Finish();
            }

            using var pack = new PackSource(path);

            Assert.Equal(unique.Select(entry => entry.Name).Order(StringComparer.Ordinal), pack.List().Select(name => name.Value).Order(StringComparer.Ordinal));
            foreach (var (name, content, compression) in unique)
            {
                Assert.True(pack.TryRead(AssetName.Parse(name), out var read));
                Assert.Equal(content, read);
                Assert.True(pack.TryFind(AssetName.Parse(name), out var entry));
                Assert.Equal((0L, content.Length, Hash(content)), (entry.Offset % alignment, entry.Length, entry.Hash));
                if (compression == PackCompression.Stored)
                {
                    var middle = new byte[content.Length / 2];
                    pack.Read(entry, content.Length / 4, middle);
                    Assert.Equal(content.AsSpan(content.Length / 4, middle.Length).ToArray(), middle);
                }

                // Opened, any entry reads in ranges as loaders stream it; a stored one from its place in the file.
                Assert.True(((IAssetSource)pack).TryOpen(AssetName.Parse(name), out var reader));
                var tail = new byte[content.Length - (content.Length / 3)];
                reader.Read(content.Length / 3, tail);
                Assert.Equal(content.AsSpan(content.Length / 3).ToArray(), tail);
                Assert.Equal((content.Length, entry.Offset), (reader.Length, reader.Position));
            }

            Assert.False(pack.TryRead(AssetName.Parse("folder9/missing.bin"), out _));
            Assert.False(pack.TryFind(AssetName.Parse("folder9/missing.bin"), out _));
        });
    }

    // The format is pinned: the writer reproduces the committed Pack byte for byte from the same entries, and the
    // reader still reads it. A change to the layout needs a new format version. The table of contents and one entry are
    // zstd at level 19 from the runtime's bundled libzstd, so a .NET update that changes zstd's output can fail the byte
    // comparison with no format change: then regenerate the fixture, after checking the old one still reads.
    [Fact]
    public void Golden_FixedEntries_WriterReproducesTheCommittedPackAndTheReaderReadsIt()
    {
        var fixture = PackFixture();
        using var written = new MemoryStream();
        WriteGolden(written);

        Assert.Equal(Convert.ToHexString(SHA256.HashData(fixture)), Convert.ToHexString(SHA256.HashData(written.ToArray())));
        using var pack = new PackSource(Path.Combine(AppContext.BaseDirectory, "Assets", "packs", "golden.cpack"));
        foreach (var (name, content, _) in GoldenEntries())
        {
            Assert.True(pack.TryRead(AssetName.Parse(name), out var read));
            Assert.Equal(content, read);
        }
    }

    // A damaged or foreign pack never opens: the message names the file and what is wrong with it. Entry checks run on
    // packs built here byte by byte, header checks on the committed pack with one field changed.
    [Theory]
    [InlineData("truncated", "length")]
    [InlineData("magic", "not a Pack")]
    [InlineData("version", "version")]
    [InlineData("alignment", "alignment")]
    [InlineData("toc past the end", "table of contents")]
    [InlineData("toc offset wraps", "table of contents")] // offset + length overflows to the file length
    [InlineData("toc bytes", "table of contents")]
    [InlineData("entry count", "table of contents")]
    [InlineData("entry past the toc", "a.bin")]
    [InlineData("entry misaligned", "a.bin")]
    [InlineData("entry compression", "a.bin")]
    [InlineData("stored length differs", "a.bin")]
    [InlineData("names unsorted", "b.bin")]
    [InlineData("names repeated", "a.bin")]
    [InlineData("name invalid", "Asset name")]
    [InlineData("entry too large", "a.bin")] // 2 GiB once read: no array holds it
    public void Open_DamagedPack_ThrowsNamingTheFileAndTheProblem(string damage, string named)
    {
        var bytes = damage switch
        {
            "truncated" => PackFixture()[..^1],
            "magic" => Patched(PackFixture(), 0, 0x41u),
            "version" => Patched(PackFixture(), 8, 2u),
            "alignment" => Patched(PackFixture(), 12, 24u),
            "toc past the end" => Patched(PackFixture(), 24, 0x7FFF_0000u),
            "toc offset wraps" => Patched64(Patched64(PackFixture(), 24, ulong.MaxValue - 999), 32, 2002),
            "toc bytes" => Flipped(PackFixture(), (int)BinaryPrimitives.ReadInt64LittleEndian(PackFixture().AsSpan(24)) + 4),
            "entry count" => Patched(PackFixture(), 16, 1000u),
            "entry past the toc" => RawPack(("a.bin", 64, 1000, 1000, 0)),
            "entry misaligned" => RawPack(("a.bin", 72, 8, 8, 0)),
            "entry compression" => RawPack(("a.bin", 64, 8, 8, 7)),
            "stored length differs" => RawPack(("a.bin", 64, 8, 16, 0)),
            "names unsorted" => RawPack(("b.bin", 64, 8, 8, 0), ("a.bin", 80, 8, 8, 0)),
            "names repeated" => RawPack(("a.bin", 64, 8, 8, 0), ("a.bin", 80, 8, 8, 0)),
            "entry too large" => RawPack(("a.bin", 64, 8, 1L << 31, 1)),
            _ => RawPack(("A.bin", 64, 8, 8, 0)),
        };
        var path = _folder.Combine("damaged.cpack");
        File.WriteAllBytes(path, bytes);

        var exception = Assert.Throws<InvalidDataException>(() => new PackSource(path));

        Assert.Contains(path, exception.Message, StringComparison.Ordinal);
        Assert.Contains(named, exception.Message, StringComparison.Ordinal);
    }

    // Mapping the pack and reading its table of contents allocate at open; finding an entry and reading a range of
    // it, such as one KTX2 mip, then allocate nothing beyond the caller's buffer.
    [Fact]
    public void FindAndRead_AfterOpen_AllocateNothing()
    {
        using var pack = new PackSource(Path.Combine(AppContext.BaseDirectory, "Assets", "packs", "golden.cpack"));
        var name = AssetName.Parse("textures/bark.ktx2");
        var mip = new byte[64];

        Allocations.AssertNone(() =>
        {
            pack.TryFind(name, out var entry);
            pack.Read(entry, 128, mip);
        });
    }

    // A table of contents that claims more bytes than an entry's Zstandard frame can hold is refused before the claimed
    // length is allocated, so a small damaged Pack can't make a Streaming thread ask for gigabytes: whole, or by range
    // through TryOpen, as a texture loader reads its header.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Read_ZstandardEntryClaimingMoreThanItsFrame_ThrowsBeforeAllocatingIt(bool byRange)
    {
        var frame = new byte[64];
        Assert.True(ZstandardEncoder.TryCompress("hello"u8, frame, out var frameLength));
        var path = _folder.Combine("bomb.cpack");
        File.WriteAllBytes(path, RawPackWith(frame[..frameLength], ("a.bin", 64, frameLength, 256L << 20, 1)));
        using var pack = new PackSource(path);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var exception = Assert.Throws<InvalidDataException>(() =>
        {
            if (!byRange)
            {
                pack.TryRead(AssetName.Parse("a.bin"), out _);
            }
            else if (((IAssetSource)pack).TryOpen(AssetName.Parse("a.bin"), out var reader))
            {
                reader.Read(0, stackalloc byte[16]);
            }
        });

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1 << 20);
        Assert.Contains("a.bin", exception.Message, StringComparison.Ordinal);
    }

    // A read after the Pack closed fails cleanly instead of touching unmapped memory.
    [Fact]
    public void Read_AfterDispose_ThrowsObjectDisposed()
    {
        var pack = new PackSource(Path.Combine(AppContext.BaseDirectory, "Assets", "packs", "golden.cpack"));
        Assert.True(pack.TryFind(AssetName.Parse("a.txt"), out var entry));
        pack.Dispose();

        Assert.Throws<ObjectDisposedException>(() => pack.Read(entry, 0, new byte[1]));
    }

    internal static byte[] PackFixture() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "packs", "golden.cpack"));

    internal static void WriteGolden(Stream destination)
    {
        var writer = new PackWriter(destination);
        foreach (var (name, content, compression) in GoldenEntries())
        {
            writer.Add(AssetName.Parse(name), content, compression);
        }

        writer.Finish();
    }

    private static IEnumerable<(string Name, byte[] Content, PackCompression Compression)> GoldenEntries()
    {
        yield return ("textures/bark.ktx2", Ktx2FileTests.Fixture("bc7-16x16-zstd.ktx2"), PackCompression.Stored);
        yield return ("a.txt", Encoding.ASCII.GetBytes("hello"), PackCompression.Stored);
        yield return ("meshes/barrel.bin", Enumerable.Range(0, 1000).Select(i => (byte)(i % 13)).ToArray(), PackCompression.Zstandard);
        yield return ("empty", [], PackCompression.Stored);
    }

    private static UInt128 Hash(byte[] content) => BinaryPrimitives.ReadUInt128LittleEndian(SHA256.HashData(content));

    private static byte[] Patched(byte[] bytes, int offset, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
        return bytes;
    }

    private static byte[] Patched64(byte[] bytes, int offset, ulong value)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(offset), value);
        return bytes;
    }

    private static byte[] Flipped(byte[] bytes, int offset)
    {
        bytes[offset] ^= 0xFF;
        return bytes;
    }

    // A version 1 pack built byte by byte, as PackSource's remarks lay it out: a 64-byte header, entry data, then the
    // zstd table of contents (48-byte records in name order, then the names). Data is zeros unless given, from byte 64
    // up to the table of contents at 128; alignment 16.
    private static byte[] RawPack(params (string Name, long Offset, long Stored, long Length, byte Compression)[] entries) =>
        RawPackWith([], entries);

    private static byte[] RawPackWith(byte[] data, params (string Name, long Offset, long Stored, long Length, byte Compression)[] entries)
    {
        var names = Encoding.ASCII.GetBytes(string.Concat(entries.Select(entry => entry.Name)));
        var toc = new byte[(entries.Length * 48) + names.Length];
        var nameOffset = 0;
        for (var i = 0; i < entries.Length; i++)
        {
            var record = toc.AsSpan(i * 48, 48);
            BinaryPrimitives.WriteInt64LittleEndian(record, entries[i].Offset);
            BinaryPrimitives.WriteInt64LittleEndian(record[8..], entries[i].Stored);
            BinaryPrimitives.WriteInt64LittleEndian(record[16..], entries[i].Length);
            BinaryPrimitives.WriteInt32LittleEndian(record[24..], nameOffset);
            BinaryPrimitives.WriteInt16LittleEndian(record[28..], (short)entries[i].Name.Length);
            record[30] = entries[i].Compression;
            nameOffset += entries[i].Name.Length;
        }

        names.CopyTo(toc, entries.Length * 48);
        var compressed = new byte[1024 + toc.Length];
        Assert.True(ZstandardEncoder.TryCompress(toc, compressed, out var compressedLength));
        const long tocOffset = 128;
        var pack = new byte[tocOffset + compressedLength];
        "CPACK\r\n\u001A"u8.CopyTo(pack);
        data.CopyTo(pack, 64);
        BinaryPrimitives.WriteUInt32LittleEndian(pack.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(pack.AsSpan(12), 16);
        BinaryPrimitives.WriteUInt32LittleEndian(pack.AsSpan(16), (uint)entries.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(pack.AsSpan(20), (uint)names.Length);
        BinaryPrimitives.WriteInt64LittleEndian(pack.AsSpan(24), tocOffset);
        BinaryPrimitives.WriteInt64LittleEndian(pack.AsSpan(32), compressedLength);
        BinaryPrimitives.WriteInt64LittleEndian(pack.AsSpan(40), pack.Length);
        compressed.AsSpan(0, compressedLength).CopyTo(pack.AsSpan((int)tocOffset));
        return pack;
    }
}
