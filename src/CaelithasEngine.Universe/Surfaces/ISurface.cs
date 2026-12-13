using Brutal.Numerics;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>
/// The Surface seam: one Orbital Body's ground, spoken in cube-sphere Nodes so the renderer, physics and gameplay read
/// the same data.
/// </summary>
/// <remarks>
/// <para>
/// Implementations are pure (ADR 0006): every answer depends only on the Surface's Recipe and Generator version, and
/// every member is safe to call from any thread at once. The built-in kinds live in <c>CaelithasEngine.Procedural</c>.
/// </para>
/// <para>
/// Positions are in the body-fixed frame, in metres from the body's centre. Heights are metres above
/// <see cref="Radius"/>, along the direction. A Node's level is its Detail Level, so <see cref="Build"/> needs no level
/// of its own. Collision Surface Chunks, the liquid layer and Scatter hooks join this seam later
/// (<c>docs/design/universe.md</c>).
/// </para>
/// </remarks>
public interface ISurface
{
    /// <summary>The reference radius in metres, the zero of every height.</summary>
    double Radius { get; }

    /// <summary>Conservative bounds on a Node's heights, cheap enough for every Detail Level selection.</summary>
    /// <remarks>Tighter bounds at finer Nodes refine less. <see cref="CubeSphere.Bounds"/> turns them into a bounding
    /// sphere.</remarks>
    HeightRange Bounds(NodeId node);

    /// <summary>What a far Detail Level shows of a Node, without generating it.</summary>
    SurfaceEstimate Estimate(NodeId node);

    /// <summary>Generates a Node's Surface Chunk into a buffer the caller owns and reuses.</summary>
    /// <remarks>The Surface writes all of the chunk: <see cref="SurfaceChunk.Node"/>, <see cref="SurfaceChunk.Origin"/>
    /// and every height, normal and vertex, border included. The caller only provides the buffer. Building allocates
    /// nothing, and may run on any thread.</remarks>
    void Build(NodeId node, SurfaceChunk chunk);

    /// <summary>The ground below a unit direction: what gameplay, audio and pathfinding read.</summary>
    SurfaceSample Sample(double3 direction);
}
