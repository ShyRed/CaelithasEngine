using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Rails;
using CaelithasEngine.Universe.Surfaces;
using CaelithasEngine.Universe.Systems;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>
/// Bodies made to order, as a game uses them: added, replaced and removed while others go on, in a place that gives them
/// light, and made from the nearest values there are.
/// </summary>
public sealed class BodyListTests
{
    // A key holds what a stage reads and the key before it, so the first stage named here is the first made anew. Two hang
    // on more than they look: air and light decide whether there is a sea at all.
    [Theory]
    [InlineData("the sea it has anyway", null)]
    [InlineData("rain", "body-erosion")]
    [InlineData("mean", "body-climate")]
    [InlineData("contrast", "body-climate")]
    [InlineData("pressure", "body-climate")]
    [InlineData("mass", "body-climate")]
    [InlineData("tilt", "body-climate")]
    [InlineData("no air", "body-height")]
    [InlineData("no air, sea pinned", "body-climate")]
    [InlineData("sea", "body-height")]
    [InlineData("relief", "body-height")]
    [InlineData("belts", "body-height")]
    [InlineData("plates", "body-plates")]
    [InlineData("seed", "body-plates")]
    public void AChange_MakesNewOnlyTheStagesFromTheFirstThatReadsIt(string change, string? first)
    {
        var recipe = new BodyRecipe { Seed = 5, Orbit = new BodyOrbit() };
        var pinned = recipe with { OceanShare = 0.6 };
        var changed = change switch
        {
            "the sea it has anyway" => recipe with { OceanShare = recipe.Check().OceanShare },
            "rain" => recipe with { RainFactor = 2 },
            "mean" => recipe with { MeanTemperature = 300 },
            "contrast" => recipe with { TemperatureContrast = 2 },
            "pressure" => recipe with { Pressure = 0.8 },
            "mass" => recipe with { Mass = 5e24 },
            "tilt" => recipe with { Orbit = new BodyOrbit { Tilt = 1 } },
            "no air" => recipe with { Pressure = 0 },
            "no air, sea pinned" => pinned with { Pressure = 0 },
            "sea" => recipe with { OceanShare = 0.3 },
            "relief" => recipe with { Relief = 2 },
            "belts" => recipe with { Tectonics = new() { Strength = 2 } },
            "plates" => recipe with { Tectonics = new() { Plates = 9 } },
            _ => recipe with { Seed = 6 },
        };
        using var pool = Pool();
        using var bakes = new BodyBakes(pool);
        var (before, after) = (Keys(change == "no air, sea pinned" ? pinned : recipe), Keys(changed));
        var from = first is null ? before.Length : Array.FindIndex(before, step => step.Id == first);
        Assert.InRange(from, 0, before.Length);
        for (var k = 0; k < before.Length; k++)
        {
            Assert.True(before[k].Key == after[k].Key == k < from, $"{before[k].Id}");
        }

        // Of the small map: the coarse one has the same stages and parameters.
        (string Id, UInt128 Key)[] Keys(BodyRecipe of)
        {
            var bake = bakes.Request(of);
            var steps = bake.Steps.Take(bake.Stages / 2).Select(step => (step.Stage.Id, step.Key)).ToArray();
            bake.Cancel();
            return steps;
        }
    }

    // From the lowest to the highest ground of the bodies below at relief 1, by share of ocean and radius: once for all rows.
    private static readonly ConcurrentDictionary<(double, double), double> UsualHeights = new();

