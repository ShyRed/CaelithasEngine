using System.Diagnostics.CodeAnalysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Climate;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Makes Orbital Bodies from Recipes in the background while the game runs: the Bake.</summary>
/// <remarks>
/// <para>
/// A body is made twice, first as a small map for its shape from afar (<see cref="BodyBake.Shape"/>), then as the coarse
/// map everything finer is built on (<see cref="BodyBake.Coarse"/>). Each stage of either is kept in the Asset Cache under
/// a key of what it reads. So a body asked for again, in a later launch too, goes on after its last finished stage, and a
/// changed parameter remakes only the stages that depend on it.
/// </para>
/// <para>
/// One stage runs at a time, on several of the pool's threads. It gives them back while more urgent work waits, such as
/// Surface Chunks (<see cref="GenerationBand.Bodies"/>), and always keeps at least one unless the ground needs that too.
/// Bodies that need the same stage at the same time share its run.
/// </para>
/// <para>
/// Works in any game and on a Dedicated Server. All members, and those of the bodies it gives, belong to one thread, the
/// one that calls <see cref="Integrate"/>. A call to that with nothing finished allocates nothing.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// using var bakes = new BodyBakes(game.Generation, game.Assets.Cache, logger);
/// var body = bakes.Request(new BodyRecipe { Seed = Seed.From(42) });
///
/// bakes.Integrate();                                      // once a Frame or Tick
/// if (body.Coarse is { } map) { /* build on it */ }
/// label = $"{body.Stage}: {body.StagesDone} of {body.Stages}";
///
/// body.Priority = 10;                                     // the player chose this one
/// body.Cancel();                                          // or left; what is finished stays in the cache
/// </code>
/// </example>
public sealed class BodyBakes : IDisposable
{
    private readonly BodyStage[] _stages;
    private readonly int[] _sizes;
    private readonly AssetCache? _cache;
    private readonly TimeProvider _time;
    private readonly GenerationScheduler _scheduler;
    private readonly GenerationLane _reads;
    private readonly GeneratorRequests<BodyStageRecipe, BodyMap>[] _requests;
    private readonly List<BodyBake> _baking = [];
    /// <summary>Cells along a face's edge of every body's coarse map.</summary>
    internal const int CoarseSize = 256;

    private bool _disposed;

    /// <summary>Bakes on <paramref name="pool"/>.</summary>
    /// <param name="pool">The threads to use, such as <c>game.Generation</c>.</param>
    /// <param name="cache">Keeps finished stages, such as <c>game.Assets.Cache</c>. Without one, a body asked for again starts
    /// over.</param>
    /// <param name="logger">Hears of a stage that throws; nobody when null.</param>
    /// <param name="time">Measures <see cref="BodyBake.Runs"/>; the system clock when null. It decides nothing.</param>
    public BodyBakes(GenerationPool pool, AssetCache? cache = null, ILogger? logger = null, TimeProvider? time = null)
        : this(pool, cache, logger, time, DefaultStages(), shapeSize: 64, CoarseSize)
    {
    }

    internal BodyBakes(GenerationPool pool, AssetCache? cache, ILogger? logger, TimeProvider? time, BodyStage[] stages, int shapeSize, int coarseSize)
    {
        ArgumentNullException.ThrowIfNull(pool);
        _stages = stages;
        _sizes = [shapeSize, coarseSize];
        _cache = cache is { IsEnabled: true } ? cache : null;
        _time = time ?? TimeProvider.System;
        _scheduler = new GenerationScheduler(new GenerationOptions { Band = GenerationBand.Bodies, Team = true }, _cache, _time, logger, pool);
        _reads = pool.AddLane(GenerationBand.Bodies);
        var sink = new Sink(this);
        _requests = Array.ConvertAll(stages, stage => _scheduler.Add(new BodyStageGenerator(stage), sink, BodyMap.Codec));
    }

    /// <summary>Every stage of the Bake, in order.</summary>
    internal static BodyStage[] DefaultStages() => [new PlateStage(), new HeightStage(), new ClimateStage(), new ErosionStage(), new RainStage(), new DrainageStage(), new LakeStage(), new SurfaceClassStage()];

