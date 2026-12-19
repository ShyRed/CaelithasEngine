using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Views;

// The pass on the GPU: one R32_SFLOAT image (a base storage format: R8 needs shaderStorageImageExtendedFormats) the size of the Scene Target, outside the graph, in GENERAL, as GTAO's are,
// written per View between its depth pre-pass and its shading, inside the window where GTAO reads the same depth
// (ViewPass.RecordDepthReads), and named by the receivers' set (ShadowMaps). A View's shading reads its area before a
// later View's pass writes over it, so one image serves every View. A new size waits for the GPU to idle. Owned by
// the main thread.
internal sealed unsafe partial class ContactShadows : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/contact-shadows.slang", "contactShadows");

    private const VkFormat Format = VkFormat.R32SFloat;
    private const int Bindings = 3;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly VkShaderModule _module;
    private readonly VkSampler _nearest;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkPipeline _pipeline;
    private readonly VkDescriptorSet[] _sets = new VkDescriptorSet[Swapchain.FramesInFlight];
    private readonly VkImageView[] _setDepth = new VkImageView[Swapchain.FramesInFlight];
    private readonly VkImageView[] _setNormals = new VkImageView[Swapchain.FramesInFlight];
    private readonly int[] _setGeneration = new int[Swapchain.FramesInFlight];
    private VkImage _image;
    private VkImageView _view;
    private VmaAllocation _memory;
    private int _generation;
    private bool _fresh;

    public ContactShadows(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's contact shadows shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"contact-shadows.slang's push constants take {shader.Layout.PushConstantBytes} bytes and ContactShadows.Push {sizeof(Push)}: make the two layouts match.");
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
        };
        VkSampler sampler;
        GpuDevice.Check(table.vkCreateSampler.Invoke(handle, &samplerInfo, null, &sampler), "vkCreateSampler");
        _nearest = sampler;

        // 0: the depth target; 1: the thin G-buffer's normals; 2: the result.
        var bindings = stackalloc VkDescriptorSetLayoutBinding[Bindings];
        for (var i = 0; i < Bindings; i++)
        {
            bindings[i] = new VkDescriptorSetLayoutBinding
            {
                Binding = i,
                DescriptorType = i switch
                {
                    0 => VkDescriptorType.CombinedImageSampler,
                    1 => VkDescriptorType.SampledImage,
                    _ => VkDescriptorType.StorageImage,
                },
                DescriptorCount = 1,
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
        sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = _sets.Length };
        sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.SampledImage, DescriptorCount = _sets.Length };
        sizes[2] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = _sets.Length };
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

        // A request with one entry point compiles it as main.
        fixed (byte* name = "main\0"u8)
        {
            var info = new VkComputePipelineCreateInfo
            {
                Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Module = _module, Name = name },
                Layout = _layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(table.vkCreateComputePipelines.Invoke(handle, cache, 1, &info, null, &pipeline), "vkCreateComputePipelines");
            _pipeline = pipeline;
        }

        Create(new int2(1, 1));
    }

    // The image's size: the Scene Target's.
    public int2 Size { get; private set; }

    // What the receivers' set names, read with Load at a pixel; and the image, for tests to read back.
    public VkImageView Result => _view;

    public VkImage Image => _image;

    public VkSampler Sampler => _nearest;

    // Bumped each time the image is made, so a descriptor set naming the old one is rewritten even when the driver hands
    // the new view the old handle.
    public int Generation => _generation;

    // In the cull pass, before the Views pass binds the receivers' set: an image for this Scene Target. A new size waits
    // for the Frames in flight.
    public void Match(int2 target)
    {
        if (target == Size || target.X <= 0 || target.Y <= 0)
        {
            return;
        }

        _gpu.WaitIdle();
        Destroy();
        Create(target);
    }

    // Before the receivers' set is first read: the image in GENERAL and cleared to 1, lit, so a View whose pass is off
    // reads defined texels (it reads none: its contactArea is 0).
    [HotPath]
    public void EnsureReady(VkCommandBuffer commands)
    {
        if (!_fresh)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        var barrier = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.None,
            DstStageMask = VkPipelineStageFlags2.ClearBit,
            DstAccessMask = VkAccessFlags2.TransferWriteBit,
            OldLayout = VkImageLayout.Undefined,
            NewLayout = VkImageLayout.General,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = _image,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
        };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &barrier };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        var clear = default(VkClearColorValue);
        clear.Float32[0] = 1f;
        var subresources = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 };
        table.vkCmdClearColorImage.Invoke(commands, _image, VkImageLayout.General, &clear, 1, &subresources);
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

    // In the Views pass, inside the window where the depth target is read-only and the normals sampled
    // (ViewPass.RecordDepthReads), after its barrier from an earlier View's shading reads: this View's march over its area.
    [HotPath]
    public void Record(VkCommandBuffer commands, int slot, VkImageView depthView, VkImageView normalsView, in ContactView view)
    {
        ref var table = ref _device.PInvoke;
        var set = SetFor(slot, depthView, normalsView);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
        var push = new Push { Projection = view.Projection, Area = view.Area, ToLight = view.ToLight, Jitter = view.Jitter };
        table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit, 0, sizeof(Push), &push);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _pipeline);
        table.vkCmdDispatch.Invoke(commands, (view.Area.Z + 7) / 8, (view.Area.W + 7) / 8, 1);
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
        table.vkDestroySampler.Invoke(handle, _nearest, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    private VkDescriptorSet SetFor(int slot, VkImageView depthView, VkImageView normalsView)
    {
        if (ReceiverImages.Bits(_setDepth[slot]) != ReceiverImages.Bits(depthView) || ReceiverImages.Bits(_setNormals[slot]) != ReceiverImages.Bits(normalsView)
            || _setGeneration[slot] != _generation)
        {
            var infos = stackalloc VkDescriptorImageInfo[Bindings];
            infos[0] = new VkDescriptorImageInfo { Sampler = _nearest, ImageView = depthView, ImageLayout = VkImageLayout.DepthStencilReadOnlyOptimal };
            infos[1] = new VkDescriptorImageInfo { ImageView = normalsView, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            infos[2] = new VkDescriptorImageInfo { ImageView = _view, ImageLayout = VkImageLayout.General };
            var writes = stackalloc VkWriteDescriptorSet[Bindings];
            var set = _sets[slot];
            writes[0] = new VkWriteDescriptorSet { DstSet = set, DstBinding = 0, DescriptorCount = 1, DescriptorType = VkDescriptorType.CombinedImageSampler, ImageInfo = infos };
            writes[1] = new VkWriteDescriptorSet { DstSet = set, DstBinding = 1, DescriptorCount = 1, DescriptorType = VkDescriptorType.SampledImage, ImageInfo = infos + 1 };
            writes[2] = new VkWriteDescriptorSet { DstSet = set, DstBinding = 2, DescriptorCount = 1, DescriptorType = VkDescriptorType.StorageImage, ImageInfo = infos + 2 };
            _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, Bindings, writes, 0, null);
            _setDepth[slot] = depthView;
            _setNormals[slot] = normalsView;
            _setGeneration[slot] = _generation;
        }

        return _sets[slot];
    }

    private void Create(int2 size)
    {
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = Format,
            Extent = new VkExtent3D(size.X, size.Y, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.StorageBit | VkImageUsageFlags.SampledBit | VkImageUsageFlags.TransferDstBit | VkImageUsageFlags.TransferSrcBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        _image = image;
        _memory = memory;
        _view = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType._2D,
                Format = Format,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            },
            null);
        Size = size;
        _generation++;
        _fresh = true;
    }

    private void Destroy()
    {
        _device.DestroyImageView(_view, null);
        _gpu.Allocator.DestroyImage(_image, _memory);
    }

    // contact-shadows.slang's push constants.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Push
    {
        public float4 Projection;
        public int4 Area;
        public float4 ToLight;
        public float4 Jitter;
    }
}

// One View for contact shadows: its projection scales and near plane, its area in the Scene Target's pixels, the
// casting light in its view axes, and its TAA jitter in NDC units with the noise's phase (-1 without TAA) and steps.
internal readonly record struct ContactView(float4 Projection, int4 Area, float4 ToLight, float4 Jitter);
