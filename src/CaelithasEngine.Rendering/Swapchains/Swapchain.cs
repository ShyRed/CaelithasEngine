using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Abstractions;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Devices;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Swapchains;

/// <summary>A window's swapchain: acquires an image each Frame, takes the commands that draw it, and presents it.</summary>
/// <remarks>
/// <para>
/// Made by <see cref="GpuDevice.CreateSwapchain"/>, one per window, and owned by the main thread. Present mode FIFO, so
/// presenting waits for vsync and paces the Frame. Two Frames in flight: each frame slot has its acquire semaphore,
/// fence and command buffer, and each swapchain image its own render-finished semaphore, because presenting signals no
/// fence (Khronos, swapchain semaphore reuse). With <c>swapchain_maintenance1</c>, each present also signals a present
/// fence, so a recreation waits for exactly the presents in flight instead of the whole device.
/// </para>
/// <para>
/// It is recreated before the next acquire when the window was resized or its display changed (HDR toggle, paper white,
/// another monitor), when <see cref="Mode"/> changes, and when acquire or present reports it out of date or suboptimal.
/// A failed acquire leaves its semaphore unsignalled, so the slot simply tries again after the recreation. A minimised
/// or zero-sized window skips Frames. <see cref="TryBeginFrame"/> and <see cref="EndFrame(in SwapchainFrame)"/> allocate nothing.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// if (swapchain.TryBeginFrame(out var frame))
/// {
///     // Record into frame.Commands: move frame.Image to COLOR_ATTACHMENT_OPTIMAL, draw, then to PRESENT_SRC_KHR.
///     swapchain.EndFrame(frame);
/// }
/// </code>
/// </example>
public sealed unsafe partial class Swapchain : IDisposable
{
    /// <summary>How many Frames the CPU may record ahead of the GPU.</summary>
    public const int FramesInFlight = 2;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly VkSurfaceKHR _surface;
    private readonly ILogger _logger;
    private readonly bool _presentFences;
    private readonly VkSemaphore[] _acquired = new VkSemaphore[FramesInFlight];
    private readonly VkFence[] _inFlight = new VkFence[FramesInFlight];
    private readonly VkFence[] _presented = new VkFence[FramesInFlight];
    private readonly bool[] _presentPending = new bool[FramesInFlight];
    private readonly VkCommandPool[] _pools = new VkCommandPool[FramesInFlight];
    private readonly VkCommandBuffer[] _commands = new VkCommandBuffer[FramesInFlight];
    private VkSwapchainKHR _handle;
    private VkImage[] _images = [];
    private VkImageView[] _views = [];
    private VkSemaphore[] _rendered = [];
    private HdrMode _mode;
    private bool _vsync = true;
    private bool _stale = true;
    private int _slot;
    private bool _disposed;

    internal Swapchain(GpuDevice gpu, IWindow window, VkSurfaceKHR surface, HdrMode mode, ILogger logger)
    {
        _gpu = gpu;
        _device = gpu.Device;
        _surface = surface;
        _logger = logger;
        _mode = mode;
        _presentFences = (gpu.EnabledFeatures & DeviceFeatures.SwapchainMaintenance1) != 0;
        Window = window;
        try
        {
            for (var i = 0; i < FramesInFlight; i++)
            {
                _acquired[i] = _device.CreateSemaphore(new VkSemaphoreCreateInfo(), null);
                _inFlight[i] = _device.CreateFence(new VkFenceCreateInfo { Flags = VkFenceCreateFlags.SignaledBit }, null);
                if (_presentFences)
                {
                    _presented[i] = _device.CreateFence(new VkFenceCreateInfo(), null);
                }

                _pools[i] = _device.CreateCommandPool(new VkCommandPoolCreateInfo { QueueFamilyIndex = gpu.QueueFamily }, null);
                _commands[i] = _device.AllocateCommandBuffer(
                    new VkCommandBufferAllocateInfo { CommandPool = _pools[i], Level = VkCommandBufferLevel.Primary }).Handle;
            }

            Recreate();
        }
        catch
        {
            // Nothing was submitted yet, so nothing to wait for. Destroying a handle never created is a no-op in Vulkan.
            DestroyAll();
            throw;
        }
    }

