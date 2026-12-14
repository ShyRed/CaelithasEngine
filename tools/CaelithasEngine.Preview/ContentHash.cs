using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace CaelithasEngine.Preview;

/// <summary>
/// Content hashes: the first 128 bits of a SHA-256, as 32 lower-case hex digits, like a Recipe key. They cover
/// pixels, floats and GLB bytes, never a compressed file, whose bytes may change with the runtime's zlib.
/// </summary>
internal sealed class ContentHash : IDisposable
{
    private readonly IncrementalHash _sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    public static string Of(ReadOnlySpan<byte> bytes)
    {
        using var hash = new ContentHash();
        hash.Add(bytes);
        return hash.Finish();
    }

    public static string Of(RgbaImage image)
    {
        using var hash = new ContentHash();
        hash.Add(image.Width);
        hash.Add(image.Height);
        hash.Add(image.Pixels);
        return hash.Finish();
    }

    public static string Hex(UInt128 value) => value.ToString("x32", CultureInfo.InvariantCulture);

    public void Add(int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        _sha.AppendData(bytes);
    }

    public void Add(ReadOnlySpan<byte> bytes) => _sha.AppendData(bytes);

    public void Add<T>(ReadOnlySpan<T> values)
        where T : unmanaged
    {
        Add(values.Length);
        _sha.AppendData(MemoryMarshal.AsBytes(values));
    }

    public string Finish()
    {
        Span<byte> digest = stackalloc byte[32];
        _sha.GetHashAndReset(digest);
        return Hex(BinaryPrimitives.ReadUInt128BigEndian(digest));
    }

    public void Dispose() => _sha.Dispose();
}
