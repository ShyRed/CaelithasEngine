using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Glare;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Post;

// The "glare" pass (PostPhases.Glare, engine/shaders/glare.slang), while an Atmosphere and a View exist: per View whose
// camera faces the sun, a 16-thread dispatch counts depth taps over the sun's disc and eases the View's visible fraction
// towards them with a 0.15 s time constant on the app's clock, so leaves crossing the sun do not strobe it; then one
// additive quad draws GlareRecipe.Sun's point-spread function around the sun, scaled by the sun's pre-exposed
// illuminance at the camera, the strength and that fraction. The PSF is generated and uploaded once, by the first Frame.
// The fractions live in a small device buffer across Frames; each Frame's first barrier orders the previous Frame's
// vertex reads before the new writes, since both run on one queue. Owned by the main thread.
internal sealed unsafe class GlarePass : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/glare.slang", "visibleMain", "glareVertex", "glareFragment");

    // The time constant the visible fraction eases with, in seconds.
    public const double Easing = 0.15;

    private const int MaxViews = Atmospheres.AtmospherePass.MaxViews;
    private const VkFormat PsfFormat = VkFormat.R16G16B16A16SFloat;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly ViewContent _content;
    private readonly VkShaderModule _module;
    private readonly VkSampler _nearest;
    private readonly VkSampler _linear;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet _set;
    private readonly VkPipeline _visible;
    private readonly VkPipeline _draw;
    private readonly VkBuffer _fractions;
    private readonly VmaAllocation _fractionsMemory;
    private readonly VkImage _psf;
    private readonly VmaAllocation _psfMemory;
    private readonly VkImageView _psfView;
    private readonly int _psfSize;
    private readonly double _psfRadius;
    private readonly VkBuffer _staging;
    private readonly VmaAllocation _stagingMemory;
    private readonly Push[] _views = new Push[MaxViews];
    private readonly bool[] _drawn = new bool[MaxViews];
    private readonly bool[] _wasDrawn = new bool[MaxViews];
    private readonly float4[] _ndc = new float4[MaxViews];

    // Per View, its area of the target the glare draws into, the Post Target: (left, top, right, bottom).
    private readonly float4[] _drawAreas = new float4[MaxViews];
    private bool _uploaded;
    private int _viewCount;
    private long _prepared;
    private bool _fresh = true;
    private bool _disposed;

    public GlarePass(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, VkFormat sceneFormat, GraphResource scene, GraphResource depth, ViewContent content)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's glare shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"glare.slang's push constants take {shader.Layout.PushConstantBytes} bytes and GlarePass {sizeof(Push)}: make the two layouts match.");
        }

        _gpu = gpu;
        _device = gpu.Device;
        _content = content;
        Scene = scene;
        Depth = depth;
        _prepared = content.Time.GetTimestamp();
        try
        {
            ref var table = ref _device.PInvoke;
            var handle = _device.Handle;
            fixed (byte* code = shader.Spirv.Span)
            {
                var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
                VkShaderModule module;
                GpuDevice.Check(table.vkCreateShaderModule.Invoke(handle, &info, null, &module), "vkCreateShaderModule");
                _module = module;
            }

            _nearest = CreateSampler(VkFilter.Nearest);
            _linear = CreateSampler(VkFilter.Linear);

            // 0: depth, sampled; 1: the fractions, written; 2: the PSF; 3: the fractions, read by the quad.
            var bindings = stackalloc VkDescriptorSetLayoutBinding[4];
            bindings[0] = new VkDescriptorSetLayoutBinding
            {
                Binding = 0, DescriptorType = VkDescriptorType.CombinedImageSampler, DescriptorCount = 1, StageFlags = VkShaderStageFlags.ComputeBit,
            };
            bindings[1] = bindings[0] with { Binding = 1, DescriptorType = VkDescriptorType.StorageBuffer };
            bindings[2] = bindings[0] with { Binding = 2, StageFlags = VkShaderStageFlags.FragmentBit };
            bindings[3] = bindings[0] with { Binding = 3, DescriptorType = VkDescriptorType.StorageBuffer, StageFlags = VkShaderStageFlags.VertexBit };
            var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = 4, Bindings = bindings };
            VkDescriptorSetLayout setLayout;
            GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
            _setLayout = setLayout;

            var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit, Size = (Brutal.ByteSize32)sizeof(Push) };
            var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
            VkPipelineLayout layout;
            GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
            _layout = layout;

            var sizes = stackalloc VkDescriptorPoolSize[2];
            sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = 2 };
            sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageBuffer, DescriptorCount = 2 };
            var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 1, PoolSizeCount = 2, PoolSizes = sizes };
            VkDescriptorPool pool;
            GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
            _pool = pool;
            var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
            VkDescriptorSet set;
            GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
            _set = set;

            var fractionsInfo = new VkBufferCreateInfo
            {
                Size = (Brutal.ByteSize64)(MaxViews * sizeof(float)),
                Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.TransferDstBit,
                SharingMode = VkSharingMode.Exclusive,
            };
            var deviceLocal = new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.AutoPreferDevice };
            GpuDevice.Check(_gpu.Allocator.CreateBuffer(fractionsInfo, deviceLocal, out var fractions, out var fractionsMemory, out _), "vmaCreateBuffer");
            (_fractions, _fractionsMemory) = (fractions, fractionsMemory);

            // The PSF: generated once, staged in a host buffer and copied by the first Frame.
            var psf = new GlareGenerator().Generate(GlareRecipe.Sun, new GenContext(new GenScratch(0)));
            (_psfSize, _psfRadius) = (psf.Size, psf.RadiusDegrees);
            var bytes = psf.Size * psf.Size * 4 * sizeof(Half);
            var stagingInfo = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)bytes, Usage = VkBufferUsageFlags.TransferSrcBit, SharingMode = VkSharingMode.Exclusive };
            var host = new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
            };
            GpuDevice.Check(_gpu.Allocator.CreateBuffer(stagingInfo, host, out var staging, out var stagingMemory, out var mapped), "vmaCreateBuffer");
            (_staging, _stagingMemory) = (staging, stagingMemory);
            var halves = new Span<Half>(mapped.PMappedData, psf.Texels.Length);
            for (var i = 0; i < halves.Length; i++)
            {
                halves[i] = (Half)psf.Texels[i];
            }

            GpuDevice.Check(_gpu.Allocator.FlushAllocation(stagingMemory, (Brutal.ByteSize)0, (Brutal.ByteSize)(nuint)bytes), "vmaFlushAllocation");
            var imageInfo = new VkImageCreateInfo
            {
                ImageType = VkImageType._2D,
                Format = PsfFormat,
                Extent = new VkExtent3D(psf.Size, psf.Size, 1),
                MipLevels = 1,
                ArrayLayers = 1,
                Samples = VkSampleCountFlags._1Bit,
                Tiling = VkImageTiling.Optimal,
                Usage = VkImageUsageFlags.SampledBit | VkImageUsageFlags.TransferDstBit,
                SharingMode = VkSharingMode.Exclusive,
                InitialLayout = VkImageLayout.Undefined,
            };
            GpuDevice.Check(_gpu.Allocator.CreateImage(imageInfo, new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto }, out var image, out var imageMemory, out _), "vmaCreateImage");
            (_psf, _psfMemory) = (image, imageMemory);
            _psfView = _device.CreateImageView(
                new VkImageViewCreateInfo
                {
                    Image = image,
                    ViewType = VkImageViewType._2D,
                    Format = PsfFormat,
                    SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
                },
                null);

            var buffer = new VkDescriptorBufferInfo { Buffer = fractions, Range = (Brutal.ByteSize64)(MaxViews * sizeof(float)) };
            var psfInfo = new VkDescriptorImageInfo { Sampler = _linear, ImageView = _psfView, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            var writes = stackalloc VkWriteDescriptorSet[3];
            writes[0] = new VkWriteDescriptorSet { DstSet = set, DstBinding = 1, DescriptorCount = 1, DescriptorType = VkDescriptorType.StorageBuffer, BufferInfo = &buffer };
            writes[1] = new VkWriteDescriptorSet { DstSet = set, DstBinding = 2, DescriptorCount = 1, DescriptorType = VkDescriptorType.CombinedImageSampler, ImageInfo = &psfInfo };
            writes[2] = writes[0] with { DstBinding = 3 };
            table.vkUpdateDescriptorSets.Invoke(handle, 3, writes, 0, null);

            _visible = CreateCompute(cache);
            _draw = CreateGraphics(cache, sceneFormat);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public GraphResource Scene { get; }

    public GraphResource Depth { get; }

    // The share of the sun's light the glare spreads; the renderer sets it before each Frame. 0 draws nothing.
    public float Strength { get; set; }

    public static void Record(in PassContext pass) => ((GlarePass)pass.State!).RecordInto(pass);

    // Points the depth descriptor at the bound depth target. The GPU is idle.
    public void Bind(GraphImages images)
    {
        var info = new VkDescriptorImageInfo { Sampler = _nearest, ImageView = images.SampledView(Depth), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        var write = new VkWriteDescriptorSet { DstSet = _set, DstBinding = 0, DescriptorCount = 1, DescriptorType = VkDescriptorType.CombinedImageSampler, ImageInfo = &info };
        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, 1, &write, 0, null);
        _fresh = true;
    }

    // Before the Frame acquires: where each View sees the sun, after the Atmosphere prepared its sun, in the depth
    // target of size target (the Render Scale's) and in the Post Target of size output. A View whose camera faces away,
    // or a strength of 0, draws nothing; one that starts drawing again jumps to what it sees.
    [HotPath]
    public void Prepare(Atmospheres.AtmospherePass atmosphere, int2 target, int2 output)
    {
        var now = _content.Time.GetTimestamp();
        var seconds = _content.Time.GetElapsedTime(_prepared, now).TotalSeconds;
        _prepared = now;
        var easing = (float)(1 - Math.Exp(-Math.Max(seconds, 0) / Easing));
        var views = _content.Views;
        _viewCount = Math.Min(views.Count, MaxViews);
        var sunRadius = Math.Tan(_content.SkyObjects.SunAngularRadius);
        var reach = Math.Tan(_psfRadius * Math.PI / 180);
        for (var v = 0; v < _viewCount; v++)
        {
            var (offset, size) = views[v].Area.Pixels(target);
            var (drawOffset, drawSize) = views[v].Area.Pixels(output);
            _drawAreas[v] = new float4(drawOffset.X, drawOffset.Y, drawOffset.X + drawSize.X, drawOffset.Y + drawSize.Y);
            var camera = new CameraView(views[v].Camera, (double)size.X / size.Y);
            var sun = atmosphere.Sun(v);
            var d = sun.Direction;
            var x = Dot(camera.AxisX, d);
            var y = Dot(camera.AxisY, d);
            var z = -Dot(camera.AxisZ, d);
            var colour = sun.Illuminance * Strength;
            var drawn = z > 1e-3 && Strength > 0 && Math.Max(colour.X, Math.Max(colour.Y, colour.Z)) > 0;
            _wasDrawn[v] = _drawn[v];
            _drawn[v] = drawn;
            if (!drawn)
            {
                continue;
            }

            var projection = camera.Projection;
            var ndc = new double2(x * projection.X / z, -y * projection.Y / z);
            var pixel = new float2((float)(offset.X + ((ndc.X + 1) * 0.5 * size.X)), (float)(offset.Y + ((ndc.Y + 1) * 0.5 * size.Y)));
            var radius = (float)Math.Max(1.5, sunRadius * projection.Y * 0.5 * size.Y);
            _views[v] = new Push
            {
                Area = new float4(offset.X, offset.Y, offset.X + size.X, offset.Y + size.Y),
                Centre = pixel,
                Extent = new float2(radius, radius),
                Colour = new float4((float)colour.X, (float)colour.Y, (float)colour.Z, _wasDrawn[v] ? easing : 1f),
                View = (uint)v,
                SunThrough = atmosphere.SunThroughAddress,
            };
            _ndc[v] = new float4((float)ndc.X, (float)ndc.Y, (float)(reach * projection.X), (float)(reach * projection.Y));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        _gpu.Allocator.DestroyBuffer(_fractions, _fractionsMemory);
        _gpu.Allocator.DestroyBuffer(_staging, _stagingMemory);
        _device.DestroyImageView(_psfView, null);
        _gpu.Allocator.DestroyImage(_psf, _psfMemory);
        table.vkDestroyPipeline.Invoke(handle, _visible, null);
        table.vkDestroyPipeline.Invoke(handle, _draw, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroySampler.Invoke(handle, _nearest, null);
        table.vkDestroySampler.Invoke(handle, _linear, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    [HotPath]
    private void RecordInto(in PassContext pass)
    {
        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        if (!_uploaded)
        {
            Upload(commands);
        }

        var any = false;
        for (var v = 0; v < _viewCount; v++)
        {
            any |= _drawn[v];
        }

        if (!any)
        {
            return;
        }

        // The previous Frame's quads read the fractions; this Frame's taps write them (a new plan starts them at 0).
        var before = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.VertexShaderBit, SrcAccessMask = VkAccessFlags2.ShaderStorageReadBit,
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.ClearBit,
            DstAccessMask = VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.TransferWriteBit,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &before };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        var jump = _fresh;
        if (_fresh)
        {
            table.vkCmdFillBuffer.Invoke(commands, _fractions, (Brutal.ByteSize64)0, (Brutal.ByteSize64)(MaxViews * sizeof(float)), 0);
            var cleared = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.ClearBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
                DstStageMask = VkPipelineStageFlags2.ComputeShaderBit, DstAccessMask = VkAccessFlags2.ShaderStorageReadBit | VkAccessFlags2.ShaderStorageWriteBit,
            };
            dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &cleared };
            table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
            _fresh = false;
        }

        var set = _set;
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _visible);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Compute, _layout, 0, 1, &set, 0, null);
        for (var v = 0; v < _viewCount; v++)
        {
            if (_drawn[v])
            {
                var push = _views[v];
                push.Colour.W = jump ? 1f : push.Colour.W;
                _gpu.CheckAddresses(push);
                table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit, 0, sizeof(Push), &push);
                table.vkCmdDispatch.Invoke(commands, 1, 1, 1);
            }
        }

        var counted = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit, SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
            DstStageMask = VkPipelineStageFlags2.VertexShaderBit, DstAccessMask = VkAccessFlags2.ShaderStorageReadBit,
        };
        dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &counted };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        var size = pass.Images.Size(Scene);
        var attachment = new VkRenderingAttachmentInfo
        {
            ImageView = pass.Images.View(Scene),
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Load,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        var rendering = new VkRenderingInfo
        {
            RenderArea = new VkRect2D { Extent = new VkExtent2D(size.X, size.Y) }, LayerCount = 1, ColorAttachmentCount = 1, ColorAttachments = &attachment,
        };
        table.vkCmdBeginRendering.Invoke(commands, &rendering);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _draw);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 0, 1, &set, 0, null);
        for (var v = 0; v < _viewCount; v++)
        {
            if (!_drawn[v])
            {
                continue;
            }

            var push = _views[v];
            var area = _drawAreas[v];
            var viewport = new VkViewport { X = area.X, Y = area.Y, Width = area.Z - area.X, Height = area.W - area.Y, MaxDepth = 1 };
            var scissor = new VkRect2D { Offset = new VkOffset2D((int)area.X, (int)area.Y), Extent = new VkExtent2D((int)(area.Z - area.X), (int)(area.W - area.Y)) };
            table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
            table.vkCmdSetScissor.Invoke(commands, 0, 1, &scissor);
            var ndc = _ndc[v];
            push.Centre = new float2(ndc.X, ndc.Y);
            push.Extent = new float2(ndc.Z, ndc.W);
            _gpu.CheckAddresses(push);
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit, 0, sizeof(Push), &push);
            table.vkCmdDraw.Invoke(commands, 6, 1, 0, 0);
        }

        table.vkCmdEndRendering.Invoke(commands);
    }

    // The first Frame copies the staged PSF into its image and leaves it for the fragment shader.
    private void Upload(VkCommandBuffer commands)
    {
        ref var table = ref _device.PInvoke;
        var range = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 };
        var toCopy = new VkImageMemoryBarrier2
        {
            DstStageMask = VkPipelineStageFlags2.CopyBit, DstAccessMask = VkAccessFlags2.TransferWriteBit,
            OldLayout = VkImageLayout.Undefined, NewLayout = VkImageLayout.TransferDstOptimal,
            SrcQueueFamilyIndex = -1, DstQueueFamilyIndex = -1, Image = _psf, SubresourceRange = range,
        };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &toCopy };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        var region = new VkBufferImageCopy
        {
            ImageSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, LayerCount = 1 },
            ImageExtent = new VkExtent3D(_psfSize, _psfSize, 1),
        };
        table.vkCmdCopyBufferToImage.Invoke(commands, _staging, _psf, VkImageLayout.TransferDstOptimal, 1, &region);
        var toRead = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.CopyBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
            DstStageMask = VkPipelineStageFlags2.FragmentShaderBit, DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.TransferDstOptimal, NewLayout = VkImageLayout.ShaderReadOnlyOptimal,
            SrcQueueFamilyIndex = -1, DstQueueFamilyIndex = -1, Image = _psf, SubresourceRange = range,
        };
        dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &toRead };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        // The copy finishes before this Frame's fence; the buffer goes at Dispose, which waits for the GPU.
        _uploaded = true;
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

    private VkPipeline CreateCompute(VkPipelineCache cache)
    {
        var name = "visibleMain\0"u8;
        fixed (byte* entry = name)
        {
            var info = new VkComputePipelineCreateInfo
            {
                Stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.ComputeBit, Module = _module, Name = entry },
                Layout = _layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(_device.PInvoke.vkCreateComputePipelines.Invoke(_device.Handle, cache, 1, &info, null, &pipeline), "vkCreateComputePipelines");
            return pipeline;
        }
    }

    // The quad adds its colour and keeps alpha.
    private VkPipeline CreateGraphics(VkPipelineCache cache, VkFormat sceneFormat)
    {
        var vertexName = "glareVertex\0"u8;
        var fragmentName = "glareFragment\0"u8;
        fixed (byte* vertex = vertexName)
        fixed (byte* fragment = fragmentName)
        {
            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Module = _module, Name = vertex };
            stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Module = _module, Name = fragment };
            var vertexInput = new VkPipelineVertexInputStateCreateInfo();
            var assembly = new VkPipelineInputAssemblyStateCreateInfo { Topology = VkPrimitiveTopology.TriangleList };
            var viewport = new VkPipelineViewportStateCreateInfo { ViewportCount = 1, ScissorCount = 1 };
            var raster = new VkPipelineRasterizationStateCreateInfo
            {
                PolygonMode = VkPolygonMode.Fill, CullMode = VkCullModeFlags.None, FrontFace = VkFrontFace.CounterClockwise, LineWidth = 1,
            };
            var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = VkSampleCountFlags._1Bit };
            var blendAttachment = new VkPipelineColorBlendAttachmentState
            {
                BlendEnable = true,
                SrcColorBlendFactor = VkBlendFactor.One,
                DstColorBlendFactor = VkBlendFactor.One,
                ColorBlendOp = VkBlendOp.Add,
                SrcAlphaBlendFactor = VkBlendFactor.Zero,
                DstAlphaBlendFactor = VkBlendFactor.One,
                AlphaBlendOp = VkBlendOp.Add,
                ColorWriteMask = VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
            };
            var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = 1, Attachments = &blendAttachment };
            var dynamicStates = stackalloc VkDynamicState[2];
            dynamicStates[0] = VkDynamicState.Viewport;
            dynamicStates[1] = VkDynamicState.Scissor;
            var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 2, DynamicStates = dynamicStates };
            var rendering = new VkPipelineRenderingCreateInfo { ColorAttachmentCount = 1, ColorAttachmentFormats = &sceneFormat };
            var info = new VkGraphicsPipelineCreateInfo
            {
                Next = &rendering,
                StageCount = 2,
                Stages = stages,
                VertexInputState = &vertexInput,
                InputAssemblyState = &assembly,
                ViewportState = &viewport,
                RasterizationState = &raster,
                MultisampleState = &multisample,
                ColorBlendState = &blend,
                DynamicState = &dynamic,
                Layout = _layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(_device.PInvoke.vkCreateGraphicsPipelines.Invoke(_device.Handle, cache, 1, &info, null, &pipeline), "vkCreateGraphicsPipelines");
            return pipeline;
        }
    }

    // The shader's push constants (glare.slang, cbuffer Push).
    [StructLayout(LayoutKind.Sequential)]
    private struct Push : IAddressRecord
    {
        public float4 Area;
        public float2 Centre;
        public float2 Extent;
        public float4 Colour;
        public uint View;
        public uint Unused0;
        public ulong SunThrough;

        public readonly string? NullAddress =>
            SunThrough == 0 ? nameof(SunThrough) : null;
    }
}
