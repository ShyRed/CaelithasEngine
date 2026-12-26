using System.Collections.Concurrent;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>
/// Exact ground, a Bake Region at a time, as a game or a server gets it: the same bits whatever was asked for first and on
/// any number of threads, neighbours equal to the bit where they meet, sound for drawing and standing on, back from the
/// Asset Cache without a run, never a hole when something fails, and nothing made that nobody wants any more.
/// </summary>
[Collection(SerialTests.Name)]
public sealed class BodyRegionsTests : IDisposable
{
    // Two regions along a face's edge: each lies at a cube corner and has eight neighbours or seven, over two cube edges.
    private const int Coarse = 64;

    private static readonly BodyRecipe Earth = new() { Seed = 47 };

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    // Three regions around a cube corner and those beside them, in several orders, on one thread and on four. Their solves
    // differ, as erosion's will, or a wrong mixture would go unseen.
    [Fact]
    public void Ground_InAnyOrderOfVisits_OnAnyThreads_HasThePinnedBits()
    {
        var map = Map(Earth);
        int[] regions = [0, 1, 2, 3, 5, 9, 17];
        var hashes = new List<string>();
        for (var order = 0; order < 4; order++)
        {
            using var launch = new Launch(threads: order % 2 == 0 ? 4 : 1, stages: [new RegionHeightStage(), new FakeStage { Adds = (region, cell) => (region * 37 % 101) + (cell % 5) }]);
            var ground = launch.Regions.Of(Earth, map, 1);
            var shuffled = regions.OrderBy(region => Seed.From((ulong)order).At((ulong)region).Value).ToArray();
            foreach (var part in order < 2 ? shuffled.Chunk(1) : [shuffled])
            {
                launch.UntilExact(ground, [.. part.Select(region => ground.Cut.NodeOf(region))]);
            }

            using var hash = new GoldenHash();
            var chunk = new SurfaceChunk();
            foreach (var region in regions)
            {
                var top = ground.Cut.NodeOf(region);
                foreach (var node in (NodeId[])[top, top.Child(0).Child(0).Child(0), top.Child(3).Child(3), top.Child(1).Child(2).Child(1).Child(2).Child(0)])
                {
                    Assert.True(ground.TryGround(node, out var surface));
                    surface.Build(node, chunk);
                    var (bounds, estimate) = (surface.Bounds(node), surface.Estimate(node));
                    hash.Add<float>(chunk.Heights).Add<uint>(chunk.Normals).Add<double3>(chunk.Points)
                        .Add(bounds.Min).Add(bounds.Max).Add(estimate.MeanHeight).Add(estimate.WaterFraction).Add(surface.LevelError(node.Level));
                }
            }

            hashes.Add(hash.ToString());
        }

        Assert.All(hashes, hash => Assert.Equal("68e27e0a1c4768f1d021bae106198498", hash));
    }

    // Solves that differ, as erosion's will: a Surface Chunk on one side of a region's edge has its neighbour's points,
    // heights and normals wherever the two share one, inside a face, across a cube edge and at a corner.
    [Fact]
    public void Ground_AcrossAnEdge_EqualsItsNeighboursToTheBit_ThoughTheirSolvesDiffer()
    {
        using var launch = new Launch(stages: [new RegionHeightStage(), new FakeStage { Adds = (region, cell) => 40 * MathF.Sin((region * 1.7f) + (cell * 0.01f)) }]);
        var ground = launch.Regions.Of(Earth, Map(Earth), 1);
        var regions = Enumerable.Range(0, ground.Cut.Count).ToArray();
        launch.UntilExact(ground, [.. regions.Select(ground.Cut.NodeOf)]);

        var shared = 0;
        var seen = new Dictionary<double3, (float Height, uint Normal, double3 Point)>();
        var chunk = new SurfaceChunk();
        foreach (var node in regions.Select(ground.Cut.NodeOf).SelectMany(top => (NodeId[])[top, .. Enumerable.Range(0, 4).Select(k => Corner(top, k, 5))]))
        {
            Assert.True(ground.TryGround(node, out var surface));
            surface.Build(node, chunk);
            for (var n = 0; n < 4 * SurfaceChunk.Quads; n++)
            {
                var (side, at) = (n / SurfaceChunk.Quads, n % SurfaceChunk.Quads);
                var (i, j) = side switch { 0 => (at, 0), 1 => (SurfaceChunk.Quads, at), 2 => (SurfaceChunk.Quads - at, SurfaceChunk.Quads), _ => (0, SurfaceChunk.Quads - at) };
                var index = SurfaceChunk.IndexOf(i, j);
                var here = (chunk.Heights[index], chunk.Normals[index], chunk.Points[index]);
                var direction = CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads);
                Assert.Equal(here.Item1, (float)surface.Sample(direction).Height);
                if (!seen.TryAdd(direction, here))
                {
                    shared++;
                    Assert.Equal(seen[direction], here);
                }
            }
        }

