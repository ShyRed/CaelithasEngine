using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Atmospheres;

// The flat cloud layer (CloudQuality.Flat, #266, docs/design/clouds-and-weather-look.md): the Low and Medium presets'
// clouds. A ray of a few taps (clouds-flat.slang) marches a field of the volumetric layer's columns, the height each starts
// and ends at over one weather tile.
// - The rays go into this Frame's cloud buffer, at half the Scene Target's size, which the sky composite and the sky
//   objects read as they read the volumetric layer's. They are traced in the sky pass, before the
//   composite, once the surfaces are drawn, so sky that nothing shows costs a few depth reads. A Frame marches one pixel of
//   each 4 x 4 block, of each 2 x 2 while the camera turns, and keeps the rest from the last Frame, turned with the camera
//   (flatKeepMain).
// - The field is baked by clouds.slang's flatMain when the noise volumes or the Recipe's layer change, and mipped by
//   blits. It is made when a View first draws the flat layer; until then a 1 x 1 image stands in, so High holds no memory.
// - The clouds' shadow map and their share of the sky light are the volumetric layer's own, the map at a quarter of the
//   side (AtmospherePass.CloudShadows.cs).
// Owned by the main thread; recording allocates nothing.
internal sealed unsafe partial class AtmospherePass
{
    private const VkFormat FlatFormat = VkFormat.R8G8B8A8UNorm;

    // Scene Target pixels per flat cloud buffer pixel along each axis.
    private const int FlatDivisor = 2;

    // How far the camera turns in a Frame, in buffer pixels, before the blocks a Frame marches a pixel of shrink.
    private const double FlatTurn = 0.5;

    // The longest step of the camera in a Frame, metres, that kept pixels bear: they hold no parallax and no nearer distance,
    // so on a fall through the clouds they would seem to lie behind the ground. A longer one marches every pixel.
    private const double FlatStep = 5;

    private VkPipeline _cloudFlat;
    private VkPipeline _cloudFlatNear;
    private VkPipeline _cloudFlatTrace;
    private VkPipeline _cloudFlatKeep;
    private VkSampler _flatSampler;
    private VkImage _flatField;
    private VmaAllocation _flatMemory;
    private VkImageView _flatSampled;
    private VkImageView _flatStorage;
    private int _flatSide;
    private int _flatMips;
    private bool _flatFresh;
    private (ulong Seed, float4 Layer) _flatBaked;

    // The field's side in texels, a power of two of at least 8, at most clouds.slang's FlatLine, set before the
    // flat layer first draws: 37.5 m a texel, as fine as the shape volume. A test keeps lavapipe's bake short with a
    // smaller one.
    internal int FlatFieldSide { get; set; } = 1024;

    // Whether the Views draw the flat layer this Frame.
    private bool DrawsFlat => _content.Clouds == CloudQuality.Flat;

    private int Divisor => DrawsFlat ? FlatDivisor : CloudDivisor;

    // The tallest top a cloud of the Recipe's type can have, a share of the layer's depth: densityAt's `tallest` at the
    // most the type noise gives and the middle of a patch.
    private static double FlatTallest(double type) => 0.3 + (0.7 * Math.Clamp(type * 1.4, 0, 1));

    // In Prepare: the cloud buffer at the size the layer drawn takes, and the field at its full side once a View draws the
    // flat layer, with the GPU idle for either.
    private void EnsureFlatField()
    {
        if (_content.Clouds != CloudQuality.Off && Divisor != _cloudDivisor)
        {
            _cloudDivisor = Divisor;
            _gpu.WaitIdle();
            SizeClouds();
        }

        if (!DrawsFlat || _flatSide == FlatFieldSide)
        {
            return;
        }

        _gpu.WaitIdle();
        DestroyFlatField();
        CreateFlatField(FlatFieldSide);
        for (var p = 0; p < 2; p++)
        {
            WriteCloudSet(p);
        }
    }

