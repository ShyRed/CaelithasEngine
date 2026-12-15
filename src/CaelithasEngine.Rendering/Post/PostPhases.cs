using CaelithasEngine.Rendering.Graph;

namespace CaelithasEngine.Rendering.Post;

// Where the post passes run, after "exposure" (RenderPhase.PostProcess) has metered the scene: the glare adds to the
// Scene Target, then the bloom and local exposure read it (docs/design/hdr-output.md, "Post passes"). The Anime
// preset's crease lines go before the meter, as part of the scene (docs/design/shading-presets.md).
internal static class PostPhases
{
    public const RenderPhase Edges = (RenderPhase)1900;
    public const RenderPhase Glare = (RenderPhase)2100;
    public const RenderPhase Bloom = (RenderPhase)2200;
    public const RenderPhase LocalExposure = (RenderPhase)2300;
}
