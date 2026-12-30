using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Views;

// The sun's shadow maps on the GPU (engine/shaders/shadows.slang): one D32_SFLOAT array image, a layer per cascade,
// kept across Frames so a cached cascade keeps its map and redraws only its dirty rects (SunShadows), sampled with
// wrap as a cached layer is stored; a view per layer to draw into and one of the
// whole array to sample with a GREATER_OR_EQUAL compare sampler; and one descriptor set per frame slot, set 1 of every
// receiver's pipeline layout, which also names what the ambient reads (ambient.slang): the sky radiance image, this
// Frame's GTAO and its depth, the canopy map and this Frame's contact shadows, as ReceiverImages gives them. The image waits in SHADER_READ_ONLY between Frames; the shadows pass turns it into a
// depth attachment and back, with its own barriers, as the graph does not track it. A new size retires the old image
// once the Frames in flight are done with it.
internal sealed unsafe class ShadowMaps : IDisposable
{
    public const VkFormat Format = VkFormat.D32SFloat;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly VkSampler _sampler;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet[] _sets = new VkDescriptorSet[Swapchain.FramesInFlight];
    private readonly int[] _written = new int[Swapchain.FramesInFlight];
    private readonly ReceiverImages[] _writtenImages = new ReceiverImages[Swapchain.FramesInFlight];
    private ReceiverImages _images;
    private readonly VkImageView[] _layers = new VkImageView[ShadowSettings.MaxCascades];
    private readonly List<(long Frame, Maps Maps)> _retired = [];
    private VkImage _image;
    private VmaAllocation _memory;
    private VkImageView _array;
    private long _frames;
    private int _generation;
    private bool _fresh;