    // From a smooth ball to three times Earth's heights, with erosion: the sea has the share asked for, or the nearest there
    // is, and no fine ground crosses it on a body without land.
    [Theory]
    [InlineData(0, 0.4)]
    [InlineData(0, 1)]
    [InlineData(0.3, 0)]
    [InlineData(0.3, 0.6)]
    [InlineData(3, 0.6)]
    [InlineData(3, 1)]
    [InlineData(0.3, 1, 30_000)]
    [InlineData(3, 0, 30_000)]
    public void Relief_RaisesAndLowersAllGround_AndKeepsTheSea(double relief, double share, double radius = 6_371_000)
    {
        const int Size = 64;
        var recipe = new BodyRecipe { Seed = 3, Relief = relief, OceanShare = share, Radius = radius };
        var report = recipe.Check();
        var made = share is > 0 and < 1 && relief == 0 ? 0 : share;
        Assert.Equal((made, made == share ? CheckOutcome.Held : CheckOutcome.Unmet), (report.Made.OceanShare, report.Checks[(int)BodyConstraint.Shore].Outcome));

        var map = BodyBakes.BakeNow(recipe, Size, new GenScratch(1 << 20));
        var (low, high, sea) = Measure(map);
        Assert.Equal(made, sea, 0.02);

        // Heights stay below half the radius, so a small body bears less than it is asked to, and less than the usual.
        var bears = 0.45 * radius / 18_000;
        var times = Math.Min(relief, bears) / Math.Min(1, bears);
        var usual = relief == 0 ? 1 : UsualHeights.GetOrAdd((share, radius), _ =>
        {
            var (usualLow, usualHigh, _) = Measure(BodyBakes.BakeNow(recipe with { Relief = 1 }, Size, new GenScratch(1 << 20)));
            return usualHigh - usualLow;
        });
        Assert.InRange((high - low) / usual, 0.8 * times, (1.2 * times) + 1e-9);
        Assert.True(Math.Max(-low, high) < radius / 2);
        Assert.True(made is > 0 and < 1 || Math.Min(Math.Abs(low), Math.Abs(high)) > 500, $"Ground from {low} to {high} m comes near the sea's level.");

        var ground = new CoarseSurface(recipe, map);
        Assert.True(double.IsFinite(ground.LevelError(0)));
        for (var n = 0UL; made is 0 or 1 && n < 4_000; n++)
        {
            var direction = CubeSphere.LatticeDirection(new NodeId((int)(n % 6), 0, 0, 0), (int)(recipe.Seed.At(2 * n).Value % 1_024), (int)(recipe.Seed.At((2 * n) + 1).Value % 1_024), 1_024);
            var height = ground.Sample(direction).Height;
            if (made == 0 ? !(height > 0) : !(height < 0))
            {
                Assert.Fail($"{height} m at {direction}");
            }
        }

        static (double Low, double High, double Sea) Measure(BodyMap map)
        {
            var (heights, below, all) = (map.Layer<float>("height"), 0L, 0L);
            var (low, high) = (double.MaxValue, double.MinValue);
            for (var cell = 0; cell < map.Grid.Count; cell++)
            {
                Assert.True(float.IsFinite(heights[cell]));
                (low, high) = (Math.Min(low, heights[cell]), Math.Max(high, heights[cell]));
                all += map.Grid.Area(cell);
                below += heights[cell] < 0 ? map.Grid.Area(cell) : 0;
            }

            return (low, high, (double)below / all);
        }
    }

