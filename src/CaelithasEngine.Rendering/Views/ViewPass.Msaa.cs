using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;

namespace CaelithasEngine.Rendering.Views;

// MSAA in the Views pass (RenderingSettings.Msaa, docs/design/foliage.md#msaa): with more than one sample per pixel the
// pass draws into its own multisampled colour and depth, which it owns outside the render graph, and resolves them into
// the graph's Scene Target and depth target, so every later pass, the sky, Glare, bloom and the exposure histogram,
// reads one sample as before. Depth resolves at the end of every rendering scope, as the Hi-Z pyramid and the Anime
// lines read it between scopes; colour only at a View's last scope and after its lines. The depth resolve keeps the
// farthest sample (MIN under reversed-Z) where the device offers it, so the pyramid stays conservative and a pixel the
// sky shows through counts as sky; sample 0 otherwise.
internal sealed unsafe partial class ViewPass
{
    private VkSampleCountFlags _samples = VkSampleCountFlags._1Bit;
    private VkSampleCountFlags _offeredSamples;
    private VkResolveModeFlags _depthResolve = VkResolveModeFlags.SampleZeroBit;
    private VkImage _msaaColor;
    private VkImageView _msaaColorView;
    private VmaAllocation _msaaColorMemory;
    private VkImage _msaaDepth;
    private VkImageView _msaaDepthView;
    private VmaAllocation _msaaDepthMemory;
    private int2 _msaaSize;

    // How many samples the Views keep this Frame.
    internal int Samples => (int)_samples;

    // Seconds into the wind's period to sway at, in place of the clock's, for a golden; null for the clock.
    internal double? WindSeconds
    {
        get => _content.WindSeconds;
        set => _content.WindSeconds = value;
    }

    private bool Multisampled => _samples != VkSampleCountFlags._1Bit;

    // The sample counts both targets offer as attachments, and the depth resolve mode.
    private void CreateMultisampling()
    {
        var limits = _gpu.Physical.GetProperties().Limits;
        var offered = limits.FramebufferColorSampleCounts & limits.FramebufferDepthSampleCounts & limits.FramebufferStencilSampleCounts;
        offered &= FormatSamples(_sceneFormat, VkImageUsageFlags.ColorAttachmentBit) & FormatSamples(DepthFormat, VkImageUsageFlags.DepthStencilAttachmentBit);
        _offeredSamples = offered;

        var resolve = new VkPhysicalDeviceDepthStencilResolveProperties();
        var properties = new VkPhysicalDeviceProperties2 { Next = &resolve };
        _gpu.Physical.PInvoke.vkGetPhysicalDeviceProperties2.Invoke(_gpu.Physical.Handle, &properties);

        // The stencil resolves sample 0, so a depth mode of its own needs independent resolves.
        _depthResolve = (resolve.SupportedDepthResolveModes & VkResolveModeFlags.MinBit) != 0 && resolve.IndependentResolve
            ? VkResolveModeFlags.MinBit
            : VkResolveModeFlags.SampleZeroBit;
    }

    private VkSampleCountFlags FormatSamples(VkFormat format, VkImageUsageFlags usage)
    {
        var properties = default(VkImageFormatProperties);
        var result = _gpu.Physical.PInvoke.vkGetPhysicalDeviceImageFormatProperties.Invoke(
            _gpu.Physical.Handle, format, VkImageType._2D, VkImageTiling.Optimal, usage, default, &properties);
        return result == VkResult.Success ? properties.SampleCounts : VkSampleCountFlags._1Bit;
    }

    // The samples a setting gets on this device: the most it offers up to the setting's.
    private VkSampleCountFlags SamplesFor(Msaa msaa)
    {
        var wanted = msaa switch
        {
            Msaa.X4 => VkSampleCountFlags._4Bit,
            Msaa.X2 => VkSampleCountFlags._2Bit,
            _ => VkSampleCountFlags._1Bit,
        };
        while (wanted > VkSampleCountFlags._1Bit && (_offeredSamples & wanted) == 0)
        {
            wanted = (VkSampleCountFlags)((int)wanted >> 1);
        }

        return wanted;
    }

    // Before recording: a change of setting rebuilds every pipeline that draws into the Views' targets once, after
    // the device goes idle; a change of size or samples makes the multisampled targets again. Neither allocates on a
    // steady Frame.
    [HotPath]
    private void PrepareMultisampling(int2 target)
    {
        var samples = SamplesFor(_content.Msaa);
        if (samples != _samples)
        {
            _device.WaitIdle();
            DestroyDrawPipelines();
            DestroyImpostorPipelines();
            _samples = samples;
            CreateDrawPipelines();
            CreateImpostorPipelines();
            _edges!.UseSamples(_cache, samples);
            DestroyMultisampled();
        }

        // A terrain added later starts single-sampled; until a Frame records with it, its pipelines are unused.
        _content.Terrain?.UseSamples(_cache, samples);
        if (!Multisampled || target.X <= 0 || target.Y <= 0 || (target == _msaaSize && !_msaaColor.IsNull()))
        {
            return;
        }

        if (!_msaaColor.IsNull())
        {
            _device.WaitIdle();
            DestroyMultisampled();
        }

        (_msaaColor, _msaaColorView, _msaaColorMemory) = CreateMultisampled(_sceneFormat, VkImageUsageFlags.ColorAttachmentBit, VkImageAspectFlags.ColorBit, target);
        (_msaaDepth, _msaaDepthView, _msaaDepthMemory) = CreateMultisampled(DepthFormat, VkImageUsageFlags.DepthStencilAttachmentBit, DepthAspects, target);
        _msaaSize = target;
    }

