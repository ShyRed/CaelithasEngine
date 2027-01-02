using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;
using CaelithasEngine.Rendering.Views;

namespace CaelithasEngine.Rendering.Terrain;

// The terrains' liquid (engine/shaders/water.slang, docs/design/water.md): the same Nodes drawn again at the liquid's
// level. Per View and terrain five batches more, after every ground batch: the Nodes along a shore on the ground's own
// grid, which morph as the ground does so the shoreline holds, and the drowned Nodes on a coarse one, whose ground is not
// drawn, each without any river and with some; and those of the first with a third river (SurfaceChunk.ThirdLines). Without
// rivers, with them and with a third each have pipelines of their own.
// A View and a terrain's place in the arrays is its ground batch's index; a liquid batch's is that plus _placed,
// once to five times. Pipelines and shader modules exist only once a terrain that may have liquid
// does, or a generated body is asked for.
internal sealed unsafe partial class TerrainDraw
{
    // As Shaders, for water.slang.
    public static readonly ImmutableArray<ShaderRequest> WaterShaders = [.. ShadingPreset.All.Select(static preset =>
        new ShaderRequest("engine/shaders/water.slang", "waterVertex", "waterFragment", "waterPrepassVertex", "waterPrepass")
        {
            Links = [preset.Module],
            Floats = ShaderFloats.Precise,
        })];

    // The rows and columns between those a drowned Node's liquid draws: 8 x 8 quads.
    internal const int DrownedStep = 8;

    // Ground, liquid along a shore, liquid over drowned ground, both again where there are rivers, and liquid along a shore with a third river.
    private const int BatchKinds = 6;
    private const int Shore = 1, Drowned = 2, ShoreRivers = 3, DrownedRivers = 4, ThirdRivers = 5;

    // What of rivers a water pipeline knows: none, two at a sample, three.
    private const int NoRivers = 0, Rivers = 1, Thirds = 2, WaterForms = 3;

    // Per preset, the shading and then the pre-pass, for each of these forms, and all of it again for a step.
    private readonly VkPipeline[] _waterPipelines = new VkPipeline[2 * WaterForms * ShadingPreset.All.Length * 2];
    private PipelineShader[] _waterModules = [];
    private TerrainWater[] _waters = new TerrainWater[8];
    private double _seconds;

    // Water one sees into (ClearWater): a module of its own from the same file, with CLEAR, for Photoreal alone, and its pipelines, which the setting in use asked for: the
    // shading and then the pre-pass for each form, and all of it again for a step. All at once, as the steps' would come in play.
    public static readonly ShaderRequest ClearWaterShader = new("engine/shaders/water.slang", "waterVertex", "waterFragment", "waterBlended", "waterPrepassVertex", "waterPrepass")
    {
        Links = [ShadingPreset.Photoreal.Module],
        Defines = [new ShaderDefine("CLEAR", "1")],
        Floats = ShaderFloats.Precise,
    };

    private readonly VkPipeline[] _clearPipelines = new VkPipeline[2 * WaterForms * 2];
    private PipelineShader? _clearModule;
    private VkDescriptorSetLayout _behindSetLayout;
    private VkPipelineLayout _clearLayout;
    private ClearWater _clearWater;

    // By View: whether it draws its liquid after all else, as one may see into some of it.
    private bool[] _seesInto = new bool[4];

    // Whether a View's liquid is one that is drawn late (DrawClearWater), not with the ground (DrawWater).
    public bool SeesInto(int view) => _seesInto[view];

    // How one sees into liquid in any View, now that UseClearWater has looked at what this device and its samples per pixel allow: Off also while no terrain has liquid or no View is Photoreal.
    public ClearWater ClearWaterInUse
    {
        get
        {
            if (_clearWater == ClearWater.Off || !AnyWet(_content.Terrains))
            {
                return ClearWater.Off;
            }

            foreach (var view in _content.Views)
            {
                if (view.ShadingPreset == ShadingPreset.Photoreal)
                {
                    return _clearWater;
                }
            }

            return ClearWater.Off;
        }
    }

