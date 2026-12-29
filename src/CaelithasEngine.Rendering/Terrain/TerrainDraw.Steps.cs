using System.Runtime.ExceptionServices;
using Brutal.VulkanApi;

namespace CaelithasEngine.Rendering.Terrain;

// The second set of pipelines, for terrains whose ground can change, and for Nodes with an edge that ends its morph elsewhere
// (terrain-nodes.slang's HasStep). A driver that hasn't seen
// their shaders before takes seconds over them, so they can be made on a thread of their own before the first such terrain is
// there.
internal sealed unsafe partial class TerrainDraw
{
    // Drivers compile on the calling thread; the shader compiler's workers have as much.
    private const int StepStackBytes = 8 << 20;

    private bool _hasSteps;
    private StepWork? _stepWork;

    // Makes the pipelines on a thread of its own, unless they are there or being made, and takes them over once they are
    // done. With hexTiling also those for ground read through hexagons, for its steps and without one, as such ground may be
    // what comes. Returns whether they are there. Cheap to call each Frame.
    public bool PrepareSteps(VkPipelineCache cache, bool hexTiling)
    {
        if (_hasSteps)
        {
            return true;
        }

        if (_stepWork is null)
        {
            _stepWork = new StepWork(this, cache, hexTiling);
            _stepWork.Start();
        }
        else if (_stepWork.IsDone)
        {
            TakeSteps(cache);
        }

        return _hasSteps;
    }

    // The same at once: before the first terrain that can change is drawn. Waits for the thread, or makes them itself.
    public void AddSteps(VkPipelineCache cache)
    {
        if (_hasSteps)
        {
            return;
        }

        if (_stepWork is null)
        {
            _stepWork = new StepWork(this, cache, hexTiling: false);
            _stepWork.Run();
        }

        TakeSteps(cache);
    }

    // Ends the thread after the pipeline it is at, and lets go of what it made. PrepareSteps starts again.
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

        work.Draws.CopyTo(_pipelines.AsSpan(work.Draws.Length));
        work.Waters.CopyTo(_waterPipelines.AsSpan(work.Waters.Length));
        if (work.MakesStillHexTiles)
        {
            for (var i = 0; i < work.StillHexTiles.Length; i++)
            {
                if (!work.StillHexTiles[i].IsNull())
                {
                    _pipelines[i] = work.StillHexTiles[i];
                }
            }

            _hasHexTiles = true;
        }

        (_stepCaster, _stepWire, _hasSteps) = (work.Caster, work.Wire, true);
        if (HasWater && !work.HasWater)
        {
            // It came while the thread was at work.
            CreateWaterPipelines(cache, _waterModules, _waterPipelines.AsSpan(work.Waters.Length), step: true);
        }
    }

    private void Destroy(StepWork work)
    {
        ref var table = ref _device.PInvoke;
        foreach (var pipeline in (ReadOnlySpan<VkPipeline>)[.. work.Draws, .. work.StillHexTiles, .. work.Waters, work.Caster, work.Wire])
        {
            table.vkDestroyPipeline.Invoke(_device.Handle, pipeline, null);
        }
    }

    // Reads only what stays as it is while the thread runs: UseSamples, UseHexTiling, UseClasses and Dispose stop it first. The main thread reads the
    // results after IsDone or Wait.
    private sealed class StepWork
    {
        private readonly TerrainDraw _draw;
        private readonly VkPipelineCache _cache;
        private readonly VkShaderModule[] _water;
        private Thread? _thread;
        private volatile bool _done;
        private volatile bool _stopped;

        // Whether those through hexagons are made too: always where ground without a step has them already.
        private readonly bool _hexTiles;

        // Those for ground by Surface Class where ground without a step has them.
        private readonly bool _classes;

        public StepWork(TerrainDraw draw, VkPipelineCache cache, bool hexTiling)
        {
            (_draw, _cache, _water) = (draw, cache, draw._waterModules);
            _hexTiles = hexTiling || draw._hasHexTiles;
            _classes = draw._hasClasses;
            MakesStillHexTiles = hexTiling && !draw._hasHexTiles;
            StillHexTiles = MakesStillHexTiles ? new VkPipeline[draw._pipelines.Length / 2] : [];
            Draws = new VkPipeline[draw._pipelines.Length / 2];
            Waters = new VkPipeline[draw._waterPipelines.Length / 2];
        }

        public bool IsDone => _done;

        // Another pipeline isn't begun.
        public bool IsStopped => _stopped;

        public bool HasWater => _water.Length > 0;

        public VkPipeline[] Draws { get; }

        // Those through hexagons for ground without a step, at their places in the first half of _pipelines.
        public bool MakesStillHexTiles { get; }

        public VkPipeline[] StillHexTiles { get; }

        public VkPipeline[] Waters { get; }

        public VkPipeline Caster { get; private set; }

        public VkPipeline Wire { get; private set; }

        public ExceptionDispatchInfo? Failure { get; private set; }

        // On a thread of its own; Run makes them on the caller's.
        public void Start()
        {
            _thread = new Thread(Run, StepStackBytes) { IsBackground = true, Name = "Terrain pipelines", Priority = ThreadPriority.BelowNormal };
            _thread.Start();
        }

        public void Wait() => _thread?.Join();

        public void Stop()
        {
            _stopped = true;
            Wait();
        }

        public void Run()
        {
            try
            {
                Caster = _draw.CreateCaster(_cache, step: true);
                Wire = _draw.CreateDrawPipelines(_cache, Draws, step: true, this);
                if (_hexTiles)
                {
                    _draw.CreateHexPipelines(_cache, Draws, step: true, this);
                }

                if (_classes)
                {
                    _draw.CreateClassPipelines(_cache, Draws, step: true, this);
                }

                if (MakesStillHexTiles)
                {
                    _draw.CreateHexPipelines(_cache, StillHexTiles, step: false, this);
                }

                _draw.CreateWaterPipelines(_cache, _water, Waters, step: true, this);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                Failure = ExceptionDispatchInfo.Capture(exception);
            }
            finally
            {
                _done = true;
            }
        }
    }
}
