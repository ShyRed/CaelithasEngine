using System.Collections.Immutable;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Views;

// What the Views pass needs to bake and draw Impostors: the draw shader per Shading Preset, the bake's two shaders,
// the card mesh, the Asset Cache that keeps atlases, and the pool their finishing yields to.
internal sealed record ImpostorParts(
    IReadOnlyList<CompiledShader> Shaders, CompiledShader Bake, CompiledShader Resolve, Mesh Card, AssetCache Cache, GenerationPool Generation, ILogger Logger);

// The Impostor Detail Level (docs/design/impostors.md): one command per mesh with a ready Impostor, after its levels'
// commands, in its own bucket, drawn as a card by impostor.slang with the preset's lighting.
internal sealed unsafe partial class ViewPass
{
    // One per Shading Preset, by its Index: impostor.slang linked with the preset's module.
    public static readonly ImmutableArray<ShaderRequest> ImpostorShaders = [.. ShadingPreset.All.Select(static preset =>
        new ShaderRequest(
            "engine/shaders/impostor.slang", "impostorVertex", "impostorFragment", "impostorPrepassVertex", "impostorPrepass", "impostorCasterVertex", "impostorShadowFragment",
            "impostorPlainCasterVertex", "impostorPlainShadowFragment", "impostorPlainVertex", "impostorPlainFragment", "impostorPlainPrepassVertex", "impostorPlainPrepass") { Links = [preset.Module], Floats = ShaderFloats.Precise })];

    // The buckets of mesh commands, kind * 6 + shading * 2 + doubleSided; the Impostors' bucket follows them, fading
    // and not alike, since its one fragment shader dithers both its coverage and its fade.
    internal const int MeshBuckets = 12;
    internal const int ImpostorBucket = MeshBuckets;

    private readonly VkShaderModule[] _impostorModules = new VkShaderModule[ShadingPreset.All.Length];
    // Per Shading Preset, by its Index: the cards' shading draws and their pre-pass.
    private readonly VkPipeline[] _impostorPipelines = new VkPipeline[ShadingPreset.All.Length];
    private readonly VkPipeline[] _impostorPrepassPipelines = new VkPipeline[ShadingPreset.All.Length];

    // Whether they show the nearest baked view alone (RenderingSettings.PlainImpostors); PrepareMultisampling follows the setting.
    private bool _plainImpostors;

    // Whether ground that asks for it is read through hexagons (RenderingSettings.HexTiling); PrepareMultisampling follows it too.
    private bool _hexTiling;
    private VkPipelineLayout _impostorLayout;
    private ImpostorBaker? _baker;
    private Mesh _card = null!;

    // For tests: the baker, to count its GPU bakes.
    internal ImpostorBaker Baker => _baker!;