    /// <summary>Makes one map of a body on the calling thread, for a tool or a test: the same bits as in the background.</summary>
    internal static BodyMap BakeNow(in BodyRecipe recipe, int size, GenScratch scratch)
    {
        var input = new BodyInput(recipe.Nearest(nameof(recipe)));
        BodyMap? map = null;
        foreach (var stage in DefaultStages())
        {
            var made = new BodyStageGenerator(stage).Generate(
                new BodyStageRecipe { Work = stage.For(input), Size = size, BeforeKey = 0, CoarserKey = 0, Before = map }, new GenContext(scratch));
            map = map is null ? made : map.Overlay(made);
        }

        return map!;
    }

    /// <summary>Asks for a body. Returns at once; its maps arrive in <see cref="Integrate"/>.</summary>
    /// <param name="recipe">What to make it from. Values outside their ranges are moved to the nearest end, and
    /// <see cref="BodyBake.Recipe"/> then holds those.</param>
    /// <param name="priority">Higher runs sooner, among bodies only.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value of the Recipe without a nearest one, such as NaN, or a priority that
    /// isn't a finite number.</exception>
    /// <exception cref="ObjectDisposedException">The bakes are disposed.</exception>
    public BodyBake Request(in BodyRecipe recipe, float priority = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ThrowIfNotFinite(priority);
        var made = recipe.Nearest(nameof(recipe));
        var bake = new BodyBake(this, made, Steps(made), priority);
        Begin(bake);
        return bake;
    }

    /// <summary>Makes the maps of a resting body again, or reads them.</summary>
    internal void Resume(BodyBake bake)
    {
        bake.Resume();
        Begin(bake);
    }

    // From its first stage that isn't there.
    private void Begin(BodyBake bake)
    {
        _baking.Add(bake);
        if (_cache is null)
        {
            RequestNext(bake);
        }
        else
        {
            var read = new BodyBakeRead(bake, _cache, _time, Array.ConvertAll(bake.Steps[bake.StagesDone..], step => GenerationScheduler.CacheKey(_requests[step.Requests].Generator, step.Key)));

            // Some 25 ms, before anything can be seen of the body: not behind a whole forest. 0 is that band's best place.
            read.Request = _reads.Enqueue(read, 0, GenerationBand.Ground);
            bake.Read = read;
        }
    }

    /// <summary>Takes in finished stages and asks for the next ones. Call it once a Frame or Tick.</summary>
    /// <exception cref="ObjectDisposedException">The bakes are disposed.</exception>
    public void Integrate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        while (_reads.TryTakeFinished(out var request, out var work))
        {
            var read = (BodyBakeRead)work;
            _reads.Release(request);
            read.Bake.Read = null;
            foreach (var (map, run) in read.Found)
            {
                read.Bake.Land(map, run);
            }

            read.LetGo();
        }