    /// <summary>The window this swapchain presents to.</summary>
    public IWindow Window { get; }

    /// <summary>The HDR mode asked for. Setting a new one recreates the swapchain before the next Frame.</summary>
    public HdrMode Mode
    {
        get => _mode;
        set
        {
            if (value != _mode)
            {
                _mode = value;
                _stale = true;
            }
        }
    }

    /// <summary>
    /// Whether presents wait for the display's vertical blank (FIFO), as by default. False presents uncapped: immediate
    /// where the surface offers it, else mailbox, else FIFO, which every device offers. Setting a new value recreates the
    /// swapchain before the next Frame.
    /// </summary>
    public bool VSync
    {
        get => _vsync;
        set
        {
            if (value != _vsync)
            {
                _vsync = value;
                _stale = true;
            }
        }
    }

    /// <summary>The present mode the swapchain was created with, from <see cref="VSync"/> and what the surface offers.</summary>
    public VkPresentModeKHR PresentMode { get; private set; } = VkPresentModeKHR.FifoKHR;

    /// <summary>The images' format and colour space, and how the final pass must encode into them.</summary>
    public SurfaceFormatChoice Format { get; private set; }

    /// <summary>The images' size in pixels; zero while the window is minimised.</summary>
    public int2 Extent { get; private set; }

    /// <summary>Whether the images can be copied from, as screenshots need: the surface allows transfer-source usage.</summary>
    public bool CanCopyFrom { get; private set; }

    /// <summary>Whether the images can be written by transfer, as the present pass's blit under an output size needs: the surface allows transfer-destination usage.</summary>
    public bool CanTransferTo { get; private set; }

    /// <summary>How many images the swapchain holds.</summary>
    public int ImageCount => _images.Length;

    /// <summary>How many times the swapchain was created, the first time included.</summary>
    public int Generation { get; private set; }

    /// <summary>Whether presents signal fences (<c>swapchain_maintenance1</c>).</summary>
    public bool HasPresentFences => _presentFences;

    /// <summary>Acquires the next image and begins its command buffer; <see langword="false"/> when this Frame draws nothing.</summary>
    /// <remarks>
    /// Waits until the frame slot's previous commands finished, so with FIFO this is where a Frame waits for vsync.
    /// Recreates the swapchain first when it is stale. Returns false while the window is minimised or zero-sized, once
    /// when the swapchain turned out of date, which recreates it next time, and when the window system gave no image, or
    /// kept the last one, for <see cref="GpuDevice.WaitLimit"/>, as it may for a hidden window. Throws once the device is lost.
    /// </remarks>
    /// <param name="frame">The image and the command buffer to record into; begun, with one-time submit.</param>
    [HotPath]
    public bool TryBeginFrame(out SwapchainFrame frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        frame = default;
        if ((Window.Changes & (WindowChanges.Resized | WindowChanges.DisplayChanged)) != 0)
        {
            _stale = true;
        }

        if (Window.IsMinimized || Window.PixelSize.X <= 0 || Window.PixelSize.Y <= 0)
        {
            return false;
        }

        if (_stale)
        {
            _gpu.Step("recreating the swapchain");
        }

        if (_stale && !Recreate())
        {
            return false;
        }

        var slot = _slot;
        var device = _device.Handle;
        ref var table = ref _device.PInvoke;
        _gpu.Step("vkWaitForFences");
        if (!_gpu.WaitForFences(_inFlight.AsSpan(slot, 1), "vkWaitForFences") || !WaitForPresent(slot))
        {
            // Not lost: the window system still holds the slot's last present, so this Frame draws nothing.
            _gpu.ThrowIfLost();
            return false;
        }

        _gpu.Step("vkAcquireNextImageKHR");
        var result = _gpu.Acquire(_handle, _acquired[slot], _inFlight, out var index);
        if (result == VkResult.Timeout)
        {
            // No image for a window nobody sees: this Frame draws nothing, and the next one asks again.
            return false;
        }

        if (result == VkResult.ErrorOutOfDateKHR)
        {
            // The acquire semaphore and fence are unaffected by a failed acquire: the slot is ready to try again.
            _stale = true;
            return false;
        }

        if (result == VkResult.SuboptimalKHR)
        {
            _stale = true;
        }
        else
        {
            _gpu.CheckDevice(result, "vkAcquireNextImageKHR");
        }

        GpuDevice.Check(table.vkResetCommandPool.Invoke(device, _pools[slot], 0), "vkResetCommandPool");
        var begin = new VkCommandBufferBeginInfo { Flags = VkCommandBufferUsageFlags.OneTimeSubmitBit };
        GpuDevice.Check(table.vkBeginCommandBuffer.Invoke(_commands[slot], &begin), "vkBeginCommandBuffer");
        frame = new SwapchainFrame(_commands[slot], _images[index], _views[index], Format, Extent, index, slot);
        BeginParts();
        return true;
    }

