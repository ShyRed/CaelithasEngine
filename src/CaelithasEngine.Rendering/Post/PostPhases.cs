using CaelithasEngine.Rendering.Graph;

namespace CaelithasEngine.Rendering.Post;

// Where the post passes run. TAA first, after every Scene pass and before anything reads the Scene Target
// (docs/design/temporal-aa.md): "taa source" copies it, "taa" resolves into it. Then "exposure" (RenderPhase.PostProcess)
// meters the scene, the glare adds to the Scene Target, then the bloom and local exposure read it
// (docs/design/hdr-output.md, "Post passes").
internal static class PostPhases
{
    public const RenderPhase TemporalAaSource = (RenderPhase)1900;
    public const RenderPhase TemporalAa = (RenderPhase)1950;

    public const RenderPhase Glare = (RenderPhase)2100;
    public const RenderPhase Bloom = (RenderPhase)2200;
    public const RenderPhase LocalExposure = (RenderPhase)2300;
}
