using System.Buffers;
using System.Buffers.Binary;
using System.Collections.ObjectModel;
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

    /// <summary>Format, grid, then each layer's name, type and values as they lie in memory, little-endian.</summary>
    private sealed class BodyMapCodec : IOutputCodec<BodyMap>
    {
        private const int Format = 1;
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
                layer.WriteValues(writer);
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
            where T : unmanaged =>
            MemoryMarshal.Cast<byte, T>(Take(ref bytes, (long)count * Marshal.SizeOf<T>())).ToArray();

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
