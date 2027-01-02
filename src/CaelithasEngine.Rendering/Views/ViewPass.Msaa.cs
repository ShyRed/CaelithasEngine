using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;

namespace CaelithasEngine.Rendering.Views;

// MSAA in the Views pass (RenderingSettings.Msaa, docs/design/foliage.md#msaa): with more than one sample per pixel the
// pass draws into its own multisampled colour and depth, which it owns outside the render graph, and resolves them into
// the graph's Scene Target and depth target, so every later pass, the sky, Glare, bloom and the exposure histogram,
// reads one sample as before. Depth, stencil and the thin G-buffer resolve at a View's last pre-pass scope, so GTAO
// reads them before the shading, which writes neither; colour resolves at the shading scope, a View's last. The
// G-buffer's integer targets resolve sample 0, as the stencil does, and motion averages. The Hi-Z pyramid reads the
// multisampled depth itself, every sample, so it stays conservative. The depth resolve keeps the nearest sample (MAX
// under reversed-Z) where the device offers it, so a pixel a surface covers only part of keeps that surface's depth,
// which the sky's composite hazes it by; sample 0 otherwise. The share of the pixel the surface covers is the Scene
// Target's alpha: the scene clears to 0 under an Atmosphere and every surface writes 1, so the resolve averages it.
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
    private VkImageView _msaaDepthSamples;
    private VmaAllocation _msaaDepthMemory;
    private VkImage _msaaNormals;
    private VkImageView _msaaNormalsView;
    private VmaAllocation _msaaNormalsMemory;
    private VkImage _msaaMaterials;
    private VkImageView _msaaMaterialsView;
    private VmaAllocation _msaaMaterialsMemory;
    private VkImage _msaaMotion;
    private VkImageView _msaaMotionView;
    private VmaAllocation _msaaMotionMemory;
    private int2 _msaaSize;

    // How many samples the Views keep this Frame.
    internal int Samples => (int)_samples;

    // Which depth sample a multisampled pixel resolves to: "nearest", or "sample 0" where the device has no MAX resolve.
    internal string DepthResolve => _depthResolve == VkResolveModeFlags.MaxBit ? "nearest" : "sample 0";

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
        var offered = limits.FramebufferColorSampleCounts & limits.FramebufferDepthSampleCounts & limits.FramebufferStencilSampleCounts
            & limits.SampledImageDepthSampleCounts;
        offered &= FormatSamples(_sceneFormat, VkImageUsageFlags.ColorAttachmentBit)
            & FormatSamples(DepthFormat, VkImageUsageFlags.DepthStencilAttachmentBit | VkImageUsageFlags.SampledBit)
            & FormatSamples(ThinGBuffer.NormalFormat, VkImageUsageFlags.ColorAttachmentBit)
            & FormatSamples(ThinGBuffer.MaterialFormat, VkImageUsageFlags.ColorAttachmentBit)
            & FormatSamples(ThinGBuffer.MotionFormat, VkImageUsageFlags.ColorAttachmentBit);
        _offeredSamples = offered;

        var resolve = new VkPhysicalDeviceDepthStencilResolveProperties();
        var properties = new VkPhysicalDeviceProperties2 { Next = &resolve };
        _gpu.Physical.PInvoke.vkGetPhysicalDeviceProperties2.Invoke(_gpu.Physical.Handle, &properties);

        // The stencil resolves sample 0, so a depth mode of its own needs independent resolves.
        _depthResolve = (resolve.SupportedDepthResolveModes & VkResolveModeFlags.MaxBit) != 0 && resolve.IndependentResolve
            ? VkResolveModeFlags.MaxBit
            : VkResolveModeFlags.SampleZeroBit;
    }

    private VkSampleCountFlags FormatSamples(VkFormat format, VkImageUsageFlags usage)
    {
        var properties = default(VkImageFormatProperties);
        var result = _gpu.Physical.PInvoke.vkGetPhysicalDeviceImageFormatProperties.Invoke(
            _gpu.Physical.Handle, format, VkImageType._2D, VkImageTiling.Optimal, usage, default, &properties);
        return result == VkResult.Success ? properties.SampleCounts : VkSampleCountFlags._1Bit;
    }

    // The samples a setting gets on this device: its own, or the nearest other count the device offers, 4 before 2 for 2
    // (lavapipe offers no 2), 1 only when it offers neither.
    private VkSampleCountFlags SamplesFor(Msaa msaa) => msaa switch
    {
        Msaa.X4 => Offered(VkSampleCountFlags._4Bit, VkSampleCountFlags._2Bit),
        Msaa.X2 => Offered(VkSampleCountFlags._2Bit, VkSampleCountFlags._4Bit),
        _ => VkSampleCountFlags._1Bit,
    };

    private VkSampleCountFlags Offered(VkSampleCountFlags first, VkSampleCountFlags second) =>
        (_offeredSamples & first) != 0 ? first : (_offeredSamples & second) != 0 ? second : VkSampleCountFlags._1Bit;

    // Before recording: a change of setting rebuilds every pipeline that draws into the Views' targets once, after
    // the device goes idle. Allocates nothing on a steady Frame.
    [HotPath]
    private void PrepareMultisampling()
    {
        var samples = SamplesFor(_content.Msaa);
        if (samples != _samples || _content.PlainImpostors != _plainImpostors)
        {
            _gpu.WaitIdle();
            RemakePipelines(samples, _content.PlainImpostors);
            DestroyMultisampled();
        }

        // A terrain added later starts single-sampled; until a Frame records with it, its pipelines are unused.
        _content.Terrain?.UseSamples(_cache, samples);
        _content.Terrain?.UseHexTiling(_cache, _content.HexTiling);
        _content.Terrain?.UseClasses(_cache);
        _content.Terrain?.UseFineLight(_cache, _content.FineLight);
        _content.Grass?.UseSamples(_cache, samples);
    }

    private void RemakePipelines(VkSampleCountFlags samples, bool plainImpostors)
    {
        DestroyDrawPipelines();
        DestroyImpostorPipelines();
        (_samples, _plainImpostors) = (samples, plainImpostors);
        CreateDrawPipelines();
        CreateImpostorPipelines();
        _edges!.UseSamples(_cache, samples);
    }

    // For tests (Renderer.MakeEveryPipeline): the posed meshes', and those of the other samples per pixel and the other kind of Impostors, before what is set.
    internal void MakeEveryPipeline(CompiledShader posing)
    {
        AddPosing(posing);
        _behind ??= new SceneBehind(_gpu, ClearWaterShaders!.Value.Behind, _cache);
        var (samples, plain) = (_samples, _plainImpostors);
        RemakePipelines(SamplesFor(samples == VkSampleCountFlags._1Bit ? Msaa.X4 : Msaa.Off), !plain);
        RemakePipelines(samples, plain);
    }

    // While recording: the multisampled targets at the Scene Target's size, made again when it or the samples change,
    // after the device goes idle if older ones were in use. Allocates nothing on a steady Frame.
    [HotPath]
    private void MatchMultisampled(int2 target)
    {
        if (!Multisampled || target.X <= 0 || target.Y <= 0 || (target == _msaaSize && !_msaaColor.IsNull()))
        {
            return;
        }

        if (!_msaaColor.IsNull())
        {
            _gpu.WaitIdle();
            DestroyMultisampled();
        }

        (_msaaColor, _msaaColorView, _msaaColorMemory) = CreateMultisampled(_sceneFormat, VkImageUsageFlags.ColorAttachmentBit, VkImageAspectFlags.ColorBit, target);
        (_msaaDepth, _msaaDepthView, _msaaDepthMemory) = CreateMultisampled(
            DepthFormat, VkImageUsageFlags.DepthStencilAttachmentBit | VkImageUsageFlags.SampledBit, DepthAspects, target);
        _msaaDepthSamples = CreateView(_msaaDepth, DepthFormat, VkImageAspectFlags.DepthBit);
        (_msaaNormals, _msaaNormalsView, _msaaNormalsMemory) = CreateMultisampled(ThinGBuffer.NormalFormat, VkImageUsageFlags.ColorAttachmentBit, VkImageAspectFlags.ColorBit, target);
        (_msaaMaterials, _msaaMaterialsView, _msaaMaterialsMemory) = CreateMultisampled(ThinGBuffer.MaterialFormat, VkImageUsageFlags.ColorAttachmentBit, VkImageAspectFlags.ColorBit, target);
        (_msaaMotion, _msaaMotionView, _msaaMotionMemory) = CreateMultisampled(ThinGBuffer.MotionFormat, VkImageUsageFlags.ColorAttachmentBit, VkImageAspectFlags.ColorBit, target);
        _msaaSize = target;
        BindSamples();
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
        return (image, CreateView(image, format, aspect), memory);
    }

    private VkImageView CreateView(VkImage image, VkFormat format, VkImageAspectFlags aspect) => _device.CreateImageView(
        new VkImageViewCreateInfo
        {
            Image = image,
            ViewType = VkImageViewType._2D,
            Format = format,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = aspect, LevelCount = 1, LayerCount = 1 },
        },
        null);

    private void DestroyMultisampled()
    {
        if (_msaaColor.IsNull())
        {
            return;
        }

        _device.DestroyImageView(_msaaColorView, null);
        _gpu.Allocator.DestroyImage(_msaaColor, _msaaColorMemory);
        _device.DestroyImageView(_msaaDepthView, null);
        _device.DestroyImageView(_msaaDepthSamples, null);
        _gpu.Allocator.DestroyImage(_msaaDepth, _msaaDepthMemory);
        _device.DestroyImageView(_msaaNormalsView, null);
        _gpu.Allocator.DestroyImage(_msaaNormals, _msaaNormalsMemory);
        _device.DestroyImageView(_msaaMaterialsView, null);
        _gpu.Allocator.DestroyImage(_msaaMaterials, _msaaMaterialsMemory);
        _device.DestroyImageView(_msaaMotionView, null);
        _gpu.Allocator.DestroyImage(_msaaMotion, _msaaMotionMemory);
        _msaaMotion = default;
        _msaaMotionView = default;
        _msaaNormals = default;
        _msaaNormalsView = default;
        _msaaMaterials = default;
        _msaaMaterialsView = default;
        _msaaColor = default;
        _msaaDepth = default;
        _msaaColorView = default;
        _msaaDepthView = default;
        _msaaDepthSamples = default;
        _msaaSize = default;
    }

    // The attachments of a multisampled Frame: drawn into the pass's own targets, resolving into the graph's depth target,
    // the Scene Target and the thin G-buffer when a scope sets its resolves (BeginPrepass, BeginShading).
    private void Multisample(
        ref VkRenderingAttachmentInfo color, ref VkRenderingAttachmentInfo depth, ref VkRenderingAttachmentInfo stencil, VkRenderingAttachmentInfo* gbuffer, float4 clear)
    {
        for (var i = 0; i < ThinGBuffer.Targets; i++)
        {
            gbuffer[i].ResolveImageView = gbuffer[i].ImageView;
            gbuffer[i].ResolveImageLayout = VkImageLayout.ColorAttachmentOptimal;
            gbuffer[i].ImageView = i == 0 ? _msaaNormalsView : i == 1 ? _msaaMaterialsView : _msaaMotionView;
        }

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
        depth.ImageView = _msaaDepthView;
        stencil = depth;
    }

    // A pre-pass scope's resolves under MSAA, at the View's last pre-pass scope: the G-buffer's, sample 0 for the integer
    // targets and the average for motion, the only resolve Vulkan has for a float target; the stencil's, sample 0; and
    // depth's, which GTAO, its lines and the passes after read. None before, as the pyramid reads the multisampled depth
    // itself.
    private void SetPrepassResolves(in ViewTarget target, bool last)
    {
        target.GBuffer[0].ResolveMode = last ? VkResolveModeFlags.SampleZeroBit : VkResolveModeFlags.None;
        target.GBuffer[1].ResolveMode = target.GBuffer[0].ResolveMode;
        target.GBuffer[2].ResolveMode = last ? VkResolveModeFlags.AverageBit : VkResolveModeFlags.None;
        target.DepthAttachment->ResolveMode = last ? _depthResolve : VkResolveModeFlags.None;
        target.StencilAttachment->ResolveMode = last ? VkResolveModeFlags.SampleZeroBit : VkResolveModeFlags.None;
    }

    // The shading scope's resolves under MSAA: colour's only, as the shading writes no depth or stencil.
    private static void SetResolves(in ViewTarget target)
    {
        target.Color->ResolveMode = VkResolveModeFlags.AverageBit;
        target.DepthAttachment->ResolveMode = VkResolveModeFlags.None;
        target.StencilAttachment->ResolveMode = VkResolveModeFlags.None;
    }

    // Before a multisampled Frame's first scope: its targets start undefined, as the first scope clears them, after the
    // last Frame's draws, resolves and pyramid reads; the graph's depth target, already an attachment, waits for the graph's barrier
    // before the resolves write it in the colour output stage.
    [HotPath]
    private void RecordMultisampledStart(VkCommandBuffer commands, VkImage resolved)
    {
        var barriers = stackalloc VkImageMemoryBarrier2[6];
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
            SrcStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit | VkPipelineStageFlags2.ColorAttachmentOutputBit
                | VkPipelineStageFlags2.ComputeShaderBit,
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
        barriers[3] = barriers[0] with { Image = _msaaNormals };
        barriers[4] = barriers[0] with { Image = _msaaMaterials };
        barriers[5] = barriers[0] with { Image = _msaaMotion };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 6, ImageMemoryBarriers = barriers };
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
