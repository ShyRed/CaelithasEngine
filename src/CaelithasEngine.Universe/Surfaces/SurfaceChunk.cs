using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>
/// The buffer one Node's Surface Chunk is built into. A caller owns it and reuses it for many Nodes, so building
/// allocates nothing.
/// </summary>
/// <remarks>
/// <para>
/// Every tile is a <see cref="Stride"/> by <see cref="Stride"/> grid, row by row along <c>y</c>: the Node's
/// <see cref="Samples"/> by <see cref="Samples"/> lattice vertices (<see cref="CubeSphere.LatticeDirection"/> with
/// <see cref="Quads"/>) plus a border of <see cref="Border"/> sample on each side. Sample <c>(i, j)</c> of the lattice,
/// with <c>i</c> and <c>j</c> from 0 to <see cref="Quads"/>, sits at index <see cref="IndexOf"/>. The border continues
/// the face's lattice past the Node's edges, even past a face edge, for filters that read a neighbour.
/// </para>
/// <para>
/// Three tiles share that layout. <see cref="Heights"/> are metres above the Surface's radius. <see cref="Normals"/>
/// are unit ground normals in the body-fixed frame, octahedral and packed into two 16-bit signed normalised values
/// (<see cref="EncodeNormal"/>), the layout a GPU reads as <c>RG16_SNORM</c>. <see cref="Points"/> are the ground
/// points in metres from the body's centre, in the body-fixed frame, in double and not rounded further: a point two
/// Nodes share has the same bits in both, so whatever a consumer derives from a point alone (a renderer's encoding, a
/// collision mesh) agrees along shared edges. <see cref="ISurface.Build"/> writes every field; the caller only owns
/// the buffer.
/// </para>
/// </remarks>
public sealed class SurfaceChunk
{
    /// <summary>Quads along a Surface Chunk's side.</summary>
    public const int Quads = 64;

    /// <summary>Height samples along a side, without the border.</summary>
    public const int Samples = Quads + 1;

    /// <summary>Extra samples outside each side.</summary>
    public const int Border = 1;

    /// <summary>Samples along a side, with the border.</summary>
    public const int Stride = Samples + (2 * Border);

    /// <summary>Samples in a whole tile, with the border: the length of a buffer for
    /// <see cref="ISurface.BuildLiquid"/>.</summary>
    public const int TileLength = Stride * Stride;

    private readonly float[] _heights = new float[TileLength];
    private readonly uint[] _normals = new uint[TileLength];
    private readonly double3[] _points = new double3[TileLength];
    private float[] _depths = [];
    private uint[] _lines = [];
    private double _spacing;
    private ushort[] _classes = [];
    private float[] _higher = [];
    private uint[] _normalsBefore = [];

    // One Node's liquid on its way into the depths, once per thread that builds any: 220 KB, too much beside each buffer.
    [ThreadStatic]
    private static LiquidSample[]? _liquid;

    private bool _hasDepths;

    /// <summary>The Node this buffer holds.</summary>
    public NodeId Node { get; set; }

    /// <summary>How many samples lie between two rows and columns that will be drawn: 1, or 2 where every second one is left out. Only a
    /// Surface that <see cref="ISurface.FitsGrid"/> reads it.</summary>
    /// <remarks>Set by whoever asks for the chunk, before <see cref="ISurface.Build"/>. A buffer keeps it, so who builds for more than one
    /// grid sets it each time.</remarks>
    public int GridStep { get; set; } = 1;

    /// <summary>By how many metres the built ground stands out over its own points where every second row and column alone is drawn: in a hollow, such as at
    /// the foot of a wall, and on the Node's edges over a ridge too. Set by <see cref="MeasureSparseGrid"/>.</summary>
    public float SparseGridStandsOut { get; private set; }

