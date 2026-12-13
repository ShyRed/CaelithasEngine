using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;
using CaelithasEngine.Core.Analysis;
using Microsoft.Win32.SafeHandles;

namespace CaelithasEngine.Core.Assets;

/// <summary>An <see cref="IAssetSource"/> over a shipped Pack (<c>.cpack</c>): one file of cooked Assets.</summary>
/// <remarks>
/// <para>
/// Opening reads and checks the whole table of contents and maps the file read-only; that is the only allocation.
/// <see cref="TryFind"/> and <see cref="Read"/> then allocate nothing, so a Streaming thread reads one KTX2 mip of a
/// stored entry straight into its upload buffer. <see cref="TryRead"/> reads a whole Asset, undoing Zstandard.
/// Entries start on the Pack's alignment (16 bytes or more), so a KTX2 level keeps the alignment its file gives it.
/// Entries may overlap, so a writer could share identical bytes; every entry lies inside the entry data, so reads stay
/// inside the file. The layout and why Packs are not zip files: ADR 0024.
/// </para>
/// <para>
/// Threads: every member is safe from any thread. <see cref="Dispose"/> waits for no read, but a read that starts
/// after it throws <see cref="ObjectDisposedException"/> instead of touching unmapped memory. Replace a Pack by writing a
/// new file and renaming it over the old one, never by rewriting it in place: Linux ends a process that touches a
/// mapped page of a file cut short, and Windows refuses to change a mapped file.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// game.Assets.AddSource(new PackSource(Path.Combine(AppContext.BaseDirectory, "packs", "kingdoms.cpack")));
/// </code>
/// </example>
public sealed class PackSource : IAssetSource, IDisposable
{
    private readonly string _path;
    private readonly AssetName[] _names;
    private readonly PackEntry[] _entries;
    private readonly long _dataEnd;
    private readonly MemoryMappedFile _map;
    private readonly MemoryMappedViewAccessor _view;
    private readonly SafeMemoryMappedViewHandle _mapped;
    private readonly ulong _viewOffset;

