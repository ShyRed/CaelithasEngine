using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe.Galaxy;

namespace CaelithasEngine.Rendering.Atmospheres;

// The "sky objects" pass (engine/shaders/sky-objects.slang), after "sky": per View, a full-screen triangle adds the
// galaxy glow, the sun disc and the moon, then one instanced quad per star adds its splat, where depth shows no surface.
// A sun or moon under 3 pixels in radius fades from its disc into a splat, two more instances after the stars, which
// carries its whole light.
// It shares the Atmosphere's pipeline layout and descriptor sets, so it reads the View's body's transmittance table,
// the sky-view table and the glow cube map (binding 9); its own data goes through the push block's Sky pointer, which
// took the block's padding: the block stays 32 bytes.
// Each frame slot has a host-visible sky buffer: the Views' Sky records, the colour table, the Glow Tiles and the
// stars. A slot copies SkyObjects' stars only when their version moved, and the glow cube map is copied from the slot
// that saw the change. Nothing allocates once the buffers have grown to the sky. Owned by the main thread.
internal sealed unsafe partial class AtmospherePass
{
    public static readonly ShaderRequest SkyObjectsShader = new(
        "engine/shaders/sky-objects.slang", "skyObjectsVertex", "skyObjectsFragment", "starVertex", "starFragment");

    public const VkFormat GlowFormat = VkFormat.R16G16B16A16SFloat;

    private const int ColoursOffset = MaxViews * 256;
    private const int GlowOffset = ColoursOffset + (BlackbodyColour.Count * 16);
    private const int StarsOffset = GlowOffset + (GalaxySky.GlowTileCount * 8);
    private const int GlowFaces = 6;
    private const int NeverUploaded = int.MinValue;

    // Seconds after which the twinkle clock wraps; sky-objects.slang rounds each wave to whole cycles in it.
    private const double TwinklePeriod = 600;

    // Instances drawn after the stars: the sun's and the moon's splats, while their radius is under 3 pixels.
    private const int DiscSplats = 2;

    private readonly SkyBuffer[] _skyBuffers = new SkyBuffer[Swapchains.Swapchain.FramesInFlight];
    private readonly SkyRecord[] _sky = new SkyRecord[MaxViews];
    private VkShaderModule _skyModule;
    private VkPipeline _skyObjects;
    private VkPipeline _stars;
    private OwnedImage _glow;
    private long _started;
    private int _glowVersion = NeverUploaded;

    public static void RecordSkyObjects(in PassContext pass) => ((AtmospherePass)pass.State!).RecordSkyObjectsInto(pass);

