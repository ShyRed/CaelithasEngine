using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Scatter;

/// <summary>
/// The buffer one Node's Scatter is placed into: its instances, layer by layer, with the frame they are given in. A
/// caller owns it and reuses it for many Nodes, so placing allocates nothing.
/// </summary>
/// <remarks>
/// Made for one <see cref="SurfaceScatter"/>, whose CPU layers size it: room for one instance per cell of the Node, and
/// the working space for the candidates around it. <see cref="SurfaceScatter.Place"/> writes every field;
/// <see cref="SurfaceScatter.PlaceMirror"/> grows it for the GPU layers too.
/// </remarks>
public sealed class ScatterChunk
{
    private ScatterInstance[] _instances;
    private ulong[] _keys;
    private readonly int[] _start;
    private readonly int[] _count;
    private readonly ScatterInstance[] _around;
    private readonly int[] _aroundStart;
    private readonly int[] _aroundCount;

    // The axes of the instances of layers that lean, two snorm16 each: along Stand's x and z. Where each such layer's begin, else -1.
    private readonly uint[] _axes;
    private readonly int[] _axesStart;

    /// <summary>Creates the buffer for <paramref name="scatter"/>'s Nodes.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="scatter"/> is null.</exception>
    public ScatterChunk(SurfaceScatter scatter)
    {
        ArgumentNullException.ThrowIfNull(scatter);
        Scatter = scatter;
        var layers = scatter.Layers;
        _start = new int[layers.Length];
        _count = new int[layers.Length];
        Windows = new ScatterWindow[layers.Length];
        _axesStart = new int[layers.Length];
        Array.Fill(_axesStart, -1);
        var (capacity, axes) = (0, 0);
        for (var i = 0; i < scatter.CpuLayers; i++)
        {
            if (layers[i].Lean.Length > 0)
            {
                _axesStart[i] = axes;
                axes += layers[i].Cells * layers[i].Cells;
            }

            capacity += layers[i].Cells * layers[i].Cells;
            Windows[i] = new ScatterWindow(layers[i].Window);
        }

        _axes = new uint[axes];

        _instances = new ScatterInstance[capacity];
        _keys = new ulong[capacity];
        Slots = new ScatterSlots(layers.Length);

        // Around the Node: every cell of a CPU layer's halo, when the Scatter has a margin.
        _aroundStart = new int[layers.Length];
        _aroundCount = new int[layers.Length];
        var around = 0;
        for (var i = 0; i < scatter.CpuLayers && scatter.Margin > 0; i++)
        {
            _aroundStart[i] = around;
            var band = layers[i].Cells + (2 * layers[i].Halo);
            around += (band * band) - (layers[i].Cells * layers[i].Cells);
        }

        for (var i = scatter.CpuLayers; i < layers.Length; i++)
        {
            _aroundStart[i] = around;
        }

        _around = new ScatterInstance[around];
    }

    /// <summary>The Scatter this buffer is sized for.</summary>
    public SurfaceScatter Scatter { get; }

    /// <summary>The Node these instances belong to.</summary>
    public NodeId Node { get; internal set; }

    /// <summary>The instances' origin: the Node's middle ground point (Surface Chunk sample (32, 32)), in metres from the
    /// body's centre in the body-fixed frame.</summary>
    public double3 Origin { get; internal set; }

    /// <summary>The up axis every upright instance turns about: the unit direction of <see cref="Origin"/>.</summary>
    public double3 Up { get; internal set; }

    /// <summary>The unit axis a turn of 0 faces: the Node's <c>s</c> direction at <see cref="Origin"/>, square to
    /// <see cref="Up"/>.</summary>
    public double3 East { get; internal set; }

    /// <summary>The turn from a mesh's axes, x <see cref="East"/>, y <see cref="Up"/>, into the body's.</summary>
    internal doubleQuat Stand { get; set; }

