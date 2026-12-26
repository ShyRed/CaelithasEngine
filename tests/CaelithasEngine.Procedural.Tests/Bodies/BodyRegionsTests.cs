using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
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
using static CaelithasEngine.Procedural.Tests.Bodies.BodyRegionsTests;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>
/// Exact ground, a Bake Region at a time, as a game or a server gets it: the same bits whatever was asked for first and on
/// any number of threads, neighbours equal to the bit where they meet, sound for drawing and standing on, back from the
/// Asset Cache without a run, never a hole when something fails, and nothing made that nobody wants any more.
/// </summary>
public sealed class BodyRegionsTests : IDisposable
{
    // Two regions along a face's edge: each lies at a cube corner and has eight neighbours or seven, over two cube edges.
    private const int Coarse = 64;

    internal static readonly BodyRecipe Earth = new() { Seed = 47 };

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
        for (var order = 0; order < 3; order++)
        {
            using var launch = new Launch(threads: order % 2 == 0 ? 4 : 1, stages: [new RegionHeightStage(), new FakeStage { Adds = (region, cell) => (region * 37 % 101) + (cell % 5) }]);
            var ground = launch.Regions.Of(Earth, map, 1);
            var shuffled = regions.OrderBy(region => Seed.From((ulong)order).At((ulong)region).Value).ToArray();
            foreach (var part in order < 2 ? shuffled.Chunk(1) : [shuffled])
            {
                launch.UntilExact(ground, [.. part.Select(region => ground.Cut.NodeOf(region))]);
            }

            using var hash = new GoldenHash();
            var nodes = regions.Select(ground.Cut.NodeOf).SelectMany(top => (NodeId[])[top, top.Child(0).Child(0).Child(0), top.Child(3).Child(3), top.Child(1).Child(2).Child(1).Child(2).Child(0)]).ToArray();
            var chunks = BuildAll(nodes, (node, chunk, _) => Exact(node).Build(node, chunk));
            foreach (var (node, chunk) in nodes.Zip(chunks))
            {
                var surface = Exact(node);
                var (bounds, estimate) = (surface.Bounds(node), surface.Estimate(node));
                hash.Add<float>(chunk.Heights).Add<uint>(chunk.Normals).Add<double3>(chunk.Points)
                    .Add(bounds.Min).Add(bounds.Max).Add(estimate.MeanHeight).Add(estimate.WaterFraction).Add(surface.LevelError(node.Level));
            }

            hashes.Add(hash.ToString());

            ISurface Exact(NodeId node) => ground.TryGround(node, out var surface) ? surface : throw new InvalidOperationException($"{node} isn't there");
        }

        Assert.All(hashes, hash => Assert.Equal("9f2627431ef3a7bd47f7c005d2fe1554", hash));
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
                var (i, j) = OnEdge(n);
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
    // triangles within the level's error, which is the same for every region. Also where stages change heights as much, and
    // as differently from cell to cell and region to region, as they said they might. Where they change nothing, exact ground
    // is coarse ground to the bit, so it asks for the same Nodes and its hills stay where they are.
    [Theory]
    [InlineData(6_371_000, false)]
    [InlineData(6_371_000, true)]
    [InlineData(200_000, true)]
    [InlineData(BodyRecipe.MinRadius, false)]
    [InlineData(BodyRecipe.MinRadius, true)]
    public void Ground_OfAnyRegion_LiesInItsBounds_AndItsTrianglesWithinTheLevelsError(double radius, bool changes)
    {
        var recipe = Earth with { Radius = radius };
        var map = Map(recipe);
        var most = (float)(radius * 3e-5);
        var rough = new FakeStage { Moves = new(2 * most, most), Adds = (region, cell) => ((((region * 7) + (cell * 13)) % 5) - 2) * most / 2 };
        using var launch = new Launch(stages: changes ? [new RegionHeightStage(), rough] : null);
        var ground = launch.Regions.Of(recipe, map, 1);
        launch.UntilExact(ground, ground.Cut.NodeOf(0), ground.Cut.NodeOf(13));
        var coarse = new CoarseSurface(recipe, map);
        var random = new Random(5);
        var (chunk, plain) = (new SurfaceChunk(), new SurfaceChunk());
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
            coarse.Build(node, plain);
            Assert.Equal(!changes, chunk.Points.SequenceEqual(plain.Points));
            Assert.Equal(!changes, chunk.Normals.SequenceEqual(plain.Normals));
            Assert.Equal(!changes, surface.LevelError(node.Level) == coarse.LevelError(node.Level));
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

        TestContext.Current.TestOutputHelper?.WriteLine($"A drawn point came to {closest:P0} of the error");
    }

