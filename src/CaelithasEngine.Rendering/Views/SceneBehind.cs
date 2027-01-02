using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Views;

// What lies behind a View's see-through surfaces (docs/design/clear-water.md): the colour and the depth of all it has shaded, copied over its area by a compute
// pass (engine/shaders/behind.slang) before those surfaces draw, which read both as their third descriptor set. Two images the size of the Scene Target, outside the
// graph, in GENERAL, as the contact shadows' is; of 1 x 1 while nothing is read from them (ClearWater.Blended). A View's surfaces read its area before a later
// View's copy writes over it, so one pair serves every View. A new size waits for the GPU to idle. Owned by the main thread.
internal sealed unsafe class SceneBehind : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/behind.slang", "copyBehind");

    public const VkFormat ColourFormat = VkFormat.R16G16B16A16SFloat;
    public const VkFormat DepthFormat = VkFormat.R32SFloat;

    private const int Bindings = 4;
    private const int ReadBindings = 2;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly PipelineShader _module;
    private readonly VkSampler _linear;
    private readonly VkSampler _nearest;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkDescriptorSetLayout _readLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkPipeline _pipeline;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet[] _sets = new VkDescriptorSet[Swapchain.FramesInFlight];
    private readonly VkDescriptorSet[] _reads = new VkDescriptorSet[Swapchain.FramesInFlight];
    private readonly VkImageView[] _setScene = new VkImageView[Swapchain.FramesInFlight];
    private readonly VkImageView[] _setDepth = new VkImageView[Swapchain.FramesInFlight];
    private readonly int[] _setGeneration = new int[Swapchain.FramesInFlight];
    private readonly int[] _readGeneration = new int[Swapchain.FramesInFlight];
    private (VkImage Image, VmaAllocation Memory, VkImageView View) _colour;
    private (VkImage Image, VmaAllocation Memory, VkImageView View) _depth;
    private int _generation;
    private bool _fresh;

    public SceneBehind(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's shader of what lies behind failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(int4))
        {
            throw new InvalidOperationException($"behind.slang's push constants take {shader.Layout.PushConstantBytes} bytes and SceneBehind's {sizeof(int4)}: make the two layouts match.");
        }

        _gpu = gpu;
        _device = gpu.Device;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        _module = new PipelineShader(_device, shader);
        _linear = CreateSampler(VkFilter.Linear);
        _nearest = CreateSampler(VkFilter.Nearest);

        // 0: the Scene Target; 1: the depth target; 2, 3: the copies.
        var bindings = stackalloc VkDescriptorSetLayoutBinding[Bindings];
        for (var i = 0; i < Bindings; i++)
        {
            bindings[i] = new VkDescriptorSetLayoutBinding { Binding = i, DescriptorType = TypeOf(i), DescriptorCount = 1, StageFlags = VkShaderStageFlags.ComputeBit };
        }

        var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = Bindings, Bindings = bindings };
        VkDescriptorSetLayout setLayout;
        GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        _setLayout = setLayout;
        _readLayout = CreateReadLayout(_device);

        var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit, Size = (Brutal.ByteSize32)sizeof(int4) };
        var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _layout = layout;

        var frames = _sets.Length;
        var sizes = stackalloc VkDescriptorPoolSize[3];
        sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = (1 + ReadBindings) * frames };
        sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.SampledImage, DescriptorCount = frames };
        sizes[2] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = 2 * frames };
        var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 2 * frames, PoolSizeCount = 3, PoolSizes = sizes };
        VkDescriptorPool pool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        _pool = pool;
        Allocate(_sets, _setLayout);
        Allocate(_reads, _readLayout);

        // A request with one entry point compiles it as main.
        fixed (byte* name = "main\0"u8)
        {
            _pipeline = _module.CreateCompute(cache, new VkComputePipelineCreateInfo
            {
                Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Name = name },
                Layout = _layout,
            });
        }

        Create(new int2(1, 1));
    }

    public int2 Size { get; private set; }

    // The copies so far, for tests.
    internal long Copies { get; private set; }

    // The set a see-through surface reads, set 2 of its pipeline layout: 0 the colour, smooth; 1 the depth.
    public static VkDescriptorSetLayout CreateReadLayout(Device device)
    {
        var bindings = stackalloc VkDescriptorSetLayoutBinding[ReadBindings];
        for (var i = 0; i < ReadBindings; i++)
        {
            bindings[i] = new VkDescriptorSetLayoutBinding { Binding = i, DescriptorType = VkDescriptorType.CombinedImageSampler, DescriptorCount = 1, StageFlags = VkShaderStageFlags.FragmentBit };
        }

        var info = new VkDescriptorSetLayoutCreateInfo { BindingCount = ReadBindings, Bindings = bindings };
        VkDescriptorSetLayout layout;
        GpuDevice.Check(device.PInvoke.vkCreateDescriptorSetLayout.Invoke(device.Handle, &info, null, &layout), "vkCreateDescriptorSetLayout");
        return layout;
    }

    // In the cull pass, before the Views pass binds them: images for this Scene Target, or of 1 x 1. A new size waits for the Frames in flight.
    public void Match(int2 size)
    {
        if (size == Size || size.X <= 0 || size.Y <= 0)
        {
            return;
        }

        _gpu.WaitIdle();
        Destroy();
        Create(size);
    }

    // Before the first surface of a Frame reads them: new images into GENERAL. What no copy wrote is never read.
    [HotPath]
    public void EnsureReady(VkCommandBuffer commands)
    {
        if (!_fresh)
        {
            return;
        }

        var barriers = stackalloc VkImageMemoryBarrier2[2];
        barriers[0] = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.None,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.FragmentShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.Undefined,
            NewLayout = VkImageLayout.General,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = _colour.Image,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
        };
        barriers[1] = barriers[0] with { Image = _depth.Image };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 2, ImageMemoryBarriers = barriers };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        _fresh = false;
    }

    // Outside a rendering scope, after a View's shading: its area of both targets, which are attachments before and after.
    [HotPath]
    public void Record(VkCommandBuffer commands, int slot, VkImage scene, VkImageView sceneView, VkImage depth, VkImageView depthView, int2 offset, int2 size)
    {
        ref var table = ref _device.PInvoke;
        var images = stackalloc VkImageMemoryBarrier2[2];
        images[0] = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
            SrcAccessMask = VkAccessFlags2.ColorAttachmentWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.ColorAttachmentOptimal,
            NewLayout = VkImageLayout.ShaderReadOnlyOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = scene,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
        };
        images[1] = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit,
            SrcAccessMask = VkAccessFlags2.DepthStencilAttachmentWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            NewLayout = VkImageLayout.DepthStencilReadOnlyOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = depth,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = ViewPass.DepthAspects, LevelCount = 1, LayerCount = 1 },
        };

        // An earlier View's surfaces, or an earlier Frame's, read what this writes.
        var readers = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &readers, ImageMemoryBarrierCount = 2, ImageMemoryBarriers = images };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        var set = SetFor(slot, sceneView, depthView);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
        var area = new int4(offset.X, offset.Y, size.X, size.Y);
        table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(int4), &area);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _pipeline);
        table.vkCmdDispatch.Invoke(commands, (size.X + 7) / 8, (size.Y + 7) / 8, 1);
        Copies++;

        images[0] = images[0] with
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.None,
            DstStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit,
            DstAccessMask = VkAccessFlags2.ColorAttachmentReadBit | VkAccessFlags2.ColorAttachmentWriteBit,
            OldLayout = VkImageLayout.ShaderReadOnlyOptimal,
            NewLayout = VkImageLayout.ColorAttachmentOptimal,
        };
        images[1] = images[1] with
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.None,
            DstStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit,
            DstAccessMask = VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit,
            OldLayout = VkImageLayout.DepthStencilReadOnlyOptimal,
            NewLayout = VkImageLayout.DepthStencilAttachmentOptimal,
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

    // The set the surfaces bind, before the slot records.
    [HotPath]
    public VkDescriptorSet Read(int slot)
    {
        if (_readGeneration[slot] != _generation)
        {
            var infos = stackalloc VkDescriptorImageInfo[ReadBindings];
            infos[0] = new VkDescriptorImageInfo { Sampler = _linear, ImageView = _colour.View, ImageLayout = VkImageLayout.General };
            infos[1] = new VkDescriptorImageInfo { Sampler = _nearest, ImageView = _depth.View, ImageLayout = VkImageLayout.General };
            var writes = stackalloc VkWriteDescriptorSet[ReadBindings];
            for (var i = 0; i < ReadBindings; i++)
            {
                writes[i] = new VkWriteDescriptorSet { DstSet = _reads[slot], DstBinding = i, DescriptorCount = 1, DescriptorType = VkDescriptorType.CombinedImageSampler, ImageInfo = infos + i };
            }

            _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, ReadBindings, writes, 0, null);
            _readGeneration[slot] = _generation;
        }

        return _reads[slot];
    }

    public void Dispose()
    {
        Destroy();
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        table.vkDestroyPipeline.Invoke(handle, _pipeline, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _readLayout, null);
        table.vkDestroySampler.Invoke(handle, _linear, null);
        table.vkDestroySampler.Invoke(handle, _nearest, null);
    }

    private static VkDescriptorType TypeOf(int binding) => binding switch
    {
        0 => VkDescriptorType.SampledImage,
        1 => VkDescriptorType.CombinedImageSampler,
        _ => VkDescriptorType.StorageImage,
    };

    private VkDescriptorSet SetFor(int slot, VkImageView sceneView, VkImageView depthView)
    {
        if (ReceiverImages.Bits(_setScene[slot]) != ReceiverImages.Bits(sceneView) || ReceiverImages.Bits(_setDepth[slot]) != ReceiverImages.Bits(depthView) || _setGeneration[slot] != _generation)
        {
            var infos = stackalloc VkDescriptorImageInfo[Bindings];
            infos[0] = new VkDescriptorImageInfo { ImageView = sceneView, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            infos[1] = new VkDescriptorImageInfo { Sampler = _nearest, ImageView = depthView, ImageLayout = VkImageLayout.DepthStencilReadOnlyOptimal };
            infos[2] = new VkDescriptorImageInfo { ImageView = _colour.View, ImageLayout = VkImageLayout.General };
            infos[3] = infos[2] with { ImageView = _depth.View };
            var writes = stackalloc VkWriteDescriptorSet[Bindings];
            for (var i = 0; i < Bindings; i++)
            {
                writes[i] = new VkWriteDescriptorSet { DstSet = _sets[slot], DstBinding = i, DescriptorCount = 1, DescriptorType = TypeOf(i), ImageInfo = infos + i };
            }

            _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, Bindings, writes, 0, null);
            (_setScene[slot], _setDepth[slot], _setGeneration[slot]) = (sceneView, depthView, _generation);
        }

        return _sets[slot];
    }

    private VkSampler CreateSampler(VkFilter filter)
    {
        var info = new VkSamplerCreateInfo
        {
            MagFilter = filter,
            MinFilter = filter,
            MipmapMode = VkSamplerMipmapMode.Nearest,
            AddressModeU = VkSamplerAddressMode.ClampToEdge,
            AddressModeV = VkSamplerAddressMode.ClampToEdge,
            AddressModeW = VkSamplerAddressMode.ClampToEdge,
        };
        VkSampler sampler;
        GpuDevice.Check(_device.PInvoke.vkCreateSampler.Invoke(_device.Handle, &info, null, &sampler), "vkCreateSampler");
        return sampler;
    }

    private void Allocate(VkDescriptorSet[] into, VkDescriptorSetLayout layout)
    {
        var layouts = stackalloc VkDescriptorSetLayout[Swapchain.FramesInFlight];
        for (var i = 0; i < into.Length; i++)
        {
            layouts[i] = layout;
        }

        var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = _pool, DescriptorSetCount = into.Length, SetLayouts = layouts };
        fixed (VkDescriptorSet* sets = into)
        {
            GpuDevice.Check(_device.PInvoke.vkAllocateDescriptorSets.Invoke(_device.Handle, &allocate, sets), "vkAllocateDescriptorSets");
        }
    }

    private void Create(int2 size)
    {
        _colour = CreateImage(ColourFormat, size);
        _depth = CreateImage(DepthFormat, size);
        Size = size;
        _generation++;
        _fresh = true;
    }

    private (VkImage Image, VmaAllocation Memory, VkImageView View) CreateImage(VkFormat format, int2 size)
    {
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = format,
            Extent = new VkExtent3D(size.X, size.Y, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.StorageBit | VkImageUsageFlags.SampledBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        var view = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType._2D,
                Format = format,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            },
            null);
        return (image, memory, view);
    }

    private void Destroy()
    {
        foreach (var (image, memory, view) in ((VkImage, VmaAllocation, VkImageView)[])[_colour, _depth])
        {
            _device.DestroyImageView(view, null);
            _gpu.Allocator.DestroyImage(image, memory);
        }
    }
}