    // Each Frame, before Prepare: how one sees into liquid (RenderingSettings.ClearWater). The caller gives the shader compiled; the first wet terrain's pipelines wait for AddWater.
    public void UseClearWater(VkPipelineCache cache, CompiledShader shader, ClearWater water)
    {
        if (water == ClearWater.Blended && (_gpu.EnabledFeatures & DeviceFeatures.DualSourceBlend) == 0)
        {
            water = ClearWater.Off;
        }

        // Multisampled, liquid stays opaque: drawn late, the depth and the G-buffer would have to resolve twice.
        water = HasWater && _samples == VkSampleCountFlags._1Bit ? water : ClearWater.Off;
        if (water == _clearWater)
        {
            return;
        }

        if (_clearWater != ClearWater.Off)
        {
            _gpu.WaitIdle();
            DestroyClearPipelines();
        }

        _clearWater = water;
        if (water != ClearWater.Off)
        {
            CreateClearPipelines(cache, shader);
        }
    }

    private void CreateClearPipelines(VkPipelineCache cache, CompiledShader shader)
    {
        if (_clearModule is null)
        {
            if (!shader.Succeeded)
            {
                throw new InvalidOperationException($"The engine's clear water shader failed to compile:\n{shader.Diagnostics}");
            }

            _clearModule = new PipelineShader(_device, shader);
            _behindSetLayout = SceneBehind.CreateReadLayout(_device);
            _clearLayout = CreateLayoutWith(_behindSetLayout);
        }

        var fragment = _clearWater == ClearWater.Blended ? "waterBlended\0"u8 : "waterFragment\0"u8;
        var preset = ShadingPreset.Photoreal.Index;
        for (var i = 0; i < _clearPipelines.Length; i++)
        {
            var (form, step) = (i / 2 % WaterForms, i >= _clearPipelines.Length / 2);
            _clearPipelines[i] = i % 2 == 0
                ? CreatePipeline(cache, _clearModule, preset, "waterVertex\0"u8, fragment, TerrainPipeline.Shading, step: step, rivers: form, clear: _clearWater)
                : CreatePipeline(cache, _clearModule, preset, "waterPrepassVertex\0"u8, "waterPrepass\0"u8, TerrainPipeline.Prepass, step: step, rivers: form, clear: _clearWater);
        }
    }

    private void DestroyClearPipelines()
    {
        for (var i = 0; i < _clearPipelines.Length; i++)
        {
            _device.PInvoke.vkDestroyPipeline.Invoke(_device.Handle, _clearPipelines[i], null);
            _clearPipelines[i] = default;
        }
    }

    private void DisposeClearWater()
    {
        DestroyClearPipelines();
        _device.PInvoke.vkDestroyPipelineLayout.Invoke(_device.Handle, _clearLayout, null);
        _device.PInvoke.vkDestroyDescriptorSetLayout.Invoke(_device.Handle, _behindSetLayout, null);
    }

    // Whether there are pipelines for liquid.
    public bool HasWater => _waterModules.Length > 0;

    // Indices in the drowned Nodes' grid, which follows the cascades' in the index buffer.
    internal int DrownedIndexCount { get; }

    // Every terrain's liquid in every View, in Motion's order (water.slang's TerrainWater).
    internal ReadOnlySpan<TerrainWater> Waters => _waters.AsSpan(0, _placed);

    // For the first terrain that may have liquid.
    public void AddWater(IReadOnlyList<CompiledShader> shaders, VkPipelineCache cache)
    {
        if (HasWater)
        {
            return;
        }

        foreach (var shader in shaders)
        {
            if (!shader.Succeeded)
            {
                throw new InvalidOperationException($"The engine's water shader failed to compile:\n{shader.Diagnostics}");
            }

            if (shader.Layout.PushConstantBytes != sizeof(DrawConstants))
            {
                throw new InvalidOperationException(
                    $"water.slang's push constants take {shader.Layout.PushConstantBytes} bytes and TerrainDraw.DrawConstants {sizeof(DrawConstants)}: make the two layouts match.");
            }
        }

        var modules = new PipelineShader[shaders.Count];
        for (var i = 0; i < modules.Length; i++)
        {
            modules[i] = new PipelineShader(_device, shaders[i]);
        }

        _waterModules = modules;
        CreateAllWaterPipelines(cache);
    }

    private void CreateAllWaterPipelines(VkPipelineCache cache)
    {
        CreateWaterPipelines(cache, _waterModules, _waterPipelines);
        if (_hasSteps)
        {
            CreateWaterPipelines(cache, _waterModules, _waterPipelines.AsSpan(_waterPipelines.Length / 2), step: true);
        }
    }

