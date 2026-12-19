using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Views;

// The sun's shadows (docs/design/rendering.md#lighting): SunShadows fits and snaps the cascades on the CPU, ShadowMaps
// holds them on the GPU. Each cascade drawn this Frame is one more cull view after the Views: its constants, group
// transforms and part of the work buffer follow theirs, and the cull pass culls it in the shadow mode right after the
// Views' early phase, with the same commands and compaction. The shadows pass then draws each into its layer, depth
// only: its instances' solid buckets with no fragment shader, its cut-outs with their coverage, its Impostors as
// cards turned to the sun, and the terrain's Nodes the first View selected, in view or not, culled against the
// cascade's box (TerrainDraw.PrepareShadows). Every View's receivers read the maps in set 1 of their pipelines.
internal sealed unsafe partial class ViewPass
{
    // The casters' slope-scaled depth bias, in their largest depth slope per texel: away from the sun, as reversed-Z
    // puts the sun's side at 1. Floating-point depth makes a constant bias depend on depth's magnitude (the Vulkan
    // spec's depth bias for float formats), so the constant part is the receivers' (shadows.slang).
    private const float CasterSlopeBias = -1.5f;

    private readonly SunShadows _sun = new();
    // Cascades 0 and 1 sway their casters with the wind, as the Views do; the cached far ones keep the rest pose, and
    // their receivers look a swaying point up where it rests (shadows.slang's SwayingCascades, docs/design/foliage.md).
    internal const int SwayingCascades = 2;

    // The first cascade whose casters draw their ready Impostor instead of a mesh level: the far, cached ones.
    private const int ImpostorCascade = 2;

    private readonly int[] _cascadeOf = new int[ShadowSettings.MaxCascades];
    // Per vertex kind, solid then cut-out: kind * 2 + masked.
    private readonly VkPipeline[] _casterPipelines = new VkPipeline[4];
    private VkPipeline _impostorCaster;
    private readonly ShadowMaps _shadowMaps = null!;
    private ShadowConstants[] _receivers = [];
    private int _preparedCascades;
    private int _culledCascades;

    // For tests: the cascades on the CPU and the maps on the GPU.
    internal SunShadows Sun => _sun;

    internal ShadowMaps ShadowMaps => _shadowMaps;

    public static void RecordShadows(in PassContext pass) => ((ViewPass)pass.State!).RecordShadowsInto(pass);

    // The casters' pipelines, from the first preset's modules: what a caster draws does not depend on the preset.
    private void CreateCasters(VkPipelineCache cache)
    {
        for (var i = 0; i < _casterPipelines.Length; i++)
        {
            var masked = (i & 1) != 0;
            _casterPipelines[i] = CreateCasterPipeline(
                cache, _modules[0], _layout, (VertexKind)(i / 2), masked ? "shadowVertexMasked\0"u8 : "meshVertex\0"u8, masked ? "shadowFragmentMasked\0"u8 : default,
                SpirvInterface.InputLocations(_meshSpirv.Span, masked ? "shadowVertexMasked" : "meshVertex"));
        }

        _impostorCaster = CreateCasterPipeline(cache, _impostorModules[0], _impostorLayout, null, "impostorCasterVertex\0"u8, "impostorShadowFragment\0"u8, inputs: 1);
    }

    private void DisposeShadows()
    {
        ref var table = ref _device.PInvoke;
        foreach (var pipeline in _casterPipelines)
        {
            table.vkDestroyPipeline.Invoke(_device.Handle, pipeline, null);
        }

        table.vkDestroyPipeline.Invoke(_device.Handle, _impostorCaster, null);
        _shadowMaps?.Dispose();
    }