    public ShadowMaps(GpuDevice gpu)
    {
        _gpu = gpu;
        _device = gpu.Device;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        var samplerInfo = new VkSamplerCreateInfo
        {
            MagFilter = VkFilter.Linear,
            MinFilter = VkFilter.Linear,
            MipmapMode = VkSamplerMipmapMode.Nearest,
            // A cached cascade's layer wraps (SunShadows); shadows.slang holds every tap inside its cascade's box first.
            AddressModeU = VkSamplerAddressMode.Repeat,
            AddressModeV = VkSamplerAddressMode.Repeat,
            AddressModeW = VkSamplerAddressMode.ClampToEdge,
            CompareEnable = true,
            CompareOp = VkCompareOp.GreaterOrEqual,
        };
        VkSampler sampler;
        GpuDevice.Check(table.vkCreateSampler.Invoke(handle, &samplerInfo, null, &sampler), "vkCreateSampler");
        _sampler = sampler;
        SetLayout = CreateSetLayout(_device);
        var sizes = stackalloc VkDescriptorPoolSize[2];
        sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = ReceiverImages * _sets.Length };
        sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageBuffer, DescriptorCount = ReceiverBuffers * _sets.Length };
        var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = _sets.Length, PoolSizeCount = 2, PoolSizes = sizes };
        VkDescriptorPool pool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        _pool = pool;
        var layouts = stackalloc VkDescriptorSetLayout[_sets.Length];
        for (var i = 0; i < _sets.Length; i++)
        {
            layouts[i] = SetLayout;
        }

        var allocateInfo = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = _sets.Length, SetLayouts = layouts };
        fixed (VkDescriptorSet* sets = _sets)
        {
            GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocateInfo, sets), "vkAllocateDescriptorSets");
        }

        Resize(1, 1);
    }

    // Set 1 of a receiver's pipeline layout: the maps as one combined image sampler.
    public VkDescriptorSetLayout SetLayout { get; }

    // Counts the images made, so the cached cascades know when theirs is new and holds none of what they drew.
    public int Generation => _generation;

    // The maps' side in texels and their layers.
    public int Size { get; private set; }

    public int Layers { get; private set; }

    // For tests that read a map back: the image, in SHADER_READ_ONLY between Frames.
    internal VkImage Image => _image;

    // The bindings of set 1: the maps, ambient.slang's eight images, then lights.slang's: the cells and the lights, two
    // buffers, and the lights' shadow maps.
    public const int ReceiverImages = 10;
    public const int ReceiverBuffers = 2;
    public const int ReceiverBindings = ReceiverImages + ReceiverBuffers;
    private const int FirstBuffer = 9;

    private static bool IsBuffer(int binding) => binding is >= FirstBuffer and < FirstBuffer + ReceiverBuffers;

    // What the receivers' set names beside the maps this Frame, all in GENERAL. Set before the slot records.
    public void Use(in ReceiverImages images) => _images = images;

    // The receivers' set 1, made to name the current maps and images before the slot records.
    [HotPath]
    public VkDescriptorSet Set(int slot)
    {
        if (_written[slot] != _generation || !_writtenImages[slot].Same(_images))
        {
            var images = _images;
            var infos = stackalloc VkDescriptorImageInfo[ReceiverBindings];
            infos[0] = new VkDescriptorImageInfo { Sampler = _sampler, ImageView = _array, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            infos[1] = new VkDescriptorImageInfo { Sampler = images.SkySampler, ImageView = images.Sky, ImageLayout = VkImageLayout.General };
            infos[2] = new VkDescriptorImageInfo { Sampler = images.OcclusionSampler, ImageView = images.Occlusion, ImageLayout = VkImageLayout.General };
            infos[3] = new VkDescriptorImageInfo { Sampler = images.OcclusionSampler, ImageView = images.OcclusionDepth, ImageLayout = VkImageLayout.General };
            infos[4] = new VkDescriptorImageInfo { Sampler = images.CanopySampler, ImageView = images.Canopy, ImageLayout = VkImageLayout.General };
            infos[5] = new VkDescriptorImageInfo { Sampler = images.OcclusionSampler, ImageView = images.Contact, ImageLayout = VkImageLayout.General };
            infos[6] = new VkDescriptorImageInfo { Sampler = images.CanopySampler, ImageView = images.CloudShadow, ImageLayout = VkImageLayout.General };
            infos[7] = new VkDescriptorImageInfo { Sampler = images.GroundSampler, ImageView = images.GroundSward, ImageLayout = VkImageLayout.General };
            infos[8] = new VkDescriptorImageInfo { Sampler = images.GroundSampler, ImageView = images.GroundMap, ImageLayout = VkImageLayout.General };
            var buffers = stackalloc VkDescriptorBufferInfo[ReceiverBuffers];
            buffers[0] = new VkDescriptorBufferInfo { Buffer = images.LightCells.Buffer, Range = (Brutal.ByteSize64)images.LightCells.Bytes };
            buffers[1] = new VkDescriptorBufferInfo { Buffer = images.Lights.Buffer, Range = (Brutal.ByteSize64)images.Lights.Bytes };
            infos[FirstBuffer + ReceiverBuffers] = new VkDescriptorImageInfo { Sampler = images.LocalShadowSampler, ImageView = images.LocalShadows, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            var writes = stackalloc VkWriteDescriptorSet[ReceiverBindings];
            for (var i = 0; i < ReceiverBindings; i++)
            {
                writes[i] = new VkWriteDescriptorSet
                {
                    DstSet = _sets[slot],
                    DstBinding = i,
                    DescriptorCount = 1,
                    DescriptorType = IsBuffer(i) ? VkDescriptorType.StorageBuffer : VkDescriptorType.CombinedImageSampler,
                    ImageInfo = IsBuffer(i) ? null : infos + i,
                    BufferInfo = IsBuffer(i) ? buffers + (i - FirstBuffer) : null,
                };
            }

            _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, ReceiverBindings, writes, 0, null);
            _written[slot] = _generation;
            _writtenImages[slot] = images;
        }

        return _sets[slot];
    }

    // The whole array's view, for StillMaps.
    public VkImageView All => _array;

    // A layer's view, to draw a cascade into.
    public VkImageView Layer(int layer) => _layers[layer];

    // The receivers' set layout, for any pipeline layout that samples the maps or the ambient's images: ten combined
    // image samplers and the local lights' two buffers, read by fragment shaders and by the grass's blade pass, which takes each blade's sun visibility.
    public static VkDescriptorSetLayout CreateSetLayout(Device device)
    {
        var bindings = stackalloc VkDescriptorSetLayoutBinding[ReceiverBindings];
        for (var i = 0; i < ReceiverBindings; i++)
        {
            bindings[i] = new VkDescriptorSetLayoutBinding
            {
                Binding = i, DescriptorType = IsBuffer(i) ? VkDescriptorType.StorageBuffer : VkDescriptorType.CombinedImageSampler, DescriptorCount = 1, StageFlags = VkShaderStageFlags.FragmentBit | VkShaderStageFlags.ComputeBit,
            };
        }

        var info = new VkDescriptorSetLayoutCreateInfo { BindingCount = ReceiverBindings, Bindings = bindings };
        VkDescriptorSetLayout layout;
        GpuDevice.Check(device.PInvoke.vkCreateDescriptorSetLayout.Invoke(device.Handle, &info, null, &layout), "vkCreateDescriptorSetLayout");
        return layout;
    }

    // Once a Frame, on the main thread: maps of the size and layers the settings ask for, at least 1 x 1 x 1. The old
    // ones are destroyed once no Frame in flight reads them.
    public void Update(int size, int layers)
    {
        _frames++;
        for (var i = _retired.Count - 1; i >= 0; i--)
        {
            if (_frames - _retired[i].Frame > Swapchain.FramesInFlight)
            {
                Destroy(_retired[i].Maps);
                _retired.RemoveAt(i);
            }
        }

        size = Math.Max(size, 1);
        layers = Math.Max(layers, 1);
        if (size != Size || layers != Layers)
        {
            _retired.Add((_frames, new Maps(_image, _memory, _array, [.. _layers])));
            Resize(size, layers);
        }
    }

    // In the shadows pass, before drawing: a fresh image cleared to 0, which lights everything, and every layer turned
    // from what the last Frame's receivers read into a depth attachment. Layers not drawn this Frame keep their maps.
    [HotPath]
    public void ToDrawing(VkCommandBuffer commands)
    {
        ref var table = ref _device.PInvoke;
        var range = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.DepthBit, LevelCount = 1, LayerCount = Layers };
        var barrier = new VkImageMemoryBarrier2
        {
            // The receivers that read last Frame: fragment shaders, and the grass's blade pass in compute.
            SrcStageMask = VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit,
            SrcAccessMask = VkAccessFlags2.None,
            DstStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit,
            DstAccessMask = VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit,
            OldLayout = _fresh ? VkImageLayout.Undefined : VkImageLayout.ShaderReadOnlyOptimal,
            NewLayout = VkImageLayout.DepthAttachmentOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = _image,
            SubresourceRange = range,
        };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &barrier };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        if (_fresh)
        {
            // Every layer starts at the far side of its box, lit, until its cascade first draws.
            for (var layer = 0; layer < Layers; layer++)
            {
                ClearLayer(commands, layer);
            }

            _fresh = false;
        }
    }

    // After drawing, or on a Frame that draws none while the image is fresh: every layer to what receivers read.
    [HotPath]
    public void ToReading(VkCommandBuffer commands)
    {
        if (_fresh)
        {
            ToDrawing(commands);
        }

        var range = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.DepthBit, LevelCount = 1, LayerCount = Layers };
        var barrier = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit,
            SrcAccessMask = VkAccessFlags2.DepthStencilAttachmentWriteBit,
            DstStageMask = VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.DepthAttachmentOptimal,
            NewLayout = VkImageLayout.ShaderReadOnlyOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = _image,
            SubresourceRange = range,
        };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    // Whether the image has never been made readable: the shadows pass must run its barriers even with nothing to draw.
    public bool Fresh => _fresh;

    public void Dispose()
    {
        foreach (var (_, maps) in _retired)
        {
            Destroy(maps);
        }

        _retired.Clear();
        Destroy(new Maps(_image, _memory, _array, _layers));
        ref var table = ref _device.PInvoke;
        table.vkDestroyDescriptorPool.Invoke(_device.Handle, _pool, null);
        table.vkDestroyDescriptorSetLayout.Invoke(_device.Handle, SetLayout, null);
        table.vkDestroySampler.Invoke(_device.Handle, _sampler, null);
    }

    // A layer cleared to depth 0 inside a rendering scope of its own.
    private void ClearLayer(VkCommandBuffer commands, int layer)
    {
        var depth = new VkRenderingAttachmentInfo
        {
            ImageView = _layers[layer],
            ImageLayout = VkImageLayout.DepthAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        depth.ClearValue.DepthStencil.Depth = 0f;
        var rendering = new VkRenderingInfo
        {
            RenderArea = new VkRect2D { Extent = new VkExtent2D(Size, Size) },
            LayerCount = 1,
            DepthAttachment = &depth,
        };
        ref var table = ref _device.PInvoke;
        table.vkCmdBeginRendering.Invoke(commands, &rendering);
        table.vkCmdEndRendering.Invoke(commands);
    }

    private void Resize(int size, int layers)
    {
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = Format,
            Extent = new VkExtent3D(size, size, 1),
            MipLevels = 1,
            ArrayLayers = layers,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.DepthStencilAttachmentBit | VkImageUsageFlags.SampledBit | VkImageUsageFlags.TransferSrcBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        _image = image;
        _memory = memory;
        _array = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType._2DArray,
                Format = Format,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.DepthBit, LevelCount = 1, LayerCount = layers },
            },
            null);
        Array.Clear(_layers);
        for (var layer = 0; layer < layers; layer++)
        {
            _layers[layer] = _device.CreateImageView(
                new VkImageViewCreateInfo
                {
                    Image = image,
                    ViewType = VkImageViewType._2D,
                    Format = Format,
                    SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.DepthBit, LevelCount = 1, BaseArrayLayer = layer, LayerCount = 1 },
                },
                null);
        }

        Size = size;
        Layers = layers;
        _generation++;
        _fresh = true;
    }

    private void Destroy(in Maps maps)
    {
        if (maps.Image.IsNull())
        {
            return;
        }

        foreach (var layer in maps.Layers)
        {
            if (!layer.IsNull())
            {
                _device.DestroyImageView(layer, null);
            }
        }

        _device.DestroyImageView(maps.Array, null);
        _gpu.Allocator.DestroyImage(maps.Image, maps.Memory);
    }

    private readonly record struct Maps(VkImage Image, VmaAllocation Memory, VkImageView Array, VkImageView[] Layers);
}

