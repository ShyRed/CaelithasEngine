using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Views;

// What the Views pass needs to bake and draw Impostors: the draw shader per Shading Preset, the bake's two shaders,
// the card mesh, and the Asset Cache that keeps atlases.
internal sealed record ImpostorParts(
    IReadOnlyList<CompiledShader> Shaders, CompiledShader Bake, CompiledShader Resolve, Mesh Card, AssetCache Cache, ILogger Logger);

// The Impostor Detail Level (docs/design/impostors.md): one command per mesh with a ready Impostor, after its levels'
// commands, in its own bucket, drawn as a card by impostor.slang with the preset's lighting.
internal sealed unsafe partial class ViewPass
{
    // One per Shading Preset, by its Index: impostor.slang linked with the preset's module.
    public static readonly ImmutableArray<ShaderRequest> ImpostorShaders = [.. ShadingPreset.All.Select(static preset =>
        new ShaderRequest("engine/shaders/impostor.slang", "impostorVertex", "impostorFragment", "impostorShadowFragment") { Links = [preset.Module], Floats = ShaderFloats.Precise })];

    // The buckets of mesh commands, kind * 6 + shading * 2 + doubleSided; the Impostors' bucket follows them, fading
    // and not alike, since its one fragment shader dithers both its coverage and its fade.
    internal const int MeshBuckets = 12;
    internal const int ImpostorBucket = MeshBuckets;

    private readonly VkShaderModule[] _impostorModules = new VkShaderModule[ShadingPreset.All.Length];
    private readonly VkPipeline[] _impostorPipelines = new VkPipeline[ShadingPreset.All.Length];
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
        var range = new VkPushConstantRange { StageFlags = Stages, Size = (Brutal.ByteSize32)sizeof(ImpostorPush) };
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
            CheckShader(shader, "impostor", sizeof(ImpostorPush), "ImpostorPush");
            _impostorModules[i] = CreateModule(shader);
            _impostorPipelines[i] = CreateImpostorPipeline(cache, _impostorModules[i]);
        }

        _baker = new ImpostorBaker(_gpu, parts.Bake, parts.Resolve, cache, _materials, _meshes, _streaming, parts.Cache, parts.Logger);
    }

    // A mesh's Impostor word when its Impostor draws this Frame: ready, its material in the table and the card on the
    // GPU. Otherwise 0, and its last level draws at every size.
    [HotPath]
    private uint ImpostorWord(Mesh mesh) =>
        mesh.Impostor is { State: ImpostorState.Ready } impostor && _card.IsResident && _materials.RowOf(impostor.Material!) >= 0 ? impostor.Word : 0;

    // The Impostor bucket of a phase: its compacted commands with the preset's card pipeline, the mesh table pushed with
    // the draw's addresses.
    [HotPath]
    private void DrawImpostors(VkCommandBuffer commands, int slot, int view, DrawPush draw, CullMode phase, ShadingPreset preset)
    {
        var bucketCommands = _bucketCommands[ImpostorBucket];
        if (bucketCommands == 0)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _impostorPipelines[preset.Index]);
        BindReceiverSets(commands, _impostorLayout, slot);
        table.vkCmdSetCullMode.Invoke(commands, VkCullModeFlags.None);
        var (work, compact, count, materials) = IndirectFor(slot, view, phase);
        var start = _bucketStarts[ImpostorBucket];
        var push = new ImpostorPush
        {
            Draw = draw with { DrawMaterials = materials + (start * sizeof(uint)) },
            Meshes = _rings[slot].Address + (ulong)_ringLayout.Rows,
        };
        table.vkCmdPushConstants.Invoke(commands, _impostorLayout, Stages, 0, sizeof(ImpostorPush), &push);
        table.vkCmdDrawIndexedIndirectCount.Invoke(
            commands, work, (Brutal.ByteSize64)(compact + (start * sizeof(DrawCommand))), work,
            (Brutal.ByteSize64)(count + (ImpostorBucket * sizeof(uint))), (int)bucketCommands, sizeof(DrawCommand));
    }

    private void DisposeImpostors()
    {
        _baker?.Dispose();
        ref var table = ref _device.PInvoke;
        foreach (var pipeline in _impostorPipelines)
        {
            table.vkDestroyPipeline.Invoke(_device.Handle, pipeline, null);
        }

        table.vkDestroyPipelineLayout.Invoke(_device.Handle, _impostorLayout, null);
        foreach (var module in _impostorModules)
        {
            table.vkDestroyShaderModule.Invoke(_device.Handle, module, null);
        }
    }

    // The card's pipeline: the corner as its one vertex attribute, reversed-Z depth tested and written early, as a
    // mesh's; the fragment shader discards what its frames do not cover.
    private VkPipeline CreateImpostorPipeline(VkPipelineCache cache, VkShaderModule module)
    {
        fixed (byte* vertex = "impostorVertex\0"u8)
        fixed (byte* fragment = "impostorFragment\0"u8)
        {
            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Module = module, Name = vertex };
            stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Module = module, Name = fragment };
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
            var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = VkSampleCountFlags._1Bit };
            var depthState = new VkPipelineDepthStencilStateCreateInfo
            {
                DepthTestEnable = true,
                DepthWriteEnable = true,
                DepthCompareOp = VkCompareOp.Greater,
                StencilTestEnable = true,
                Front = StencilWrite(ground: false),
                Back = StencilWrite(ground: false),
            };
            var blendAttachment = new VkPipelineColorBlendAttachmentState
            {
                ColorWriteMask = VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
            };
            var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = 1, Attachments = &blendAttachment };
            var dynamicStates = stackalloc VkDynamicState[3];
            dynamicStates[0] = VkDynamicState.Viewport;
            dynamicStates[1] = VkDynamicState.Scissor;
            dynamicStates[2] = VkDynamicState.CullMode;
            var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 3, DynamicStates = dynamicStates };
            var colorFormat = _sceneFormat;
            var rendering = new VkPipelineRenderingCreateInfo { ColorAttachmentCount = 1, ColorAttachmentFormats = &colorFormat, DepthAttachmentFormat = DepthFormat, StencilAttachmentFormat = DepthFormat };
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

    // impostor.slang's push constants, cbuffer Draw: mesh.slang's, then the mesh table.
    [StructLayout(LayoutKind.Sequential)]
    private struct ImpostorPush
    {
        public DrawPush Draw;
        public ulong Meshes;
    }
}
