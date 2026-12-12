using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;

namespace CaelithasEngine.Core.Assets;

/// <summary>Writes a Pack (<c>.cpack</c>), the file <see cref="PackSource"/> reads: Assets in the order added, then the table of contents.</summary>
/// <remarks>
/// <c>Cook</c> uses it. The output depends only on the entries, their order and the alignment, so the same input gives
/// the same bytes. Add entries in the order they are read, such as by Asset name, so reads move forward through the
/// file. A Pack is valid only after <see cref="Finish"/>: until then its header is zeros and no reader opens it. Write
/// to a temporary file and rename it over the old Pack, never over a Pack in use (<see cref="PackSource"/>).
/// </remarks>
/// <example>
/// <code>
/// using var file = File.Create("kingdoms.cpack.tmp");
/// var writer = new PackWriter(file);
/// writer.Add(AssetName.Parse("textures/bark.ktx2"), cookedTexture);
/// writer.Finish();
/// </code>
/// </example>
public sealed class PackWriter
{
    private readonly Stream _destination;
    private readonly int _alignment;
    private readonly Dictionary<string, PackEntry> _entries = new(StringComparer.Ordinal);
    private long _position = PackFormat.HeaderLength;
    private long _namesLength;
    private bool _finished;

    /// <summary>Starts a Pack at the start of <paramref name="destination"/>.</summary>
    /// <param name="destination">A writable, seekable stream at position 0, since entry offsets count from the start of the file; the writer leaves it open.</param>
    /// <param name="alignment">Where entries may start: a power of two from 16 to 65536 bytes. 4096 suits unbuffered reads.</param>
    /// <exception cref="ArgumentException">The stream can't write or seek, or is not at position 0.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The alignment is not a power of two from 16 to 65536.</exception>
    public PackWriter(Stream destination, int alignment = PackFormat.MinAlignment)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite || !destination.CanSeek || destination.Position != 0)
        {
            throw new ArgumentException("A Pack is written to a stream that can write and seek, at position 0, such as a new FileStream.", nameof(destination));
        }

        if (!BitOperations.IsPow2(alignment) || alignment is < PackFormat.MinAlignment or > PackFormat.MaxAlignment)
        {
            throw new ArgumentOutOfRangeException(nameof(alignment), alignment, $"Use a power of two from {PackFormat.MinAlignment} to {PackFormat.MaxAlignment}.");
        }

        _destination = destination;
        _alignment = alignment;
        Span<byte> header = stackalloc byte[PackFormat.HeaderLength];
        header.Clear();
        destination.Write(header);
    }

    /// <summary>Adds an Asset's bytes, stored or compressed.</summary>
    /// <param name="name">Its name; each name once.</param>
    /// <param name="content">Its bytes.</param>
    /// <param name="compression">Store textures, whose KTX2 levels are compressed already and stream one at a time.</param>
    /// <exception cref="ArgumentException">The name was added already.</exception>
    /// <exception cref="InvalidOperationException">The Pack is finished, or holds as many entries or name bytes as a Pack may.</exception>
    public void Add(AssetName name, ReadOnlySpan<byte> content, PackCompression compression = PackCompression.Stored)
    {
        ArgumentException.ThrowIfNullOrEmpty(name.Value, nameof(name));
        if (_finished)
        {
            throw new InvalidOperationException("The Pack is finished. Start a new PackWriter to write another.");
        }

        if (_entries.Count == PackFormat.MaxEntries || _namesLength + name.Value.Length > PackFormat.MaxNamesLength)
        {
            throw new InvalidOperationException($"A Pack holds at most {PackFormat.MaxEntries} entries and {PackFormat.MaxNamesLength} bytes of names. Split the Assets over more Packs.");
        }

        if (_entries.ContainsKey(name.Value))
        {
            throw new ArgumentException($"'{name}' is in the Pack already; each Asset name appears once.", nameof(name));
        }

        Pad(_alignment);
        var hash = BinaryPrimitives.ReadUInt128LittleEndian(SHA256.HashData(content));
        long stored;
        if (compression == PackCompression.Zstandard)
        {
            var frame = Compress(content);
            _destination.Write(frame);
            stored = frame.Length;
        }
        else
        {
            _destination.Write(content);
            stored = content.Length;
        }

        _entries.Add(name.Value, new PackEntry(_position, stored, content.Length, compression, hash));
        _namesLength += name.Value.Length;
        _position += stored;
    }

    /// <summary>Writes the table of contents and the header, after which the Pack is valid.</summary>
    /// <exception cref="InvalidOperationException">The Pack is finished already.</exception>
    public void Finish()
    {
        if (_finished)
        {
            throw new InvalidOperationException("The Pack is finished already.");
        }

        _finished = true;
        var names = _entries.Keys.Order(StringComparer.Ordinal).ToArray();
        var namesLength = names.Sum(name => name.Length);
        var toc = new byte[(names.Length * PackFormat.RecordLength) + namesLength];
        var nameOffset = 0;
        for (var i = 0; i < names.Length; i++)
        {
            PackFormat.WriteRecord(toc.AsSpan(i * PackFormat.RecordLength, PackFormat.RecordLength), _entries[names[i]], nameOffset, names[i].Length);
            for (var c = 0; c < names[i].Length; c++)
            {
                toc[(names.Length * PackFormat.RecordLength) + nameOffset + c] = (byte)names[i][c];
            }

            nameOffset += names[i].Length;
        }

        var storedToc = Compress(toc);
        var layout = new PackLayout(_alignment, names.Length, namesLength, _position, storedToc.Length);
        _destination.Write(storedToc);
        _position += storedToc.Length;
        Span<byte> header = stackalloc byte[PackFormat.HeaderLength];
        PackFormat.WriteHeader(header, layout, _position);
        _destination.Position = 0;
        _destination.Write(header);
        _destination.Position = _position;
        _destination.Flush();
    }

    private static byte[] Compress(ReadOnlySpan<byte> content)
    {
        var frame = new byte[ZstandardEncoder.GetMaxCompressedLength(content.Length)];
        if (!ZstandardEncoder.TryCompress(content, frame, out var written, PackFormat.CompressionLevel, 0))
        {
            throw new InvalidOperationException("Zstandard could not compress the bytes into its own maximum compressed length.");
        }

        return frame[..written];
    }

    private void Pad(int alignment)
    {
        var padding = (int)((alignment - (_position % alignment)) % alignment);
        if (padding > 0)
        {
            Span<byte> zeros = stackalloc byte[Math.Min(padding, 4096)];
            zeros.Clear();
            for (var left = padding; left > 0; left -= zeros.Length)
            {
                _destination.Write(zeros[..Math.Min(left, zeros.Length)]);
            }

            _position += padding;
        }
    }
}
