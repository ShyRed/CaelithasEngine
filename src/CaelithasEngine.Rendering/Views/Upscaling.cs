using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;

namespace CaelithasEngine.Rendering.Views;

/// <summary>
/// An upscaler: turns each View's jittered Scene Target, drawn at the Render Scale, into anti-aliased colour in the
/// Post Target at the output's size. TAA's own resolve is the default; a plug-in fills the seam through
/// <see cref="Renderer.AddUpscaler"/>.
/// </summary>
/// <remarks>
/// The seam takes exactly the inputs of AMD's FSR 3.1 (docs/design/render-scale.md, "The seam"). Depth is reversed-Z
/// with an infinite far plane, motion is unjittered and at the Render Scale, colour is linear HDR, pre-exposed. A
/// plug-in upscales the first View when it starts at the corner of the Scene Target and the output; TAA's resolve
/// upscales every other View, after it. Owned by the main thread: <see cref="Record"/> runs every Frame and must
/// allocate nothing.
/// </remarks>
public interface IUpscaler : IDisposable
{
    /// <summary>The texture mip bias it wants on top of log2(render / output): 0 for TAA's resolve, -1 for FSR.</summary>
    float MipBiasOffset { get; }

    /// <summary>Points its state at the targets bound for this plan and output size. The GPU is idle.</summary>
    /// <param name="images">The images bound to the graph's resources.</param>
    /// <param name="targets">The targets it reads and writes.</param>
    /// <exception cref="InvalidOperationException">It cannot upscale on this device; the renderer falls back to TAA.</exception>
    void Bind(GraphImages images, in UpscalerTargets targets);

    /// <summary>Frees what it holds while it is not in use: TAA off, or another upscaler chosen. The GPU is idle.</summary>
    void Release();

    /// <summary>Records its Views' upscales this Frame in the <c>taa</c> pass: it reads the inputs and writes the output.</summary>
    /// <param name="pass">The command buffer and the bound images.</param>
    /// <param name="targets">The targets it reads and writes.</param>
    /// <param name="views">Its Views' dispatches this Frame.</param>
    void Record(in PassContext pass, in UpscalerTargets targets, ReadOnlySpan<UpscalerView> views);
}

/// <summary>The images an upscaler reads and writes: FSR's color, depth, motionVectors, reactive and output.</summary>
/// <remarks>
/// In the <c>taa</c> pass every input is in <c>SHADER_READ_ONLY_OPTIMAL</c> and the output in <c>GENERAL</c>, and an
/// upscaler leaves them so. Their formats are fixed: <see cref="ColourFormat"/> and the others. FSR's exposure texture and
/// transparency-and-composition mask are not given: pre-exposure is a value, and nothing alpha-blended is drawn before
/// the upscale (docs/design/render-scale.md).
/// </remarks>
/// <param name="Colour">The Scene Target, at the Render Scale.</param>
/// <param name="Depth">The depth target, at the Render Scale; its stencil carries Anime's line mask.</param>
/// <param name="Motion">The motion target, at the Render Scale, in widths and heights of the View from this Frame to the last, +y down.</param>
/// <param name="Reactive">How much each pixel trusts this Frame over its history, 0 to 1, at the Render Scale; written only while a plug-in upscales.</param>
/// <param name="Output">The Post Target, at the output's size.</param>
public readonly record struct UpscalerTargets(GraphResource Colour, GraphResource Depth, GraphResource Motion, GraphResource Reactive, GraphResource Output)
{
    /// <summary>The format of <see cref="Colour"/> and <see cref="Output"/>.</summary>
    public const VkFormat ColourFormat = VkFormat.R16G16B16A16SFloat;

    /// <summary>The format of <see cref="Depth"/>.</summary>
    public const VkFormat DepthFormat = ViewPass.DepthFormat;

    /// <summary>The format of <see cref="Motion"/>.</summary>
    public const VkFormat MotionFormat = ThinGBuffer.MotionFormat;

    /// <summary>The format of <see cref="Reactive"/>.</summary>
    public const VkFormat ReactiveFormat = VkFormat.R8UNorm;
}

