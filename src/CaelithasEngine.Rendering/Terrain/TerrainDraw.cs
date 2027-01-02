using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using System.Collections.Immutable;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Terrain;

// Draws terrains inside the Views pass (engine/shaders/terrain.slang): per View, terrain and cull phase, one indirect
// instanced draw of the shared grid mesh, an instance per Node the GPU cull kept (TerrainDraw.Cull.cs). The early phase
// draws with the View's early instances, before its first pyramid; the late phase after the late instances, before
// foliage, so terrain occludes both. Prepare runs before the Frame acquires its image: it streams each terrain
// (TerrainStreamer), records every Node in view with its culling sphere, and encodes each View's eye (TerrainPosition).
// Upload runs in the pass before its first rendering scope: the Tile Pools' copies, the records into the frame slot's
// ring, and every View's early cull. Neither allocates once the arrays and rings have grown. A terrain with a
// TerrainMaterial whose textures are on the GPU draws with the textured fragment: its layers are Materials in the
// material table, sampled through its bindless set, and every pixel is lit by the View's Shading Preset.
internal sealed unsafe partial class TerrainDraw : IDisposable
{
    // One request per Shading Preset, by its Index: terrain.slang linked with the preset's module, as ViewPass.Shaders.
    // Precise: every float operation carries NoContraction, so no driver reassociates or fuses relativeOf's exact
    // differences into sums at the body's scale (TerrainPosition).
    // Then once more for each, the entry points lit by Light Tiles (UseFineLight), in modules of their own: the others stay the code they are without them.
    public static readonly ImmutableArray<ShaderRequest> Shaders =
    [
        .. ShadingPreset.All.Select(static preset => RequestOf(
            preset, [], "terrainVertex", "texturedFragment", "standInVertex", "terrainFragment", "prepassVertex", "texturedPrepass", "standInPrepassVertex", "standInPrepass", "wireVertex", "wireFragment")),
        .. ShadingPreset.All.Select(static preset => RequestOf(preset, [new("FINE_LIGHT", "1")], "litTerrainVertex", "litTexturedFragment")),
    ];

    private static ShaderRequest RequestOf(ShadingPreset preset, ImmutableArray<ShaderDefine> defines, params string[] entries) =>
        new("engine/shaders/terrain.slang", entries) { Links = [preset.Module], Floats = ShaderFloats.Precise, Defines = defines };

    private const VkShaderStageFlags Stages = VkShaderStageFlags.VertexBit | VkShaderStageFlags.FragmentBit;

    private readonly GpuDevice _gpu;
    private readonly Device _device;
    private readonly ViewContent _content;

    // As Shaders: each preset's, then each preset's lit by Light Tiles.
    private readonly PipelineShader[] _modules = new PipelineShader[2 * ShadingPreset.All.Length];
    private readonly VkPipelineLayout _layout;
    private readonly VkPipeline _caster;

    // Every pipeline has a second one for a terrain that goes through a step (TerrainDraw.Steps.cs): the other draw pipelines in
    // the second half of their arrays.
    private VkPipeline _stepCaster;
    private readonly VkPipelineCache _pipelineCache;
    private VkPipeline _stepWire;
    private readonly VkDescriptorSetLayout _shadowSetLayout;

    // Per preset, preset * PresetPipelines + prepass * 2 + textured: the shading draws of the stand-in colours and the
    // textured ground, then their depth pre-pass; the shading of a textured ground with a far field; last, from FirstHexPipeline,
    // the shading of the two textured ones read through hexagons, null until ground asks for them (UseHexTiling). From FirstClassPipeline
    // the five for ground by Surface Class (TerrainMaterial.Classes), null until ground asks for them too: textured, with a far field, the two
    // through hexagons, and the pre-pass.
    private const int PresetPipelines = 12;
    private const int FirstHexPipeline = 5;
    private const int FirstClassPipeline = 7;
    private readonly VkPipeline[] _pipelines = new VkPipeline[2 * ShadingPreset.All.Length * PresetPipelines];
    private readonly VkFormat _sceneFormat;
    private readonly VkFormat _depthFormat;
    private VkPipeline _wire;
    private VkSampleCountFlags _samples = VkSampleCountFlags._1Bit;

    // Whether ground that asks for it (TerrainMaterial.HexTiled) is read through hexagons, and whether the pipelines for it are
    // there. Once made they stay, so turning it off and on again costs nothing.
    private bool _hexTiling;
    private bool _hasHexTiles;
    private bool _hasClasses;

    // What makes Light Tiles (UseFineLight).
    private readonly GenerationPool _generation;
    private readonly ILogger _logger;
    private readonly MaterialTable _materialTable;
    private readonly VkBuffer _indices;
    private readonly VmaAllocation _indexMemory;
    private readonly Ring[] _rings = new Ring[Swapchain.FramesInFlight];

    private NodeRecord[] _records = new NodeRecord[256];
    private Batch[] _batches = new Batch[8];
    private TerrainMotion[] _motion = new TerrainMotion[8];
    private TerrainLook[] _looks = new TerrainLook[8];
    private long _frame;
    private int _recordCount;

    // The step between the rows and columns this Frame's Views draw (TerrainGrid): 1, or CasterStep.
    private int _step = 1;

    // The Views times the terrains: one batch each of ground, then of liquid once any terrain may have some.
    private int _placed;

    // The kind of batch after ground and liquid that holds the Nodes with both grounds of a step, which take pipelines of
    // their own; only in a Frame in which a terrain changes.
    private int _stepKind = 1;

    // The last kind of batch, of half Views alone: the Nodes that lie on their parent's grid already, drawn at every other row and column of the others.
    private int _sparseKind = 1;

    // What the steps of changing terrains count their seconds from.
    private readonly long _started;

    // The sun's casters: each terrain's resident Nodes the first View selected, in view or not, with their bounds in
    // body axes; then the records each cascade drawn this Frame keeps, a run per cascade and terrain, after the ring's
    // own contents.
    private NodeRecord[] _casterRecords = new NodeRecord[256];

    // The same Nodes with their morph pinned off, as the cached cascades draw them: shape by Node and edges alone, so a
    // Node redrawn later matches what its neighbours drew. Their keys: Node, edges and terrain, for the diff.
    private NodeRecord[] _casterPinned = new NodeRecord[256];
    private long[] _casterKeys = new long[256];
    private NodeBounds[] _casterBounds = new NodeBounds[256];
    private bool[] _casterMoved = new bool[256];

    // By how much each stands out over itself in the grid shadows are cast by (TerrainNode.StandsOut).
    private float[] _casterStandsOut = new float[256];

    // InvalidateShadows' diff: last Frame's caster keys, sorted, with their spheres in the cascades' frame, and this
    // Frame's being sorted.
    private long[] _lastKeys = new long[256];
    private (double3 Centre, double Radius)[] _lastSpheres = new (double3, double)[256];
    private int _lastCount;
    private long[] _sortedKeys = new long[256];
    private (double3 Centre, double Radius)[] _sortedSpheres = new (double3, double)[256];
    private CasterSource[] _casterSources = new CasterSource[8];
    private int _casterCount;
    private NodeRecord[] _shadowRecords = new NodeRecord[256];

    // The first record of each cascade's and terrain's, how many are cast by every second row and column, and how many after them by all.
    private int3[] _shadowRuns = new int3[8 * ShadowSettings.MaxCascades];
    private int _shadowCount;

    // Each terrain's body as the cascades' frame saw it last Frame (InvalidateShadows): if it moved, every Node of it
    // did. A caster key keeps its terrain's index in its top TerrainBits bits, its Node's hash, mixed, below them.
    private const int TerrainBits = 8;
    private const int MostTerrains = 1 << TerrainBits;
    private long[] _lastBodies = new long[8];
    private bool[] _movedBodies = new bool[8];
    private int _lastTerrains;
    private int _lastStep = 1;
    private int _terrains;
    private bool _disposed;