    // Bodies share nothing but the work on what is alike: of two twins in content, asked for in other words, each has its own
    // ground, and one's solve serves both. A replacement waits for its first shape and takes over the frames, and one that is
    // called off or fails changes nothing.
    [Fact]
    public void Bodies_ComeAndGo_WithoutDisturbingEachOther()
    {
        using var launch = new Launch();
        var frames = new ReferenceFrames();
        var system = System(frames);
        var place = new BodyPlace { Frames = frames, Around = system, Orbit = Orbit.Physical(1e30, 1e24, 1.5e11, default), Spin = Day, Seasons = new BodyOrbit { Light = 900 } };
        var recipe = new BodyRecipe { Seed = 5 };
        var body = launch.List.Add(recipe, place);
        var (one, twin) = (launch.List.Add(recipe with { Seed = 6 }), launch.List.Add(recipe with { Seed = 6, OceanShare = 0.7 }));
        Assert.Equal((3, 900.0, recipe), (launch.List.Count, body.Bake!.Recipe.Orbit!.Value.Light, body.Recipe));
        launch.Until(() => body.Ground?.Drawn is not null && one.Ground?.Drawn is not null && twin.Ground?.Drawn is not null, "three bodies");
        Assert.NotSame(one.Ground, twin.Ground);

        var node = CubeSphere.NodeAt(new double3(0, 0, 1), twin.Ground!.CoarsestLevel + 1);
        using (launch.Hold(inARegion: true))
        {
            launch.Until(() => !IsThere(one.Ground!, node) && !IsThere(twin.Ground, node) && launch.IsHeld, "a solve for both");
            launch.List.Remove(one);
            launch.Release();
        }

        Assert.True(one is { IsRemoved: true, Ground: null, Bake: null });
        launch.Until(() => IsThere(twin.Ground, node), "the twin's ground");

        // It has moved when its orbit says so, and its frames outlive it.
        var later = new UniverseTime(5_000_000_000_000);
        launch.List.MoveTo(later);
        frames.Update(later);
        Assert.Equal(place.Orbit.PositionAt(later), frames.Convert(new UniversePosition(body.Frame, default), system).Offset);
        var moon = frames.Add(FrameKind.BodyInertial, body.InertialFrame, FramePlacement.At(new double3(4e8, 0, 0)));

        var calledOff = launch.List.Replace(body, recipe with { Seed = 7 });
        var broken = launch.List.Replace(calledOff, recipe with { Seed = Launch.Broken });
        Assert.True(calledOff.IsRemoved);
        Assert.Same(broken, body.Replacement);
        launch.Until(() => body.Replacement is null, "the broken one to fail");
        Assert.True(broken.IsRemoved && !body.IsRemoved);

        using (launch.Hold())
        {
            var next = launch.List.Replace(body, recipe with { Seed = 8 });
            launch.Until(() => launch.IsHeld, "its first stage");
            Assert.Same(body, launch.List[0]);
            launch.Release();
            launch.Until(() => launch.List[0] == next, "it to take the other's place");
            Assert.True(body.IsRemoved);
            Assert.Equal((2, 900.0), (launch.List.Count, next.Bake!.Recipe.Orbit!.Value.Light));
            body = next;
        }

        Assert.Contains($"{moon}", Assert.Throws<ArgumentException>(() => launch.List.Remove(body)).Message, StringComparison.Ordinal);
        Assert.Same(body, launch.List[0]);

        // A game may take a whole Star System down first.
        frames.Remove(moon, body.Frame, body.InertialFrame, system);
        launch.List.MoveTo(default);
        launch.List.Remove(body);
        Assert.Throws<ArgumentException>(() => launch.List.Remove(body));
        Assert.Throws<ArgumentException>(() => launch.List.Add(recipe, place));
        Assert.Same(twin, Assert.Single(launch.List));
        launch.List.Dispose();
        Assert.True(twin.IsRemoved);

        static bool IsThere(BodyGround ground, NodeId wanted)
        {
            ground.Want([new GroundWant(wanted, 1)]);
            return ground.StateOf(wanted) == GroundState.Exact;
        }
    }

    // Removed while its Bake runs, or while a region is solved: the work ends at its next pause point, no result comes for a
    // body that isn't there, and nothing of it is left. Calls that take nothing in allocate nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARemovedBody_StopsWhatIsMadeForIt_AndLeavesNothing(bool inARegion)
    {
        using var launch = new Launch();
        var stays = launch.List.Add(new BodyRecipe { Seed = 5 });
        launch.Until(() => stays.Ground is { IsLaidOut: true }, "the body that stays, with nothing left to lay out");
        using var hold = launch.Hold(inARegion);
        var gone = Remove(launch, inARegion);
        launch.Until(() => !launch.IsHeld, "the work to stop");
        for (var n = 0; n < 50; n++)
        {
            launch.List.Integrate();
        }

        Eventually.Until(
            () =>
            {
                launch.List.Integrate();
                GC.Collect();
                return gone.All(reference => !reference.TryGetTarget(out _));
            },
            "its memory to be free");
        Assert.Equal((1, BodyBakeState.Done), (launch.List.Count, stays.Bake!.State));
        Allocations.AssertNone(launch.List.Integrate);
    }

