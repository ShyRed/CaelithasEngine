using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Graph;

namespace CaelithasEngine.Rendering.Views;

// The upscaler seam (docs/design/render-scale.md): what turns each View's jittered Scene Target, drawn at the Render
// Scale, into anti-aliased colour in the Post Target at the output's size. Its inputs are those of FSR 3.1's upscale
// dispatch (ffxDispatchDescUpscale, docs/research/nature-render-scale.md), so AMD's FSR can fill it as a plug-in (N2d)
// beside TAA's own resolve (TemporalAa), the default. Depth is reversed-Z with an infinite far plane (FSR's
// DEPTH_INVERTED and DEPTH_INFINITE), motion is unjittered and at the Render Scale, colour is linear HDR, pre-exposed.
// Internal until that plug-in makes it public. Owned by the main thread; Record allocates nothing.
internal interface IUpscaler : IDisposable
{
    // The texture mip bias it wants on top of log2(render / output): 0 for TAA's resolve, -1 for FSR and DLSS.
    float MipBiasOffset { get; }

    // Points its state at the targets bound for this plan and output size. The GPU is idle.
    void Bind(GraphImages images, in UpscalerTargets targets);

    // Frees what it holds while TAA is off, once the GPU has finished with it.
    void Release();

    // Records every View's upscale this Frame, in the "taa" pass: it reads the inputs and writes the output.
    void Record(in PassContext pass, in UpscalerTargets targets, ReadOnlySpan<UpscalerView> views);
}

// The images an upscaler reads and writes, FSR's color, depth, motionVectors and output. FSR's exposure texture,
// reactive mask and transparency-and-composition mask are optional and not given: pre-exposure is a value, the Anime
// outline's reactivity stays TAA's own.
internal readonly record struct UpscalerTargets(GraphResource Colour, GraphResource Depth, GraphResource Motion, GraphResource Output);

// One View's dispatch, in FSR's terms:
// - RenderOffset and RenderSize, its area of the inputs (renderSize; FSR takes no offset, so a plug-in that cannot
//   upscales only Views at the corner, or copies);
// - OutputOffset and OutputSize, its area of the output (upscaleSize);
// - Jitter, this Frame's jitter in pixels of the inputs, +y down, never (0, 0) (jitterOffset);
// - MotionScale, what the motion target's values are multiplied by to give pixels of the inputs, from this Frame's
//   position to the last one's (motionVectorScale);
// - PreExposure, what the colour was multiplied by (preExposure, Exposure.Scale);
// - FrameTime, milliseconds since the last Frame (frameTimeDelta);
// - Near, the near plane in metres, with an infinite far plane (cameraNear, cameraFar), and VerticalFov in radians
//   (cameraFovAngleVertical);
// - Reset, whether its history restarts (reset);
// - Sharpness, 0 to 1, how much to sharpen after (sharpness).
internal readonly record struct UpscalerView(
    int2 RenderOffset,
    int2 RenderSize,
    int2 OutputOffset,
    int2 OutputSize,
    float2 Jitter,
    float2 MotionScale,
    float PreExposure,
    float FrameTime,
    float Near,
    float VerticalFov,
    bool Reset,
    float Sharpness)
{
    // A View this Frame (ViewPass.TemporalViews) upscaled into an output of the given size.
    [HotPath]
    public static UpscalerView Of(in TemporalView view, int2 output, float preExposure, float frameTime, float sharpness)
    {
        var (offset, size) = view.Area.Pixels(output);
        return new UpscalerView(
            view.Offset,
            view.Size,
            offset,
            size,
            view.Jitter,
            new float2(view.Size.X, view.Size.Y),
            preExposure,
            frameTime,
            view.Projection.Z,
            2f * MathF.Atan(1f / view.Projection.Y),
            view.Cut,
            sharpness);
    }
}

// The "taa" pass's state: the upscaler in use and each View's dispatch, rebuilt each Frame into one array.
internal sealed class Upscaling(ViewPass views, UpscalerTargets targets, TimeProvider time)
{
    private UpscalerView[] _views = new UpscalerView[4];
    private long _last = -1;

    // TAA's own resolve unless a plug-in took its place.
    public IUpscaler Upscaler { get; set; } = null!;

    public UpscalerTargets Targets => targets;

    // The Scene Target's exposure scale this Frame (Exposure.Scale); the renderer sets it before recording.
    public float PreExposure { get; set; } = 1f;

    // How much the output is sharpened, or null (the default) for TemporalAa.SharpnessOf the Render Scale. Tests set it.
    public float? Sharpness { get; set; }

    public static void Record(in PassContext pass) => ((Upscaling)pass.State!).RecordInto(pass);

    [HotPath]
    private void RecordInto(in PassContext pass)
    {
        var temporal = views.TemporalViews;
        if (_views.Length < temporal.Length)
        {
            Array.Resize(ref _views, Math.Max(temporal.Length, _views.Length * 2));
        }

        var now = time.GetTimestamp();
        var frameTime = _last < 0 ? 0f : (float)time.GetElapsedTime(_last, now).TotalMilliseconds;
        _last = now;
        var output = pass.Images.Size(targets.Output);
        for (var v = 0; v < temporal.Length; v++)
        {
            ref readonly var view = ref temporal[v];
            var sharpness = Sharpness ?? TemporalAa.SharpnessOf(view.Size, view.Area.Pixels(output).Size);
            _views[v] = UpscalerView.Of(view, output, PreExposure, frameTime, sharpness);
        }

        Upscaler.Record(pass, targets, _views.AsSpan(0, temporal.Length));
    }
}
