using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>The lakes of a body's Bake Regions and the beds of its dry basins, on the ground a game stands on: water in all their cells at one level, flat
/// floors, shores without a leap, rivers that meet them, and the same lake from every region that has a part of it.</summary>
public sealed class SmallLakeTests
{
    [Theory]
    [InlineData("like Earth", Traits = ["Category", "Slow"])]
    [InlineData("dry", Traits = ["Category", "Slow"])]
    [InlineData("every hollow full", Traits = ["Category", "Slow"])]
    [InlineData("young mountains", Traits = ["Category", "Slow"])]
    public void Lakes_OfAllRegions_HoldTheirWater_AndAreOneOverEdges(string world)
    {
        var recipe = world switch
        {
            "dry" => new BodyRecipe { Seed = 1, OceanShare = 0.3, MeanTemperature = 298, Lakes = Lakes.Natural },
            "every hollow full" => new BodyRecipe { Seed = 1, Lakes = Lakes.Natural with { Evaporation = 0 } },
            "young mountains" => new BodyRecipe { Seed = 1, Relief = 1.5, Landforms = new Landforms { YoungRanges = Landforms.MostYoungRanges }, Lakes = Lakes.Natural },
            _ => new BodyRecipe { Seed = 1, Lakes = Lakes.Natural },
        };
        var body = new Made(recipe);
        var (fine, size) = (BodyGrid.Whole(body.Cut.FineSize), RiverField.SizeOf(recipe.Radius, body.Cut.FineSize));
        var random = new Random(3);
        var (cells, islands, shared, lakes, outside, over, points) = (0, 0, 0, 0, 0, 0, 0);
        var (first, steps) = ("", new List<string>());
        var (floors, rough) = (0, new List<string>());
        for (var region = 0; region < body.Cut.Count; region++)
        {
            lakes += body.Rivers[region].Lakes.Length;
            if (body.Small[region].Lakes is not { } field)
            {
                continue;
            }

            var ground = body.Ground[region];
            var own = Enumerable.Range(0, fine.Count).Where(cell => body.Cut.RegionOf(cell) == region).ToArray();
            var wet = own.Where(cell => field.At(fine.Direction(cell)).Weight > LakeField.Shore).ToArray();
            foreach (var cell in wet)
            {
                var place = fine.Direction(cell);
                var (near, liquid) = (field.At(place), ground.SampleLiquid(place));
                Assert.True(liquid.IsLake && Math.Abs(liquid.Level - near.Level) < 1e-3, $"Region {region}, cell {cell}: a lake at {near.Level} m has liquid at {liquid.Level} m.");
                islands += ground.Sample(place).Height >= near.Level ? 1 : 0;
                cells++;
            }

            // Half a metre over where rivers end, but for their beds: no hill, and nothing one would have to walk around.
            foreach (var cell in own)
            {
                var place = Near(fine.Direction(cell), 0.5 / fine.Size);
                if (All(place) is { Weight: 0, Beds: { Weight: > 0.6 } bed } && IsIn(place, region) && ground.SampleLiquid(place).RiverWidth <= 0)
                {
                    floors++;
                    if (Math.Abs(H(place) - bed.Nearest - (0.5 * size)) > 0.4 * size)
                    {
                        rough.Add($"{H(place) - bed.Nearest:F2} m in region {region}, weight {bed.Weight:F2}");
                    }
                }
            }

            var shores = own.Where(cell => field.At(fine.Direction(cell)).Weight is > 0 and < LakeField.Shore || All(fine.Direction(cell)).Beds.Weight is > 0 and < 0.9).ToArray();
            for (var n = 0; n < 40 && shores.Length > 0; n++)
            {
                // Three metres on, then always the half that differs more: what is left is a leap.
                var a = Near(fine.Direction(shores[random.Next(shores.Length)]), 1.0 / fine.Size);
                var b = Near(a, 3 * size / recipe.Radius);
                if (!IsIn(a, region) || !IsIn(b, region))
                {
                    continue;
                }

                for (var k = 0; k < 12; k++)
                {
                    var middle = Unit(a + b);
                    (a, b) = Math.Abs(H(a) - H(middle)) > Math.Abs(H(middle) - H(b)) ? (a, middle) : (middle, b);
                }

                Assert.True(Math.Abs(H(a) - H(b)) < 0.05 * size, $"Region {region}: the ground leaps by {H(a) - H(b)} m at {a}, weight {field.At(a).Weight}.");

                // What a Node there promises.
                var level = random.Next(body.Cut.NodeOf(region).Level, 17);
                var node = CubeSphere.NodeAt(a, level);
                if (!ground.Holds(node))
                {
                    continue;
                }

                var (bounds, liquids, error) = (ground.Bounds(node), ground.LiquidBounds(node), ground.NodeError(node, level));
                for (var k = 0; k < 24; k++)
                {
                    var (i, j) = (random.Next(SurfaceChunk.Quads), random.Next(SurfaceChunk.Quads));
                    var (u, v) = (random.NextDouble(), random.NextDouble());
                    (u, v) = u + v > 1 ? (1 - u, 1 - v) : (u, v);
                    var (p, q, r) = (H(CubeSphere.LatticeDirection(node, i, j, 64)), H(CubeSphere.LatticeDirection(node, i + 1, j, 64)), H(CubeSphere.LatticeDirection(node, i, j + 1, 64)));
                    var scale = 1.0 / (64L << level);
                    var here = CubeSphere.Direction(node.Face, ((node.X * 64L) + i + u) * scale, ((node.Y * 64L) + j + v) * scale);
                    var off = Math.Abs((p * (1 - u - v)) + (q * u) + (r * v) - H(here));
                    (points, over) = (points + 1, over + (off > error ? 1 : 0));
                    var stands = ground.SampleLiquid(here).Level;
                    if (H(here) < bounds.Min || H(here) > bounds.Max || stands > liquids.Max)
                    {
                        outside++;
                        first = first.Length > 0 ? first : $"{H(here):F1} m with water at {stands:F1} isn't in {bounds.Min:F1} to {bounds.Max:F1} with water up to {liquids.Max:F1} on level {level}";
                    }
                }
            }

            // Along each edge both regions have the same ground and the same water, to the bit.
            var home = body.Cut.NodeOf(region);
            for (var side = 0; side < 2; side++)
            {
                var (x, y) = side == 0 ? (home.X + 1, home.Y) : (home.X, home.Y + 1);
                if (Math.Max(x, y) >= 1 << home.Level)
                {
                    continue;
                }

                var other = new NodeId(home.Face, home.Level, x, y);
                var there = body.Ground[body.Cut.RegionOf(other)];
                for (var k = 1; k < 2_048; k++)
                {
                    var place = side == 0 ? CubeSphere.LatticeDirection(home, 2_048, k, 2_048) : CubeSphere.LatticeDirection(home, k, 2_048, 2_048);
                    if (field.At(place).IsNone)
                    {
                        continue;
                    }

                    var (one, two) = ((ground.Sample(place).Height, ground.SampleLiquid(place)), (there.Sample(place).Height, there.SampleLiquid(place)));
                    Assert.True(one == two, $"Regions {region} and {body.Cut.RegionOf(other)} differ at {place}: {one} and {two}.");
                    shared++;
                }
            }

            double H(double3 place) => ground.Sample(place).Height;

            // The body's and the region's, as its ground has them.
            LakeField.Near All(double3 place)
            {
                var near = default(LakeField.Near);
                body.Held.AddTo(ref near, place, field);
                field.AddTo(ref near, place);
                return near;
            }
        }

        // While solves are missing, a Node that has all it waits for is as it will always be. And no river runs uphill for a lake: not one that ends in it,
        // nor one that leaves it, nor one that only passes.
        var (early, met) = (0, 0);
        for (var region = 0; region < body.Cut.Count; region++)
        {
            if (body.Small[region].Lakes is not { } field)
            {
                continue;
            }

            var home = body.Cut.NodeOf(region);
            var nodes = Enumerable.Range(0, 64).Select(k => new NodeId(home.Face, home.Level + 3, (home.X * 8) + (k % 8), (home.Y * 8) + (k / 8))).Where(node => field.LevelsIn(node) is var levels && levels.Lowest <= levels.Highest).ToArray();
            foreach (var node in nodes.OrderBy(_ => random.Next()).Take(3))
            {
                var needs = body.Cut.Needs(node);
                var alone = body.Of(region, need => needs.Contains(need)).Ground;
                Assert.True(alone.Holds(node));
                for (var k = 0; k < 81; k++)
                {
                    var place = CubeSphere.LatticeDirection(node, k % 9, k / 9, 8);
                    var (was, isNow) = ((alone.Sample(place).Height, alone.SampleLiquid(place)), (body.Ground[region].Sample(place).Height, body.Ground[region].SampleLiquid(place)));
                    Assert.True(was == isNow, $"In {node} the ground at {place} was {was} from {needs.Length} solves, and is {isNow}.");
                    early++;
                }
            }

            foreach (var ends in (RiverEnds[])[body.Rivers[region].RiverEnds, body.Large])
            {
                for (var river = 0; river < ends.Rivers.Nodes; river++)
                {
                    var from = ends.Rivers.CellOf(river);
                    if (ends.Rivers.DownOf(river) < 0 || !ends.HasWater(river) || body.Cut.RegionOf(from) != region || (!ReferenceEquals(ends, body.Large) && !body.Rivers[region].IsFinal(from)))
                    {
                        continue;
                    }

                    var reach = ends.Reach(river);
                    if (Enumerable.Range(0, 21).All(k => AnyAt(reach.At(reach.End * k / 20).Direction) == 0))
                    {
                        continue;
                    }

                    // Its line cuts a bend here and there and runs over the bank, so only where that is in the middle half of the river.
                    met++;
                    var (last, rises) = (double.NaN, 0.0);
                    for (var k = 0; k <= 400; k++)
                    {
                        var place = reach.At(reach.End * k / 400).Direction;
                        if (!IsIn(place, region))
                        {
                            break;
                        }

                        var liquid = body.Ground[region].SampleLiquid(place);
                        if (WeightAt(place) < LakeField.Shore && Math.Abs(liquid.Across) < liquid.RiverWidth / 4)
                        {
                            rises += liquid.Level > last ? liquid.Level - last : 0;
                            last = liquid.Level;
                        }
                    }

                    if (rises > 2)
                    {
                        steps.Add($"{rises:F1} m from cell {from}");
                    }
                }
            }

            double WeightAt(double3 place) => Math.Max(field.At(place).Weight, body.Held.At(place).Weight);

            double AnyAt(double3 place) => Math.Max(WeightAt(place), Math.Max(field.At(place).Beds.Weight, body.Held.At(place).Beds.Weight));
        }

        // Without a lake near one in 2,000 does, where rivers join.
        Assert.True(early > 1_000 && met > 500, $"{early} places from fewer solves, {met} rivers.");
        Assert.True(steps.Count <= 0.005 * met, $"The water of {steps.Count} of {met} rivers near a lake runs uphill: {string.Join("; ", steps.Take(12))}.");
        Assert.True(lakes > 50 && cells > 200 && shared > 50, $"{lakes} lakes with {cells} cells, {shared} places on edges.");
        Assert.True(world == "dry" ? floors > 200 : floors > 0 || recipe.Lakes.Evaporation == 0, $"{floors} places on dry floors.");
        Assert.True(rough.Count <= 0.01 * floors, $"{rough.Count} of {floors} places on a dry floor aren't flat: {string.Join("; ", rough.Take(12))}.");
        Assert.True(islands < 0.03 * cells, $"{islands} of {cells} cells are islands.");
        Assert.True(outside == 0, $"{outside} of {points} places are out of their Node's bounds: {first}.");
        Assert.True(over <= points / 1_000, $"{over} of {points} places are farther off their Node's grid than it says.");

        bool IsIn(double3 place, int region) => body.Cut.RegionOf(CubeSphere.NodeAt(place, body.Cut.NodeOf(0).Level)) == region;

        double3 Near(double3 place, double most)
        {
            var way = new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
            return Unit(place + (way * (most * random.NextDouble() / way.Length())));
        }

        static double3 Unit(double3 way) => way * (1 / way.Length());
    }