    /// <summary>
    /// How an instance stands: the turn from its mesh's axes, y up, into the body's. What draws it and what collides with it take
    /// this one, so they agree: its <see cref="ScatterInstance.Turn"/>, and the way it leans where its layer does
    /// (<see cref="ScatterLayer.Lean"/>).
    /// </summary>
    /// <param name="layer">A layer of the Recipe.</param>
    /// <param name="index">The instance's place in <see cref="Layer"/>.</param>
    /// <returns>A quaternion of length 1 but for rounding.</returns>
    /// <exception cref="ArgumentOutOfRangeException">There is no such layer or instance.</exception>
    [HotPath]
    public doubleQuat TurnOf(int layer, int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)layer, (uint)_start.Length, nameof(layer));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)_count[layer], nameof(index));
        var (s, c) = MathF.SinCos(_instances[_start[layer] + index].Turn * MathF.PI);
        var b = _axesStart[layer] < 0 ? Stand : Leaning(_axes[_axesStart[layer] + index]);
        return new doubleQuat((b.X * c) - (b.Z * s), (b.W * s) + (b.Y * c), (b.X * s) + (b.Z * c), (b.W * c) - (b.Y * s));
    }

    /// <summary>The unit axis an instance turns about, in the body's axes: <see cref="Up"/>, or where its layer leans its own.</summary>
    /// <param name="layer">A layer of the Recipe.</param>
    /// <param name="index">The instance's place in <see cref="Layer"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">There is no such layer or instance.</exception>
    [HotPath]
    public double3 AxisOf(int layer, int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)layer, (uint)_start.Length, nameof(layer));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)_count[layer], nameof(index));
        if (_axesStart[layer] < 0)
        {
            return Up;
        }

        var axis = Unpack(_axes[_axesStart[layer] + index]);
        return (East * axis.X) + (Up * axis.Y) + (double3.Cross(East, Up) * axis.Z);
    }

    /// <summary>Whether a layer's instances have axes of their own.</summary>
    internal bool Leans(int layer) => _axesStart[layer] >= 0;

    // Stand after the shortest turn from y to the axis.
    private doubleQuat Leaning(uint packed)
    {
        var axis = Unpack(packed);
        var (x, z, w) = (axis.Z, -axis.X, 1 + axis.Y);
        var unit = 1 / Math.Sqrt((x * x) + (z * z) + (w * w));
        (x, z, w) = (x * unit, z * unit, w * unit);
        var b = Stand;
        return new doubleQuat(
            (b.W * x) + (b.X * w) + (b.Y * z),
            (b.Y * w) + (b.Z * x) - (b.X * z),
            (b.W * z) + (b.Z * w) - (b.Y * x),
            (b.W * w) - (b.X * x) - (b.Z * z));
    }

    // Never below the chunk's level: ground is at most upright.
    private static double3 Unpack(uint packed)
    {
        var (x, z) = ((short)packed / 32767.0, (short)(packed >> 16) / 32767.0);
        return new double3(x, Math.Sqrt(Math.Max(0, 1 - (x * x) - (z * z))), z);
    }

    /// <summary>The turn from a mesh's axes into the body's: x east, y up, z east × up.</summary>
    /// <param name="east">A unit direction.</param>
    /// <param name="up">A unit direction square to it.</param>
    /// <returns>A unit quaternion, rounded to single precision as a GPU takes it.</returns>
    public static doubleQuat StandOf(double3 east, double3 up)
    {
        var z = double3.Cross(east, up);
        double m00 = east.X, m10 = east.Y, m20 = east.Z;
        double m01 = up.X, m11 = up.Y, m21 = up.Z;
        double m02 = z.X, m12 = z.Y, m22 = z.Z;
        var trace = m00 + m11 + m22;
        double4 q;
        if (trace > 0)
        {
            var s = Math.Sqrt(trace + 1) * 2;
            q = new double4((m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, s / 4);
        }
        else if (m00 > m11 && m00 > m22)
        {
            var s = Math.Sqrt(1 + m00 - m11 - m22) * 2;
            q = new double4(s / 4, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s);
        }
        else if (m11 > m22)
        {
            var s = Math.Sqrt(1 + m11 - m00 - m22) * 2;
            q = new double4((m01 + m10) / s, s / 4, (m12 + m21) / s, (m02 - m20) / s);
        }
        else
        {
            var s = Math.Sqrt(1 + m22 - m00 - m11) * 2;
            q = new double4((m02 + m20) / s, (m12 + m21) / s, s / 4, (m10 - m01) / s);
        }

        return new doubleQuat((float)q.X, (float)q.Y, (float)q.Z, (float)q.W);
    }

    /// <summary>Every instance, layer after layer, each layer in its cells' order.</summary>
    public ReadOnlySpan<ScatterInstance> Instances => _instances.AsSpan(0, _start[^1] + _count[^1]);

    /// <summary>The working space per layer; null for a GPU layer until <see cref="GrowForGpuLayers"/>.</summary>
    internal ScatterWindow?[] Windows { get; }

    /// <summary>The constants of the nine Nodes around this one.</summary>
    internal ScatterSlots Slots { get; }

    /// <summary>The instances of one layer.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="layer"/> is not one of the Recipe's layers.</exception>
    public ReadOnlySpan<ScatterInstance> Layer(int layer)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)layer, (uint)_start.Length, nameof(layer));
        return _instances.AsSpan(_start[layer], _count[layer]);
    }

    /// <summary>
    /// The instances of one CPU layer on the Nodes around this one, every one within the Scatter's
    /// <see cref="SurfaceScatter.Margin"/> of the Node's edges, in no set order: each as its own Node places it, but
    /// from this chunk's <see cref="Origin"/>. Within about the margin and a clearance of a cube corner some may be
    /// missing, since the Node cannot see past the corner; none is ever extra. Empty for a GPU layer and when the margin
    /// is 0. For a layer with a Light Context, the position and scale are its own Node's, but the variant and turn are
    /// rolled as Interior: its context would need instances past the window.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="layer"/> is not one of the Recipe's layers.</exception>
    public ReadOnlySpan<ScatterInstance> Around(int layer)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)layer, (uint)_aroundStart.Length, nameof(layer));
        return _around.AsSpan(_aroundStart[layer], _aroundCount[layer]);
    }

    /// <summary>
    /// Each instance's cell, as its hash key: its face in bits 58 to 63, its row on that face from bit 29 and its column
    /// from bit 0. The key picks the instance's offset, priority and attributes (<see cref="ScatterLayer"/>'s Seed).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="layer"/> is not one of the Recipe's layers.</exception>
    public ReadOnlySpan<ulong> Keys(int layer)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)layer, (uint)_start.Length, nameof(layer));
        return _keys.AsSpan(_start[layer], _count[layer]);
    }

    /// <summary>Makes room for every layer, the GPU layers too.</summary>
    internal void GrowForGpuLayers()
    {
        var layers = Scatter.Layers;
        if (Windows[^1] is not null)
        {
            return;
        }

        var capacity = 0;
        for (var i = 0; i < layers.Length; i++)
        {
            capacity += layers[i].Cells * layers[i].Cells;
            Windows[i] ??= new ScatterWindow(layers[i].Window);
        }

        Array.Resize(ref _instances, capacity);
        Array.Resize(ref _keys, capacity);
    }

    /// <summary>Starts a layer's run after the previous one.</summary>
    internal void BeginLayer(int layer)
    {
        _start[layer] = layer == 0 ? 0 : _start[layer - 1] + _count[layer - 1];
        _count[layer] = 0;
        _aroundCount[layer] = 0;
    }

    /// <summary>Adds an instance to the layer begun last.</summary>
    internal void Add(int layer, in ScatterInstance instance, ulong key, double3 axis)
    {
        if (_axesStart[layer] >= 0)
        {
            // Zero, which stands for up, packs as up.
            var (x, z) = (double3.Dot(axis, East), double3.Dot(axis, double3.Cross(East, Up)));
            _axes[_axesStart[layer] + _count[layer]] = (ushort)(short)Math.Round(x * 32767) | ((uint)(ushort)(short)Math.Round(z * 32767) << 16);
        }

        var at = _start[layer] + _count[layer]++;
        _instances[at] = instance;
        _keys[at] = key;
    }

    /// <summary>Adds an instance of a Node around to the layer begun last.</summary>
    internal void AddAround(int layer, in ScatterInstance instance) => _around[_aroundStart[layer] + _aroundCount[layer]++] = instance;
}

