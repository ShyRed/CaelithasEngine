using Brutal.VulkanApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Rendering.Devices;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Terrain;

// Ground lit by its Light Tiles (TerrainLight): a third set of the textured ground's shading pipelines, beside the others and drawn with in their place by a
// terrain that has tiles, and by no other. Nobody waits for them: they are made on a thread of their own once a terrain is there whose ground may be rough,
// and until then it is drawn, and lit, as it is without them.
internal sealed unsafe partial class TerrainDraw
{
    // Tiles taken in a Frame: a third of a megabyte.
    private const int LightTilesAFrame = 4;

    // By the same places as _pipelines, null for all that no such ground has asked for.
    private readonly VkPipeline[] _litPipelines = new VkPipeline[2 * ShadingPreset.All.Length * PresetPipelines];
    private LitWork? _litWork;

    // As _layout, with the tiles' buffer as a third set: a binding of its own, so no shader takes its address out of a buffer (gpu-workarounds.md).
    private readonly VkDescriptorSetLayout _lightSetLayout;
    private readonly VkPipelineLayout _litLayout;

    // One couldn't be made. Ground is drawn well without, so no more are tried and no terrain gets tiles from then on.
    private bool _litFails;

    // Each Frame, before Prepare and after UseHexTiling and UseClasses: whether rough ground is lit by its Light Tiles (RenderingSettings.FineLight). A
    // terrain gets them once all it is drawn with is there, so they come in where nothing else changes.
    [HotPath]
    public void UseFineLight(VkPipelineCache cache, bool fineLight)
    {
        if (_litWork is { IsDone: true })
        {
            TakeLit();
        }

        foreach (var terrain in _content.Terrains)
        {
            var wants = fineLight && !_litFails && terrain.Options.LightTiles > 0 && terrain.Material is not null && terrain.Streamer.MayGainLight;

            // Asked for each Frame, as a View may take on another Shading Preset, or the ground another kind of material.
            var hasAll = wants && HasLit(cache, terrain);
            if (hasAll && terrain.Light is null)
            {
                AddLight(terrain);
            }
            else if (!fineLight && terrain.Light is { } light)
            {
                _gpu.WaitIdle();
                light.Tiles.Dispose();
                light.Pool.Dispose();
                terrain.Light = null;
            }

            terrain.LightComes = wants && !hasAll;
        }
    }

    // Whether the pipelines a terrain is drawn with are there, by the Shading Presets of the Views; begins the first that isn't.
    private bool HasLit(VkPipelineCache cache, TerrainInstance terrain)
    {
        var place = LitPlace(terrain);
        var has = _content.Views.Count > 0;
        foreach (var view in _content.Views)
        {
            var still = (view.ShadingPreset.Index * PresetPipelines) + place;
            has &= HasLit(cache, still) && (!terrain.Options.CanChange || HasLit(cache, still + (_litPipelines.Length / 2)));
        }

        return has;
    }

    private bool HasLit(VkPipelineCache cache, int place)
    {
        if (!_litPipelines[place].IsNull())
        {
            return true;
        }

        if (_litWork is null && !_litFails)
        {
            _litWork = new LitWork(this, cache, place);
            _litWork.Start();
        }

        return false;
    }

    // As PipelineOf, for the shading of a terrain's textured ground.
    private int LitPlace(TerrainInstance terrain)
    {
        var material = terrain.Material!;
        var farField = material.FarField is not null ? 1 : 0;
        var hexTiled = _hexTiling && _hasHexTiles && material.HexTiled;
        return terrain.ClassGrounds is not null ? FirstClassPipeline + (hexTiled ? 2 : 0) + farField
            : hexTiled ? FirstHexPipeline + farField
            : farField == 1 ? 4 : 1;
    }

    private void AddLight(TerrainInstance terrain)
    {
        var pool = new LightPool(_gpu, terrain.Options.LightTiles, LightTilesAFrame, _lightSetLayout);
        try
        {
            terrain.Light = (new TerrainLight(terrain.Surface, terrain.Options.LightTiles, LightTilesAFrame, pool, _generation, _logger), pool);
        }
        catch
        {
            pool.Dispose();
            throw;
        }
    }

