using System.Buffers;
using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>An Orbital Body's maps at one resolution: the cells of a <see cref="BodyGrid"/> and named layers of values for
/// them, as the stages of the Bake write them.</summary>
/// <remarks>
/// <para>
/// Immutable: a stage reads the map made so far and gives a new one with its own layers, and <see cref="With(BodyMap)"/>
/// joins the two without copying a value. A stage's own output holds only the layers it made, so the Asset Cache stores
/// each layer once.
/// </para>
/// <para>For smooth ground between cells, read a layer through a <see cref="BodyField"/>.</para>
/// </remarks>
/// <example>
/// <code>
/// var map = new BodyMap(grid, [new BodyLayer&lt;float&gt;("height", height)]);
/// map = map.With(new BodyLayer&lt;int&gt;("downstream", downstream));
/// int next = map.Layer&lt;int&gt;("downstream")[cell];
/// </code>
/// </example>
[GameplayOutput]
public sealed class BodyMap
{
    private readonly BodyLayer[] _layers;
    private readonly ReadOnlyCollection<BodyLayer> _list;

    /// <summary>A map of these layers.</summary>
    /// <exception cref="ArgumentException">Two layers share a name, or one hasn't a value for each cell.</exception>
    public BodyMap(BodyGrid grid, params ReadOnlySpan<BodyLayer> layers)
    {
        ArgumentNullException.ThrowIfNull(grid);
        Grid = grid;
        _layers = layers.ToArray();
        _list = Array.AsReadOnly(_layers);
        for (var k = 0; k < _layers.Length; k++)
        {
            var layer = _layers[k] ?? throw new ArgumentNullException(nameof(layers));
            if (layer.Count != grid.Count)
            {
                throw new ArgumentException($"Layer '{layer.Name}' has {layer.Count} values, but the grid has {grid.Count} cells: give it one a cell.", nameof(layers));
            }

            for (var other = 0; other < k; other++)
            {
                if (_layers[other].Name == layer.Name)
                {
                    throw new ArgumentException($"The map already has a layer '{layer.Name}': give the new one another name. It holds {Names(_layers.AsSpan(0, k))}.", nameof(layers));
                }
            }
        }
    }

    /// <summary>Stores maps in the Asset Cache, whole bodies and Bake Regions alike, for
    /// <see cref="GenerationScheduler.Add{TRecipe, TOutput}"/>.</summary>
    /// <remarks>One entry holds up to 2 GB. Only layers of 4,096 cells a face and more come near it: store those in maps of
    /// their own, or not at all.</remarks>
    public static IOutputCodec<BodyMap> Codec { get; } = new BodyMapCodec();

    /// <summary>The cells the layers have values for.</summary>
    public BodyGrid Grid { get; }

    /// <summary>What the layers' values take in memory.</summary>
    internal long Bytes
    {
        get
        {
            var bytes = 0L;
            foreach (var layer in _layers)
            {
                bytes += layer.Bytes;
            }

            return bytes;
        }
    }

    /// <summary>The layers, in the order they were added.</summary>
    public IReadOnlyList<BodyLayer> Layers => _list;

    /// <summary>The layer of this name.</summary>
    /// <exception cref="ArgumentException">There is none, or it holds another type of value; the message lists what the map
    /// holds.</exception>
    public BodyLayer<T> Layer<T>(string name)
        where T : unmanaged
    {
        foreach (var layer in _layers)
        {
            if (layer.Name == name)
            {
                return layer as BodyLayer<T>
                    ?? throw new ArgumentException($"Layer '{name}' holds {layer.TypeName}, not {BodyLayer<T>.NameOf()}: ask for Layer<{layer.TypeName}>(\"{name}\").", nameof(name));
            }
        }

        throw new ArgumentException($"The map has no layer '{name}'. It holds {Names(_layers)}.", nameof(name));
    }

    /// <summary>This map with one more layer; the values of both are shared, not copied.</summary>
    /// <exception cref="ArgumentException">The map has a layer of that name, or the new one hasn't a value for each cell.</exception>
    public BodyMap With(BodyLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        return new BodyMap(Grid, [.. _layers, layer]);
    }

    /// <summary>This map with all layers of another, such as the next stage's output; no value is copied.</summary>
    /// <exception cref="ArgumentException">The maps cover other cells, or both have a layer of one name.</exception>
    public BodyMap With(BodyMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (!Grid.Equals(map.Grid))
        {
            throw new ArgumentException($"Only maps of the same cells can be joined: this one covers {Grid}, the other {map.Grid}.", nameof(map));
        }

        return new BodyMap(Grid, [.. _layers, .. map._layers]);
    }

