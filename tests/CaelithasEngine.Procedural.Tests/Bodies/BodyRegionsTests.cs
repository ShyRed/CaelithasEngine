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

    // Its hills are noise, so the ground is coarse ground with the changes on top.
    internal static readonly BodyRecipe Plain = Earth with { Valleys = 0 };

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    // Three regions around a cube corner and those beside them, in several orders, on one thread and on four. Their solves
    // differ, as erosion's will, or a wrong mixture would go unseen. With even river banks it has the bits it had when there was no choice.
    [Theory]
    [InlineData(0, 0, "324ecfbbbe21e583166eb3edc7d22a08")]
    [InlineData(1, 0, "fda6d27c3c05e3c0066dc999df5a4be4", Traits = ["Category", "Slow"])]
    [InlineData(1, 1, "874c32aa02f2ccb0d006eb9e92a6bddd")]
    public void Ground_InAnyOrderOfVisits_OnAnyThreads_HasThePinnedBits(double unevenness, double arms, string pinned)
    {
        var (map, recipe) = (Map(Earth), Earth with { Rivers = new Rivers { Unevenness = unevenness, Arms = arms } });
        int[] regions = [0, 1, 2, 3, 5, 9, 17];
        var hashes = new List<string>();
        for (var order = 0; order < 3; order++)
        {
            using var launch = new Launch(threads: order % 2 == 0 ? 4 : 1, stages: [new RegionHeightStage(), new FakeStage { Adds = (region, cell) => (region * 37 % 101) + (cell % 5) }]);
            var ground = launch.Regions.Of(recipe, map, 1);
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

        Assert.All(hashes, hash => Assert.Equal(pinned, hash));
    }

    // Solves that differ, as erosion's will: a Surface Chunk on one side of a region's edge has its neighbour's points,
    // and heights wherever the two share one, inside a face, across a cube edge and at a corner, and its normals where both are of one level.
    // Its water stands as high there too, so what a Node shows on the way to its parent lies among its own points, however far a level's grid is off.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Ground_AcrossAnEdge_EqualsItsNeighboursToTheBit_ThoughTheirSolvesDiffer(double young)
    {
        using var launch = new Launch(stages: [new RegionHeightStage(), new FakeStage { Adds = (region, cell) => 40 * MathF.Sin((region * 1.7f) + (cell * 0.01f)) }]);
        var recipe = Earth with { Relief = young > 0 ? 2 : 1, Landforms = new Landforms { YoungRanges = young } };
        var ground = launch.Regions.Of(recipe, Map(recipe), 1);
        var regions = Enumerable.Range(0, ground.Cut.Count).ToArray();
        launch.UntilExact(ground, [.. regions.Select(ground.Cut.NodeOf)]);

        var shared = 0;
        var seen = new Dictionary<double3, (float Height, double3 Point, double Water)>();
        var waters = new LiquidSample[SurfaceChunk.TileLength];
        var normals = new Dictionary<(int, double3), uint>();
        var chunk = new SurfaceChunk();
        foreach (var node in regions.Select(ground.Cut.NodeOf).SelectMany(top => (NodeId[])[top, top.Child(0), .. Enumerable.Range(0, 4).Select(k => Corner(top, k, 5))]))
        {
            Assert.True(ground.TryGround(node, out var surface));
            surface.Build(node, chunk);
            surface.BuildLiquid(node, waters);
            for (var n = 0; n < 4 * SurfaceChunk.Quads; n++)
            {
                var (i, j) = OnEdge(n);
                var index = SurfaceChunk.IndexOf(i, j);
                var here = (chunk.Heights[index], chunk.Points[index], waters[index].Level);
                var direction = CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads);
                Assert.Equal(here.Item1, (float)surface.Sample(direction).Height);
                if (!seen.TryAdd(direction, here))
                {
                    shared++;
                    Assert.Equal(seen[direction], here);
                }

                Assert.True(normals.TryAdd((node.Level, direction), chunk.Normals[index]) || normals[(node.Level, direction)] == chunk.Normals[index], $"The normals of two Nodes of level {node.Level} differ at {direction}.");
            }
        }

        Assert.True(shared > 3_000, $"{shared} shared points");
    }

    // What drawing and collision rely on, for Nodes of a region down to the finest: samples in the Node's bounds, drawn
    // triangles within the level's error, which is the same for every region. Also where stages change heights as much, and
    // as differently from cell to cell and region to region, as they said they might. Where they change nothing, exact ground
    // is coarse ground to the bit, so it asks for the same Nodes and its hills stay where they are. With hills of water too, there also as the
    // engine's own stages leave the ground. On flat land no hills hide how a wide river's bed and banks lie off a grid.
    [Theory]
    [InlineData(6_371_000, Stages.None, 0.0)]
    [InlineData(6_371_000, Stages.AtTheirLimit, 0.0)]
    [InlineData(200_000, Stages.AtTheirLimit, 0.0, Traits = ["Category", "Slow"])]
    [InlineData(BodyRecipe.MinRadius, Stages.None, 0.0)]
    [InlineData(BodyRecipe.MinRadius, Stages.AtTheirLimit, 0.0)]
    [InlineData(6_371_000, Stages.AtTheirLimit, 1.0)]
    [InlineData(200_000, Stages.AtTheirLimit, 1.0, Traits = ["Category", "Slow"])]
    [InlineData(BodyRecipe.MinRadius, Stages.AtTheirLimit, 0.5)]
    [InlineData(6_371_000, Stages.OfTheEngine, 1.0)]
    [InlineData(6_371_000, Stages.OfTheEngine, 1.0, Coarse, 2, 1.0)]
    [InlineData(6_371_000, Stages.OfTheEngine, 1.0, Coarse, 2, 0.3, Traits = ["Category", "Slow"])]
    [InlineData(6_371_000, Stages.AtTheirLimit, 0.0, Coarse, 2, 2.0)]
    [InlineData(1_737_400, Stages.AtTheirLimit, 0.0, Coarse, 2, 1.0, 3_500.0)]
    [InlineData(6_371_000, Stages.OfTheEngine, 1.0, Coarse, 0, 0.0, 0.0, 2.0)]
    [InlineData(6_371_000, Stages.OfTheEngine, null, 256, 2, 1.0, Traits = ["Category", "Slow"])]
    [InlineData(6_371_000, Stages.OfTheEngine, 1.0, Coarse, 0.03, Traits = ["Category", "Slow"])]
    [InlineData(1_000_000, Stages.OfTheEngine, 1.0, Traits = ["Category", "Slow"])]
    [InlineData(6_371_000, Stages.OfTheEngine, null, 256, Traits = ["Category", "Slow"])]
    [InlineData(12_742_000, Stages.OfTheEngine, null, 256, Traits = ["Category", "Slow"])]
    public void Ground_OfAnyRegion_LiesInItsBounds_AndItsTrianglesWithinTheLevelsError(double radius, Stages stages, double? valleys, int size = Coarse, double relief = 1, double young = 0, double age = 0, double? rain = null)
    {
        var (changes, isReal) = (stages != Stages.None, stages == Stages.OfTheEngine);
        var recipe = Earth with { Radius = radius, Valleys = valleys, Relief = relief, Rainfall = rain ?? Earth.Rainfall, Landforms = new Landforms { YoungRanges = young, ResurfacingAge = age } };
        recipe = relief > 0 ? recipe : recipe with { OceanShare = 0.35 }; // or flat ground is all sea
        recipe = age > 0 ? recipe with { OceanShare = 0, Pressure = 0 } : recipe; // with craters, which only a dry body has
        var map = SharedBodies.Bake(recipe, size);
        var most = (float)(radius * 3e-5);
        var rough = new FakeStage { Moves = new(2 * most, most), Adds = (region, cell) => ((((region * 7) + (cell * 13)) % 5) - 2) * most / 2 };
        using var launch = new Launch(stages: isReal ? null : changes ? [new RegionHeightStage(), rough] : [new RegionHeightStage()]);
        var ground = launch.Regions.Of(recipe, map, 1);

        // The engine's stages only do much on land. The other lies at a cube's corner, where a Node as large as its region reaches farthest past it.
        var height = map.Layer<float>("height");
        var regions = !isReal ? [0, 13] : Enumerable.Range(0, map.Grid.Count).Where(cell => height[cell] > (relief > 0 ? 100 : 0))
            .GroupBy(cell => ground.Cut.RegionOf(CubeSphere.NodeAt(map.Grid.Direction(cell), 12))).OrderByDescending(land => land.Count()).Take(1).Select(land => land.Key).Append(7).ToArray();
        launch.UntilExact(ground, [.. regions.Select(ground.Cut.NodeOf)]);
        var coarse = new CoarseSurface(recipe, map);
        var random = new Random(5);
        var (chunk, plain) = (new SurfaceChunk(), new SurfaceChunk());
        var (closest, over, where) = (0.0, 0, default(NodeId));
        for (var n = 0; n < 100; n++)
        {
            var node = ground.Cut.NodeOf(regions[n % 2]);
            var towards = random.Next(4);
            for (var depth = n < 2 ? 0 : random.Next(0, 22); depth > 0; depth--)
            {
                node = node.Child(n % 3 == 0 ? towards : random.Next(4));
            }

            Assert.True(ground.TryGround(node, out var surface));
            surface.Build(node, chunk);
            coarse.Build(node, plain);
            if (relief > 0)
            {
                // Away from water there is nothing to change on flat land.
                Assert.Equal(!changes, chunk.Points.SequenceEqual(plain.Points));
                Assert.Equal(!changes, chunk.Normals.SequenceEqual(plain.Normals));
            }

            Assert.Equal(!changes, surface.LevelError(node.Level) == coarse.LevelError(node.Level));
            var bounds = surface.Bounds(node);
            var error = surface.NodeError(node, node.Level);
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
                (closest, where) = off / error > closest ? (off / error, node) : (closest, where);
                over += off <= error ? 0 : 1;
                Assert.True(valleys != 0 || young != 0 || over == 0, $"{node}: {off:G4} m off, over {error:G4} m");
            }
        }

        // The Bounds hold for every sample, the error for all but a few: what rivers make is searched for, not reckoned, and all but about one
        // of 10,000 points keep to it (ValleyLimits), on walls one of 1,000 (YoungRanges), and none found here lies more than three times as far off.
        Assert.True(young == 0 ? over <= 5 : over <= 20 && closest <= 3, $"{over} of 20,000 points lie farther off than their level's error, the farthest, in {where}, at {closest:P0} of it.");
        TestContext.Current.TestOutputHelper?.WriteLine($"A drawn point came to {closest:P0} of the error, {over} went over it");
    }

    // They stand on mountains alone: worn ranges and young lava keep their own shape, and a body that asks for no river's bed gets none with them.
    // Where there are rivers, down to the smallest, each stays in its bed among the walls.
    [Fact]
    [Trait("Category", "Slow")]
    public void YoungRanges_LeaveWornRangesYoungLavaAndEveryRiverAsTheyAre()
    {
        // So wide that the coarse map has cells in their middle with nothing else around them.
        var soft = Plain with
        {
            Relief = 2, OceanShare = 0.3,
            Landforms = new Landforms { Pins = [new LandformPin("worn", LandformKind.OldRange, 20, 40) { Width = 2e6, Length = 5e6, HeadingDegrees = 90 }, new LandformPin("lava", LandformKind.Volcano, -20, 160) { Height = 6_000, Width = 3e6 }] },
        };
        var steep = soft with { Landforms = soft.Landforms with { YoungRanges = 1 } };
        var map = SharedBodies.Bake(steep, Coarse);
        var (height, core, lava) = (map.Layer<float>("height"), map.Layer<byte>(OldRanges.Core), map.Layer<byte>(Volcanoes.Young));
        int[] cells = [InTheMiddle(core, (byte)OldRanges.Hardest), InTheMiddle(lava, 255), Enumerable.Range(0, map.Grid.Count).Where(cell => AllAre(core, cell, 0) && AllAre(lava, cell, 0)).MaxBy(cell => height[cell])];
        using var launch = new Launch();
        var grounds = Array.ConvertAll([soft, steep], recipe => launch.Regions.Of(recipe, map, 1));
        for (var k = 0; k < cells.Length; k++)
        {
            var place = map.Grid.Direction(cells[k]);
            var node = CubeSphere.NodeAt(place, 12);
            var most = 0.0;
            Array.ForEach(grounds, ground => launch.UntilExact(ground, node));
            Assert.True(grounds[0].TryGround(node, out var before) & grounds[1].TryGround(node, out var now));
            for (var n = 0; n < 50; n++)
            {
                var beside = place + (new double3(Math.Sin(n), Math.Cos(2 * n), Math.Sin(3 * n)) * 1e-3);
                beside *= 1 / beside.Length();
                most = Math.Max(most, Math.Abs(now!.Sample(beside).Height - before!.Sample(beside).Height));
            }

            Assert.True(k < 2 ? most < 0.01 : most > 300, $"Young ranges move the ground by {most:F2} m at {height[cells[k]]:F0} m of height, where there {(k < 2 ? "should be none" : "should be some")}.");
        }

        // Around the largest river of the lowlands, had the body any.
        var drained = map.Layer<float>(DrainageStage.Drained);
        var low = Enumerable.Range(0, map.Grid.Count).Where(cell => height[cell] is > 20 and < 300 && AllAre(core, cell, 0) && AllAre(lava, cell, 0)).MaxBy(cell => drained[cell]);
        var around = grounds[0].Cut.NodeOf(grounds[0].Cut.RegionOf(CubeSphere.NodeAt(map.Grid.Direction(low), 12)));
        Array.ForEach(grounds, ground => launch.UntilExact(ground, around));
        Assert.True(grounds[0].TryGround(around, out var dry) & grounds[1].TryGround(around, out var still));
        var random = new Random(3);
        for (var k = 0; k < 3_000; k++)
        {
            var place = map.Grid.Direction(low) + (new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5) * 0.02);
            place *= 1 / place.Length();
            if (grounds[0].Cut.RegionOf(CubeSphere.NodeAt(place, 12)) == grounds[0].Cut.RegionOf(CubeSphere.NodeAt(map.Grid.Direction(low), 12)))
            {
                Assert.Equal(dry!.SampleLiquid(place), still!.SampleLiquid(place));
            }
        }

        // The same mountains with all their rivers: what is under water stays so, at the same level, and nothing else gets wet.
        grounds = Array.ConvertAll([soft with { Valleys = 1 }, steep with { Valleys = 1 }], recipe => launch.Regions.Of(recipe, map, 1));
        var peak = grounds[0].Cut.NodeOf(grounds[0].Cut.RegionOf(CubeSphere.NodeAt(map.Grid.Direction(cells[2]), 12)));
        Array.ForEach(grounds, ground => launch.UntilExact(ground, peak));
        var (chunk, liquid, wet, rise) = (new SurfaceChunk(), new LiquidSample[2][], 0, 0.0);
        var heights = new float[2][];
        for (var k = 0; k < 60; k++)
        {
            var node = peak;
            while (node.Level < 13)
            {
                node = node.Child(random.Next(4));
            }

            for (var n = 0; n < 2; n++)
            {
                Assert.True(grounds[n].TryGround(node, out var surface));
                surface.Build(node, chunk);
                surface.BuildLiquid(node, liquid[n] = new LiquidSample[SurfaceChunk.TileLength]);
                heights[n] = chunk.Heights.ToArray();
            }

            for (var i = 0; i < heights[0].Length; i++)
            {
                var (was, isNow) = (liquid[0][i].Level > heights[0][i], liquid[1][i].Level > heights[1][i]);
                Assert.True(was == isNow && (!was || Math.Abs(liquid[0][i].Level - liquid[1][i].Level) < 0.01), $"Sample {i} of {node} was {(was ? "under water" : "dry")} at {liquid[0][i].Level:F2} m and is {(isNow ? "under water" : "dry")} at {liquid[1][i].Level:F2} m.");
                (wet, rise) = (wet + (was ? 1 : 0), Math.Max(rise, heights[1][i] - heights[0][i]));
            }
        }

        Assert.True(wet > 100 && rise > 300, $"{wet} samples under water, and walls up to {rise:F0} m over the ground as it was.");

        // The highest of the cells which are all so with those around them.
        int InTheMiddle(BodyLayer<byte> layer, byte value) => Enumerable.Range(0, map.Grid.Count).Where(cell => AllAre(layer, cell, value)).MaxBy(cell => height[cell]);

        bool AllAre(BodyLayer<byte> layer, int cell, byte value) => layer[cell] == value && Enumerable.Range(0, 8).All(slot => map.Grid.Neighbour(cell, slot) is var next && (next < 0 || layer[next] == value));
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

    // Where a river comes into the next region with more water than that one's solve knows of (RegionRivers.Carried), both sides have the same ground and
    // water, whichever is made first, and read from the cache too.
    [Fact]
    [Trait("Category", "Slow")]
    public void Rivers_WhoseWaterTwoSolvesDisagreeAbout_AreTheSameOnBothSides_InAnyOrder_AndFromTheCache()
    {
        var recipe = new BodyRecipe { Seed = 5, OceanShare = 0.1, RainFactor = 2, SmallestRiver = 5, SmallestValley = 5 };
        var map = SharedBodies.Bake(recipe);
        var (cut, fine) = (new BakeRegions(64), BodyGrid.Whole(64 * BakeRegions.Fineness));

        // Each such cell with those around it that lie in another region, as Nodes of a cell each.
        var crossings = RiverSums.Of(recipe, map, threads: 4).Crossings.Order()
            .Select(cell => (Cell: cell, Others: Enumerable.Range(0, BodyGrid.Slots).Select(slot => fine.Neighbour(cell, slot)).Where(other => other >= 0 && cut.RegionOf(other) != cut.RegionOf(cell)).ToArray()))
            .Where(crossing => crossing.Others.Length > 0).Take(12).ToArray();
        Assert.True(crossings.Length == 12, $"Only {crossings.Length} places where two solves disagree.");
        var nodes = crossings.SelectMany(crossing => crossing.Others.Prepend(crossing.Cell)).Distinct().Select(cell => CubeSphere.NodeAt(fine.Direction(cell), 8)).ToArray();

        var seen = new List<(float[] Heights, LiquidSample[] Waters)[]>();
        for (var run = 0; run < 3; run++)
        {
            // One region after the other, then the other way round, then read back.
            using var launch = new Launch(Path.Combine(_folder.Path, run == 1 ? "other" : "one"));
            var ground = launch.Regions.Of(recipe, map, 1);
            var sides = nodes.GroupBy(cut.RegionOf).OrderBy(side => run == 1 ? -side.Key : side.Key);
            foreach (var side in sides)
            {
                launch.UntilExact(ground, [.. side]);
            }

            seen.Add(Array.ConvertAll(nodes, node =>
            {
                Assert.True(ground.TryGround(node, out var surface));
                var (chunk, waters) = (new SurfaceChunk(), new LiquidSample[SurfaceChunk.TileLength]);
                surface.Build(node, chunk);
                surface.BuildLiquid(node, waters);
                return (chunk.Heights.ToArray(), waters);
            }));
        }

        var (shared, wet) = (new Dictionary<double3, (float Height, LiquidSample Water)>(), 0);
        for (var n = 0; n < nodes.Length; n++)
        {
            Assert.All(seen, run => Assert.True(run[n].Heights.AsSpan().SequenceEqual(seen[0][n].Heights) && run[n].Waters.AsSpan().SequenceEqual(seen[0][n].Waters), $"{nodes[n]} differs by the order."));
            for (var k = 0; k < 4 * SurfaceChunk.Quads; k++)
            {
                var (i, j) = OnEdge(k);
                var here = (seen[0][n].Heights[SurfaceChunk.IndexOf(i, j)], seen[0][n].Waters[SurfaceChunk.IndexOf(i, j)]);
                var direction = CubeSphere.LatticeDirection(nodes[n], i, j, SurfaceChunk.Quads);
                if (!shared.TryAdd(direction, here))
                {
                    Assert.Equal(shared[direction], here);
                    wet += here.Item2.RiverWidth > 0 ? 1 : 0;
                }
            }
        }

        Assert.True(wet > 0, "No river on any of the edges.");
    }

    // A stage that fails for one region, or moves heights farther than it said, leaves the plain ground there, the same on
    // every machine, and nobody waits. When even
    // the plain ground can't be made, the places that need it say so, and the others don't suffer. A map whose rivers can't be laid
    // out gives plain ground everywhere, without Surface Classes, as those read its lakes too.
    [Fact]
    public void Ground_WhoseSolveFails_IsPlainGround_OrSaysThatItCantBeMade()
    {
        var map = Map(Earth);
        using var plain = new Launch(stages: [new RegionHeightStage()]);
        using var broken = new Launch(stages: [new RegionHeightStage(), new FakeStage { Fails = _ => true, Adds = (_, _) => 400 }]);
        using var tooFar = new Launch(stages: [new RegionHeightStage(), new FakeStage { Moves = new(500, 300), Adds = (_, _) => 301 }]);
        using var tooSteep = new Launch(stages: [new RegionHeightStage(), new FakeStage { Moves = new(100, 300), Adds = (_, cell) => cell % 200 < 4 ? 101 : 0 }]);
        using var hopeless = new Launch(stages: [new FakeStage { Fails = region => region == 1, IsFirst = true }]);
        using var riverless = new Launch();
        var noLakes = new BodyMap(map.Grid, [.. map.Layers.Where(layer => layer.Name != "lake"), new BodyLayer<float>("lake", new float[map.Grid.Count])]);
        var chunks = Enumerable.Range(0, 5).Select(_ => new SurfaceChunk()).ToArray();
        foreach (var (launch, k) in ((Launch, int)[])[(plain, 0), (broken, 1), (tooFar, 2), (tooSteep, 3), (riverless, 4)])
        {
            var ground = launch.Regions.Of(Plain, k == 4 ? noLakes : map, 1);
            var node = ground.Cut.NodeOf(0);
            launch.UntilExact(ground, node);
            Assert.True(ground.TryGround(node, out var surface));
            surface.Build(node, chunks[k]);
            Assert.Equal(k == 4, surface.SampleClass(CubeSphere.Direction(node.Face, (node.X + 0.5) / (1 << node.Level), (node.Y + 0.5) / (1 << node.Level))) is null);
        }

        // The same for each layer that only classes and rivers read, as none of them holds numbers of this kind. How young the
        // ground is shapes its height too, so there is no ground without that one.
        Assert.NotNull(new CoarseSurface(Plain, map).SampleClass(new(0, 0, 1)));
        Assert.All([ClimateStage.Temperature, ClimateStage.Cosine, ClimateStage.Sine, RainStage.Rain, DrainageStage.Lake], name =>
        {
            var odd = new BodyMap(map.Grid, [.. map.Layers.Where(layer => layer.Name != name), new BodyLayer<long>(name, new long[map.Grid.Count])]);
            Assert.Null(new CoarseSurface(Plain, odd).SampleClass(new(0, 0, 1)));
        });
        Assert.All(chunks, chunk => Assert.Equal(chunks[0].Heights.ToArray(), chunk.Heights.ToArray()));

        var stuck = hopeless.Regions.Of(Earth, map, 1);
        var top = stuck.Cut.NodeOf(0);
        var (inside, beside) = (Middle(top), Corner(top, 1, 5));
        hopeless.Until(() => stuck.StateOf(beside) == GroundState.Failed && stuck.StateOf(inside) == GroundState.Exact, "both end", stuck, inside, beside);
        Assert.False(stuck.TryGround(beside, out _));
        Assert.Equal(GroundState.Missing, stuck.StateOf(new NodeId(0, 0, 0, 0)));
    }

    // A region is made anew only when all is there that a wanted Node needs. So a Node that needs one solve must not wait for those that others
    // beside it need, whoever asks first.
    [Fact]
    public void Ground_ComesWithTheSolvesItNeeds_ThoughOthersOfItsRegionAreStillMade()
    {
        using var gate = new ManualResetEventSlim();
        using var launch = new Launch(stages: [new RegionHeightStage(), new FakeStage { Fails = region => region == 1 && !Waited(gate), Adds = (region, _) => region }]);
        var ground = launch.Regions.Of(Earth, Map(Earth), 1);
        var top = ground.Cut.NodeOf(0);
        var (inside, beside) = (Middle(top), Corner(top, 1, 5));
        try
        {
            launch.Until(() => ground.StateOf(inside) == GroundState.Exact, "the ground of one solve is made", ground, beside, inside, top);
            Assert.Equal([GroundState.Missing, GroundState.Missing], [ground.StateOf(beside), ground.StateOf(top)]);
        }
        finally
        {
            gate.Set();
        }

        launch.UntilExact(ground, beside, inside, top);

        // Small rivers need solves from farther off. A body whose Recipe asks for none narrower than its large ones doesn't wait for those.
        var needs = Array.ConvertAll((BodyRecipe[])[Earth, Earth with { SmallestRiver = 100_000 }], recipe =>
        {
            var cut = launch.Regions.Of(recipe, Map(Earth), 2).Cut;
            return Enumerable.Range(0, 64).Sum(n => cut.Needs(new NodeId(top.Face, top.Level + 3, n % 8, n / 8), new int[BakeRegions.MostNeeded]));
        });
        Assert.True(needs[1] < needs[0], $"Nodes of a region need {needs[1]} solves without small rivers, and {needs[0]} with them.");

        static bool Waited(ManualResetEventSlim gate)
        {
            gate.Wait(TestContext.Current.CancellationToken);
            return true;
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
    internal static SurfaceChunk[] BuildAll(NodeId[] nodes, Action<NodeId, SurfaceChunk, int> build)
    {
        var chunks = new SurfaceChunk[nodes.Length];
        Parallel.For(0, nodes.Length, k => build(nodes[k], chunks[k] = new SurfaceChunk(), k));
        return chunks;
    }

    // The points around a Node, one after another.
    internal static (int I, int J) OnEdge(int n)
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

    internal static void WaitFor(ManualResetEventSlim gate, GenContext context)
    {
        while (!gate.IsSet)
        {
            context.PausePoint();
            Thread.Yield();
        }
    }

    /// <summary>What a test's regions are made by.</summary>
    public enum Stages
    {
        /// <summary>Nothing but coarse ground.</summary>
        None,

        /// <summary>A made-up stage that changes every cell by as much as it may.</summary>
        AtTheirLimit,

        /// <summary>Those a game has.</summary>
        OfTheEngine,
    }

    internal sealed class Launch : IDisposable
    {
        private readonly TimeProvider _time;

        public Launch(string? folder = null, int threads = 3, RegionStage[]? stages = null, TimeProvider? time = null, int kept = 64, bool isDrawn = false, int waysAtOnce = 5_000)
        {
            Pool = new GenerationPool(new GenerationPoolOptions { Threads = threads, TeamThreads = threads, Priority = ThreadPriority.Normal });
            var cache = folder is null ? null : new AssetCache(new AssetCacheOptions { Directory = folder }, NullLogger.Instance, new FakeTimeProvider());
            _time = time ?? TimeProvider.System;
            Regions = new BodyRegions(Pool, cache, NullLogger.Instance, _time, stages ?? BodyRegions.DefaultStages()) { Kept = kept, IsDrawn = isDrawn, WaysAtOnce = waysAtOnce };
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

    // Adds to the heights before it, or gives level ground as a chain's first.
    internal sealed class FakeStage(int version = 1) : RegionStage<NoParameters>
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
        launch.Until(
            () =>
            {
                // Asked for first and taken in after, or the pool is idle as nothing has been asked for yet.
                ground.Want(wants);
                ground.Want(ahead.AsSpan(0, who.Wants(ground, ahead)));
                launch.Regions.Integrate();
                return !ground.TryStep(out _) && launch.Pool.Stats is { Queued: 0, Running: 0, Finished: 0 };
            },
            "all ahead is made and drawn");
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
