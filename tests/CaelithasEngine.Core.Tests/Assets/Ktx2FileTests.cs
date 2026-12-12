using System.Buffers.Binary;
using System.Globalization;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Core.Tests.Assets;

// Serial: holds an allocation test (docs/design/testing-and-ci.md).
[Collection(SerialTests.Name)]
public sealed class Ktx2FileTests
{
    // The fixtures libktx wrote (Assets/ktx2/README.md): every level, read on its own, holds the bytes the writer set.
    [Theory]
    [InlineData("bc7-16x16-zstd.ktx2", Ktx2Format.Bc7Unorm, 16, 16, 1, false, 1, 5, Ktx2Supercompression.Zstandard)]
    [InlineData("bc1-8x4-array2.ktx2", Ktx2Format.Bc1RgbaUnorm, 8, 4, 2, true, 1, 4, Ktx2Supercompression.None)]
    [InlineData("bc5-4x4-cube-zstd.ktx2", Ktx2Format.Bc5Unorm, 4, 4, 1, false, 6, 1, Ktx2Supercompression.Zstandard)]
    public void ReadLevels_FileFromLibktx_EachLevelDecodesAloneToWhatTheWriterStored(
        string file, Ktx2Format format, int width, int height, int layers, bool isArray, int faces, int levelCount, Ktx2Supercompression supercompression)
    {
        var bytes = Fixture(file);
        var levels = new Ktx2Level[Ktx2File.MaxLevels];

        Assert.True(Ktx2File.TryReadHeader(bytes, bytes.Length, out var header, levels, out var problem), problem);

        Assert.Equal(
            new Ktx2Header(format, width, height, layers, isArray, faces, levelCount, supercompression),
            header);
        for (var level = 0; level < levelCount; level++)
        {
            var stored = bytes.AsSpan((int)levels[level].Offset, (int)levels[level].Length);
            var decoded = new byte[levels[level].UncompressedLength];
            Assert.True(Ktx2File.TryDecodeLevel(header, levels[level], stored, decoded, out problem), problem);
            Assert.Equal(Expected(header, level), decoded);
        }
    }

    // A cooked file that breaks the spec, or that this reader does not take, is refused with a reason, never an
    // exception: content errors fall back in a running game. Each change is "byte offset=u32 value", little-endian.
    [Theory]
    [InlineData("bc1-8x4-array2.ktx2", "0=0", "identifier")]
    [InlineData("bc1-8x4-array2.ktx2", "12=37", "format")] // VK_FORMAT_R8G8B8A8_UNORM: not a BC format
    [InlineData("bc1-8x4-array2.ktx2", "16=4", "typeSize")]
    [InlineData("bc1-8x4-array2.ktx2", "20=0", "width")]
    [InlineData("bc1-8x4-array2.ktx2", "24=0", "height")]
    [InlineData("bc1-8x4-array2.ktx2", "20=65536", "width")]
    [InlineData("bc1-8x4-array2.ktx2", "28=2", "depth")]
    [InlineData("bc1-8x4-array2.ktx2", "32=4096", "layers")]
    [InlineData("bc1-8x4-array2.ktx2", "36=2", "faces")]
    [InlineData("bc1-8x4-array2.ktx2", "36=6", "faces")] // a cubemap must be square
    [InlineData("bc1-8x4-array2.ktx2", "40=0", "levels")] // BC formats can't generate mips at load
    [InlineData("bc1-8x4-array2.ktx2", "40=5", "levels")] // more than the 8 × 4 pyramid has
    [InlineData("bc1-8x4-array2.ktx2", "44=1", "supercompression")] // BasisLZ
    [InlineData("bc1-8x4-array2.ktx2", "44=3", "supercompression")] // ZLIB
    [InlineData("bc1-8x4-array2.ktx2", "48=8192", "descriptor")] // dfdByteOffset past the end
    [InlineData("bc1-8x4-array2.ktx2", "64=8192", "supercompression global data")] // sgdByteOffset
    [InlineData("bc1-8x4-array2.ktx2", "80=321", "level 0")] // misaligned for 8-byte BC1 blocks
    [InlineData("bc1-8x4-array2.ktx2", "80=336", "level 0")] // runs past the end
    [InlineData("bc1-8x4-array2.ktx2", "88=16", "level 0")] // too short for two layers of 2 × 1 blocks
    [InlineData("bc1-8x4-array2.ktx2", "96=16", "level 0")] // uncompressed length differs from the stored one
    [InlineData("bc1-8x4-array2.ktx2", "84=1", "level 0")] // offset beyond 4 GiB
    [InlineData("bc1-8x4-array2.ktx2", "80=16", "level 0")] // overlaps the header and level index
    [InlineData("bc7-16x16-zstd.ktx2", "96=1", "level 0")] // zstd: uncompressed length wrong for 16 × 16 BC7
    [InlineData("bc7-16x16-zstd.ktx2", "20=32768 24=32768 32=4 96=0 100=1", "level 0")] // 4 GiB: more than a buffer holds
    public void ReadHeader_DamagedField_RefusesNamingTheField(string file, string changes, string named)
    {
        var bytes = Fixture(file);
        foreach (var change in changes.Split(' '))
        {
            var (offset, value) = (int.Parse(change.Split('=')[0], CultureInfo.InvariantCulture), uint.Parse(change.Split('=')[1], CultureInfo.InvariantCulture));
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
        }

        Assert.False(Ktx2File.TryReadHeader(bytes, bytes.Length, out _, new Ktx2Level[Ktx2File.MaxLevels], out var problem));

        Assert.Contains(named, problem, StringComparison.Ordinal);
    }