    /// <summary>Works out <see cref="SparseGridStandsOut"/> of the built Node.</summary>
    /// <remarks>At each point left out: how far the middle of the triangle's side that crosses it lies off it, along its normal. Two Nodes of a level share the
    /// points on their edge, so where one stands out there the other does too, and both can be drawn alike.</remarks>
    [HotPath]
    public void MeasureSparseGrid()
    {
        var most = 0.0;
        for (var j = 0; j < Samples; j++)
        {
            for (var i = 1 - (j & 1); i < Samples; i += 2 - (j & 1))
            {
                // Its two ends: beside it, above and below it, or across the quad.
                var at = IndexOf(i, j);
                var step = (i & 1) + ((j & 1) * Stride);
                var middle = ((_points[at - step] + _points[at + step]) * 0.5) - _points[at];
                var off = double3.Dot(middle, DecodeNormal(_normals[at]));
                most = Math.Max(most, i is 0 or Quads || j is 0 or Quads ? Math.Abs(off) : off);
            }
        }

        SparseGridStandsOut = (float)most;
    }

    /// <summary>The number that stands for no class. So a table has at most as many rows.</summary>
    public const int NoClass = 63;

    /// <summary>The table the numbers in <see cref="Classes"/> are of; empty without classes. Set by <see cref="BuildClasses"/>.</summary>
    public IReadOnlyList<SurfaceClass> ClassTable { get; private set; } = [];

    /// <summary>What covers each point, packed (<see cref="UnpackClasses"/>); empty without classes. The border isn't filled.</summary>
    public ReadOnlySpan<ushort> Classes => ClassTable.Count > 0 ? _classes : [];

    /// <summary>Works out what covers the built Node, after <see cref="BuildLiquid"/>. A buffer's first Node with classes allocates.</summary>
    public void BuildClasses(ISurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ClassTable = surface.Classes;
        if (ClassTable.Count == 0)
        {
            return;
        }

        if (_classes.Length == 0)
        {
            _classes = new ushort[TileLength];
        }

        surface.BuildClasses(this, _classes);
    }

    /// <summary>Two classes in 16 bits: 6 for each number and 4 for the share of the second.</summary>
    /// <param name="first">A row of the table, or <see cref="NoClass"/>.</param>
    /// <param name="second">Another, or the same.</param>
    /// <param name="share">How much of the second shows, 0 to 1.</param>
    public static ushort PackClasses(int first, int second, double share) => (ushort)(first | (second << 6) | ((int)Math.Round(share * 15) << 12));

    /// <summary>What <see cref="PackClasses"/> packed.</summary>
    public static (int First, int Second, double Share) UnpackClasses(ushort packed) => (packed & 63, (packed >> 6) & 63, (packed >> 12) / 15.0);

    /// <summary>Whether it holds a Node of an <see cref="IGroundStep"/>, with how it was before: set by
    /// <see cref="BuildStep"/>.</summary>
    public bool IsStep { get; private set; }

    /// <summary>How much higher each point is than before the step, in metres, border included; empty unless
    /// <see cref="IsStep"/>.</summary>
    public ReadOnlySpan<float> Higher => IsStep ? _higher : [];

    /// <summary>The normals before the step, as <see cref="Normals"/>; empty unless <see cref="IsStep"/>.</summary>
    public ReadOnlySpan<uint> NormalsBefore => IsStep ? _normalsBefore : [];

    /// <summary>What the Node's liquid is made of, where it stands above the ground or a river runs between the samples; null for a dry Node.
    /// Set by <see cref="BuildLiquid"/>.</summary>
    /// <remarks>A Node with two kinds has the first wet sample's.</remarks>
    public LiquidKind? Liquid { get; private set; }

    /// <summary>The level at that first wet sample, or the first beside such a river, in metres above the Surface's radius.</summary>
    public double LiquidLevel { get; private set; }

    /// <summary>Whether all of the Node's ground lies under liquid, its edges included.</summary>
    public bool Drowned { get; private set; }

    /// <summary>How far the liquid's surface lies above the ground at each sample, in metres, border included: below 0 on
    /// dry ground over a level, negative infinity without liquid. Empty where no liquid can rise above the ground
    /// (<see cref="ISurface.LiquidBounds"/>); a Node may have them and still be dry, with <see cref="Liquid"/> null.</summary>
    /// <remarks>A dry Node's are for the finer ones below it: where the shore runs differently in them, they morph into it.</remarks>
    public ReadOnlySpan<float> LiquidDepths => _hasDepths ? _depths : [];

