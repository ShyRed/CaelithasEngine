using Brutal.Numerics;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>
/// The buffer one Node's Surface Chunk is built into. A caller owns it and reuses it for many Nodes, so building
/// allocates nothing.
/// </summary>
/// <remarks>
/// Heights are a <see cref="Stride"/> by <see cref="Stride"/> grid, row by row along <c>y</c>: the Node's
/// <see cref="Samples"/> by <see cref="Samples"/> lattice vertices (<see cref="CubeSphere.LatticeDirection"/> with
/// <see cref="Quads"/>) plus a border of <see cref="Border"/> sample on each side for normals. Renderers place vertices
/// as floats relative to <see cref="Origin"/>. <see cref="ISurface.Build"/> writes every field; the caller only owns
/// the buffer.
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

    private readonly float[] _heights = new float[Stride * Stride];

    /// <summary>The Node this buffer holds.</summary>
    public NodeId Node { get; set; }

    /// <summary>The body-fixed point vertices are relative to, in metres.</summary>
    public double3 Origin { get; set; }

    /// <summary>The heights in metres above the Surface's radius, border included.</summary>
    public Span<float> Heights => _heights;
}