    public TerrainDraw(
        GpuDevice gpu, IReadOnlyList<CompiledShader> shaders, CompiledShader cullShader, VkPipelineCache cache, VkFormat sceneFormat, VkFormat depthFormat, ViewContent content, MaterialTable materials, GenerationPool generation, ILogger logger)
    {
        (_generation, _logger) = (generation, logger);
        foreach (var shader in shaders)
        {
            if (!shader.Succeeded)
            {
                throw new InvalidOperationException($"The engine's terrain shader failed to compile:\n{shader.Diagnostics}");
            }

            if (shader.Layout.PushConstantBytes != sizeof(DrawConstants))
            {
                throw new InvalidOperationException(
                    $"terrain.slang's push constants take {shader.Layout.PushConstantBytes} bytes and TerrainDraw.DrawConstants {sizeof(DrawConstants)}: make the two layouts match.");
            }
        }

        _gpu = gpu;
        _device = gpu.Device;
        _content = content;
        _started = content.Time.GetTimestamp();
        _materialTable = materials;
        ref var vk = ref _device.PInvoke;
        var handle = _device.Handle;
        for (var i = 0; i < _modules.Length; i++)
        {
            _modules[i] = new PipelineShader(_device, shaders[i]);
        }

        // Set 0: the material table's bindless set, which the textured ground reads; set 1: the sun's shadow maps, laid
        // out as ViewPass's receivers have them (ShadowMaps).
        _shadowSetLayout = ShadowMaps.CreateSetLayout(_device);
        var setLayouts = stackalloc VkDescriptorSetLayout[2];
        setLayouts[0] = materials.SetLayout;
        setLayouts[1] = _shadowSetLayout;
        var range = new VkPushConstantRange { StageFlags = Stages, Size = (Brutal.ByteSize32)sizeof(DrawConstants) };
        var layoutInfo = new VkPipelineLayoutCreateInfo { SetLayoutCount = 2, SetLayouts = setLayouts, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(vk.vkCreatePipelineLayout.Invoke(handle, &layoutInfo, null, &layout), "vkCreatePipelineLayout");
        _layout = layout;
        (_lightSetLayout, _litLayout) = CreateLitLayout();
        _sceneFormat = sceneFormat;
        _depthFormat = depthFormat;
        _pipelineCache = cache;
        _wire = CreateDrawPipelines(cache, _pipelines);
        _caster = CreateCaster(cache);

        // The Views' grid, then the cascades' coarser one after it in the same buffer, then the drowned Nodes' liquid's, then the half Views' for
        // Nodes on their parent's grid.
        ushort[] indices = [.. GridIndices(1), .. GridIndices(CasterStep), .. GridIndices(DrownedStep), .. GridIndices(2 * CasterStep)];
        IndexCount = GridIndices(1).Length;
        CasterIndexCount = GridIndices(CasterStep).Length;
        DrownedIndexCount = GridIndices(DrownedStep).Length;
        SparseIndexCount = GridIndices(2 * CasterStep).Length;
        var bufferInfo = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)(indices.Length * sizeof(ushort)), Usage = VkBufferUsageFlags.IndexBufferBit, SharingMode = VkSharingMode.Exclusive };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(gpu.Allocator.CreateBuffer(bufferInfo, allocation, out _indices, out _indexMemory, out var mapped), "vmaCreateBuffer");
        MemoryMarshal.AsBytes(indices.AsSpan()).CopyTo(new Span<byte>(mapped.PMappedData, indices.Length * sizeof(ushort)));
        GpuDevice.Check(gpu.Allocator.FlushAllocation(_indexMemory, default, (Brutal.ByteSize)(indices.Length * sizeof(ushort))), "vmaFlushAllocation");
        CreateCull(cullShader, cache);
    }

    // Indices in the shared full grid mesh: the 64 x 64 quads and the four skirts.
    public int IndexCount { get; }

    // The cascades' grid, and the Views' own with TerrainGrid.Half: every other row and column, so a Node is a quarter of
    // the triangles. Under full Views, the even vertices it keeps are the ones the morph never moves, and the receivers'
    // normal offset covers what the coarser surface misses (M3 slice 23: the terrain cast most of the forest walk's shadow
    // triangles). Under half Views, a cascade 0 drawn every Frame casts the drawn ground itself, morph and all.
    internal const int CasterStep = 2;

    // Indices in the cascades' and the half Views' grid, which follows the full Views' in the index buffer.
    internal int CasterIndexCount { get; }

    // Indices in the grid of every fourth row and column, the last in the index buffer.
    private int SparseIndexCount { get; }

    // The vertex ids terrain.slang reads as the grid, (i, j) at j * 65 + i, then the skirts, using every step-th row and
    // column. Every quad's diagonal runs from (i, j) to (i + step, j + step), which the morph needs;
    // triangles wind counter-clockwise seen from outside the body, as S2's faces are right-handed. Skirt k runs along
    // its edge so its quads face away from the Node. Row by row: strips of 6 and of 16 quads, which should reuse more
    // vertices, were 9 to 13 % and about 4 % slower on an AMD integrated GPU (docs/plans/nature-results-igpu-slices.md).
    public static ushort[] GridIndices(int step)
    {
        const int n = SurfaceChunk.Samples;
        const int q = SurfaceChunk.Quads;
        var indices = new List<ushort>((q * q * 6) + (4 * q * 6));
        for (var j = 0; j < q; j += step)
        {
            for (var i = 0; i < q; i += step)
            {
                var v00 = (ushort)((j * n) + i);
                var v10 = (ushort)(v00 + step);
                var v01 = (ushort)(v00 + (step * n));
                var v11 = (ushort)(v01 + step);
                indices.AddRange([v00, v10, v11, v00, v11, v01]);
            }
        }

        // Each edge's grid vertices in the order that makes (a, a', b) face outwards, and the skirt vertex below each.
        for (var edge = 0; edge < 4; edge++)
        {
            for (var t = 0; t < q; t += step)
            {
                var u = t + step;
                var (a, b) = edge switch
                {
                    0 => ((0 * n) + t, (0 * n) + u),                    // MinY, along +i
                    1 => ((t * n) + q, (u * n) + q),                    // MaxX, along +j
                    2 => ((q * n) + q - t, (q * n) + q - u),            // MaxY, along −i
                    _ => ((q - t) * n, (q - u) * n),                    // MinX, along −j
                };
                var (sa, sb) = edge switch
                {
                    0 => (t, u),
                    1 => (t, u),
                    2 => (q - t, q - u),
                    _ => (q - t, q - u),
                };
                var skirtA = (ushort)((n * n) + (edge * n) + sa);
                var skirtB = (ushort)((n * n) + (edge * n) + sb);
                indices.AddRange([(ushort)a, skirtA, (ushort)b, (ushort)b, skirtA, skirtB]);
            }
        }

        return [.. indices];
    }

    // Before the Frame acquires its image: streams every terrain and works out each View's drawn Nodes. frame: the
    // Views pass's Frame count, which the material table keys its once-per-Frame updates by. Per View, whether it has a
    // last Frame and its camera then (ViewPass.Follows), for the terrain's motion. seconds: the wind's clock, which the
    // liquid's ripples run by.
    [HotPath]
    public void Prepare(int2 target, long frame, double seconds, ReadOnlySpan<bool> follows, ReadOnlySpan<CameraView> lastCameras)
    {
        var terrains = _content.Terrains;
        var views = _content.Views;
        _terrains = terrains.Count;
        _recordCount = 0;
        _casterCount = 0;
        _shadowCount = 0;
        _placed = views.Count * terrains.Count;
        _stepKind = AnyWet(terrains) ? BatchKinds : 1;
        _sparseKind = _stepKind + (AnyInSteps(terrains) ? 1 : 0);
        _batchCount = _placed * (_sparseKind + 1);
        _frame = frame;
        _seconds = seconds;
        if (_batches.Length < _batchCount)
        {
            GrowBatches(_batchCount);
        }

        if (_casterSources.Length < terrains.Count)
        {
            GrowSources(terrains.Count);
        }

        LayOutBits();
        _step = _content.TerrainStep;
        if (_seesInto.Length < views.Count)
        {
            Array.Resize(ref _seesInto, views.Count);
        }

        Array.Clear(_seesInto);
        for (var t = 0; t < terrains.Count; t++)
        {
            var terrain = terrains[t];
            var streamer = terrain.Streamer;
            var draw = terrain.Visible && target.X > 0 && target.Y > 0;
            if (draw)
            {
                streamer.Step = _step;
                streamer.OrbitReach = _content.OrbitReach;
                streamer.Clock = _content.Time.GetElapsedTime(_started).TotalSeconds;
                streamer.BeginFrame();
                terrain.Light?.Tiles.BeginFrame(streamer.Surface, streamer.Changing, streamer.ToCome, streamer.Clock);
            }

            var layers = default(uint4);
            var textured = draw && Layers(terrain, frame, out layers);
            var classes = textured ? terrain.ClassGrounds : null;
            var sward = classes is not null ? new float4(classes.SeaColour, 2) : textured && terrain.Material is { } material ? material.Overall() : default;

            _casterSources[t] = default;
            for (var v = 0; v < views.Count; v++)
            {
                var index = (v * terrains.Count) + t;
                ref var batch = ref _batches[index];
                batch = default;
                _motion[index] = default;
                _looks[index] = default;
                ForgetWater(terrain, index);
                if (draw)
                {
                    batch = Prepare(terrain, views[v], target, textured, classes, layers, sward, index, (uint)(((v * _words) + _wordBase[t]) * 32), follows[v], lastCameras[v]);
                }
            }

            if (draw)
            {
                // A Frame that recorded nothing left its uploads pending: integrate more only once they are on the GPU.
                streamer.EndFrame(integrate: terrain.Pool.PendingCount == 0);
                if (terrain.Light is { } light)
                {
                    light.Tiles.EndFrame(integrate: light.Pool.PendingCount == 0, _step);
                }
            }
            else
            {
                // Nobody sees it, so nothing has to be built first.
                streamer.EndStep();
            }
        }
    }

    // In the Views pass, before its first rendering scope: the Tile Pools' uploads, the frame slot's Node records and
    // every View's early cull. pyramid is the instance cull's descriptor set (ViewPass), which the cull binds.
    [HotPath]
    public void Upload(VkCommandBuffer commands, int slot, VkDescriptorSet pyramid)
    {
        ReadOccluded(slot);
        var terrains = _content.Terrains;
        for (var t = 0; t < terrains.Count; t++)
        {
            terrains[t].Pool.Record(commands, slot);
            terrains[t].Light?.Pool.Record(commands, slot);
        }

        if (_recordCount == 0 && _shadowCount == 0)
        {
            return;
        }

        var layout = new RingLayout(_recordCount, _batchCount);
        var bytes = layout.Shadows + ((long)_shadowCount * sizeof(NodeRecord));
        ref var ring = ref _rings[slot];
        if (ring.Bytes < bytes)
        {
            // The slot's previous Frame has finished (its fence was waited on before acquire), so its ring is free.
            Destroy(ring);
            ring = CreateRing(Math.Max(bytes, ring.Bytes * 2));
        }

        // Each batch's two commands draw the grid; the cull counts their instances.
        if (_commandTemplate.Length < _batchCount * 2)
        {
            _commandTemplate = GrowCommands(_batchCount);
        }

        _commandTemplate.AsSpan(0, _batchCount * 2).Fill(
            _step == 1 ? new DrawCommand { IndexCount = (uint)IndexCount } : new DrawCommand { IndexCount = (uint)CasterIndexCount, FirstIndex = (uint)IndexCount });
        _commandTemplate.AsSpan(2 * _sparseKind * _placed, 2 * _placed).Fill(
            new DrawCommand { IndexCount = (uint)SparseIndexCount, FirstIndex = (uint)(IndexCount + CasterIndexCount + DrownedIndexCount) });
        if (_stepKind > 1)
        {
            var drowned = new DrawCommand { IndexCount = (uint)DrownedIndexCount, FirstIndex = (uint)(IndexCount + CasterIndexCount) };
            _commandTemplate.AsSpan(2 * Drowned * _placed, 2 * _placed).Fill(drowned);
            _commandTemplate.AsSpan(2 * DrownedRivers * _placed, 2 * _placed).Fill(drowned);
        }

        _records.AsSpan(0, _recordCount).CopyTo(new Span<NodeRecord>(ring.Mapped, _recordCount));
        _culls.AsSpan(0, _recordCount).CopyTo(new Span<NodeCull>(ring.Mapped + layout.Culls, _recordCount));
        _commandTemplate.AsSpan(0, _batchCount * 2).CopyTo(new Span<DrawCommand>(ring.Mapped + layout.Commands, _batchCount * 2));
        _shadowRecords.AsSpan(0, _shadowCount).CopyTo(new Span<NodeRecord>(ring.Mapped + layout.Shadows, _shadowCount));
        GpuDevice.Check(_gpu.Allocator.FlushAllocation(ring.Memory, default, (Brutal.ByteSize)bytes), "vmaFlushAllocation");
        if (_recordCount > 0)
        {
            RecordEarly(commands, slot, ring, pyramid);
        }
    }

    // Inside a rendering scope: each terrain's Nodes the phase's cull kept, in one indirect instanced draw, into the depth
    // pre-pass, or lit by the View's Shading Preset through the shadow maps' set where its depth is EQUAL. The wireframe
    // Debug View draws both phases' lines after the late shading, which would otherwise cover early lines.
    [HotPath]
    public void Draw(VkCommandBuffer commands, int view, ulong viewConstants, int slot, VkDescriptorSet shadows, bool late, ShadingPreset preset, bool prepass)
    {
        ref var table = ref _device.PInvoke;
        var sets = stackalloc VkDescriptorSet[2];
        sets[0] = _materialTable.Set(slot);
        sets[1] = shadows;
        table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 0, 2, sets, 0, null);
        var work = _works[slot];
        var visible = new WorkLayout(_batchCount, _recordCount).Visible;
        var wire = false;
        for (var n = 0; n < Grounds; n++)
        {
            var b = GroundOf(n, view);
            var batch = _batches[b];
            if (batch.Count == 0)
            {
                continue;
            }

            var pipeline = PipelineOf(preset, batch, prepass);
            if (_pipelines[pipeline].IsNull())
            {
                FinishSteps();
            }

            // Lit by its tiles, unless a View took on a preset whose pipeline is still to come.
            var isLit = !prepass && batch.Textured && batch.Terrain is { Light.Pool.IsMade: true } && !_litPipelines[pipeline].IsNull();
            table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, isLit ? _litPipelines[pipeline] : _pipelines[pipeline]);

            if (isLit)
            {
                var tiles = batch.Terrain!.Light!.Value.Pool.Set;
                table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _litLayout, 2, 1, &tiles, 0, null);
            }

            table.vkCmdBindIndexBuffer.Invoke(commands, _indices, default, VkIndexType.UInt16);
            DrawPhase(commands, batch, b, late ? 1 : 0, viewConstants, work, visible);
            wire |= late && !prepass && batch.Wireframe && !_wire.IsNull();
        }

        if (!wire)
        {
            return;
        }

        for (var n = 0; n < Grounds; n++)
        {
            var b = GroundOf(n, view);
            var batch = _batches[b];
            if (batch.Count > 0 && batch.Wireframe)
            {
                table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, batch.Changing ? _stepWire : _wire);
                DrawPhase(commands, batch, b, 0, viewConstants, work, visible);
                DrawPhase(commands, batch, b, 1, viewConstants, work, visible);
            }
        }
    }

    // A View's batches of ground: every terrain's, then, after the liquids', those of the terrains' Nodes that hold both grounds of a step and
    // those of the Nodes on their parent's grid.
    private int Grounds => (_sparseKind - _stepKind + 2) * _terrains;

    private int GroundOf(int n, int view) => (view * _terrains) + (n % _terrains) + (n < _terrains ? 0 : (_stepKind + (n / _terrains) - 1) * _placed);

    // In Prepare, before SunShadows.Prepare: the cached cascades that ground on its way through a step moved in take turns.
    [HotPath]
    public void RedrawMovingShadows(SunShadows sun)
    {
        for (var t = 0; t < _terrains; t++)
        {
            var source = _casterSources[t];
            if (!source.Fading)
            {
                continue;
            }

            var toCamera = source.ToBody.Inverse();
            for (var i = source.First; i < source.First + source.Count; i++)
            {
                if (_casterMoved[i])
                {
                    sun.RedrawInTurn(toCamera.Apply(_casterBounds[i].Centre + source.Offset), _casterBounds[i].Radius);
                }
            }
        }
    }

    // In Prepare, after SunShadows.Prepare: the casting Nodes that came or went since last Frame, by Node, edges and
    // terrain, each made dirty in the cached cascades where it casts (SunShadows.InvalidateGround), so a split, merge or
    // edge change redraws only its own ground. A Node's morph is pinned there, so a Node that stays never changes.
    [HotPath]
    public void InvalidateShadows(SunShadows sun)
    {
        var count = _casterCount;
        if (_sortedKeys.Length < count)
        {
            GrowSorted(count);
        }

        if (_lastBodies.Length < _terrains)
        {
            Array.Resize(ref _lastBodies, _terrains * 2);
            Array.Resize(ref _movedBodies, _terrains * 2);
        }

        // Terrains come and go by index: a change in their count moves every one of them, as does a count past what a
        // key can name.
        // So does another grid: the casters morph and snap by it.
        var recount = _terrains != _lastTerrains || _terrains > MostTerrains || _step != _lastStep;
        _lastTerrains = _terrains;
        _lastStep = _step;
        for (var t = 0; t < _terrains; t++)
        {
            var source = _casterSources[t];
            var toCamera = source.ToBody.Inverse();
            var body = ViewPass.Mix(0, toCamera, source.Offset);
            _movedBodies[t] = recount || body != _lastBodies[t];
            _lastBodies[t] = body;
            for (var i = source.First; i < source.First + source.Count; i++)
            {
                var bounds = _casterBounds[i];
                _sortedKeys[i] = _casterKeys[i];
                _sortedSpheres[i] = (toCamera.Apply(bounds.Centre + source.Offset), bounds.Radius);
            }
        }

        Array.Sort(_sortedKeys, _sortedSpheres, 0, count);

        // Walk both sorted runs: a key in only one of them came or went. A body that moved in the cascades' frame moved
        // all its Nodes, so each of those is dirty where it was and where it is.
        var (a, b) = (0, 0);
        while (a < _lastCount || b < count)
        {
            if (b >= count || (a < _lastCount && _lastKeys[a] < _sortedKeys[b]))
            {
                sun.InvalidateGround(_lastSpheres[a].Centre, _lastSpheres[a].Radius, IsFading(_lastKeys[a]));
                a++;
            }
            else if (a >= _lastCount || _sortedKeys[b] < _lastKeys[a])
            {
                sun.InvalidateGround(_sortedSpheres[b].Centre, _sortedSpheres[b].Radius, IsFading(_sortedKeys[b]));
                b++;
            }
            else
            {
                // The same Node: dirty only if its body moved.
                if (_movedBodies[(int)((ulong)_sortedKeys[b] >> (64 - TerrainBits))])
                {
                    sun.Invalidate(_lastSpheres[a].Centre, _lastSpheres[a].Radius);
                    sun.Invalidate(_sortedSpheres[b].Centre, _sortedSpheres[b].Radius);
                }

                a++;
                b++;
            }
        }

        (_lastKeys, _sortedKeys) = (_sortedKeys, _lastKeys);
        (_lastSpheres, _sortedSpheres) = (_sortedSpheres, _lastSpheres);
        _lastCount = count;

        // Whether a caster's terrain is on its way through a step: next Frame its Nodes will have moved again.
        bool IsFading(long key)
        {
            var terrain = (int)((ulong)key >> (64 - TerrainBits));
            return terrain < _terrains && _casterSources[terrain].Fading;
        }
    }

    // In PrepareShadows: how much of each terrain's step was still to come in what each cascade now holds, which its ground
    // looks its shadow up by.
    [HotPath]
    private void KeepShadowSteps(SunShadows sun, ReadOnlySpan<int> drawn)
    {
        for (var t = 0; t < _terrains; t++)
        {
            // A terrain that isn't drawn has none.
            if (_casterSources[t].Terrain is not { } terrain)
            {
                continue;
            }

            var toCome = (float)_casterSources[t].ToCome;
            ref var kept = ref terrain.ShadowsToCome;
            if (!_casterSources[t].Fading)
            {
                kept = new float4(toCome);
            }
            else
            {
                foreach (var c in drawn)
                {
                    if (!sun.Cached(c) || sun.Update(c).Full)
                    {
                        kept[c] = toCome;
                    }
                }
            }

            for (var batch = t; batch < _placed; batch += _terrains)
            {
                _looks[batch] = _looks[batch] with { ShadowsToCome = kept };
            }
        }
    }

    // In Prepare, once the cascades drawn this Frame are known: each one's casters, from every terrain's Nodes the first
    // View selected, in view or not. Cascade 0, unless cached, takes those in its box stretched SunShadows.Toward metres to the sun, as
    // the first View morphs them; a cached cascade those over its box when it redraws whole, or over its dirty rects,
    // with their morph pinned. drawn names the cascades, as SunShadows.Drawn.
    [HotPath]
    public void PrepareShadows(SunShadows sun, ReadOnlySpan<int> drawn)
    {
        _shadowCount = 0;
        ResetShadowCounts();
        KeepShadowSteps(sun, drawn);
        if (_casterCount == 0 || drawn.Length == 0)
        {
            _shadowRuns.AsSpan(0, Math.Min(_shadowRuns.Length, drawn.Length * _terrains)).Clear();
            return;
        }

        if (_shadowRecords.Length < drawn.Length * _casterCount)
        {
            GrowShadowRecords(drawn.Length * _casterCount);
        }

        var size = sun.Settings.Size;
        Span<float4> rects = stackalloc float4[SunShadows.MaxRects];
        for (var k = 0; k < drawn.Length; k++)
        {
            var c = drawn[k];
            ref readonly var cascade = ref sun[c];
            var extent = cascade.Extent(size);
            var cached = sun.Cached(c);
            var whole = !cached || sun.Update(c).Full;
            var dirty = cached && !whole ? sun.Rects(c) : default;
            for (var r = 0; r < dirty.Length; r++)
            {
                rects[r] = sun.MetreRect(c, dirty[r]);
            }

            var records = cached ? _casterPinned : _casterRecords;

            // A Node whose sparse grid stands out over the ground by more than the receivers' offset hides would shade it at every second point, as at the
            // foot of a wall. It casts by all of its rows and columns, unless the Views draw no more of them either.
            var hidden = _step == 1 ? SunShadows.NormalOffsetTexels * cascade.Texel : double.PositiveInfinity;
            for (var t = 0; t < _terrains; t++)
            {
                var (first, sparse) = (_shadowCount, 0);
                var source = _casterSources[t];
                if (source.Count > 0)
                {
                    // The cascade in the body's axes, from its centre.
                    var centre = source.ToBody.Apply(cascade.Centre) - source.Offset;
                    var x = source.ToBody.ApplyDirection(cascade.AxisX);
                    var y = source.ToBody.ApplyDirection(cascade.AxisY);
                    var z = source.ToBody.ApplyDirection(cascade.AxisZ);
                    for (var i = source.First; i < source.First + source.Count; i++)
                    {
                        var bounds = _casterBounds[i];
                        var d = bounds.Centre - centre;
                        var r = bounds.Radius;
                        var along = Dot(d, z);
                        var (across, up) = (Dot(d, x), Dot(d, y));
                        if (along < -extent - cascade.Slack - r || along > extent + SunShadows.Toward + r || Math.Abs(across) > extent + r || Math.Abs(up) > extent + r)
                        {
                            continue;
                        }

                        var over = whole;
                        for (var q = 0; q < dirty.Length && !over; q++)
                        {
                            var rect = rects[q];
                            over = across + r > rect.X && across - r < rect.Z && up + r > rect.Y && up - r < rect.W;
                        }

                        if (over)
                        {
                            // The sparse ones come first: each takes the place of the first of the others, which goes to the end.
                            ref var last = ref _shadowRecords[_shadowCount++];
                            if (_casterStandsOut[i] > hidden)
                            {
                                last = records[i];
                            }
                            else
                            {
                                last = _shadowRecords[first + sparse];
                                _shadowRecords[first + sparse++] = records[i];
                            }
                        }
                    }
                }

                _shadowRuns[(k * _terrains) + t] = new int3(first, sparse, _shadowCount - first - sparse);
            }
        }

        static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
    }

    // Inside a shadow cascade's rendering scope: every terrain's Nodes PrepareShadows kept for the k-th cascade drawn
    // this Frame, as depth only. viewConstants is the cascade's, whose origin moves the first View's camera-relative
    // Nodes to its centre. Upload wrote the records this Frame, in the cull pass.
    [HotPath]
    public void DrawShadow(VkCommandBuffer commands, int slot, ulong viewConstants, int k)
    {
        if (_shadowCount == 0)
        {
            return;
        }

        ref var table = ref _device.PInvoke;
        bool? bound = null;
        table.vkCmdBindIndexBuffer.Invoke(commands, _indices, default, VkIndexType.UInt16);
        var records = _rings[slot].Address + (ulong)new RingLayout(_recordCount, _batchCount).Shadows;
        for (var t = 0; t < _terrains; t++)
        {
            var run = _shadowRuns[(k * _terrains) + t];
            if (run.Y + run.Z == 0)
            {
                continue;
            }

            if (_casterSources[t].Changing != bound)
            {
                bound = _casterSources[t].Changing;
                table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, bound.Value ? _stepCaster : _caster);
            }

            // The first View's batch: its axes and eye place the Nodes, as that View sees them.
            var constants = _batches[t].Constants;
            constants.Nodes = records + (ulong)(run.X * sizeof(NodeRecord));
            constants.View = viewConstants;
            _gpu.CheckAddresses(constants);
            table.vkCmdPushConstants.Invoke(commands, _layout, Stages, 0, sizeof(DrawConstants), &constants);
            if (run.Y > 0)
            {
                table.vkCmdDrawIndexed.Invoke(commands, CasterIndexCount, run.Y, IndexCount, 0, 0);
                ShadowDraws++;
            }

            if (run.Z > 0)
            {
                constants.Nodes += (ulong)(run.Y * sizeof(NodeRecord));
                _gpu.CheckAddresses(constants);
                table.vkCmdPushConstants.Invoke(commands, _layout, Stages, 0, sizeof(DrawConstants), &constants);
                table.vkCmdDrawIndexed.Invoke(commands, IndexCount, run.Z, 0, 0, 0);
                ShadowDraws++;
            }

            ShadowTrianglesDrawn += ((run.Y * (long)CasterIndexCount) + (run.Z * (long)IndexCount)) / 3;
        }
    }

    // The cascades' triangles and draws recorded since ResetShadowCounts: direct draws, counted as they are recorded.
    internal long ShadowTrianglesDrawn { get; private set; }

    internal int ShadowDraws { get; private set; }

    internal void ResetShadowCounts()
    {
        ShadowTrianglesDrawn = 0;
        ShadowDraws = 0;
    }

    // One batch's draw in one phase: its run of the phase's visible records, as many as the cull counted. The count
    // is the command's own instance count, at most one draw: an empty phase draws nothing. A plain
    // vkCmdDrawIndexedIndirect right after the instances' vkCmdDrawIndexedIndirectCount drew nothing on Mesa 26.2.4's
    // lavapipe, though its command and records read back right; the counted form draws there and everywhere.
    [HotPath]
    private void DrawPhase(VkCommandBuffer commands, in Batch batch, int b, int phase, ulong viewConstants, in Work work, long visible)
    {
        ref var table = ref _device.PInvoke;
        var constants = batch.Constants;
        constants.Nodes = work.Address + (ulong)(visible + (((phase * (long)_recordCount) + batch.First) * sizeof(NodeRecord)));
        constants.View = viewConstants;
        _gpu.CheckAddresses(constants);
        table.vkCmdPushConstants.Invoke(commands, _layout, Stages, 0, sizeof(DrawConstants), &constants);
        var at = ((2 * b) + phase) * CommandBytes;
        table.vkCmdDrawIndexedIndirectCount.Invoke(
            commands, work.Buffer, (Brutal.ByteSize64)at, work.Buffer, (Brutal.ByteSize64)(at + sizeof(uint)), 1, CommandBytes);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DisposeCull();
        foreach (var ring in _rings)
        {
            Destroy(ring);
        }

        _gpu.Allocator.DestroyBuffer(_indices, _indexMemory);
        ref var table = ref _device.PInvoke;
        StopSteps();
        DestroyDrawPipelines();
        table.vkDestroyPipeline.Invoke(_device.Handle, _caster, null);
        if (_hasSteps)
        {
            table.vkDestroyPipeline.Invoke(_device.Handle, _stepCaster, null);
        }

        table.vkDestroyPipelineLayout.Invoke(_device.Handle, _layout, null);
        DisposeClearWater();
        table.vkDestroyPipelineLayout.Invoke(_device.Handle, _litLayout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(_device.Handle, _lightSetLayout, null);
        table.vkDestroyDescriptorSetLayout.Invoke(_device.Handle, _shadowSetLayout, null);
    }

    // One View's selection of one terrain, as records in double relative to its camera, each with its culling sphere
    // in the View's axes and its visibility bit, from firstBit plus its Tile Pool slot.
    [HotPath]
    private Batch Prepare(TerrainInstance terrain, View view, int2 target, bool textured, ClassGrounds? classes, uint4 layers, float4 sward, int batch, uint firstBit, bool follows, in CameraView last)
    {
        var (_, size) = view.Area.Pixels(target);
        var aspect = size.X / (double)size.Y;
        var camera = new CameraView(view.Camera, aspect);
        var centre = terrain.Centre;
        var toCamera = _content.ToCamera(centre.Frame, camera.Frame);
        var toBody = toCamera.Inverse();
        var tanHalfHeight = Math.Tan(view.Camera.VerticalFieldOfView * 0.5);
        var eye = new TerrainEye(
            toBody.Apply(camera.Origin) - centre.Offset,
            toBody.ApplyDirection(camera.AxisX),
            toBody.ApplyDirection(camera.AxisY),
            toBody.ApplyDirection(camera.AxisZ),
            tanHalfHeight * aspect,
            tanHalfHeight,
            size.Y);

        var streamer = terrain.Streamer;
        // The corners of a near plane lie less than twice as far from the eye as its middle, in all but the widest views.
        var clear = view.ShadingPreset == ShadingPreset.Photoreal ? ClearWaterRules.Of(_clearWater) with { Cut = 2 * view.Camera.Near } : default;
        var drawn = streamer.Select(eye, clear);
        _seesInto[batch / _terrains] |= streamer.SeesIntoAny;
        if (_records.Length < _recordCount + drawn.Length)
        {
            GrowRecords(_recordCount + drawn.Length);
        }

        if (_culls.Length < _records.Length)
        {
            _culls = GrowCulls(_culls, _records.Length, _recordCount);
        }

        // Only the turn into the camera frame's axes: points become camera-relative against the eye in body axes.
        var axes = camera.Relative(toCamera, centre.Offset, doubleQuat.Identity, 1);
        var motion = MotionOf(terrain, batch / _terrains, axes, eye.Position, follows, last);
        _motion[batch] = motion;
        var moved = new double3(motion.Row0.W, motion.Row1.W, motion.Row2.W).Length();

        var surface = terrain.Surface;
        var first = _recordCount;
        AddGround(drawn, GroundDraw.Whole, batch, first);
        var ground = _recordCount - first;
        var firstSparse = _recordCount;
        AddGround(drawn, GroundDraw.Sparse, batch + (_sparseKind * _placed), firstSparse);
        var sparse = _recordCount - firstSparse;
        var firstStep = _recordCount;
        if (IsInSteps(terrain))
        {
            AddGround(drawn, GroundDraw.Changing, batch + (_stepKind * _placed), firstStep);
        }

        var changing = _recordCount - firstStep;

        void AddGround(ReadOnlySpan<TerrainNode> nodes, GroundDraw draw, int command, int run)
        {
            foreach (var node in nodes)
            {
                if (!node.Ground || DrawOf(node, eye.Position, moved, surface, _step) != draw)
                {
                    continue;
                }

                _culls[_recordCount] = new NodeCull
                {
                    Sphere = eye.Cull(node.Bounds),
                    Command = (uint)(2 * command),
                    Bit = firstBit + (uint)node.Slot,
                    Run = (uint)run,
                };
                ref var record = ref _records[_recordCount++];
                record = RecordOf(node, terrain, classes, layers, sward, batch % _terrains, _step);
                if (terrain.Light is { } light)
                {
                    var lit = light.Tiles.Of(node, node.Bounds.DistanceTo(eye.Position));
                    record.Change = record.Change with { Y = record.Change.Y | LightEdges(lit), W = LightCode(lit) };
                }
            }
        }

        // The first View's batches come first: its whole selection casts the sun's shadows, culled per cascade later.
        if (batch < _terrains)
        {
            var selected = streamer.Selected;
            if (_casterRecords.Length < _casterCount + selected.Length)
            {
                GrowCasters(_casterCount + selected.Length);
            }

            _casterSources[batch] = new CasterSource(_casterCount, selected.Length, toBody, centre.Offset, IsInSteps(terrain), streamer.IsFading, streamer.ToCome, terrain);
            foreach (var node in selected)
            {
                var id = node.Node;
                _casterBounds[_casterCount] = node.Bounds;
                _casterMoved[_casterCount] = node.Moved;
                _casterStandsOut[_casterCount] = node.StandsOut;
                var record = RecordOf(node, terrain, classes, layers, sward, batch % _terrains, _step);
                _casterRecords[_casterCount] = record;
                _casterPinned[_casterCount] = record with
                {
                    Morph = record.Morph with { X = float.MaxValue * 0.5f, Y = float.MaxValue },
                    Info = record.Info with { Z = TerrainMorph.Pinned(record.Info.Z) },
                };
                var nodeKey = ((((long)id.Face << 58) ^ ((long)id.Level << 52) ^ ((long)id.X << 26) ^ id.Y) * 1_000_003) ^ ((long)node.Selection.CoarserCorners << 12) ^ ((long)node.Selection.CoarserEdges << 8) ^ (long)node.Selection.FinerEdges ^ ((long)node.Changes << 16);
                var mixed = ((ulong)nodeKey * 0x9E3779B97F4A7C15UL) >> TerrainBits;
                _casterKeys[_casterCount++] = (long)(mixed | ((ulong)(batch % MostTerrains) << (64 - TerrainBits)));
            }
        }

        var offset = TerrainPosition.Eye(eye.Position, terrain.Pool.Unit);
        var repeatsPerMetre = 1 / (terrain.Material?.TileSize ?? 4);
        var hexTiled = textured && _hexTiling && _hasHexTiles && terrain.Material!.HexTiled;
        var origin = TextureOrigin(eye.Position, repeatsPerMetre, hexTiled ? HexRepeats : MacroRepeats);
        _looks[batch] = textured ? TerrainLook.Of(terrain.Material?.FarField, eye.Position) with
        {
            // Without its patterns, or until they are there, each class is its plain self.
            Textures = new float4(_step > 1 ? 1 : 0, classes?.PatternRow ?? 0, 0, 0),
            Patterns = classes is { HasPatterns: true } ? TerrainLook.PatternsOf(eye.Position, classes.Grounds.Patterns.Metres) : default,
            ClassColours = classes?.FromFar ?? default,
            ClassLooks = classes?.Looks ?? default,
        } : default;
        var prepared = new Batch(
            new DrawConstants
            {
                Model0 = new float4(axes.Row0, (float)surface.Radius),
                Model1 = new float4(axes.Row1, offset.LowScale),
                Model2 = new float4(axes.Row2, origin.X),
                EyeHigh = new float4(offset.High, origin.Y),
                EyeLow = new float4(offset.Low, origin.Z),
                EyeRest = new float4(offset.Rest, (float)repeatsPerMetre),
                Pool = terrain.Pool.Address,
                PoolLow = terrain.Pool.LowAddress,
            },
            first,
            ground,
            terrain.Wireframe,
            textured,
            textured && terrain.Material?.FarField is not null,
            hexTiled,
            camera.Projection,
            size,
            HiZ.Levels(size),
            terrain,
            Changing: false)
        {
            Classes = classes is not null,
        };
        _batches[batch + (_sparseKind * _placed)] = prepared with { First = firstSparse, Count = sparse };
        if (IsInSteps(terrain))
        {
            _batches[batch + (_stepKind * _placed)] = prepared with { First = firstStep, Count = changing, Changing = true };
        }

        if (terrain.Pool.DepthAddress != 0 && terrain.LiquidVisible)
        {
            PrepareWater(terrain, prepared, drawn, eye, layers, sward, batch, firstBit + (uint)(((terrain.Options.PoolSlots + 31) / 32) * 32));
        }

        return prepared;
    }

    // Every terrain's last Frame in every View, View by View, which the Views' constants name (terrain.slang's
    // TerrainMotion); a terrain not drawn in a View has none.
    internal ReadOnlySpan<TerrainMotion> Motion => _motion.AsSpan(0, _placed);

    // Every terrain's far field in every View, in Motion's order (terrain.slang's TerrainLook).
    internal ReadOnlySpan<TerrainLook> Looks => _looks.AsSpan(0, _placed);

    // The terrains Prepare drew for, which every View has a TerrainMotion each of.
    internal int TerrainCount => _terrains;

    // A terrain's last Frame in View v: its turn into the camera frame's axes then, and the eye's move since, in body
    // axes. In a View with no last Frame, this Frame's turn and no move; new to a View that has one, as the last camera
    // saw it, standing still. This Frame's then become the last.
    [HotPath]
    private TerrainMotion MotionOf(TerrainInstance terrain, int v, in CameraRelative axes, double3 eye, bool follows, in CameraView camera)
    {
        ref var seen = ref terrain.Seen;
        if (seen.Length <= v)
        {
            // Made for four Views; grows only past them.
            Array.Resize(ref seen, Math.Max(v + 1, _content.Views.Count));
        }

        ref var last = ref seen[v];
        var now = new SeenEye(_frame, eye, axes.Row0, axes.Row1, axes.Row2);
        var before = now;
        if (follows && last.Frame == _frame - 1)
        {
            before = last;
        }
        else if (follows)
        {
            var centre = terrain.Centre;
            var toCamera = _content.ToCamera(centre.Frame, camera.Frame);
            var lastAxes = camera.Relative(toCamera, centre.Offset, doubleQuat.Identity, 1);
            before = new SeenEye(_frame - 1, toCamera.Inverse().Apply(camera.Origin) - centre.Offset, lastAxes.Row0, lastAxes.Row1, lastAxes.Row2);
        }

        last = now;
        var shift = eye - before.Eye;
        return new TerrainMotion(new float4(before.Row0, (float)shift.X), new float4(before.Row1, (float)shift.Y), new float4(before.Row2, (float)shift.Z));
    }

    // A Node whose points lie farther apart than this many metres is drawn whole: their heights give the ground its colours, and with twice that
    // between them the snow's edge gets softer, which shows from orbit. By the Node, so no height of the eye switches all at once.
    private const double MostApart = 200;

    // Which of a terrain's batches a Node's ground is drawn in, each Node in exactly one: the one place that says so. moved: how far the eye has
    // since the last Frame. A Node is drawn sparse only if it was on its parent's grid then too, or the motion of its points would be wrong. Only on
    // the half grid (step 2): where a slope turns within a few points, as in a narrow gully, those left out show, and a full grid is for GPUs with the time. Nor on a
    // Surface that fits its ground to the grid (ISurface.FitsGrid): it has such slopes, and shows as much of them as each level can.
    [HotPath]
    private static GroundDraw DrawOf(in TerrainNode node, double3 eye, double moved, ISurface surface, int step) =>
        node.NeedsStep ? GroundDraw.Changing
        : step > 1 && !surface.FitsGrid && step * DetailView.Spacing(surface.Radius, node.Node.Level) <= MostApart && TerrainMorph.IsAllTheWay(node.Selection, node.Bounds.DistanceTo(eye) - moved) ? GroundDraw.Sparse
        : GroundDraw.Whole;

    // Whole: at the Views' step. Sparse: at twice that, as the Node is on its parent's grid, which is what remains; it has the same record, so the
    // vertices left are the same bits. Changing: by the pipelines with HasStep.
    private enum GroundDraw
    {
        Whole,
        Sparse,
        Changing,
    }

    // A Node's record: its morph range and rules as the View's selection gave them, its slot and its parent's, its terrain's index among the
    // Views' (its TerrainMotion), the grid's step, what it holds of a step of its terrain, its terrain's layers' material rows, and its one colour
    // (TerrainMaterial.Overall).
    // With classes the last two are the four of them that cover most of it, and their colours (ClassGrounds.Of).
    private static NodeRecord RecordOf(in TerrainNode node, TerrainInstance terrain, ClassGrounds? classes, uint4 layers, float4 sward, int index, int step)
    {
        var coarser = node.Coarser;
        (layers, sward) = classes?.Of(node.Node, node.Classes, coarser?.Classes ?? NodeClasses.None, terrain.Surface.Radius) ?? (layers, sward);
        var selected = node.Selection;
        var range = TerrainMorph.Range(selected.MorphStart, selected.MorphEnd);
        var changes = (node.IsStep ? 1u : 0) | (coarser is { IsStep: true } ? 2u : 0);
        var (edges, corners) = TerrainMorph.Ends(selected);
        return new NodeRecord
        {
            // The Skirt hangs one vertex spacing down, whatever the level's error.
            Morph = new float4(range.X, range.Y, (float)DetailView.Spacing(terrain.Surface.Radius, node.Node.Level), index),
            Info = new uint4(
                (uint)node.Slot,
                TerrainMorph.TileCode(node.Node, coarser?.Slot ?? node.Slot, coarser is not null, coarser?.HasDepths ?? true),
                TerrainMorph.Rules(selected) | ((uint)step << StepShift),
                changes == 0 ? 0 : (terrain.Pool.ChangesAfter << 2) | changes),
            Layers = layers,
            Sward = sward,
            Change = new uint4(changes == 0 ? 0 : Share(terrain.Streamer.ToCome) | (Share(terrain.Streamer.ToComeBefore) << 16), edges, corners, 0),
        };
    }

    // As terrain.slang's litTerrainVertex reads it: the slot, 0 without a tile, how much of it shows and how much of the parent's, and how much of the parent's
    // is gone at the one edge along x that the Node shares with it and at the one along y.
    private static uint LightCode(in NodeLight light)
    {
        var lost = light.CoarserLost;
        return (uint)Math.Max(light.Slot, 0) | ((uint)Math.Round(light.Own * 63) << 11) | ((uint)Math.Round(light.Coarser * 31) << 17) | (Edge(lost.X, lost.Y) << 22) | (Edge(lost.Z, lost.W) << 27);

        static uint Edge(float min, float max) => (max > 0 ? 1u : 0) | (Lost(Math.Max(min, max)) << 1);
    }

    // And how much of the tile itself is gone at each edge, above the edges' codes.
    private static uint LightEdges(in NodeLight light) =>
        (Lost(light.OwnLost.X) << 16) | (Lost(light.OwnLost.Y) << 20) | (Lost(light.OwnLost.Z) << 24) | (Lost(light.OwnLost.W) << 28);

    private static uint Lost(float share) => (uint)MathF.Round(share * 15);

    // Above the rules.
    private const int StepShift = 24;

    // A share of 0 to 1 in half a word, as terrain-nodes.slang's toCome reads it.
    private static uint Share(double share) => (uint)Math.Round(share * 65535);

    // How many repeats the shader's second, larger sample of a ground colour spans (terrain.slang's MacroRepeats).
    public const int MacroRepeats = 7;

    // After how many the hexagons of a ground read through them come back (tiling.slang's HexPeriod): a whole multiple of MacroRepeats,
    // and an eighth of it is a period of the broad tint's (terrain.slang's MacroHexRepeats).
    public const int HexRepeats = 448;

    // The ground textures' origin for an eye at a body-fixed position: the eye in texture repeats along the body's axes,
    // less whole multiples of the period, in double: MacroRepeats, or HexRepeats where it is read through hexagons.
    // terrain.slang adds a point's eye-relative position in repeats, so the coordinates depend only on the point and the
    // eye: every Node drawing a vertex, on either side of a cube-face edge, gives it the same ones, and both of the
    // shader's samples are continuous as the eye moves.
    public static float3 TextureOrigin(double3 eye, double repeatsPerMetre, int period = MacroRepeats)
    {
        return new float3((float)Remainder(eye.X * repeatsPerMetre), (float)Remainder(eye.Y * repeatsPerMetre), (float)Remainder(eye.Z * repeatsPerMetre));

        double Remainder(double value) => value - (Math.Floor(value / period) * period);
    }

    // A point's texture coordinates as terrain.slang works them out: the origin plus the point's position from the eye,
    // in body axes, in repeats, in float.
    public static float3 TextureCoordinates(float3 origin, float3 relative, float repeatsPerMetre) => origin + (relative * repeatsPerMetre);

    // Whether some of its Nodes may need the pipelines with HasStep: while its ground changes, and where edges may be mixed.
    private static bool IsInSteps(TerrainInstance terrain) => terrain.IsChanging || terrain.Streamer.MayBeRough;

    private static bool AnyInSteps(List<TerrainInstance> terrains)
    {
        foreach (var terrain in terrains)
        {
            if (IsInSteps(terrain))
            {
                return true;
            }
        }

        return false;
    }

    // A terrain's layers this Frame: each layer's Material up to date in the material table and its textures wanted at
    // full detail, and whether every texture of every layer has at least its tail on the GPU, so a half-loaded material
    // never shows. rows: the material rows by Shore, Flat, Slope (Flat's without one), Steep; with classes the sea floor's, for the water, and
    // the others in ClassGrounds.Rows.
    [HotPath]
    private bool Layers(TerrainInstance terrain, long frame, out uint4 rows)
    {
        rows = default;
        if (terrain.Layers is not { } layers)
        {
            return false;
        }

        var ready = true;
        if (terrain.ClassGrounds is { } classes)
        {
            for (var i = 0; i < classes.Rows.Length; i++)
            {
                ready &= Use(classes.Materials[i], out classes.Rows[i]);
            }

            if (classes.Patterns is { } patterns)
            {
                classes.HasPatterns = Use(patterns, out var at);
                classes.PatternRow = at;
            }

            rows = new uint4(classes.SeaRow);
            return ready;
        }

        Span<uint> row = stackalloc uint[TerrainMaterial.Layers];
        for (var i = 0; i < TerrainMaterial.Layers; i++)
        {
            ready &= Use(layers[i], out row[i]);
        }

        rows = new uint4(row[0], row[1], row[2], row[3]);
        return ready;

        bool Use(Material material, out uint at)
        {
            at = (uint)_materialTable.Use(material, frame, height: true);
            return Resident(material.BaseColorTexture) && Resident(material.NormalTexture) && Resident(material.MetallicRoughnessTexture)
                && Resident(material.OcclusionTexture) && Resident(material.HeightTexture);
        }

        static bool Resident(MaterialTexture slot) => !slot.Exists || slot.Current is { IsResident: true };
    }

    private void GrowBatches(int batches)
    {
        _batches = new Batch[batches * 2];
        _motion = new TerrainMotion[batches * 2];
        _looks = new TerrainLook[batches * 2];
        _waters = new TerrainWater[batches * 2];
    }

    private void GrowSources(int terrains)
    {
        _casterSources = new CasterSource[terrains * 2];
        _shadowRuns = new int3[terrains * 2 * ShadowSettings.MaxCascades];
    }

    private void GrowCasters(int casters)
    {
        Array.Resize(ref _casterRecords, casters * 2);
        Array.Resize(ref _casterPinned, casters * 2);
        Array.Resize(ref _casterKeys, casters * 2);
        Array.Resize(ref _casterBounds, casters * 2);
        Array.Resize(ref _casterMoved, casters * 2);
        Array.Resize(ref _casterStandsOut, casters * 2);
    }

    private void GrowSorted(int casters)
    {
        _sortedKeys = new long[casters * 2];
        _sortedSpheres = new (double3, double)[casters * 2];
    }

    private void GrowShadowRecords(int records) => _shadowRecords = new NodeRecord[records * 2];

    private void GrowRecords(int records)
    {
        var grown = new NodeRecord[records * 2];
        _records.AsSpan(0, _recordCount).CopyTo(grown);
        _records = grown;
    }

    private Ring CreateRing(long bytes)
    {
        var info = new VkBufferCreateInfo
        {
            Size = (Brutal.ByteSize64)bytes,
            Usage = VkBufferUsageFlags.StorageBufferBit | VkBufferUsageFlags.ShaderDeviceAddressBit | VkBufferUsageFlags.TransferSrcBit,
            SharingMode = VkSharingMode.Exclusive,
        };
        var allocation = new VmaAllocationCreateInfo
        {
            Usage = VmaMemoryUsage.Auto,
            Flags = VmaAllocationCreateFlags.HostAccessSequentialWriteBit | VmaAllocationCreateFlags.MappedBit,
        };
        GpuDevice.Check(_gpu.Allocator.CreateBuffer(info, allocation, out var buffer, out var memory, out var allocated), "vmaCreateBuffer");
        var address = _device.GetBufferDeviceAddress(new VkBufferDeviceAddressInfo { Buffer = buffer });
        return new Ring(buffer, memory, (byte*)allocated.PMappedData, System.Runtime.CompilerServices.Unsafe.BitCast<VkDeviceAddress, ulong>(address), bytes);
    }

    private void Destroy(in Ring ring)
    {
        if (!ring.Buffer.IsNull())
        {
            _gpu.Allocator.DestroyBuffer(ring.Buffer, ring.Memory);
        }
    }

    // The Views pass's samples per pixel changed (RenderingSettings.Msaa): the draw pipelines again for them. The caller
    // waited for the device to go idle.
    public void UseSamples(VkPipelineCache cache, VkSampleCountFlags samples)
    {
        if (samples == _samples)
        {
            return;
        }

        StopSteps();
        StopLit();
        _samples = samples;
        RecreateDrawPipelines(cache);
    }

    private void RecreateDrawPipelines(VkPipelineCache cache)
    {
        DestroyDrawPipelines();
        _wire = CreateDrawPipelines(cache, _pipelines);
        if (_hasSteps)
        {
            _stepWire = CreateDrawPipelines(cache, _pipelines.AsSpan(_pipelines.Length / 2), step: true);
        }

        if (_hasHexTiles)
        {
            CreateAllHexPipelines(cache);
        }

        if (_hasClasses)
        {
            CreateAllClassPipelines(cache);
        }

        if (HasWater)
        {
            CreateAllWaterPipelines(cache);
        }

        _presetsToCome = 0;
    }

    // Each Frame, before Prepare: whether ground that asks for it is read through hexagons (RenderingSettings.HexTiling). Makes
    // the pipelines for it at the first such ground, unless PrepareSteps did: they are the largest, and most terrains never ask.
    [HotPath]
    public void UseHexTiling(VkPipelineCache cache, bool hexTiling)
    {
        _hexTiling = hexTiling;
        if (!hexTiling || _hasHexTiles || !AnyHexTiled(_content.Terrains))
        {
            return;
        }

        StopSteps();
        CreateAllHexPipelines(cache);
        _hasHexTiles = true;
    }

    private static bool AnyHexTiled(List<TerrainInstance> terrains)
    {
        foreach (var terrain in terrains)
        {
            if (terrain.Material is { HexTiled: true })
            {
                return true;
            }
        }

        return false;
    }

    private void CreateAllHexPipelines(VkPipelineCache cache)
    {
        CreateHexPipelines(cache, _pipelines);
        if (_hasSteps)
        {
            CreateHexPipelines(cache, _pipelines.AsSpan(_pipelines.Length / 2), step: true);
        }
    }

    // As CreateDrawPipelines, for those it leaves out.
    private void CreateHexPipelines(VkPipelineCache cache, Span<VkPipeline> into, bool step = false, StepWork? work = null)
    {
        for (var preset = 0; preset < ShadingPreset.All.Length; preset++)
        {
            for (var k = FirstHexPipeline; k < FirstClassPipeline; k++)
            {
                if (work is { IsStopped: true })
                {
                    return;
                }

                if (work is not null && work.Skips(preset))
                {
                    continue;
                }

                into[(preset * PresetPipelines) + k] = CreatePipeline(
                    cache, _modules[preset], preset, "terrainVertex\0"u8, "texturedFragment\0"u8, TerrainPipeline.Shading, farField: k > FirstHexPipeline, step: step, hexTiled: true);
            }
        }
    }

    // Each Frame, before Prepare: makes the pipelines for ground by Surface Class at the first such ground, unless PrepareSteps did.
    [HotPath]
    public void UseClasses(VkPipelineCache cache)
    {
        AdvanceSteps(cache);
        if (_hasClasses || !AnyWithClasses(_content.Terrains))
        {
            return;
        }

        StopSteps();
        CreateAllClassPipelines(cache);
        _hasClasses = true;
    }

    // Those for hexagons, for classes, for steps and for Light Tiles, whatever the ground asks for.
    internal void MakeAllPipelines(VkPipelineCache cache)
    {
        StopSteps();
        if (!_hasHexTiles)
        {
            CreateAllHexPipelines(cache);
            _hasHexTiles = true;
        }

        if (!_hasClasses)
        {
            CreateAllClassPipelines(cache);
            _hasClasses = true;
        }

        AddSteps(cache);
        MakeAllLitPipelines(cache);
    }

    private static bool AnyWithClasses(List<TerrainInstance> terrains)
    {
        foreach (var terrain in terrains)
        {
            if (terrain.ClassGrounds is not null)
            {
                return true;
            }
        }

        return false;
    }

    private void CreateAllClassPipelines(VkPipelineCache cache)
    {
        CreateClassPipelines(cache, _pipelines);
        if (_hasSteps)
        {
            CreateClassPipelines(cache, _pipelines.AsSpan(_pipelines.Length / 2), step: true);
        }
    }

    // As CreateHexPipelines.
    private void CreateClassPipelines(VkPipelineCache cache, Span<VkPipeline> into, bool step = false, StepWork? work = null)
    {
        for (var preset = 0; preset < ShadingPreset.All.Length; preset++)
        {
            for (var k = FirstClassPipeline; k < PresetPipelines; k++)
            {
                if (work is { IsStopped: true })
                {
                    return;
                }

                if (work is not null && work.Skips(preset))
                {
                    continue;
                }

                var kind = k - FirstClassPipeline;
                into[(preset * PresetPipelines) + k] = kind == 4
                    ? CreatePipeline(cache, _modules[preset], preset, "prepassVertex\0"u8, "texturedPrepass\0"u8, TerrainPipeline.Prepass, step: step, classes: true)
                    : CreatePipeline(
                        cache, _modules[preset], preset, "terrainVertex\0"u8, "texturedFragment\0"u8, TerrainPipeline.Shading, farField: kind % 2 == 1, step: step, hexTiled: kind >= 2, classes: true);
            }
        }
    }

    private static int PipelineOf(ShadingPreset preset, in Batch batch, bool prepass)
    {
        var first = (preset.Index + (batch.Changing ? ShadingPreset.All.Length : 0)) * PresetPipelines;
        if (batch.Classes)
        {
            return first + FirstClassPipeline + (prepass ? 4 : (batch.HexTiled ? 2 : 0) + (batch.FarField ? 1 : 0));
        }

        if (prepass)
        {
            return first + (batch.Textured ? 3 : 2);
        }

        return first + (batch.HexTiled ? FirstHexPipeline + (batch.FarField ? 1 : 0) : batch.FarField ? 4 : batch.Textured ? 1 : 0);
    }

    // Fills one half of _pipelines, but for those through hexagons, and returns the wireframe's, null where the GPU has no
    // lines. Stops early once work is stopped.
    private VkPipeline CreateDrawPipelines(VkPipelineCache cache, Span<VkPipeline> into, bool step = false, StepWork? work = null)
    {
        for (var i = 0; i < ShadingPreset.All.Length * PresetPipelines; i++)
        {
            if (work is { IsStopped: true })
            {
                return default;
            }

            // The places of the others stay as they are: another thread may be filling them.
            var preset = i / PresetPipelines;
            if (i % PresetPipelines >= FirstHexPipeline || (work is not null && work.Skips(preset)))
            {
                continue;
            }

            into[i] = (i % PresetPipelines) switch
            {
                0 => CreatePipeline(cache, _modules[preset], preset, "standInVertex\0"u8, "terrainFragment\0"u8, TerrainPipeline.Shading, step: step),
                1 => CreatePipeline(cache, _modules[preset], preset, "terrainVertex\0"u8, "texturedFragment\0"u8, TerrainPipeline.Shading, step: step),
                2 => CreatePipeline(cache, _modules[preset], preset, "standInPrepassVertex\0"u8, "standInPrepass\0"u8, TerrainPipeline.Prepass, step: step),
                3 => CreatePipeline(cache, _modules[preset], preset, "prepassVertex\0"u8, "texturedPrepass\0"u8, TerrainPipeline.Prepass, step: step),
                _ => CreatePipeline(cache, _modules[preset], preset, "terrainVertex\0"u8, "texturedFragment\0"u8, TerrainPipeline.Shading, farField: true, step: step),
            };
        }

        return (_gpu.EnabledFeatures & DeviceFeatures.FillModeNonSolid) != 0 && work is not { MakesShared: false }
            ? CreatePipeline(cache, _modules[0], 0, "wireVertex\0"u8, "wireFragment\0"u8, TerrainPipeline.Wire, step: step)
            : default;
    }

    private void DestroyDrawPipelines()
    {
        ref var table = ref _device.PInvoke;
        if (!_wire.IsNull())
        {
            table.vkDestroyPipeline.Invoke(_device.Handle, _wire, null);
            _wire = default;
        }

        if (!_stepWire.IsNull())
        {
            table.vkDestroyPipeline.Invoke(_device.Handle, _stepWire, null);
            _stepWire = default;
        }

        for (var i = 0; i < _pipelines.Length; i++)
        {
            table.vkDestroyPipeline.Invoke(_device.Handle, _pipelines[i], null);
            _pipelines[i] = default;
        }

        DestroyLitPipelines();
        DestroyWaterPipelines();
    }

    // A pipeline into the Views' targets: the depth pre-pass's into the thin G-buffer, writing depth and setting the
    // ground bit; the shading draws' into the Scene Target, testing depth EQUAL and writing neither; or the wireframe's
    // lines over it.
    private VkPipeline CreatePipeline(VkPipelineCache cache, PipelineShader module, int preset, ReadOnlySpan<byte> vertexName, ReadOnlySpan<byte> fragmentName, TerrainPipeline kind, bool farField = false, bool step = false, bool hexTiled = false, bool classes = false, int rivers = NoRivers, bool isLit = false, ClearWater clear = ClearWater.Off)
    {
        var wire = kind == TerrainPipeline.Wire;
        var prepass = kind == TerrainPipeline.Prepass;
        var depthFormat = _depthFormat;
        fixed (byte* vertex = vertexName)
        fixed (byte* fragment = fragmentName)
        {
            // terrain.slang's Preset, HasFarField, HasHexTiles and HasClasses, terrain-nodes.slang's HasStep, and water.slang's HasThirds and HasRivers.
            // With CLEAR also its Reach, Flattest, Steepest and Bends.
            const int Most = 11;
            var count = clear == ClearWater.Off ? 7 : Most;
            var rules = ClearWaterRules.Of(clear);
            var values = stackalloc uint[Most];
            values[0] = (uint)preset;
            values[1] = farField ? 1u : 0u;
            values[2] = step ? 1u : 0u;
            values[3] = hexTiled ? 1u : 0u;
            values[4] = classes ? 1u : 0u;
            values[5] = rivers == Thirds ? 1u : 0u;
            values[6] = rivers == NoRivers ? 0u : 1u;
            values[7] = BitConverter.SingleToUInt32Bits((float)rules.Reach);
            values[8] = BitConverter.SingleToUInt32Bits(rules.Flattest);
            values[9] = BitConverter.SingleToUInt32Bits(rules.Steepest);
            values[10] = clear == ClearWater.Bent ? 1u : 0u;
            var entries = stackalloc VkSpecializationMapEntry[Most];
            for (var i = 0; i < count; i++)
            {
                entries[i] = new VkSpecializationMapEntry { ConstantID = i, Offset = (Brutal.ByteSize32)(i * sizeof(uint)), Size = (Brutal.ByteSize64)sizeof(uint) };
            }

            var specialization = new VkSpecializationInfo { MapEntryCount = count, MapEntries = entries, DataSize = (Brutal.ByteSize64)(count * sizeof(uint)), Data = values };
            var stages = stackalloc VkPipelineShaderStageCreateInfo[2];
            stages[0] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Name = vertex, SpecializationInfo = &specialization };
            stages[1] = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.FragmentBit, Name = fragment, SpecializationInfo = &specialization };
            var vertexInput = new VkPipelineVertexInputStateCreateInfo();
            var assembly = new VkPipelineInputAssemblyStateCreateInfo { Topology = VkPrimitiveTopology.TriangleList };
            var viewport = new VkPipelineViewportStateCreateInfo { ViewportCount = 1, ScissorCount = 1 };

            // Lines sit on the ground they outline: pulled towards the camera by the slope (reversed-Z: nearer is
            // greater) and tested GREATER_OR_EQUAL without writing.
            var raster = new VkPipelineRasterizationStateCreateInfo
            {
                PolygonMode = wire ? VkPolygonMode.Line : VkPolygonMode.Fill,
                CullMode = VkCullModeFlags.BackBit,
                FrontFace = VkFrontFace.CounterClockwise,
                DepthBiasEnable = wire,
                DepthBiasSlopeFactor = wire ? 1f : 0f,
                LineWidth = 1,
            };
            var multisample = new VkPipelineMultisampleStateCreateInfo { RasterizationSamples = _samples };
            // The pre-pass sets the ground bit where it wins, so the Anime lines skip it (ViewPass.GroundStencil).
            var stencil = (RenderTargets.AspectOf(depthFormat) & VkImageAspectFlags.StencilBit) != 0;
            var depthState = new VkPipelineDepthStencilStateCreateInfo
            {
                DepthTestEnable = true,
                DepthWriteEnable = prepass,
                DepthCompareOp = wire ? VkCompareOp.GreaterOrEqual : prepass ? VkCompareOp.Greater : VkCompareOp.Equal,
                StencilTestEnable = stencil && prepass,
                Front = ViewPass.StencilWrite(ground: true),
                Back = ViewPass.StencilWrite(ground: true),
            };
            var blendAttachments = stackalloc VkPipelineColorBlendAttachmentState[ThinGBuffer.Targets];
            blendAttachments[0] = new VkPipelineColorBlendAttachmentState
            {
                ColorWriteMask = prepass
                    ? VkColorComponentFlags.RBit | VkColorComponentFlags.GBit
                    : VkColorComponentFlags.RBit | VkColorComponentFlags.GBit | VkColorComponentFlags.BBit | VkColorComponentFlags.ABit,
            };
            if (clear == ClearWater.Blended && !prepass)
            {
                // Its own light, and of each channel behind what its second output leaves of it. Alpha stays its own: the sky fills what has none.
                blendAttachments[0] = blendAttachments[0] with
                {
                    BlendEnable = true,
                    SrcColorBlendFactor = VkBlendFactor.One,
                    DstColorBlendFactor = VkBlendFactor.Src1Color,
                    ColorBlendOp = VkBlendOp.Add,
                    SrcAlphaBlendFactor = VkBlendFactor.One,
                    DstAlphaBlendFactor = VkBlendFactor.Zero,
                    AlphaBlendOp = VkBlendOp.Add,
                };
            }

            blendAttachments[1] = blendAttachments[0];
            blendAttachments[2] = blendAttachments[0];
            var colorCount = prepass ? ThinGBuffer.Targets : 1;
            var blend = new VkPipelineColorBlendStateCreateInfo { AttachmentCount = colorCount, Attachments = blendAttachments };
            var dynamicStates = stackalloc VkDynamicState[2];
            dynamicStates[0] = VkDynamicState.Viewport;
            dynamicStates[1] = VkDynamicState.Scissor;
            var dynamic = new VkPipelineDynamicStateCreateInfo { DynamicStateCount = 2, DynamicStates = dynamicStates };
            var colorFormats = stackalloc VkFormat[ThinGBuffer.Targets];
            colorFormats[0] = prepass ? ThinGBuffer.NormalFormat : _sceneFormat;
            colorFormats[1] = ThinGBuffer.MaterialFormat;
            colorFormats[2] = ThinGBuffer.MotionFormat;
            var rendering = new VkPipelineRenderingCreateInfo
            {
                ColorAttachmentCount = colorCount,
                ColorAttachmentFormats = colorFormats,
                DepthAttachmentFormat = depthFormat,
                StencilAttachmentFormat = stencil ? depthFormat : VkFormat.Undefined,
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
                Layout = clear != ClearWater.Off ? _clearLayout : isLit ? _litLayout : _layout,
            };
            return module.CreateGraphics(cache, info);
        }
    }

    // The shadow caster: terrainVertex alone, depth only, as ViewPass's casters (ViewPass.CreateDepthOnlyPipeline).
    private VkPipeline CreateCaster(VkPipelineCache cache, bool step = false)
    {
        fixed (byte* vertex = "terrainVertex\0"u8)
        {
            // terrain-nodes.slang's HasStep.
            var value = step ? 1u : 0u;
            var entry = new VkSpecializationMapEntry { ConstantID = 2, Offset = (Brutal.ByteSize32)0, Size = (Brutal.ByteSize64)sizeof(uint) };
            var specialization = new VkSpecializationInfo { MapEntryCount = 1, MapEntries = &entry, DataSize = (Brutal.ByteSize64)sizeof(uint), Data = &value };
            var stage = new VkPipelineShaderStageCreateInfo { Stage = VkShaderStageFlags.VertexBit, Name = vertex, SpecializationInfo = &specialization };
            var vertexInput = new VkPipelineVertexInputStateCreateInfo();
            return ViewPass.CreateDepthOnlyPipeline(_gpu, _modules[0], cache, _layout, &stage, 1, &vertexInput);
        }
    }

    // What a draw pipeline draws: the shading, the depth pre-pass or the wireframe's lines.
    private enum TerrainPipeline
    {
        Shading,
        Prepass,
        Wire,
    }

    // terrain.slang's NodeRecord.
    [StructLayout(LayoutKind.Sequential)]
    private struct NodeRecord
    {
        public float4 Morph;
        public uint4 Info;
        public uint4 Layers;
        public float4 Sward;
        public uint4 Change;
    }

    // terrain.slang's push constants, cbuffer Draw: std430 rounds the block up to its 16-byte alignment.
    [StructLayout(LayoutKind.Sequential, Size = 128)]
    private struct DrawConstants : IAddressRecord
    {
        public float4 Model0;
        public float4 Model1;
        public float4 Model2;
        public float4 EyeHigh;
        public float4 EyeLow;
        public float4 EyeRest;
        public ulong Pool;
        public ulong PoolLow;
        public ulong Nodes;
        public ulong View;

        public readonly string? WrongAddress(ulong zeros) =>
            GpuDevice.IsNull(Pool) ? nameof(Pool) :
            GpuDevice.IsNull(PoolLow) ? nameof(PoolLow) :
            GpuDevice.IsNull(Nodes) ? nameof(Nodes) :
            GpuDevice.IsNull(View) ? nameof(View) : null;
    }

    // One terrain's casters among _casterRecords, and how to bring the cascades into its body's axes: toBody from the
    // first View's camera frame, then less offset, the body's centre.
    private readonly record struct CasterSource(int First, int Count, FrameTransform ToBody, double3 Offset, bool Changing, bool Fading, double ToCome, TerrainInstance? Terrain);

    // Textured: whether it draws its TerrainMaterial rather than the stand-in colours. FarField: whether that material has
    // a far field, so its shading takes the pipeline with that code. Projection, Area and Levels: the View's, for the late
    // cull's Hi-Z test. Changing: whether it holds Nodes that need the pipelines with HasStep (TerrainNode.NeedsStep).
    private readonly record struct Batch(
        DrawConstants Constants, int First, int Count, bool Wireframe, bool Textured, bool FarField, bool HexTiled, float4 Projection, int2 Area, int Levels, TerrainInstance? Terrain,
        bool Changing)
    {
        // Whether its ground goes by Surface Class (TerrainMaterial.Classes), so it takes the pipelines for that.
        public bool Classes { get; init; }
    }

    private readonly struct Ring(VkBuffer buffer, VmaAllocation memory, byte* mapped, ulong address, long bytes)
    {
        public VkBuffer Buffer { get; } = buffer;

        public VmaAllocation Memory { get; } = memory;

        public byte* Mapped { get; } = mapped;

        public ulong Address { get; } = address;

        public long Bytes { get; } = bytes;
    }
}

// terrain.slang's TerrainMotion, 48 bytes: one terrain's last Frame in one View. xyz of each row: the turn from body
// axes into the camera frame's axes then; w of the three: this Frame's eye less the last's, in body axes, metres.
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct TerrainMotion(float4 Row0, float4 Row1, float4 Row2);

// Where a View's eye stood over a terrain in a Frame, and the terrain's turn into its camera frame's axes then
// (TerrainDraw.MotionOf).
internal readonly record struct SeenEye(long Frame, double3 Eye, float3 Row0, float3 Row1, float3 Row2);
