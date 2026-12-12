using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Numerics;

namespace CaelithasEngine.Core.Assets;

/// <summary>The block-compressed formats a cooked KTX2 texture may hold, numbered as Vulkan's <c>VkFormat</c>.</summary>
public enum Ktx2Format
{
    /// <summary><c>VK_FORMAT_BC1_RGB_UNORM_BLOCK</c>: 8-byte blocks.</summary>
    Bc1RgbUnorm = 131,

    /// <summary><c>VK_FORMAT_BC1_RGB_SRGB_BLOCK</c>: 8-byte blocks.</summary>
    Bc1RgbSrgb = 132,

    /// <summary><c>VK_FORMAT_BC1_RGBA_UNORM_BLOCK</c>: 8-byte blocks.</summary>
    Bc1RgbaUnorm = 133,

    /// <summary><c>VK_FORMAT_BC1_RGBA_SRGB_BLOCK</c>: 8-byte blocks.</summary>
    Bc1RgbaSrgb = 134,

    /// <summary><c>VK_FORMAT_BC2_UNORM_BLOCK</c>.</summary>
    Bc2Unorm = 135,

    /// <summary><c>VK_FORMAT_BC2_SRGB_BLOCK</c>.</summary>
    Bc2Srgb = 136,

    /// <summary><c>VK_FORMAT_BC3_UNORM_BLOCK</c>.</summary>
    Bc3Unorm = 137,

    /// <summary><c>VK_FORMAT_BC3_SRGB_BLOCK</c>.</summary>
    Bc3Srgb = 138,

    /// <summary><c>VK_FORMAT_BC4_UNORM_BLOCK</c>: 8-byte blocks.</summary>
    Bc4Unorm = 139,

    /// <summary><c>VK_FORMAT_BC4_SNORM_BLOCK</c>: 8-byte blocks.</summary>
    Bc4Snorm = 140,

    /// <summary><c>VK_FORMAT_BC5_UNORM_BLOCK</c>, for normal maps.</summary>
    Bc5Unorm = 141,

    /// <summary><c>VK_FORMAT_BC5_SNORM_BLOCK</c>.</summary>
    Bc5Snorm = 142,

    /// <summary><c>VK_FORMAT_BC6H_UFLOAT_BLOCK</c>, for HDR colour.</summary>
    Bc6HUfloat = 143,

    /// <summary><c>VK_FORMAT_BC6H_SFLOAT_BLOCK</c>.</summary>
    Bc6HSfloat = 144,

    /// <summary><c>VK_FORMAT_BC7_UNORM_BLOCK</c>.</summary>
    Bc7Unorm = 145,

    /// <summary><c>VK_FORMAT_BC7_SRGB_BLOCK</c>, for colour.</summary>
    Bc7Srgb = 146,
}

/// <summary>How a KTX2 file compresses each level on top of its block format.</summary>
public enum Ktx2Supercompression
{
    /// <summary>Levels are stored as they upload.</summary>
    None = 0,

    /// <summary>Each level is its own Zstandard frame, so it decodes alone.</summary>
    Zstandard = 2,
}

/// <summary>Where one level (mip) of a KTX2 file lies, from the start of the file.</summary>
/// <param name="Offset">The first stored byte.</param>
/// <param name="Length">The stored bytes.</param>
/// <param name="UncompressedLength">The bytes after supercompression is undone: what uploads.</param>
public readonly record struct Ktx2Level(long Offset, long Length, long UncompressedLength);

/// <summary>What a KTX2 file holds: format, size, layers, faces and levels.</summary>
/// <param name="Format">The block format.</param>
/// <param name="Width">Texels across level 0.</param>
/// <param name="Height">Texels down level 0.</param>
/// <param name="Layers">Array layers, 1 for a plain texture.</param>
/// <param name="IsArray">Whether the file is an array texture, even of one layer.</param>
/// <param name="Faces">1, or 6 for a cubemap.</param>
/// <param name="Levels">Levels stored, from 1 to the full mip chain.</param>
/// <param name="Supercompression">How each level is compressed in the file.</param>
public readonly record struct Ktx2Header(
    Ktx2Format Format,
    int Width,
    int Height,
    int Layers,
    bool IsArray,
    int Faces,
    int Levels,
    Ktx2Supercompression Supercompression)
{
    /// <summary>Bytes per 4 × 4 block: 8 for BC1 and BC4, 16 for the others.</summary>
    public int BlockBytes => Format is >= Ktx2Format.Bc1RgbUnorm and <= Ktx2Format.Bc1RgbaSrgb or Ktx2Format.Bc4Unorm or Ktx2Format.Bc4Snorm ? 8 : 16;

    /// <summary>The bytes <paramref name="level"/> uploads: every layer and face of it.</summary>
    public long LevelLength(int level)
    {
        var width = Math.Max(1L, (long)Width >> level);
        var height = Math.Max(1L, (long)Height >> level);
        return ((width + 3) / 4) * ((height + 3) / 4) * BlockBytes * Layers * Faces;
    }
}

