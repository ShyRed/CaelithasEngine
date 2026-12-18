using CaelithasEngine.Rendering.Graph;

namespace CaelithasEngine.Rendering.Post;

// Where the post passes run. TAA first, after every Scene pass (docs/design/temporal-aa.md): "post clear" clears the
// Post Target where no View reaches, "taa" resolves the Scene Target into it and "taa sharpen" sharpens it, or "scene copy" copies one into the other while TAA is off
// (docs/design/render-scale.md). Then "exposure" (RenderPhase.PostProcess) meters the Post Target, the glare adds to it,
// then the bloom and local exposure read it (docs/design/hdr-output.md, "Post passes").
internal static class PostPhases
{
    public const RenderPhase UpscalerInputs = (RenderPhase)1930;
    public const RenderPhase TemporalAaClear = (RenderPhase)1940;
    public const RenderPhase TemporalAa = (RenderPhase)1950;
    public const RenderPhase TemporalAaSharpen = (RenderPhase)1960;

    public const RenderPhase Glare = (RenderPhase)2100;
    public const RenderPhase Bloom = (RenderPhase)2200;
    public const RenderPhase LocalExposure = (RenderPhase)2300;
}
