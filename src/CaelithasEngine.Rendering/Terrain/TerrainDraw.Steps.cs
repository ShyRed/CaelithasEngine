using System.Numerics;
using System.Runtime.ExceptionServices;
using Brutal.VulkanApi;
using CaelithasEngine.Rendering.Shaders;

namespace CaelithasEngine.Rendering.Terrain;

// The second set of pipelines, for terrains whose ground can change, and for Nodes with an edge that ends its morph elsewhere
// (terrain-nodes.slang's HasStep). A driver that hasn't seen
// their shaders before takes seconds over them, so they can be made on a thread of their own before the first such terrain is
// there.
internal sealed unsafe partial class TerrainDraw
{
    // Drivers compile on the calling thread; the shader compiler's workers have as much.
    private const int StepStackBytes = 8 << 20;

    private static readonly uint AllPresets = (1u << ShadingPreset.All.Length) - 1;

    private bool _hasSteps;
    private StepWork? _stepWork;

    // The Shading Presets whose pipelines are still to come once _hasSteps is set, a bit each.
    private uint _presetsToCome;

    // Makes the pipelines on threads of their own, unless they are there or being made, and takes them over once they are
    // done: first those of the Shading Preset in use, as a player waits for them, and the others' after that (AdvanceSteps). With hexTiling also those for ground read through hexagons, and with classes those for ground by Surface Class, for its steps and without
    // one, as such ground may be what comes. Returns whether they are there. Cheap to call each Frame.
    public bool PrepareSteps(VkPipelineCache cache, bool hexTiling, bool classes)
    {
        if (_hasSteps)
        {
            return true;
        }

        if (_stepWork is null)
        {
            _stepWork = new StepWork(this, cache, hexTiling, classes, 1u << (_content.Views.Count > 0 ? _content.Views[0].ShadingPreset.Index : 0));
            _stepWork.Start();
        }
        else if (_stepWork.IsDone)
        {
            TakeSteps(cache);
        }

        return _hasSteps;
    }

    // The same at once: before the first terrain that can change is drawn. Waits for the threads.
    public void AddSteps(VkPipelineCache cache)
    {
        if (_hasSteps)
        {
            return;
        }

        if (_stepWork is null)
        {
            _stepWork = new StepWork(this, cache, hexTiling: false, classes: false, AllPresets);
            _stepWork.Start();
        }

        TakeSteps(cache);
    }

    // Each Frame: goes on with the presets that are still to come.
    private void AdvanceSteps(VkPipelineCache cache)
    {
        if (_presetsToCome == 0)
        {
            return;
        }

        if (_stepWork is null)
        {
            _stepWork = new StepWork(this, cache, _hasHexTiles, _hasClasses, _presetsToCome);
            _stepWork.Start();
        }
        else if (_stepWork.IsDone)
        {
            TakeSteps(cache);
        }
    }

    // A View draws with a preset that isn't there yet: waits for its pipelines.
    private void FinishSteps()
    {
        if (_presetsToCome == 0)
        {
            return;
        }

        if (_stepWork is null)
        {
            _stepWork = new StepWork(this, _pipelineCache, _hasHexTiles, _hasClasses, _presetsToCome);
            _stepWork.Start();
        }

        TakeSteps(_pipelineCache);
    }

    // Ends the threads after the pipelines they are at, and lets go of what they made. PrepareSteps or AdvanceSteps starts again.
    public void StopSteps()
    {
        if (_stepWork is not { } work)
        {
            return;
        }

        _stepWork = null;
        work.Stop();
        Destroy(work);
    }

    private void TakeSteps(VkPipelineCache cache)
    {
        var work = _stepWork!;
        _stepWork = null;
        work.Wait();
        if (work.Failure is { } failure)
        {
            Destroy(work);
            failure.Throw();
        }

        Take(work.Draws, _pipelines.AsSpan(work.Draws.Length));
        Take(work.Waters, _waterPipelines.AsSpan(work.Waters.Length));
        Take(work.Stills, _pipelines);
        _presetsToCome = _hasSteps ? _presetsToCome & ~work.Presets : AllPresets & ~work.Presets;
        (_hasHexTiles, _hasClasses) = (_hasHexTiles || work.MakesStillHexTiles, _hasClasses || work.MakesStillClasses);
        if (!_hasSteps)
        {
            (_stepCaster, _stepWire, _hasSteps) = (work.Caster, work.Wire, true);
        }

        if (HasWater && _waterPipelines[work.Waters.Length + (2 * BitOperations.TrailingZeroCount(work.Presets))].IsNull())
        {
            // It came while the threads were at work.
            CreateWaterPipelines(cache, _waterModules, _waterPipelines.AsSpan(work.Waters.Length), step: true);
        }
    }

    // Moves pipelines to their places. One that is there already came another way meanwhile, as when a setting changed.
    private void Take(ReadOnlySpan<VkPipeline> made, Span<VkPipeline> into)
    {
        for (var i = 0; i < made.Length; i++)
        {
            if (into[i].IsNull())
            {
                into[i] = made[i];
            }
            else if (!made[i].IsNull())
            {
                _device.PInvoke.vkDestroyPipeline.Invoke(_device.Handle, made[i], null);
            }
        }
    }