    // What is drawn while ground is made, around a cube corner, whose regions come one after another: always one ground over
    // the whole body, at every Detail Level and over every border; each step leads from the last to the next as it says; and
    // where all solves of a Node are in it, it is the exact ground to the bit and no later step changes it.
    [Fact]
    public void Drawn_StepByStep_IsOneGroundEverywhere_AndExactWhereItIsFinal()
    {
        var map = Map(Earth);
        var sizes = new ChangeLimit(300, 300);
        RegionStage[] Stages() => [new RegionHeightStage(), new FakeStage { Moves = sizes, Adds = (region, cell) => ((region * 37 % 7) - 3) * 40 + (cell % 3 * 50) }];
        using var launch = new Launch(stages: Stages(), isDrawn: true);
        var ground = launch.Regions.Of(Earth, map, 1);
        launch.Until(() => ground.Drawn is not null, "coarse ground is laid out");
        var drawn = ground.Drawn!;
        var coarse = new CoarseSurface(Earth, map);
        var nodes = Around(ground);
        AssertSame(coarse, drawn);

        var final = new HashSet<NodeId>();
        var (steps, compared, changed) = (0, 0, 0);
        int[] order = [0, 13, 1, 5];
        for (var k = 0; k < order.Length; k++)
        {
            launch.UntilExact(ground, [.. order[..(k + 1)].Select(region => ground.Cut.NodeOf(region))]);
            while (TryStep(launch, ground, out var step))
            {
                steps++;
                Assert.Same(drawn, step.Before);
                Assert.Same(ground.Drawn, step.After);
                Assert.True(step.After.IsForLookingOnly);
                drawn = step.After;
                var seen = new Dictionary<double3, double3>();
                var after = BuildAll(nodes, (node, chunk, _) => chunk.BuildStep(step, node));
                var plain = BuildAll(nodes, (node, chunk, _) => step.After.Build(node, chunk));
                var befores = BuildAll(nodes, (node, chunk, _) => step.Before.Build(node, chunk));
                var exacts = BuildAll(nodes, (node, chunk, _) =>
                {
                    if (ground.TryGround(node, out var exact))
                    {
                        exact.Build(node, chunk);
                    }
                });
                for (var at = 0; at < nodes.Length; at++)
                {
                    var (node, chunk, before) = (nodes[at], after[at], befores[at]);
                    var bounds = drawn.Bounds(node);
                    var most = 0f;
                    for (var n = 0; n < SurfaceChunk.TileLength; n++)
                    {
                        most = Math.Max(most, Math.Abs(chunk.Heights[n] - before.Heights[n] - chunk.Higher[n]));
                        Assert.True(Math.Abs(chunk.Higher[n]) <= step.Largest);
                    }

                    Assert.InRange(most, 0, 0.01);
                    Assert.True(chunk.Points.SequenceEqual(plain[at].Points) && chunk.Normals.SequenceEqual(plain[at].Normals) && chunk.Heights.SequenceEqual(plain[at].Heights));
                    Assert.True(chunk.NormalsBefore.SequenceEqual(before.Normals));

                    var differs = !chunk.Points.SequenceEqual(before.Points) || !chunk.Normals.SequenceEqual(before.Normals);
                    changed += differs ? 1 : 0;
                    Assert.True(step.Differs(node) || !differs, $"{node} changes, though step {steps} says it doesn't");
                    Assert.False(final.Contains(node) && step.Differs(node), $"{node} was final and changes in step {steps}");
                    for (var n = 0; n < 4 * SurfaceChunk.Quads; n++)
                    {
                        var (i, j) = OnEdge(n);
                        var index = SurfaceChunk.IndexOf(i, j);
                        Assert.InRange(chunk.Heights[index], bounds.Min, bounds.Max);
                        var direction = CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads);
                        Assert.True(seen.TryAdd(direction, chunk.Points[index]) || seen[direction] == chunk.Points[index], $"{node} parts from its neighbour in step {steps}");
                    }

                    Assert.Equal(step.IsFinal(node), ground.IsDrawnExact(node));
                    if (step.IsFinal(node))
                    {
                        // Nobody may have asked for the region it lies in: then there is no exact ground to ask yet.
                        final.Add(node);
                        if (!ground.TryGround(node, out _))
                        {
                            continue;
                        }

                        compared++;
                        Assert.True(chunk.Points.SequenceEqual(exacts[at].Points) && chunk.Normals.SequenceEqual(exacts[at].Normals), $"{node} isn't exact ground, though step {steps} says it is final");
                    }
                }
            }
        }

