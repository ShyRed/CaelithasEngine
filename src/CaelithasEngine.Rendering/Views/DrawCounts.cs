namespace CaelithasEngine.Rendering;

/// <summary>
/// What a finished Frame drew (<see cref="Renderer.DrawCounts"/>): in the Views, the instances the cull kept, their
/// triangles and the terrain's, and their draws; in the shadow cascades, the same for the casters.
/// </summary>
/// <remarks>
/// Instances, their triangles and their indirect commands are counted on the GPU as the cull compacts each phase's
/// commands, so an instance drawn in two Views or as two fading Detail Levels counts in each. The Views draw each
/// command twice, into the depth pre-pass and then shading, so their triangles and draws count both; an instance counts
/// once. The terrain's are its
/// Nodes' draws: one indirect command per Node batch and phase in the Views, read back with the cull's counts, and one
/// direct draw per terrain and cascade, counted as recorded. Read on the main thread a few Frames late, as the GPU
/// finishes them.
/// </remarks>
/// <param name="ViewInstances">Mesh instances the Views drew, Impostors and the GPU Scatter's included.</param>
/// <param name="ViewTriangles">Triangles the Views drew: the instances' and the terrain's.</param>
/// <param name="ViewCommands">Draws the Views recorded that drew anything: indirect commands of instances and of terrain.</param>
/// <param name="ShadowInstances">Mesh instances the shadow cascades drew.</param>
/// <param name="ShadowTriangles">Triangles the cascades drew: the casters' and the terrain's.</param>
/// <param name="ShadowCommands">Draws the cascades recorded that drew anything.</param>
/// <param name="TerrainTriangles">Of the triangles, the terrain's, in the Views and the cascades together.</param>
public readonly record struct DrawCounts(
    long ViewInstances, long ViewTriangles, long ViewCommands, long ShadowInstances, long ShadowTriangles, long ShadowCommands, long TerrainTriangles)
{
    /// <summary>Triangles drawn in all, shadows included.</summary>
    public long Triangles => ViewTriangles + ShadowTriangles;

    /// <summary>Draws in all, shadows included.</summary>
    public long Commands => ViewCommands + ShadowCommands;
}