    private void CreateImpostors(ImpostorParts parts, VkPipelineCache cache)
    {
        if (parts.Shaders.Count != _impostorModules.Length)
        {
            throw new ArgumentException($"One Impostor shader per Shading Preset: {_impostorModules.Length}, not {parts.Shaders.Count}.", nameof(parts));
        }

        _card = parts.Card;
        ref var table = ref _device.PInvoke;
        var range = new VkPushConstantRange { StageFlags = Stages, Size = (Brutal.ByteSize32)sizeof(DrawPush) };
        var setLayouts = stackalloc VkDescriptorSetLayout[2];
        setLayouts[0] = _materials.SetLayout;
        setLayouts[1] = _shadowMaps.SetLayout;
        var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 2, SetLayouts = setLayouts, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(table.vkCreatePipelineLayout.Invoke(_device.Handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _impostorLayout = layout;
        for (var i = 0; i < _impostorModules.Length; i++)
        {
            var shader = parts.Shaders[i];
            CheckShader(shader, "impostor", sizeof(DrawPush), "DrawPush");
            _impostorModules[i] = CreateModule(shader);
        }

        CreateImpostorPipelines();

        _baker = new ImpostorBaker(_gpu, parts.Bake, parts.Resolve, cache, _materials, _meshes, _streaming, parts.Cache, parts.Generation, parts.Logger);
    }

    // A mesh's Impostor word when its Impostor draws this Frame: its quick or full atlas whole, its material in the table
    // and the card on the GPU. Otherwise 0, and its last level draws at every size.
    [HotPath]
    private uint ImpostorWord(Mesh mesh) =>
        mesh.Impostor is { Word: not 0 } impostor && _card.IsResident && _materials.RowOf(impostor.Material!) >= 0 ? impostor.Word : 0;

    // The Impostor bucket of a phase: its compacted commands with the preset's card pipeline, the mesh table pushed with
    // the draw's addresses.
    [HotPath]
    private void DrawImpostors(VkCommandBuffer commands, int slot, int view, DrawPush draw, CullMode phase, ShadingPreset preset, bool prepass)
    {
        var bucketCommands = _bucketCommands[ImpostorBucket];
        if (bucketCommands == 0)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, prepass ? _impostorPrepassPipelines[preset.Index] : _impostorPipelines[preset.Index]);
        BindReceiverSets(commands, _impostorLayout, slot);
        table.vkCmdSetCullMode.Invoke(commands, VkCullModeFlags.None);
        var (work, compact, count, materials) = IndirectFor(slot, view, phase);
        var start = _bucketStarts[ImpostorBucket];
        var push = draw with { DrawMaterials = materials + (start * sizeof(uint)) };
        table.vkCmdPushConstants.Invoke(commands, _impostorLayout, Stages, 0, sizeof(DrawPush), &push);
        table.vkCmdDrawIndexedIndirectCount.Invoke(
            commands, work, (Brutal.ByteSize64)(compact + (start * sizeof(DrawCommand))), work,
            (Brutal.ByteSize64)(count + (ImpostorBucket * sizeof(uint))), (int)bucketCommands, sizeof(DrawCommand));
    }

    private void DisposeImpostors()
    {
        _baker?.Dispose();
        ref var table = ref _device.PInvoke;
        DestroyImpostorPipelines();
        table.vkDestroyPipelineLayout.Invoke(_device.Handle, _impostorLayout, null);
        foreach (var module in _impostorModules)
        {
            table.vkDestroyShaderModule.Invoke(_device.Handle, module, null);
        }
    }

    // The cards' pipelines for the Views' samples per pixel.
    private void CreateImpostorPipelines()
    {
        for (var i = 0; i < _impostorModules.Length; i++)
        {
            _impostorPipelines[i] = CreateImpostorPipeline(_cache, _impostorModules[i], i, prepass: false);
            _impostorPrepassPipelines[i] = CreateImpostorPipeline(_cache, _impostorModules[i], i, prepass: true);
        }
    }

    private void DestroyImpostorPipelines()
    {
        for (var i = 0; i < _impostorPipelines.Length; i++)
        {
            _device.PInvoke.vkDestroyPipeline.Invoke(_device.Handle, _impostorPipelines[i], null);
            _device.PInvoke.vkDestroyPipeline.Invoke(_device.Handle, _impostorPrepassPipelines[i], null);
            _impostorPipelines[i] = default;
            _impostorPrepassPipelines[i] = default;
        }
    }

    private ReadOnlySpan<byte> Entry(bool prepass, ReadOnlySpan<byte> blendedPrepass, ReadOnlySpan<byte> blended, ReadOnlySpan<byte> plainPrepass, ReadOnlySpan<byte> plain) =>
        _plainImpostors ? (prepass ? plainPrepass : plain) : prepass ? blendedPrepass : blended;

    // The card's pipeline: the corner as its one vertex attribute. Its pre-pass tests and writes reversed-Z depth early,
    // as a mesh's, and discards what its frames do not cover; its shading draw tests depth EQUAL and writes neither.
    private VkPipeline CreateImpostorPipeline(VkPipelineCache cache, VkShaderModule module, int preset, bool prepass)
    {
        fixed (byte* vertex = Entry(prepass, "impostorPrepassVertex\0"u8, "impostorVertex\0"u8, "impostorPlainPrepassVertex\0"u8, "impostorPlainVertex\0"u8))
        fixed (byte* fragment = Entry(prepass, "impostorPrepass\0"u8, "impostorFragment\0"u8, "impostorPlainPrepass\0"u8, "impostorPlainFragment\0"u8))
        {
            var presetValue = (uint)preset;
            var entry = new VkSpecializationMapEntry { ConstantID = 0, Offset = (Brutal.ByteSize32)0, Size = (Brutal.ByteSize64)sizeof(uint) };
            var specialization = new VkSpecializationInfo { MapEntryCount = 1, MapEntries = &entry, DataSize = (Brutal.ByteSize64)sizeof(uint), Data = &presetValue };
            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Module = module, Name = vertex, SpecializationInfo = &specialization };
            stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Module = module, Name = fragment, SpecializationInfo = &specialization };
            var binding = new VkVertexInputBindingDescription { Binding = 0, Stride = (Brutal.ByteSize32)PackedVertex.Bytes, InputRate = VkVertexInputRate.Vertex };
            var attribute = new VkVertexInputAttributeDescription { Location = 0, Binding = 0, Format = VkFormat.R32G32B32SFloat, Offset = (Brutal.ByteSize32)0 };
            var vertexInput = new VkPipelineVertexInputStateCreateInfo
            {
                VertexBindingDescriptionCount = 1,
                VertexBindingDescriptions = &binding,
                VertexAttributeDescriptionCount = 1,
                VertexAttributeDescriptions = &attribute,
            };
            var assembly = new VkPipelineInputAssemblyStateCreateInfo { Topology = VkPrimitiveTopology.TriangleList };
            var viewport = new VkPipelineViewportStateCreateInfo { ViewportCount = 1, ScissorCount = 1 };
            var raster = new VkPipelineRasterizationStateCreateInfo
            {
                PolygonMode = VkPolygonMode.Fill,
                CullMode = VkCullModeFlags.None,
                FrontFace = VkFrontFace.CounterClockwise,
                LineWidth = 1,
            };
            var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = _samples };
            var depthState = new VkPipelineDepthStencilStateCreateInfo
            {
                DepthTestEnable = true,
                DepthWriteEnable = prepass,
                DepthCompareOp = prepass ? VkCompareOp.Greater : VkCompareOp.Equal,
                StencilTestEnable = prepass,
                Front = StencilWrite(ground: false),
                Back = StencilWrite(ground: false),
            };
            var blendAttachments = stackalloc VkPipelineColorBlendAttachmentState[ThinGBuffer.Targets];
            blendAttachments[0] = new VkPipelineColorBlendAttachmentState
            {
                ColorWriteMask = prepass
                    ? VkColorComponentFlags.RBit | VkColorComponentFlags.GBit
                    : VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
            };
            blendAttachments[1] = blendAttachments[0];
            blendAttachments[2] = blendAttachments[0];
            var colorCount = prepass ? ThinGBuffer.Targets : 1;
            var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = colorCount, Attachments = blendAttachments };
            var dynamicStates = stackalloc VkDynamicState[3];
            dynamicStates[0] = VkDynamicState.Viewport;
            dynamicStates[1] = VkDynamicState.Scissor;
            dynamicStates[2] = VkDynamicState.CullMode;
            var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 3, DynamicStates = dynamicStates };
            var colorFormats = stackalloc VkFormat[ThinGBuffer.Targets];
            colorFormats[0] = prepass ? ThinGBuffer.NormalFormat : _sceneFormat;
            colorFormats[1] = ThinGBuffer.MaterialFormat;
            colorFormats[2] = ThinGBuffer.MotionFormat;
            var rendering = new VkPipelineRenderingCreateInfo
            {
                ColorAttachmentCount = colorCount, ColorAttachmentFormats = colorFormats, DepthAttachmentFormat = DepthFormat, StencilAttachmentFormat = DepthFormat,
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
                Layout = _impostorLayout,
            };
            VkPipeline pipeline;
            GpuDevice.Check(_device.PInvoke.vkCreateGraphicsPipelines.Invoke(_device.Handle, cache, 1, &info, null, &pipeline), "vkCreateGraphicsPipelines");
            return pipeline;
        }
    }
}