    /// <summary>How each sample lies to the nearest river, border included: <see cref="LiquidSample.Across"/> in the low 16 bits, in sixteenths of
    /// a metre, and <see cref="LiquidSample.RiverWidth"/> in the high ones, in eighths, both signed. The width is <see cref="NoRiver"/> where none
    /// is near, and its last bit is <see cref="LiquidSample.IsRiver"/>. As long as <see cref="LiquidDepths"/>.</summary>
    public ReadOnlySpan<uint> RiverLines => _hasDepths ? _lines : [];

    /// <summary>The width in <see cref="RiverLines"/> without a river: so far below 0 that nothing between such a sample and one beside a river
    /// takes it for water. No river is drawn wider than as far above it.</summary>
    public const float NoRiver = -4096;

    private static uint Line(in LiquidSample sample)
    {
        var (across, width) = sample.RiverWidth == 0 ? (0, NoRiver) : (sample.Across, sample.RiverWidth);
        var (low, high) = ((short)Math.Clamp(MathF.Round(across * 16), short.MinValue, short.MaxValue), (short)Math.Clamp(MathF.Round(width * 8), short.MinValue, short.MaxValue));
        return (ushort)low | ((uint)(ushort)((high & ~1) | (sample.IsRiver ? 1 : 0)) << 16);
    }

    /// <summary>Whether a river too narrow for the Node's grid runs beside a sample, border left out: then triangles there may show it, wet or
    /// not. Of a Node with liquid.</summary>
    /// <param name="index">The sample's (<see cref="IndexOf"/>).</param>
    public bool IsBesideLine(int index) => IsLine((short)_lines[index] / 16f, (short)(_lines[index] >> 16) / 8f, _spacing);

    // A triangle's corners take their numbers from at most three samples away. At every second row and column the grid is twice as wide.
    private static bool IsLine(float across, float width, double spacing) => width > 0 && 4 * spacing > width && Math.Abs(across) <= (width / 2) + (3 * spacing);

    /// <summary>Works out the built Node's liquid from <paramref name="surface"/>, after
    /// <see cref="ISurface.Build"/>.</summary>
    /// <remarks>Reads <see cref="ISurface.BuildLiquid"/> only where <see cref="ISurface.LiquidBounds"/> lets liquid rise
    /// above the ground. A buffer's and a thread's first wet Node allocate their tile; none after it does.</remarks>
    public void BuildLiquid(ISurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        IsStep = false;
        FindLiquid(surface, surface.Bounds(Node).Min);
    }

    /// <summary>Builds a Node of a step: the ground after it, how it was before, and its liquid.</summary>
    /// <remarks>Its liquid is there if the Node is wet before or after, and it is drowned only if it is both times, so it
    /// serves at every moment between the two. A buffer's first step allocates.</remarks>
    public void BuildStep(IGroundStep step, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (_higher.Length == 0)
        {
            (_higher, _normalsBefore) = (new float[TileLength], new uint[TileLength]);
        }

        step.Build(node, this, _higher, _normalsBefore);
        Node = node;
        IsStep = true;
        FindLiquid(step.After, Math.Min(step.Before.Bounds(node).Min, step.After.Bounds(node).Min));
    }

