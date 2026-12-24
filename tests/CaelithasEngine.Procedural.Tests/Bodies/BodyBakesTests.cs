using System.Buffers;
using System.Collections.Concurrent;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>
/// The Bake as a game sees it: finished stages come back from the Asset Cache, a change remakes only what depends on it,
/// bodies share runs without getting into each other's way, and any Seed gives sound ground with the same bits on any number
/// of threads.
/// </summary>
public sealed class BodyBakesTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly ConcurrentQueue<string> _ran = new();

    public void Dispose() => _folder.Dispose();

    // Two launches share a folder. The first is cancelled while a stage runs, or not at all. In the second a forest arrives
    // meanwhile, without an end: neither the read of the cache nor any stage queues behind it.
    [Theory]
    [InlineData("a", 16, "a16 b16 c16 a32 b32 c32")]
    [InlineData("c", 16, "c16 a32 b32 c32")]
    [InlineData("b", 32, "b32 c32")]
    [InlineData(null, 0, "")]
    public void Request_InALaterLaunch_GoesOnAfterTheLastFinishedStage(string? stopAt, int size, string expected)
    {
        var recipe = new BodyRecipe { Seed = 5 };
        var stages = Plain();
        using (var gate = new ManualResetEventSlim(stopAt is null))
        using (var launch = new Launch(_folder.Path, stages))
        {
            foreach (var stage in stages.Where(stage => stage.Id == stopAt))
            {
                stage.Before = grid =>
                {
                    if (grid.Size == size)
                    {
                        gate.Wait(TestContext.Current.CancellationToken);
                    }
                };
            }

            var first = launch.Bakes.Request(recipe);
            launch.Until(() => first.State == BodyBakeState.Done || _ran.Contains($"{stopAt}{size}"), "the stage runs, or all did");
            first.Cancel();
            gate.Set();
            Assert.Equal(stopAt is null ? BodyBakeState.Done : BodyBakeState.Cancelled, first.State);
        }

        _ran.Clear();
        using var later = new Launch(_folder.Path, Plain()) { HasForest = true };
        var body = later.Bake(recipe);

        Assert.Equal(expected, string.Join(' ', _ran));
        Assert.Equal((6, 6, Readiness.Visible), (body.StagesDone, body.Stages, body.Readiness));
        Assert.Equal(6 - _ran.Count, body.Runs.Count(run => run.Run.IsFromCache));

        using var fresh = new Launch(null, Plain());
        var expectedBody = fresh.Bake(recipe);
        Assert.Equal(Bytes(expectedBody.Shape), Bytes(body.Shape));
        Assert.Equal(Bytes(expectedBody.Coarse), Bytes(body.Coarse));
    }

    // Stage b reads the radius and c the coarser map, so c also depends on everything before it at both sizes.
    [Theory]
    [InlineData("nothing", "")]
    [InlineData("version of a", "a16 b16 c16 a32 b32 c32")]
    [InlineData("version of b", "b16 c16 b32 c32")]
    [InlineData("version of c", "c16 c32")]
    [InlineData("radius", "b16 c16 b32 c32")]
    [InlineData("seed", "a16 b16 c16 a32 b32 c32")]
    public void Request_AfterAChange_RemakesOnlyWhatDependsOnIt(string change, string expected)
    {
        var recipe = new BodyRecipe { Seed = 5 };
        using (var launch = new Launch(_folder.Path, Stages("nothing")))
        {
            launch.Bake(recipe);
        }

        _ran.Clear();
        using var later = new Launch(_folder.Path, Stages(change));
        var body = later.Bake(change switch
        {
            "radius" => recipe with { Radius = 1_737_000 },
            "seed" => recipe with { Seed = 6 },
            _ => recipe,
        });

        Assert.Equal(BodyBakeState.Done, body.State);
        Assert.Equal(expected, string.Join(' ', _ran));

        FakeStage[] Stages(string changed) =>
        [
            new("a", _ran, changed == "version of a" ? 2 : 1),
            new("b", _ran, changed == "version of b" ? 2 : 1) { ReadsRadius = true },
            new("c", _ran, changed == "version of c" ? 2 : 1, readsCoarser: true),
        ];
    }

    // Three bodies, two of them alike. The twins share each run, and one may leave without stopping it. A stage that throws
    // ends only the body it was for, which may then be asked for again.
    [Fact]
    public void Bodies_SharedCancelledAndFailed_DoNotDisturbEachOther()
    {
        using var gate = new ManualResetEventSlim();
        var isBroken = true;
        FakeStage[] stages =
        [
            new("a", _ran) { Before = _ => gate.Wait(TestContext.Current.CancellationToken) },
            new("b", _ran) { ReadsRadius = true, Fails = radius => Volatile.Read(ref isBroken) && radius == 1_737_000 },
        ];
        using var launch = new Launch(null, stages);
        var leaves = launch.Bakes.Request(new BodyRecipe { Seed = 5 }, priority: 1);
        var stays = launch.Bakes.Request(new BodyRecipe { Seed = 5 });
        var breaks = launch.Bakes.Request(new BodyRecipe { Seed = 6, Radius = 1_737_000 });
        launch.Until(() => !_ran.IsEmpty, "the shared stage runs");
        leaves.Cancel();
        gate.Set();
        launch.Until(() => stays.State != BodyBakeState.Baking && breaks.State != BodyBakeState.Baking, "both end");

        Assert.Equal((BodyBakeState.Cancelled, BodyBakeState.Done, BodyBakeState.Failed), (leaves.State, stays.State, breaks.State));
        Assert.Equal(("b", 1, null), (breaks.Stage, breaks.StagesDone, breaks.Shape));
        Assert.Equal(["a16", "a16", "a32", "b16", "b16", "b32"], _ran.Order());

        Volatile.Write(ref isBroken, false);
        Assert.Equal(BodyBakeState.Done, launch.Bake(breaks.Recipe).State);
    }

    // The Seed corpus (planet-runtime.md, "Every Seed works"): what must hold for any body. A stage adds its checks here. A
    // Seed that once failed joins the fixed ones; the others come from the commit, so nobody picks them.
    [Theory]
    [InlineData(16, 64, 16)]
    [InlineData(64, 256, 50, Traits = ["Category", "Slow"])]
    public void SeedCorpus_AnyBody_HasSoundGroundWithTheSameBitsOnAnyThreads(int shape, int coarse, int bodies)
    {
        var commit = Seed.From(0).Derive(Environment.GetEnvironmentVariable("GITHUB_SHA") ?? "local");
        Seed[] seeds = [0, 1, 3, 7, ulong.MaxValue, .. Enumerable.Range(0, bodies - 5).Select(k => commit.At((ulong)k))];
        double[] radii = [BodyRecipe.MinRadius, 1_737_000, 6_371_000, BodyRecipe.MaxRadius];
        using var one = new Launch(null, [new HeightStage()], 1, shape, coarse);
        using var four = new Launch(null, [new HeightStage()], 4, shape, coarse);
        for (var k = 0; k < seeds.Length; k++)
        {
            var recipe = new BodyRecipe { Seed = seeds[k], Radius = radii[k % radii.Length] };
            var body = four.Bake(recipe);

            Assert.True(body.State == BodyBakeState.Done, $"{recipe}: {body.State} at {body.Stage}");
            Assert.True(Bytes(one.Bake(recipe).Coarse).AsSpan().SequenceEqual(Bytes(body.Coarse)), $"{recipe}: other bits on other threads");
            var (low, high) = (float.MaxValue, float.MinValue);
            foreach (var height in body.Coarse!.Layer<float>("height").Values)
            {
                Assert.True(float.IsFinite(height), $"{recipe}: a height of {height}");
                (low, high) = (Math.Min(low, height), Math.Max(high, height));
            }

            Assert.True(low < -500 && high > 500 && Math.Max(-low, high) < recipe.Radius / 2, $"{recipe}: heights from {low} to {high} m");
        }
    }

    // What a game gets, on every machine.
    [Fact]
    public void Request_OnlyASeed_GivesThePinnedMaps()
    {
        using var pool = new GenerationPool();
        using var bakes = new BodyBakes(pool);
        var body = bakes.Request(new BodyRecipe { Seed = 1 });
        Eventually.Until(
            () =>
            {
                bakes.Integrate();
                return body.State != BodyBakeState.Baking;
            },
            "the body ends");

        Assert.Equal((64, 256), (body.Shape?.Grid.Size, body.Coarse?.Grid.Size));
        using var hash = new GoldenHash();
        hash.Add<byte>(Bytes(body.Shape)).Add<byte>(Bytes(body.Coarse));
        Assert.Equal("e6a901c4bbea25e48a6803b4b6b9101c", hash.ToString());
    }

    [Theory]
    [InlineData(BodyRecipe.MinRadius - 1, "half the radius")]
    [InlineData(BodyRecipe.MaxRadius * 2, "noise")]
    [InlineData(double.NaN, "half the radius")]
    public void Request_RadiusThatCannotWork_SaysWhy(double radius, string reason)
    {
        using var launch = new Launch(null, [new HeightStage()]);
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => launch.Bakes.Request(new BodyRecipe { Radius = radius }));
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }

    private FakeStage[] Plain() => [new("a", _ran), new("b", _ran), new("c", _ran)];

    private static byte[] Bytes(BodyMap? map)
    {
        var writer = new ArrayBufferWriter<byte>();
        BodyMap.Codec.Write(map!, writer);
        return writer.WrittenSpan.ToArray();
    }

    /// <summary>One start of a game: its pool, its cache in a folder that outlives it, and its bodies.</summary>
    private sealed class Launch : IDisposable
    {
        private readonly GenerationPool _pool;
        private readonly GenerationLane _placements;
        private readonly SemaphoreSlim _mayEnd = new(0);

        public Launch(string? folder, BodyStage[] stages, int threads = 2, int shape = 16, int coarse = 32)
        {
            _pool = new GenerationPool(new GenerationPoolOptions { Threads = threads, TeamThreads = threads, Priority = ThreadPriority.Normal });
            var cache = folder is null ? null : new AssetCache(new AssetCacheOptions { Directory = folder }, NullLogger.Instance, new FakeTimeProvider());
            _placements = _pool.AddLane(GenerationBand.Placement);
            Bakes = new BodyBakes(_pool, cache, NullLogger.Instance, time: null, stages, shape, coarse);
        }

        public BodyBakes Bakes { get; }

        // Placements fill every thread and always wait; one of them ends for each Integrate.
        public bool HasForest { get; init; }

        public BodyBake Bake(BodyRecipe recipe)
        {
            if (HasForest)
            {
                PlaceTrees();
                Eventually.Until(() => _pool.Stats.Running == _pool.Threads, "placements fill the pool");
            }

            var body = Bakes.Request(recipe);
            Until(() => body.State != BodyBakeState.Baking, "the body ends");
            return body;
        }

        public void Until(Func<bool> condition, string what) => Eventually.Until(
            () =>
            {
                if (HasForest)
                {
                    PlaceTrees();
                }

                Bakes.Integrate();
                return condition();
            },
            what);

        public void Dispose()
        {
            Bakes.Dispose();
            _mayEnd.Release(1_000);
            _pool.Dispose();
            _mayEnd.Dispose();
        }

        private void PlaceTrees()
        {
            while (_placements.TryTakeFinished(out var done, out _))
            {
                _placements.Release(done);
            }

            while (_pool.Stats.Queued < 8)
            {
                _placements.Enqueue(new Tree(_mayEnd), 0);
            }

            if (_mayEnd.CurrentCount == 0)
            {
                _mayEnd.Release();
            }
        }

        private sealed class Tree(SemaphoreSlim mayEnd) : IStreamingWork
        {
            public void Read() => mayEnd.Wait();

            public void Decode()
            {
            }

            public void Cancelled()
            {
            }
        }
    }

    private readonly record struct FakeParameters(Seed Seed, double Radius) : IRecipe
    {
        public void Write(ref RecipeWriter writer)
        {
            writer.Write(Seed);
            writer.Write(Radius);
        }
    }

    /// <summary>Adds up all it reads into a layer of its own, and notes each run.</summary>
    private sealed class FakeStage(string id, ConcurrentQueue<string> ran, int version = 1, bool readsCoarser = false) : BodyStage<FakeParameters>
    {
        public override string Id => id;

        public override int Version => version;

        public override bool ReadsCoarser => readsCoarser;

        public bool ReadsRadius { get; init; }

        // Runs inside the stage, before it makes anything.
        public Action<BodyGrid>? Before { get; set; }

        public Func<double, bool>? Fails { get; init; }

        protected override FakeParameters Read(BodyInput body) => new(body.Recipe.Seed, ReadsRadius ? body.Recipe.Radius : 0);

        protected override BodyMap Run(FakeParameters parameters, BodyStageInput input, GenContext context)
        {
            ran.Enqueue($"{id}{input.Grid.Size}");
            Before?.Invoke(input.Grid);
            context.PausePoint();
            if (Fails?.Invoke(parameters.Radius) == true)
            {
                throw new InvalidOperationException("A broken stage.");
            }

            var sum = new long[input.Grid.Count];
            context.For(sum.Length, 256, (from, to) =>
            {
                for (var cell = from; cell < to; cell++)
                {
                    sum[cell] = (long)parameters.Seed.At((ulong)cell).Value + (long)parameters.Radius + version;
                    foreach (var layer in input.Before.Layers)
                    {
                        sum[cell] = (sum[cell] * 31) + ((BodyLayer<long>)layer)[cell];
                    }

                    if (readsCoarser && input.Coarser is { } coarser)
                    {
                        sum[cell] ^= coarser.Layer<long>(id)[coarser.Grid.CellAt(input.Grid.Direction(cell))];
                    }
                }
            });
            return new BodyMap(input.Grid, [new BodyLayer<long>(id, sum)]);
        }
    }
}