/// <summary>Reads cooked KTX2 textures: the header, the level index, and one level at a time for streaming.</summary>
/// <remarks>
/// <para>
/// Takes what <c>Cook</c> writes: BC1 to BC7, 2D, array or cubemap, every level stored, with no supercompression or
/// Zstandard (KTX 2.0 spec, section 3). Levels are stored smallest first and each decodes alone, so the tail mips stream
/// first. The data format descriptor is checked to lie inside the file but not parsed: <c>vkFormat</c> says the format.
/// Key/value data is skipped.
/// </para>
/// <para>
/// Streaming: read the first <see cref="MaxIndexLength"/> bytes (or the whole file if shorter), call
/// <see cref="TryReadHeader"/>, keep the header and levels, then read each level's stored bytes and call
/// <see cref="TryDecodeLevel"/> into the upload buffer. Neither allocates. A damaged or unsupported file gives a reason
/// instead of an exception, because a content error falls back in a running game.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// Span&lt;Ktx2Level&gt; levels = stackalloc Ktx2Level[Ktx2File.MaxLevels];
/// if (!Ktx2File.TryReadHeader(start, fileLength, out var header, levels, out var problem))
/// {
///     logger.LogWarning("{Name}: {Problem}", name, problem);
/// }
/// </code>
/// </example>
public static class Ktx2File
{
    /// <summary>Texels across or down the largest texture read: 32768, the most a desktop GPU takes.</summary>
    public const int MaxDimension = 32768;

    /// <summary>The longest level chain: 16, for <see cref="MaxDimension"/>.</summary>
    public const int MaxLevels = 16;

    /// <summary>The most array layers read: 2048, what Vulkan guarantees.</summary>
    public const int MaxLayers = 2048;

    /// <summary>The bytes before the level index: identifier, header and index.</summary>
    public const int HeaderLength = 80;

    /// <summary>Bytes per level in the level index.</summary>
    public const int LevelIndexEntryLength = 24;

    /// <summary>The most bytes <see cref="TryReadHeader"/> needs: the header and a full level index.</summary>
    public const int MaxIndexLength = HeaderLength + (MaxLevels * LevelIndexEntryLength);

    private static ReadOnlySpan<byte> Identifier => [0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Reads and checks the header and level index from the start of a file.</summary>
    /// <param name="start">The file's first bytes: at least the header and level index, up to <see cref="MaxIndexLength"/>.</param>
    /// <param name="fileLength">The whole file's length, to check that every level lies inside it.</param>
    /// <param name="header">The header, when the file is valid.</param>
    /// <param name="levels">Gets one entry per level, level 0 (the largest) first. At least <see cref="MaxLevels"/> long.</param>
    /// <param name="problem">Why the file was refused, naming the field.</param>
    /// <returns>False when the file is damaged or not a texture this reader takes.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="levels"/> is shorter than <see cref="MaxLevels"/>.</exception>
    public static bool TryReadHeader(
        ReadOnlySpan<byte> start,
        long fileLength,
        out Ktx2Header header,
        Span<Ktx2Level> levels,
        [NotNullWhen(false)] out string? problem)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(levels.Length, MaxLevels);
        header = default;
        if (start.Length < HeaderLength || fileLength < start.Length || !start[..Identifier.Length].SequenceEqual(Identifier))
        {
            problem = "The file does not start with the KTX 2.0 identifier and header: it is not a KTX2 file, or is cut short.";
            return false;
        }

        var format = U32(start, 12);
        var width = U32(start, 20);
        var height = U32(start, 24);
        var layerCount = U32(start, 32);
        var faces = U32(start, 36);
        var levelCount = U32(start, 40);
        var scheme = U32(start, 44);
        problem = format is < (uint)Ktx2Format.Bc1RgbUnorm or > (uint)Ktx2Format.Bc7Srgb
            ? $"The format (vkFormat {format}) is not BC1 to BC7. Cook textures to a BC format."
            : U32(start, 16) != 1 ? $"The typeSize is {U32(start, 16)}; a block-compressed format needs 1."
            : width is 0 or > MaxDimension ? $"The width is {width} texels; it must be 1 to {MaxDimension}."
            : height is 0 or > MaxDimension ? $"The height is {height} texels; it must be 1 to {MaxDimension}."
            : U32(start, 28) != 0 ? $"The pixelDepth is {U32(start, 28)}: 3D textures are not supported, so the depth must be 0."
            : layerCount > MaxLayers ? $"The file has {layerCount} layers; at most {MaxLayers} are supported."
            : faces is not (1 or 6) || (faces == 6 && width != height) ? $"The file has {faces} faces at {width} × {height}; use 1, or 6 for a square cubemap."
            : levelCount == 0 || levelCount > FullChain(width, height) ? $"The file has {levelCount} levels; a {width} × {height} texture has 1 to {FullChain(width, height)}, and BC levels can't be generated at load."
            : scheme is not (0 or 2) ? $"The supercompression scheme is {scheme}; cooked textures use none (0) or Zstandard (2)."
            : null;
        if (problem is not null)
        {
            return false;
        }

        var indexEnd = HeaderLength + ((int)levelCount * LevelIndexEntryLength);
        if (start.Length < indexEnd)
        {
            problem = $"The level index needs {indexEnd} bytes, but only {start.Length} were given: the file is cut short.";
            return false;
        }

        if (!TryCheckRange(U32(start, 48), U32(start, 52), indexEnd, fileLength, required: true))
        {
            problem = "The data format descriptor lies outside the file or is missing.";
            return false;
        }

        if (!TryCheckRange(U32(start, 56), U32(start, 60), indexEnd, fileLength, required: false))
        {
            problem = "The key/value data lies outside the file.";
            return false;
        }

        if (U64(start, 64) != 0 || U64(start, 72) != 0)
        {
            problem = "The file has supercompression global data, which only BasisLZ uses.";
            return false;
        }

        header = new Ktx2Header(
            (Ktx2Format)format, (int)width, (int)height, (int)Math.Max(1, layerCount), layerCount > 0, (int)faces, (int)levelCount, (Ktx2Supercompression)scheme);
        for (var i = 0; i < header.Levels; i++)
        {
            var entry = start.Slice(HeaderLength + (i * LevelIndexEntryLength));
            var offset = U64(entry, 0);
            var length = U64(entry, 8);
            var uncompressed = U64(entry, 16);
            var expected = (ulong)header.LevelLength(i);
            var fits = offset >= (ulong)indexEnd && offset <= (ulong)fileLength && length <= (ulong)fileLength - offset;
            problem = !fits ? $"The level {i} data lies outside the file or over its header."
                : expected > (ulong)Array.MaxLength ? $"The level {i} is {expected} bytes uncompressed, more than one buffer can hold."
                : uncompressed != expected ? $"The level {i} uncompressed length is {uncompressed} bytes; {header.Format} at that size needs {expected}."
                : header.Supercompression == Ktx2Supercompression.None && length != expected ? $"The level {i} length is {length} bytes; {header.Format} at that size needs {expected}."
                : header.Supercompression == Ktx2Supercompression.None && offset % (ulong)header.BlockBytes != 0 ? $"The level {i} data starts at {offset}, not on a {header.BlockBytes}-byte block boundary."
                : header.Supercompression == Ktx2Supercompression.Zstandard && length == 0 ? $"The level {i} has no Zstandard frame."
                : null;
            if (problem is not null)
            {
                header = default;
                return false;
            }

            levels[i] = new Ktx2Level((long)offset, (long)length, (long)uncompressed);
        }

        return true;
    }