    // All regions of a body, from all their solves.
    private sealed class Made
    {
        public Made(BodyRecipe recipe)
        {
            var map = SharedBodies.Bake(recipe);
            var shape = new MapShape(recipe, map);
            var wear = CoarseWear.Of(recipe, map, shape)!;
            wear.Lay(int.MaxValue);
            wear.BodyWaters.Ends.Go(int.MaxValue);
            Cut = new BakeRegions(map.Grid.Size) { Looks = RegionRivers.LooksFrom };
            var whole = BodyGrid.Whole(Cut.FineSize);
            var held = wear.BodyWaters.Lakes!;
            var coarse = new MapGround(shape, new RiverField(recipe.Seed, recipe.Radius, Cut.FineSize, wear.BodyWaters, 1, held), shape.LevelErrors(octaves: MapGround.SmoothOctaves));
            var errors = coarse.LevelErrors(shape.Strongest);
            (Held, Large) = (held, wear.BodyWaters.Ends);
            var solves = new BodyMap[Cut.Count];
            Parallel.For(0, Cut.Count, new ParallelOptions { MaxDegreeOfParallelism = 6 }, region => solves[region] = Solve(region));
            Of = (region, isThere) =>
            {
                var given = Array.ConvertAll(Cut.Needs(region), need => isThere(need) ? solves[need] : null);
                var finished = Cut.Finish(region, RegionSolveGenerator.Layer, given);
                var rivers = RegionRivers.Of(Cut, region, finished.Cells, given, shape, wear.BodyWaters, least: 10);
                rivers.RiverEnds.Go(int.MaxValue);
                var small = rivers.ByCell();
                return (rivers, small, new FineSurface(finished, coarse, small, errors, new LiquidSample(LiquidKind.Water, 0), recipe.Radius, null));
            };
            (Rivers, Small, Ground) = (new RegionRivers[Cut.Count], new RiverCells[Cut.Count], new FineSurface[Cut.Count]);
            Parallel.For(0, Cut.Count, new ParallelOptions { MaxDegreeOfParallelism = 6 }, region =>
            {
                (Rivers[region], Small[region], Ground[region]) = Of(region, _ => true);
            });

            BodyMap Solve(int region)
            {
                var (grid, body, context) = (Cut.SolveGrid(region), new BodyInput(recipe), new GenContext(new GenScratch(1 << 20)));
                var input = new RegionStageInput(grid, region, map, shape, wear, new BodyMap(grid));
                var before = new RegionHeightStage().For(body).Run(input, context);
                var after = new RegionErosionStage().For(body).Run(input with { Before = before }, context);
                var (was, isNow, change) = (before.Layer<float>("height"), after.Layer<float>("height"), new float[grid.Count]);
                for (var cell = 0; cell < change.Length; cell++)
                {
                    change[cell] = grid.BodyCell(cell) < 0 ? 0 : (float)((double)isNow[cell] - was[cell]);
                }

                return new BodyMap(grid, [new BodyLayer<float>(RegionSolveGenerator.Layer, change), after.Layer<int>(RegionRivers.Ways), after.Layer<float>(RegionRivers.Flow)]);
            }
        }

        /// <summary>One region's from some of its solves.</summary>
        public Func<int, Func<int, bool>, (RegionRivers Rivers, RiverCells Small, FineSurface Ground)> Of { get; }

        public LakeField Held { get; }

        public RiverEnds Large { get; }

        public BakeRegions Cut { get; }

        public RegionRivers[] Rivers { get; }

        public RiverCells[] Small { get; }

        public FineSurface[] Ground { get; }
    }
}