    /// <summary>Ends the Frame's command buffer, submits it and presents the image.</summary>
    /// <remarks>The commands must leave the image in <c>PRESENT_SRC_KHR</c>. They start after the image was acquired, at the colour attachment output stage.</remarks>
    /// <param name="frame">What <see cref="TryBeginFrame"/> gave this Frame.</param>
    [HotPath]
    public void EndFrame(in SwapchainFrame frame) => EndFrame(frame, default, 0);

    // Also waits for a timeline semaphore to reach a value (above 0) before any of the Frame's commands run: the transfer queue's
    // uploads, whose ownership the Frame's first commands acquire. A value of 0 waits for nothing more. The number is the Frame's in
    // the log.
    [HotPath]
    internal void EndFrame(in SwapchainFrame frame, VkSemaphore uploads, ulong uploaded, long number = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var slot = frame.Slot;
        var index = frame.ImageIndex;
        ref var table = ref _device.PInvoke;
        GpuDevice.Check(table.vkEndCommandBuffer.Invoke(PartCommands(slot, PartCount - 1)), "vkEndCommandBuffer");

        var waits = stackalloc VkSemaphoreSubmitInfo[2];
        waits[0] = new VkSemaphoreSubmitInfo
        {
            Semaphore = _acquired[slot], StageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
        };
        waits[1] = new VkSemaphoreSubmitInfo { Semaphore = uploads, Value = (nint)uploaded, StageMask = VkPipelineStageFlags2.AllCommandsBit };
        var signal = new VkSemaphoreSubmitInfo { Semaphore = _rendered[index], StageMask = VkPipelineStageFlags2.AllCommandsBit };
        var fence = _inFlight[slot];
        for (var part = 0; part < PartCount; part++)
        {
            // One part, unless this is a careful Frame. The first waits for all of them, and the last tells the present.
            var commands = new VkCommandBufferSubmitInfo { CommandBuffer = PartCommands(slot, part) };
            var submit = new VkSubmitInfo2
            {
                WaitSemaphoreInfoCount = part > 0 ? 0 : uploaded == 0 ? 1 : 2, WaitSemaphoreInfos = waits,
                CommandBufferInfoCount = 1, CommandBufferInfos = &commands,
                SignalSemaphoreInfoCount = part == PartCount - 1 ? 1 : 0, SignalSemaphoreInfos = &signal,
            };
            AnnouncePart(part, number);

            // The fence is reset only here, at the submit that signals it: a Frame that fails before its submit leaves its
            // fence signalled, so no later wait waits for a signal that was never queued (#142).
            _gpu.CheckDevice(table.vkResetFences.Invoke(_device.Handle, 1, &fence), "vkResetFences");
            _gpu.Step("vkQueueSubmit2");
            _gpu.CheckDevice(table.vkQueueSubmit2.Invoke(_gpu.Queue.Handle, 1, &submit, fence), "vkQueueSubmit2");
            WaitForPart(slot, part, number);
        }

        var swapchain = _handle;
        var rendered = _rendered[index];
        var presentFence = _presented[slot];
        var fenceInfo = new VkSwapchainPresentFenceInfoKHR { SwapchainCount = 1, Fences = &presentFence };
        var present = new VkPresentInfoKHR
        {
            Next = _presentFences ? &fenceInfo : null,
            WaitSemaphoreCount = 1, WaitSemaphores = &rendered,
            SwapchainCount = 1, Swapchains = &swapchain, ImageIndices = &index,
        };
        _gpu.Step("vkQueuePresentKHR");
        var result = table.vkQueuePresentKHR.Invoke(_gpu.Queue.Handle, &present);
        _slot = (slot + 1) % FramesInFlight;

        // Out of date still enqueues the present's semaphore wait, so its fence signals too (vkQueuePresentKHR).
        if (result is VkResult.Success or VkResult.SuboptimalKHR or VkResult.ErrorOutOfDateKHR)
        {
            _presentPending[slot] = _presentFences;
            _stale |= result != VkResult.Success;
            return;
        }

        _gpu.CheckDevice(result, "vkQueuePresentKHR");
    }