    // The streaming path: a mip's stored bytes are read on their own (from a pack), then decoded into the buffer that
    // will be uploaded. Neither the header nor the decode allocates.
    [Fact]
    public void ReadHeaderAndDecodeLevel_AfterWarmUp_AllocateNothing()
    {
        var bytes = Fixture("bc7-16x16-zstd.ktx2");
        var levels = new Ktx2Level[Ktx2File.MaxLevels];
        var target = new byte[16 * 16];

        Allocations.AssertNone(() =>
        {
            Ktx2File.TryReadHeader(bytes, bytes.Length, out var header, levels, out _);
            var level = levels[0];
            Ktx2File.TryDecodeLevel(header, level, bytes.AsSpan((int)level.Offset, (int)level.Length), target, out _);
        });
    }

    // A zstd level whose frame is damaged or cut short is refused, not handed to the GPU.
    [Theory]
    [InlineData(false)] // the frame's magic number flipped
    [InlineData(true)] // the frame's last byte missing
    public void DecodeLevel_DamagedZstandardFrame_Refuses(bool truncate)
    {
        var bytes = Fixture("bc7-16x16-zstd.ktx2");
        var levels = new Ktx2Level[Ktx2File.MaxLevels];
        Assert.True(Ktx2File.TryReadHeader(bytes, bytes.Length, out var header, levels, out _));
        var stored = bytes.AsSpan((int)levels[0].Offset, (int)levels[0].Length).ToArray();
        if (truncate)
        {
            stored = stored[..^1];
        }
        else
        {
            stored[0] ^= 0xFF;
        }

        Assert.False(Ktx2File.TryDecodeLevel(header, levels[0] with { Length = stored.Length }, stored, new byte[levels[0].UncompressedLength], out var problem));

        Assert.Contains("level", problem, StringComparison.Ordinal);
    }

    internal static byte[] Fixture(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "ktx2", file));

    // What the fixture writer stored: images in layer, then face order, each byte from its position (README.md).
    private static byte[] Expected(Ktx2Header header, int level)
    {
        var blockBytes = header.Format is Ktx2Format.Bc1RgbaUnorm ? 8 : 16;
        var blocks = ((Math.Max(1, header.Width >> level) + 3) / 4) * ((Math.Max(1, header.Height >> level) + 3) / 4);
        var image = blocks * blockBytes;
        var expected = new byte[image * header.Layers * header.Faces];
        for (var layer = 0; layer < header.Layers; layer++)
        {
            for (var face = 0; face < header.Faces; face++)
            {
                for (var i = 0; i < image; i++)
                {
                    expected[((layer * header.Faces) + face) * image + i] = (byte)(level * 31 + layer * 7 + face * 3 + i);
                }
            }
        }

        return expected;
    }
}