    private (VkImage Image, VkImageView View, VmaAllocation Memory) CreateMultisampled(VkFormat format, VkImageUsageFlags usage, VkImageAspectFlags aspect, int2 size)
    {
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = format,
            Extent = new VkExtent3D(size.X, size.Y, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = _samples,
            Tiling = VkImageTiling.Optimal,
            Usage = usage,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto, Flags = VmaAllocationCreateFlags.DedicatedMemoryBit };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        var view = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType._2D,
                Format = format,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = aspect, LevelCount = 1, LayerCount = 1 },
            },
            null);
        return (image, view, memory);
    }

    private void DestroyMultisampled()
    {
        if (_msaaColor.IsNull())
        {
            return;
        }

        _device.DestroyImageView(_msaaColorView, null);
        _gpu.Allocator.DestroyImage(_msaaColor, _msaaColorMemory);
        _device.DestroyImageView(_msaaDepthView, null);
        _gpu.Allocator.DestroyImage(_msaaDepth, _msaaDepthMemory);
        _msaaColor = default;
        _msaaDepth = default;
        _msaaColorView = default;
        _msaaDepthView = default;
        _msaaSize = default;
    }

    // The attachments of a multisampled Frame: drawn into the pass's own targets, depth and stencil resolving into the
    // graph's depth target at every scope's end, colour into the Scene Target when a scope sets its resolve.
    private void Multisample(ref VkRenderingAttachmentInfo color, ref VkRenderingAttachmentInfo depth, ref VkRenderingAttachmentInfo stencil, float4 clear)
    {
        color.ResolveImageView = color.ImageView;
        color.ResolveImageLayout = VkImageLayout.ColorAttachmentOptimal;
        color.ImageView = _msaaColorView;
        color.LoadOp = VkAttachmentLoadOp.Clear;
        color.StoreOp = VkAttachmentStoreOp.Store;
        color.ClearValue.Color.Float32[0] = clear.X;
        color.ClearValue.Color.Float32[1] = clear.Y;
        color.ClearValue.Color.Float32[2] = clear.Z;
        color.ClearValue.Color.Float32[3] = clear.W;
        depth.ResolveImageView = depth.ImageView;
        depth.ResolveImageLayout = VkImageLayout.DepthStencilAttachmentOptimal;
        depth.ResolveMode = _depthResolve;
        depth.ImageView = _msaaDepthView;
        stencil = depth;
        stencil.ResolveMode = VkResolveModeFlags.SampleZeroBit;
    }

    // Before a multisampled Frame's first scope: its targets start undefined, as the first scope clears them, after the
    // last Frame's draws and resolves; the graph's depth target, already an attachment, waits for the graph's barrier
    // before the resolves write it in the colour output stage.
    [HotPath]
    private void RecordMultisampledStart(VkCommandBuffer commands, VkImage resolved)
    {
        var barriers = stackalloc VkImageMemoryBarrier2[3];
        barriers[0] = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
            SrcAccessMask = VkAccessFlags2.ColorAttachmentWriteBit,
            DstStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
            DstAccessMask = VkAccessFlags2.ColorAttachmentReadBit | VkAccessFlags2.ColorAttachmentWriteBit,
            OldLayout = VkImageLayout.Undefined,
            NewLayout = VkImageLayout.ColorAttachmentOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = _msaaColor,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
        };
        barriers[1] = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit | VkPipelineStageFlags2.ColorAttachmentOutputBit,
            SrcAccessMask = VkAccessFlags2.DepthStencilAttachmentWriteBit,
            DstStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit,
            DstAccessMask = VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit,
            OldLayout = VkImageLayout.Undefined,
            NewLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = _msaaDepth,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = DepthAspects, LevelCount = 1, LayerCount = 1 },
        };
        barriers[2] = ResolvedDepth(
            resolved,
            VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit, VkAccessFlags2.DepthStencilAttachmentWriteBit,
            VkPipelineStageFlags2.ColorAttachmentOutputBit, VkAccessFlags2.ColorAttachmentWriteBit);
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 3, ImageMemoryBarriers = barriers };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    // After a multisampled Frame's last scope: the resolves' writes of the depth target as the depth writes the graph
    // takes the Views pass to have made, so its barrier to the next reader covers them.
    [HotPath]
    private void RecordMultisampledEnd(VkCommandBuffer commands, VkImage resolved)
    {
        var barrier = ResolvedDepth(
            resolved,
            VkPipelineStageFlags2.ColorAttachmentOutputBit, VkAccessFlags2.ColorAttachmentWriteBit,
            VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit,
            VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit);
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    private static VkImageMemoryBarrier2 ResolvedDepth(
        VkImage resolved, VkPipelineStageFlags2 srcStage, VkAccessFlags2 srcAccess, VkPipelineStageFlags2 dstStage, VkAccessFlags2 dstAccess) => new()
    {
        SrcStageMask = srcStage,
        SrcAccessMask = srcAccess,
        DstStageMask = dstStage,
        DstAccessMask = dstAccess,
        OldLayout = VkImageLayout.DepthStencilAttachmentOptimal,
        NewLayout = VkImageLayout.DepthStencilAttachmentOptimal,
        SrcQueueFamilyIndex = -1,
        DstQueueFamilyIndex = -1,
        Image = resolved,
        SubresourceRange = new VkImageSubresourceRange { AspectMask = DepthAspects, LevelCount = 1, LayerCount = 1 },
    };
}
