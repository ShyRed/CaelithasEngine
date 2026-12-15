using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Post;

// The "edges" pass (PostPhases.Edges, engine/shaders/edges.slang), while there is a View: for each View whose Shading
// Preset draws outlines, one full-screen triangle over its area multiplies the Scene Target by the crease lines found
// in the depth target. A View without outlines draws nothing, so the pass stays in the graph and switching a View's
// preset compiles nothing. Owned by the main thread.
internal sealed unsafe class EdgePass : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/edges.slang", "edgesVertex", "edgesFragment");

    private readonly Device _device;
    private readonly ViewContent _content;
    private readonly VkShaderModule _module;
    private readonly VkSampler _nearest;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet _set;
    private readonly VkPipeline _pipeline;
    private bool _disposed;

    public EdgePass(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, VkFormat sceneFormat, GraphResource scene, GraphResource depth, ViewContent content)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's edge shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"edges.slang's push constants take {shader.Layout.PushConstantBytes} bytes and EdgePass {sizeof(Push)}: make the two layouts match.");
        }

        _device = gpu.Device;
        _content = content;
        Scene = scene;
        Depth = depth;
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

            var samplerInfo = new VkSamplerCreateInfo
            {
                MagFilter = VkFilter.Nearest,
                MinFilter = VkFilter.Nearest,
                MipmapMode = VkSamplerMipmapMode.Nearest,
                AddressModeU = VkSamplerAddressMode.ClampToEdge,
                AddressModeV = VkSamplerAddressMode.ClampToEdge,
                AddressModeW = VkSamplerAddressMode.ClampToEdge,
            };
            VkSampler sampler;
            GpuDevice.Check(table.vkCreateSampler.Invoke(handle, &samplerInfo, null, &sampler), "vkCreateSampler");
            _nearest = sampler;

            var binding = new VkDescriptorSetLayoutBinding
            {
                Binding = 0, DescriptorType = VkDescriptorType.CombinedImageSampler, DescriptorCount = 1, StageFlags = VkShaderStageFlags.FragmentBit,
            };
            var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = 1, Bindings = &binding };
            VkDescriptorSetLayout setLayout;
            GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
            _setLayout = setLayout;

            var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.FragmentBit, Size = (Brutal.ByteSize32)sizeof(Push) };
            var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
            VkPipelineLayout layout;
            GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
            _layout = layout;

            var size = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = 1 };
            var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 1, PoolSizeCount = 1, PoolSizes = &size };
            VkDescriptorPool pool;
            GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
            _pool = pool;
            var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
            VkDescriptorSet set;
            GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
            _set = set;
            _pipeline = CreatePipeline(cache, sceneFormat);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public GraphResource Scene { get; }

    public GraphResource Depth { get; }

    public static void Record(in PassContext pass) => ((EdgePass)pass.State!).RecordInto(pass);

    // Points the depth descriptor at the bound depth target. The GPU is idle.
    public void Bind(GraphImages images)
    {
        var info = new VkDescriptorImageInfo { Sampler = _nearest, ImageView = images.View(Depth), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
        var write = new VkWriteDescriptorSet { DstSet = _set, DstBinding = 0, DescriptorCount = 1, DescriptorType = VkDescriptorType.CombinedImageSampler, ImageInfo = &info };
        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, 1, &write, 0, null);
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
        table.vkDestroyPipeline.Invoke(handle, _pipeline, null);
        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroySampler.Invoke(handle, _nearest, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    [HotPath]
    private void RecordInto(in PassContext pass)
    {
        var views = _content.Views;
        var any = false;
        for (var v = 0; v < views.Count; v++)
        {
            any |= views[v].ShadingPreset.Outlines;
        }

        if (!any)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var target = pass.Images.Size(Scene);
        var attachment = new VkRenderingAttachmentInfo
        {
            ImageView = pass.Images.View(Scene),
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.Load,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        var rendering = new VkRenderingInfo
        {
            RenderArea = new VkRect2D { Extent = new VkExtent2D(target.X, target.Y) }, LayerCount = 1, ColorAttachmentCount = 1, ColorAttachments = &attachment,
        };
        table.vkCmdBeginRendering.Invoke(commands, &rendering);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _pipeline);
        var set = _set;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 0, 1, &set, 0, null);
        for (var v = 0; v < views.Count; v++)
        {
            if (!views[v].ShadingPreset.Outlines)
            {
                continue;
            }

            var (offset, size) = views[v].Area.Pixels(target);
            var viewport = new VkViewport { X = offset.X, Y = offset.Y, Width = size.X, Height = size.Y, MaxDepth = 1 };
            var scissor = new VkRect2D { Offset = new VkOffset2D(offset.X, offset.Y), Extent = new VkExtent2D(size.X, size.Y) };
            var push = new Push { Area = new int4(offset.X, offset.Y, offset.X + size.X, offset.Y + size.Y), Near = (float)views[v].Camera.Near };
            table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
            table.vkCmdSetScissor.Invoke(commands, 0, 1, &scissor);
            table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.FragmentBit, 0, sizeof(Push), &push);
            table.vkCmdDraw.Invoke(commands, 3, 1, 0, 0);
        }

        table.vkCmdEndRendering.Invoke(commands);
    }

    // A full-screen triangle that multiplies the Scene Target by what the fragment returns.
    private VkPipeline CreatePipeline(VkPipelineCache cache, VkFormat sceneFormat)
    {
        fixed (byte* vertex = "edgesVertex\0"u8)
        fixed (byte* fragment = "edgesFragment\0"u8)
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
                SrcColorBlendFactor = VkBlendFactor.Zero,
                DstColorBlendFactor = VkBlendFactor.SrcColor,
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

    // The shader's push constants (edges.slang, cbuffer Edges).
    [StructLayout(LayoutKind.Sequential)]
    private struct Push
    {
        public int4 Area;
        public float Near;
        public float Unused0;
        public float Unused1;
        public float Unused2;
    }
}