    private void CreateFlatField(int side)
    {
        _flatSide = side;
        _flatMips = 1 + int.Log2(side);
        _flatFresh = true;
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._2D,
            Format = FlatFormat,
            Extent = new VkExtent3D(side, side, 1),
            MipLevels = _flatMips,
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
        _flatSampled = FlatView(_flatMips);
        _flatStorage = FlatView(1);
    }

    private VkImageView FlatView(int mips) => _device.CreateImageView(
        new VkImageViewCreateInfo
        {
            Image = _flatField, ViewType = VkImageViewType._2D, Format = FlatFormat,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = mips, LayerCount = 1 },
        },
        null);

    private void DestroyFlatField()
    {
        _device.DestroyImageView(_flatSampled, null);
        _device.DestroyImageView(_flatStorage, null);
        _gpu.Allocator.DestroyImage(_flatField, _flatMemory);
    }

    private VkSampler CreateFlatSampler()
    {
        var info = new VkSamplerCreateInfo
        {
            MagFilter = VkFilter.Linear,
            MinFilter = VkFilter.Linear,
            MipmapMode = VkSamplerMipmapMode.Linear,
            AddressModeU = VkSamplerAddressMode.Repeat,
            AddressModeV = VkSamplerAddressMode.Repeat,
            AddressModeW = VkSamplerAddressMode.Repeat,
            MaxLod = 16,
        };
        VkSampler sampler;
        GpuDevice.Check(_device.PInvoke.vkCreateSampler.Invoke(_device.Handle, &info, null, &sampler), "vkCreateSampler");
        return sampler;
    }

    // Every mip of a new field out of UNDEFINED into GENERAL, which the sets name; the bake then fills them.
    [HotPath]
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
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = _flatMips, LayerCount = 1 },
        };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        _flatFresh = false;
        _flatBaked = default;
    }

    // In the clouds pass, after the noise volumes' bake, when they or View v's layer changed: mip 0 from the volumes, then
    // each mip blitted from the one above, all in GENERAL; the last barrier makes them readable by the composite, the sky
    // objects and compute.
    [HotPath]
    private void BakeFlatField(VkCommandBuffer commands, int v, ulong seed, ulong ring, ulong cloudRing, VkShaderStageFlags stages)
    {
        ref readonly var record = ref _cloudRecords[v];
        if (_flatBaked == (seed, record.Layer))
        {
            return;
        }

        _flatBaked = (seed, record.Layer);
        ref var table = ref _device.PInvoke;
        var push = new Push { Atmosphere = ring + (ulong)(v * sizeof(Record)), Views = ring, View = (uint)v, ViewCount = 1, Clouds = cloudRing };
        table.vkCmdPushConstants.Invoke(commands, _layout, stages, 0, sizeof(Push), &push);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cloudFlat);
        table.vkCmdDispatch.Invoke(commands, _flatSide / 8, _flatSide / 8, 1);

        // How far the nearest cloud is: along the rows, then the columns.
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cloudFlatNear);
        for (var line = 0u; line < 2; line++)
        {
            Barrier(commands, VkAccessFlags2.ShaderStorageWriteBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
            push.Pad = line;
            table.vkCmdPushConstants.Invoke(commands, _layout, stages, 0, sizeof(Push), &push);
            table.vkCmdDispatch.Invoke(commands, 1, _flatSide, 1);
        }

        var written = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit, SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.BlitBit, DstAccessMask = VkAccessFlags2.TransferReadBit | VkAccessFlags2.TransferWriteBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &written };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        for (var mip = 1; mip < _flatMips; mip++)
        {
            var from = _flatSide >> (mip - 1);
            var to = _flatSide >> mip;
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
                DstStageMask = VkPipelineStageFlags2.BlitBit | VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.VertexShaderBit,
                DstAccessMask = VkAccessFlags2.TransferReadBit | VkAccessFlags2.ShaderSampledReadBit,
            };
            dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &blitted };
            table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        }
    }

    // The last Frame's place of the clouds a Scene Target pixel shows, as three rows on (x, y, 1): x and y times the third.
    // The clouds stand on one plane across the view for it: at theirs, a Frame's step is far under a pixel.
    [HotPath]
    private static void FlatHistoryRows(ref CloudRecord record, in CameraView camera, in CloudHistory last, double3 shift, int2 offset, int2 size)
    {
        const double Plane = 3000;
        var across = 2 / (size.X * Math.Max(camera.Projection.X, 1e-6));
        var down = -2 / (size.Y * Math.Max(camera.Projection.Y, 1e-6));
        var left = -across * (offset.X + (0.5 * size.X));
        var top = -down * (offset.Y + (0.5 * size.Y));

        // Each last axis's reach along the point: per pixel across, per pixel down, and the rest.
        var x = Reach(last.AxisX, camera);
        var y = Reach(last.AxisY, camera);
        var z = Reach(last.AxisZ, camera) * -1;
        var halfX = 0.5 * size.X * last.Projection.X;
        var halfY = -0.5 * size.Y * last.Projection.Y;
        record.Last0 = Narrow((x * halfX) + (z * (offset.X + (0.5 * size.X))));
        record.Last1 = Narrow((y * halfY) + (z * (offset.Y + (0.5 * size.Y))));
        record.Last2 = Narrow(z);

        double3 Reach(double3 axis, in CameraView now)
        {
            var alongX = Dot(axis, now.AxisX);
            var alongY = Dot(axis, now.AxisY);
            return new double3(
                Plane * alongX * across, Plane * alongY * down, (Plane * ((alongX * left) + (alongY * top) - Dot(axis, now.AxisZ))) + Dot(axis, shift));
        }
    }

    // In the sky pass, before the composite draws: every View's flat clouds into its area of the cloud buffer.
    [HotPath]
    private void RecordFlatClouds(VkCommandBuffer commands, int slot, ulong ring)
    {
        if (!DrawsFlat)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        const VkPipelineStageFlags2 Reads = VkPipelineStageFlags2.VertexShaderBit | VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit;
        var before = new VkMemoryBarrier2
        {
            SrcStageMask = Reads, SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderSampledReadBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &before };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        var clouds = CloudSet;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 1, 1, &clouds, 0, null);
        for (var step = 0; step < 2 * _preparedViews; step++)
        {
            // Every View's rays, then the pixels they leave to the last Frame.
            var v = step % _preparedViews;
            var keeps = step >= _preparedViews;
            if (step % _preparedViews == 0)
            {
                if (keeps)
                {
                    Barrier(commands, VkAccessFlags2.ShaderStorageWriteBit, VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit);
                }

                table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, keeps ? _cloudFlatKeep : _cloudFlatTrace);
            }

            var every = _cloudEvery[v];
            if (_cloudRecords[v].Medium.W <= 0 || (keeps && every))
            {
                continue;
            }

            var set = _content.Atmospheres[_bodyOf[v]].Tables!.Set;
            table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
            var push = new Push
            {
                Atmosphere = ring + (ulong)(v * sizeof(Record)), Views = ring, View = (uint)v, ViewCount = (uint)_preparedViews,
                AmbientOut = _ambient[slot].Address, Clouds = CloudAddress(slot), Pad = every ? 1u : 0,
            };
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, 0, sizeof(Push), &push);
            var area = _cloudRecords[v].Area;
            var pixels = keeps || every ? 8 : 8 * _cloudRecords[v].Tile.Z;
            table.vkCmdDispatch.Invoke(commands, (area.Z + pixels - 1) / pixels, (area.W + pixels - 1) / pixels, 1);
        }

        var traced = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit, SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = Reads, DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
        };
        dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &traced };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    private void DisposeFlatClouds()
    {
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        if (_flatSide > 0)
        {
            DestroyFlatField();
        }

        foreach (var pipeline in (ReadOnlySpan<VkPipeline>)[_cloudFlat, _cloudFlatNear, _cloudFlatTrace, _cloudFlatKeep])
        {
            table.vkDestroyPipeline.Invoke(handle, pipeline, null);
        }

        table.vkDestroySampler.Invoke(handle, _flatSampler, null);
    }
}
