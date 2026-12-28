using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Lights;

// The local lights' shadow maps on the GPU: one depth image of six layers a light that casts, a cube each, kept across
// Frames as a standing light keeps what it drew; a view per layer to draw into and one of all cubes to sample with a
// GREATER_OR_EQUAL compare (lights.slang). Between Frames it waits in SHADER_READ_ONLY, with barriers of its own, as the
// sun's maps do (ShadowMaps). A new size retires the old image once the Frames in flight are done with it.
internal sealed unsafe class LocalShadowMaps : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly VkSampler _sampler;
    private readonly VkImageView[] _layers = new VkImageView[LocalShadows.MostLights * LocalShadows.Faces];
    private readonly List<(long Frame, Maps Maps)> _retired = [];
    private VkImage _image;
    private VmaAllocation _memory;
    private VkImageView _cubes;
    private long _frames;
    private bool _fresh;

    public LocalShadowMaps(GpuDevice gpu)
    {
        _gpu = gpu;
        _device = gpu.Device;
        Supported = (gpu.EnabledFeatures & DeviceFeatures.ImageCubeArray) != 0;
        var info = new VkSamplerCreateInfo
        {
            MagFilter = VkFilter.Linear,
            MinFilter = VkFilter.Linear,
            MipmapMode = VkSamplerMipmapMode.Nearest,
            AddressModeU = VkSamplerAddressMode.ClampToEdge,
            AddressModeV = VkSamplerAddressMode.ClampToEdge,
            AddressModeW = VkSamplerAddressMode.ClampToEdge,
            CompareEnable = true,
            CompareOp = VkCompareOp.GreaterOrEqual,
        };
        VkSampler sampler;
        GpuDevice.Check(_device.PInvoke.vkCreateSampler.Invoke(_device.Handle, &info, null, &sampler), "vkCreateSampler");
        _sampler = sampler;
        Resize(1, 1);
    }

    // Whether the device samples arrays of cubes; without, no local light casts.
    public bool Supported { get; }

    // Counts the images made: a new one holds nothing of what was drawn.
    public int Generation { get; private set; }

    public int Size { get; private set; }

    public int Lights { get; private set; }

    public VkImageView Cubes => _cubes;

    public VkSampler Sampler => _sampler;

    // Whether the image was never made readable: the shadows pass must then run its barriers with nothing to draw.
    public bool Fresh => _fresh;

    public VkImageView Layer(LightFace face) => _layers[(face.Slot * LocalShadows.Faces) + face.Face];

    // Once a Frame, on the main thread: room for this many lights' cubes, at least one texel a side.
    public void Update(int size, int lights)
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

        (size, lights) = (Math.Max(size, 1), Math.Max(lights, 1));
        if (size != Size || lights != Lights)
        {
            _retired.Add((_frames, new Maps(_image, _memory, _cubes, [.. _layers])));
            Resize(size, lights);
        }
    }

    // In the shadows pass: from what the last Frame's receivers read to a depth attachment, and back.
    [HotPath]
    public void ToDrawing(VkCommandBuffer commands)
    {
        Turn(
            commands, _fresh ? VkImageLayout.Undefined : VkImageLayout.ShaderReadOnlyOptimal, VkImageLayout.DepthAttachmentOptimal,
            VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.None,
            VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit,
            VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit);
        _fresh = false;
    }

    [HotPath]
    public void ToReading(VkCommandBuffer commands) => Turn(
        commands, VkImageLayout.DepthAttachmentOptimal, VkImageLayout.ShaderReadOnlyOptimal,
        VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit, VkAccessFlags2.DepthStencilAttachmentWriteBit,
        VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderSampledReadBit);

    public void Dispose()
    {
        foreach (var (_, maps) in _retired)
        {
            Destroy(maps);
        }

        _retired.Clear();
        Destroy(new Maps(_image, _memory, _cubes, _layers));
        _device.PInvoke.vkDestroySampler.Invoke(_device.Handle, _sampler, null);
    }

    [HotPath]
    private void Turn(
        VkCommandBuffer commands, VkImageLayout from, VkImageLayout to, VkPipelineStageFlags2 after, VkAccessFlags2 wrote, VkPipelineStageFlags2 before, VkAccessFlags2 access)
    {
        var barrier = new VkImageMemoryBarrier2
        {
            SrcStageMask = after,
            SrcAccessMask = wrote,
            DstStageMask = before,
            DstAccessMask = access,
            OldLayout = from,
            NewLayout = to,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = _image,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.DepthBit, LevelCount = 1, LayerCount = Lights * LocalShadows.Faces },
        };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    private void Resize(int size, int lights)
    {
        var layers = lights * LocalShadows.Faces;
        var info = new VkImageCreateInfo
        {
            Flags = VkImageCreateFlags.CubeCompatibleBit,
            ImageType = VkImageType._2D,
            Format = ShadowMaps.Format,
            Extent = new VkExtent3D(size, size, 1),
            MipLevels = 1,
            ArrayLayers = layers,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.DepthStencilAttachmentBit | VkImageUsageFlags.SampledBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        (_image, _memory) = (image, memory);
        _cubes = View(image, Supported ? VkImageViewType.CubeArray : VkImageViewType.Cube, 0, Supported ? layers : LocalShadows.Faces);
        Array.Clear(_layers);
        for (var layer = 0; layer < layers; layer++)
        {
            _layers[layer] = View(image, VkImageViewType._2D, layer, 1);
        }

        (Size, Lights, _fresh) = (size, lights, true);
        Generation++;
    }

    private VkImageView View(VkImage image, VkImageViewType type, int first, int count) => _device.CreateImageView(
        new VkImageViewCreateInfo
        {
            Image = image,
            ViewType = type,
            Format = ShadowMaps.Format,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.DepthBit, LevelCount = 1, BaseArrayLayer = first, LayerCount = count },
        },
        null);

    private void Destroy(in Maps maps)
    {
        foreach (var layer in maps.Layers)
        {
            if (!layer.IsNull())
            {
                _device.DestroyImageView(layer, null);
            }
        }

        _device.DestroyImageView(maps.Cubes, null);
        _gpu.Allocator.DestroyImage(maps.Image, maps.Memory);
    }

    private readonly record struct Maps(VkImage Image, VmaAllocation Memory, VkImageView Cubes, VkImageView[] Layers);
}