/// <summary>One View's upscale this Frame, in the terms of FSR 3.1's dispatch.</summary>
/// <param name="RenderOffset">Its area of the inputs: the corner, in pixels.</param>
/// <param name="RenderSize">Its area of the inputs: the size, in pixels (FSR's renderSize).</param>
/// <param name="OutputOffset">Its area of the output: the corner, in pixels.</param>
/// <param name="OutputSize">Its area of the output: the size, in pixels (FSR's upscaleSize).</param>
/// <param name="Jitter">This Frame's jitter in pixels of the inputs, +y down, never (0, 0) (FSR's jitterOffset).</param>
/// <param name="MotionScale">What the motion target's values are multiplied by to give pixels of the inputs (FSR's motionVectorScale).</param>
/// <param name="PreExposure">What the colour was multiplied by (FSR's preExposure).</param>
/// <param name="FrameTime">Milliseconds since the last Frame (FSR's frameTimeDelta).</param>
/// <param name="Near">The near plane in metres, with an infinite far plane.</param>
/// <param name="VerticalFov">The vertical field of view in radians (FSR's cameraFovAngleVertical).</param>
/// <param name="Reset">Whether its history restarts (FSR's reset).</param>
/// <param name="Sharpness">How strongly RCAS sharpens after, 0 to 1: the share of RCAS's full negative lobe.</param>
/// <param name="View">Its index among this Frame's Views.</param>
public readonly record struct UpscalerView(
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
    float Sharpness,
    int View)
{
    // View v this Frame (ViewPass.TemporalViews) upscaled into an output of the given size.
    [HotPath]
    internal static UpscalerView Of(in TemporalView view, int v, int2 output, float preExposure, float frameTime, float sharpness)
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
            sharpness,
            v);
    }
}

/// <summary>The Vulkan objects a native upscaler plug-in records with: the engine's instance, physical device and device.</summary>
/// <remarks>Raw handles for interop. The plug-in records only into the command buffers <see cref="IUpscaler.Record"/> gives it.</remarks>
/// <param name="Instance">The <c>VkInstance</c>.</param>
/// <param name="PhysicalDevice">The <c>VkPhysicalDevice</c>.</param>
/// <param name="Device">The <c>VkDevice</c>.</param>
/// <param name="GetInstanceProcAddr">A pointer to the loader's <c>vkGetInstanceProcAddr</c>.</param>
/// <param name="Features">The features the device was created with.</param>
public readonly record struct UpscalerDevice(nint Instance, nint PhysicalDevice, nint Device, nint GetInstanceProcAddr, DeviceFeatures Features);

// The "taa" pass's state: the upscaler in use and each View's dispatch, rebuilt each Frame into one array; and the
// "post clear" pass's before it: where no View's area reaches, the output takes the scene's clear colour, as the copy
// without TAA would leave it, so no upscaler leaves those pixels undefined. A plug-in in use takes the first View when
// it starts at the corner (Takes); TAA's resolve takes the rest after it, and is bound only while some View needs it.
internal sealed unsafe class Upscaling(ViewPass views, UpscalerTargets targets, TimeProvider time, TemporalAa taa)
{
    private UpscalerView[] _views = new UpscalerView[4];
    private long _last = -1;
    private long _pluginFrame = -2;

    // TAA's resolve unless a plug-in took its place: Swap changes it.
    public IUpscaler Upscaler { get; private set; } = taa;

    public UpscalerTargets Targets => targets;

    // Whether TAA's resolve is bound: always while it is the upscaler, and while a View needs it beside a plug-in.
    public bool FallbackBound { get; private set; }

    // The Scene Target's exposure scale this Frame (Exposure.Scale); the renderer sets it before recording.
    public float PreExposure { get; set; } = 1f;

    // The Scene Target's clear colour this Frame, which the output takes where no View draws; the renderer sets it.
    public float4 ClearColor { get; set; }

    // How much the output is sharpened, or null (the default) for TemporalAa.SharpnessOf the Render Scale: the
    // settings' Sharpness, which the renderer sets before recording.
    public float? Sharpness { get; set; }

    public static void Record(in PassContext pass) => ((Upscaling)pass.State!).RecordInto(pass);

    public static void RecordClear(in PassContext pass) => ((Upscaling)pass.State!).RecordClearInto(pass);

    // Whether a plug-in upscales this View: the first, at the corner of the inputs and the output, where FSR's dispatch,
    // which takes no offset, reads and writes.
    [HotPath]
    public static bool Takes(in UpscalerView view) => view.View == 0 && view.RenderOffset == default && view.OutputOffset == default;

    // Whether Views laid out in these areas need TAA's resolve beside a plug-in: any but a lone View at the corner.
    public static bool NeedsFallback(ReadOnlySpan<ViewArea> areas) => areas.Length != 1 || areas[0].X > 0f || areas[0].Y > 0f;

