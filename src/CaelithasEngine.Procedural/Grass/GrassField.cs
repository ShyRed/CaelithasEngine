using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Grass;

/// <summary>
/// One texel of a <see cref="GrassField"/>, 8 bytes as a GPU reads them, two RGBA8 texels: density, height, flowers
/// and flower kind, then the weights of the first three kinds of grass and the litter. The fourth kind's weight is
/// what the first three leave of 255.
/// </summary>
[VisualOutput]
[StructLayout(LayoutKind.Sequential)]
public readonly struct GrassFieldTexel
{
    /// <summary>The most kinds of grass a field weighs.</summary>
    public const int Kinds = 4;

    /// <summary>The most kinds of flower a field picks from.</summary>
    public const int FlowerKinds = 4;

    /// <summary>Metres per step of <see cref="HeightByte"/>: heights up to 2 m.</summary>
    public const float HeightStep = 1 / 127.5f;

    /// <summary><see cref="Density"/> in 255ths.</summary>
    public readonly byte DensityByte;

    /// <summary><see cref="Height"/> in steps of <see cref="HeightStep"/>.</summary>
    public readonly byte HeightByte;

    /// <summary><see cref="Flowers"/> in 255ths.</summary>
    public readonly byte FlowersByte;

    /// <summary>Which of the Recipe's flower kinds grows here.</summary>
    public readonly byte FlowerKind;

    // Kinds 0 to 2's weights in the low three bytes, the litter in the top one.
    private readonly uint _packed;

    internal GrassFieldTexel(byte density, byte height, byte flowers, byte flowerKind, uint weights, byte litter)
    {
        DensityByte = density;
        HeightByte = height;
        FlowersByte = flowers;
        FlowerKind = flowerKind;
        _packed = (weights & 0x00FF_FFFFu) | ((uint)litter << 24);
    }

    /// <summary>The share of full grass cover, from 0 (bare) to 1.</summary>
    public float Density => DensityByte * (1f / 255);

    /// <summary>The grass's height in metres.</summary>
    public float Height => HeightByte * HeightStep;

    /// <summary>The share of Clumps that are flowers, from 0 to 1.</summary>
    public float Flowers => FlowersByte * (1f / 255);

    /// <summary><see cref="Litter"/> in 255ths.</summary>
    public byte LitterByte => (byte)(_packed >> 24);

    /// <summary>How thickly fallen leaves cover the ground, from 0 (none) to 1 (all of it), under the grass or not.</summary>
    public float Litter => LitterByte * (1f / 255);

    /// <summary>The weights of the kinds of grass, kind 0 in the low byte, in 255ths summing to 255.</summary>
    public uint Weights
    {
        get
        {
            var three = _packed & 0x00FF_FFFFu;
            var rest = 255 - (int)((three & 0xFF) + ((three >> 8) & 0xFF) + (three >> 16));
            return three | ((uint)rest << 24);
        }
    }

    /// <summary>One kind's weight, from 0 to 1.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not from 0 to <see cref="Kinds"/> − 1.</exception>
    public float Weight(int kind)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)kind, (uint)Kinds, nameof(kind));
        return ((Weights >> (8 * kind)) & 0xFF) * (1f / 255);
    }
}

/// <summary>
/// The Grass Field of one Surface Chunk: where grass grows and how, as <see cref="Side"/> by <see cref="Side"/>
/// texels on the chunk's lattice. A caller owns it and reuses it for many Nodes, so building allocates nothing.
/// </summary>
/// <remarks>
/// Texel <c>(i, j)</c> lies at the chunk's lattice point <c>(i, j) / </c><see cref="TexelsPerQuad"/>, on its
/// triangles, row by row along <c>j</c>, so the texels on an edge sit on the same ground points as the neighbouring
/// field's. It is Visual Output (ADR 0029): <see cref="SurfaceGrass.Build"/> writes it from Gameplay Output alone.
/// About 1.9 MB with its working space.
/// </remarks>
[VisualOutput]
public sealed class GrassField
{
    /// <summary>Texels per Surface Chunk quad along each side: about 0.3 m on an Earth-sized body.</summary>
    public const int TexelsPerQuad = 4;

    /// <summary>Texels along a side, the edges included.</summary>
    public const int Side = (SurfaceChunk.Quads * TexelsPerQuad) + 1;

    private readonly GrassFieldTexel[] _texels = new GrassFieldTexel[Side * Side];

    /// <summary>The Node it was built for.</summary>
    public NodeId Node { get; internal set; }

    /// <summary>The largest distance in metres between two neighbouring texels along a row or column.</summary>
    public float TexelSize { get; internal set; }

    /// <summary>Every texel, row by row along <c>j</c>.</summary>
    public ReadOnlySpan<GrassFieldTexel> Texels => _texels;

    /// <summary>Texel <c>(i, j)</c>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="i"/> or <paramref name="j"/> is outside 0 to
    /// <see cref="Side"/> − 1.</exception>
    public GrassFieldTexel this[int i, int j]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)i, (uint)Side, nameof(i));
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)j, (uint)Side, nameof(j));
            return _texels[(j * Side) + i];
        }
    }

    internal Span<GrassFieldTexel> Output => _texels;

    // Working space, owned by the thread that builds into this field.

    /// <summary>Each texel's ground point in the Node's frame: metres east of its origin.</summary>
    internal float[] X { get; } = new float[Side * Side];

    /// <summary>See <see cref="X"/>.</summary>
    internal float[] Y { get; } = new float[Side * Side];

    /// <summary>See <see cref="X"/>: metres up.</summary>
    internal float[] Z { get; } = new float[Side * Side];

    /// <summary>The share of daylight each texel gets under the crowns.</summary>
    internal float[] Light { get; } = new float[Side * Side];

    /// <summary>What the footprints leave of each texel's grass, from 0 to 1.</summary>
    internal float[] Bare { get; } = new float[Side * Side];

    /// <summary>How many times as tall each texel's grass stands, from 1, beside a <see cref="GrassStrip"/>.</summary>
    internal float[] Tall { get; } = new float[Side * Side];

    /// <summary>Per chunk sample: how far the terrain's rules leave the ground to grass, from 0 to 1.</summary>
    internal float[] Ground { get; } = new float[SurfaceChunk.Samples * SurfaceChunk.Samples];

    /// <summary>Per chunk sample: the moisture its hollow or rise adds.</summary>
    internal float[] Hollow { get; } = new float[SurfaceChunk.Samples * SurfaceChunk.Samples];

    /// <summary>Per side of the chunk (−s, +s, −t, +t) and edge sample: the height one sample past the edge.</summary>
    internal float[] AcrossHeight { get; } = new float[4 * SurfaceChunk.Samples];

    /// <summary>The ground points of <see cref="AcrossHeight"/>.</summary>
    internal double3[] AcrossPoint { get; } = new double3[4 * SurfaceChunk.Samples];

    /// <summary>Per noise point, every second chunk sample: moisture, height, drift and flower kind, as ranks from 0 to 1.</summary>
    internal float[] Noise { get; } = new float[4 * SurfaceGrass.NoiseSide * SurfaceGrass.NoiseSide];
}
