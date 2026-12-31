using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Atmospheres;

// The "mist light" and "mist" passes (engine/shaders/mist.slang), after the sky and before TAA, while RenderingSettings.Mist
// is on and an Atmosphere and a View exist: per View whose body has a MistLayer, two dispatches light its grid of Froxels
// and add them up from the eye outwards, with one more between them where the View has local lights, then a full-screen triangle
// lays the sum over the drawn scene. Each View has four images of its own outside the graph, in GENERAL: the lit grid of this
// Frame and of the last, which blends into it, the sum, and what the local lights give. They bind the receivers' set, as the grass passes do. docs/design/mist.md gives the reasons. Owned by the main thread.
internal sealed unsafe class MistPass : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/mist.slang", "mistLight", "mistGlow", "mistSum", "mistVertex", "mistFragment");

    public const VkFormat Format = VkFormat.R16G16B16A16SFloat;

    private const int Bindings = 6;

    // mist.slang's MistCurve, and the layer's depths above which, and past the grid's reach, the camera is too high for the mist to show.
    private const double Curve = 4;
    private const double Highest = 12;

    private const VkShaderStageFlags Stages = VkShaderStageFlags.ComputeBit | VkShaderStageFlags.FragmentBit;

    // How much of the last Frame's grid stays: some sixteen Frames' offsets average.
    private const float Kept = 0.94f;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly ViewContent _content;
    private readonly ViewPass _views;
    private readonly GraphResource _scene;
    private readonly GraphResource _depth;
    private readonly VkShaderModule _module;
    private readonly VkSampler _nearest;
    private readonly VkSampler _linear;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkPipeline _light;
    private readonly VkPipeline _glow;
    private readonly VkPipeline _add;
    private readonly VkPipeline _lay;
    private readonly List<ViewGrid> _grids = [];
    private GraphImages? _images;
    private int _frame;
    private bool _disposed;

    public MistPass(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, VkFormat sceneFormat, ViewContent content, ViewPass views, GraphResource scene, GraphResource depth, int3 grid)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's mist shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"mist.slang's push constants take {shader.Layout.PushConstantBytes} bytes and MistPass.Push {sizeof(Push)}: make the two layouts match.");
        }

        (_device, _content, _views, _scene, _depth) = (gpu.Device, content, views, scene, depth);
        (_gpu, Grid) = (gpu, grid);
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

        // 0: the lit grid; 1: the sum, written; 2: the sum, sampled; 3: depth; 4: the last Frame's lit grid; 5: the local lights' light.
        var bindings = stackalloc VkDescriptorSetLayoutBinding[Bindings];
        for (var i = 0; i < Bindings; i++)
        {
            bindings[i] = new VkDescriptorSetLayoutBinding
            {
                Binding = i, DescriptorCount = 1, DescriptorType = TypeOf(i),
                StageFlags = i is 2 or 3 ? VkShaderStageFlags.FragmentBit : VkShaderStageFlags.ComputeBit,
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

        var sizes = stackalloc VkDescriptorPoolSize[2];
        sizes[0] = new VkDescriptorPoolSize { Type = VkDescriptorType.StorageImage, DescriptorCount = 6 * AtmospherePass.MaxViews };
        sizes[1] = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = 6 * AtmospherePass.MaxViews };
        var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 2 * AtmospherePass.MaxViews, PoolSizeCount = 2, PoolSizes = sizes };
        VkDescriptorPool pool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        _pool = pool;
        _light = CreateCompute(cache, "mistLight\0"u8);
        _glow = CreateCompute(cache, "mistGlow\0"u8);
        _add = CreateCompute(cache, "mistSum\0"u8);
        _lay = CreateGraphics(cache, sceneFormat);
    }

    // A View's Froxels.
    public int3 Grid { get; }

    // The sum of View v's mist this Frame, in GENERAL, for what draws in the air after the mist, and mist.slang's grown.x; false
    // where none was drawn. After RecordLight.
    [HotPath]
    public bool TrySum(int v, out VkImageView sum, out float grown)
    {
        var drawn = v < _grids.Count && _grids[v].Drawn;
        (sum, grown) = (drawn ? _grids[v].ImageViews[ViewGrid.Sum] : default, (float)(Math.Exp(Curve) - 1));
        return drawn;
    }

    public static void RecordLight(in PassContext pass) => ((MistPass)pass.State!).RecordLightInto(pass);

    public static void RecordOver(in PassContext pass) => ((MistPass)pass.State!).RecordOverInto(pass);

    // Before the Frame acquires: a grid for every View. A new View waits for the GPU to idle.
    [HotPath]
    public void Prepare()
    {
        if (_grids.Count < Math.Min(_content.Views.Count, AtmospherePass.MaxViews))
        {
            Grow(Math.Min(_content.Views.Count, AtmospherePass.MaxViews));
        }
    }

    // Points the sets at the bound depth. The GPU is idle.
    public void Bind(GraphImages images)
    {
        _images = images;
        foreach (var grid in _grids)
        {
            Write(grid, images);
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
        foreach (var grid in _grids)
        {
            for (var i = 0; i < ViewGrid.Images; i++)
            {
                _device.DestroyImageView(grid.ImageViews[i], null);
                _gpu.Allocator.DestroyImage(grid.Handles[i], grid.Memory[i]);
            }
        }

        table.vkDestroyPipeline.Invoke(handle, _light, null);
        table.vkDestroyPipeline.Invoke(handle, _glow, null);
        table.vkDestroyPipeline.Invoke(handle, _add, null);
        table.vkDestroyPipeline.Invoke(handle, _lay, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroySampler.Invoke(handle, _nearest, null);
        table.vkDestroySampler.Invoke(handle, _linear, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    // What View v's mist takes, or false where there is none to draw.
    [HotPath]
    private bool PushFor(in PassContext pass, int v, out Push push)
    {
        push = default;
        if (_content.Atmosphere is not { } atmosphere)
        {
            return false;
        }

        var (body, altitude) = atmosphere.BodyAt(v);
        if (body.Mist is not { } mist || mist.Scattering + mist.UnderCanopy <= 0 || altitude - mist.Altitude > Math.Max(Highest * mist.Depth, MistMath.Far))
        {
            return false;
        }

        var (offset, size) = _content.Views[v].Area.Pixels(pass.Images.Size(_scene));
        push = new Push
        {
            View = _views.AddressOf(pass.Slot, v),
            Grown = new float2((float)(Math.Exp(Curve) - 1), _content.TemporalAa ? (_frame * 0.618034f) % 1f : 0.5f),
            Grid = Grid,
            UnderCanopy = (float)mist.UnderCanopy,
            Layer = new float4((float)mist.Scattering, (float)mist.Depth, (float)(altitude - mist.Altitude), (float)(0.5 / body.Description.GroundRadius)),
            Area = new float4(offset.X, offset.Y, size.X, size.Y),
        };
        return true;
    }

    [HotPath]
    private void RecordLightInto(in PassContext pass)
    {
        _frame = (_frame + 1) % 1024;
        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var exposure = (float)_content.Exposure.Scale;
        for (var v = 0; v < Math.Min(_content.Views.Count, _grids.Count); v++)
        {
            var grid = _grids[v];
            grid.Drawn = PushFor(pass, v, out var push);
            if (!grid.Drawn)
            {
                continue;
            }

            // The last Frame's grid, while TAA's history follows this View and its mist drew then too.
            if (_views.TryLastPose(v, out var row0, out var row1, out var row2, out var projection) && grid.LastFrame == _views.Frame - 1)
            {
                (push.Last0, push.Last1, push.Last2) = (row0, row1, row2);
                push.LastView = new float4(projection.X, projection.Y, exposure / Math.Max(grid.LastExposure, 1e-20f), Kept);
            }

            (grid.LastFrame, grid.LastExposure, grid.Now) = (_views.Frame, exposure, 1 - grid.Now);
            var layer = _content.Atmosphere!.BodyAt(v).Body.Mist!.Value;
            push.Area = new float4((float)layer.LocalLights, Math.Max((float)layer.LocalLightsNear, 1e-3f), 0, 0);
            Ready(commands, grid);
            Bind(commands, VkPipelineBindPoint.Compute, pass.Slot, grid, push);
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _light);
            table.vkCmdDispatch.Invoke(commands, (Grid.X + 3) / 4, (Grid.Y + 3) / 4, (Grid.Z + 3) / 4);
            Barrier(commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit);
            if (_views.HasLocalLightIn(v))
            {
                table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _glow);
                table.vkCmdDispatch.Invoke(commands, (Grid.X + 3) / 4, (Grid.Y + 3) / 4, (Grid.Z + 3) / 4);
                Barrier(commands, VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderStorageReadBit);
            }

            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _add);
            table.vkCmdDispatch.Invoke(commands, (Grid.X + 7) / 8, (Grid.Y + 7) / 8, 1);
            Barrier(commands, VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.ComputeShaderBit, VkAccessFlags2.ShaderSampledReadBit);
        }
    }

    [HotPath]
    private void RecordOverInto(in PassContext pass)
    {
        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var size = pass.Images.Size(_scene);
        var color = new VkRenderingAttachmentInfo
        {
            ImageView = pass.Images.View(_scene), ImageLayout = VkImageLayout.ColorAttachmentOptimal, LoadOp = VkAttachmentLoadOp.Load, StoreOp = VkAttachmentStoreOp.Store,
        };
        var rendering = new VkRenderingInfo
        {
            RenderArea = new VkRect2D { Extent = new VkExtent2D(size.X, size.Y) }, LayerCount = 1, ColorAttachmentCount = 1, ColorAttachments = &color,
        };
        table.vkCmdBeginRendering.Invoke(commands, &rendering);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _lay);
        for (var v = 0; v < Math.Min(_content.Views.Count, _grids.Count); v++)
        {
            var grid = _grids[v];
            if (!grid.Drawn || !PushFor(pass, v, out var push))
            {
                continue;
            }

            var viewport = new VkViewport { X = push.Area.X, Y = push.Area.Y, Width = push.Area.Z, Height = push.Area.W, MaxDepth = 1 };
            var scissor = new VkRect2D { Offset = new VkOffset2D((int)push.Area.X, (int)push.Area.Y), Extent = new VkExtent2D((int)push.Area.Z, (int)push.Area.W) };
            table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
            table.vkCmdSetScissor.Invoke(commands, 0, 1, &scissor);
            Bind(commands, VkPipelineBindPoint.Graphics, pass.Slot, grid, push);
            table.vkCmdDraw.Invoke(commands, 3, 1, 0, 0);
        }

        table.vkCmdEndRendering.Invoke(commands);
    }

    // What a dispatch wrote, for what reads it next.
    [HotPath]
    private void Barrier(VkCommandBuffer commands, VkPipelineStageFlags2 stage, VkAccessFlags2 access)
    {
        var barrier = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit, SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit, DstStageMask = stage, DstAccessMask = access,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    [HotPath]
    private void Bind(VkCommandBuffer commands, VkPipelineBindPoint point, int slot, ViewGrid grid, Push push)
    {
        ref var table = ref _device.PInvoke;
        var sets = stackalloc VkDescriptorSet[2];
        sets[0] = grid.Sets[grid.Now];
        sets[1] = _views.ShadowMaps.Set(slot);
        table.vkCmdBindDescriptorSets.Invoke(commands, point, _layout, 0, 2, sets, 0, null);
        table.vkCmdPushConstants.Invoke(commands, _layout, Stages, 0, sizeof(Push), &push);
    }

    // The last Frame wrote one lit grid and this one reads it; that Frame read the other, and drew from the sum, and this one
    // writes both. New ones go into GENERAL.
    [HotPath]
    private void Ready(VkCommandBuffer commands, ViewGrid grid)
    {
        var barriers = stackalloc VkImageMemoryBarrier2[ViewGrid.Images];
        for (var i = 0; i < ViewGrid.Images; i++)
        {
            barriers[i] = new VkImageMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.FragmentShaderBit,
                SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
                DstStageMask = VkPipelineStageFlags2.ComputeShaderBit,
                DstAccessMask = VkAccessFlags2.ShaderStorageWriteBit | VkAccessFlags2.ShaderSampledReadBit,
                OldLayout = grid.Fresh ? VkImageLayout.Undefined : VkImageLayout.General,
                NewLayout = VkImageLayout.General,
                SrcQueueFamilyIndex = -1,
                DstQueueFamilyIndex = -1,
                Image = grid.Handles[i],
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            };
        }

        grid.Fresh = false;
        var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = ViewGrid.Images, ImageMemoryBarriers = barriers };
        _device.PInvoke.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    private void Grow(int count)
    {
        _gpu.WaitIdle();
        var layouts = stackalloc VkDescriptorSetLayout[2];
        layouts[0] = layouts[1] = _setLayout;
        while (_grids.Count < count)
        {
            var grid = new ViewGrid();
            var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = _pool, DescriptorSetCount = 2, SetLayouts = layouts };
            fixed (VkDescriptorSet* sets = grid.Sets)
            {
                GpuDevice.Check(_device.PInvoke.vkAllocateDescriptorSets.Invoke(_device.Handle, &allocate, sets), "vkAllocateDescriptorSets");
            }

            for (var i = 0; i < ViewGrid.Images; i++)
            {
                Create(grid, i);
            }

            _grids.Add(grid);
            if (_images is { } images)
            {
                Write(grid, images);
            }
        }
    }

    // Each of a View's two sets writes one lit grid and reads the other.
    private void Write(ViewGrid grid, GraphImages images)
    {
        var infos = stackalloc VkDescriptorImageInfo[Bindings];
        var writes = stackalloc VkWriteDescriptorSet[Bindings];
        for (var s = 0; s < 2; s++)
        {
            infos[0] = new VkDescriptorImageInfo { ImageView = grid.ImageViews[s], ImageLayout = VkImageLayout.General };
            infos[1] = new VkDescriptorImageInfo { ImageView = grid.ImageViews[ViewGrid.Sum], ImageLayout = VkImageLayout.General };
            infos[2] = new VkDescriptorImageInfo { Sampler = _linear, ImageView = grid.ImageViews[ViewGrid.Sum], ImageLayout = VkImageLayout.General };
            infos[3] = new VkDescriptorImageInfo { Sampler = _nearest, ImageView = images.SampledView(_depth), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
            infos[4] = new VkDescriptorImageInfo { Sampler = _linear, ImageView = grid.ImageViews[1 - s], ImageLayout = VkImageLayout.General };
            infos[5] = new VkDescriptorImageInfo { ImageView = grid.ImageViews[ViewGrid.Glow], ImageLayout = VkImageLayout.General };
            for (var i = 0; i < Bindings; i++)
            {
                writes[i] = new VkWriteDescriptorSet
                {
                    DstSet = grid.Sets[s], DstBinding = i, DescriptorCount = 1, DescriptorType = TypeOf(i), ImageInfo = infos + i,
                };
            }

            _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, Bindings, writes, 0, null);
        }
    }

    private static VkDescriptorType TypeOf(int binding) => binding is 0 or 1 or 5 ? VkDescriptorType.StorageImage : VkDescriptorType.CombinedImageSampler;

    private void Create(ViewGrid grid, int index)
    {
        var info = new VkImageCreateInfo
        {
            ImageType = VkImageType._3D,
            Format = Format,
            Extent = new VkExtent3D(Grid.X, Grid.Y, Grid.Z),
            MipLevels = 1,
            ArrayLayers = 1,
            Samples = VkSampleCountFlags._1Bit,
            Tiling = VkImageTiling.Optimal,
            Usage = VkImageUsageFlags.StorageBit | VkImageUsageFlags.SampledBit,
            SharingMode = VkSharingMode.Exclusive,
            InitialLayout = VkImageLayout.Undefined,
        };
        GpuDevice.Check(_gpu.Allocator.CreateImage(info, new VmaAllocationCreateInfo { Usage = VmaMemoryUsage.Auto }, out var image, out var memory, out _), "vmaCreateImage");
        (grid.Handles[index], grid.Memory[index]) = (image, memory);
        grid.ImageViews[index] = _device.CreateImageView(
            new VkImageViewCreateInfo
            {
                Image = image,
                ViewType = VkImageViewType._3D,
                Format = Format,
                SubresourceRange = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.ColorBit, LevelCount = 1, LayerCount = 1 },
            },
            null);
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

    private VkPipeline CreateCompute(VkPipelineCache cache, ReadOnlySpan<byte> name)
    {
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

    // The mist's light over the scene, which it dims by its transmittance; the scene's alpha stays.
    private VkPipeline CreateGraphics(VkPipelineCache cache, VkFormat sceneFormat)
    {
        fixed (byte* vertex = "mistVertex\0"u8)
        fixed (byte* fragment = "mistFragment\0"u8)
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
                DstColorBlendFactor = VkBlendFactor.SrcAlpha,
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

    // One View's images, the two lit grids, the sum and the local lights' light, and what its last Frame left.
    private sealed class ViewGrid
    {
        public const int Images = 4;
        public const int Sum = 2;
        public const int Glow = 3;

        public readonly VkImage[] Handles = new VkImage[Images];
        public readonly VkImageView[] ImageViews = new VkImageView[Images];
        public readonly VmaAllocation[] Memory = new VmaAllocation[Images];
        public readonly VkDescriptorSet[] Sets = new VkDescriptorSet[2];
        public int Now;
        public long LastFrame = -2;
        public float LastExposure = 1;
        public bool Fresh = true;
        public bool Drawn;
    }

    // mist.slang's push constants.
    [StructLayout(LayoutKind.Sequential)]
    private struct Push
    {
        public ulong View;
        public float2 Grown;
        public int3 Grid;
        public float UnderCanopy;
        public float4 Layer;
        public float4 Area;
        public float4 Last0;
        public float4 Last1;
        public float4 Last2;
        public float4 LastView;
    }
}
