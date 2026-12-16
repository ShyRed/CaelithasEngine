using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;

namespace CaelithasEngine.Rendering.Views;

// The Hi-Z pyramid (engine/shaders/hiz.slang): one R32_SFLOAT image with a level per halving of the depth target, its
// base rounded up to powers of two so Vulkan's rounded-down levels hold the pyramid's rounded-up ones, always in GENERAL, which the Views pass rebuilds over each View's area after its solid draws, between its rendering
// scopes: after the early draws for the late phase, and after the late draws for foliage. The depth target goes to
// SHADER_READ_ONLY for the build and back to the attachment layout, which is how the graph left it. Views run one after
// another, so they share the pyramid. Made again when the depth target's size changes (Bind, with the GPU idle).
internal sealed unsafe partial class ViewPass
{
    private readonly VkDescriptorSet[] _hizSets = new VkDescriptorSet[HiZ.MaxLevels];
    private readonly VkImageView[] _pyramidLevels = new VkImageView[HiZ.MaxLevels];
    private VkShaderModule _hizModule;
    private VkDescriptorSetLayout _hizSetLayout;
    private VkPipelineLayout _hizLayout;
    private VkPipeline _hizPipeline;
    private VkDescriptorPool _descriptorPool;
    private VkDescriptorSet _cullSet;
    private VkImage _pyramid;
    private VmaAllocation _pyramidMemory;
    private VkImageView _pyramidView;
    private int2 _pyramidTarget;
    private int _pyramidLevelCount;
    private bool _pyramidFresh;

    // Timestamps between a View's steps, for measuring them; null outside measurements.
    internal IViewPassMarks? Marks { get; set; }

    // Makes the pyramid for the depth target's size and points the descriptor sets, the lines' too, at it and at the
    // depth target.
    public void Bind(GraphImages images)
    {
        var target = images.Size(_depth);
        if (target != _pyramidTarget)
        {
            DestroyPyramid();
            CreatePyramid(target);
        }

        var infos = stackalloc VkDescriptorImageInfo[2];
        var writes = stackalloc VkWriteDescriptorSet[2];
        for (var level = 0; level < _pyramidLevelCount; level++)
        {
            // Level 0 reads the depth target, each next level the one before.
            infos[0] = level == 0
                ? new VkDescriptorImageInfo { ImageView = images.SampledView(_depth), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal }
                : new VkDescriptorImageInfo { ImageView = _pyramidLevels[level - 1], ImageLayout = VkImageLayout.General };
            infos[1] = new VkDescriptorImageInfo { ImageView = _pyramidLevels[level], ImageLayout = VkImageLayout.General };
            writes[0] = new VkWriteDescriptorSet { DstSet = _hizSets[level], DstBinding = 0, DescriptorCount = 1, DescriptorType = VkDescriptorType.SampledImage, ImageInfo = &infos[0] };
            writes[1] = new VkWriteDescriptorSet { DstSet = _hizSets[level], DstBinding = 1, DescriptorCount = 1, DescriptorType = VkDescriptorType.StorageImage, ImageInfo = &infos[1] };
            _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, 2, writes, 0, null);
        }

