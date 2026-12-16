using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Atmospheres;
using CaelithasEngine.Rendering.Devices;

namespace CaelithasEngine.Rendering.Atmospheres;

// The sky as specular ambient reads it (docs/design/sky-ambient.md): per View a layer holding its sky-view table at
// mip 0 and seven box-filtered mips below it, down to 1 x 1, RGBA16F. The Atmosphere's pass writes it each Frame
// after the sky-view tables (atmosphere.slang's skyMipMain), the Views pass samples it (ambient.slang). It lives for
// the renderer, outside the graph, in GENERAL, so the receivers' set can name it whether or not an Atmosphere draws:
// the first pass to record turns it from UNDEFINED. Owned by the main thread.
internal sealed unsafe class SkyRadiance : IDisposable
{
    public const int Mips = 8;
    public const int Width = AtmosphereReference.SkyViewWidth;
    public const int Height = AtmosphereReference.SkyViewHeight;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly VmaAllocation _memory;
    private readonly VkImageView[] _mips = new VkImageView[Mips];
    private bool _fresh = true;

    public SkyRadiance(GpuDevice gpu)
    {
        _gpu = gpu;
        _device = gpu.Device;
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = AtmospherePass.TableFormat,
            Extent = new VkExtent3D(Width, Height, 1),
            MipLevels = Mips,
            ArrayLayers = AtmospherePass.MaxViews,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.StorageBit | VkImageUsageFlags.SampledBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto };
        GpuDevice.Check(gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        Image = image;
        _memory = memory;
        Sampled = View(0, Mips);
        for (var mip = 0; mip < Mips; mip++)
        {
            _mips[mip] = View(mip, 1);
        }

        var samplerInfo = new VkSamplerCreateInfo
        {
            MagFilter = VkFilter.Linear,
            MinFilter = VkFilter.Linear,
            MipmapMode = VkSamplerMipmapMode.Linear,
            AddressModeU = VkSamplerAddressMode.ClampToEdge,
            AddressModeV = VkSamplerAddressMode.ClampToEdge,
            AddressModeW = VkSamplerAddressMode.ClampToEdge,
            MaxLod = Mips,
        };
        VkSampler sampler;
        GpuDevice.Check(_device.PInvoke.vkCreateSampler.Invoke(_device.Handle, &samplerInfo, null, &sampler), "vkCreateSampler");
        Sampler = sampler;
    }

    public VkImage Image { get; }

    // Every mip of every layer, as a 2D array: what the receivers and skyMipMain's reads sample.
    public VkImageView Sampled { get; }

    // Trilinear, clamped.
    public VkSampler Sampler { get; }

    // One mip of every layer, to write.
    public VkImageView Mip(int mip) => _mips[mip];

    // Before its first use: from UNDEFINED to GENERAL, with nothing in it until the Atmosphere writes it.
    [HotPath]
    public void EnsureReady(VkCommandBuffer commands)
    {
        if (!_fresh)
        {
            return;
        }

        var barrier = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.None,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.FragmentShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.Undefined,
            NewLayout = VkImageLayout.General,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = Image,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = Mips, LayerCount = AtmospherePass.MaxViews },
        };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        _fresh = false;
    }

    public void Dispose()
    {
        _device.PInvoke.vkDestroySampler.Invoke(_device.Handle, Sampler, null);
        foreach (var view in _mips)
        {
            _device.DestroyImageView(view, null);
        }

        _device.DestroyImageView(Sampled, null);
        _gpu.Allocator.DestroyImage(Image, _memory);
    }

    private VkImageView View(int mip, int count) => _device.CreateImageView(
        new VkImageViewCreateInfo
        {
            Image = Image,
            ViewType = VkImageViewType._2DArray,
            Format = AtmospherePass.TableFormat,
            SubresourceRange = new VkImageSubresourceRange
            {
                AspectMask = VkImageAspectFlags.ColorBit, BaseMipLevel = mip, LevelCount = count, LayerCount = AtmospherePass.MaxViews,
            },
        },
        null);
}