    private void Destroy(StepWork work)
    {
        ref var table = ref _device.PInvoke;
        foreach (var pipeline in (ReadOnlySpan<VkPipeline>)[.. work.Draws, .. work.Stills, .. work.Waters, work.Caster, work.Wire])
        {
            table.vkDestroyPipeline.Invoke(_device.Handle, pipeline, null);
        }
    }

    // Reads only what stays as it is while the threads run: UseSamples, UseHexTiling, UseClasses and Dispose stop it first. The main thread reads the
    // results after IsDone or Wait.
    private sealed class StepWork
    {
        private readonly TerrainDraw _draw;
        private readonly VkPipelineCache _cache;
        private readonly PipelineShader[] _water;
        private Thread[] _threads = [];
        private Action[] _parts = [];
        private int _next = -1;
        private volatile int _left = 1;
        private volatile ExceptionDispatchInfo? _failure;
        private volatile bool _stopped;

        // Whether those through hexagons are made too: always where ground without a step has them already.
        private readonly bool _hexTiles;

        // Those for ground by Surface Class, likewise.
        private readonly bool _classes;

        public StepWork(TerrainDraw draw, VkPipelineCache cache, bool hexTiling, bool classes, uint presets)
        {
            (_draw, _cache, _water, Presets) = (draw, cache, draw._waterModules, presets);
            MakesShared = !draw._hasSteps;
            var first = BitOperations.TrailingZeroCount(presets) * PresetPipelines;
            _hexTiles = hexTiling || draw._hasHexTiles;
            _classes = classes || draw._hasClasses;
            MakesStillHexTiles = hexTiling && draw._pipelines[first + FirstHexPipeline].IsNull();
            MakesStillClasses = classes && draw._pipelines[first + FirstClassPipeline].IsNull();
            Stills = MakesStillHexTiles || MakesStillClasses ? new VkPipeline[draw._pipelines.Length / 2] : [];
            Draws = new VkPipeline[draw._pipelines.Length / 2];
            Waters = new VkPipeline[draw._waterPipelines.Length / 2];
        }

        public bool IsDone => _left == 0;

        // Another pipeline isn't begun.
        public bool IsStopped => _stopped;

        public bool Skips(int preset) => (Presets & (1u << preset)) == 0;

        // The Shading Presets it makes them for, a bit each.
        public uint Presets { get; }

        // Whether it makes what all presets share too.
        public bool MakesShared { get; }

        public VkPipeline[] Draws { get; }

        public bool MakesStillHexTiles { get; }

        public bool MakesStillClasses { get; }

        // Those of the two for ground without a step, at their places in the first half of _pipelines.
        public VkPipeline[] Stills { get; }

        public VkPipeline[] Waters { get; }

        public VkPipeline Caster { get; private set; }

        public VkPipeline Wire { get; private set; }

        public ExceptionDispatchInfo? Failure => _failure;

        // On threads of their own, one for each four of the processor's, up to one for each part. Pipelines don't need one another, and a player waits
        // for them before a first trip.
        public void Start()
        {
            _parts =
            [
                () => (Caster, Wire) = (MakesShared ? _draw.CreateCaster(_cache, step: true) : default, _draw.CreateDrawPipelines(_cache, Draws, step: true, this)),
                () => Make(_classes, step => _draw.CreateClassPipelines(_cache, Draws, step, this), step: true),
                () => Make(MakesStillClasses, step => _draw.CreateClassPipelines(_cache, Stills, step, this), step: false),
                () => Make(_hexTiles, step => _draw.CreateHexPipelines(_cache, Draws, step, this), step: true),
                () => Make(MakesStillHexTiles, step => _draw.CreateHexPipelines(_cache, Stills, step, this), step: false),
                () => _draw.CreateWaterPipelines(_cache, _water, Waters, step: true, this),
            ];
            _left = _parts.Length;
            _threads = new Thread[Math.Clamp(Environment.ProcessorCount / 4, 1, _parts.Length)];
            for (var k = 0; k < _threads.Length; k++)
            {
                _threads[k] = new Thread(Run, StepStackBytes) { IsBackground = true, Name = "Terrain pipelines", Priority = ThreadPriority.BelowNormal };
                _threads[k].Start();
            }

            static void Make(bool isWanted, Action<bool> all, bool step)
            {
                if (isWanted)
                {
                    all(step);
                }
            }
        }

        public void Wait()
        {
            foreach (var thread in _threads)
            {
                thread.Join();
            }
        }

        public void Stop()
        {
            _stopped = true;
            Wait();
        }

        // Takes a part after the other until none is left. Each writes to places of its own.
        private void Run()
        {
            for (var part = Interlocked.Increment(ref _next); part < _parts.Length; part = Interlocked.Increment(ref _next))
            {
                try
                {
                    _parts[part]();
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    _failure ??= ExceptionDispatchInfo.Capture(exception);
                }
                finally
                {
                    Interlocked.Decrement(ref _left);
                }
            }
        }
    }
}