        infos[0] = new VkDescriptorImageInfo { ImageView = _pyramidView, ImageLayout = VkImageLayout.General };
        writes[0] = new VkWriteDescriptorSet { DstSet = _cullSet, DstBinding = 0, DescriptorCount = 1, DescriptorType = VkDescriptorType.SampledImage, ImageInfo = &infos[0] };
        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, 1, writes, 0, null);
        _edges!.Bind(images.SampledView(_depth));
    }

    // Between a View's rendering scopes: its solid depth so far into the pyramid, over its area.
    [HotPath]
    private void RecordPyramid(VkCommandBuffer commands, VkImage depth, int2 offset, int2 area)
    {
        ref var table = ref _device.PInvoke;

        // The depth writes to sampling; the pyramid's last readers (an earlier cull) and writers before this build. A
        // layout covers both aspects of the depth target; the stencil keeps its ground bits through the round trip.
        var images = stackalloc VkImageMemoryBarrier2[2];
        // Under MSAA the depth target is the scope's resolve, written in the colour output stage.
        var resolve = Multisampled ? VkPipelineStageFlags2.ColorAttachmentOutputBit : 0;
        images[0] = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit | resolve,
            SrcAccessMask = VkAccessFlags2.DepthStencilAttachmentWriteBit | (Multisampled ? VkAccessFlags2.ColorAttachmentWriteBit : 0),
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            NewLayout = VkImageLayout.ShaderReadOnlyOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = depth,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = DepthAspects, LevelCount = 1, LayerCount = 1 },
        };
        images[1] = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.General,
            NewLayout = VkImageLayout.General,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = _pyramid,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = _pyramidLevelCount, LayerCount = 1 },
        };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 2, ImageMemoryBarriers = images };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _hizPipeline);
        var levels = HiZ.Levels(area);
        var parentSize = area;
        for (var level = 0; level < levels; level++)
        {
            var size = HiZ.LevelSize(area, level);
            var set = _hizSets[level];
            table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _hizLayout, 0, 1, &set, 0, null);
            var push = new ReducePush { Offset = level == 0 ? offset : default, ParentSize = parentSize, Size = size };
            table.vkCmdPushConstants.Invoke(commands, _hizLayout, VkShaderStageFlags.ComputeBit, 0, sizeof(ReducePush), &push);
            table.vkCmdDispatch.Invoke(commands, (size.X + 7) / 8, (size.Y + 7) / 8, 1);

            // To the next level's reads, and after the last to the cull's.
            GpuArena.Barrier(
                _device, commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit,
                VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderSampledReadBit);
            parentSize = size;
        }
    }

    // A new pyramid enters GENERAL, where it stays, before the first cull binds it.
    private void RecordFreshPyramid(VkCommandBuffer commands)
    {
        if (!_pyramidFresh)
        {
            return;
        }

        var barrier = new VkImageMemoryBarrier2
        {
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.Undefined,
            NewLayout = VkImageLayout.General,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = _pyramid,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = _pyramidLevelCount, LayerCount = 1 },
        };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        _pyramidFresh = false;
    }

    // After a phase's cull: depth back to the attachment it was, and the scope before's colour writes before the next's.
    [HotPath]
    private void RecordBackToDrawing(VkCommandBuffer commands, VkImage depth)
    {
        // The colour writes, and under MSAA the multisampled depth's, which stays an attachment, and its resolve's reads.
        var color = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit | VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit,
            SrcAccessMask = VkAccessFlags2.ColorAttachmentWriteBit | VkAccessFlags2.DepthStencilAttachmentWriteBit,
            DstStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit | VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit,
            DstAccessMask = VkAccessFlags2.ColorAttachmentReadBit | VkAccessFlags2.ColorAttachmentWriteBit
                | VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit,
        };
        var resolve = Multisampled ? VkPipelineStageFlags2.ColorAttachmentOutputBit : 0;
        var image = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit | resolve,
            DstAccessMask = VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit | (Multisampled ? VkAccessFlags2.ColorAttachmentWriteBit : 0),
            OldLayout = VkImageLayout.ShaderReadOnlyOptimal,
            NewLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = depth,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = DepthAspects, LevelCount = 1, LayerCount = 1 },
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &color, ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &image };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    private void CreateHiZ(CompiledShader shader, VkPipelineCache cache)
    {
        CheckShader(shader, "hiz", sizeof(ReducePush), "ReducePush");
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        var bindings = stackalloc VkDescriptorSetLayoutBinding[2];
        bindings[0] = new VkDescriptorSetLayoutBinding
        {
            Binding = 0, DescriptorType = VkDescriptorType.SampledImage, DescriptorCount = 1, StageFlags = VkShaderStageFlags.ComputeBit,
        };
        bindings[1] = bindings[0] with { Binding = 1, DescriptorType = VkDescriptorType.StorageImage };
        var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = 2, Bindings = bindings };
        VkDescriptorSetLayout setLayout;
        GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        _hizSetLayout = setLayout;
        _hizModule = CreateModule(shader);
        _hizLayout = CreateComputeLayout(&setLayout, 1, sizeof(ReducePush));
        _hizPipeline = CreateComputePipeline(cache, _hizModule, _hizLayout, "main\0"u8, null);

        // A set per level, and the cull's.
        var sizes = stackalloc VkDescriptorPoolSize[2];
        sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.SampledImage, DescriptorCount = HiZ.MaxLevels + 1 };
        sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = HiZ.MaxLevels };
        var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = HiZ.MaxLevels + 1, PoolSizeCount = 2, PoolSizes = sizes };
        VkDescriptorPool pool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        _descriptorPool = pool;
        for (var level = 0; level < HiZ.MaxLevels; level++)
        {
            var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
            VkDescriptorSet set;
            GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
            _hizSets[level] = set;
        }

        var cullLayout = _cullSetLayout;
        var cullAllocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &cullLayout };
        VkDescriptorSet cullSet;
        GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &cullAllocate, &cullSet), "vkAllocateDescriptorSets");
        _cullSet = cullSet;
    }

    private void CreatePyramid(int2 target)
    {
        _pyramidTarget = target;
        _pyramidLevelCount = HiZ.Levels(target);

        // Vulkan's levels halve rounding down, the pyramid's rounding up: a power-of-two base holds every level.
        var level0 = HiZ.LevelSize(target, 0);
        var size = new int2((int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)level0.X), (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)level0.Y));
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = VkFormat.R32SFloat,
            Extent = new VkExtent3D(size.X, size.Y, 1),
            MipLevels = _pyramidLevelCount,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.StorageBit | VkImageUsageFlags.SampledBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        _pyramid = image;
        _pyramidMemory = memory;
        _pyramidView = CreatePyramidView(0, _pyramidLevelCount);
        for (var level = 0; level < _pyramidLevelCount; level++)
        {
            _pyramidLevels[level] = CreatePyramidView(level, 1);
        }

        _pyramidFresh = true;
    }

    private VkImageView CreatePyramidView(int first, int count) => _device.CreateImageView(
        new VkImageViewCreateInfo
        {
            Image = _pyramid,
            ViewType = VkImageViewType._2D,
            Format = VkFormat.R32SFloat,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, BaseMipLevel = first, LevelCount = count, LayerCount = 1 },
        },
        null);

    private void DestroyPyramid()
    {
        if (_pyramid.IsNull())
        {
            return;
        }

        for (var level = 0; level < _pyramidLevelCount; level++)
        {
            _device.DestroyImageView(_pyramidLevels[level], null);
            _pyramidLevels[level] = default;
        }

        _device.DestroyImageView(_pyramidView, null);
        _gpu.Allocator.DestroyImage(_pyramid, _pyramidMemory);
        _pyramid = default;
        _pyramidView = default;
        _pyramidTarget = default;
        _pyramidLevelCount = 0;
    }

    private void DisposeHiZ()
    {
        DestroyPyramid();
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        table.vkDestroyPipeline.Invoke(handle, _hizPipeline, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _descriptorPool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _hizLayout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _hizSetLayout, null);
        table.vkDestroyShaderModule.Invoke(handle, _hizModule, null);
    }

    // hiz.slang's push constants, cbuffer Reduce.
    [StructLayout(LayoutKind.Sequential)]
    private struct ReducePush
    {
        public int2 Offset;
        public int2 ParentSize;
        public int2 Size;
    }
}

// The steps of a View in the Views pass, between which a measurement writes timestamps.
internal enum ViewStep
{
    Start,
    EarlyDrawn,
    PyramidBuilt,
    LateCulled,
    LateDrawn,
    FoliagePyramidBuilt,
    FoliageCulled,
    End,
}

// Writes a timestamp at a View's step (ViewPass.Marks), for measuring the passes' parts on a GPU.
internal interface IViewPassMarks
{
    void Mark(VkCommandBuffer commands, int slot, ViewStep step);
}