    private void FindLiquid(ISurface surface, double lowest)
    {
        Liquid = null;
        LiquidLevel = double.NegativeInfinity;
        Drowned = false;
        _hasDepths = false;
        if (!(surface.LiquidBounds(Node).Max > lowest))
        {
            return;
        }

        var liquid = _liquid ??= new LiquidSample[TileLength];
        surface.BuildLiquid(Node, liquid);
        if (_depths.Length == 0)
        {
            _depths = new float[TileLength];
            _lines = new uint[TileLength];
        }

        _spacing = (_points[IndexOf(1, 0)] - _points[IndexOf(0, 0)]).Length();
        LiquidSample? line = null;
        var drowned = 0;
        for (var j = 0; j < Samples; j++)
        {
            for (var i = 0; i < Samples; i++)
            {
                ref readonly var sample = ref liquid[IndexOf(i, j)];
                var after = _heights[IndexOf(i, j)];
                var before = IsStep ? after - _higher[IndexOf(i, j)] : after;
                drowned += sample.Level > Math.Max(before, after) ? 1 : 0;
                if (Liquid is null && sample.Level > Math.Min(before, after))
                {
                    (Liquid, LiquidLevel) = (sample.Kind, sample.Level);
                }

                line ??= sample.Kind is not null && IsLine(sample.Across, sample.RiverWidth, _spacing) ? sample : null;
            }
        }

        Drowned = drowned == Samples * Samples;
        if (Liquid is null && line is { } river)
        {
            (Liquid, LiquidLevel) = (river.Kind, river.Level);
        }

        for (var i = 0; i < TileLength; i++)
        {
            _depths[i] = (float)(liquid[i].Level - _heights[i]);
            _lines[i] = Line(liquid[i]);
        }

        _hasDepths = true;

        // Kinds belong to the Surface: a scratch must not keep them alive.
        Array.Clear(liquid);
    }

    /// <summary>The heights in metres above the Surface's radius, border included.</summary>
    public Span<float> Heights => _heights;

    /// <summary>The unit ground normals in the body-fixed frame, packed by <see cref="EncodeNormal"/>, border
    /// included.</summary>
    public Span<uint> Normals => _normals;

    /// <summary>The ground points in metres from the body's centre, in the body-fixed frame, border included.</summary>
    public Span<double3> Points => _points;

    /// <summary>The index of lattice sample <c>(i, j)</c> in every tile; <c>-1</c> and <see cref="Samples"/> reach the
    /// border.</summary>
    public static int IndexOf(int i, int j) => ((j + Border) * Stride) + i + Border;

    /// <summary>
    /// Packs a unit normal octahedrally into two 16-bit signed normalised values, <c>x</c> in the low half: about
    /// 0.003° of error at worst.
    /// </summary>
    /// <remarks>Cigolle et al. 2014's octahedral map: the direction is projected onto the octahedron
    /// <c>|x| + |y| + |z| = 1</c>, and the lower half folds over the upper half's diagonals.</remarks>
    [Deterministic]
    public static uint EncodeNormal(double3 normal)
    {
        var sum = Math.Abs(normal.X) + Math.Abs(normal.Y) + Math.Abs(normal.Z);
        var x = normal.X / sum;
        var y = normal.Y / sum;
        if (normal.Z < 0)
        {
            (x, y) = ((1 - Math.Abs(y)) * Sign(x), (1 - Math.Abs(x)) * Sign(y));
        }

        return Snorm16(x) | (Snorm16(y) << 16);
    }

    /// <summary>Unpacks a normal packed by <see cref="EncodeNormal"/>, as a unit vector.</summary>
    [Deterministic]
    public static double3 DecodeNormal(uint packed)
    {
        var x = Math.Max((short)(packed & 0xFFFF) / 32767.0, -1);
        var y = Math.Max((short)(packed >> 16) / 32767.0, -1);
        var z = 1 - Math.Abs(x) - Math.Abs(y);
        if (z < 0)
        {
            (x, y) = ((1 - Math.Abs(y)) * Sign(x), (1 - Math.Abs(x)) * Sign(y));
        }

        var length = Math.Sqrt((x * x) + (y * y) + (z * z));
        return new double3(x / length, y / length, z / length);
    }

    internal static void CheckTile(int length, string name)
    {
        if (length < TileLength)
        {
            throw new ArgumentException($"A Node has {TileLength} samples, but the buffer holds {length}. Make it SurfaceChunk.TileLength long.", name);
        }
    }

    private static double Sign(double value) => value >= 0 ? 1 : -1;

    private static uint Snorm16(double value) => (ushort)(short)Math.Round(Math.Clamp(value, -1, 1) * 32767);
}
