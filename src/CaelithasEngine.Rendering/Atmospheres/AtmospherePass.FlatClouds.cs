using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;

namespace CaelithasEngine.Rendering.Atmospheres;

// The flat cloud layer (CloudQuality.Flat, N10b, docs/design/clouds-and-weather-look.md): the Low and Medium presets'
// clouds. Nothing is traced: the sky composite, the sky objects, the glare's sun and the sky light read one shell from a
// field baked with the noise volumes (clouds.slang's flatMain), the weather's coverage and the shape volume at one
// height over one weather tile, mipped by blits so the horizon reads a mip as wide as its footprint, not a grid
// (atmosphere-common.slang's flatClouds). The Recipe grades it at draw time, so a new coverage needs no bake.
internal sealed unsafe partial class AtmospherePass
{
    // A flat cloud's thickness at type 1, a share of the layer's depth, and 0.35 of it at type 0 (atmosphere-common.slang's
    // flatThickness).
    private const float FlatThickness = 0.5f;

    private void CreateFlatField()
    {
        RequireFormat(_gpu, VkFormat.R8G8B8A8UNorm, VkFormatFeatureFlags.BlitSrcBit | VkFormatFeatureFlags.BlitDstBit, "its flat cloud field's mips");
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = VkFormat.R8G8B8A8UNorm,
            Extent = new VkExtent3D(FlatSide, FlatSide, 1),
            MipLevels = FlatMips,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.StorageBit | VkImageUsageFlags.SampledBit | VkImageUsageFlags.TransferSrcBit | VkImageUsageFlags.TransferDstBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        _flatField = image;
        _flatMemory = memory;
        _flatSampled = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image, ViewType = VkImageViewType._2D, Format = VkFormat.R8G8B8A8UNorm,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = FlatMips, LayerCount = 1 },
            },
            null);
        _flatStorage = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image, ViewType = VkImageViewType._2D, Format = VkFormat.R8G8B8A8UNorm,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            },
            null);
        var sampler = new VkSamplerCreateInfo
        {
            MagFilter = VkFilter.Linear,
            MinFilter = VkFilter.Linear,
            MipmapMode = VkSamplerMipmapMode.Linear,
            AddressModeU = VkSamplerAddressMode.Repeat,
            AddressModeV = VkSamplerAddressMode.Repeat,
            AddressModeW = VkSamplerAddressMode.Repeat,
            MaxLod = FlatMips,
        };
        VkSampler handle;
        GpuDevice.Check(_device.PInvoke.vkCreateSampler.Invoke(_device.Handle, &sampler, null, &handle), "vkCreateSampler");
        _flatSampler = handle;
    }

    // In FreshClouds: every mip out of UNDEFINED into GENERAL, which the bake then fills.
    private void FreshFlatField(VkCommandBuffer commands)
    {
        var barrier = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.BlitBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.TransferWriteBit,
            OldLayout = VkImageLayout.Undefined,
            NewLayout = VkImageLayout.General,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = _flatField,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = FlatMips, LayerCount = 1 },
        };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    // After the noise volumes' bake, in the clouds pass: mip 0 from them, then each mip blitted from the one above, all
    // in GENERAL; the last barrier makes them readable by the composite, the sky objects and compute.
    [HotPath]
    private void BakeFlatField(VkCommandBuffer commands)
    {
        ref var table = ref _device.PInvoke;
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cloudFlat);
        table.vkCmdDispatch.Invoke(commands, FlatSide / 8, FlatSide / 8, 1);
        var written = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit, SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.BlitBit, DstAccessMask = VkAccessFlags2.TransferReadBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &written };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        for (var mip = 1; mip < FlatMips; mip++)
        {
            var from = FlatSide >> (mip - 1);
            var to = FlatSide >> mip;
            var blit = new VkImageBlit
            {
                SrcSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, MipLevel = mip - 1, LayerCount = 1 },
                DstSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, MipLevel = mip, LayerCount = 1 },
            };
            blit.SrcOffsets[1] = new VkOffset3D(from, from, 1);
            blit.DstOffsets[1] = new VkOffset3D(to, to, 1);
            table.vkCmdBlitImage.Invoke(commands, _flatField, VkImageLayout.General, _flatField, VkImageLayout.General, 1, &blit, VkFilter.Linear);
            var blitted = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.BlitBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
                DstStageMask = VkPipelineStageFlags2.BlitBit | VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.FragmentShaderBit,
                DstAccessMask = VkAccessFlags2.TransferReadBit | VkAccessFlags2.ShaderSampledReadBit,
            };
            dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &blitted };
            table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        }
    }
}
