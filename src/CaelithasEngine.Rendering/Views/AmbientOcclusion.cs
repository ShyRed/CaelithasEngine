using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Views;

// GTAO at half resolution (engine/shaders/gtao.slang, a port of XeGTAO), recorded per View between its depth pre-pass
// and its shading, from the pre-pass's depth and normals; the shading then reads it at its own pixel (ambient.slang's
// occlusionAt), keeping a texel only where its depth matches. docs/design/sky-ambient.md gives the reasons.
// Three passes per View: the depth MIPs (half-resolution view depth and three coarser levels), the main pass, and a
// depth-aware blur into the result the receivers' set names. A View's shading reads it before a later View's passes
// write over it, so one set of images serves every View. They live outside the graph, in GENERAL, sized to half the
// Scene Target; a new size waits for the GPU to idle, as the multisampled targets do. Owned by the main thread.
internal sealed unsafe class AmbientOcclusion : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/gtao.slang", "gtaoDepth", "gtaoMain", "gtaoDenoise");

    public const int DepthMips = 4;

    // XeGTAO's defaults: the radius in metres times its multiplier, the falloff share, the final power and the depth
    // MIP offset (XeGTAO.h; docs/research/sky-ambient-sources.md).
    public const float EffectRadius = 0.5f * 1.457f;
    public const float FalloffRange = 0.615f;
    public const float FinalValuePower = 2.2f;
    public const float DepthMipOffset = 3.30f;

    // The blur's reach in half-resolution texels on each side: 5 x 5 without TAA, 3 x 3 under it.
    public const uint DenoiseRadius = 2;
    public const uint TemporalDenoiseRadius = 1;

    private const VkFormat DepthFormat = VkFormat.R32SFloat;
    private const VkFormat PackedFormat = VkFormat.R32UInt;
    private const int Bindings = 6;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly VkShaderModule _module;
    private readonly VkSampler _nearest;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet[] _sets = new VkDescriptorSet[Swapchain.FramesInFlight];
    private readonly VkImageView[] _setDepth = new VkImageView[Swapchain.FramesInFlight];
    private readonly VkImageView[] _setNormals = new VkImageView[Swapchain.FramesInFlight];
    private readonly int[] _setGeneration = new int[Swapchain.FramesInFlight];
    private readonly VkPipeline _depthPipeline;
    private readonly VkPipeline _mainPipeline;
    private readonly VkPipeline _denoisePipeline;
    private readonly VkImageView[] _depthMips = new VkImageView[DepthMips];
    private Image _depth;
    private Image _result;
    private Image _working;
    private int _generation;
    private bool _fresh;

    public AmbientOcclusion(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's GTAO shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"gtao.slang's push constants take {shader.Layout.PushConstantBytes} bytes and AmbientOcclusion.Push {sizeof(Push)}: make the two layouts match.");
        }

        _gpu = gpu;
        _device = gpu.Device;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        fixed (byte* code = shader.Spirv.Span)
        {
            var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
            VkShaderModule module;
            GpuDevice.Check(table.vkCreateShaderModule.Invoke(handle, &info, null, &module), "vkCreateShaderModule");
            _module = module;
        }

        var samplerInfo = new VkSamplerCreateInfo
        {
            MagFilter = VkFilter.Nearest,
            MinFilter = VkFilter.Nearest,
            MipmapMode = VkSamplerMipmapMode.Nearest,
            AddressModeU = VkSamplerAddressMode.ClampToEdge,
            AddressModeV = VkSamplerAddressMode.ClampToEdge,
            AddressModeW = VkSamplerAddressMode.ClampToEdge,
            MaxLod = DepthMips,
        };
        VkSampler sampler;
        GpuDevice.Check(table.vkCreateSampler.Invoke(handle, &samplerInfo, null, &sampler), "vkCreateSampler");
        _nearest = sampler;

        // 0: the depth target; 1: the depth MIPs to write, one each; 2: the same to read; 3: the main pass's result; 4: the
        // blurred result; 5: the thin G-buffer's normals.
        var bindings = stackalloc VkDescriptorSetLayoutBinding[Bindings];
        for (var i = 0; i < Bindings; i++)
        {
            bindings[i] = new VkDescriptorSetLayoutBinding
            {
                Binding = i,
                DescriptorType = i switch
                {
                    0 or 2 => VkDescriptorType.CombinedImageSampler,
                    5 => VkDescriptorType.SampledImage,
                    _ => VkDescriptorType.StorageImage,
                },
                DescriptorCount = i == 1 ? DepthMips : 1,
                StageFlags = VkShaderStageFlags.ComputeBit,
            };
        }

        var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = Bindings, Bindings = bindings };
        VkDescriptorSetLayout setLayout;
        GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        _setLayout = setLayout;

        var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit, Size = (Brutal.ByteSize32)sizeof(Push) };
        var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _layout = layout;

        var sizes = stackalloc VkDescriptorPoolSize[3];
        sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = 2 * _sets.Length };
        sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = (DepthMips + 2) * _sets.Length };
        sizes[2] = new VkDescriptorPoolSize { Type = VkDescriptorType.SampledImage, DescriptorCount = _sets.Length };
        var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = _sets.Length, PoolSizeCount = 3, PoolSizes = sizes };
        VkDescriptorPool pool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        _pool = pool;
        var layouts = stackalloc VkDescriptorSetLayout[_sets.Length];
        for (var i = 0; i < _sets.Length; i++)
        {
            layouts[i] = setLayout;
        }

        var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = _sets.Length, SetLayouts = layouts };
        fixed (VkDescriptorSet* sets = _sets)
        {
            GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, sets), "vkAllocateDescriptorSets");
        }

        _depthPipeline = CreatePipeline(cache, "gtaoDepth\0"u8);
        _mainPipeline = CreatePipeline(cache, "gtaoMain\0"u8);
        _denoisePipeline = CreatePipeline(cache, "gtaoDenoise\0"u8);
        Create(new int2(1, 1));
    }

    // The half-resolution images' size.
    public int2 Size { get; private set; }

    // What the receivers' set names: the blurred result and its view depth, every mip (they read mip 0).
    public VkImageView Result => _result.View;

    public VkImageView Depth => _depth.View;

    public VkSampler Sampler => _nearest;

    // Half the Scene Target's size, rounded up.
    public static int2 HalfOf(int2 target) => new((target.X + 1) / 2, (target.Y + 1) / 2);

    // Bumped each time the images are made, so a descriptor set naming the old ones is rewritten even when the driver
    // hands the new views the old handles.
    public int Generation => _generation;

    // In the cull pass, before the Views pass binds the receivers' set: images for this Scene Target. A new size waits
    // for the Frames in flight.
    public void Match(int2 target)
    {
        var size = HalfOf(target);
        if (size == Size || size.X <= 0 || size.Y <= 0)
        {
            return;
        }

        _gpu.WaitIdle();
        Destroy();
        Create(size);
    }

    // Before the receivers' set is first read: the images in GENERAL, cleared, the depth to 0, which no point matches,
    // so a View whose GTAO is off this Frame reads defined texels it then ignores.
    [HotPath]
    public void EnsureReady(VkCommandBuffer commands)
    {
        if (!_fresh)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        var barriers = stackalloc VkImageMemoryBarrier2[3];
        barriers[0] = ToGeneral(_working.Handle, 1, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit);
        barriers[1] = ToGeneral(_depth.Handle, DepthMips, VkPipelineStageFlags2.ClearBit, VkAccessFlags2.TransferWriteBit);
        barriers[2] = ToGeneral(_result.Handle, 1, VkPipelineStageFlags2.ClearBit, VkAccessFlags2.TransferWriteBit);
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 3, ImageMemoryBarriers = barriers };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        var clear = default(VkClearColorValue);
        var depthRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = DepthMips, LayerCount = 1 };
        var resultRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 };
        table.vkCmdClearColorImage.Invoke(commands, _depth.Handle, VkImageLayout.General, &clear, 1, &depthRange);
        table.vkCmdClearColorImage.Invoke(commands, _result.Handle, VkImageLayout.General, &clear, 1, &resultRange);
        var cleared = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ClearBit,
            SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit,
        };
        dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &cleared };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        _fresh = false;
    }

    // In the Views pass, between a View's depth pre-pass and its shading: the depth target from attachment to read-only
    // and the normal target from attachment to sampled, and back, around the three passes over this View's area. Under
    // MSAA both are the resolved targets, which the pre-pass's last scope wrote in the colour output stage.
    [HotPath]
    public void Record(
        VkCommandBuffer commands, int slot, VkImage depthImage, VkImageView depthView, VkImage normalsImage, VkImageView normalsView, bool resolved,
        in OcclusionView view, OcclusionQuality quality)
    {
        if (quality == OcclusionQuality.Off)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        var set = SetFor(slot, depthView, normalsView);
        var images = stackalloc VkImageMemoryBarrier2[2];
        images[0] = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit | (resolved ? VkPipelineStageFlags2.ColorAttachmentOutputBit : 0),
            SrcAccessMask = VkAccessFlags2.DepthStencilAttachmentWriteBit | (resolved ? VkAccessFlags2.ColorAttachmentWriteBit : 0),
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            NewLayout = VkImageLayout.DepthStencilReadOnlyOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = depthImage,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = ViewPass.DepthAspects, LevelCount = 1, LayerCount = 1 },
        };
        images[1] = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
            SrcAccessMask = VkAccessFlags2.ColorAttachmentWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.ColorAttachmentOptimal,
            NewLayout = VkImageLayout.ShaderReadOnlyOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = normalsImage,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
        };

        // The images this run writes: an earlier View's shading read them, and an earlier run wrote them.
        var readers = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderSampledReadBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &readers, ImageMemoryBarrierCount = 2, ImageMemoryBarriers = images };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);

        var (slices, steps) = SlicesAndSteps(quality, view.Phase >= 0);
        var push = PushFor(view, slices, steps);
        table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(Push), &push);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _depthPipeline);
        var first = view.Area.X / 8;
        var last = (view.Area.X + view.Area.Z + 7) / 8;
        var top = view.Area.Y / 8;
        var bottom = (view.Area.Y + view.Area.W + 7) / 8;
        table.vkCmdDispatch.Invoke(commands, last - first, bottom - top, 1);
        PassBarrier(commands);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _mainPipeline);
        table.vkCmdDispatch.Invoke(commands, (view.Area.Z + 7) / 8, (view.Area.W + 7) / 8, 1);
        PassBarrier(commands);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _denoisePipeline);
        table.vkCmdDispatch.Invoke(commands, (view.Area.Z + 7) / 8, (view.Area.W + 7) / 8, 1);

        // Back for the shading's depth test, the next View's pre-pass and, under MSAA, its resolves into both targets.
        images[0] = images[0] with
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.None,
            DstStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit | (resolved ? VkPipelineStageFlags2.ColorAttachmentOutputBit : 0),
            DstAccessMask = VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit | (resolved ? VkAccessFlags2.ColorAttachmentWriteBit : 0),
            OldLayout = VkImageLayout.DepthStencilReadOnlyOptimal,
            NewLayout = VkImageLayout.DepthStencilAttachmentOptimal,
        };
        images[1] = images[1] with
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.None,
            DstStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
            DstAccessMask = VkAccessFlags2.ColorAttachmentReadBit | VkAccessFlags2.ColorAttachmentWriteBit,
            OldLayout = VkImageLayout.ShaderReadOnlyOptimal,
            NewLayout = VkImageLayout.ColorAttachmentOptimal,
        };
        var done = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.FragmentShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
        };
        dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &done, ImageMemoryBarrierCount = 2, ImageMemoryBarriers = images };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    public void Dispose()
    {
        Destroy();
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        table.vkDestroyPipeline.Invoke(handle, _depthPipeline, null);
        table.vkDestroyPipeline.Invoke(handle, _mainPipeline, null);
        table.vkDestroyPipeline.Invoke(handle, _denoisePipeline, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroySampler.Invoke(handle, _nearest, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    // One pass's writes before the next pass's reads.
    private void PassBarrier(VkCommandBuffer commands)
    {
        var barrier = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.ShaderStorageReadBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    // XeGTAO's presets: Low one slice of two steps a side, Medium two, High three of three. Under TAA one slice fewer
    // (none under one), as each jitter phase turns the slices and TAA's history averages the eight phases' noise.
    public static (uint Slices, uint Steps) SlicesAndSteps(OcclusionQuality quality, bool temporal)
    {
        var (slices, steps) = quality switch
        {
            OcclusionQuality.Low => (1u, 2u),
            OcclusionQuality.High => (3u, 3u),
            _ => (2u, 2u),
        };
        return (temporal ? Math.Max(slices - 1, 1u) : slices, steps);
    }

    private Push PushFor(in OcclusionView view, uint slices, uint steps) => new()
    {
        Projection = view.Projection,
        Area = view.Area,
        Full = view.Full,
        Params = new float4(EffectRadius, FalloffRange, FinalValuePower, DepthMipOffset),
        Quality = new uint4(slices, steps, (uint)Size.X, (uint)Size.Y),
        Temporal = view.Phase >= 0 ? new uint4((uint)view.Phase, TemporalDenoiseRadius, 0, 0) : new uint4(0, DenoiseRadius, 0, 0),
    };

    private VkDescriptorSet SetFor(int slot, VkImageView depthView, VkImageView normalsView)
    {
        if (ReceiverImages.Bits(_setDepth[slot]) != ReceiverImages.Bits(depthView) || ReceiverImages.Bits(_setNormals[slot]) != ReceiverImages.Bits(normalsView)
            || _setGeneration[slot] != _generation)
        {
            var infos = stackalloc VkDescriptorImageInfo[DepthMips + 5];
            infos[0] = new VkDescriptorImageInfo { Sampler = _nearest, ImageView = depthView, ImageLayout = VkImageLayout.DepthStencilReadOnlyOptimal };
            for (var mip = 0; mip < DepthMips; mip++)
            {
                infos[1 + mip] = new VkDescriptorImageInfo { ImageView = _depthMips[mip], ImageLayout = VkImageLayout.General };
            }

            infos[DepthMips + 1] = new VkDescriptorImageInfo { Sampler = _nearest, ImageView = _depth.View, ImageLayout = VkImageLayout.General };
            infos[DepthMips + 2] = new VkDescriptorImageInfo { ImageView = _working.View, ImageLayout = VkImageLayout.General };
            infos[DepthMips + 3] = new VkDescriptorImageInfo { ImageView = _result.View, ImageLayout = VkImageLayout.General };
            infos[DepthMips + 4] = new VkDescriptorImageInfo { ImageView = normalsView, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            var writes = stackalloc VkWriteDescriptorSet[Bindings];
            var set = _sets[slot];
            writes[0] = Write(set, 0, 1, VkDescriptorType.CombinedImageSampler, infos);
            writes[1] = Write(set, 1, DepthMips, VkDescriptorType.StorageImage, infos + 1);
            writes[2] = Write(set, 2, 1, VkDescriptorType.CombinedImageSampler, infos + DepthMips + 1);
            writes[3] = Write(set, 3, 1, VkDescriptorType.StorageImage, infos + DepthMips + 2);
            writes[4] = Write(set, 4, 1, VkDescriptorType.StorageImage, infos + DepthMips + 3);
            writes[5] = Write(set, 5, 1, VkDescriptorType.SampledImage, infos + DepthMips + 4);
            _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, Bindings, writes, 0, null);
            _setDepth[slot] = depthView;
            _setNormals[slot] = normalsView;
            _setGeneration[slot] = _generation;
        }

        return _sets[slot];
    }

    private static VkWriteDescriptorSet Write(VkDescriptorSet set, int binding, int count, VkDescriptorType type, VkDescriptorImageInfo* infos) =>
        new() { DstSet = set, DstBinding = binding, DescriptorCount = count, DescriptorType = type, ImageInfo = infos };

    private static VkImageMemoryBarrier2 ToGeneral(VkImage image, int levels, VkPipelineStageFlags2 stage, VkAccessFlags2 access) => new()
    {
        SrcStageMask = VkPipelineStageFlags2.None,
        DstStageMask = stage,
        DstAccessMask = access,
        OldLayout = VkImageLayout.Undefined,
        NewLayout = VkImageLayout.General,
        SrcQueueFamilyIndex = -1,
        DstQueueFamilyIndex = -1,
        Image = image,
        SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = levels, LayerCount = 1 },
    };

    private void Create(int2 size)
    {
        // At least 2^(DepthMips - 1) texels a side, so a tiny Scene Target still has every MIP.
        const int least = 1 << (DepthMips - 1);
        _depth = CreateImage(DepthFormat, new int2(Math.Max(size.X, least), Math.Max(size.Y, least)), DepthMips);
        for (var mip = 0; mip < DepthMips; mip++)
        {
            _depthMips[mip] = CreateView(_depth.Handle, DepthFormat, mip, 1);
        }

        _result = CreateImage(PackedFormat, size, 1);
        _working = CreateImage(PackedFormat, size, 1);
        Size = size;
        _generation++;
        _fresh = true;
    }

    private void Destroy()
    {
        foreach (var view in _depthMips)
        {
            _device.DestroyImageView(view, null);
        }

        foreach (var image in (ReadOnlySpan<Image>)[_depth, _working, _result])
        {
            _device.DestroyImageView(image.View, null);
            _gpu.Allocator.DestroyImage(image.Handle, image.Memory);
        }
    }

    private Image CreateImage(VkFormat format, int2 size, int mips)
    {
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = format,
            Extent = new VkExtent3D(size.X, size.Y, 1),
            MipLevels = mips,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.StorageBit | VkImageUsageFlags.SampledBit | VkImageUsageFlags.TransferDstBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        return new Image(image, CreateView(image, format, 0, mips), memory);
    }

    private VkImageView CreateView(VkImage image, VkFormat format, int mip, int count) => _device.CreateImageView(
        new VkImageViewCreateInfo
        {
            Image = image,
            ViewType = VkImageViewType._2D,
            Format = format,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, BaseMipLevel = mip, LevelCount = count, LayerCount = 1 },
        },
        null);

    private VkPipeline CreatePipeline(VkPipelineCache cache, ReadOnlySpan<byte> entry)
    {
        fixed (byte* name = entry)
        {
            var info = new VkComputePipelineCreateInfo
            {
                Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Module = _module, Name = name },
                Layout = _layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(_device.PInvoke.vkCreateComputePipelines.Invoke(_device.Handle, cache, 1, &info, null, &pipeline), "vkCreateComputePipelines");
            return pipeline;
        }
    }

    private readonly record struct Image(VkImage Handle, VkImageView View, VmaAllocation Memory);

    // gtao.slang's push constants.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Push
    {
        public float4 Projection;
        public int4 Area;
        public int4 Full;
        public float4 Params;
        public uint4 Quality;
        public uint4 Temporal;
    }
}

// One View for GTAO: its area in half-resolution texels and in the depth target's pixels, its projection scales and
// near plane, and its TAA jitter phase this Frame, which steps the noise, or -1 without TAA.
internal readonly record struct OcclusionView(int4 Area, int4 Full, float4 Projection, int Phase);