        Assert.InRange(steps, 2, 30);
        Assert.InRange(final.Count, nodes.Length / 4, nodes.Length - 1);
        Assert.InRange(compared, nodes.Length / 4, int.MaxValue);
        Assert.InRange(changed, nodes.Length / 4, int.MaxValue);
        Assert.False(ground.TryStep(out _));

        // In one step, the same ground.
        using var other = new Launch(stages: Stages(), isDrawn: true);
        var again = other.Regions.Of(Earth, map, 1);
        other.UntilExact(again, [.. order.Reverse().Select(region => again.Cut.NodeOf(region))]);
        while (TryStep(other, again, out _))
        {
        }

        AssertSame(drawn, again.Drawn!);

        void AssertSame(ISurface one, ISurface other)
        {
            var (these, those) = (BuildAll(nodes, (node, chunk, _) => one.Build(node, chunk)), BuildAll(nodes, (node, chunk, _) => other.Build(node, chunk)));
            Assert.All(these.Zip(those), pair => Assert.True(pair.First.Points.SequenceEqual(pair.Second.Points)));
        }

        // The large Nodes, the regions around the cube corner, and small Nodes at their corners and edges.
        static NodeId[] Around(BodyGround ground)
        {
            var regions = ground.Cut.Needs(0).Select(ground.Cut.NodeOf).ToArray();
            return [.. Enumerable.Range(0, 6).Select(face => new NodeId(face, 0, 0, 0)), .. regions, .. regions.SelectMany(top => Enumerable.Range(0, 4).SelectMany(k => (NodeId[])[Corner(top, k, k % 2 == 0 ? 2 : 6), Corner(top, k, 14)]))];
        }
    }

    // A region let go goes back to coarse ground, in a step, and ground that stays isn't touched. The change is far larger
    // than all relief, so bounds that forget it show.
    [Fact]
    public void Drawn_OfARegionLetGo_IsCoarseAgain()
    {
        var time = new FakeTimeProvider();
        var map = Map(Earth);
        using var launch = new Launch(stages: [new RegionHeightStage(), new FakeStage { Moves = new(20_000, 20_000), Adds = (_, _) => 20_000 }], time: time, kept: 1, isDrawn: true);
        var ground = launch.Regions.Of(Earth, map, 1);
        var (first, second) = (Middle(ground.Cut.NodeOf(0)), Middle(ground.Cut.NodeOf(17)));
        IGroundStep? step = null;
        launch.UntilExact(ground, first);
        while (TryStep(launch, ground, out var next))
        {
            step = next;
        }

        Assert.True(step!.IsFinal(first));
        var here = Unit(first);
        var height = ground.Drawn!.Sample(here).Height;
        Assert.All((NodeId[])[new(0, 0, 0, 0), first.Parent.Parent.Parent.Parent.Parent, first], node => Assert.InRange(height, ground.Drawn.Bounds(node).Min, ground.Drawn.Bounds(node).Max));
        Assert.Equal(height, ground.Drawn.Estimate(first).MeanHeight, 5_000.0);
        time.Advance(TimeSpan.FromSeconds(6));
        launch.UntilExact(ground, second);
        while (TryStep(launch, ground, out var next))
        {
            step = next;
        }

        Assert.Equal((1, false, true), (ground.RegionsHeld, ground.IsDrawnExact(first), ground.IsDrawnExact(second)));
        var coarse = new CoarseSurface(Earth, map);
        var there = Unit(second);
        Assert.Equal(coarse.Sample(here).Height, ground.Drawn.Sample(here).Height);
        Assert.Equal(coarse.Sample(there).Height + 20_000, ground.Drawn.Sample(there).Height, 0.001);

        // Let go, and wanted again before the terrain took that step: the step is dropped, not the ground.
        time.Advance(TimeSpan.FromSeconds(6));
        launch.UntilExact(ground, first);
        launch.Until(() => launch.Pool.Stats is { Queued: 0, Running: 0, Finished: 0 }, "the step without the second is ready", ground, first);
        launch.UntilExact(ground, second);
        while (TryStep(launch, ground, out var next))
        {
            Assert.False(next.Differs(second));
        }

        Assert.True(ground.IsDrawnExact(second));

        static double3 Unit(NodeId node) => CubeSphere.LatticeDirection(node, 1, 1, 2);
    }

    // The stand-in for erosion that trials turn on moves land by hundreds of metres and keeps to what it says of itself, or its
    // regions would be plain ground.
    [Fact]
    public void Drawn_WithTheStandInForErosion_ChangesTheLand()
    {
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 4, TeamThreads = 4, Priority = ThreadPriority.Normal });
        using var regions = new BodyRegions(pool) { IsDrawn = true, HasErosionStandIn = true };
        var map = Map(Earth);
        var ground = regions.Of(Earth, map, 1);
        var land = Enumerable.Range(0, ground.Cut.Count).Select(ground.Cut.NodeOf).First(top => new CoarseSurface(Earth, map).Estimate(Middle(top)).MeanHeight > 1_000);
        IGroundStep? step = null;
        Eventually.Until(
            () =>
            {
                ground.Want([new(Middle(land), 1)]);
                regions.Integrate();
                return ground.TryStep(out step);
            },
            "the land to change");
        Assert.InRange(step!.Largest, 100, 2_500);
    }

    // With the first stage alone nothing changes, so a step has nothing to rebuild and only says what is final. A game that draws
    // nothing gets no steps.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Drawn_WhereNothingChanges_RebuildsNothing(bool isDrawn)
    {
        using var launch = new Launch(isDrawn: isDrawn);
        var ground = launch.Regions.Of(Earth, Map(Earth), 1);
        var node = Middle(ground.Cut.NodeOf(0));
        launch.UntilExact(ground, node);
        Assert.Equal(isDrawn, TryStep(launch, ground, out var step));
        Assert.Equal(isDrawn, ground.Drawn is not null);
        if (step is not null)
        {
            Assert.Equal((0.0, false, false, true), (step.Largest, step.Differs(node), step.Differs(new NodeId(0, 0, 0, 0)), step.IsFinal(node)));
        }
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

    // A stage that fails for one region, or moves heights farther than it said, leaves the plain ground there, the same on
    // every machine, and nobody waits. When even
    // the plain ground can't be made, the places that need it say so, and the others don't suffer.
    [Fact]
    public void Ground_WhoseSolveFails_IsPlainGround_OrSaysThatItCantBeMade()
    {
        var map = Map(Earth);
        using var plain = new Launch();
        using var broken = new Launch(stages: [new RegionHeightStage(), new FakeStage { Fails = _ => true, Adds = (_, _) => 400 }]);
        using var tooFar = new Launch(stages: [new RegionHeightStage(), new FakeStage { Moves = new(500, 300), Adds = (_, _) => 301 }]);
        using var tooSteep = new Launch(stages: [new RegionHeightStage(), new FakeStage { Moves = new(100, 300), Adds = (_, cell) => cell % 200 < 4 ? 101 : 0 }]);
        using var hopeless = new Launch(stages: [new FakeStage { Fails = region => region == 1, IsFirst = true }]);
        var chunks = Enumerable.Range(0, 4).Select(_ => new SurfaceChunk()).ToArray();
        foreach (var (launch, k) in ((Launch, int)[])[(plain, 0), (broken, 1), (tooFar, 2), (tooSteep, 3)])
        {
            var ground = launch.Regions.Of(Earth, map, 1);
            var node = ground.Cut.NodeOf(0);
            launch.UntilExact(ground, node);
            Assert.True(ground.TryGround(node, out var surface));
            surface.Build(node, chunks[k]);
        }

        Assert.All(chunks, chunk => Assert.Equal(chunks[0].Heights.ToArray(), chunk.Heights.ToArray()));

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
        launch.Until(() => launch.Pool.Stats is { Queued: 0, Running: 0, Finished: 0 }, "the coarse map is laid out");

        // The only worker is held until all solves are queued: a free one takes the first that is, whatever comes after.
        using var lane = launch.Pool.AddLane(GenerationBand.Ground);
        using var queued = new ManualResetEventSlim();
        var holding = lane.Enqueue(new Holding(queued), 0);
        try
        {
            Eventually.Until(() => launch.Pool.Stats.Running == 1, "the worker is held");
            launch.Until(() => launch.Pool.Stats.Queued > 1, "the solves are queued", ground, both);
        }
        finally
        {
            lane.Cancel(holding);
            queued.Set();
        }

        launch.Until(() => !stage.Ran.IsEmpty, "a solve runs", ground, both);
        time.Advance(TimeSpan.FromSeconds(6));
        ground.Want([new(here, 100)]);
        launch.Regions.Integrate();
        gate.Set();
        launch.UntilExact(ground, here);
        launch.Until(() => launch.Pool.Stats is { Queued: 0, Running: 0, Finished: 0 }, "nothing more is made", ground, here);
        Assert.Equal([3], stage.Ran);
    }

    // At whatever step a body is forgotten or all are, with that step done and not yet taken in: the coarse map laid out,
    // the cache looked through, a solve made, a region mixed and the drawn ground's step beside it. Nothing of it stays in
    // the pool, and nothing goes on.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Stopping_WhileARegionIsMade_LeavesNothingInThePool(bool forgets)
    {
        var map = Map(Earth);
        for (var steps = 0; steps < 4; steps++)
        {
            using var folder = new TemporaryFolder();
            using var mayEnd = new ManualResetEventSlim(); // Or a quick solve is started and taken in by one Integrate: a step less.
            var stage = new FakeStage { Before = context => WaitFor(mayEnd, context) };
            using var launch = new Launch(folder.Path, stages: [new RegionHeightStage(), stage], isDrawn: true);
            var ground = launch.Regions.Of(Earth, map, 1);
            WaitForStep();
            for (var step = 0; step < steps; step++)
            {
                mayEnd.Reset();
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
            Assert.False(ground.TryStep(out _));

            void WaitForStep()
            {
                mayEnd.Set();
                Eventually.Until(() => launch.Pool.Stats is { Queued: 0, Running: 0, Finished: > 0 }, $"step {steps} is done");
            }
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

    // On all cores: a Surface answers any number of threads at once.
    private static SurfaceChunk[] BuildAll(NodeId[] nodes, Action<NodeId, SurfaceChunk, int> build)
    {
        var chunks = new SurfaceChunk[nodes.Length];
        Parallel.For(0, nodes.Length, k => build(nodes[k], chunks[k] = new SurfaceChunk(), k));
        return chunks;
    }

    // The next step, once all that is being made is taken in.
    private static bool TryStep(Launch launch, BodyGround ground, [NotNullWhen(true)] out IGroundStep? step)
    {
        launch.Until(() => launch.Pool.Stats is { Queued: 0, Running: 0, Finished: 0 }, "all is taken in");
        return ground.TryStep(out step);
    }

    // The points around a Node, one after another.
    private static (int I, int J) OnEdge(int n)
    {
        var (side, at) = (n / SurfaceChunk.Quads, n % SurfaceChunk.Quads);
        return side switch { 0 => (at, 0), 1 => (SurfaceChunk.Quads, at), 2 => (SurfaceChunk.Quads - at, SurfaceChunk.Quads), _ => (0, SurfaceChunk.Quads - at) };
    }

    internal static BodyMap Map(in BodyRecipe recipe) => SharedBodies.Bake(recipe, Coarse);

    // A small Node in the middle of a region, which needs that region's solve alone.
    internal static NodeId Middle(NodeId top) => top.Child(0).Child(3).Child(3).Child(0);

    internal static NodeId Corner(NodeId top, int corner, int depth)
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

    internal sealed class Launch : IDisposable
    {
        private readonly TimeProvider _time;

        public Launch(string? folder = null, int threads = 3, RegionStage[]? stages = null, TimeProvider? time = null, int kept = 64, bool isDrawn = false)
        {
            Pool = new GenerationPool(new GenerationPoolOptions { Threads = threads, TeamThreads = threads, Priority = ThreadPriority.Normal });
            var cache = folder is null ? null : new AssetCache(new AssetCacheOptions { Directory = folder }, NullLogger.Instance, new FakeTimeProvider());
            _time = time ?? TimeProvider.System;
            Regions = new BodyRegions(Pool, cache, NullLogger.Instance, _time, stages ?? BodyRegions.DefaultStages()) { Kept = kept, IsDrawn = isDrawn };
        }

        public GenerationPool Pool { get; }

        public BodyRegions Regions { get; }

        public void UntilExact(BodyGround ground, params NodeId[] nodes) =>
            Until(() => nodes.All(node => ground.StateOf(node) == GroundState.Exact), "the ground is made", ground, nodes);

        public void Until(Func<bool> condition, string what, BodyGround? ground = null, params NodeId[] nodes) =>
            Until(condition, what, ground, Array.ConvertAll(nodes, node => new GroundWant(node, 1)));

        public void Until(Func<bool> condition, string what, BodyGround? ground, GroundWant[] wants)
        {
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

    // Keeps a worker busy until the gate opens.
    private sealed class Holding(ManualResetEventSlim gate) : IStreamingWork
    {
        public void Read()
        {
            while (!gate.IsSet)
            {
                Thread.Yield();
            }
        }

        public void Decode()
        {
        }

        public void Cancelled()
        {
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

        public ChangeLimit Moves { get; init; } = new(500, 500);

        protected override NoParameters Read(BodyInput body) => default;

        protected override ChangeLimit Limit(NoParameters parameters) => Moves;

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
}

/// <summary>Exact ground is read and wanted without allocating, measured alone so other tests' allocations do not count.</summary>
[Collection(SerialTests.Name)]
public sealed class BodyRegionsAllocationTests
{
    [Fact]
    public void Reading_Wanting_AndIntegratingWithNothingNew_AllocateNothing()
    {
        using var launch = new Launch(isDrawn: true);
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
            sum += ground.TryStep(out _) ? 1 : 0;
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
}