    // Puts another upscaler in use, releasing the one before if it was a plug-in. The GPU is idle; Bind follows.
    public void Swap(IUpscaler upscaler)
    {
        if (Upscaler != taa)
        {
            Upscaler.Release();
        }

        Upscaler = upscaler;
        _pluginFrame = -2;
    }

    // Binds the upscaler in use, and TAA's resolve unless a plug-in takes every View. The GPU is idle. A plug-in's
    // InvalidOperationException passes through, with TAA's resolve bound: the renderer then takes the plug-in out.
    public void Bind(GraphImages images, bool needsFallback)
    {
        _pluginFrame = -2;
        if (Upscaler == taa || needsFallback)
        {
            taa.Bind(images, targets);
            FallbackBound = true;
        }
        else if (FallbackBound)
        {
            taa.Release();
            FallbackBound = false;
        }

        if (Upscaler != taa)
        {
            try
            {
                Upscaler.Bind(images, targets);
            }
            catch (InvalidOperationException)
            {
                taa.Bind(images, targets);
                FallbackBound = true;
                throw;
            }
        }
    }

    // Frees every upscaler's state while TAA is off. The GPU is idle.
    public void Release()
    {
        if (Upscaler != taa)
        {
            Upscaler.Release();
        }

        taa.Release();
        FallbackBound = false;
        _pluginFrame = -2;
    }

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
            var sharpness = Sharpness is { } set && float.IsFinite(set) ? Math.Clamp(set, 0f, 1f) : TemporalAa.SharpnessOf(view.Size, view.Area.Pixels(output).Size);
            _views[v] = UpscalerView.Of(view, v, output, PreExposure, frameTime, sharpness);
        }

        var all = _views.AsSpan(0, temporal.Length);
        if (Upscaler == taa)
        {
            taa.Record(pass, targets, all);
            return;
        }

        var taken = all.Length > 0 && Takes(all[0]) ? 1 : 0;
        if (taken == 1)
        {
            // The plug-in's history restarts whenever it did not upscale the Frame before: just bound, or TAA had the View.
            var frame = views.Frame;
            all[0] = all[0] with { Reset = all[0].Reset || _pluginFrame != frame - 1 };
            Upscaler.Record(pass, targets, all[..1]);
            _pluginFrame = frame;
        }

        if (taken < all.Length && FallbackBound)
        {
            if (taken == 1)
            {
                // TAA's resolve writes the Post Target after the plug-in: an inset over the first View is drawn last.
                var barrier = new VkMemoryBarrier2
                {
                    SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
                    SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
                    DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
                    DstAccessMask = VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit,
                };
                var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
                pass.Device!.PInvoke.vkCmdPipelineBarrier2.Invoke(pass.Commands, &dependency);
            }

            taa.Record(pass, targets, all[taken..]);
        }
    }

    // Clears the output, in TRANSFER_DST, unless the Views' areas of it tile it.
    [HotPath]
    private void RecordClearInto(in PassContext pass)
    {
        var output = pass.Images.Size(targets.Output);
        if (Tiles(views.TemporalViews, output))
        {
            return;
        }

        var colour = new VkClearColorValue();
        colour.Float32[0] = ClearColor.X;
        colour.Float32[1] = ClearColor.Y;
        colour.Float32[2] = ClearColor.Z;
        colour.Float32[3] = ClearColor.W;
        var range = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 };
        pass.Device!.PInvoke.vkCmdClearColorImage.Invoke(
            pass.Commands, pass.Images.Image(targets.Output), VkImageLayout.TransferDstOptimal, &colour, 1, &range);
    }

    // Whether the Views' output areas cover the output exactly once: their areas add up to it and none overlap.
    private static bool Tiles(ReadOnlySpan<TemporalView> views, int2 output)
    {
        var covered = 0L;
        for (var v = 0; v < views.Length; v++)
        {
            var (aOffset, aSize) = views[v].Area.Pixels(output);
            covered += (long)aSize.X * aSize.Y;
            for (var w = 0; w < v; w++)
            {
                var (bOffset, bSize) = views[w].Area.Pixels(output);
                if (aOffset.X < bOffset.X + bSize.X && bOffset.X < aOffset.X + aSize.X && aOffset.Y < bOffset.Y + bSize.Y && bOffset.Y < aOffset.Y + aSize.Y)
                {
                    return false;
                }
            }
        }

        return covered == (long)output.X * output.Y;
    }
}