    // Kept apart, so that nothing on the test's stack holds the body.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<object>[] Remove(Launch launch, bool inARegion)
    {
        var body = launch.List.Add(new BodyRecipe { Seed = 9 });
        var seen = new List<object> { body };
        if (inARegion)
        {
            launch.Until(() => body.Ground is not null, "its ground");
            var node = CubeSphere.NodeAt(new double3(0, 0, 1), body.Ground!.CoarsestLevel + 1);
            launch.Until(
                () =>
                {
                    body.Ground.Want([new GroundWant(node, 1)]);
                    return launch.IsHeld;
                },
                "a region to be solved");
            seen.AddRange([body.Ground, body.Bake!.Coarse!]);
        }
        else
        {
            launch.Until(() => launch.IsHeld, "a stage to run");
        }

        launch.List.Remove(body);
        return [.. seen.Select(what => new WeakReference<object>(what))];
    }

    // A tour: each body is landed on, then left. The memory of all together stays under the budget, their share of the Asset Cache
    // too, and those left come back with the bits they had: the last of them from the cache if there is one, the first made again
    // as its entries have gone. A server that only stands on the ground and a client that draws it too get the same.
    [Theory]
    [InlineData(16, true)]
    [InlineData(16, false)]
    [InlineData(200, true, Traits = ["Category", "Slow"])]
    public void ATourOfManyBodies_StaysInItsBudgets_AndThoseLeftComeBackWithTheSameBits(int count, bool isCached)
    {
        var hashes = new List<string>();
        foreach (var isDrawn in new[] { true, false })
        {
            using var folder = new TemporaryFolder();
            var time = new FakeTimeProvider();
            var cache = isCached ? new AssetCache(new AssetCacheOptions { Directory = folder.Path, BodyBytes = 1_500_000 }, NullLogger.Instance, time) : null;
            using var launch = new Launch(cache, time, isDrawn);
            launch.List.MemoryBytes = 6_000_000;
            var bodies = new List<Body>();
            for (var k = 0; k < count; k++)
            {
                bodies.Add(launch.List.Add(new BodyRecipe { Seed = Seed.From(1_000 + (ulong)k) }));
                hashes.Add(Land(launch, bodies[k]));
                time.Advance(TimeSpan.FromSeconds(6));
                launch.Until(() => launch.List.UsedBytes <= launch.List.MemoryBytes, "what nobody wants to go");
                Assert.True(cache is null || new DirectoryInfo(folder.Combine("bodies")).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length) <= 1_500_000);
            }

            // Those left keep the heights of their first shape, and the last one all it had.
            Assert.All(bodies, body => Assert.NotNull(body.Bake!.Shape));
            Assert.Equal((BodyBakeState.Resting, null, BodyBakeState.Done), (bodies[0].Bake!.State, bodies[0].Ground, bodies[^1].Bake!.State));
            Assert.Equal(["height"], Layers(bodies[0].Bake!.Shape));
            Assert.Equal(["height", "other"], Layers(bodies[^1].Bake!.Shape));

            var last = bodies.FindLastIndex(body => body.Bake!.State == BodyBakeState.Resting);
            Assert.Equal(hashes[^(count - last)], Land(launch, bodies[last]));
            Assert.All(bodies[last].Bake!.Runs, run => Assert.Equal(isCached, run.Run.IsFromCache));
            Assert.Equal(hashes[^count], Land(launch, bodies[0]));
            Assert.All(bodies[0].Bake!.Runs, run => Assert.False(run.Run.IsFromCache));
            Assert.Equal(["height", "other"], Layers(bodies[0].Bake!.Coarse));
        }

