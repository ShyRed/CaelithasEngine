using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Scatter;

/// <summary>
/// What the GPU Scatter reads to place one GPU layer on one Node: the layer's constants, the nine Nodes around it, their
/// heights, the centre Node's ground points and the CPU layers' instances it keeps clear of. A caller owns it and reuses
/// it for many Nodes, so writing it allocates nothing once it has grown.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="SurfaceScatter.WriteGpuInput"/> fills it from the same ground and the CPU layers' result for the Node, so
/// the GPU repeats every decision <see cref="SurfaceScatter.PlaceMirror"/> makes for the layer, bit for bit: the hash,
/// the masks in float adds and multiplies, the spacing and the clearance in fixed point. Positions come from
/// <see cref="Points"/> in float, so they match the mirror's within a tolerance, not bit for bit.
/// </para>
/// <para>
/// <see cref="Words"/> is laid out in 32-bit words, mirrored by the renderer's <c>scatter.slang</c>:
/// </para>
/// <list type="bullet">
/// <item>0 to 31, the header: cells per Node side, the window's index of the Node's first cell, the window's side, the
/// corner square's cells, cells per face side (2 words, low first), the layer's Seed (2), the lowest and highest
/// altitude, the steepest slope's tangent squared, the smallest scale and the scale's range (floats), quads per cell
/// (float), the variants, the earlier CPU layers it keeps clear of, the capacity (cells²), and the word offsets of the
/// clearance and window sections.</item>
/// <item>32 to 95: each variant's cumulative 16-bit limit.</item>
/// <item>96 to 239: 16 words per slot of the 3 × 3 Nodes, row by row from (−1, −1): present, face, the fold's turn
/// (four 2-bit fields, each a −1, 0 or 1 plus one), the fold's offset (2 signed words), the owning Node's first cell on
/// its face (2), the frame bits, the corner mask (a bit per face corner another face owns), the squared spacing limit
/// (2), the density limit and the slope scales along s and t (floats).</item>
/// <item>From the clearance offset: per slot and earlier layer, 6 words: the clearance bound (2) and its square (4, an
/// Int128 low word first).</item>
/// <item>From the window offset: per earlier layer a 4-word header (cells, the window's index of the Node's first cell,
/// its side, the word offset of its cells), then per window cell two words, the instance's offsets along s and t in
/// 2^-20 of a cell, or <c>0xFFFFFFFF</c> where it holds none.</item>
/// </list>
/// <para>
/// A window cell <c>(cx, cy)</c>, counted from the centre Node's first cell in its face's lattice, lies in slot
/// <c>(sx, sy)</c>, each −1, 0 or 1. Its cell in the owning Node is the fold's turn applied to <c>(cx, cy)</c> plus the
/// fold's offset, and its cell on that Node's face adds the owning Node's first cell: across a face edge the fold is an
/// isometry of the lattice, so one turn and offset hold for a whole slot.
/// </para>
/// </remarks>
[VisualOutput]
public sealed class ScatterGpuInput
{
    /// <summary>Words in the header.</summary>
    public const int HeaderWords = 32;

    /// <summary>The first variant limit's word.</summary>
    public const int VariantWords = 32;

    /// <summary>The first slot's word.</summary>
    public const int SlotWords = 96;

    /// <summary>Words per slot.</summary>
    public const int SlotStride = 16;

    /// <summary>Words per slot and earlier layer in the clearance section.</summary>
    public const int ClearanceStride = 6;

    /// <summary>A Surface Chunk's samples with its border: <see cref="SurfaceChunk.Stride"/> squared, indexed by
    /// <see cref="SurfaceChunk.IndexOf"/>.</summary>
    public const int ChunkSamples = SurfaceChunk.Stride * SurfaceChunk.Stride;

    private uint[] _words = new uint[SlotWords + (9 * SlotStride)];
    private int _wordCount;

    /// <summary>The Node it places.</summary>
    public NodeId Node { get; internal set; }

    /// <summary>The GPU layer it places, as the Recipe's index.</summary>
    public int Layer { get; internal set; }

    /// <summary>The instances' origin: the centre Node's middle ground point, in metres from the body's centre in the
    /// body-fixed frame, as <see cref="ScatterChunk.Origin"/>.</summary>
    public double3 Origin { get; internal set; }

    /// <summary>The up axis every instance turns about, as <see cref="ScatterChunk.Up"/>.</summary>
    public double3 Up { get; internal set; }

    /// <summary>The axis a turn of 0 faces, as <see cref="ScatterChunk.East"/>.</summary>
    public double3 East { get; internal set; }

    /// <summary>The most instances it can place: one per cell of the Node.</summary>
    public int Capacity { get; internal set; }

    /// <summary>The layer's variants.</summary>
    public int Variants { get; internal set; }

    /// <summary>The window's cells, whose candidates the GPU recomputes.</summary>
    public int WindowCells { get; internal set; }

    /// <summary>The constants and the earlier layers' windows, laid out as the remarks say.</summary>
    public ReadOnlySpan<uint> Words => _words.AsSpan(0, _wordCount);

    /// <summary>Each slot's Surface Chunk heights in metres above the radius, <see cref="ChunkSamples"/> per slot, as the
    /// chunk holds them; zero for the empty slot past a cube corner.</summary>
    public float[] Heights { get; } = new float[9 * ChunkSamples];

    /// <summary>The centre Surface Chunk's ground points from <see cref="Origin"/>, in metres, as the chunk holds them.</summary>
    public float3[] Points { get; } = new float3[ChunkSamples];

    internal Span<uint> Resize(int words)
    {
        if (_words.Length < words)
        {
            _words = new uint[Math.Max(words, _words.Length * 2)];
        }

        _wordCount = words;
        var span = _words.AsSpan(0, words);
        span.Clear();
        return span;
    }
}