    // place: as PipelineOf's, one of the textured ground's shading pipelines.
    private VkPipeline CreateLitPipeline(VkPipelineCache cache, int place)
    {
        var half = _litPipelines.Length / 2;
        var preset = place % half / PresetPipelines;
        var k = place % PresetPipelines;
        var classes = k >= FirstClassPipeline;
        var kind = k - (classes ? FirstClassPipeline : FirstHexPipeline);
        return CreatePipeline(
            cache, _modules[ShadingPreset.All.Length + preset], preset, "litTerrainVertex\0"u8, "litTexturedFragment\0"u8, TerrainPipeline.Shading,
            farField: k == 4 || (kind >= 0 && kind % 2 == 1), step: place >= half, hexTiled: classes ? kind >= 2 : kind >= 0, classes: classes, isLit: true);
    }

    private (VkDescriptorSetLayout Set, VkPipelineLayout Layout) CreateLitLayout()
    {
        ref var table = ref _device.PInvoke;
        var binding = new VkDescriptorSetLayoutBinding { DescriptorType = VkDescriptorType.StorageBuffer, DescriptorCount = 1, StageFlags = VkShaderStageFlags.FragmentBit };
        var setInfo = new VkDescriptorSetLayoutCreateInfo { BindingCount = 1, Bindings = &binding };
        VkDescriptorSetLayout set;
        GpuDevice.Check(table.vkCreateDescriptorSetLayout.Invoke(_device.Handle, &setInfo, null, &set), "vkCreateDescriptorSetLayout");
        return (set, CreateLayoutWith(set));
    }

    // As _layout, with a third set.
    private VkPipelineLayout CreateLayoutWith(VkDescriptorSetLayout third)
    {
        var sets = stackalloc VkDescriptorSetLayout[3];
        (sets[0], sets[1], sets[2]) = (_materialTable.SetLayout, _shadowSetLayout, third);
        var range = new VkPushConstantRange { StageFlags = Stages, Size = (Brutal.ByteSize32)sizeof(DrawConstants) };
        var info = new VkPipelineLayoutCreateInfo { SetLayoutCount = 3, SetLayouts = sets, PushConstantRangeCount = 1, PushConstantRanges = &range };
        VkPipelineLayout layout;
        GpuDevice.Check(_device.PInvoke.vkCreatePipelineLayout.Invoke(_device.Handle, &info, null, &layout), "vkCreatePipelineLayout");
        return layout;
    }

    // Every form, for ShaderCodeTests.
    private void MakeAllLitPipelines(VkPipelineCache cache)
    {
        StopLit();
        for (var place = 0; place < _litPipelines.Length; place++)
        {
            // The stand-in colours', the pre-passes' and those of classes for the pre-pass have none.
            if (place % PresetPipelines is not (0 or 2 or 3 or FirstClassPipeline + 4) && _litPipelines[place].IsNull())
            {
                _litPipelines[place] = CreateLitPipeline(cache, place);
            }
        }
    }

    private void TakeLit()
    {
        var work = _litWork!;
        _litWork = null;
        work.Wait();
        if (work.Failure is { } failure)
        {
            _litFails = true;
            LogLitFailed(_logger, failure);
            return;
        }

        _litPipelines[work.Place] = work.Made;
    }

    [LoggerMessage(1, LogLevel.Error, "A pipeline for ground lit by Light Tiles could not be made; such ground is lit by its own points")]
    private static partial void LogLitFailed(ILogger logger, Exception exception);

    // Before what the thread reads changes. The next Frame begins again.
    private void StopLit()
    {
        if (_litWork is { } work)
        {
            _litWork = null;
            work.Wait();
            _device.PInvoke.vkDestroyPipeline.Invoke(_device.Handle, work.Made, null);
        }
    }

    private void DestroyLitPipelines()
    {
        StopLit();
        for (var i = 0; i < _litPipelines.Length; i++)
        {
            _device.PInvoke.vkDestroyPipeline.Invoke(_device.Handle, _litPipelines[i], null);
            _litPipelines[i] = default;
        }
    }

    // One pipeline being made. The main thread reads the result after IsDone or Wait; what the thread reads stays as it is while it runs (StopLit).
    private sealed class LitWork(TerrainDraw draw, VkPipelineCache cache, int place)
    {
        private Thread? _thread;
        private volatile bool _isDone;

        public bool IsDone => _isDone;

        public int Place => place;

        public VkPipeline Made { get; private set; }

        public Exception? Failure { get; private set; }

        public void Start()
        {
            _thread = new Thread(Run, StepStackBytes) { IsBackground = true, Name = "Terrain pipelines", Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }

        public void Wait() => _thread!.Join();

        private void Run()
        {
            try
            {
                Made = draw.CreateLitPipeline(cache, place);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                Failure = exception;
            }
            finally
            {
                _isDone = true;
            }
        }
    }
}
