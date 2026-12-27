using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Brutal.Numerics;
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

        public Launch() => List = new BodyList(
            new BodyBakes(_pool, null, NullLogger.Instance, time: null, [new Ground(_stage)], 16, 64),
            new BodyRegions(_pool, null, NullLogger.Instance, time: null, [new RegionGround(_solve)]) { IsDrawn = true });

        public static ulong Broken => 404;

        public BodyList List { get; }

        public bool IsHeld => _holds!.IsHeld;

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

            return new BodyMap(input.Grid, [new BodyLayer<float>("height", height)]);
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