    /// <summary>Opens the Pack at <paramref name="path"/>, checks its table of contents and maps it read-only.</summary>
    /// <exception cref="InvalidDataException">The file is not a Pack, is damaged, or has another format version; the message says which.</exception>
    /// <exception cref="IOException">The file can't be opened.</exception>
    public PackSource(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        _path = Path.GetFullPath(path);
        var file = File.OpenHandle(_path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
        try
        {
            var length = RandomAccess.GetLength(file);
            Span<byte> header = stackalloc byte[PackFormat.HeaderLength];
            header.Clear();
            RandomAccess.Read(file, header, fileOffset: 0);
            if (!PackFormat.TryReadHeader(header, length, out var layout, out var problem))
            {
                throw Damaged(problem);
            }

            var storedToc = new byte[layout.TocStoredLength];
            if (RandomAccess.Read(file, storedToc, layout.TocOffset) != storedToc.Length)
            {
                throw Damaged("is cut short inside its table of contents.");
            }

            if (!PackFormat.TryReadIndex(layout, storedToc, out var names, out var entries, out problem))
            {
                throw Damaged(problem);
            }

            _names = names;
            _entries = entries;
            _dataEnd = layout.TocOffset;
            _map = MemoryMappedFile.CreateFromFile(file, mapName: null, capacity: 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: false);
            _view = _map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        }
        catch
        {
            _map?.Dispose();
            file.Dispose();
            throw;
        }

        _mapped = _view.SafeMemoryMappedViewHandle;
        _viewOffset = (ulong)_view.PointerOffset;
    }

    /// <inheritdoc/>
    public string Description => _path;

    /// <summary>How many Assets the Pack holds.</summary>
    public int Count => _entries.Length;

    /// <summary>Finds an Asset's entry, to read it in ranges with <see cref="Read"/>. Allocates nothing.</summary>
    [HotPath]
    public bool TryFind(AssetName name, out PackEntry entry)
    {
        var low = 0;
        var high = _names.Length - 1;
        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            var order = string.CompareOrdinal(_names[middle].Value, name.Value);
            if (order == 0)
            {
                entry = _entries[middle];
                return true;
            }

            if (order < 0)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        entry = default;
        return false;
    }

    /// <summary>Copies stored bytes of an entry, from <paramref name="offset"/> into all of <paramref name="destination"/>. Allocates nothing.</summary>
    /// <param name="entry">An entry from this Pack's <see cref="TryFind"/>.</param>
    /// <param name="offset">From the entry's first stored byte, such as a KTX2 level's offset.</param>
    /// <param name="destination">Gets the bytes; its length says how many.</param>
    /// <exception cref="ArgumentOutOfRangeException">The range lies outside the entry, or the entry outside this Pack.</exception>
    /// <exception cref="ObjectDisposedException">The Pack is disposed.</exception>
    [HotPath]
    public void Read(in PackEntry entry, long offset, Span<byte> destination)
    {
        if (entry.Offset < PackFormat.HeaderLength || entry.StoredLength < 0 || entry.Offset > _dataEnd - entry.StoredLength)
        {
            ThrowNotInPack(entry);
        }

        if (offset < 0 || offset > entry.StoredLength - destination.Length)
        {
            ThrowOutsideEntry(entry, offset, destination.Length);
        }

        _mapped.ReadSpan(_viewOffset + (ulong)(entry.Offset + offset), destination);
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidDataException">A Zstandard entry is damaged.</exception>
    public bool TryRead(AssetName name, [NotNullWhen(true)] out byte[]? bytes)
    {
        bytes = null;
        if (!TryFind(name, out var entry))
        {
            return false;
        }

        if (entry.Compression == PackCompression.Stored)
        {
            bytes = new byte[entry.Length];
            Read(entry, 0, bytes);
            return true;
        }

        var stored = ArrayPool<byte>.Shared.Rent((int)entry.StoredLength);
        try
        {
            var frame = Frame(entry, name, stored);
            bytes = new byte[entry.Length];
            Decompress(entry, name, frame, bytes);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(stored);
        }

        return true;
    }

    // Decodes a whole Zstandard entry into destination, entry.Length bytes long.
    internal void DecodeInto(in PackEntry entry, AssetName name, Span<byte> destination)
    {
        var stored = ArrayPool<byte>.Shared.Rent((int)entry.StoredLength);
        try
        {
            Decompress(entry, name, Frame(entry, name, stored), destination);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(stored);
        }
    }

    // Decodes a Zstandard entry and copies destination.Length bytes from offset. The frame is checked before the whole
    // entry is rented, as for whole reads, so a damaged length can't make a partial read allocate gigabytes either.
    internal void DecodeRange(in PackEntry entry, AssetName name, long offset, Span<byte> destination)
    {
        var stored = ArrayPool<byte>.Shared.Rent((int)entry.StoredLength);
        try
        {
            var frame = Frame(entry, name, stored);
            var whole = ArrayPool<byte>.Shared.Rent((int)entry.Length);
            try
            {
                Decompress(entry, name, frame, whole.AsSpan(0, (int)entry.Length));
                whole.AsSpan((int)offset, destination.Length).CopyTo(destination);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(whole);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(stored);
        }
    }

    // Reads a Zstandard entry's frame into stored. The frame's header bounds what it can decode to, so a damaged length
    // can't make a reader allocate gigabytes: checked before anything the size of the entry is allocated.
    private ReadOnlySpan<byte> Frame(in PackEntry entry, AssetName name, byte[] stored)
    {
        var frame = stored.AsSpan(0, (int)entry.StoredLength);
        Read(entry, 0, frame);
        if (!ZstandardDecoder.TryGetMaxDecompressedLength(frame, out var most) || most < entry.Length)
        {
            throw Damaged($"has a Zstandard entry '{name}' whose frame can't hold the {entry.Length} bytes its table of contents records. Cook the Pack again.");
        }

        return frame;
    }

    private void Decompress(in PackEntry entry, AssetName name, ReadOnlySpan<byte> frame, Span<byte> destination)
    {
        if (!ZstandardDecoder.TryDecompress(frame, destination, out var written) || written != entry.Length)
        {
            throw Damaged($"has a damaged Zstandard entry '{name}': it does not decode to its {entry.Length} bytes. Cook the Pack again.");
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Keeps nothing of the Asset in memory. A stored entry reads a range from the mapped file and allocates nothing; a
    /// Zstandard entry decodes its frame from the mapped file at each read (straight into a whole-Asset destination),
    /// and throws <see cref="InvalidDataException"/> then if the frame is damaged.
    /// </remarks>
    public bool TryOpen(AssetName name, [NotNullWhen(true)] out AssetReader? reader)
    {
        reader = null;
        if (!TryFind(name, out var entry))
        {
            return false;
        }

        reader = entry.Compression == PackCompression.Stored ? new PackAssetReader(this, entry) : new ZstandardPackAssetReader(this, entry, name);
        return true;
    }

    /// <inheritdoc/>
    /// <remarks>In ordinal name order.</remarks>
    public IEnumerable<AssetName> List() => _names;

    /// <summary>Unmaps the Pack and closes the file. Reads that start afterwards throw.</summary>
    public void Dispose()
    {
        _view.Dispose();
        _map.Dispose();
    }

    private InvalidDataException Damaged(string problem) => new($"The Pack '{_path}' {problem}");

    [DoesNotReturn]
    private void ThrowNotInPack(in PackEntry entry) =>
        throw new ArgumentOutOfRangeException(nameof(entry), entry, $"The entry is not in the Pack '{_path}'. Use an entry that this Pack's TryFind gave.");

    [DoesNotReturn]
    private static void ThrowOutsideEntry(in PackEntry entry, long offset, int length) =>
        throw new ArgumentOutOfRangeException(nameof(offset), offset, $"Reading {length} bytes from {offset} runs outside the entry's {entry.StoredLength} stored bytes.");
}
