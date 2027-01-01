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
// depth-aware blur into the result the receivers' set names. Under TAA a fourth, beside the first, says how little of each
// texel's occlusion the history can hold: what has just been uncovered, and what something moves past. Those take more slices
// (FreshSurfaces, issue 645); what sways in the wind doesn't. What each texel showed lives in a pair of images, ping-ponged by Frame,
// each View in its own area, which are there only while TAA is on. A View's shading reads the result before a later View's passes
// write over it, so one set of images serves every View. They live outside the graph, in GENERAL, sized to half the
// Scene Target; a new size waits for the GPU to idle, as the multisampled targets do. Owned by the main thread.
internal sealed unsafe class AmbientOcclusion : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/gtao.slang", "gtaoDepth", "gtaoSeen", "gtaoMain", "gtaoDenoise");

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
    private const VkFormat SeenFormat = VkFormat.R16G16B16A16SFloat;
    private const int Bindings = 11;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly PipelineShader _module;
    private readonly VkSampler _nearest;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet[] _sets = new VkDescriptorSet[2 * Swapchain.FramesInFlight];
    private readonly VkImageView[] _setDepth = new VkImageView[2 * Swapchain.FramesInFlight];
    private readonly VkImageView[] _setNormals = new VkImageView[2 * Swapchain.FramesInFlight];
    private readonly VkImageView[] _setMotion = new VkImageView[2 * Swapchain.FramesInFlight];
    private readonly VkImageView[] _setMaterials = new VkImageView[2 * Swapchain.FramesInFlight];
    private readonly int[] _setGeneration = new int[2 * Swapchain.FramesInFlight];
    private readonly VkPipeline _depthPipeline;
    private readonly VkPipeline _seenPipeline;
    private readonly VkPipeline _mainPipeline;
    private readonly VkPipeline _denoisePipeline;
    private readonly VkImageView[] _depthMips = new VkImageView[DepthMips];
    private Image _depth;
    private Image _result;
    private Image _working;
    private readonly Image[] _seen = new Image[2];
    private Image _counted;
    private bool _keeps;

    // Which of the pair the last Frame wrote, that Frame, and per View the area it holds and when it was written.
    private int _parity;
    private long _seenFrame = -1;
    private (int4 Area, long Frame)[] _seenAreas = [];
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
        _module = new PipelineShader(_device, shader);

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
        // blurred result; 5: the thin G-buffer's normals; 6: its motion; 7: what each texel showed in the last Frame; 8: what it
        // shows in this one; 9: how much of the View is new; 10: the G-buffer's materials.
        var bindings = stackalloc VkDescriptorSetLayoutBinding[Bindings];
        for (var i = 0; i < Bindings; i++)
        {
            bindings[i] = new VkDescriptorSetLayoutBinding
            {
                Binding = i,
                DescriptorType = i switch
                {
                    0 or 2 => VkDescriptorType.CombinedImageSampler,
                    5 or 6 or 7 or 10 => VkDescriptorType.SampledImage,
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
        sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = (DepthMips + 4) * _sets.Length };
        sizes[2] = new VkDescriptorPoolSize { Type = VkDescriptorType.SampledImage, DescriptorCount = 4 * _sets.Length };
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
        _seenPipeline = CreatePipeline(cache, "gtaoSeen\0"u8);
        _mainPipeline = CreatePipeline(cache, "gtaoMain\0"u8);
        _denoisePipeline = CreatePipeline(cache, "gtaoDenoise\0"u8);
        Create(new int2(1, 1), false);
    }

    // Slices every texel takes in place of its quality's, or null (the default): tests hold many, for a picture without noise to compare with.
    internal uint? HeldSlices { get; set; }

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

    // In the cull pass, before the Views pass binds the receivers' set: images for this Scene Target, and whether what each texel
    // shows is kept for the next Frame. A new size waits for the Frames in flight.
    public void Match(int2 target, bool keeps)
    {
        var size = HalfOf(target);
        if ((size == Size && keeps == _keeps) || size.X <= 0 || size.Y <= 0)
        {
            return;
        }

        _gpu.WaitIdle();
        Destroy();
        Create(size, keeps);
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
        var barriers = stackalloc VkImageMemoryBarrier2[6];
        barriers[5] = ToGeneral(_counted.Handle, 1, VkPipelineStageFlags2.ClearBit, VkAccessFlags2.TransferWriteBit);
        barriers[3] = ToGeneral(_seen[0].Handle, 1, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit);
        barriers[4] = ToGeneral(_seen[1].Handle, 1, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit);
        barriers[0] = ToGeneral(_working.Handle, 1, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit);
        barriers[1] = ToGeneral(_depth.Handle, DepthMips, VkPipelineStageFlags2.ClearBit, VkAccessFlags2.TransferWriteBit);
        barriers[2] = ToGeneral(_result.Handle, 1, VkPipelineStageFlags2.ClearBit, VkAccessFlags2.TransferWriteBit);
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 6, ImageMemoryBarriers = barriers };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        var clear = default(VkClearColorValue);
        var depthRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = DepthMips, LayerCount = 1 };
        var resultRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 };
        table.vkCmdClearColorImage.Invoke(commands, _depth.Handle, VkImageLayout.General, &clear, 1, &depthRange);
        table.vkCmdClearColorImage.Invoke(commands, _result.Handle, VkImageLayout.General, &clear, 1, &resultRange);
        table.vkCmdClearColorImage.Invoke(commands, _counted.Handle, VkImageLayout.General, &clear, 1, &resultRange);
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

    // In the Views pass, between a View's depth pre-pass and its shading, inside the window where the depth target is
    // read-only and the normal target sampled, after the barrier that orders an earlier View's shading reads before
    // these writes (ViewPass.RecordDepthReads): the three passes over this View's area.
    [HotPath]
    public void Record(VkCommandBuffer commands, int slot, VkImageView depthView, VkImageView normalsView, VkImageView motionView, VkImageView materialsView, in OcclusionView view, OcclusionQuality quality)
    {
        if (quality == OcclusionQuality.Off)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        var continues = KeepSeen(view);
        var set = SetFor((2 * slot) + _parity, depthView, normalsView, motionView, materialsView);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);

        var (slices, steps) = SlicesAndSteps(quality, view.Phase >= 0);
        var push = PushFor(view, slices, steps, FreshSurfaces.Of(quality), continues);
        table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(Push), &push);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _depthPipeline);
        var first = view.Area.X / 8;
        var last = (view.Area.X + view.Area.Z + 7) / 8;
        var top = view.Area.Y / 8;
        var bottom = (view.Area.Y + view.Area.W + 7) / 8;
        table.vkCmdDispatch.Invoke(commands, last - first, bottom - top, 1);
        if (view.Keeps)
        {
            // It reads nothing the depth MIPs write, so the two run side by side.
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _seenPipeline);
            table.vkCmdDispatch.Invoke(commands, (view.Area.Z + 7) / 8, (view.Area.W + 7) / 8, 1);
        }

        PassBarrier(commands);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _mainPipeline);
        table.vkCmdDispatch.Invoke(commands, (view.Area.Z + 7) / 8, (view.Area.W + 7) / 8, 1);
        PassBarrier(commands);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _denoisePipeline);
        table.vkCmdDispatch.Invoke(commands, (view.Area.Z + 7) / 8, (view.Area.W + 7) / 8, 1);
    }

    public void Dispose()
    {
        Destroy();
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        table.vkDestroyPipeline.Invoke(handle, _depthPipeline, null);
        table.vkDestroyPipeline.Invoke(handle, _seenPipeline, null);
        table.vkDestroyPipeline.Invoke(handle, _mainPipeline, null);
        table.vkDestroyPipeline.Invoke(handle, _denoisePipeline, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroySampler.Invoke(handle, _nearest, null);
    }

    // The pair's turn at each Frame's first View, and whether the other one holds this View's last Frame over the same area. One without
    // TAA keeps none.
    [HotPath]
    private bool KeepSeen(in OcclusionView view)
    {
        if (view.Frame != _seenFrame)
        {
            _seenFrame = view.Frame;
            _parity ^= 1;
        }

        if (!view.Keeps)
        {
            return false;
        }

        if (_seenAreas.Length <= view.Index)
        {
            Array.Resize(ref _seenAreas, Math.Max(view.Index + 1, 4));
        }

        ref var kept = ref _seenAreas[view.Index];
        var continues = view.Phase >= 0 && kept.Frame == view.Frame - 1
            && kept.Area.X == view.Area.X && kept.Area.Y == view.Area.Y && kept.Area.Z == view.Area.Z && kept.Area.W == view.Area.W;
        kept = (view.Area, view.Frame);
        return continues;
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

    private Push PushFor(in OcclusionView view, uint slices, uint steps, FreshSurfaces fresh, bool continues) => new()
    {
        Projection = view.Projection,
        Area = view.Area,
        Full = view.Full,
        Params = new float4(EffectRadius, FalloffRange, FinalValuePower, DepthMipOffset),
        Quality = new uint4(HeldSlices ?? slices, steps, (uint)Size.X, (uint)Size.Y),
        Temporal = view.Phase >= 0 ? new uint4((uint)view.Phase, TemporalDenoiseRadius, 1, continues ? 1u : 0u) : new uint4(0, DenoiseRadius, 0, 0),
        Fresh = HeldSlices is { } held
            ? new uint4(0, held, 0, 0)
            : new uint4(fresh.Frames, fresh.Slices, (uint)(64f * fresh.Share * view.Area.Z * view.Area.W), 0),
        Turn = view.Turn,
    };

    private VkDescriptorSet SetFor(int slot, VkImageView depthView, VkImageView normalsView, VkImageView motionView, VkImageView materialsView)
    {
        if (ReceiverImages.Bits(_setDepth[slot]) != ReceiverImages.Bits(depthView) || ReceiverImages.Bits(_setNormals[slot]) != ReceiverImages.Bits(normalsView)
            || ReceiverImages.Bits(_setMotion[slot]) != ReceiverImages.Bits(motionView) || ReceiverImages.Bits(_setMaterials[slot]) != ReceiverImages.Bits(materialsView) || _setGeneration[slot] != _generation)
        {
            var infos = stackalloc VkDescriptorImageInfo[DepthMips + 10];
            infos[0] = new VkDescriptorImageInfo { Sampler = _nearest, ImageView = depthView, ImageLayout = VkImageLayout.DepthStencilReadOnlyOptimal };
            for (var mip = 0; mip < DepthMips; mip++)
            {
                infos[1 + mip] = new VkDescriptorImageInfo { ImageView = _depthMips[mip], ImageLayout = VkImageLayout.General };
            }

            infos[DepthMips + 1] = new VkDescriptorImageInfo { Sampler = _nearest, ImageView = _depth.View, ImageLayout = VkImageLayout.General };
            infos[DepthMips + 2] = new VkDescriptorImageInfo { ImageView = _working.View, ImageLayout = VkImageLayout.General };
            infos[DepthMips + 3] = new VkDescriptorImageInfo { ImageView = _result.View, ImageLayout = VkImageLayout.General };
            infos[DepthMips + 4] = new VkDescriptorImageInfo { ImageView = normalsView, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            infos[DepthMips + 5] = new VkDescriptorImageInfo { ImageView = motionView, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            infos[DepthMips + 6] = new VkDescriptorImageInfo { ImageView = _seen[(slot & 1) ^ 1].View, ImageLayout = VkImageLayout.General };
            infos[DepthMips + 7] = new VkDescriptorImageInfo { ImageView = _seen[slot & 1].View, ImageLayout = VkImageLayout.General };
            infos[DepthMips + 8] = new VkDescriptorImageInfo { ImageView = _counted.View, ImageLayout = VkImageLayout.General };
            infos[DepthMips + 9] = new VkDescriptorImageInfo { ImageView = materialsView, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            var writes = stackalloc VkWriteDescriptorSet[Bindings];
            var set = _sets[slot];
            writes[0] = Write(set, 0, 1, VkDescriptorType.CombinedImageSampler, infos);
            writes[1] = Write(set, 1, DepthMips, VkDescriptorType.StorageImage, infos + 1);
            writes[2] = Write(set, 2, 1, VkDescriptorType.CombinedImageSampler, infos + DepthMips + 1);
            writes[3] = Write(set, 3, 1, VkDescriptorType.StorageImage, infos + DepthMips + 2);
            writes[4] = Write(set, 4, 1, VkDescriptorType.StorageImage, infos + DepthMips + 3);
            writes[5] = Write(set, 5, 1, VkDescriptorType.SampledImage, infos + DepthMips + 4);
            writes[6] = Write(set, 6, 1, VkDescriptorType.SampledImage, infos + DepthMips + 5);
            writes[7] = Write(set, 7, 1, VkDescriptorType.SampledImage, infos + DepthMips + 6);
            writes[8] = Write(set, 8, 1, VkDescriptorType.StorageImage, infos + DepthMips + 7);
            writes[9] = Write(set, 9, 1, VkDescriptorType.StorageImage, infos + DepthMips + 8);
            writes[10] = Write(set, 10, 1, VkDescriptorType.SampledImage, infos + DepthMips + 9);
            _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, Bindings, writes, 0, null);
            _setDepth[slot] = depthView;
            _setNormals[slot] = normalsView;
            _setMotion[slot] = motionView;
            _setMaterials[slot] = materialsView;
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

    private void Create(int2 size, bool keeps)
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
        _seen[0] = CreateImage(SeenFormat, keeps ? size : new int2(1, 1), 1);
        _seen[1] = CreateImage(SeenFormat, keeps ? size : new int2(1, 1), 1);
        _counted = CreateImage(PackedFormat, new int2(1, 1), 1);
        _keeps = keeps;
        Array.Clear(_seenAreas);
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

        foreach (var image in (ReadOnlySpan<Image>)[_depth, _working, _result, _seen[0], _seen[1], _counted])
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
                Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Name = name },
                Layout = _layout,
            };
            return _module.CreateCompute(cache, info);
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
        public uint4 Fresh;
        public float4 Turn;
    }
}

// What a surface takes under TAA that something has just uncovered or moves past, or that came into the View, while the history
// holds nothing of its occlusion to average: so many slices, and where it is new for half of so many Frames, fading over the
// other half to what every other texel takes (AmbientOcclusion.SlicesAndSteps). Share of the View may take them all at once;
// where more would, each takes less, so the pass has a most it can cost. Temporal SSAO starts with four times the samples
// (docs/research/nature-temporal-dither.md).
internal readonly record struct FreshSurfaces(uint Frames, uint Slices, float Share)
{
    public static FreshSurfaces Of(OcclusionQuality quality) => quality switch
    {
        OcclusionQuality.High => new(8, 12, 0.15f),
        _ => new(8, 6, 0.15f),
    };
}

// One View for GTAO: its area in half-resolution texels and in the depth target's pixels, its projection scales and
// near plane, its TAA jitter phase this Frame, which steps the noise, or -1 without TAA or a last Frame; its index, the Frame,
// whether TAA is on, so that what it shows is kept for the next Frame, and the last camera's z axis in this one's axes with
// how far this camera lies along it.
internal readonly record struct OcclusionView(int4 Area, int4 Full, float4 Projection, int Phase, int Index, long Frame, bool Keeps, float4 Turn);
