using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;

namespace CaelithasEngine.Rendering.Output;

// The final pass (engine/shaders/output.slang): samples the scene and UI targets, the Bloom Target and the Grid Atlas
// when their passes ran, and draws one full-screen triangle into the output image, mixing the bloom, applying local
// exposure and night vision, tonemapping, compositing and encoding as BloomChain.Mix and OutputColor do. One pipeline
// per output format, built when the format first appears. Owned by the main thread.
internal sealed unsafe class OutputPass : IDisposable
{
    public static readonly ShaderRequest Shader = new("engine/shaders/output.slang", "vertexMain", "fragmentMain");

    private readonly Device _device;
    private readonly VkPipelineCache _cache;
    private readonly VkShaderModule _module;
    private readonly VkSampler _sampler;
    private readonly VkSampler _linear;
    private readonly VkDescriptorSetLayout _setLayout;
    private readonly VkPipelineLayout _layout;
    private readonly VkDescriptorPool _pool;
    private readonly VkDescriptorSet _set;
    private readonly Dictionary<VkFormat, VkPipeline> _pipelines = [];
    private VkPipeline _pipeline;
    private bool _disposed;

    public OutputPass(GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, GraphResource scene, GraphResource ui, GraphResource output)
        : this(gpu, shader, cache, scene, ui, output, scene, scene)
    {
    }