    /// <summary>Turns one level's stored bytes into the bytes that upload, undoing any supercompression.</summary>
    /// <param name="header">The file's header.</param>
    /// <param name="level">The level, from <see cref="TryReadHeader"/>.</param>
    /// <param name="stored">The level's stored bytes: <see cref="Ktx2Level.Length"/> of them from <see cref="Ktx2Level.Offset"/>.</param>
    /// <param name="destination">The upload buffer: at least <see cref="Ktx2Level.UncompressedLength"/> long.</param>
    /// <param name="problem">Why the level was refused.</param>
    /// <returns>False when a Zstandard frame is damaged or decodes to the wrong length.</returns>
    /// <exception cref="ArgumentException"><paramref name="stored"/> or <paramref name="destination"/> has the wrong length.</exception>
    public static bool TryDecodeLevel(
        in Ktx2Header header,
        in Ktx2Level level,
        ReadOnlySpan<byte> stored,
        Span<byte> destination,
        [NotNullWhen(false)] out string? problem)
    {
        if (stored.Length != level.Length)
        {
            throw new ArgumentException($"The stored bytes are {stored.Length} long, but the level is {level.Length}. Read exactly the level's stored bytes.", nameof(stored));
        }

        if (destination.Length < level.UncompressedLength)
        {
            throw new ArgumentException($"The destination holds {destination.Length} bytes, but the level needs {level.UncompressedLength}.", nameof(destination));
        }

        var target = destination[..(int)level.UncompressedLength];
        if (header.Supercompression == Ktx2Supercompression.None)
        {
            stored.CopyTo(target);
            problem = null;
            return true;
        }

        if (!ZstandardDecoder.TryDecompress(stored, target, out var written) || written != target.Length)
        {
            problem = $"A level's Zstandard frame is damaged or decodes to other than its {target.Length} bytes.";
            return false;
        }

        problem = null;
        return true;
    }

    // Levels in a full mip chain down to 1 × 1.
    private static uint FullChain(uint width, uint height) => (uint)BitOperations.Log2(Math.Max(width, height)) + 1;

    // A data block of the file: past the header and level index and inside the file. An absent optional block is 0, 0.
    private static bool TryCheckRange(uint offset, uint length, int indexEnd, long fileLength, bool required) =>
        length == 0 ? !required && offset == 0 : offset >= indexEnd && offset + (long)length <= fileLength;

    private static uint U32(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);

    private static ulong U64(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt64LittleEndian(bytes[offset..]);
}