    /// <summary>Waits for the GPU and the presentation engine, then destroys the swapchain and its window's surface.</summary>
    /// <remarks>The wait has a limit (<see cref="GpuDevice.WaitLimit"/>) and is skipped on a lost device (<see cref="GpuDevice.IsLost"/>), so a crashed run still exits.</remarks>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        WaitForAll();
        DestroyAll();
    }

    // Destroys every object the swapchain made, and the surface it owns; the caller waited for the GPU first.
    private void DestroyAll()
    {
        DestroyImages();
        if (!_handle.IsNull())
        {
            _device.DestroySwapchainKHR(_handle, null);
        }

        for (var i = 0; i < FramesInFlight; i++)
        {
            _device.DestroySemaphore(_acquired[i], null);
            _device.DestroyFence(_inFlight[i], null);
            if (_presentFences)
            {
                _device.DestroyFence(_presented[i], null);
            }

            _device.DestroyCommandPool(_pools[i], null);
        }

        _gpu.Instance.DestroySurfaceKHR(_surface, null);
    }

    // FIFO with VSync; otherwise the first of immediate, mailbox and FIFO the surface offers.
    private VkPresentModeKHR ChoosePresentMode()
    {
        if (_vsync)
        {
            return VkPresentModeKHR.FifoKHR;
        }

        var physical = _gpu.Physical;
        var modes = new VkPresentModeKHR[physical.GetSurfacePresentModesKHR_Count(_surface)];
        physical.GetSurfacePresentModesKHR_Write(_surface, modes);
        return Array.IndexOf(modes, VkPresentModeKHR.ImmediateKHR) >= 0 ? VkPresentModeKHR.ImmediateKHR
            : Array.IndexOf(modes, VkPresentModeKHR.MailboxKHR) >= 0 ? VkPresentModeKHR.MailboxKHR
            : VkPresentModeKHR.FifoKHR;
    }

    // Creates the swapchain anew for the window's size and the surface's formats; false while the size is zero, or the old
    // one's images are still held back.
    private bool Recreate()
    {
        var physical = _gpu.Physical;
        var capabilities = physical.GetSurfaceCapabilitiesKHR(_surface);
        var extent = capabilities.CurrentExtent;
        if (extent.Width == -1)
        {
            // The surface takes the swapchain's size: use the window's pixels, within the surface's limits.
            extent = new VkExtent2D(
                Math.Clamp(Window.PixelSize.X, capabilities.MinImageExtent.Width, capabilities.MaxImageExtent.Width),
                Math.Clamp(Window.PixelSize.Y, capabilities.MinImageExtent.Height, capabilities.MaxImageExtent.Height));
        }

        if (extent.Width <= 0 || extent.Height <= 0)
        {
            Extent = default;
            return false;
        }

        var count = physical.GetSurfaceFormatsKHR_Count(_surface);
        var formats = new VkSurfaceFormatKHR[count];
        physical.GetSurfaceFormatsKHR_Write(_surface, formats);
        var format = SurfaceFormats.Choose(formats, _mode, SurfaceFormats.ThisSystem);
        var present = ChoosePresentMode();

        var images = capabilities.MinImageCount + 1;
        if (capabilities.MaxImageCount > 0)
        {
            images = Math.Min(images, capabilities.MaxImageCount);
        }

        // Transfer source for screenshots, transfer destination for blits; each only where the surface allows it.
        var usage = VkImageUsageFlags.ColorAttachmentBit
            | (capabilities.SupportedUsageFlags & (VkImageUsageFlags.TransferDstBit | VkImageUsageFlags.TransferSrcBit));
        CanCopyFrom = (usage & VkImageUsageFlags.TransferSrcBit) != 0;
        CanTransferTo = (usage & VkImageUsageFlags.TransferDstBit) != 0;
        var alpha = (capabilities.SupportedCompositeAlpha & VkCompositeAlphaFlagsKHR.OpaqueBitKHR) != 0
            ? VkCompositeAlphaFlagsKHR.OpaqueBitKHR
            : (VkCompositeAlphaFlagsKHR)((int)capabilities.SupportedCompositeAlpha & -(int)capabilities.SupportedCompositeAlpha);

        if (!WaitForAll())
        {
            _gpu.ThrowIfLost();
            return false;
        }

        var old = _handle;
        _handle = _device.CreateSwapchainKHR(
            new VkSwapchainCreateInfoKHR
            {
                Surface = _surface,
                MinImageCount = images,
                ImageFormat = format.Format,
                ImageColorSpace = format.ColorSpace,
                ImageExtent = extent,
                ImageArrayLayers = 1,
                ImageUsage = usage,
                ImageSharingMode = VkSharingMode.Exclusive,
                PreTransform = capabilities.CurrentTransform,
                CompositeAlpha = alpha,
                PresentMode = present,
                Clipped = true,
                OldSwapchain = old,
            },
            null);
        DestroyImages();
        if (!old.IsNull())
        {
            _device.DestroySwapchainKHR(old, null);
        }

        CreateImages(format.Format);
        Format = format;
        PresentMode = present;
        Extent = new int2(extent.Width, extent.Height);
        Generation++;
        _stale = false;
        if (format.IsHdr && (_gpu.EnabledFeatures & DeviceFeatures.HdrMetadata) != 0)
        {
            SetHdrMetadata(Window.Display);
        }

        LogCreated(_logger, Extent.X, Extent.Y, format.Format, format.ColorSpace, format.Encoding, _images.Length, present, _presentFences, Generation);
        return true;
    }

    // HDR10 metadata: BT.2020 primaries and D65, peak as max luminance and MaxCLL, paper white as MaxFALL (hdr-output.md).
    private void SetHdrMetadata(in DisplayInfo display)
    {
        var metadata = new VkHdrMetadataEXT
        {
            DisplayPrimaryRed = new VkXYColorEXT { X = 0.708f, Y = 0.292f },
            DisplayPrimaryGreen = new VkXYColorEXT { X = 0.170f, Y = 0.797f },
            DisplayPrimaryBlue = new VkXYColorEXT { X = 0.131f, Y = 0.046f },
            WhitePoint = new VkXYColorEXT { X = 0.3127f, Y = 0.3290f },
            MaxLuminance = display.PeakNits,
            MinLuminance = 0,
            MaxContentLightLevel = display.PeakNits,
            MaxFrameAverageLightLevel = display.PaperWhiteNits,
        };
        var swapchain = _handle;
        _device.PInvoke.vkSetHdrMetadataEXT.Invoke(_device.Handle, 1, &swapchain, &metadata);
    }

    private void CreateImages(VkFormat format)
    {
        var count = _device.GetSwapchainImagesKHR_Count(_handle);
        _images = new VkImage[count];
        _device.GetSwapchainImagesKHR_Write(_handle, _images);
        _views = new VkImageView[count];
        _rendered = new VkSemaphore[count];
        for (var i = 0; i < count; i++)
        {
            _views[i] = _device.CreateImageView(
                new VkImageViewCreateInfo
                {
                    Image = _images[i],
                    ViewType = VkImageViewType._2D,
                    Format = format,
                    SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
                },
                null);
            _rendered[i] = _device.CreateSemaphore(new VkSemaphoreCreateInfo(), null);
        }
    }

    private void DestroyImages()
    {
        foreach (var view in _views)
        {
            _device.DestroyImageView(view, null);
        }

        foreach (var semaphore in _rendered)
        {
            _device.DestroySemaphore(semaphore, null);
        }

        _views = [];
        _rendered = [];
        _images = [];
    }

    // Before the swapchain's images or semaphores go: every submitted Frame finished, and every present let go of its
    // semaphore. False once the device is lost, which ends the waits, as nothing signals on a lost device, and when a present
    // was held back for too long.
    private bool WaitForAll()
    {
        if (!_gpu.WaitForFences(_inFlight, "vkWaitForFences"))
        {
            return false;
        }

        if (_presentFences)
        {
            for (var i = 0; i < FramesInFlight; i++)
            {
                if (!WaitForPresent(i))
                {
                    return false;
                }
            }

            return true;
        }

        // Without present fences nothing says when a present let go of its semaphore: wait for the queue. This wait takes no
        // limit, but the GPU's own work is done by now.
        var result = _device.PInvoke.vkQueueWaitIdle.Invoke(_gpu.Queue.Handle);
        if (result == VkResult.ErrorDeviceLost)
        {
            _gpu.MarkLost("vkQueueWaitIdle");
            return false;
        }

        GpuDevice.Check(result, "vkQueueWaitIdle");
        return true;
    }

    // A present fence must be unsignalled when it is passed again, so wait for the slot's last one and reset it. False
    // once the device is lost, and when the window system held it back for too long.
    private bool WaitForPresent(int slot)
    {
        if (!_presentPending[slot])
        {
            return true;
        }

        if (!_gpu.WaitWithinLimit(_presented.AsSpan(slot, 1), "vkWaitForFences for a present"))
        {
            return false;
        }

        var fence = _presented[slot];
        _gpu.CheckDevice(_device.PInvoke.vkResetFences.Invoke(_device.Handle, 1, &fence), "vkResetFences");
        _presentPending[slot] = false;
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Swapchain {Width}x{Height} {Format}/{ColorSpace}, encoding {Encoding}, {Images} images, present {PresentMode}, present fences {PresentFences} (creation {Generation})")]
    private static partial void LogCreated(
        ILogger logger, int width, int height, VkFormat format, VkColorSpaceKHR colorSpace, OutputEncoding encoding, int images, VkPresentModeKHR presentMode, bool presentFences, int generation);
}

/// <summary>One Frame's swapchain image and the command buffer that draws it, from <see cref="Swapchain.TryBeginFrame"/>.</summary>
/// <param name="Commands">The frame slot's primary command buffer, begun.</param>
/// <param name="Image">The acquired image, in an undefined layout.</param>
/// <param name="View">A 2D colour view of <paramref name="Image"/>.</param>
/// <param name="Format">The image's format and colour space, and how to encode into it.</param>
/// <param name="Extent">The image's size in pixels.</param>
/// <param name="ImageIndex">The image's index in the swapchain.</param>
/// <param name="Slot">The frame slot, 0 or 1: which per-frame resources are free to reuse.</param>
public readonly record struct SwapchainFrame(
    VkCommandBuffer Commands, VkImage Image, VkImageView View, SurfaceFormatChoice Format, int2 Extent, int ImageIndex, int Slot);
