using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace CaelithasEngine.Core.Generation;

/// <summary>The full input of a Generator: its Seed plus parameters, written as canonical bytes for its key.</summary>
/// <remarks>
/// Implement it on a <c>readonly record struct</c>. Write every field, in declaration order, and nothing else: no
/// pointers, timestamps or object identities. A field added later may be left out while it holds the default that gives
/// the old output, and otherwise follows its name, so that older keys hold; a Recipe that nests such a one writes it
/// last, or writes its key, since nested fields carry no end mark. Content a Recipe depends on is written as a nested
/// Recipe or as an Asset hash. A Recipe may also carry another Generator's finished output, so that it isn't made twice;
/// it then writes that output's key, never the output.
/// </remarks>
/// <example>
/// <code>
/// public readonly record struct CraterRecipe(Seed Seed, int Count, double MaxRadius) : IRecipe
/// {
///     public void Write(ref RecipeWriter writer)
///     {
///         writer.Write(Seed);
///         writer.Write(Count);
///         writer.Write(MaxRadius);
///     }
/// }
/// </code>
/// </example>
public interface IRecipe
{
    /// <summary>Writes the fields, in declaration order, as the remarks above say.</summary>
    void Write(ref RecipeWriter writer);
}

/// <summary>Collects a Recipe's canonical bytes: fixed-size values little-endian, floats as raw bits, text as UTF-8 with its length.</summary>
/// <remarks>
/// The bytes never depend on culture, formatting or the machine, so <see cref="Generator{TRecipe,TOutput}.Key"/> is
/// the same everywhere. Variable-length values carry their length, so adjacent fields cannot run into each other.
/// </remarks>
public ref struct RecipeWriter
{
    // Bump when the byte layout changes: every Recipe key then changes once.
    private const byte FormatVersion = 1;

    private Span<byte> _buffer;
    private byte[]? _rented;
    private int _length;

    /// <summary>Starts writing into <paramref name="initial"/>, which grows into pooled memory when full.</summary>
    /// <param name="initial">Starting space, such as <c>stackalloc byte[256]</c>. Its old content is never read.</param>
    public RecipeWriter(Span<byte> initial)
    {
        _buffer = initial;
        _rented = null;
        _length = 0;
        Write(FormatVersion);
    }

    /// <summary>The bytes written so far.</summary>
    public readonly ReadOnlySpan<byte> Written => _buffer[.._length];

    /// <summary>Writes a byte.</summary>
    public void Write(byte value) => Reserve(1)[0] = value;

    /// <summary>Writes a flag as one byte.</summary>
    public void Write(bool value) => Write(value ? (byte)1 : (byte)0);

    /// <summary>Writes a 32-bit integer.</summary>
    public void Write(int value) => BinaryPrimitives.WriteInt32LittleEndian(Reserve(4), value);

    /// <summary>Writes a 64-bit integer.</summary>
    public void Write(long value) => BinaryPrimitives.WriteInt64LittleEndian(Reserve(8), value);

    /// <summary>Writes an unsigned 64-bit integer.</summary>
    public void Write(ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(Reserve(8), value);

    /// <summary>Writes a float's raw bits, so <c>-0</c> and <c>0</c> differ and nothing is rounded.</summary>
    public void Write(float value) => BinaryPrimitives.WriteInt32LittleEndian(Reserve(4), BitConverter.SingleToInt32Bits(value));

    /// <summary>Writes a double's raw bits, so <c>-0</c> and <c>0</c> differ and nothing is rounded.</summary>
    public void Write(double value) => BinaryPrimitives.WriteInt64LittleEndian(Reserve(8), BitConverter.DoubleToInt64Bits(value));

    /// <summary>
    /// Writes an optional integer, such as a value a Recipe may pin (ADR 0023): a presence byte, then the value if there is one, so "absent" and 0 differ.
    /// </summary>
    public void Write(int? value)
    {
        Write(value.HasValue);
        if (value is { } present)
        {
            Write(present);
        }
    }

    /// <summary>
    /// Writes an optional 64-bit integer: a presence byte, then the value if there is one, so "absent" and 0 differ.
    /// </summary>
    public void Write(long? value)
    {
        Write(value.HasValue);
        if (value is { } present)
        {
            Write(present);
        }
    }

    /// <summary>
    /// Writes an optional float's raw bits: a presence byte, then the value if there is one, so "absent" and 0 differ.
    /// </summary>
    public void Write(float? value)
    {
        Write(value.HasValue);
        if (value is { } present)
        {
            Write(present);
        }
    }

    /// <summary>
    /// Writes an optional double's raw bits: a presence byte, then the value if there is one, so "absent" and 0 differ.
    /// </summary>
    public void Write(double? value)
    {
        Write(value.HasValue);
        if (value is { } present)
        {
            Write(present);
        }
    }


    public void Write(Seed value) => Write(value.Value);

    /// <summary>Writes a 128-bit hash, such as an input Asset's content hash or a nested Generator's key.</summary>
    public void Write(UInt128 value) => BinaryPrimitives.WriteUInt128LittleEndian(Reserve(16), value);

    /// <summary>Writes text as its UTF-8 length and bytes.</summary>
    public void Write(ReadOnlySpan<char> value)
    {
        var count = Encoding.UTF8.GetByteCount(value);
        Write(count);
        Encoding.UTF8.GetBytes(value, Reserve(count));
    }

    /// <summary>Writes bytes with their length.</summary>
    public void Write(ReadOnlySpan<byte> value)
    {
        Write(value.Length);
        value.CopyTo(Reserve(value.Length));
    }

    /// <summary>Writes a nested Recipe's fields, without an end mark: one that leaves defaults out goes last.</summary>
    public void Write<TRecipe>(in TRecipe value)
        where TRecipe : IRecipe
    {
        var copy = value;
        copy.Write(ref this);
    }

    /// <summary>The first 128 bits of the SHA-256 of the bytes written.</summary>
    public readonly UInt128 Hash()
    {
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(Written, digest);
        return BinaryPrimitives.ReadUInt128BigEndian(digest);
    }

    /// <summary>Returns pooled memory. The writer is empty afterwards.</summary>
    public void Dispose()
    {
        if (_rented is { } rented)
        {
            _rented = null;
            ArrayPool<byte>.Shared.Return(rented);
        }

        _buffer = default;
        _length = 0;
    }

    private Span<byte> Reserve(int count)
    {
        if (_buffer.Length - _length < count)
        {
            Grow(count);
        }

        var span = _buffer.Slice(_length, count);
        _length += count;
        return span;
    }

    private void Grow(int count)
    {
        var next = ArrayPool<byte>.Shared.Rent(Math.Max(_buffer.Length * 2, _length + count));
        _buffer[.._length].CopyTo(next);
        if (_rented is { } old)
        {
            ArrayPool<byte>.Shared.Return(old);
        }

        _rented = next;
        _buffer = next;
    }
}
