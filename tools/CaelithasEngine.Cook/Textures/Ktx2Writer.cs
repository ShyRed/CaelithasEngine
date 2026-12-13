using System.Buffers.Binary;
using System.IO.Compression;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Cook.Textures;

/// <summary>Writes the KTX2 files Cook ships: one 2D BC texture, every level its own Zstandard frame, smallest level first.</summary>
/// <remarks>
/// KTX 2.0 spec: the header, the level index (level 0 first), a Basic Data Format Descriptor as libktx writes it for
/// the format, a <c>KTXwriter</c> key, then the levels from the smallest, so a streamer reads the tail mips first.
/// Supercompressed levels need no alignment. <see cref="Ktx2File"/> reads the result.
/// </remarks>
internal static class Ktx2Writer
{
    private const string Writer = "CaelithasEngine.Cook";

    // As Packs compress their entries: level 19, slow to write and as fast to read as any level.
    private const int ZstandardLevel = 19;

    /// <summary>Writes a texture from its levels' block bytes, level 0 first.</summary>
    public static byte[] Write(Ktx2Format format, int width, int height, IReadOnlyList<byte[]> levels)
    {
        var frames = new byte[levels.Count][];
        for (var i = 0; i < levels.Count; i++)
        {
            var frame = new byte[ZstandardEncoder.GetMaxCompressedLength(levels[i].Length)];
            if (!ZstandardEncoder.TryCompress(levels[i], frame, out var written, ZstandardLevel, 0))
            {
                throw new InvalidOperationException("Zstandard could not compress a level into its own maximum compressed length.");
            }

            frames[i] = frame[..written];
        }

        var dfd = DataFormatDescriptor(format);
        var kvd = KeyValueData();
        var dfdOffset = Ktx2File.HeaderLength + (levels.Count * Ktx2File.LevelIndexEntryLength);
        var kvdOffset = dfdOffset + dfd.Length;
        var dataStart = kvdOffset + kvd.Length;
        var file = new byte[dataStart + frames.Sum(f => f.Length)];
        var span = file.AsSpan();
        ReadOnlySpan<byte> identifier = [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];
        identifier.CopyTo(span);
        U32(span, 12, (uint)format);
        U32(span, 16, 1); // typeSize: 1 for block-compressed formats
        U32(span, 20, (uint)width);
        U32(span, 24, (uint)height);
        U32(span, 28, 0); // pixelDepth
        U32(span, 32, 0); // layerCount: not an array
        U32(span, 36, 1); // faceCount
        U32(span, 40, (uint)levels.Count);
        U32(span, 44, (uint)Ktx2Supercompression.Zstandard);
        U32(span, 48, (uint)dfdOffset);
        U32(span, 52, (uint)dfd.Length);
        U32(span, 56, (uint)kvdOffset);
        U32(span, 60, (uint)kvd.Length);
        dfd.CopyTo(span[dfdOffset..]);
        kvd.CopyTo(span[kvdOffset..]);

        var offset = dataStart;
        for (var i = levels.Count - 1; i >= 0; i--)
        {
            var entry = span[(Ktx2File.HeaderLength + (i * Ktx2File.LevelIndexEntryLength))..];
            BinaryPrimitives.WriteUInt64LittleEndian(entry, (ulong)offset);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[8..], (ulong)frames[i].Length);
            BinaryPrimitives.WriteUInt64LittleEndian(entry[16..], (ulong)levels[i].Length);
            frames[i].CopyTo(span[offset..]);
            offset += frames[i].Length;
        }

        return file;
    }

    // Khronos Data Format 1.3, section 5: one basic descriptor block, with the model, transfer and samples libktx's
    // createdfd.c gives each format (BT.709 primaries, straight alpha, 4 × 4 blocks).
    private static byte[] DataFormatDescriptor(Ktx2Format format)
    {
        var (model, samples) = format switch
        {
            Ktx2Format.Bc7Unorm or Ktx2Format.Bc7Srgb => (134u, new[] { Sample(0, 128, 0, 0, uint.MaxValue) }),
            Ktx2Format.Bc5Unorm => (132u, new[] { Sample(0, 64, 0, 0, uint.MaxValue), Sample(64, 64, 1, 0, uint.MaxValue) }),
            Ktx2Format.Bc6HUfloat => (133u, new[] { Sample(0, 128, 0x80, 0, BitConverter.SingleToUInt32Bits(1f)) }),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Cook writes BC5, BC6H unsigned and BC7 only."),
        };
        var transfer = format == Ktx2Format.Bc7Srgb ? 2u : 1u;
        var blockSize = 24 + (16 * samples.Length);
        var bytes = new byte[4 + blockSize];
        var span = bytes.AsSpan();
        U32(span, 0, (uint)bytes.Length);
        U32(span, 4, 0); // Khronos vendor, basic descriptor type
        U32(span, 8, 2u | ((uint)blockSize << 16)); // version 1.3
        U32(span, 12, model | (1u << 8) | (transfer << 16)); // flags 0: straight alpha
        U32(span, 16, 3u | (3u << 8)); // 4 × 4 × 1 × 1 texel blocks
        U32(span, 20, 16); // bytesPlane0
        U32(span, 24, 0);
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i].CopyTo(span[(28 + (16 * i))..]);
        }

        return bytes;
    }

    private static byte[] Sample(int bitOffset, int bitLength, uint channel, uint lower, uint upper)
    {
        var sample = new byte[16];
        U32(sample, 0, (uint)bitOffset | ((uint)(bitLength - 1) << 16) | (channel << 24));
        U32(sample, 4, 0); // sample positions
        U32(sample, 8, lower);
        U32(sample, 12, upper);
        return sample;
    }

    private static byte[] KeyValueData()
    {
        var pair = System.Text.Encoding.UTF8.GetBytes($"KTXwriter\0{Writer}\0");
        var bytes = new byte[(4 + pair.Length + 3) & ~3];
        U32(bytes, 0, (uint)pair.Length);
        pair.CopyTo(bytes, 4);
        return bytes;
    }

    private static void U32(Span<byte> bytes, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes[offset..], value);
}