        _scheduler.Integrate();
        for (var i = _baking.Count - 1; i >= 0; i--)
        {
            var bake = _baking[i];
            if (bake.State == BodyBakeState.Baking && bake.Read is null)
            {
                if (bake.Request is not { } request)
                {
                    RequestNext(bake);
                }
                else if (Requests(bake).HasFailed(request.Key))
                {
                    // Taking the request back forgets the failure, so the body may be asked for again.
                    Requests(bake).Withdraw(request);
                    bake.Fail();
                }
            }

            if (bake.State != BodyBakeState.Baking)
            {
                _baking.RemoveAt(i);
            }
        }
    }

    /// <summary>Cancels every body still baking and gives the pool's lanes back.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        while (_baking.Count > 0)
        {
            Cancel(_baking[^1]);
        }

        _disposed = true;
        _reads.Dispose();
        _scheduler.Dispose();
    }

    internal static void ThrowIfNotFinite(float priority)
    {
        if (!float.IsFinite(priority))
        {
            throw new ArgumentOutOfRangeException(nameof(priority), priority, "A priority must be a finite number: higher runs sooner.");
        }
    }

    internal void Cancel(BodyBake bake)
    {
        _baking.Remove(bake);
        if (bake.Read is { } read)
        {
            _reads.Cancel(read.Request);
        }
        else if (bake.Request is { } request)
        {
            Requests(bake).Withdraw(request);
            SetSharedPriority(bake.StagesDone, request.Key);
        }

        bake.End(BodyBakeState.Cancelled);
    }

    internal void Reprioritise(BodyBake bake)
    {
        if (bake.Request is { } request)
        {
            SetSharedPriority(bake.StagesDone, request.Key);
        }
    }

    /// <summary>A run that several bodies wait for is as urgent as the most urgent of them.</summary>
    private void SetSharedPriority(int step, UInt128 key)
    {
        BodyBake? first = null;
        foreach (var bake in _baking)
        {
            if (bake.Request is { } request && request.Key == key && (first is null || bake.Priority > first.Priority))
            {
                first = bake;
            }
        }

        if (first is not null)
        {
            _requests[first.Steps[step].Requests].SetPriority(first.Request!.Value, first.Priority);
        }
    }

    private void RequestNext(BodyBake bake)
    {
        var recipe = bake.Steps[bake.StagesDone].Recipe with
        {
            Before = bake.Before,

            // A body that rested has a shape of heights alone while its first map is made again.
            Coarser = bake.StagesDone >= bake.Steps.Length / 2 && bake.Steps[bake.StagesDone].Stage.ReadsCoarser ? bake.Shape : null,
        };
        if (Requests(bake).Request(recipe, bake.Priority, out var request))
        {
            bake.Request = request;
        }
        else
        {
            bake.Fail();
        }
    }

    private GeneratorRequests<BodyStageRecipe, BodyMap> Requests(BodyBake bake) => _requests[bake.Steps[bake.StagesDone].Requests];

    /// <summary>Every stage of both maps with its key. Known before anything runs, as a key names what a stage reads, not
    /// what is in it.</summary>
    private BodyBakeStep[] Steps(in BodyRecipe recipe)
    {
        var input = new BodyInput(recipe);
        var work = Array.ConvertAll(_stages, stage => stage.For(input));
        var steps = new BodyBakeStep[_sizes.Length * _stages.Length];
        var coarser = UInt128.Zero;
        for (var tier = 0; tier < _sizes.Length; tier++)
        {
            var before = UInt128.Zero;
            for (var k = 0; k < _stages.Length; k++)
            {
                var stage = new BodyStageRecipe
                {
                    Work = work[k],
                    Size = _sizes[tier],
                    BeforeKey = before,
                    CoarserKey = _stages[k].ReadsCoarser ? coarser : UInt128.Zero,
                };
                before = _requests[k].Generator.Key(stage);
                steps[(tier * _stages.Length) + k] = new BodyBakeStep(_stages[k], k, stage, before, k == _stages.Length - 1);
            }

            coarser = before;
        }

        return steps;
    }

    /// <summary>Gives a finished stage to every body that waits for it. The next stage is asked for afterwards, in
    /// <see cref="BodyBakes.Integrate"/>.</summary>
    private sealed class Sink(BodyBakes bakes) : IGenerationSink<BodyStageRecipe, BodyMap>
    {
        private GenerationRun _run;

        public void Ran(UInt128 key, in GenerationRun run) => _run = run;

        public void Integrate(UInt128 key, in BodyStageRecipe recipe, BodyMap output)
        {
            foreach (var bake in bakes._baking)
            {
                if (bake.Request is { } request && request.Key == key)
                {
                    bake.Request = null;
                    bake.Land(output, _run);
                }
            }
        }
    }
}

/// <summary>Reads a body's finished stages from the Asset Cache in one go, up to the first one missing, so a body made before
/// arrives at once and not one stage a Frame.</summary>
internal sealed class BodyBakeRead(BodyBake bake, AssetCache cache, TimeProvider time, AssetCacheKey[] keys) : IStreamingWork
{
    private BodyBake? _bake = bake;

    public BodyBake Bake => _bake!;

    public StreamingRequest Request { get; set; }

    /// <summary>What it found, by stage. The owner thread reads it once the request finished.</summary>
    public List<(BodyMap Map, GenerationRun Run)> Found { get; } = [];

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "An entry that doesn't decode is made again: the cache is disposable.")]
    public void Read()
    {
        try
        {
            foreach (var key in keys)
            {
                var start = time.GetTimestamp();
                if (!cache.TryRead(key, out var bytes))
                {
                    return;
                }

                Found.Add((BodyMap.Codec.Read(bytes), new GenerationRun(true, time.GetElapsedTime(start), TimeSpan.Zero)));
            }
        }
        catch (Exception)
        {
            // The stage asks for itself next, and is then generated.
        }
    }

    public void Decode()
    {
    }

    public void Cancelled() => LetGo();

    /// <summary>As <see cref="ShortWork.LetGo"/>.</summary>
    public void LetGo()
    {
        _bake = null;
        Found.Clear();
    }
}