    private void CreateSkyObjects(CompiledShader shader, VkPipelineCache cache, VkFormat sceneFormat)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's sky objects shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"sky-objects.slang's push constants take {shader.Layout.PushConstantBytes} bytes and AtmospherePass.Push {sizeof(Push)}: make the two layouts match.");
        }

        if (sizeof(SkyRecord) > ColoursOffset / MaxViews)
        {
            throw new InvalidOperationException($"AtmospherePass.SkyRecord takes {sizeof(SkyRecord)} bytes, more than the {ColoursOffset / MaxViews} each View has in the sky buffer.");
        }

        RequireFormat(_gpu, GlowFormat, VkFormatFeatureFlags.SampledImageBit | VkFormatFeatureFlags.SampledImageFilterLinearBit, "the galaxy glow");
        fixed (byte* code = shader.Spirv.Span)
        {
            var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
            VkShaderModule module;
            GpuDevice.Check(_device.PInvoke.vkCreateShaderModule.Invoke(_device.Handle, &info, null, &module), "vkCreateShaderModule");
            _skyModule = module;
        }

        _skyObjects = CreateGraphics(cache, sceneFormat, _skyModule, "skyObjectsVertex\0"u8, "skyObjectsFragment\0"u8, SkyBlend.Behind);
        _stars = CreateGraphics(cache, sceneFormat, _skyModule, "starVertex\0"u8, "starFragment\0"u8, SkyBlend.Behind);
        _glow = CreateGlow();
        _started = _content.Time.GetTimestamp();
    }

    // The sun, the moon and the Galaxy's axes for View v, from Prepare: x, y and up are its local axes in the camera
    // frame's axes, sun the unit direction to the sun.
    [HotPath]
    private void PrepareSky(int v, in CameraView camera, double3 x, double3 y, double3 up, double3 sun, double sunIlluminance, double exposure)
    {
        var objects = _content.SkyObjects;
        var brightness = objects.Brightness;
        var radius = objects.SunAngularRadius;
        var centre = SkyObjectLight.SunCentre(sunIlluminance, radius) * exposure;
        var limb = SkyObjectLight.LimbDarkening;
        var record = new SkyRecord
        {
            SunDisc = new float4((float)Math.Sin(radius), (float)Math.Cos(radius), 1, 0),
            SunCentre = new float4((float)centre.X, (float)centre.Y, (float)centre.Z, 0),
            Limb = new float4((float)limb.X, (float)limb.Y, (float)limb.Z, 0),
            Light = new float4((float)brightness.Starlight, (float)(brightness.GalaxyGlow * SkyObjects.GlowUnit), (float)objects.Twinkle, 0),
            Visibility = new float4((float)SkyObjectLight.NightC, (float)SkyObjectLight.NightK, (float)SkyObjectLight.DayC, (float)SkyObjectLight.DayK),
            Time = (float)(_content.Time.GetElapsedTime(_started).TotalSeconds % TwinklePeriod),
            SunSplat = new float4((float)(sunIlluminance * exposure), (float)(sunIlluminance * exposure), (float)(sunIlluminance * exposure), 0),
        };

        // A moon with no light is not drawn, so it hides nothing either.
        if (objects.Moon is { } moon && brightness.Moonlight > 0)
        {
            var toMoon = moon.Frame == default ? moon.Direction : _content.ToCamera(moon.Frame, camera.Frame).ApplyDirection(moon.Direction);
            toMoon *= 1 / Math.Sqrt(double3.Dot(toMoon, toMoon));
            var phase = Math.Acos(Math.Clamp(-double3.Dot(sun, toMoon), -1, 1));
            var scale = brightness.Moonlight * exposure;
            var earthshine = SkyObjectLight.EarthshineIlluminance(sunIlluminance, moon.HomeAlbedo, moon.HomeAngularRadius, phase) * 2 * moon.Albedo / Math.PI;
            record.Moon = new float4((float)double3.Dot(toMoon, x), (float)double3.Dot(toMoon, y), (float)double3.Dot(toMoon, up), (float)Math.Sin(moon.AngularRadius));
            record.MoonLight = new float4(
                (float)(SkyObjectLight.MoonScale(sunIlluminance, moon.Albedo, phase) * scale), (float)(earthshine * scale), (float)Math.Cos(moon.AngularRadius), 0);

            // The whole disc's light: the sunlit part sums to MoonIlluminance; earthshine, lit from about where the
            // observer stands, gives half its scale over the disc's projected area.
            var size = Math.Sin(moon.AngularRadius);
            var whole = (SkyObjectLight.MoonIlluminance(sunIlluminance, moon.Albedo, moon.AngularRadius, phase) + (earthshine * Math.PI * size * size / 2)) * scale;
            record.MoonSplat = new float4((float)whole, (float)whole, (float)whole, 0);
        }

        // The Galaxy's axes in local axes: row i holds local axis i's components along the Galaxy's.
        var toGalaxy = objects.GalaxyFrame == default ? Universe.FrameTransform.Identity : _content.ToCamera(objects.GalaxyFrame, camera.Frame);
        var gx = toGalaxy.ApplyDirection(double3.UnitX);
        var gy = toGalaxy.ApplyDirection(double3.UnitY);
        var gz = toGalaxy.ApplyDirection(double3.UnitZ);
        record.GalaxyX = new float4((float)double3.Dot(x, gx), (float)double3.Dot(x, gy), (float)double3.Dot(x, gz), 0);
        record.GalaxyY = new float4((float)double3.Dot(y, gx), (float)double3.Dot(y, gy), (float)double3.Dot(y, gz), 0);
        record.GalaxyZ = new float4((float)double3.Dot(up, gx), (float)double3.Dot(up, gy), (float)double3.Dot(up, gz), 0);
        _sky[v] = record;
    }

    [HotPath]
    private void RecordSkyObjectsInto(in PassContext pass)
    {
        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var objects = _content.SkyObjects;
        var stars = objects.StarCount;
        ref var buffer = ref _skyBuffers[pass.Slot];
        if (buffer.Stars < stars || buffer.Buffer.IsNull())
        {
            // The slot's previous Frame has finished (its fence was waited on before acquire), so its buffer is free.
            if (!buffer.Buffer.IsNull())
            {
                _gpu.Allocator.DestroyBuffer(buffer.Buffer, buffer.Memory);
            }

            buffer = CreateSkyBuffer(Math.Max(stars, 1024));
        }

        var flushed = ColoursOffset;
        if (buffer.Version != objects.Version)
        {
            MemoryMarshal.AsBytes(objects.Glow).CopyTo(new Span<byte>(buffer.Mapped + GlowOffset, GalaxySky.GlowTileCount * 8));
            MemoryMarshal.AsBytes(objects.Stars).CopyTo(new Span<byte>(buffer.Mapped + StarsOffset, stars * sizeof(SkyObject)));
            buffer.Version = objects.Version;
            flushed = StarsOffset + (stars * sizeof(SkyObject));
        }

        var records = (SkyRecord*)buffer.Mapped;
        for (var v = 0; v < _preparedViews; v++)
        {
            var record = _sky[v];
            record.Colours = buffer.Address + ColoursOffset;
            record.Stars = buffer.Address + StarsOffset;
            record.StarCount = (uint)stars;
            _gpu.CheckAddresses(record);
            records[v] = record;
        }

        GpuDevice.Check(_gpu.Allocator.FlushAllocation(buffer.Memory, default, (Brutal.ByteSize)flushed), "vmaFlushAllocation");

        if (_glowVersion != objects.Version)
        {
            UploadGlow(commands, buffer);
            _glowVersion = objects.Version;
        }

        var size = pass.Images.Size(_scene);
        var ring = _rings[pass.Slot];
        var color = new VkRenderingAttachmentInfo
        {
            ImageView = pass.Images.View(_scene),
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Load,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        var rendering = new VkRenderingInfo
        {
            RenderArea = new VkRect2D { Extent = new VkExtent2D(size.X, size.Y) },
            LayerCount = 1,
            ColorAttachmentCount = 1,
            ColorAttachments = &color,
        };
        table.vkCmdBeginRendering.Invoke(commands, &rendering);
        var clouds = CloudSet;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 1, 1, &clouds, 0, null);
        var bound = -1;
        for (var v = 0; v < _preparedViews; v++)
        {
            var (offset, area) = _content.Views[v].Area.Pixels(size);
            var viewport = new VkViewport { X = offset.X, Y = offset.Y, Width = area.X, Height = area.Y, MinDepth = 0, MaxDepth = 1 };
            var scissor = new VkRect2D { Offset = new VkOffset2D { X = offset.X, Y = offset.Y }, Extent = new VkExtent2D(area.X, area.Y) };
            table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
            table.vkCmdSetScissor.Invoke(commands, 0, 1, &scissor);
            if (_bodyOf[v] != bound)
            {
                var set = _content.Atmospheres[_bodyOf[v]].Tables!.Set;
                table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 0, 1, &set, 0, null);
                bound = _bodyOf[v];
            }

            var push = _noPush with
            {
                Atmosphere = ring.Address + (ulong)(v * sizeof(Record)), Views = ring.Address, View = (uint)v, ViewCount = (uint)_preparedViews, Sky = buffer.Address,
                Clouds = CloudAddress(pass.Slot),
            };
            _gpu.CheckAddresses(push);
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit, 0, sizeof(Push), &push);
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _skyObjects);
            table.vkCmdDraw.Invoke(commands, 3, 1, 0, 0);
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _stars);
            table.vkCmdDraw.Invoke(commands, 6, stars + DiscSplats, 0, 0);
        }

        table.vkCmdEndRendering.Invoke(commands);
    }

    // Copies the Glow Tiles from the slot's buffer into the cube map. Earlier Frames' draws may still read it.
    [HotPath]
    private void UploadGlow(VkCommandBuffer commands, in SkyBuffer buffer)
    {
        ref var table = ref _device.PInvoke;
        const VkPipelineStageFlags2 readers = VkPipelineStageFlags2.VertexShaderBit | VkPipelineStageFlags2.FragmentShaderBit;
        var range = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = GlowFaces };
        var before = new VkImageMemoryBarrier2
        {
            SrcStageMask = readers,
            DstStageMask = VkPipelineStageFlags2.CopyBit,
            DstAccessMask = VkAccessFlags2.TransferWriteBit,
            OldLayout = _glowVersion == NeverUploaded ? VkImageLayout.Undefined : VkImageLayout.General,
            NewLayout = VkImageLayout.General,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = _glow.Image,
            SubresourceRange = range,
        };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &before };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        var region = new VkBufferImageCopy
        {
            BufferOffset = (Brutal.ByteSize64)GlowOffset,
            ImageSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, LayerCount = GlowFaces },
            ImageExtent = new VkExtent3D(GalaxySky.GlowFaceSize, GalaxySky.GlowFaceSize, 1),
        };
        table.vkCmdCopyBufferToImage.Invoke(commands, buffer.Buffer, _glow.Image, VkImageLayout.General, 1, &region);

        var after = before with
        {
            SrcStageMask = VkPipelineStageFlags2.CopyBit,
            SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = readers,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.General,
        };
        dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &after };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    // Points a body's descriptor set at the glow cube map.
    private void WriteGlow(VkDescriptorSet set)
    {
        var info = new VkDescriptorImageInfo { Sampler = _linear, ImageView = _glow.View, ImageLayout = VkImageLayout.General };
        Write(set, 9, &info, 1);
    }

    private void DisposeSkyObjects()
    {
        foreach (var buffer in _skyBuffers)
        {
            if (!buffer.Buffer.IsNull())
            {
                _gpu.Allocator.DestroyBuffer(buffer.Buffer, buffer.Memory);
            }
        }

        ref var table = ref _device.PInvoke;
        table.vkDestroyPipeline.Invoke(_device.Handle, _stars, null);
        table.vkDestroyPipeline.Invoke(_device.Handle, _skyObjects, null);
        table.vkDestroyShaderModule.Invoke(_device.Handle, _skyModule, null);
        Destroy(_glow);
    }

    private OwnedImage CreateGlow()
    {
        var info = new VkImageCreateInfo
        {
            Flags = VkImageCreateFlags.CubeCompatibleBit,
            ImageType = VkImageType._2D,
            Format = GlowFormat,
            Extent = new VkExtent3D(GalaxySky.GlowFaceSize, GalaxySky.GlowFaceSize, 1),
            MipLevels = 1,
            ArrayLayers = GlowFaces,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.SampledBit | VkImageUsageFlags.TransferDstBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        var allocation = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, allocation, out var image, out var memory, out _), "vmaCreateImage");
        var view = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType.Cube,
                Format = GlowFormat,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = GlowFaces },
            },
            null);
        return new OwnedImage(image, view, memory);
    }

    // A slot's sky buffer with room for `stars`; the colour table is written once.
    private SkyBuffer CreateSkyBuffer(int stars)
    {
        var bytes = StarsOffset + (stars * sizeof(SkyObject));
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)(ulong)bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit | VkBufferUsageFlags.TransferSrcBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var handle, out var memory, out var allocated), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = handle });
        var mapped = (byte*)allocated.PMappedData;
        var colours = BlackbodyColour.Table;
        var target = (float*)(mapped + ColoursOffset);
        for (var i = 0; i < BlackbodyColour.Count; i++)
        {
            target[(i * 4) + 0] = colours[(i * 3) + 0];
            target[(i * 4) + 1] = colours[(i * 3) + 1];
            target[(i * 4) + 2] = colours[(i * 3) + 2];
            target[(i * 4) + 3] = 1;
        }

        return new SkyBuffer
        {
            Buffer = handle,
            Memory = memory,
            Mapped = mapped,
            Address = System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address),
            Stars = stars,
            Version = int.MinValue,
        };
    }

    // sky-objects.slang's Sky record, one per View.
    [StructLayout(LayoutKind.Sequential)]
    private struct SkyRecord : IAddressRecord
    {
        public ulong Colours;
        public ulong Stars;
        public uint StarCount;
        public float Time;
        public uint Pad0;
        public uint Pad1;
        public float4 SunDisc;
        public float4 SunCentre;
        public float4 Limb;
        public float4 Moon;
        public float4 MoonLight;
        public float4 GalaxyX;
        public float4 GalaxyY;
        public float4 GalaxyZ;
        public float4 Light;
        public float4 Visibility;
        public float4 SunSplat;
        public float4 MoonSplat;

        public readonly string? NullAddress =>
            Colours == 0 ? nameof(Colours) :
            Stars == 0 ? nameof(Stars) : null;
    }

    private struct SkyBuffer
    {
        public VkBuffer Buffer;
        public VmaAllocation Memory;
        public byte* Mapped;
        public ulong Address;
        public int Stars;
        public int Version;
    }
}