        Assert.True(shared > 3_000, $"{shared} shared points");
    }

    // What drawing and collision rely on, for Nodes of a region down to the finest: samples in the Node's bounds, drawn
    // triangles within the level's error, which is the same for every region. On bodies whose noise ends early too.
    [Theory]
    [InlineData(6_371_000, 1.1)]
    [InlineData(200_000, 1.4)]
    [InlineData(BodyRecipe.MinRadius, 1.8)]
    public void Ground_OfAnyRegion_LiesInItsBounds_AndItsTrianglesWithinTheLevelsError(double radius, double mostNodes)
    {
        var recipe = Earth with { Radius = radius };
        var map = Map(recipe);
        using var launch = new Launch();
        var ground = launch.Regions.Of(recipe, map, 1);
        launch.UntilExact(ground, ground.Cut.NodeOf(0), ground.Cut.NodeOf(13));
        var random = new Random(5);
        var chunk = new SurfaceChunk();
        var closest = 0.0;
        for (var n = 0; n < 100; n++)
        {
            var node = ground.Cut.NodeOf(n % 2 == 0 ? 0 : 13);
            var towards = random.Next(4);
            for (var depth = random.Next(0, 22); depth > 0; depth--)
            {
                node = node.Child(n % 3 == 0 ? towards : random.Next(4));
            }

            Assert.True(ground.TryGround(node, out var surface));
            surface.Build(node, chunk);
            var bounds = surface.Bounds(node);
            var points = chunk.Points;
            var scale = 1.0 / ((long)SurfaceChunk.Quads << node.Level);
            for (var m = 0; m < 200; m++)
            {
                var (i, j) = (random.Next(SurfaceChunk.Quads), random.Next(SurfaceChunk.Quads));
                Assert.InRange(chunk.Heights[SurfaceChunk.IndexOf(i, j)], bounds.Min, bounds.Max);
                var (u, v) = (random.NextDouble(), random.NextDouble());
                var corner = u >= v ? points[SurfaceChunk.IndexOf(i + 1, j)] : points[SurfaceChunk.IndexOf(i, j + 1)];
                var drawn = (points[SurfaceChunk.IndexOf(i, j)] * (1 - Math.Max(u, v))) + (corner * Math.Abs(u - v)) + (points[SurfaceChunk.IndexOf(i + 1, j + 1)] * Math.Min(u, v));
                var direction = CubeSphere.Direction(node.Face, (((long)node.X * SurfaceChunk.Quads) + i + u) * scale, (((long)node.Y * SurfaceChunk.Quads) + j + v) * scale);
                var off = double3.Distance(drawn, direction * (radius + surface.Sample(direction).Height));
                closest = Math.Max(closest, off / surface.LevelError(node.Level));
                Assert.True(off <= surface.LevelError(node.Level), $"{node}: {off:G4} m off, over {surface.LevelError(node.Level):G4} m");
            }
        }

        // Its small hills are coarse ground's, so they stay where they are when it takes that one's place.
        var coarse = new CoarseSurface(recipe, map);
        Assert.True(ground.TryGround(ground.Cut.NodeOf(0), out var exact));
        var (both, first, second) = (0.0, 0.0, 0.0);
        for (var n = 0; n < 2_000; n++)
        {
            var place = CubeSphere.Direction(0, 0.05 + (0.4 * random.NextDouble()), 0.05 + (0.4 * random.NextDouble()));
            var step = new double3(0, 1, 0) * (150 / radius);
            var (a, b) = (Bend(coarse, place, step), Bend(exact, place, step));
            (both, first, second) = (both + (a * b), first + (a * a), second + (b * b));
        }

        Assert.InRange(both / Math.Sqrt(first * second), 0.98, 1);

        // On Earth's size it asks for as many Nodes as coarse ground, whose noise decides there. Small bodies are steep beside
        // their size, so there the map decides, and joining it from finer cells is given room.
        var (few, many) = (0, 0);
        for (var n = 0; n < 8; n++)
        {
            var up = CubeSphere.Direction(n % 6, random.NextDouble(), random.NextDouble());
            var view = DetailView.Perspective(up * (radius + coarse.Sample(up).Height + 1.7), 1080, 1.13, 8, 20, 17);
            few += new DetailSelector(16_384).Select(coarse, view).Length;
            many += new DetailSelector(16_384).Select(new WithErrors(coarse, exact), view).Length;
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"Nodes: {many / 8} with exact ground's errors, {few / 8} with coarse ground's; a drawn point came to {closest:P0} of the error");
        Assert.InRange((double)many / few, 1, mostNodes);

        static double Bend(ISurface surface, double3 place, double3 step) => surface.Sample(Unit(place - step)).Height - (2 * surface.Sample(place).Height) + surface.Sample(Unit(place + step)).Height;

        static double3 Unit(double3 v) => v / v.Length();
    }

    // A later launch reads all solves back; a changed stage makes them again; and either way the ground is the same or new
    // as it should be.
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void Want_InALaterLaunch_ReadsTheSolvesBack_UnlessAStageChanged(int version, bool anew)
    {
        var map = Map(Earth);
        var first = new FakeStage();
        float[] heights;
        using (var launch = new Launch(_folder.Path, stages: [new RegionHeightStage(), first]))
        {
            heights = Heights(launch, map);
        }

        Assert.Equal(8, first.Ran.Count);
        var again = new FakeStage(version);
        using var later = new Launch(_folder.Path, stages: [new RegionHeightStage(), again]);
        Assert.Equal(heights, Heights(later, map));
        Assert.Equal(anew ? first.Ran.Count : 0, again.Ran.Count);

        static float[] Heights(Launch launch, BodyMap map)
        {
            var ground = launch.Regions.Of(Earth, map, 1);
            var node = ground.Cut.NodeOf(0);
            launch.UntilExact(ground, node);
            Assert.True(ground.TryGround(node, out var surface));
            var chunk = new SurfaceChunk();
            surface.Build(node, chunk);
            return chunk.Heights.ToArray();
        }
    }

    // A stage that fails for one region leaves the plain ground there, the same on every machine, and nobody waits. When even
    // the plain ground can't be made, the places that need it say so, and the others don't suffer.
    [Fact]
    public void Ground_WhoseSolveFails_IsPlainGround_OrSaysThatItCantBeMade()
    {
        var map = Map(Earth);
        using var plain = new Launch();
        using var broken = new Launch(stages: [new RegionHeightStage(), new FakeStage { Fails = _ => true, Adds = (_, _) => 1_000 }]);
        using var hopeless = new Launch(stages: [new FakeStage { Fails = region => region == 1, IsFirst = true }]);
        var chunks = new[] { new SurfaceChunk(), new SurfaceChunk() };
        foreach (var (launch, k) in ((Launch, int)[])[(plain, 0), (broken, 1)])
        {
            var ground = launch.Regions.Of(Earth, map, 1);
            var node = ground.Cut.NodeOf(0);
            launch.UntilExact(ground, node);
            Assert.True(ground.TryGround(node, out var surface));
            surface.Build(node, chunks[k]);
        }

        Assert.Equal(chunks[0].Heights.ToArray(), chunks[1].Heights.ToArray());

        var stuck = hopeless.Regions.Of(Earth, map, 1);
        var top = stuck.Cut.NodeOf(0);
        var (inside, beside) = (Middle(top), Corner(top, 1, 5));
        hopeless.Until(() => stuck.StateOf(beside) == GroundState.Failed && stuck.StateOf(inside) == GroundState.Exact, "both end", stuck, inside, beside);
        Assert.False(stuck.TryGround(beside, out _));
        Assert.Equal(GroundState.Missing, stuck.StateOf(new NodeId(0, 0, 0, 0)));
    }

    // A landing goes ahead of another body's Bake, whatever priority the game gave that, and the Bake goes on afterwards.
    [Fact]
    public void Want_BesideAnotherBodysBake_IsMadeFirst()
    {
        using var launch = new Launch(threads: 2);
        using var mayEnd = new ManualResetEventSlim();
        var baking = new ManualResetEventSlim();
        using var bakes = new BodyBakes(launch.Pool, cache: null, NullLogger.Instance, time: null, [new EndlessStage(baking, mayEnd)], 16, 32);
        var bake = bakes.Request(Earth with { Seed = 9 }, priority: 1e9f);
        Eventually.Until(() => baking.IsSet, "the Bake runs");

        var ground = launch.Regions.Of(Earth, Map(Earth), 1);
        launch.UntilExact(ground, Middle(ground.Cut.NodeOf(0)));

        Assert.Equal(BodyBakeState.Baking, bake.State);
        mayEnd.Set();
        Eventually.Until(
            () =>
            {
                bakes.Integrate();
                return bake.State != BodyBakeState.Baking;
            },
            "the Bake ends");
        Assert.Equal(BodyBakeState.Done, bake.State);
        baking.Dispose();
    }

    // Somebody paces over a border: nothing is thrown away. Somebody leaves: what was being made stops, solves go as soon as
    // their regions have what is wanted, and of the regions only the last few stay.
    [Fact]
    public void Ground_NobodyWantsAnyMore_StopsBeingMade_AndTheOldestGoes()
    {
        var time = new FakeTimeProvider();
        using var gate = new ManualResetEventSlim();
        var stage = new FakeStage { Before = context => WaitFor(gate, context) };
        using var launch = new Launch(stages: [new RegionHeightStage(), stage], time: time, kept: 2);
        var ground = launch.Regions.Of(Earth, Map(Earth), 1);
        var here = Middle(ground.Cut.NodeOf(0));
        var there = Middle(ground.Cut.NodeOf(3));
        for (var n = 0; n < 6; n++)
        {
            time.Advance(TimeSpan.FromSeconds(2));
            var place = n % 2 == 0 ? here : there;
            launch.Until(() => !stage.Ran.IsEmpty, "a solve runs", ground, place);
        }

        gate.Set();
        launch.UntilExact(ground, here, there);
        Assert.Equal([0, 3], stage.Ran.Order());

        gate.Reset();
        var away = Middle(ground.Cut.NodeOf(12));
        launch.Until(() => stage.Ran.Count == 3, "another solve runs", ground, away);
        time.Advance(TimeSpan.FromSeconds(6));
        launch.Until(() => launch.Pool.Stats.Running == 0 && launch.Pool.Stats.Queued == 0, "that solve stops");
        Assert.Equal(GroundState.Missing, ground.StateOf(away));
        gate.Set();

        foreach (var region in (int[])[0, 3, 5, 9])
        {
            launch.UntilExact(ground, Middle(ground.Cut.NodeOf(region)));
            time.Advance(TimeSpan.FromSeconds(6));
            launch.Regions.Integrate();
        }

        Assert.Equal((2, 0), (ground.RegionsHeld, ground.SolvesHeld));
        Assert.Equal((GroundState.Missing, GroundState.Exact), (ground.StateOf(here), ground.StateOf(Middle(ground.Cut.NodeOf(9)))));

        // What went comes back.
        launch.UntilExact(ground, here);
        Assert.True(launch.Regions.Forget(ground));
        Assert.False(launch.Regions.Forget(ground));
    }

    // Under a landing the ground comes first, though Nodes beside it that also need the neighbours are named with it. When
    // those are no longer named, the neighbours aren't made, though the region still is.
    [Fact]
    public void Want_OfSeveralNodesInARegion_MakesTheMostUrgentFirst_AndOnlyWhatIsStillNamed()
    {
        var time = new FakeTimeProvider();
        using var gate = new ManualResetEventSlim();
        var stage = new FakeStage { Before = context => WaitFor(gate, context) };
        using var launch = new Launch(threads: 1, stages: [new RegionHeightStage(), stage], time: time);
        var ground = launch.Regions.Of(Earth, Map(Earth), 1);
        var here = Middle(ground.Cut.NodeOf(3));
        GroundWant[] both = [new(Corner(ground.Cut.NodeOf(3), 0, 5), 1), new(here, 100)];
        Eventually.Until(
            () =>
            {
                ground.Want(both);
                launch.Regions.Integrate();
                return !stage.Ran.IsEmpty;
            },
            "a solve runs");
        time.Advance(TimeSpan.FromSeconds(6));
        ground.Want([new(here, 100)]);
        launch.Regions.Integrate();
        gate.Set();
        launch.UntilExact(ground, here);
        launch.Until(() => launch.Pool.Stats is { Queued: 0, Running: 0, Finished: 0 }, "nothing more is made", ground, here);
        Assert.Equal([3], stage.Ran);
    }

    // At whatever step a body is forgotten or all are, with that step done and not yet taken in: the coarse map laid out,
    // the cache looked through, a solve made, a region mixed. Nothing of it stays in the pool, and nothing goes on.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Stopping_WhileARegionIsMade_LeavesNothingInThePool(bool forgets)
    {
        var map = Map(Earth);
        for (var steps = 0; steps < 4; steps++)
        {
            using var folder = new TemporaryFolder();
            var stage = new FakeStage();
            using var launch = new Launch(folder.Path, stages: [new RegionHeightStage(), stage]);
            var ground = launch.Regions.Of(Earth, map, 1);
            WaitForStep();
            for (var step = 0; step < steps; step++)
            {
                ground.Want([new(Middle(ground.Cut.NodeOf(0)), 1)]);
                launch.Regions.Integrate();
                WaitForStep();
            }

            Assert.Equal(steps < 2 ? 0 : 1, stage.Ran.Count);
            if (forgets)
            {
                launch.Regions.Forget(ground);
                Assert.Equal(0, launch.Pool.Stats.Finished);
                launch.Regions.Integrate();
            }
            else
            {
                launch.Regions.Dispose();
            }

            Assert.True(launch.Pool.Stats is { Queued: 0, Running: 0, Finished: 0 }, $"{steps} steps: {launch.Pool.Stats}");
            Assert.Throws<ObjectDisposedException>(() => ground.Want([]));

            void WaitForStep() => Eventually.Until(() => launch.Pool.Stats is { Queued: 0, Running: 0, Finished: 1 }, $"step {steps} is done");
        }
    }

    // A share of the sea at either end is a promise on exact ground too, also when the body's orbit gives it. The sea is
    // shallow and rugged here: the Bake's own is deep everywhere, and noise would hardly ever fill it.
    [Theory]
    [InlineData(1.0)]
    [InlineData(null)]
    public void Ground_OfABodyThatIsAllSeaOrHasNone_StaysSo(double? ocean)
    {
        var recipe = Earth with { OceanShare = ocean, Orbit = ocean is null ? new BodyOrbit { Light = 5_000 } : null };
        var shallow = new Fbm(Seed.From(8), 4, Coarse / Math.PI / 8, 4_000);
        var grid = BodyGrid.Whole(Coarse);
        var heights = Enumerable.Range(0, grid.Count).Select(cell => (float)Math.Min((-0.3 * shallow.Amplitude) + shallow.Sample(grid.Direction(cell)), -0.01 * shallow.Amplitude)).ToArray();
        using var launch = new Launch();
        var ground = launch.Regions.Of(recipe, new BodyMap(grid, new BodyLayer<float>("height", heights)), 1);
        launch.UntilExact(ground, ground.Cut.NodeOf(0));
        Assert.True(ground.TryGround(ground.Cut.NodeOf(0), out var surface));
        var random = new Random(4);
        for (var n = 0; n < 20_000; n++)
        {
            var place = CubeSphere.Direction(0, 0.5 * random.NextDouble(), 0.5 * random.NextDouble());
            Assert.Equal(ocean > 0, surface.SampleLiquid(place).DepthAt(surface.Sample(place).Height) > 0);
        }
    }

    [Fact]
    public void Reading_Wanting_AndIntegratingWithNothingNew_AllocateNothing()
    {
        using var launch = new Launch();
        var ground = launch.Regions.Of(Earth, Map(Earth), 1);
        GroundWant[] wants = [new(Middle(ground.Cut.NodeOf(0)), 1), new(Corner(ground.Cut.NodeOf(1), 2, 4), 2)];
        launch.UntilExact(ground, [.. wants.Select(want => want.Node)]);
        var chunk = new SurfaceChunk();
        var ahead = new GroundWant[GroundAhead.MostWants];
        var who = new GroundAhead(CubeSphere.LatticeDirection(wants[0].Node, 1, 1, 2) * Earth.Radius) { Velocity = new double3(0, 40, 0) };
        launch.Until(() => { ground.Want(ahead.AsSpan(0, who.Wants(ground, ahead))); return launch.Pool.Stats is { Queued: 0, Running: 0, Finished: 0 }; }, "all ahead is made");
        var sum = 0.0;

        Allocations.AssertNone(() =>
        {
            ground.Want(wants);
            ground.Want(ahead.AsSpan(0, who.Wants(ground, ahead)));
            launch.Regions.Integrate();
            sum += (int)who.ReadinessIn(ground);
            foreach (var want in wants)
            {
                sum += (int)ground.StateOf(want.Node);
                if (ground.TryGround(want.Node, out var surface))
                {
                    surface.Build(want.Node, chunk);
                    sum += surface.Bounds(want.Node).Max + surface.Estimate(want.Node).MeanHeight + surface.Sample(CubeSphere.LatticeDirection(want.Node, 1, 1, 2)).Height;
                }
            }
        }, runs: 10);

        Assert.True(double.IsFinite(sum));
    }

    // Asked for ground it doesn't have, a Surface says so: it never gives a height that isn't final.
    [Fact]
    public void Ground_AskedElsewhere_Throws()
    {
        using var launch = new Launch();
        var ground = launch.Regions.Of(Earth, Map(Earth), 1);
        var (node, edge) = (Middle(ground.Cut.NodeOf(0)), Corner(ground.Cut.NodeOf(0), 1, 5));
        launch.UntilExact(ground, node);
        Assert.True(ground.TryGround(node, out var surface));
        Assert.False(surface.IsForLookingOnly);
        Assert.Equal(GroundState.Missing, ground.StateOf(edge));
        foreach (var act in (Action[])[() => surface.Bounds(edge), () => surface.Build(edge, new SurfaceChunk()), () => surface.Estimate(edge), () => surface.Sample(CubeSphere.LatticeDirection(edge, 1, 1, 2))])
        {
            Assert.Contains("TryGround", Assert.Throws<InvalidOperationException>(act).Message, StringComparison.Ordinal);
        }
    }

    private static BodyMap Map(in BodyRecipe recipe) => BodyBakes.BakeNow(recipe, Coarse, new GenScratch(1 << 20));

    // A small Node in the middle of a region, which needs that region's solve alone.
    private static NodeId Middle(NodeId top) => top.Child(0).Child(3).Child(3).Child(0);

    private static NodeId Corner(NodeId top, int corner, int depth)
    {
        for (var k = 0; k < depth; k++)
        {
            top = top.Child(corner);
        }

        return top;
    }

    private static void WaitFor(ManualResetEventSlim gate, GenContext context)
    {
        while (!gate.IsSet)
        {
            context.PausePoint();
            Thread.Yield();
        }
    }

    private sealed class Launch : IDisposable
    {
        private readonly TimeProvider _time;

        public Launch(string? folder = null, int threads = 3, RegionStage[]? stages = null, TimeProvider? time = null, int kept = 64)
        {
            Pool = new GenerationPool(new GenerationPoolOptions { Threads = threads, TeamThreads = threads, Priority = ThreadPriority.Normal });
            var cache = folder is null ? null : new AssetCache(new AssetCacheOptions { Directory = folder }, NullLogger.Instance, new FakeTimeProvider());
            _time = time ?? TimeProvider.System;
            Regions = new BodyRegions(Pool, cache, NullLogger.Instance, _time, stages ?? BodyRegions.DefaultStages()) { Kept = kept };
        }

        public GenerationPool Pool { get; }

        public BodyRegions Regions { get; }

        public void UntilExact(BodyGround ground, params NodeId[] nodes) =>
            Until(() => nodes.All(node => ground.StateOf(node) == GroundState.Exact), "the ground is made", ground, nodes);

        public void Until(Func<bool> condition, string what, BodyGround? ground = null, params NodeId[] nodes)
        {
            var wants = Array.ConvertAll(nodes, node => new GroundWant(node, 1));
            Eventually.Until(
                () =>
                {
                    ground?.Want(wants);
                    Regions.Integrate();
                    return condition();
                },
                what);
        }

        public void Dispose()
        {
            Regions.Dispose();
            Pool.Dispose();
        }
    }

    // Adds to the heights before it, or gives level ground as a chain's first.
    private sealed class FakeStage(int version = 1) : RegionStage<NoParameters>
    {
        public override string Id => "fake";

        public override int Version => version;

        public ConcurrentQueue<int> Ran { get; } = new();

        public bool IsFirst { get; init; }

        public Func<int, int, float>? Adds { get; init; }

        public Func<int, bool>? Fails { get; init; }

        public Action<GenContext>? Before { get; init; }

        protected override NoParameters Read(BodyInput body) => default;

        protected override BodyMap Run(NoParameters parameters, RegionStageInput input, GenContext context)
        {
            Ran.Enqueue(input.Region);
            Before?.Invoke(context);
            if (Fails?.Invoke(input.Region) == true)
            {
                throw new InvalidOperationException("A broken stage.");
            }

            var height = new float[input.Grid.Count];
            for (var cell = 0; cell < height.Length; cell++)
            {
                height[cell] = (IsFirst ? 100 : input.Before.Layer<float>("height")[cell]) + (Adds?.Invoke(input.Region, cell) ?? 0);
            }

            return new BodyMap(input.Grid, [new BodyLayer<float>("height", height)]);
        }
    }

    // A body's stage that goes on until it may end, letting other work in as a real one does.
    private sealed class EndlessStage(ManualResetEventSlim runs, ManualResetEventSlim mayEnd) : BodyStage<NoParameters>
    {
        public override string Id => "endless";

        public override int Version => 1;

        protected override NoParameters Read(BodyInput body) => default;

        protected override BodyMap Run(NoParameters parameters, BodyStageInput input, GenContext context)
        {
            runs.Set();
            WaitFor(mayEnd, context);
            return new BodyMap(input.Grid, [new BodyLayer<float>("height", new float[input.Grid.Count])]);
        }
    }

    private sealed class WithErrors(ISurface ground, ISurface errors) : ISurface
    {
        public double Radius => ground.Radius;

        public bool IsForLookingOnly => ground.IsForLookingOnly;

        public HeightRange Bounds(NodeId node) => ground.Bounds(node);

        public double LevelError(int level) => errors.LevelError(level);

        public SurfaceEstimate Estimate(NodeId node) => ground.Estimate(node);

        public void Build(NodeId node, SurfaceChunk chunk) => ground.Build(node, chunk);

        public SurfaceSample Sample(double3 direction) => ground.Sample(direction);

        public LiquidSample SampleLiquid(double3 direction) => ground.SampleLiquid(direction);

        public HeightRange LiquidBounds(NodeId node) => ground.LiquidBounds(node);
    }
}