    public OutputPass(
        GpuDevice gpu, CompiledShader shader, VkPipelineCache cache, GraphResource scene, GraphResource ui, GraphResource output, GraphResource bloom, GraphResource grid)
    {
        if (!shader.Succeeded)
        {
            throw new InvalidOperationException($"The engine's output shader failed to compile:\n{shader.Diagnostics}");
        }

        _device = gpu.Device;
        _cache = cache;
        Scene = scene;
        Ui = ui;
        Output = output;
        Bloom = bloom;
        Grid = grid;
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
        _sampler = sampler;
        samplerInfo.MagFilter = VkFilter.Linear;
        samplerInfo.MinFilter = VkFilter.Linear;
        GpuDevice.Check(table.vkCreateSampler.Invoke(handle, &samplerInfo, null, &sampler), "vkCreateSampler");
        _linear = sampler;

        // 0: scene; 1: UI; 2: the Bloom Target; 3: the Grid Atlas.
        var bindings = stackalloc VkDescriptorSetLayoutBinding[4];
        for (var i = 0; i < 4; i++)
        {
            bindings[i] = new VkDescriptorSetLayoutBinding
            {
                Binding = i, DescriptorType = VkDescriptorType.CombinedImageSampler, DescriptorCount = 1,
                StageFlags = VkShaderStageFlags.FragmentBit,
            };
        }

        var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = 4, Bindings = bindings };
        VkDescriptorSetLayout setLayout;
        GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(handle, &setInfo, null, &setLayout), "vkCreateDescriptorSetLayout");
        _setLayout = setLayout;

        var range = new VkPushConstantRange { StageFlags = VkShaderStageFlags.FragmentBit, Size = (Brutal.ByteSize32)sizeof(Constants) };
        var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 1, SetLayouts = &setLayout, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _layout = layout;

        var size = new VkDescriptorPoolSize { Type = VkDescriptorType.CombinedImageSampler, DescriptorCount = 4 };
        var poolInfo = new VkDescriptorPoolCreateInfo { MaxSets = 1, PoolSizeCount = 1, PoolSizes = &size };
        VkDescriptorPool pool;
        GpuDevice.Check(table.vkCreateDescriptorPool.Invoke(handle, &poolInfo, null, &pool), "vkCreateDescriptorPool");
        _pool = pool;

        var allocate = new VkDescriptorSetAllocateInfo { DescriptorPool = pool, DescriptorSetCount = 1, SetLayouts = &setLayout };
        VkDescriptorSet set;
        GpuDevice.Check(table.vkAllocateDescriptorSets.Invoke(handle, &allocate, &set), "vkAllocateDescriptorSets");
        _set = set;
    }

    public GraphResource Scene { get; }

    public GraphResource Ui { get; }

    public GraphResource Output { get; }

    public GraphResource Bloom { get; }

    public GraphResource Grid { get; }

    // The post effects the next Frames apply; the renderer sets them before each Frame.
    public PostFrame Post { get; set; }

    // What the next Frames encode with; the renderer sets it before each Frame.
    public OutputSettings Settings { get; set; }

    // The calibration pattern drawn over everything, or null; the renderer sets it before each Frame.
    public CalibrationPattern? Pattern { get; set; }

    // Records the pass: the PassRecorder the graph calls, with this pass as the state.
    public static void Record(in PassContext pass) => ((OutputPass)pass.State!).RecordInto(pass);

    // Points the descriptors at the bound targets and picks the pipeline for the output's format. The GPU is idle.
    public void Prepare(GraphImages images, VkFormat outputFormat, bool hasUi, bool hasBloom = false, bool hasGrid = false)
    {
        var sceneImage = new VkDescriptorImageInfo { Sampler = _sampler, ImageView = images.View(Scene), ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };

        // Without a UI, bloom or local exposure pass, its binding points at the scene, which the shader then never samples.
        var uiImage = sceneImage with { ImageView = hasUi ? images.View(Ui) : images.View(Scene) };
        var bloomImage = sceneImage with { Sampler = _linear, ImageView = hasBloom ? images.View(Bloom) : images.View(Scene) };
        var gridImage = sceneImage with { Sampler = _linear, ImageView = hasGrid ? images.View(Grid) : images.View(Scene) };
        var writes = stackalloc VkWriteDescriptorSet[4];
        writes[0] = new VkWriteDescriptorSet
        {
            DstSet = _set, DstBinding = 0, DescriptorCount = 1, DescriptorType = VkDescriptorType.CombinedImageSampler, ImageInfo = &sceneImage,
        };
        writes[1] = writes[0] with { DstBinding = 1, ImageInfo = &uiImage };
        writes[2] = writes[0] with { DstBinding = 2, ImageInfo = &bloomImage };
        writes[3] = writes[0] with { DstBinding = 3, ImageInfo = &gridImage };
        _device.PInvoke.vkUpdateDescriptorSets.Invoke(_device.Handle, 4, writes, 0, null);

        if (!_pipelines.TryGetValue(outputFormat, out _pipeline))
        {
            _pipeline = CreatePipeline(outputFormat);
            _pipelines.Add(outputFormat, _pipeline);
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
        foreach (var pipeline in _pipelines.Values)
        {
            table.vkDestroyPipeline.Invoke(handle, pipeline, null);
        }

        table.vkDestroyDescriptorPool.Invoke(handle, _pool, null);
        table.vkDestroyPipelineLayout.Invoke(handle, _layout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(handle, _setLayout, null);
        table.vkDestroySampler.Invoke(handle, _sampler, null);
        table.vkDestroySampler.Invoke(handle, _linear, null);
        table.vkDestroyShaderModule.Invoke(handle, _module, null);
    }

    [HotPath]
    private void RecordInto(in PassContext pass)
    {
        ref var table = ref _device.PInvoke;
        var commands = pass.Commands;
        var size = pass.Images.Size(Output);
        var attachment = new VkRenderingAttachmentInfo
        {
            ImageView = pass.Images.View(Output),
            ImageLayout = VkImageLayout.ColorAttachmentOptimal,
            LoadOp = VkAttachmentLoadOp.DontCare,
            StoreOp = VkAttachmentStoreOp.Store,
        };
        var area = new VkRect2D { Extent = new VkExtent2D(size.X, size.Y) };
        var rendering = new VkRenderingInfo { RenderArea = area, LayerCount = 1, ColorAttachmentCount = 1, ColorAttachments = &attachment };
        table.vkCmdBeginRendering.Invoke(commands, &rendering);

        var viewport = new VkViewport { Width = size.X, Height = size.Y, MaxDepth = 1 };
        table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
        table.vkCmdSetScissor.Invoke(commands, 0, 1, &area);
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _pipeline);
        var set = _set;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 0, 1, &set, 0, null);

        var settings = Settings;
        var constants = new Constants
        {
            Encoding = (uint)settings.Encoding,
            Tonemapper = (uint)settings.Tonemapper,
            HasUi = pass.Uses(Ui) ? 1u : 0u,
            Headroom = settings.Headroom,
            PaperWhiteNits = settings.PaperWhiteNits,
        };
        var post = Post;
        constants.ExposureScale = post.ExposureScale;
        constants.NightVision = post.NightVision;
        constants.LightVeil = post.LightVeil;
        constants.Night = new float4(post.WarmLightAtNight, post.HeldFrom, 0, 0);
        constants.BloomKeep = 1f;
        if (post.BloomStrength > 0f && post.BloomLevels > 0 && Bloom != Scene && pass.Uses(Bloom))
        {
            constants.HasBloom = 1u;
            constants.BloomKeep = post.BloomThresholded ? 1f : 1f - post.BloomStrength;
            var tint = post.BloomTint * post.BloomStrength;
            constants.BloomTint = new float3(tint.X, tint.Y, tint.Z);
        }

        if (Grid != Scene && pass.Uses(Grid))
        {
            constants.LocalExposure = new float4(post.LocalExposureHighlights, post.LocalExposureShadows, post.LocalExposureDetail, 1f);
        }
        if (Pattern is { } pattern)
        {
            constants.HasPattern = 1u;
            constants.OuterNits = pattern.OuterNits;
            constants.InnerNits = pattern.InnerNits;
            constants.Outer = pattern.Outer;
            constants.Inner = pattern.Inner;
        }

        table.vkCmdPushConstants.Invoke(commands, _layout, VkShaderStageFlags.FragmentBit, 0, sizeof(Constants), &constants);
        table.vkCmdDraw.Invoke(commands, 3, 1, 0, 0);
        table.vkCmdEndRendering.Invoke(commands);
    }

    private VkPipeline CreatePipeline(VkFormat format)
    {
        var vertexName = "vertexMain\0"u8;
        var fragmentName = "fragmentMain\0"u8;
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
                ColorWriteMask = VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
            };
            var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = 1, Attachments = &blendAttachment };
            var dynamicStates = stackalloc VkDynamicState[2];
            dynamicStates[0] = VkDynamicState.Viewport;
            dynamicStates[1] = VkDynamicState.Scissor;
            var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 2, DynamicStates = dynamicStates };
            var rendering = new VkPipelineRenderingCreateInfo { ColorAttachmentCount = 1, ColorAttachmentFormats = &format };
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
            GpuDevice.Check(_device.PInvoke.vkCreateGraphicsPipelines.Invoke(_device.Handle, _cache, 1, &info, null, &pipeline), "vkCreateGraphicsPipelines");
            return pipeline;
        }
    }

    // The shader's push constants (output.slang, cbuffer Output).
    [StructLayout(LayoutKind.Sequential)]
    private struct Constants
    {
        public uint Encoding;
        public uint Tonemapper;
        public uint HasUi;
        public float Headroom;
        public float PaperWhiteNits;
        public uint HasPattern;
        public float OuterNits;
        public float InnerNits;
        public float4 Outer;
        public float4 Inner;
        public float ExposureScale;
        public float NightVision;
        public float BloomKeep;
        public uint HasBloom;
        public float3 BloomTint;
        public float LightVeil;
        public float4 LocalExposure;
        public float4 Night;
    }
}

// What the final pass applies before the tonemap in one Frame: the Post Effects after the player's settings, the
// Frame's exposure and the bloom chain's level count.
internal readonly record struct PostFrame(
    float ExposureScale,
    float NightVision,
    float LightVeil,
    float WarmLightAtNight,
    float HeldFrom,
    float BloomStrength,
    bool BloomThresholded,
    float3 BloomTint,
    int BloomLevels,
    float LocalExposureHighlights,
    float LocalExposureShadows,
    float LocalExposureDetail);