    // A receiver's two sets: the material table's and the maps'.
    [HotPath]
    private void BindReceiverSets(VkCommandBuffer commands, VkPipelineLayout layout, int slot)
    {
        var sets = stackalloc VkDescriptorSet[2];
        sets[0] = _materials.Set(slot);
        sets[1] = _shadowMaps.Set(slot);
        _device.PInvoke.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, layout, 0, 2, sets, 0, null);
    }

    // In Prepare, after the Views' transforms and the terrain's selection: this Frame's cascades from the first View,
    // each one's group transforms after the Views', and what each View's receivers read.
    [HotPath]
    private void PrepareShadows(int2 target, int groupCount)
    {
        _preparedCascades = 0;
        var settings = ShadowSettings.Of(_content.Shadows, _gpu.Info.Kind == DeviceKind.Cpu);
        _shadowMaps.Update(settings.Size, settings.Cascades);
        var views = _content.Views;
        if (views.Count == 0)
        {
            return;
        }

        var first = views[0];
        var (_, size) = first.Area.Pixels(target);
        var aspect = size.X > 0 && size.Y > 0 ? size.X / (double)size.Y : 1;
        var camera = new CameraView(first.Camera, aspect);
        var tanY = Math.Tan(first.Camera.VerticalFieldOfView * 0.5);
        // The light that casts: the sun, or the moon when the Atmosphere finds it the stronger. The snap grid stays
        // anchored at the DirectionalLight's frame either way.
        var light = _content.Light;
        var toCamera = _content.ToCamera(light.Frame == default ? camera.Frame : light.Frame, camera.Frame);
        var caster = _content.Atmosphere is { } atmosphere ? atmosphere.Lights(0).Caster : toCamera.ApplyDirection(light.Direction);
        _sun.Prepare(settings, camera, tanY * aspect, tanY, caster, toCamera.Apply(default), ContentStamp(camera.Frame));

        var drawn = _sun.Drawn;
        for (var k = 0; k < drawn.Length; k++)
        {
            _cascadeOf[k] = drawn[k];
            WriteGroupViews(_sun.ViewOf(drawn[k]), (views.Count + k) * groupCount);
        }

        _preparedCascades = drawn.Length;
        _content.Terrain?.PrepareShadows(_sun, drawn);
        for (var v = 0; v < views.Count; v++)
        {
            var view = new CameraView(views[v].Camera, 1);
            _receivers[v] = _sun.Settings.Cascades == 0 ? default : _sun.Receiver(view, _content.ToCamera(view.Frame, _sun.Frame));
        }
    }

    // What casts, as far as the far cascades care: a change redraws them on their next turn. Each MeshInstance's and
    // group's placement in the cascades' frame (its position, its frame's turn, its own rotation and scale, so a
    // moving Reference Frame counts), its mesh, groups arriving and leaving, meshes and Impostors becoming ready, and
    // the terrain's casting Nodes all count. The GPU Scatter's groups cast nothing (cull.slang's shadow mode skips
    // them), so they do not. What this misses, the refresh every SunShadows.RefreshFrames catches.
    [HotPath]
    private long ContentStamp(FrameId frame)
    {
        var stamp = (long)_meshes.Rows.Count;
        var meshes = _content.Meshes;
        for (var i = 0; i < meshes.Count; i++)
        {
            var instance = meshes[i];
            var position = instance.Position;
            stamp = Mix(stamp, _content.ToCamera(position.Frame, frame), position.Offset);
            var rotation = instance.Rotation;
            stamp = Mix(stamp, new double3(rotation.X, rotation.Y, rotation.Z));
            stamp = Mix(stamp, BitConverter.DoubleToInt64Bits(rotation.W) ^ (BitConverter.DoubleToInt64Bits(instance.Scale) * 31));
            stamp = Mix(stamp, instance.Written.MeshRow);
        }

        var groups = _content.Groups;
        for (var g = 0; g < groups.Count; g++)
        {
            var group = groups[g];
            if (group.Scatter)
            {
                continue;
            }

            var origin = group.Origin;
            stamp = Mix(stamp, group.Uploaded ? group.Count : -1);
            stamp = Mix(stamp, group.Arrival is > 0 and < InstanceCull.ArrivalShadowSwap ? 1 : 0);
            stamp = Mix(stamp, _content.ToCamera(origin.Frame, frame), origin.Offset);
        }

        // By index: the rows are an interface, whose enumerator would allocate.
        var rows = _meshes.Rows;
        for (var r = 0; r < rows.Count; r++)
        {
            stamp = Mix(stamp, rows[r] switch
            {
                null => 0,

                // A variant slot casts its target, or in an arrival's first half the mesh it replaced (cull.slang).
                { IsProxy: true } proxy => ((proxy.Target?.Row ?? -1) * 8L) + (proxy.Arrival is > 0 and < InstanceCull.ArrivalShadowSwap ? 3 : 5),
                { } mesh => (mesh.IsResident ? 1 : 2) + (ImpostorWord(mesh) != 0 ? 4 : 0),
            });
        }

        return Mix(stamp, _content.Terrain?.ShadowStamp ?? 0);
    }

    // A placement: the point and the turn of the frame's axes, as the cascades' frame sees them.
    private static long Mix(long stamp, in FrameTransform toFrame, double3 offset)
    {
        stamp = Mix(stamp, toFrame.Apply(offset));
        stamp = Mix(stamp, toFrame.ApplyDirection(double3.UnitX));
        return Mix(stamp, toFrame.ApplyDirection(double3.UnitY));
    }

    private static long Mix(long stamp, double3 value) =>
        Mix(stamp, BitConverter.DoubleToInt64Bits(value.X) ^ (BitConverter.DoubleToInt64Bits(value.Y) * 31) ^ (BitConverter.DoubleToInt64Bits(value.Z) * 961));

    private static long Mix(long stamp, long value) => (stamp * 1_000_003) ^ value;

    // The cull pass's part, after the Views' early cull: each cascade drawn this Frame culled in the shadow mode, every
    // group but the Scatter's. The pyramid's set stays bound from the early cull.
    [HotPath]
    private void DispatchCascades(VkCommandBuffer commands, int slot)
    {
        if (_culledCascades == 0 || _scatterSlice == 0)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Compute, _cullPipelines[(int)CullMode.Shadow]);
        for (var k = 0; k < _culledCascades; k++)
        {
            var push = CascadePushFor(_rings[slot].Address, _works[slot].Address, _culledViews + k, _cascadeOf[k]);
            table.vkCmdPushConstants.Invoke(commands, _cullLayout, VkShaderStageFlags.ComputeBit, 0, sizeof(CullPush), &push);
            table.vkCmdDispatch.Invoke(commands, Math.Min(_scatterSlice, SliceRow), (_scatterSlice + SliceRow - 1) / SliceRow, 1);
        }
    }

    // cull.slang's shadow mode for one cascade: its box, its casters' Detail Level, and whether Impostors cast in it.
    // Only the nearest cascade may ask for a finer level than the last; cascades from the third on cast Impostors, as
    // a far cascade's footprint holds tens of thousands of trees (M3 slice 23).
    private CullPush CascadePushFor(ulong ring, ulong work, int cullView, int cascade)
    {
        var start = work + (ulong)(cullView * _workLayout.Stride);
        var settings = _sun.Settings;
        var extent = (float)_sun[cascade].Extent(settings.Size);
        var level = cascade == 0 ? settings.NearLevel : ShadowSettings.LastLevel;
        var impostors = cascade >= ImpostorCascade ? 1u << 8 : 0u;
        return new CullPush
        {
            Instances = _pool.Address,
            Meshes = ring + (ulong)_ringLayout.Rows,
            Groups = ring + (ulong)_ringLayout.Groups + (ulong)(cullView * _preparedGroups * sizeof(GroupView)),
            Slices = ring + (ulong)_ringLayout.Slices,
            Commands = start,
            Visible = start + (ulong)_workLayout.Visible,
            Faded = start + (ulong)_workLayout.Faded,
            View = ring + (ulong)(cullView * sizeof(ViewConstants)),
            Visibility = _visibility.Address,
            SliceCount = (uint)_scatterSlice,
            FirstSlice = 0,
            Levels = (uint)level | impostors,
            Planes = new float4(extent, extent, extent + (float)SunShadows.Toward, 0),
        };
    }

    // A cascade's constants in the ring: its light axes as rows, orthographic, and the first View's camera's offset
    // from its centre, for the terrain.
    [HotPath]
    private ViewConstants CascadeConstants(int cascade)
    {
        var camera = _sun.ViewOf(cascade);
        var first = new CameraView(_content.Views[0].Camera, 1);
        var offset = first.Origin - _sun[cascade].Centre;
        return new ViewConstants
        {
            View0 = new float4(camera.ViewRow0, 0),
            View1 = new float4(camera.ViewRow1, 0),
            View2 = new float4(camera.ViewRow2, 0),
            Projection = camera.Projection,
            Depth = _sun.DepthRow(cascade),
            Origin = new float4((float)offset.X, (float)offset.Y, (float)offset.Z, 0),

            // The near cascades sway with the Views; the far ones keep the rest pose, so the wind never redraws them, and
            // their receivers undo their own sway.
            Wind = cascade < SwayingCascades ? WindIn(camera.Frame) : default,
            WindTime = _windTime,
        };
    }

    // The shadows pass: each cascade culled this Frame drawn into its layer, then every layer back to the receivers.
    [HotPath]
    private void RecordShadowsInto(in PassContext pass)
    {
        var commands = pass.Commands;
        var maps = _shadowMaps;
        if (_culledCascades == 0)
        {
            if (maps.Fresh)
            {
                maps.ToReading(commands);
            }

            return;
        }

        maps.ToDrawing(commands);
        ref var table = ref _device.PInvoke;
        var size = maps.Size;
        for (var k = 0; k < _culledCascades; k++)
        {
            var cullView = _culledViews + k;
            var depth = new VkRenderingAttachmentInfo
            {
                ImageView = maps.Layer(_cascadeOf[k]),
                ImageLayout = VkImageLayout.DepthAttachmentOptimal,
                LoadOp = VkAttachmentLoadOp.Clear,
                StoreOp = VkAttachmentStoreOp.Store,
            };
            depth.ClearValue.DepthStencil.Depth = 0f;
            var rendering = new VkRenderingInfo { RenderArea = new VkRect2D { Extent = new VkExtent2D(size, size) }, LayerCount = 1, DepthAttachment = &depth };
            table.vkCmdBeginRendering.Invoke(commands, &rendering);
            var viewport = new VkViewport { Width = size, Height = size, MinDepth = 0, MaxDepth = 1 };
            var scissor = Scissor(default, new int2(size, size));
            table.vkCmdSetViewport.Invoke(commands, 0, 1, &viewport);
            table.vkCmdSetScissor.Invoke(commands, 0, 1, &scissor);
            table.vkCmdSetDepthBias.Invoke(commands, 0, 0, CasterSlopeBias);
            if (_commandCount > 0)
            {
                DrawCasters(commands, pass.Slot, cullView);
            }

            _content.Terrain?.DrawShadow(commands, pass.Slot, ViewAddress(pass.Slot, cullView), k);
            table.vkCmdEndRendering.Invoke(commands);
        }

        maps.ToReading(commands);
    }

    // One cascade's instances: solid buckets with no fragment shader, cut-outs with their coverage, both sides of
    // every face, then its Impostors.
    [HotPath]
    private void DrawCasters(VkCommandBuffer commands, int slot, int cullView)
    {
        ref var table = ref _device.PInvoke;
        var set = _materials.Set(slot);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 0, 1, &set, 0, null);
        var buffer = _meshes.Buffer;
        var zero = default(Brutal.ByteSize64);
        table.vkCmdBindVertexBuffers.Invoke(commands, 0, 1, &buffer, &zero);
        table.vkCmdBindIndexBuffer.Invoke(commands, buffer, zero, VkIndexType.UInt32);
        var draw = DrawPushFor(slot, cullView);
        var (work, compact, count, materials) = IndirectFor(slot, cullView, CullMode.Early);
        var bound = -1;
        for (var b = 0; b < MeshBuckets; b++)
        {
            // bucket = kind * 6 + shading * 2 + doubleSided; nothing fades in a cascade.
            var shading = (MeshShading)(b / 2 % 3);
            if (_bucketCommands[b] == 0 || shading == MeshShading.Faded)
            {
                continue;
            }

            var pipeline = (b / 6 * 2) + (shading == MeshShading.Masked ? 1 : 0);
            if (pipeline != bound)
            {
                bound = pipeline;
                table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _casterPipelines[pipeline]);
            }

            DrawBucket(commands, draw, b, work, compact, count, materials);
        }

        var cards = _bucketCommands[ImpostorBucket];
        if (cards == 0)
        {
            return;
        }

        table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _impostorCaster);
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _impostorLayout, 0, 1, &set, 0, null);
        var start = _bucketStarts[ImpostorBucket];
        var push = draw with { DrawMaterials = materials + (start * sizeof(uint)) };
        table.vkCmdPushConstants.Invoke(commands, _impostorLayout, Stages, 0, sizeof(DrawPush), &push);
        table.vkCmdDrawIndexedIndirectCount.Invoke(
            commands, work, (Brutal.ByteSize64)(compact + (start * sizeof(DrawCommand))), work,
            (Brutal.ByteSize64)(count + (ImpostorBucket * sizeof(uint))), (int)cards, sizeof(DrawCommand));
    }

    // A caster's pipeline: depth only into a cascade's layer, reversed-Z, both sides of every face, with the slope
    // bias dynamic. A solid caster has no fragment shader, so the GPU keeps its early depth test. kind is the vertex
    // kind's specialisation constant, null for the card; the vertex input is PackedVertex's attributes at the locations
    // whose bits inputs sets, which its vertex entry point reads.
    private VkPipeline CreateCasterPipeline(
        VkPipelineCache cache, VkShaderModule module, VkPipelineLayout layout, VertexKind? kind, ReadOnlySpan<byte> vertexName, ReadOnlySpan<byte> fragmentName, uint inputs)
    {
        fixed (byte* vertex = vertexName)
        fixed (byte* fragment = fragmentName)
        {
            var kindValue = (uint)(kind ?? VertexKind.Static);
            var entry = new VkSpecializationMapEntry { ConstantID = 0, Offset = (Brutal.ByteSize32)0, Size = (Brutal.ByteSize64)sizeof(uint) };
            var specialization = new VkSpecializationInfo { MapEntryCount = 1, MapEntries = &entry, DataSize = (Brutal.ByteSize64)sizeof(uint), Data = &kindValue };
            var special = kind is null ? null : &specialization;
            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Module = module, Name = vertex, SpecializationInfo = special };
            stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Module = module, Name = fragment, SpecializationInfo = special };
            var binding = new VkVertexInputBindingDescription { Binding = 0, Stride = (Brutal.ByteSize32)PackedVertex.Bytes, InputRate = VkVertexInputRate.Vertex };
            var attribute = stackalloc VkVertexInputAttributeDescription[5];
            var attributes = 0;
            for (var location = 0; location < 5; location++)
            {
                if ((inputs & (1u << location)) != 0)
                {
                    attribute[attributes++] = Attribute(location);
                }
            }

            var vertexInput = new VkPipelineVertexInputStateCreateInfo
            {
                VertexBindingDescriptionCount = 1,
                VertexBindingDescriptions = &binding,
                VertexAttributeDescriptionCount = attributes,
                VertexAttributeDescriptions = attribute,
            };
            return CreateDepthOnlyPipeline(_gpu, cache, layout, stages, fragmentName.IsEmpty ? 1 : 2, &vertexInput);
        }
    }

    // The fixed state every depth-only caster shares, terrain's too (TerrainDraw.DrawShadow). Where the device clamps
    // depth, a caster nearer the sun than the cascade's Toward reach still casts, flattened onto its near plane;
    // elsewhere it is clipped.
    internal static VkPipeline CreateDepthOnlyPipeline(
        GpuDevice gpu, VkPipelineCache cache, VkPipelineLayout layout, VkPipelineShaderStageCreateInfo* stages, int stageCount, VkPipelineVertexInputStateCreateInfo* vertexInput)
    {
        var assembly = new VkPipelineInputAssemblyStateCreateInfo { Topology = VkPrimitiveTopology.TriangleList };
        var viewport = new VkPipelineViewportStateCreateInfo { ViewportCount = 1, ScissorCount = 1 };
        var raster = new VkPipelineRasterizationStateCreateInfo
        {
            PolygonMode = VkPolygonMode.Fill,
            CullMode = VkCullModeFlags.None,
            FrontFace = VkFrontFace.CounterClockwise,
            DepthClampEnable = (gpu.EnabledFeatures & DeviceFeatures.DepthClamp) != 0,
            DepthBiasEnable = true,
            LineWidth = 1,
        };
        var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = VkSampleCountFlags._1Bit };
        var depthState = new VkPipelineDepthStencilStateCreateInfo { DepthTestEnable = true, DepthWriteEnable = true, DepthCompareOp = VkCompareOp.Greater };
        var blend = new VkPipelineColorBlendStateCreateInfo();
        var dynamicStates = stackalloc VkDynamicState[3];
        dynamicStates[0] = VkDynamicState.Viewport;
        dynamicStates[1] = VkDynamicState.Scissor;
        dynamicStates[2] = VkDynamicState.DepthBias;
        var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 3, DynamicStates = dynamicStates };
        var rendering = new VkPipelineRenderingCreateInfo { DepthAttachmentFormat = ShadowMaps.Format };
        var info = new VkGraphicsPipelineCreateInfo
        {
            Next = &rendering,
            StageCount = stageCount,
            Stages = stages,
            VertexInputState = vertexInput,
            InputAssemblyState = &assembly,
            ViewportState = &viewport,
            RasterizationState = &raster,
            MultisampleState = &multisample,
            DepthStencilState = &depthState,
            ColorBlendState = &blend,
            DynamicState = &dynamic,
            Layout = layout,
        };
        VkPipeline pipeline;
        var device = gpu.Device;
        GpuDevice.Check(device.PInvoke.vkCreateGraphicsPipelines.Invoke(device.Handle, cache, 1, &info, null, &pipeline), "vkCreateGraphicsPipelines");
        return pipeline;
    }
}
