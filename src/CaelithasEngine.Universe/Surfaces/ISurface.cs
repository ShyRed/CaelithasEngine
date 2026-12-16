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

    /// <summary>
    /// A bound on how far any point of a level's drawn grid lies from the ground, in metres: the grid's points joined by
    /// flat triangles, each quad split from vertex <c>(i, j)</c> to <c>(i + 1, j + 1)</c>, as terrain draws them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Selection splits a Node while this shows more than the pixel error (<see cref="DetailView.Reach"/>), so a smaller
    /// bound draws coarser Nodes. It is one value per level, not per Node: Nodes of one level must morph alike, or the
    /// vertices two of them share would part. It must not grow with the level.
    /// </para>
    /// <para>
    /// The default is the level's nominal vertex spacing, <see cref="DetailView.Spacing"/>: a proxy, exact for no
    /// ground but far above the deviation of any smooth one.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="level"/> is outside 0 to
    /// <see cref="NodeId.MaxLevel"/>.</exception>
    double LevelError(int level)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)level, (uint)NodeId.MaxLevel, nameof(level));
        return DetailView.Spacing(Radius, level);
    }

    /// <summary>What a far Detail Level shows of a Node, without generating it.</summary>
    SurfaceEstimate Estimate(NodeId node);

    /// <summary>Generates a Node's Surface Chunk into a buffer the caller owns and reuses.</summary>
    /// <remarks>The Surface writes all of the chunk: <see cref="SurfaceChunk.Node"/> and every
    /// height, normal and point, border included. The caller only provides the buffer. Building allocates
    /// nothing, and may run on any thread.</remarks>
    void Build(NodeId node, SurfaceChunk chunk);

    /// <summary>The ground below a unit direction: what gameplay, audio and pathfinding read.</summary>
    SurfaceSample Sample(double3 direction);
}
