using Brutal.Numerics;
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
        var capacity = 0;
        for (var i = 0; i < scatter.CpuLayers; i++)
        {
            capacity += layers[i].Cells * layers[i].Cells;
            Windows[i] = new ScatterWindow(layers[i].Window);
        }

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

    /// <summary>The up axis every instance turns about: the unit direction of <see cref="Origin"/>.</summary>
    public double3 Up { get; internal set; }

    /// <summary>The unit axis a turn of 0 faces: the Node's <c>s</c> direction at <see cref="Origin"/>, square to
    /// <see cref="Up"/>.</summary>
    public double3 East { get; internal set; }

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
    internal void Add(int layer, in ScatterInstance instance, ulong key)
    {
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