/// <summary>One layer's candidates in a square of cells around a Node, in the Node's face frame.</summary>
internal sealed class ScatterWindow
{
    /// <summary>A cell whose candidate survives the spacing.</summary>
    public const byte Survivor = 1;

    /// <summary>A survivor that also keeps its clearance: an instance.</summary>
    public const byte Instance = 2;

    public ScatterWindow(int side)
    {
        Side = side;
        Priority = new int[side * side];
        U = new int[side * side];
        V = new int[side * side];
        Key = new ulong[side * side];
        Slot = new byte[side * side];
        Flags = new byte[side * side];
        Words = (side + 63) / 64;
        Instances = new ulong[side * Words];
    }

    /// <summary>64-bit words along a row of <see cref="Instances"/>.</summary>
    public int Words { get; }

    /// <summary>A bit per cell holding an instance, row by row, <see cref="Words"/> to a row: written for a layer with a
    /// Light Context, so its count visits only the cells that hold one.</summary>
    public ulong[] Instances { get; }

    public int Side { get; }

    /// <summary>The candidate's priority, or −1 where there is none or the masks dropped it.</summary>
    public int[] Priority { get; }

    /// <summary>The candidate's offset in its cell along the Node's face's <c>s</c>, in 2^-20 of a cell.</summary>
    public int[] U { get; }

