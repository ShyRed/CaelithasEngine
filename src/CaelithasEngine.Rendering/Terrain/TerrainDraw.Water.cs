using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Shaders;

namespace CaelithasEngine.Rendering.Terrain;

// The terrains' liquid (engine/shaders/water.slang, docs/design/water.md): the same Nodes drawn again at the liquid's
// level. Per View and terrain two batches more, after every ground batch: the Nodes along a shore on the ground's own
// grid, which morph as the ground does so the shoreline holds, and the drowned Nodes on a coarse one, whose ground is not
// drawn. A View and a terrain's place in the arrays is its ground batch's index; a liquid batch's is that plus _placed,
// once or twice. Pipelines and shader modules exist only once a terrain that may have liquid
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

    // Ground, liquid along a shore, liquid over drowned ground.
    private const int BatchKinds = 3;

    // Per preset, the shading and then the pre-pass.
    private readonly VkPipeline[] _waterPipelines = new VkPipeline[2 * ShadingPreset.All.Length * 2];
    private VkShaderModule[] _waterModules = [];
    private TerrainWater[] _waters = new TerrainWater[8];
    private double _seconds;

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

        var modules = new VkShaderModule[shaders.Count];
        for (var i = 0; i < modules.Length; i++)
        {
            fixed (byte* code = shaders[i].Spirv.Span)
            {
                var info = new VkShaderModuleCreateInfo { CodeSize = (Brutal.ByteSize64)shaders[i].Spirv.Length, Code = (int*)code };
                VkShaderModule module;
                GpuDevice.Check(_device.PInvoke.vkCreateShaderModule.Invoke(_device.Handle, &info, null, &module), "vkCreateShaderModule");
                modules[i] = module;
            }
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

    // As Draw, for the terrains' liquid in one phase.
    [HotPath]
    public void DrawWater(VkCommandBuffer commands, int view, ulong viewConstants, int slot, VkDescriptorSet shadows, bool late, ShadingPreset preset, bool prepass)
    {
        ref var table = ref _device.PInvoke;
        var bound = false;
        var sets = stackalloc VkDescriptorSet[2];
        var visible = new WorkLayout(_batchCount, _recordCount).Visible;
        for (var first = _placed; first < _stepKind * _placed; first += _placed)
        {
            for (var t = 0; t < _terrains; t++)
            {
                var b = first + (view * _terrains) + t;
                if (_batches[b].Count == 0)
                {
                    continue;
                }

                if (!bound)
                {
                    bound = true;
                    sets[0] = _materialTable.Set(slot);
                    sets[1] = shadows;
                    table.vkCmdBindDescriptorSets.Invoke(commands, VkPipelineBindPoint.Graphics, _layout, 0, 2, sets, 0, null);
                    table.vkCmdBindIndexBuffer.Invoke(commands, _indices, default, VkIndexType.UInt16);
                }

                var pipeline = ((preset.Index + (_batches[b].Changing ? ShadingPreset.All.Length : 0)) * 2) + (prepass ? 1 : 0);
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

    private void ClearWater(int index)
    {
        _waters[index] = default;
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
                if (liquid.Coarse != (kind == 2))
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
                _records[_recordCount++] = RecordOf(
                    node,
                    terrain,
                    classes: null,
                    Unsafe.BitCast<float4, uint4>(new float4((float)absorption.X, (float)absorption.Y, (float)absorption.Z, (float)liquid.Kind.RefractiveIndex)),
                    new float4((float)backscatter.X, (float)backscatter.Y, (float)backscatter.Z, (float)liquid.Level),
                    index % _terrains,
                    _step);
            }

            _batches[batch] = ground with { First = first, Count = _recordCount - first, Wireframe = false, Terrain = null, Changing = IsInSteps(terrain) };
        }
    }

    // Fills one half of _waterPipelines. Stops early once work is stopped.
    private void CreateWaterPipelines(VkPipelineCache cache, VkShaderModule[] modules, Span<VkPipeline> into, bool step = false, StepWork? work = null)
    {
        for (var preset = 0; preset < modules.Length && work is not { IsStopped: true }; preset++)
        {
            if (work is not null && work.Skips(preset))
            {
                continue;
            }

            into[preset * 2] = CreatePipeline(cache, modules[preset], preset, "waterVertex\0"u8, "waterFragment\0"u8, TerrainPipeline.Shading, step: step);
            into[(preset * 2) + 1] = CreatePipeline(cache, modules[preset], preset, "waterPrepassVertex\0"u8, "waterPrepass\0"u8, TerrainPipeline.Prepass, step: step);
        }
    }

    private void DestroyWaterPipelines()
    {
        for (var i = 0; i < _waterPipelines.Length; i++)
        {
            _device.PInvoke.vkDestroyPipeline.Invoke(_device.Handle, _waterPipelines[i], null);
            _waterPipelines[i] = default;
        }
    }
}