    /// <summary>The layer of this name, or null where only some bodies have it.</summary>
    internal BodyLayer<T>? Find<T>(string name)
        where T : unmanaged => Array.Exists(_layers, layer => layer.Name == name) ? Layer<T>(name) : null;

    /// <summary>This map with all layers of the next stage's output; one with the name of an earlier layer takes its
    /// place.</summary>
    internal BodyMap Overlay(BodyMap next)
    {
        var layers = new List<BodyLayer>(_layers.Length + next._layers.Length);
        foreach (var layer in _layers)
        {
            if (!Array.Exists(next._layers, other => other.Name == layer.Name))
            {
                layers.Add(layer);
            }
        }

        layers.AddRange(next._layers);
        return new BodyMap(Grid, [.. layers]);
    }

    private static string Names(ReadOnlySpan<BodyLayer> layers)
    {
        if (layers.IsEmpty)
        {
            return "no layers";
        }

        var text = new StringBuilder();
        foreach (var layer in layers)
        {
            text.Append(text.Length == 0 ? "" : ", ").Append('\'').Append(layer.Name).Append("' (").Append(layer.TypeName).Append(')');
        }

        return text.ToString();
    }

    /// <summary>Format, grid, then each layer's name, type and packed values, little-endian.</summary>
    /// <remarks>Cells beside each other differ little, so a value of four bytes is kept as its bits less those of the cell before,
    /// and their first bytes stand together, then the second ones: that packs best, and loses nothing
    /// (docs/design/planet-runtime.md, "Many bodies").</remarks>
    private sealed class BodyMapCodec : IOutputCodec<BodyMap>
    {
        private const int Format = 2;
        private const int Quality = 3;
        private const long MostBytes = 2_000_000_000;

        public void Write(BodyMap output, IBufferWriter<byte> writer)
        {
            var grid = output.Grid;
            var size = 0L;
            foreach (var layer in output._layers)
            {
                size += layer.Bytes;
            }

            if (size > MostBytes)
            {
                throw new ArgumentException($"This Body Map's layers take {size} bytes, and an Asset Cache entry holds {MostBytes}: split its layers over several maps.", nameof(output));
            }

            foreach (var value in (ReadOnlySpan<int>)[Format, grid.Size, grid.Side, grid.Rows, grid.Face, grid.Left, grid.Bottom, output._layers.Length])
            {
                WriteInt(writer, value);
            }

            foreach (var layer in output._layers)
            {
                var name = Encoding.UTF8.GetBytes(layer.Name);
                WriteInt(writer, name.Length);
                writer.Write(name);
                WriteInt(writer, layer.TypeCode);
                Pack(layer, writer);
            }
        }

        private static void Pack(BodyLayer layer, IBufferWriter<byte> writer)
        {
            var raw = layer.Raw;
            var spread = ArrayPool<byte>.Shared.Rent(raw.Length);
            var packed = ArrayPool<byte>.Shared.Rent((int)ZstandardEncoder.GetMaxCompressedLength(raw.Length));
            try
            {
                Spread(raw, spread, raw.Length / layer.Count);
                if (!ZstandardEncoder.TryCompress(spread.AsSpan(0, raw.Length), packed, out var length, Quality, 0))
                {
                    throw new InvalidOperationException($"Layer '{layer.Name}' didn't fit the most its packed bytes can take.");
                }

                WriteInt(writer, length);
                writer.Write(packed.AsSpan(0, length));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(spread);
                ArrayPool<byte>.Shared.Return(packed);
            }
        }

        // The values' first bytes, then all second ones, and so on; of four bytes each, a value less the one before it, with the sign
        // in the lowest bit.
        private static void Spread(ReadOnlySpan<byte> raw, Span<byte> spread, int width)
        {
            if (width != 4)
            {
                for (var k = 0; k < raw.Length; k++)
                {
                    spread[(k % width * (raw.Length / width)) + (k / width)] = raw[k];
                }

                return;
            }

            var values = MemoryMarshal.Cast<byte, int>(raw);
            var count = values.Length;
            var last = 0;
            for (var k = 0; k < count; k++)
            {
                var step = unchecked(values[k] - last);
                last = values[k];
                var bits = (uint)((step << 1) ^ (step >> 31));
                spread[k] = (byte)bits;
                spread[count + k] = (byte)(bits >> 8);
                spread[(2 * count) + k] = (byte)(bits >> 16);
                spread[(3 * count) + k] = (byte)(bits >> 24);
            }
        }

