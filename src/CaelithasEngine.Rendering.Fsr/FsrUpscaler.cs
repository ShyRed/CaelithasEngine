using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Fsr.Interop;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Fsr;

/// <summary>AMD's FSR 3.1 upscaler at the renderer's upscaler seam: in place of TAA's own upscale, for the first View.</summary>
/// <remarks>
/// <see cref="FsrFeatures.UseFsr"/> adds it under <see cref="Name"/>; <see cref="RenderingSettings.Upscaler"/> picks it.
/// Its native library, <c>caelithas_fsr</c>, holds FSR's upscaler and Vulkan backend from AMD's FidelityFX SDK. FSR
/// sharpens with its own RCAS, as strongly as TAA's sharpening would; it asks for a mip bias of -1 on top of the Render
/// Scale's, as AMD recommends. Owned by the main thread; <see cref="Record"/> allocates nothing.
/// </remarks>
public sealed unsafe class FsrUpscaler : IUpscaler
{
    /// <summary>The name <see cref="FsrFeatures.UseFsr"/> adds it under, which <see cref="RenderingSettings.Upscaler"/> takes.</summary>
    public const string Name = "fsr";

    private readonly UpscalerDevice _device;
    private ulong _context;
    private int2 _output;
    private FsrImage _colour;
    private FsrImage _depth;
    private FsrImage _motion;
    private FsrImage _reactive;
    private FsrImage _post;
    private bool _disposed;

    /// <summary>Loads FSR for the device.</summary>
    /// <param name="device">The renderer's Vulkan objects (<see cref="Renderer.AddUpscaler"/> gives them).</param>
    /// <exception cref="InvalidOperationException">
    /// Its native library is missing, fails to load or is another version, or the device lacks
    /// <see cref="DeviceFeatures.SeparateDepthStencilLayouts"/>, which FSR's barriers on the depth target need.
    /// </exception>
    public FsrUpscaler(UpscalerDevice device)
    {
        if ((device.Features & DeviceFeatures.SeparateDepthStencilLayouts) == 0)
        {
            throw new InvalidOperationException("FSR 3.1 cannot run on this device: it lacks separateDepthStencilLayouts, which FSR's barriers on the depth target need.");
        }

        Version = FsrNative.Load(out var problem);
        if (problem is not null)
        {
            throw new InvalidOperationException($"FSR 3.1 cannot load: {problem}");
        }

        _device = device;
    }

    /// <summary>FSR's version, major * 10000 + minor * 100 + patch: 30104 for 3.1.4.</summary>
    public int Version { get; }

    /// <summary>The FidelityFX error code of the last upscale that failed to record, or 0.</summary>
    public int LastError { get; private set; }

    /// <inheritdoc/>
    public float MipBiasOffset => -1f;

    /// <inheritdoc/>
    public void Bind(GraphImages images, in UpscalerTargets targets)
    {
        ArgumentNullException.ThrowIfNull(images);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var output = images.Size(targets.Output);
        if (_context == 0 || output != _output)
        {
            Release();

            // FSR's history and its other targets are sized once for the largest render size, the output's (a Render
            // Scale of 100%); a smaller scale renders into part of them (FSR's dynamic resolution).
            var device = new FsrDevice
            {
                Instance = _device.Instance,
                PhysicalDevice = _device.PhysicalDevice,
                Device = _device.Device,
                GetInstanceProcAddr = _device.GetInstanceProcAddr,
            };
            var description = new FsrContextDescription { MaxRenderWidth = output.X, MaxRenderHeight = output.Y, OutputWidth = output.X, OutputHeight = output.Y };
            ulong context;
            var result = FsrNative.Create(&device, &description, &context);
            if (result != 0)
            {
                throw new InvalidOperationException($"FSR 3.1 cannot run on this device: creating its context failed with FidelityFX error 0x{result:X8}.");
            }

            (_context, _output) = (context, output);
        }

        var sampled = (int)VkImageUsageFlags.SampledBit;
        _colour = Image(images, targets.Colour, UpscalerTargets.ColourFormat, sampled);
        _depth = Image(images, targets.Depth, UpscalerTargets.DepthFormat, sampled);
        _motion = Image(images, targets.Motion, UpscalerTargets.MotionFormat, sampled);
        _reactive = Image(images, targets.Reactive, UpscalerTargets.ReactiveFormat, sampled);
        _post = Image(images, targets.Output, UpscalerTargets.ColourFormat, sampled | (int)VkImageUsageFlags.StorageBit);
    }

    /// <inheritdoc/>
    public void Release()
    {
        if (_context != 0)
        {
            FsrNative.Destroy(_context);
            _context = 0;
            _output = default;
        }
    }

    /// <inheritdoc/>
    [HotPath]
    public void Record(in PassContext pass, in UpscalerTargets targets, ReadOnlySpan<UpscalerView> views)
    {
        if (_context == 0)
        {
            return;
        }

        for (var v = 0; v < views.Length; v++)
        {
            ref readonly var view = ref views[v];
            var dispatch = new FsrDispatch
            {
                CommandBuffer = (ulong)pass.Commands.VkHandle,
                Colour = _colour,
                Depth = _depth,
                Motion = _motion,
                Reactive = _reactive,
                Output = _post,
                JitterX = view.Jitter.X,
                JitterY = view.Jitter.Y,
                MotionScaleX = view.MotionScale.X,
                MotionScaleY = view.MotionScale.Y,
                RenderWidth = view.RenderSize.X,
                RenderHeight = view.RenderSize.Y,
                UpscaleWidth = view.OutputSize.X,
                UpscaleHeight = view.OutputSize.Y,
                Sharpness = SharpnessOf(view.Sharpness),
                FrameTimeMilliseconds = view.FrameTime,
                PreExposure = view.PreExposure,
                Reset = view.Reset ? 1 : 0,
                Near = view.Near,
                VerticalFov = view.VerticalFov,
            };
            var result = FsrNative.Dispatch(_context, &dispatch);
            if (result != 0)
            {
                LastError = result;
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            Release();
        }
    }

    // FSR's sharpness for the seam's: RCAS's lobe scaled by s, where FSR's sharpness f scales it by 2^-(2 - 2f), so
    // f = 1 + log2(s) / 2 sharpens as much as TAA's sharpening would. Below a quarter, FSR's least, it is off.
    [HotPath]
    internal static float SharpnessOf(float strength) => strength < 0.25f ? -1f : Math.Clamp(1f + (MathF.Log2(strength) * 0.5f), 0f, 1f);

    private static FsrImage Image(GraphImages images, GraphResource resource, VkFormat format, int usage)
    {
        var size = images.Size(resource);
        return new FsrImage { Image = (ulong)images.Image(resource).VkHandle, Format = (int)format, Width = size.X, Height = size.Y, Usage = usage };
    }
}
