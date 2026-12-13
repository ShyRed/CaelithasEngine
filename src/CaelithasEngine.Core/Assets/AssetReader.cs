using System.Buffers;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Core.Assets;

/// <summary>An Asset open in its source, read a range at a time: a texture's tail mips at load, its other mips when streamed.</summary>
/// <remarks>
/// <para>
/// <see cref="IAssetSource.TryOpen"/> gives one. A stored entry of a <see cref="PackSource"/> reads straight from the
/// mapped Pack and allocates nothing; a Zstandard entry decodes from the mapped Pack at each read; other sources read
/// the whole Asset into memory when it opens. A reader stays valid
/// while its source is open, so a loader may keep it in the Asset it returns and read more of it later.
/// </para>
/// <para>Threads: <see cref="Read"/> is safe from any thread, as Streaming threads call it.</para>
/// </remarks>
/// <example>
/// <code>
/// Span&lt;byte&gt; index = stackalloc byte[(int)Math.Min(reader.Length, Ktx2File.MaxIndexLength)];
/// reader.Read(0, index);
/// </code>
/// </example>
public abstract class AssetReader
{
    /// <summary>The Asset's length in bytes, as it reads.</summary>
    public abstract long Length { get; }

    /// <summary>Where the Asset starts in its file, such as a Pack entry's offset, so reads can be queued in file order; 0 elsewhere.</summary>
    public virtual long Position => 0;

    /// <summary>Copies the Asset's bytes from <paramref name="offset"/> into all of <paramref name="destination"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The range runs outside the Asset.</exception>
    /// <exception cref="ObjectDisposedException">The source was disposed.</exception>
    public abstract void Read(long offset, Span<byte> destination);

    /// <summary>A reader over bytes already in memory, such as an Asset a test builds.</summary>
    public static AssetReader FromMemory(ReadOnlyMemory<byte> bytes) => new MemoryAssetReader(bytes);

    /// <summary>Throws unless <paramref name="length"/> bytes from <paramref name="offset"/> lie inside the Asset.</summary>
    protected void CheckRange(long offset, int length)
    {
        if (offset < 0 || offset > Length - length)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, $"Reading {length} bytes from {offset} runs outside the Asset's {Length} bytes.");
        }
    }
}

// The whole Asset in memory: what a loose file, an embedded resource or a Zstandard Pack entry opens as.
internal sealed class MemoryAssetReader(ReadOnlyMemory<byte> bytes) : AssetReader
{
    public ReadOnlyMemory<byte> Bytes => bytes;

    public override long Length => bytes.Length;

    [HotPath]
    public override void Read(long offset, Span<byte> destination)
    {
        CheckRange(offset, destination.Length);
        bytes.Span.Slice((int)offset, destination.Length).CopyTo(destination);
    }
}

// A stored Pack entry, read from the mapped file without copying the rest.
internal sealed class PackAssetReader(PackSource pack, PackEntry entry) : AssetReader
{
    public override long Length => entry.StoredLength;

    public override long Position => entry.Offset;

    [HotPath]
    public override void Read(long offset, Span<byte> destination) => pack.Read(entry, offset, destination);
}

// A Zstandard Pack entry: nothing kept in memory, the frame decoded from the mapped file at each read.
internal sealed class ZstandardPackAssetReader(PackSource pack, PackEntry entry, AssetName name) : AssetReader
{
    public override long Length => entry.Length;

    public override long Position => entry.Offset;

    public override void Read(long offset, Span<byte> destination)
    {
        CheckRange(offset, destination.Length);
        if (offset == 0 && destination.Length == entry.Length)
        {
            pack.DecodeInto(entry, name, destination);
            return;
        }

        var whole = ArrayPool<byte>.Shared.Rent((int)entry.Length);
        try
        {
            pack.DecodeInto(entry, name, whole.AsSpan(0, (int)entry.Length));
            whole.AsSpan((int)offset, destination.Length).CopyTo(destination);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(whole);
        }
    }
}