    // As DrawWater, for a View that sees into its liquid (SeesInto), both phases' Nodes at once: after the View's shading, over what lies behind (SceneBehind.Read).
    [HotPath]
    public void DrawClearWater(VkCommandBuffer commands, int view, ulong viewConstants, int slot, VkDescriptorSet shadows, VkDescriptorSet behind, bool prepass)
    {
        DrawWater(commands, view, viewConstants, slot, shadows, late: false, ShadingPreset.Photoreal, prepass, behind);
        DrawWater(commands, view, viewConstants, slot, shadows, late: true, ShadingPreset.Photoreal, prepass, behind);
    }

    // As Draw, for the terrains' liquid in one phase.
    [HotPath]
    public void DrawWater(VkCommandBuffer commands, int view, ulong viewConstants, int slot, VkDescriptorSet shadows, bool late, ShadingPreset preset, bool prepass, VkDescriptorSet behind = default)
    {
        ref var table = ref _device.PInvoke;
        var bound = false;
        var clear = _seesInto[view];
        var sets = stackalloc VkDescriptorSet[3];
        var visible = new WorkLayout(_batchCount, _recordCount).Visible;
        for (var kind = 1; kind < _stepKind; kind++)
        {
            for (var t = 0; t < _terrains; t++)
            {
                var b = (kind * _placed) + (view * _terrains) + t;
                if (_batches[b].Count == 0)
                {
                    continue;
                }

                if (!bound)
                {
                    bound = true;
                    sets[0] = _materialTable.Set(slot);
                    sets[1] = shadows;
                    sets[2] = behind;
                    table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, clear ? _clearLayout : _layout, 0, clear ? 3 : 2, sets, 0, null);
                    table.vkCmdBindIndexBuffer.Invoke(commands, _indices, default, VkIndexType.UInt16);
                }

                if (clear)
                {
                    var form = kind < ShoreRivers ? NoRivers : kind == ThirdRivers ? Thirds : Rivers;
                    var place = (2 * form) + (prepass ? 1 : 0) + (_batches[b].Changing ? _clearPipelines.Length / 2 : 0);
                    table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _clearPipelines[place]);
                    DrawPhase(commands, _batches[b], b, late ? 1 : 0, viewConstants, _works[slot], visible);
                    continue;
                }

                var pipeline = WaterPipelineOf(preset.Index, kind < ShoreRivers ? NoRivers : kind == ThirdRivers ? Thirds : Rivers, prepass) + (_batches[b].Changing ? _waterPipelines.Length / 2 : 0);
                if (_waterPipelines[pipeline].IsNull())
                {
                    FinishSteps();
                }

                table.vkCmdBindPipeline.Invoke(commands, VkPipelineBindPoint.Graphics, _waterPipelines[pipeline]);

                DrawPhase(commands, _batches[b], b, late ? 1 : 0, viewConstants, _works[slot], visible);
            }
        }
    }

    private static bool AnyWet(List<TerrainInstance> terrains)
    {
        foreach (var terrain in terrains)
        {
            if (terrain.Pool.DepthAddress != 0)
            {
                return true;
            }
        }

        return false;
    }

    private void ForgetWater(TerrainInstance terrain, int index)
    {
        _waters[index] = TerrainWater.None(terrain.Pool.Address, _gpu.Zeros);
        _gpu.CheckAddresses(_waters[index]);
        for (var b = index + _placed; b < _batchCount; b += _placed)
        {
            _batches[b] = default;
        }
    }

    // The liquid of a View's Nodes of one terrain, right after its ground's records: ground is that batch, at index.
    // firstBit: where its visibility bits start, a run of its own.
    [HotPath]
    private void PrepareWater(
        TerrainInstance terrain, in Batch ground, ReadOnlySpan<TerrainNode> drawn, in TerrainEye eye, uint4 layers, float4 sward, int index, uint firstBit)
    {
        var streamer = terrain.Streamer;
        _waters[index] = TerrainWater.Of(terrain.Pool.DepthAddress, terrain.Pool.LineAddress, terrain.Pool.ThirdAddress, ground.Textured ? layers.X : TerrainWater.NoRow, sward, eye.Position, _seconds);
        _gpu.CheckAddresses(_waters[index]);
        for (var kind = 1; kind < BatchKinds; kind++)
        {
            var batch = index + (kind * _placed);
            var first = _recordCount;
            foreach (var node in drawn)
            {
                if (!node.Liquid)
                {
                    continue;
                }

                ref readonly var liquid = ref streamer.LiquidOf(node.Slot);
                // Over a floor one sees, as fine as that is.
                if (kind != KindOf(terrain.Pool, node, liquid.Coarse && !node.SeesInto))
                {
                    continue;
                }

                if (_recordCount == _records.Length)
                {
                    GrowRecords(_recordCount);
                }

                if (_culls.Length < _records.Length)
                {
                    _culls = GrowCulls(_culls, _records.Length, _recordCount);
                }

                _culls[_recordCount] = new NodeCull
                {
                    Sphere = eye.Cull(liquid.Bounds),
                    Command = (uint)(2 * batch),
                    Bit = firstBit + (uint)node.Slot,
                    Run = (uint)first,
                };

                // What the ground's layers take in a record holds the liquid's kind instead (water.slang).
                var (absorption, backscatter) = (liquid.Kind!.Absorption, liquid.Kind.Backscatter);
                ref var record = ref _records[_recordCount++];
                record = RecordOf(
                    node,
                    terrain,
                    classes: null,
                    Unsafe.BitCast<float4, uint4>(new float4((float)absorption.X, (float)absorption.Y, (float)absorption.Z, (float)liquid.Kind.RefractiveIndex)),
                    new float4((float)backscatter.X, (float)backscatter.Y, (float)backscatter.Z, (float)liquid.Level),
                    index % _terrains,
                    _step);
                if (node.SeesInto)
                {
                    record.Change = record.Change with { W = (uint)Math.Clamp(Math.Round(liquid.Kind.BackscatterShare * 65535), 1, 65535) };
                }
            }

            _batches[batch] = ground with { First = first, Count = _recordCount - first, Wireframe = false, Terrain = null, Changing = IsInSteps(terrain) };
        }
    }

    // The batch of a Node's liquid, by the rivers it shows or its parent does, which it morphs into.
    private static int KindOf(TilePool pool, in TerrainNode node, bool isDrowned)
    {
        var parent = node.Coarser is { } coarser ? coarser.Slot : node.Slot;
        return !pool.HasRiver(node.Slot) && !pool.HasRiver(parent) ? (isDrowned ? Drowned : Shore)
            : isDrowned ? DrownedRivers
            : pool.HasThird(node.Slot) || pool.HasThird(parent) ? ThirdRivers
            : ShoreRivers;
    }

    // A pipeline's place in one half of _waterPipelines.
    private static int WaterPipelineOf(int preset, int form, bool prepass) => ((preset + (form * ShadingPreset.All.Length)) * 2) + (prepass ? 1 : 0);

    // Fills one half of _waterPipelines. Stops early once work is stopped.
    private void CreateWaterPipelines(VkPipelineCache cache, PipelineShader[] modules, Span<VkPipeline> into, bool step = false, StepWork? work = null)
    {
        for (var k = 0; k < WaterForms * modules.Length && work is not { IsStopped: true }; k++)
        {
            var (preset, form) = (k % modules.Length, k / modules.Length);
            if (work is not null && work.Skips(preset))
            {
                continue;
            }

            into[WaterPipelineOf(preset, form, prepass: false)] =
                CreatePipeline(cache, modules[preset], preset, "waterVertex\0"u8, "waterFragment\0"u8, TerrainPipeline.Shading, step: step, rivers: form);
            into[WaterPipelineOf(preset, form, prepass: true)] =
                CreatePipeline(cache, modules[preset], preset, "waterPrepassVertex\0"u8, "waterPrepass\0"u8, TerrainPipeline.Prepass, step: step, rivers: form);
        }
    }

    private void DestroyWaterPipelines()
    {
        for (var i = 0; i < _waterPipelines.Length; i++)
        {
            _device.PInvoke.vkDestroyPipeline.Invoke(_device.Handle, _waterPipelines[i], null);
            _waterPipelines[i] = default;
        }

        // UseClearWater makes them again.
        DestroyClearPipelines();
        _clearWater = ClearWater.Off;
    }
}