        // By body, for whom it draws and for whom it doesn't.
        Assert.Equal(hashes[..count], hashes[count..]);
        Assert.Equal(count, hashes.Distinct().Count());

        static string[] Layers(BodyMap? map) => [.. map!.Layers.Select(layer => layer.Name)];
    }

    // A second launch, whose cache holds every body of the first: they come all at once, and nobody wants any of them. So all but
    // what fits goes at once, and the one that is wanted stays.
    [Fact]
    public void ManyBodiesFromTheCacheAtOnce_StayInTheMemoryBudget()
    {
        using var folder = new TemporaryFolder();
        var time = new FakeTimeProvider();
        var recipes = Enumerable.Range(0, 30).Select(k => new BodyRecipe { Seed = Seed.From(4_000 + (ulong)k) }).ToArray();
        foreach (var isSecond in new[] { false, true })
        {
            var cache = new AssetCache(new AssetCacheOptions { Directory = folder.Path }, NullLogger.Instance, time);
            using var launch = new Launch(cache, time);
            launch.List.MemoryBytes = 6_000_000;
            var bodies = Array.ConvertAll(recipes, recipe => launch.List.Add(recipe));
            launch.Until(
                () =>
                {
                    launch.List.Want(bodies[3]);
                    Assert.InRange(launch.List.UsedBytes, 0, launch.List.MemoryBytes);
                    return bodies.All(body => body.Bake!.State is BodyBakeState.Done or BodyBakeState.Resting) && bodies[3].Ground is not null;
                },
                "every body to be made or read");
            Assert.InRange(bodies.Count(body => body.Bake!.State == BodyBakeState.Resting), 1, 29);
            Assert.Equal(BodyBakeState.Done, bodies[3].Bake!.State);
            Assert.Equal(isSecond, bodies[3].Bake!.Runs.All(run => run.Run.IsFromCache));

            // Room for one body alone: another that somebody waits for arrives and stays all the same.
            launch.List.MemoryBytes = 1_600_000;
            launch.Until(
                () =>
                {
                    launch.List.Want(bodies[3]);
                    launch.List.Want(bodies[20]);
                    return bodies[20].Ground?.Drawn is not null;
                },
                "the second body");
            Assert.Equal((BodyBakeState.Done, BodyBakeState.Done), (bodies[3].Bake!.State, bodies[20].Bake!.State));
        }
    }

    // Everybody's body is wanted: nothing of it goes, whatever the budget, for those too who only read the ground they have. Once
    // they leave, only what fits stays.
    [Theory]
    [InlineData(32, 32)]
    [InlineData(1, 100)]
    public void WhatPlayersStandOn_Stays_UntilTheyLeave(int count, int players)
    {
        var time = new FakeTimeProvider();
        using var launch = new Launch(cache: null, time, isDrawn: false);
        launch.List.MemoryBytes = 5_000_000;
        var bodies = Enumerable.Range(0, count).Select(k => launch.List.Add(new BodyRecipe { Seed = Seed.From(2_000 + (ulong)k) })).ToArray();
        launch.Until(
            () =>
            {
                Array.ForEach(bodies, launch.List.Want);
                return bodies.All(body => body.Ground is not null);
            },
            "every body's ground");
        var level = bodies[0].Ground!.CoarsestLevel + 1;
        var places = Enumerable.Range(0, players).Select(k => (Body: bodies[k % count], Node: CubeSphere.NodeAt(new double3(Math.Sin(k * 2.4), Math.Cos(k * 2.4), ((2 * k) + 1.0) / players - 1), level))).ToArray();
        launch.Until(() => Stand() && places.All(place => place.Body.Ground!.StateOf(place.Node) == GroundState.Exact), "ground under every player");
        for (var n = 0; n < 100; n++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
            if (n < 50)
            {
                Stand();
            }
            else
            {
                Assert.All(places, place => Assert.True(place.Body.Ground!.TryGround(place.Node, out _)));
            }

            launch.List.Integrate();
        }

        Assert.All(places, place => Assert.Equal(GroundState.Exact, place.Body.Ground!.StateOf(place.Node)));
        time.Advance(TimeSpan.FromSeconds(6));
        launch.Until(() => launch.List.UsedBytes <= launch.List.MemoryBytes, "the bodies they left to go");

        bool Stand()
        {
            foreach (var body in places.GroupBy(place => place.Body))
            {
                body.Key.Ground!.Want([.. body.Select(place => new GroundWant(place.Node, 1))]);
            }

            return true;
        }
    }

    // Twenty guesses wait for their Bakes when somebody lands on another body: its first stage is the next that begins.
    [Fact]
    public void ALanding_OvertakesTwentyGuesses()
    {
        using var launch = new Launch();
        using var hold = launch.Hold();
        for (var k = 0; k < 20; k++)
        {
            launch.List.Add(new BodyRecipe { Seed = Seed.From(3_000 + (ulong)k) });
        }

        launch.Until(() => launch.IsHeld, "a guess to be made");
        var begun = launch.Begun.Count;
        var landing = launch.List.Add(new BodyRecipe { Seed = 7 }, priority: 10);
        launch.Release();
        launch.Until(() => landing.Bake!.State == BodyBakeState.Done, "the map to land on");
        Assert.InRange(begun, 1, 3);
        Assert.Equal(landing.Bake!.Recipe.Seed, launch.Begun.ElementAt(begun));
    }

    // Brings a body back if it rests, waits for exact ground in one place of it, and gives what stands for its bits.
    private static string Land(Launch launch, Body body)
    {
        ISurface? ground = null;
        var node = default(NodeId);
        launch.Until(
            () =>
            {
                launch.List.Want(body);
                if (body.Ground is not { } exact)
                {
                    return false;
                }

                node = CubeSphere.NodeAt(new double3(0.2, 0.3, 1), exact.CoarsestLevel + 2);
                exact.Want([new GroundWant(node, 1)]);
                return exact.TryGround(node, out ground);
            },
            "exact ground");
        var chunk = new SurfaceChunk();
        ground!.Build(node, chunk);
        using var hash = new GoldenHash();
        return hash.Add<double3>(chunk.Points).ToString();
    }

    // The app takes finished bodies in by itself, on a server at each Tick, and on a body of a generated Star System the light is
    // the star's.
    [Fact]
    public void AnApp_TakesFinishedBodiesInByItself()
    {
        var error = Assert.Throws<InvalidOperationException>(() => EngineApp.CreateBuilder([]).UseBodies().Build());
        Assert.Contains("UseAuthority()", error.Message, StringComparison.Ordinal);

        using var host = TestHost.Start(builder => builder.UseBodies());
        var system = new StarSystemGenerator().Generate(new StarSystemRecipe(5, new StarId(default, 1), new SystemBrief { HabitableHome = true }), new GenContext(new GenScratch(0)));
        var frames = new ReferenceFrames();
        var place = BodyPlace.Of(system, system.Home, frames, System(frames));
        var body = host.Game.Bodies.Add(new BodyRecipe { Seed = 5, Tectonics = new() { Style = TectonicStyle.None } }, place);
        Assert.Equal(BodyOrbit.Of(system, system.Home), body.Bake!.Recipe.Orbit);
        Assert.Equal(place.Orbit.PositionAt(default), frames.Convert(new UniversePosition(body.Frame, default), place.Around).Offset);
        Eventually.Until(
            () =>
            {
                host.Advance(TimeSpan.FromMilliseconds(50));
                return body.Bake!.Shape is not null;
            },
            "the body's shape");
    }

    private static readonly Spin Day = new(doubleQuat.Identity, 86_400_000_000, default, 0);

    private static GenerationPool Pool() => new(new GenerationPoolOptions { Threads = 3, TeamThreads = 3, Priority = ThreadPriority.Normal });

    private static FrameId System(ReferenceFrames frames) =>
        frames.Add(FrameKind.StarSystem, frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default)), FramePlacement.InSector(default, default));

    // A list whose stages are quick, can be held in the middle, and break for one Seed.
    private sealed class Launch : IDisposable
    {
        private readonly GenerationPool _pool = Pool();
        private readonly Holder _stage = new();
        private readonly Holder _solve = new();
        private Holder? _holds;

        public Launch(AssetCache? cache = null, TimeProvider? time = null, bool isDrawn = true) => List = new BodyList(
            new BodyBakes(_pool, cache, NullLogger.Instance, time, [new Ground(_stage)], 16, 64),
            new BodyRegions(_pool, cache, NullLogger.Instance, time, [new RegionGround(_solve)]) { IsDrawn = isDrawn }, time);

        public static ulong Broken => 404;

        public BodyList List { get; }

        public bool IsHeld => _holds!.IsHeld;

        // The Seeds of the bodies whose stages began, in order.
        public ConcurrentQueue<Seed> Begun => _stage.Begun;

        // Whatever begins from now on waits, at a pause point.
        public Opens Hold(bool inARegion = false)
        {
            _holds = inARegion ? _solve : _stage;
            _holds.Gate.Reset();
            return new Opens(_holds);
        }

        public void Release() => _holds!.Gate.Set();

        public void Until(Func<bool> condition, string what) => Eventually.Until(
            () =>
            {
                List.Integrate();
                return condition();
            },
            what);

        public void Dispose()
        {
            _stage.Gate.Set();
            _solve.Gate.Set();
            List.Dispose();
            _pool.Dispose();
        }
    }

    private sealed class Opens(Holder holder) : IDisposable
    {
        public void Dispose() => holder.Gate.Set();
    }

    private sealed class Holder
    {
        private int _held;

        public ManualResetEventSlim Gate { get; } = new(initialState: true);

        public bool IsHeld => Volatile.Read(ref _held) > 0;

        public ConcurrentQueue<Seed> Begun { get; } = new();

        public void Wait(GenContext context)
        {
            if (Gate.IsSet)
            {
                return;
            }

            Interlocked.Increment(ref _held);
            try
            {
                while (!Gate.IsSet)
                {
                    context.PausePoint();
                    Thread.Yield();
                }
            }
            finally
            {
                Interlocked.Decrement(ref _held);
            }
        }
    }

    private readonly record struct Reads(Seed Seed) : IRecipe
    {
        public void Write(ref RecipeWriter writer) => writer.Write(Seed);
    }

    private sealed class Ground(Holder holder) : BodyStage<Reads>
    {
        public override string Id => "fake-ground";

        public override int Version => 1;

        protected override Reads Read(BodyInput body) => new(body.Recipe.Seed);

        protected override BodyMap Run(Reads parameters, BodyStageInput input, GenContext context)
        {
            holder.Begun.Enqueue(parameters.Seed);
            holder.Wait(context);
            if (parameters.Seed == new Seed(Launch.Broken))
            {
                throw new InvalidOperationException("A broken stage.");
            }

            var height = new float[input.Grid.Count];
            for (var cell = 0; cell < height.Length; cell++)
            {
                height[cell] = (float)(parameters.Seed.At((ulong)cell).ToUnitDouble() * 1_000) - 700;
            }

            return new BodyMap(input.Grid, [new BodyLayer<float>("height", height), new BodyLayer<byte>("other", new byte[height.Length])]);
        }
    }

    private sealed class RegionGround(Holder holder) : RegionStage<Reads>
    {
        public override string Id => "fake-region";

        public override int Version => 1;

        protected override Reads Read(BodyInput body) => new(body.Recipe.Seed);

        protected override ChangeLimit Limit(Reads parameters) => default;

        protected override BodyMap Run(Reads parameters, RegionStageInput input, GenContext context)
        {
            holder.Wait(context);
            return new BodyMap(input.Grid, [new BodyLayer<float>("height", new float[input.Grid.Count])]);
        }
    }
}