// What the receivers' set names beside the shadow maps (ShadowMaps.Use): the sky radiance image, this Frame's GTAO
// and its depth, the canopy map, each with its sampler, this Frame's contact shadows, read with GTAO's sampler, and the
// clouds' shadow map (the canopy map's stand-in without an Atmosphere, never read then), with the canopy's, and the
// Ground Cover map's two images with their sampler. The
// GTAO and contact images are remade on a resize, and their generations tell new views from old ones that the driver
// gave the same handles; the sky and canopy images live as long as the pass.
internal readonly struct ReceiverImages(
    VkImageView sky,
    VkSampler skySampler,
    VkImageView occlusion,
    VkImageView occlusionDepth,
    VkSampler occlusionSampler,
    VkImageView canopy,
    VkSampler canopySampler,
    int occlusionGeneration,
    VkImageView contact,
    int contactGeneration,
    VkImageView cloudShadow,
    VkImageView groundSward,
    VkImageView groundMap,
    VkSampler groundSampler,
    (VkBuffer Buffer, long Bytes) lightCells,
    (VkBuffer Buffer, long Bytes) lights,
    VkImageView localShadows,
    VkSampler localShadowSampler,
    int localShadowGeneration)
{
    public (VkBuffer Buffer, long Bytes) LightCells { get; } = lightCells;

    public (VkBuffer Buffer, long Bytes) Lights { get; } = lights;

    public VkImageView LocalShadows { get; } = localShadows;

    public VkSampler LocalShadowSampler { get; } = localShadowSampler;

    public int LocalShadowGeneration { get; } = localShadowGeneration;

    public VkImageView Sky { get; } = sky;
    public VkSampler SkySampler { get; } = skySampler;
    public VkImageView Occlusion { get; } = occlusion;
    public VkImageView OcclusionDepth { get; } = occlusionDepth;
    public VkSampler OcclusionSampler { get; } = occlusionSampler;
    public VkImageView Canopy { get; } = canopy;
    public VkSampler CanopySampler { get; } = canopySampler;

    public int OcclusionGeneration { get; } = occlusionGeneration;

    public VkImageView Contact { get; } = contact;

    public int ContactGeneration { get; } = contactGeneration;

    public VkImageView CloudShadow { get; } = cloudShadow;

    public VkImageView GroundSward { get; } = groundSward;

    public VkImageView GroundMap { get; } = groundMap;

    public VkSampler GroundSampler { get; } = groundSampler;

    // Whether both name the same handles, compared as bits: the handles' own Equals boxes.
    public bool Same(in ReceiverImages other) =>
        OcclusionGeneration == other.OcclusionGeneration && ContactGeneration == other.ContactGeneration && LocalShadowGeneration == other.LocalShadowGeneration && Bits(Contact) == Bits(other.Contact) && Bits(Sky) == Bits(other.Sky) && Bits(SkySampler) == Bits(other.SkySampler)
        && Bits(Occlusion) == Bits(other.Occlusion) && Bits(OcclusionDepth) == Bits(other.OcclusionDepth)
        && Bits(OcclusionSampler) == Bits(other.OcclusionSampler)
        && Bits(Canopy) == Bits(other.Canopy) && Bits(CanopySampler) == Bits(other.CanopySampler) && Bits(CloudShadow) == Bits(other.CloudShadow)
        && Bits(GroundSward) == Bits(other.GroundSward) && Bits(GroundMap) == Bits(other.GroundMap) && Bits(GroundSampler) == Bits(other.GroundSampler);

    public static ulong Bits(VkImageView view) => System.Runtime.CompilerServices.Unsafe.BitCast<VkImageView, ulong>(view);

    public static ulong Bits(VkSampler sampler) => System.Runtime.CompilerServices.Unsafe.BitCast<VkSampler, ulong>(sampler);
}
