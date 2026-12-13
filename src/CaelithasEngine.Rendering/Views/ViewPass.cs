using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Atmospheres;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

// What the Views pass and the Atmosphere draw, owned by the main thread: the renderer fills it, the passes read it
// while recording.
internal sealed class ViewContent
{
    public readonly List<View> Views = [];
    public readonly List<MeshInstance> Meshes = [];
    public readonly List<AtmosphereInstance> Atmospheres = [];
    public readonly List<TerrainInstance> Terrains = [];
    public ReferenceFrames? Frames;
    public DirectionalLight Light = new(default, new double3(0.4, 1, 0.6), new float3(1, 1, 1), 0.15f);
    public Exposure Exposure = Exposure.Daylight;
    public readonly SkyObjects SkyObjects = new();

    // The app's clock, for what moves on screen without game time, such as twinkling stars.
    public TimeProvider Time = TimeProvider.System;

    // The Atmosphere pass while there is an Atmosphere and a View: it lights each View's meshes and draws its sky.
    public AtmospherePass? Atmosphere;

    // The terrain draw once a terrain was added: it streams in Prepare and draws inside each View after its meshes.
    public TerrainDraw? Terrain;

    // The transform from a draw's frame into a camera's.
    [HotPath]
    public FrameTransform ToCamera(FrameId from, FrameId camera)
    {
        if (from == camera)
        {
            return FrameTransform.Identity;
        }

        var frames = Frames;
        if (frames is null)
        {
            ThrowNoFrames(from, camera);
        }

        return frames.Between(from, camera);
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void ThrowNoFrames(FrameId from, FrameId camera) => throw new InvalidOperationException(
        $"A mesh, the light or an Atmosphere is in frame {from} and a camera in frame {camera}. Set Renderer.Frames to the Reference Frame chain that holds both.");
}

// The Views pass (engine/shaders/mesh.slang): one dynamic-rendering scope over the Scene Target, which it keeps, and
// the depth target, which it clears to 0 (reversed-Z, D32_SFLOAT). Each View sets its viewport and scissor, clears depth
// over its area so Views may overlap, writes its constants into the frame slot's ring buffer, draws every mesh with a
// push-constant block that names them by device address, then every terrain (TerrainDraw), and draws the sky fill last at clip z = 0 with
// GREATER_OR_EQUAL and depth writes off, unless an Atmosphere draws the sky after it and lights its meshes. Views share
// the pass and its targets (docs/design/views-and-depth.md).
// Prepare runs before the Frame acquires its image and does everything a user's mistake can make throw; recording only
// reads what it prepared, so it cannot leave the frame slot's fence reset and unsubmitted. Neither allocates once the
// arrays and the ring have grown.
internal sealed unsafe class ViewPass : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/mesh.slang", "meshVertex", "meshFragment", "skyVertex", "skyFragment");

    public const VkFormat DepthFormat = VkFormat.D32SFloat;

    private const VkShaderStageFlags Stages = VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit;
    private const int MinimumRingViews = 4;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly ViewContent _content;
    private readonly GraphResource _scene;
    private readonly GraphResource _depth;
    private readonly VkShaderModule _module;
    private readonly VkPipelineLayout _layout;
    private readonly VkPipeline _meshPipeline;
    private readonly VkPipeline _skyPipeline;
    private readonly VkFormat _sceneFormat;
    private readonly GpuStreaming _streaming;
    private readonly Mesh _fallback;
    private readonly Ring[] _rings = new Ring[Swapchain.FramesInFlight];

    // What Prepare worked out for this Frame: per View the direction to the light, per View and mesh the draw's constants
    // (all but the View constants' address, known only once the ring is) and the mesh it draws.
    private float3[] _toLight = [];
    private DrawConstants[] _draws = [];
    private Mesh[] _drawn = [];
    private int _preparedViews;
    private int _preparedMeshes;
    private bool _disposed;

