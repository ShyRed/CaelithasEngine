using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Atmospheres;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Effects;

// The "effects" pass (engine/shaders/effects.slang), after the sky and the mist and before TAA, from the first Effect a game adds:
// per View one dispatch that places and lights its particles, then one draw of them all, the farthest first, over the Scene Target
// and their share of each pixel into the Fleeting Mask. With nothing to draw it does nothing. The CPU writes what EffectWorld picks into host-visible
// buffers of the frame slot. It binds the receivers' set, as the mist does. docs/design/effects.md gives the reasons. Owned by the
// main thread.
internal sealed unsafe class EffectsPass : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/effects.slang", "placeParticles", "effectVertex", "effectFragment");

    public const int MaxViews = 8;

    // Parts, draws, moments, jobs, the particles written, depth, the mist's sum and the particles read.
    private const int Bindings = 8;
    private const int Depth = 5;
    private const int Mist = 6;
    private const int ParticleBytes = 112;
    private const VkShaderStageFlags Stages = VkShaderStageFlags.ComputeBit | VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly ViewContent _content;
    private readonly ViewPass _views;
    private readonly GraphResource _scene;
    private readonly GraphResource _depth;
    private readonly FleetingMask _mask;
    private readonly VkShaderModule _module;
    private readonly VkSampler _nearest;
    private readonly VkSampler _linear;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkPipeline _place;
    private readonly VkPipeline _draw;
    private readonly Buffer _parts;
    private readonly Buffer _particles;
    private readonly Buffer[] _draws = new Buffer[Swapchain.FramesInFlight];
    private readonly Buffer[] _moments = new Buffer[Swapchain.FramesInFlight];
    private readonly Buffer[] _jobs = new Buffer[Swapchain.FramesInFlight];

    // A set per frame slot and View, and the images it names.
    private readonly VkDescriptorSet[] _sets = new VkDescriptorSet[Swapchain.FramesInFlight * MaxViews];
    private readonly (VkImageView Depth, VkImageView Mist)[] _named = new (VkImageView, VkImageView)[Swapchain.FramesInFlight * MaxViews];
    private readonly VkImage _still;
    private readonly VkImageView _stillView;
    private readonly VmaAllocation _stillMemory;
    private bool _fresh = true;
    private bool _disposed;

    public EffectsPass(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, VkFormat sceneFormat, EffectWorld world, ViewContent content, ViewPass views, GraphResource scene, GraphResource depth, FleetingMask mask)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's effects shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"effects.slang's push constants take {shader.Layout.PushConstantBytes} bytes and EffectsPass.Push {sizeof(Push)}: make the two layouts match.");
        }

        (_gpu, _device, _content, _views) = (gpu, gpu.Device, content, views);
        (_scene, _depth, _mask) = (scene, depth, mask);
        World = world;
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
        var bindings = stackalloc VkDescriptorSetLayoutBinding[Bindings];
        for (var i = 0; i < Bindings; i++)
        {
            bindings[i] = new VkDescriptorSetLayoutBinding
            {
                Binding = i, DescriptorCount = 1, DescriptorType = TypeOf(i),
                StageFlags = i == Depth ? VkShaderStageFlags.FragmentBit : i == Bindings - 1 ? VkShaderStageFlags.VertexBit : VkShaderStageFlags.ComputeBit,
            };
        }

        var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = Bindings, Bindings = bindings };
        VkDescriptorSetLayout setLayout;
        GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        _setLayout = setLayout;
        var layouts = stackalloc VkDescriptorSetLayout[2];
        layouts[0] = setLayout;
        layouts[1] = views.ShadowMaps.SetLayout;
        var range = new VkPushConstantRange { StageFlags = Stages, Size = (Brutal.ByteSize32)sizeof(Push) };
        var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 2, SetLayouts = layouts, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _layout = layout;

        var sizes = stackalloc VkDescriptorPoolSize[3];
        sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageBuffer, DescriptorCount = (Bindings - 2) * _sets.Length };
        sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = _sets.Length };
        sizes[2] = new VkDescriptorPoolSize { Type = VkDescriptorType.SampledImage, DescriptorCount = _sets.Length };
        var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = _sets.Length, PoolSizeCount = 3, PoolSizes = sizes };
        VkDescriptorPool pool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        _pool = pool;

        _parts = CreateBuffer(EffectWorld.MaxParts * sizeof(EffectPartRecord), host: true);
        _particles = CreateBuffer(EffectWorld.MaxParticles * ParticleBytes, host: false);
        for (var slot = 0; slot < Swapchain.FramesInFlight; slot++)
        {
            _draws[slot] = CreateBuffer(EffectWorld.MaxDraws * sizeof(EffectDrawRecord), host: true);
            _moments[slot] = CreateBuffer(EffectWorld.MaxMoments * sizeof(EffectMoment), host: true);
            _jobs[slot] = CreateBuffer(EffectWorld.MaxJobs * sizeof(EffectJob), host: true);
            for (var v = 0; v < MaxViews; v++)
            {
                var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
                VkDescriptorSet set;
                GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
                _sets[(slot * MaxViews) + v] = set;
                WriteBuffers(slot, set);
            }
        }

        (_still, _stillView, _stillMemory) = CreateStill();
        _place = CreateCompute(cache);
        _draw = CreateGraphics(cache, sceneFormat);
    }

    // The Effects that go on.
    public EffectWorld World { get; }

    // The mist's pass, while there is mist: what lies before a particle dims it as it does the scene.
    public MistPass? MistPass { get; set; }

    public EffectQuality Quality { get; set; } = EffectQuality.High;

    // How many particles the last Frame's Views drew at most, for tests.
    public int Particles { get; private set; }

    // The targets or the mist's images are new: a new view may have an old one's handle, so every set is named again. The GPU is idle.
    public void Bind() => Array.Clear(_named);

    public static void Record(in PassContext pass) => ((EffectsPass)pass.State!).RecordInto(pass);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        foreach (var buffer in (ReadOnlySpan<Buffer>)[_parts, _particles, .. _draws, .. _moments, .. _jobs])
        {
            _gpu.Allocator.DestroyBuffer(buffer.Handle, buffer.Memory);
        }

        _device.DestroyImageView(_stillView, null);
        _gpu.Allocator.DestroyImage(_still, _stillMemory);
        table.vkDestroyPipeline.Invoke(handle, _place, null);
        table.vkDestroyPipeline.Invoke(handle, _draw, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroySampler.Invoke(handle, _nearest, null);
        table.vkDestroySampler.Invoke(handle, _linear, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    [HotPath]
    private void RecordInto(in PassContext pass)
    {
        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var slot = pass.Slot;
        if (_fresh)
        {
            ClearStill(commands);
            _fresh = false;
        }

        var views = Math.Min(_content.Views.Count, MaxViews);
        var drawn = stackalloc EffectView[MaxViews];
        var pushes = stackalloc Push[MaxViews];
        var jobs = 0;
        Particles = 0;
        if (World.Count > 0)
        {
            World.WriteParts(new Span<EffectPartRecord>(_parts.Mapped, EffectWorld.MaxParts));
            var lists = new EffectLists(
                new Span<EffectDrawRecord>(_draws[slot].Mapped, EffectWorld.MaxDraws), new Span<EffectMoment>(_moments[slot].Mapped, EffectWorld.MaxMoments),
                new Span<EffectJob>(_jobs[slot].Mapped, EffectWorld.MaxJobs));
            var target = pass.Images.Size(_scene);
            for (var v = 0; v < views; v++)
            {
                var view = _content.Views[v];
                var (offset, size) = view.Area.Pixels(target);
                drawn[v] = World.Draw(v, new CameraView(view.Camera, size.X / (double)size.Y), size.Y, Quality, views, ref lists);
                var growth = 0f;
                var sum = _stillView;
                var misty = MistPass?.TrySum(v, out sum, out growth) == true;
                Name(slot, v, pass.Images.SampledView(_depth), misty ? sum : _stillView);
                pushes[v] = new Push
                {
                    View = _views.AddressOf(slot, v),
                    FirstJob = (uint)drawn[v].FirstJob,
                    FirstParticle = (uint)drawn[v].FirstParticle,
                    Area = new float4(offset.X, offset.Y, size.X, size.Y),
                    Mist = misty ? new float4(growth, MistPass!.Grid.Z, 1, 0) : default,
                    Octaves = Quality switch { EffectQuality.Low => 1, EffectQuality.Medium => 2, EffectQuality.High => 3, _ => 4 },
                    Flat = view.ShadingPreset == ShadingPreset.Anime ? 1 : 0,
                };
            }

            (jobs, Particles) = (lists.JobCount, lists.ParticleCount);
            Flush(_parts, _parts.Bytes);
            Flush(_draws[slot], lists.DrawCount * sizeof(EffectDrawRecord));
            Flush(_moments[slot], lists.MomentCount * sizeof(EffectMoment));
            Flush(_jobs[slot], jobs * sizeof(EffectJob));
        }

        if (jobs == 0)
        {
            return;
        }

        // The last Frame's draw may still read the particles.
        Barrier(commands, VkPipelineStageFlags2.VertexShaderBit, default, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _place);
        for (var v = 0; v < views; v++)
        {
            if (drawn[v].Jobs > 0)
            {
                Bind(commands, VkPipelineBindPoint.Compute, slot, v, pushes[v]);
                table.vkCmdDispatch.Invoke(commands, drawn[v].Jobs, 1, 1);
            }
        }

        Barrier(commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageWriteBit, VkPipelineStageFlags2.VertexShaderBit, VkAccessFlags2.ShaderStorageReadBit);

        var attachments = stackalloc VkRenderingAttachmentInfo[2];
        attachments[0] = new VkRenderingAttachmentInfo
        {
            ImageView = pass.Images.View(_scene), ImageLayout = VkImageLayout.ColorAttachmentOptimal, LoadOp = VkAttachmentLoadOp.Load, StoreOp = VkAttachmentStoreOp.Store,
        };
        attachments[1] = new VkRenderingAttachmentInfo
        {
            ImageView = pass.Images.View(_mask.Target), ImageLayout = VkImageLayout.ColorAttachmentOptimal, LoadOp = _mask.Begin(_views.Frame), StoreOp = VkAttachmentStoreOp.Store,
        };
        var extent = pass.Images.Size(_scene);
        var rendering = new VkRenderingInfo
        {
            RenderArea = new VkRect2D { Extent = new VkExtent2D(extent.X, extent.Y) }, LayerCount = 1, ColorAttachmentCount = 2, ColorAttachments = attachments,
        };
        table.vkCmdBeginRendering.Invoke(commands, &rendering);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _draw);
        for (var v = 0; v < views; v++)
        {
            if (drawn[v].Particles == 0)
            {
                continue;
            }

            _mask.Show(_views.Frame, v);
            var area = pushes[v].Area;
            var viewport = new VkViewport { X = area.X, Y = area.Y, Width = area.Z, Height = area.W, MaxDepth = 1 };
            var scissor = new VkRect2D { Offset = new VkOffset2D((int)area.X, (int)area.Y), Extent = new VkExtent2D((int)area.Z, (int)area.W) };
            table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
            table.vkCmdSetScissor.Invoke(commands, 0, 1, &scissor);
            Bind(commands, VkPipelineBindPoint.Graphics, slot, v, pushes[v]);
            table.vkCmdDraw.Invoke(commands, 6, drawn[v].Particles, 0, 0);
        }

        table.vkCmdEndRendering.Invoke(commands);
    }

    [HotPath]
    private void Bind(VkCommandBuffer commands, VkPipelineBindPoint point, int slot, int v, Push push)
    {
        ref var table = ref _device.PInvoke;
        var sets = stackalloc VkDescriptorSet[2];
        sets[0] = _sets[(slot * MaxViews) + v];
        sets[1] = _views.ShadowMaps.Set(slot);
        table.vkCmdBindDescriptorSets.Invoke(commands, point, _layout, 0, 2, sets, 0, null);
        _gpu.CheckAddresses(push);
        table.vkCmdPushConstants.Invoke(commands, _layout, Stages, 0, sizeof(Push), &push);
    }

    [HotPath]
    private void Barrier(VkCommandBuffer commands, VkPipelineStageFlags2 from, VkAccessFlags2 wrote, VkPipelineStageFlags2 to, VkAccessFlags2 access)
    {
        var barrier = new VkMemoryBarrier2 { SrcStageMask = from, SrcAccessMask = wrote, DstStageMask = to, DstAccessMask = access };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    // Makes the slot's set of a View name this Frame's images; the GPU is done with the slot's last Frame.
    [HotPath]
    private void Name(int slot, int v, VkImageView depth, VkImageView mist)
    {
        ref var named = ref _named[(slot * MaxViews) + v];
        if (Bits(named.Depth) == Bits(depth) && Bits(named.Mist) == Bits(mist))
        {
            return;
        }

        named = (depth, mist);
        var infos = stackalloc VkDescriptorImageInfo[2];
        infos[0] = new VkDescriptorImageInfo { Sampler = _nearest, ImageView = depth, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        infos[1] = new VkDescriptorImageInfo { Sampler = _linear, ImageView = mist, ImageLayout = VkImageLayout.General };
        var writes = stackalloc VkWriteDescriptorSet[2];
        for (var i = 0; i < 2; i++)
        {
            writes[i] = new VkWriteDescriptorSet { DstSet = _sets[(slot * MaxViews) + v], DstBinding = Depth + i, DescriptorCount = 1, DescriptorType = TypeOf(Depth + i), ImageInfo = infos + i };
        }

        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, 2, writes, 0, null);
    }

    private static ulong Bits(VkImageView view) => Unsafe.BitCast<VkImageView, ulong>(view);

    private static VkDescriptorType TypeOf(int binding) => binding switch
    {
        Depth => VkDescriptorType.SampledImage,
        Mist => VkDescriptorType.CombinedImageSampler,
        _ => VkDescriptorType.StorageBuffer,
    };

    private void WriteBuffers(int slot, VkDescriptorSet set)
    {
        var infos = stackalloc VkDescriptorBufferInfo[Bindings];
        var writes = stackalloc VkWriteDescriptorSet[Bindings];
        var count = 0;
        for (var i = 0; i < Bindings; i++)
        {
            if (TypeOf(i) != VkDescriptorType.StorageBuffer)
            {
                continue;
            }

            var buffer = i switch { 0 => _parts, 1 => _draws[slot], 2 => _moments[slot], 3 => _jobs[slot], _ => _particles };
            infos[count] = new VkDescriptorBufferInfo { Buffer = buffer.Handle, Range = (Brutal.ByteSize64)buffer.Bytes };
            writes[count] = new VkWriteDescriptorSet { DstSet = set, DstBinding = i, DescriptorCount = 1, DescriptorType = VkDescriptorType.StorageBuffer, BufferInfo = infos + count };
            count++;
        }

        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, count, writes, 0, null);
    }

    // One texel in GENERAL that stands in for the mist's sum where there is none; the shader doesn't read it then.
    private (VkImage Image, VkImageView View, VmaAllocation Memory) CreateStill()
    {
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._3D,
            Format = MistPass.Format,
            Extent = new VkExtent3D(1, 1, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.SampledBit | VkImageUsageFlags.TransferDstBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto }, out var image, out var memory, out _), "vmaCreateImage");
        var view = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType._3D,
                Format = MistPass.Format,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            },
            null);
        return (image, view, memory);
    }

    private void ClearStill(VkCommandBuffer commands)
    {
        var barrier = new VkImageMemoryBarrier2
        {
            DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit,
            OldLayout = VkImageLayout.Undefined,
            NewLayout = VkImageLayout.General,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = _still,
            SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
        };
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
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

    private void Flush(in Buffer buffer, int bytes)
    {
        if (bytes > 0)
        {
            GpuDevice.Check(_gpu.Allocator.FlushAllocation(buffer.Memory, default, (Brutal.ByteSize)bytes), "vmaFlushAllocation");
        }
    }

    private Buffer CreateBuffer(int bytes, bool host)
    {
        var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)bytes, Usage = VkBufferUsageFlags.StorageBufferBit, SharingMode = VkSharingMode.Exclusive };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = host ? VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit : default,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        return new Buffer(buffer, memory, host ? (byte*)allocated.PMappedData : null, bytes);
    }

    private VkPipeline CreateCompute(VkPipelineCache cache)
    {
        fixed (byte* entry = "placeParticles\0"u8)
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

    // Both targets take one premultiplied blend, each by the alpha its own output has; the scene's alpha stays.
    private VkPipeline CreateGraphics(VkPipelineCache cache, VkFormat sceneFormat)
    {
        fixed (byte* vertex = "effectVertex\0"u8)
        fixed (byte* fragment = "effectFragment\0"u8)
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
            var blends = stackalloc VkPipelineColorBlendAttachmentState[2];
            blends[0] = blends[1] = new VkPipelineColorBlendAttachmentState
            {
                BlendEnable = true,
                SrcColorBlendFactor = VkBlendFactor.One,
                DstColorBlendFactor = VkBlendFactor.OneMinusSrcAlpha,
                ColorBlendOp = VkBlendOp.Add,
                SrcAlphaBlendFactor = VkBlendFactor.Zero,
                DstAlphaBlendFactor = VkBlendFactor.One,
                AlphaBlendOp = VkBlendOp.Add,
                ColorWriteMask = VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
            };
            var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = 2, Attachments = blends };
            var dynamicStates = stackalloc VkDynamicState[2];
            dynamicStates[0] = VkDynamicState.Viewport;
            dynamicStates[1] = VkDynamicState.Scissor;
            var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 2, DynamicStates = dynamicStates };
            var formats = stackalloc VkFormat[2];
            formats[0] = sceneFormat;
            formats[1] = FleetingMask.Format;
            var rendering = new VkPipelineRenderingCreateInfo { ColorAttachmentCount = 2, ColorAttachmentFormats = formats };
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

    private readonly struct Buffer(VkBuffer handle, VmaAllocation memory, byte* mapped, int bytes)
    {
        public readonly VkBuffer Handle = handle;
        public readonly VmaAllocation Memory = memory;
        public readonly byte* Mapped = mapped;
        public readonly int Bytes = bytes;
    }

    // effects.slang's push constants.
    [StructLayout(LayoutKind.Sequential)]
    private struct Push : IAddressRecord
    {
        public ulong View;
        public uint FirstJob;
        public uint FirstParticle;
        public float4 Area;
        public float4 Mist;
        public float Octaves;
        public float Flat;
        public ulong Unused;

        public readonly string? NullAddress =>
            View == 0 ? nameof(View) : null;
    }
}
