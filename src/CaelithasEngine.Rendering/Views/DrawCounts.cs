namespace CaelithasEngine.Rendering;

/// <summary>
/// What a finished Frame drew (<see cref="Renderer.DrawCounts"/>): in the Views, the instances the cull kept, their
/// triangles and the terrain's, and their draws, once as the shading draws them and again as the depth pre-pass does;
/// in the shadow cascades, the same for the casters.
/// </summary>
/// <remarks>
/// Instances, their triangles and their indirect commands are counted on the GPU as the cull compacts each phase's
/// commands, so an instance drawn in two Views or as two fading Detail Levels counts in each. A Shading Preset with
/// outlines draws each solid and fading command again as its hull, which counts as one more draw. The Views draw all of
/// it twice, into the depth pre-pass and then shading: the View counts are the shading's, the pre-pass's are apart. The terrain's are its
/// Nodes' draws: one indirect command per Node batch and phase in the Views, read back with the cull's counts, and one
/// direct draw per terrain and cascade, counted as recorded. Read on the main thread a few Frames late, as the GPU
/// finishes them.
/// </remarks>
/// <param name="ViewInstances">Mesh instances the Views drew, Impostors and the GPU Scatter's included.</param>
/// <param name="ViewTriangles">Triangles the Views shaded: the instances', the outline hulls' and the terrain's.</param>
/// <param name="ViewCommands">Shading draws the Views recorded that drew anything: indirect commands of instances, hulls and terrain.</param>
/// <param name="ShadowInstances">Mesh instances the shadow cascades drew.</param>
/// <param name="ShadowTriangles">Triangles the cascades drew: the casters' and the terrain's.</param>
/// <param name="ShadowCommands">Draws the cascades recorded that drew anything.</param>
/// <param name="TerrainTriangles">Of the shaded and cascades' triangles, the terrain's.</param>
/// <param name="PrePassTriangles">Triangles the Views' depth pre-pass drew: the same instances, hulls and terrain again.</param>
/// <param name="PrePassCommands">Draws the Views' depth pre-pass recorded that drew anything.</param>
public readonly record struct DrawCounts(
    long ViewInstances, long ViewTriangles, long ViewCommands, long ShadowInstances, long ShadowTriangles, long ShadowCommands, long TerrainTriangles,
    long PrePassTriangles, long PrePassCommands)
{
    /// <summary>
    /// Cached shadow cascades redrawn whole in the latest Frame prepared: 0 most Frames, 1 after a reset, a jump, a
    /// change of field of view, or the sun turning far at once. On Low also after the sun turned past the cascade's hold
    /// (0.05° or longer); above Low that redraw is spread over several Frames, none of which count here.
    /// Every other Frame a cached cascade redraws only its dirty rects.
    /// </summary>
    public int ShadowCascadesRedrawn { get; init; }

    /// <summary>Of the shaded triangles, those of the terrains' liquid (<see cref="Terrain.TerrainInstance.LiquidVisible"/>): 0
    /// where no View sees any. They are in <see cref="TerrainTriangles"/> too.</summary>
    public long LiquidTriangles { get; init; }

    /// <summary>Grass blades the first View drew (<see cref="Renderer.AddGrass"/>), near and far; their triangles and two
    /// counted indirect draws are in the View and pre-pass counts.</summary>
    public long GrassBlades { get; init; }

    /// <summary>The grass's cards the first View drew: flower heads on their stems and fallen leaves (N6c); their
    /// triangles and counted indirect draw are in the View and pre-pass counts.</summary>
    public long GrassCards { get; init; }

    /// <summary>The Ground Cover map's redraws since it was made for its centre's moving, which a measure's window
    /// differences.</summary>
    public long GroundCoverRecentres { get; init; }

    /// <summary>The Ground Cover map's redraws since it was made for its Nodes' arriving, growing in or leaving.</summary>
    public long GroundCoverNodeRedraws { get; init; }

    /// <summary>Whether the first View had more grass blades or work items than their lists hold, so some were dropped.</summary>
    public bool GrassOverflowed { get; init; }

    /// <summary>Triangles drawn, each once: the Views' shading and the cascades'. The pre-pass draws <see cref="PrePassTriangles"/> more.</summary>
    public long Triangles => ViewTriangles + ShadowTriangles;

    /// <summary>Draws, each once: the Views' shading and the cascades'. The pre-pass records <see cref="PrePassCommands"/> more.</summary>
    public long Commands => ViewCommands + ShadowCommands;
}