    public ViewPass(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, GraphResource scene, VkFormat sceneFormat, GraphResource depth, ViewContent content, GpuStreaming streaming, Mesh fallback)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's mesh shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(DrawConstants))
        {
            throw new InvalidOperationException(
                $"mesh.slang's push constants take {shader.Layout.PushConstantBytes} bytes and ViewPass.DrawConstants {sizeof(DrawConstants)}: make the two layouts match.");
        }

        var formatProperties = default(VkFormatProperties);
        gpu.Physical.PInvoke.vkGetPhysicalDeviceFormatProperties.Invoke(gpu.Physical.Handle, DepthFormat, &formatProperties);
        if ((formatProperties.OptimalTilingFeatures & VkFormatFeatureFlags.DepthStencilAttachmentBit) == 0)
        {
            throw new NotSupportedException($"{gpu.Info.Name} can't draw into a {DepthFormat} depth target, which the Views pass needs.");
        }

        _gpu = gpu;
        _device = gpu.Device;
        _content = content;
        _streaming = streaming;
        _fallback = fallback;
        _scene = scene;
        _sceneFormat = sceneFormat;
        _depth = depth;
        ref var table = ref _device.PInvoke;
        var handle = _device.Handle;
        fixed (byte* code = shader.Spirv.Span)
        {
            var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shader.Spirv.Length, Code = (int*)code };
            VkShaderModule module;
            GpuDevice.Check(table.vkCreateShaderModule.Invoke(handle, &info, null, &module), "vkCreateShaderModule");
            _module = module;
        }

        var range = new VkPushConstantRange { StageFlags = Stages, Size = (Brutal.ByteSize32)sizeof(DrawConstants) };
        var layoutInfo = new VkPipelineLayoutCreateInfo { PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _layout = layout;
        _meshPipeline = CreatePipeline(cache, sky: false);
        _skyPipeline = CreatePipeline(cache, sky: true);
    }

    public static void Record(in PassContext pass) => ((ViewPass)pass.State!).RecordInto(pass);

    // Before the Frame acquires its image: every View's camera and light, and every draw's transform relative to its
    // camera, in double. A missing or unknown frame, a disposed mesh or a camera in a Sector throws here.
    [HotPath]
    public void Prepare(int2 target)
    {
        _preparedViews = 0;
        _preparedMeshes = 0;
        var views = _content.Views;
        var meshes = _content.Meshes;
        if (_toLight.Length < views.Count || _drawn.Length < meshes.Count || _draws.Length < views.Count * meshes.Count)
        {
            Grow(views.Count, meshes.Count);
        }

        for (var i = 0; i < meshes.Count; i++)
        {
            var mesh = meshes[i].Mesh;
            mesh.ThrowIfDisposed();
            if (mesh.IsStreamed)
            {
                _streaming.Want(mesh);
            }

            _drawn[i] = mesh;
        }

        var light = _content.Light;
        for (var v = 0; v < views.Count; v++)
        {
            // The aspect only sets the projection, which recording works out for the View's area.
            var camera = new CameraView(views[v].Camera, 1);
            _toLight[v] = light.Frame == default
                ? camera.Direction(FrameTransform.Identity, light.Direction)
                : camera.Direction(_content.ToCamera(light.Frame, camera.Frame), light.Direction);
            var first = v * meshes.Count;
            for (var i = 0; i < meshes.Count; i++)
            {
                var instance = meshes[i];
                var position = instance.Position;
                var relative = camera.Relative(_content.ToCamera(position.Frame, camera.Frame), position.Offset, instance.Rotation, instance.Scale);
                _draws[first + i] = new DrawConstants
                {
                    Model0 = new float4(relative.Row0, 0),
                    Model1 = new float4(relative.Row1, 0),
                    Model2 = new float4(relative.Row2, 0),
                    OffsetHigh = new float4(relative.OffsetHigh, 0),
                    OffsetLow = new float4(relative.OffsetLow, 0),
                    Albedo = new float4(instance.Albedo, 1),
                };
            }
        }

        _preparedViews = views.Count;
        _preparedMeshes = meshes.Count;
        _content.Terrain?.Prepare(target);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var ring in _rings)
        {
            Destroy(ring);
        }

        ref var table = ref _device.PInvoke;
        table.vkDestroyPipeline.Invoke(_device.Handle, _skyPipeline, null);
        table.vkDestroyPipeline.Invoke(_device.Handle, _meshPipeline, null);
        table.vkDestroyPipelineLayout.Invoke(_device.Handle, _layout, null);
        table.vkDestroyShaderModule.Invoke(_device.Handle, _module, null);
    }

    [HotPath]
    private void RecordInto(in PassContext pass)
    {
        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var size = pass.Images.Size(_scene);
        var views = _preparedViews;
        ref var ring = ref _rings[pass.Slot];
        if (ring.Views < views)
        {
            // The slot's previous Frame has finished (its fence was waited on before acquire), so its ring is free.
            Destroy(ring);
            ring = CreateRing(Math.Max(MinimumRingViews, views * 2));
        }

        var color = new VkRenderingAttachmentInfo
        {
            ImageView = pass.Images.View(_scene),
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Load,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        var depth = new VkRenderingAttachmentInfo
        {
            ImageView = pass.Images.View(_depth),
            ImageLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Clear,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        depth.ClearValue.DepthStencil.Depth = 0f;

        // Outside the rendering scope: the Tile Pools' copies and their barriers.
        _content.Terrain?.Upload(commands, pass.Slot);
        var rendering = new VkRenderingInfo
        {
            RenderArea = new VkRect2D { Extent = new VkExtent2D(size.X, size.Y) },
            LayerCount = 1,
            ColorAttachmentCount = 1,
            ColorAttachments = &color,
            DepthAttachment = &depth,
        };
        table.vkCmdBeginRendering.Invoke(commands, &rendering);
        for (var v = 0; v < views; v++)
        {
            RecordView(commands, _content.Views[v], v, size, ring, pass.Slot);
        }

        table.vkCmdEndRendering.Invoke(commands);
        if (views > 0)
        {
            GpuDevice.Check(_gpu.Allocator.FlushAllocation(ring.Memory, default, (Brutal.ByteSize)(views * sizeof(ViewConstants))), "vmaFlushAllocation");
        }
    }

    [HotPath]
    private void RecordView(VkCommandBuffer commands, View view, int index, int2 target, in Ring ring, int slot)
    {
        ref var table = ref _device.PInvoke;
        var (offset, size) = view.Area.Pixels(target);

        // Prepare built this camera at aspect 1, so the area's aspect is the only new input and it is positive.
        var camera = new CameraView(view.Camera, size.X / (double)size.Y);
        var light = _content.Light;
        var sky = view.SkyColor;
        var atmosphere = _content.Atmosphere;
        var lightColor = atmosphere is null ? light.Color : atmosphere.SunColor(index);
        var constants = (ViewConstants*)ring.Mapped + index;
        *constants = new ViewConstants
        {
            View0 = new float4(camera.ViewRow0, 0),
            View1 = new float4(camera.ViewRow1, 0),
            View2 = new float4(camera.ViewRow2, 0),
            Projection = camera.Projection,
            ToLight = new float4(_toLight[index], 0),
            Light = new float4(lightColor, light.Ambient),
            Sky = new float4(sky, 1),
        };

        var viewport = new VkViewport { X = offset.X, Y = offset.Y, Width = size.X, Height = size.Y, MinDepth = 0, MaxDepth = 1 };
        var scissor = new VkRect2D { Offset = new VkOffset2D { X = offset.X, Y = offset.Y }, Extent = new VkExtent2D(size.X, size.Y) };
        table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
        table.vkCmdSetScissor.Invoke(commands, 0, 1, &scissor);
        if (index > 0)
        {
            // The pass cleared the whole depth target for the first View; a later one may overlap it, so it starts
            // from clear depth over its own area. Clears inside the rendering scope run in rasterization order.
            var clear = new VkClearAttachment { AspectMask = VkImageAspectFlags.DepthBit };
            clear.ClearValue.DepthStencil.Depth = 0f;
            var rect = new VkClearRect { Rect = scissor, LayerCount = 1 };
            table.vkCmdClearAttachments.Invoke(commands, 1, &clear, 1, &rect);
        }

        var address = ring.Address + (ulong)(index * sizeof(ViewConstants));
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _meshPipeline);
        Mesh? bound = null;
        var first = index * _preparedMeshes;
        var draw = default(DrawConstants);
        for (var i = 0; i < _preparedMeshes; i++)
        {
            draw = _draws[first + i];
            draw.View = address;
            table.vkCmdPushConstants.Invoke(commands, _layout, Stages, 0, sizeof(DrawConstants), &draw);
            // Streaming ran after Prepare: a mesh still loading, or streaming back in, draws as the fallback cube.
            var mesh = _drawn[i].IsResident ? _drawn[i] : _fallback;
            if (mesh != bound)
            {
                var vertices = mesh.Vertices;
                var zero = default(Brutal.ByteSize64);
                table.vkCmdBindVertexBuffers.Invoke(commands, 0, 1, &vertices, &zero);
                table.vkCmdBindIndexBuffer.Invoke(commands, mesh.Indices, (Brutal.ByteSize64)mesh.IndexOffset, VkIndexType.UInt32);
                bound = mesh;
            }

            table.vkCmdDrawIndexed.Invoke(commands, mesh.IndexCount, 1, 0, 0, 0);
        }

        _content.Terrain?.Draw(commands, index, address, slot);

        // An Atmosphere draws the sky in its own pass, after this one.
        if (atmosphere is not null)
        {
            return;
        }

        // Last, so it fills only what no mesh covered: depth still at the clear value 0. The sky reads only the View
        // constants' address, so the block keeps the last mesh's other fields.
        draw.View = address;
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _skyPipeline);
        table.vkCmdPushConstants.Invoke(commands, _layout, Stages, 0, sizeof(DrawConstants), &draw);
        table.vkCmdDraw.Invoke(commands, 3, 1, 0, 0);
    }

    private void Grow(int views, int meshes)
    {
        _toLight = new float3[Math.Max(views, _toLight.Length)];
        _draws = new DrawConstants[Math.Max(views * meshes * 2, _draws.Length)];
        _drawn = new Mesh[Math.Max(meshes * 2, _drawn.Length)];
    }

    private Ring CreateRing(int views)
    {
        var bytes = views * sizeof(ViewConstants);
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        return new Ring(buffer, memory, (byte*)allocated.PMappedData, System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address), views);
    }

    private void Destroy(in Ring ring)
    {
        if (!ring.Buffer.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(ring.Buffer, ring.Memory);
        }
    }

    private VkPipeline CreatePipeline(VkPipelineCache cache, bool sky)
    {
        var vertexName = sky ? "skyVertex\0"u8 : "meshVertex\0"u8;
        var fragmentName = sky ? "skyFragment\0"u8 : "meshFragment\0"u8;
        fixed (byte* vertex = vertexName)
        fixed (byte* fragment = fragmentName)
        {
            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Module = _module, Name = vertex };
            stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Module = _module, Name = fragment };
            var binding = new VkVertexInputBindingDescription { Binding = 0, Stride = (Brutal.ByteSize32)sizeof(MeshVertex), InputRate = VkVertexInputRate.Vertex };
            var attributes = stackalloc VkVertexInputAttributeDescription[2];
            attributes[0] = new VkVertexInputAttributeDescription { Location = 0, Binding = 0, Format = VkFormat.R32G32B32SFloat, Offset = (Brutal.ByteSize32)0 };
            attributes[1] = new VkVertexInputAttributeDescription { Location = 1, Binding = 0, Format = VkFormat.R32G32B32SFloat, Offset = (Brutal.ByteSize32)12 };
            var vertexInput = sky
                ? new VkPipelineVertexInputStateCreateInfo()
                : new VkPipelineVertexInputStateCreateInfo
                {
                    VertexBindingDescriptionCount = 1,
                    VertexBindingDescriptions = &binding,
                    VertexAttributeDescriptionCount = 2,
                    VertexAttributeDescriptions = attributes,
                };
            var assembly = new VkPipelineInputAssemblyStateCreateInfo { Topology = VkPrimitiveTopology.TriangleList };
            var viewport = new VkPipelineViewportStateCreateInfo { ViewportCount = 1, ScissorCount = 1 };

            // The projection flips y, so counter-clockwise in view space stays counter-clockwise on screen. Depth clamp
            // stays off: clamping would draw what lies nearer than the near plane (slice 1a).
            var raster = new VkPipelineRasterizationStateCreateInfo
            {
                PolygonMode = VkPolygonMode.Fill,
                CullMode = sky ? VkCullModeFlags.None : VkCullModeFlags.BackBit,
                FrontFace = VkFrontFace.CounterClockwise,
                LineWidth = 1,
            };
            var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = VkSampleCountFlags._1Bit };

            // Reversed-Z: nearer is greater. The sky tests at z = 0 against the clear value and writes nothing.
            var depthState = new VkPipelineDepthStencilStateCreateInfo
            {
                DepthTestEnable = true,
                DepthWriteEnable = !sky,
                DepthCompareOp = sky ? VkCompareOp.GreaterOrEqual : VkCompareOp.Greater,
            };
            var blendAttachment = new VkPipelineColorBlendAttachmentState
            {
                ColorWriteMask = VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
            };
            var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = 1, Attachments = &blendAttachment };
            var dynamicStates = stackalloc VkDynamicState[2];
            dynamicStates[0] = VkDynamicState.Viewport;
            dynamicStates[1] = VkDynamicState.Scissor;
            var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 2, DynamicStates = dynamicStates };
            var colorFormat = _sceneFormat;
            var rendering = new VkPipelineRenderingCreateInfo
            {
                ColorAttachmentCount = 1,
                ColorAttachmentFormats = &colorFormat,
                DepthAttachmentFormat = DepthFormat,
            };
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
                DepthStencilState = &depthState,
                ColorBlendState = &blend,
                DynamicState = &dynamic,
                Layout = _layout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(_device.PInvoke.vkCreateGraphicsPipelines.Invoke(_device.Handle, cache, 1, &info, null, &pipeline), "vkCreateGraphicsPipelines");
            return pipeline;
        }
    }

    // mesh.slang's ViewConstants, in the ring.
    [StructLayout(LayoutKind.Sequential)]
    private struct ViewConstants
    {
        public float4 View0;
        public float4 View1;
        public float4 View2;
        public float4 Projection;
        public float4 ToLight;
        public float4 Light;
        public float4 Sky;
    }

    // mesh.slang's push constants, cbuffer Draw: std430 rounds the block up to its 16-byte alignment.
    [StructLayout(LayoutKind.Sequential, Size = 112)]
    private struct DrawConstants
    {
        public float4 Model0;
        public float4 Model1;
        public float4 Model2;
        public float4 OffsetHigh;
        public float4 OffsetLow;
        public float4 Albedo;
        public ulong View;
    }

    private readonly struct Ring(VkBuffer buffer, VmaAllocation memory, byte* mapped, ulong address, int views)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;

        public ulong Address { get; } = address;

        // How many Views' constants it holds.
        public int Views { get; } = views;
    }
}