        private static void Gather(ReadOnlySpan<byte> spread, Span<byte> raw, int width)
        {
            if (width != 4)
            {
                for (var k = 0; k < raw.Length; k++)
                {
                    raw[k] = spread[(k % width * (raw.Length / width)) + (k / width)];
                }

                return;
            }

            var values = MemoryMarshal.Cast<byte, int>(raw);
            var count = values.Length;
            var last = 0;
            for (var k = 0; k < count; k++)
            {
                var bits = spread[k] | ((uint)spread[count + k] << 8) | ((uint)spread[(2 * count) + k] << 16) | ((uint)spread[(3 * count) + k] << 24);
                last = unchecked(last + ((int)(bits >> 1) ^ -(int)(bits & 1)));
                values[k] = last;
            }
        }

        public BodyMap Read(ReadOnlySpan<byte> bytes)
        {
            var format = ReadInt(ref bytes);
            if (format != Format)
            {
                throw new InvalidDataException($"These bytes hold a Body Map of format {format}, and this build reads {Format}.");
            }

            var (size, side, rows, face, left, bottom) = (ReadInt(ref bytes), ReadInt(ref bytes), ReadInt(ref bytes), ReadInt(ref bytes), ReadInt(ref bytes), ReadInt(ref bytes));
            if (side == 0 && (rows | face | left | bottom) != 0)
            {
                throw new InvalidDataException("These bytes describe a whole body's map with a window's place.");
            }

            var layers = new BodyLayer[Checked(ReadInt(ref bytes), bytes.Length)];
            try
            {
                var grid = side == 0
                    ? BodyGrid.Whole(size)
                    : BodyGrid.Window(size, face, left + rows, bottom + rows, side - (2 * rows), rows);
                for (var k = 0; k < layers.Length; k++)
                {
                    var name = Encoding.UTF8.GetString(Take(ref bytes, ReadInt(ref bytes)));
                    var type = ReadInt(ref bytes);
                    layers[k] = type switch
                    {
                        1 => new BodyLayer<byte>(name, ReadValues<byte>(ref bytes, grid.Count)),
                        2 => new BodyLayer<int>(name, ReadValues<int>(ref bytes, grid.Count)),
                        3 => new BodyLayer<long>(name, ReadValues<long>(ref bytes, grid.Count)),
                        4 => new BodyLayer<float>(name, ReadValues<float>(ref bytes, grid.Count)),
                        _ => throw new InvalidDataException($"Layer '{name}' of this Body Map holds values of an unknown type, {type}."),
                    };
                }

                return bytes.IsEmpty
                    ? new BodyMap(grid, layers)
                    : throw new InvalidDataException($"{bytes.Length} bytes are left after the Body Map's last layer.");
            }
            catch (ArgumentException e)
            {
                throw new InvalidDataException("These bytes don't describe a Body Map: " + e.Message, e);
            }
        }

        private static T[] ReadValues<T>(ref ReadOnlySpan<byte> bytes, int count)
            where T : unmanaged
        {
            var packed = Take(ref bytes, ReadInt(ref bytes));
            var size = (long)count * Marshal.SizeOf<T>();

            // Before anything is made room for: damaged bytes may ask for any size.
            if (size > MostBytes || !ZstandardDecoder.TryGetMaxDecompressedLength(packed, out var most) || most < size)
            {
                throw new InvalidDataException($"A Body Map's layer of {count} values needs {size} bytes, and its packed bytes can't hold them.");
            }

            var values = new T[count];
            var raw = MemoryMarshal.AsBytes(values.AsSpan());
            var spread = ArrayPool<byte>.Shared.Rent(raw.Length);
            try
            {
                if (!ZstandardDecoder.TryDecompress(packed, spread.AsSpan(0, raw.Length), out var length) || length != raw.Length)
                {
                    throw new InvalidDataException($"A Body Map's layer doesn't unpack to its {count} values.");
                }

                Gather(spread, raw, raw.Length / count);
                return values;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(spread);
            }
        }

        private static ReadOnlySpan<byte> Take(ref ReadOnlySpan<byte> bytes, long length)
        {
            var taken = bytes[..Checked(length, bytes.Length)];
            bytes = bytes[taken.Length..];
            return taken;
        }

        private static int Checked(long length, int left) => length >= 0 && length <= left
            ? (int)length
            : throw new InvalidDataException($"A Body Map's bytes end too early: {length} more expected, {left} left.");

        private static int ReadInt(ref ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadInt32LittleEndian(Take(ref bytes, 4));

        private static void WriteInt(IBufferWriter<byte> writer, int value)
        {
            BinaryPrimitives.WriteInt32LittleEndian(writer.GetSpan(4), value);
            writer.Advance(4);
        }
    }
}