    /// <summary>The offset along <c>t</c>.</summary>
    public int[] V { get; }

    /// <summary>The candidate's cell on its own face: the hash key and the tie-break.</summary>
    public ulong[] Key { get; }

    /// <summary>Which of the nine Nodes holds the cell.</summary>
    public byte[] Slot { get; }

    /// <summary><see cref="Survivor"/> and <see cref="Instance"/>.</summary>
    public byte[] Flags { get; }
}

/// <summary>The nine Nodes around a centre Node and their constants per layer.</summary>
internal sealed class ScatterSlots
{
    public const int Count = 9;

    public ScatterSlots(int layers)
    {
        Layers = layers;
        RadiusLimit = new long[Count * layers];
        DensityLimit = new int[Count * layers];
        SlopeS = new float[Count * layers];
        SlopeT = new float[Count * layers];
        ClearanceBound = new long[Count * layers * layers];
        ClearanceLimit = new Int128[Count * layers * layers];
        ContextLimit = new long[Count * layers];
        ContextReach = new int[Count * layers];
    }

    public int Layers { get; }

    public NodeId[] Node { get; } = new NodeId[Count];

    public bool[] Present { get; } = new bool[Count];

    /// <summary>Per slot and layer: squared spacing in (2^-20 cell)², rounded up.</summary>
    public long[] RadiusLimit { get; }

    /// <summary>Per slot and layer: candidates whose 12-bit density roll is below this survive the density mask.</summary>
    public int[] DensityLimit { get; }

    /// <summary>Per slot and layer: 1 / (metres per quad along <c>s</c>)².</summary>
    public float[] SlopeS { get; }

    /// <summary>Per slot and layer: 1 / (metres per quad along <c>t</c>)².</summary>
    public float[] SlopeT { get; }

    /// <summary>Per slot, layer and earlier layer: the clearance in the units <see cref="SurfaceScatter"/> compares
    /// across lattices, rounded up.</summary>
    public long[] ClearanceBound { get; }

    /// <summary>The same, squared: past 2^63 once a fine layer clears a coarse one by many of its cells.</summary>
    public Int128[] ClearanceLimit { get; }

    /// <summary>Per slot and layer: the Light Context's squared radius in (2^-20 cell)², rounded up; 0 without one.</summary>
    public long[] ContextLimit { get; }

    /// <summary>Per slot and layer: the Light Context's radius in whole cells, rounded up.</summary>
    public int[] ContextReach { get; }
}
