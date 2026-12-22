using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;

namespace CaelithasEngine.Rendering.Views;

// The Anime Shading Preset's lines (engine/shaders/edges.slang), owned by ViewPass: right after a View whose preset
// draws outlines has drawn, one full-screen triangle over its area multiplies the Scene Target by the lines its own depth
// shows. A stencil test leaves out the pixels whose ground bit is set (ViewPass.GroundStencil), so terrain and grass get
// no line while a mesh standing on them keeps its own. Drawing them before the next View keeps an inset's pixels and depth out of
// the View under it. Owned by the main thread.
internal sealed unsafe class ViewEdges : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/edges.slang", "edgesVertex", "edgesFragment");

    private readonly Device _device;
    private readonly VkShaderModule _module;
    private readonly VkSampler _nearest;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet _set;
    private readonly VkFormat _sceneFormat;
    private VkPipeline _pipeline;
    private VkSampleCountFlags _samples = VkSampleCountFlags._1Bit;
    private bool _disposed;

    public ViewEdges(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, VkFormat sceneFormat)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's edge shader failed to compile:\n{shader.Diagnostics}");
        }

        if (shader.Layout.PushConstantBytes != sizeof(Push))
        {
            throw new InvalidOperationException(
                $"edges.slang's push constants take {shader.Layout.PushConstantBytes} bytes and ViewEdges {sizeof(Push)}: make the two layouts match.");
        }

        _device = gpu.Device;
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
            _sceneFormat = sceneFormat;
            _pipeline = CreatePipeline(cache, sceneFormat);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // Points the depth descriptor at the depth target's depth-only view. The GPU is idle.
    public void Bind(VkImageView depth)
    {
        var info = new VkDescriptorImageInfo { Sampler = _nearest, ImageView = depth, ImageLayout = VkImageLayout.DepthStencilReadOnlyOptimal };
        var write = new VkWriteDescriptorSet { DstSet = _set, DstBinding = 0, DescriptorCount = 1, DescriptorType = VkDescriptorType.CombinedImageSampler, ImageInfo = &info };
        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, 1, &write, 0, null);
    }

    // The Views' samples per pixel changed: the pipeline again for them. The device is idle.
    public void UseSamples(VkPipelineCache cache, VkSampleCountFlags samples)
    {
        if (samples == _samples)
        {
            return;
        }

        _device.PInvoke.vkDestroyPipeline.Invoke(_device.Handle, _pipeline, null);
        _pipeline = default;
        _samples = samples;
        _pipeline = CreatePipeline(cache, _sceneFormat);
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

    // Between a View's last rendering scope and the next View's first: its depth and stencil to read-only, which lets
    // the shader sample depth while the stencil test reads the ground bit, the lines over its area, then both back to an
    // attachment and the colour writes before whatever draws next. Without MSAA the stencil attachment is depthView,
    // every aspect; with it, the multisampled depth (multisampled, not null), which stays an attachment, while depth is
    // the image its scopes resolve into, written by the resolve in the colour output stage.
    [HotPath]
    public void Record(
        VkCommandBuffer commands, VkRenderingAttachmentInfo* color, int2 target, VkImage depth, VkImageView depthView, VkImageView multisampled, int2 offset, int2 size, float near)
    {
        ref var table = ref _device.PInvoke;
        var range = new VkImageSubresourceRange { AspectMask = ViewPass.DepthAspects, LevelCount = 1, LayerCount = 1 };
        var resolved = !multisampled.IsNull();
        var written = new VkMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit | VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit,
            SrcAccessMask = VkAccessFlags2.ColorAttachmentWriteBit | VkAccessFlags2.DepthStencilAttachmentWriteBit,
            DstStageMask = VkPipelineStageFlags2.ColorAttachmentOutputBit | VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit,
            DstAccessMask = VkAccessFlags2.ColorAttachmentReadBit | VkAccessFlags2.ColorAttachmentWriteBit
                | VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit,
        };
        var toSampled = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit | (resolved ? VkPipelineStageFlags2.ColorAttachmentOutputBit : 0),
            SrcAccessMask = VkAccessFlags2.DepthStencilAttachmentWriteBit | (resolved ? VkAccessFlags2.ColorAttachmentWriteBit : 0),
            DstStageMask = VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit,
            DstAccessMask = VkAccessFlags2.ShaderSampledReadBit | VkAccessFlags2.DepthStencilAttachmentReadBit,
            OldLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            NewLayout = VkImageLayout.DepthStencilReadOnlyOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = depth,
            SubresourceRange = range,
        };
        var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &written, ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &toSampled };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);

        var stencil = new VkRenderingAttachmentInfo
        {
            ImageView = resolved ? multisampled : depthView,
            ImageLayout = resolved ? VkImageLayout.DepthStencilAttachmentOptimal : VkImageLayout.DepthStencilReadOnlyOptimal,
            LoadOp = VkAttachmentLoadOp.Load,
            StoreOp = resolved ? VkAttachmentStoreOp.Store : VkAttachmentStoreOp.None,
        };
        var rendering = new VkRenderingInfo
        {
            RenderArea = new VkRect2D { Extent = new VkExtent2D(target.X, target.Y) },
            LayerCount = 1,
            ColorAttachmentCount = 1,
            ColorAttachments = color,
            StencilAttachment = &stencil,
        };
        table.vkCmdBeginRendering.Invoke(commands, &rendering);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _pipeline);
        var set = _set;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 0, 1, &set, 0, null);
        var viewport = new VkViewport { X = offset.X, Y = offset.Y, Width = size.X, Height = size.Y, MaxDepth = 1 };
        var scissor = new VkRect2D { Offset = new VkOffset2D(offset.X, offset.Y), Extent = new VkExtent2D(size.X, size.Y) };
        var push = new Push { Area = new int4(offset.X, offset.Y, offset.X + size.X, offset.Y + size.Y), Near = near };
        table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
        table.vkCmdSetScissor.Invoke(commands, 0, 1, &scissor);
        table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.FragmentBit, 0, sizeof(Push), &push);
        table.vkCmdDraw.Invoke(commands, 3, 1, 0, 0);
        table.vkCmdEndRendering.Invoke(commands);

        var toAttachment = new VkImageMemoryBarrier2
        {
            SrcStageMask = VkPipelineStageFlags2.FragmentShaderBit | VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit,
            DstStageMask = VkPipelineStageFlags2.EarlyFragmentTestsBit | VkPipelineStageFlags2.LateFragmentTestsBit | (resolved ? VkPipelineStageFlags2.ColorAttachmentOutputBit : 0),
            DstAccessMask = VkAccessFlags2.DepthStencilAttachmentReadBit | VkAccessFlags2.DepthStencilAttachmentWriteBit | (resolved ? VkAccessFlags2.ColorAttachmentWriteBit : 0),
            OldLayout = VkImageLayout.DepthStencilReadOnlyOptimal,
            NewLayout = VkImageLayout.DepthStencilAttachmentOptimal,
            SrcQueueFamilyIndex = -1,
            DstQueueFamilyIndex = -1,
            Image = depth,
            SubresourceRange = range,
        };
        dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &written, ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &toAttachment };
        table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
    }

    // A full-screen triangle that multiplies the Scene Target by what the fragment returns, where the ground bit is clear.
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
            var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = _samples };
            var skipGround = new VkStencilOpState
            {
                FailOp = VkStencilOp.Keep,
                PassOp = VkStencilOp.Keep,
                DepthFailOp = VkStencilOp.Keep,
                CompareOp = VkCompareOp.Equal,
                CompareMask = ViewPass.GroundStencil,
            };
            var depthState = new VkPipelineDepthStencilStateCreateInfo { StencilTestEnable = true, Front = skipGround, Back = skipGround };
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
            var rendering = new VkPipelineRenderingCreateInfo { ColorAttachmentCount = 1, ColorAttachmentFormats = &sceneFormat, StencilAttachmentFormat = ViewPass.DepthFormat };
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
