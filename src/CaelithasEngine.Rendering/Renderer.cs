using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Swapchains;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering;

/// <summary>The renderer: the GPU, the main window and its swapchain, presented once per Frame.</summary>
/// <remarks>
/// Created by <c>UseRendering()</c> on the main thread, which owns it. Until the render graph lands (M1 slice 7) a Frame
/// clears the main window to black and presents it, which proves the device, the swapchain and their recreation. The
/// Frame System that presents runs in the order <c>UseRendering()</c> started.
/// </remarks>
/// <example>
/// <code>
/// var renderer = game.Rendering;
/// renderer.Hdr = HdrMode.Sdr;   // recreates the swapchain before the next Frame
/// </code>
/// </example>
public sealed unsafe partial class Renderer : IDisposable
{
    private readonly ILogger _logger;
    // A cost, not game time: measured on the real clock even when a test fakes the app's TimeProvider.
    private readonly long _started = TimeProvider.System.GetTimestamp();
    private bool _disposed;

    internal Renderer(IPlatform platform, RenderingOptions options, RenderingSettings settings, ILogger logger)
    {
        _logger = logger;
        MainWindow = platform.CreateWindow(options.MainWindow);
        try
        {
            Gpu = GpuDevice.Create(
                platform, MainWindow, new GpuOptions { Validation = options.Validation, PreferredDevice = settings.Device }, logger);
            try
            {
                MainSwapchain = Gpu.CreateSwapchain(MainWindow, settings.Hdr);
            }
            catch
            {
                Gpu.Dispose();
                throw;
            }
        }
        catch
        {
            MainWindow.Dispose();
            throw;
        }
    }

    /// <summary>The Vulkan device rendering runs on.</summary>
    public GpuDevice Gpu { get; }

    /// <summary>The window the renderer opened at start.</summary>
    public IWindow MainWindow { get; }

    /// <summary>The main window's swapchain.</summary>
    public Swapchain MainSwapchain { get; }

    /// <summary>The main window's HDR mode. Setting it recreates the swapchain before the next Frame; save it in <see cref="RenderingSettings"/> to keep it.</summary>
    public HdrMode Hdr
    {
        get => MainSwapchain.Mode;
        set => MainSwapchain.Mode = value;
    }

    /// <summary>How many Frames were presented so far.</summary>
    public long FramesPresented { get; private set; }

    /// <summary>The wall-clock time from the start of <c>UseRendering()</c> to the first present returning; zero before it.</summary>
    public TimeSpan FirstPresentTime { get; private set; }

    /// <summary>Closes the swapchain, the device and the main window.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        MainSwapchain.Dispose();
        Gpu.Dispose();
        MainWindow.Dispose();
    }

    // Clears the main window to black and presents it. Black is black in every output encoding.
    [HotPath]
    internal void PresentFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!MainSwapchain.TryBeginFrame(out var frame))
        {
            return;
        }

        ref var table = ref Gpu.Device.PInvoke;
        var range = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 };
        var toAttachment = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
            DstStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
            DstAccessMask = VkAccessFlags2.ColorAttachmentWriteBit,
            OldLayout = VkImageLayout.Undefined,
            NewLayout = VkImageLayout.ColorAttachmentOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = frame.Image,
            SubresourceRange = range,
        };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &toAttachment };
        table.vkCmdPipelineBarrier2.Invoke(frame.Commands, &dependency);

        var attachment = new VkRenderingAttachmentInfo
        {
            ImageView = frame.View,
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        attachment.ClearValue.Color.Float32[3] = 1;
        var rendering = new VkRenderingInfo
        {
            RenderArea = new VkRect2D { Extent = new VkExtent2D(frame.Extent.X, frame.Extent.Y) },
            LayerCount = 1,
            ColorAttachmentCount = 1,
            ColorAttachments = &attachment,
        };
        table.vkCmdBeginRendering.Invoke(frame.Commands, &rendering);
        table.vkCmdEndRendering.Invoke(frame.Commands);

        var toPresent = toAttachment with
        {
            SrcStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
            SrcAccessMask = VkAccessFlags2.ColorAttachmentWriteBit,
            DstStageMask = VkPipelineStageFlags2.None,
            DstAccessMask = VkAccessFlags2.None,
            OldLayout = VkImageLayout.ColorAttachmentOptimal,
            NewLayout = VkImageLayout.PresentSrcKHR,
        };
        dependency.ImageMemoryBarriers = &toPresent;
        table.vkCmdPipelineBarrier2.Invoke(frame.Commands, &dependency);

        MainSwapchain.EndFrame(frame);
        if (FramesPresented++ == 0)
        {
            FirstPresentTime = TimeProvider.System.GetElapsedTime(_started);
            LogFirstPresent(_logger, FirstPresentTime.TotalMilliseconds);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "First present {Milliseconds:F0} ms after rendering started")]
    private static partial void LogFirstPresent(ILogger logger, double milliseconds);
}
