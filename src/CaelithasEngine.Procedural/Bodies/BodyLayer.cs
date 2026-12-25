using System.Buffers;
using System.Runtime.InteropServices;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>One named kind of value a Body Map holds for each cell, such as height or rain.</summary>
/// <remarks>Made as a <see cref="BodyLayer{T}"/>.</remarks>
[GameplayOutput]
public abstract class BodyLayer
{
    private protected BodyLayer(string name, int count)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        Count = count;
    }

    /// <summary>The layer's name in its <see cref="BodyMap"/>.</summary>
    public string Name { get; }

    /// <summary>Its values: one a cell.</summary>
    public int Count { get; }

    /// <summary>What a value is, in C#'s word for it.</summary>
    internal abstract string TypeName { get; }

    /// <summary>The value's type in the bytes for the Asset Cache.</summary>
    internal abstract byte TypeCode { get; }

    /// <summary>What the values take in memory and in the Asset Cache.</summary>
    internal abstract long Bytes { get; }

    internal abstract void WriteValues(IBufferWriter<byte> writer);
}

/// <summary>A layer with one <typeparamref name="T"/> a cell, in the order of its <see cref="BodyGrid"/>.</summary>
/// <remarks>It keeps the array it is given and copies nothing: whoever made the array must not write to it afterwards, as
/// other threads read it.</remarks>
/// <typeparam name="T"><see langword="byte"/>, <see langword="int"/>, <see langword="long"/> or <see langword="float"/>.</typeparam>
[GameplayOutput]
public sealed class BodyLayer<T> : BodyLayer
    where T : unmanaged
{
    // Never renumber: the codes are in the Asset Cache.
    private static readonly byte Code = typeof(T) == typeof(byte) ? (byte)1
        : typeof(T) == typeof(int) ? (byte)2
        : typeof(T) == typeof(long) ? (byte)3
        : typeof(T) == typeof(float) ? (byte)4
        : (byte)0;

    private readonly T[] _values;

    /// <summary>A layer of these values.</summary>
    /// <param name="name">Its name in the map.</param>
    /// <param name="values">One value a cell; the layer keeps the array.</param>
    /// <exception cref="ArgumentException">An empty name, or a type of value a layer can't hold.</exception>
    public BodyLayer(string name, T[] values)
        : base(name, (values ?? throw new ArgumentNullException(nameof(values))).Length)
    {
        if (Code == 0)
        {
            throw new ArgumentException($"Layer '{name}' can't hold {NameOf()}: use byte, int, long or float.", nameof(values));
        }

        _values = values;
    }

    /// <summary>All values, by cell.</summary>
    public ReadOnlySpan<T> Values => _values;

    /// <summary>All values, for a loop's body, which can't capture a span.</summary>
    public ReadOnlyMemory<T> Memory => _values;

    /// <summary>One cell's value.</summary>
    /// <exception cref="IndexOutOfRangeException">No such cell.</exception>
    public T this[int cell] => _values[cell];

    internal override string TypeName => NameOf();

    internal override byte TypeCode => Code;

    internal override long Bytes => (long)Count * Marshal.SizeOf<T>();

    internal float[] Floats => (float[])(object)_values;

    internal static string NameOf() => typeof(T) == typeof(byte) ? "byte"
        : typeof(T) == typeof(int) ? "int"
        : typeof(T) == typeof(long) ? "long"
        : typeof(T) == typeof(float) ? "float"
        : typeof(T) == typeof(double) ? "double"
        : typeof(T).Name;

    // Both platforms the engine runs on are little-endian.
    internal override void WriteValues(IBufferWriter<byte> writer) => writer.Write(MemoryMarshal.AsBytes<T>(_values));
}
