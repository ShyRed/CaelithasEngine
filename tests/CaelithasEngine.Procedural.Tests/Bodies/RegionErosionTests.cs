using System.Collections.Concurrent;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>Rivers at work on a Bake Region: they shape the land within what the stage promises, leave the shore where it was, and
/// neighbours' solves hold the same waters and fit together.</summary>
public sealed class RegionErosionTests
{
    private static readonly ConcurrentDictionary<BodyRecipe, Lazy<CoarseWear>> Worn = new();

    // Heights and radii at the ends of what a Recipe allows. Two regions side by side, the first at a corner of the cube; on one
    // body they lie on two of its faces.
    [Theory]
    [InlineData("Earth's size")]
    [InlineData("high relief")]
    [InlineData("the smallest", Traits = ["Category", "Slow"])]
    public void Rivers_OnNeighbouringRegions_ShapeTheLand_AndFitTogether(string world)
    {
        var recipe = world switch
        {
            "high relief" => new BodyRecipe { Relief = 3 },
            "the smallest" => new BodyRecipe { Radius = BodyRecipe.MinRadius, OceanShare = 0.3 },
            _ => new BodyRecipe(),
        } with { Seed = 1 };
        Span<int> regions = stackalloc int[BakeRegions.MostSharing];
        Span<double> shares = stackalloc double[BakeRegions.MostSharing];
        var cut = new BakeRegions(64);
        var wear = Wear(recipe);
        var waters = wear.Waters;
        var limit = HeightLimits.Of(new BodyInput(recipe)).Scale;
        var first = cut.SolveGrid(0);
        cut.Shares(first.BodyCell(((BakeRegions.MarginRows + 40) * first.Side) + BakeRegions.MarginRows - 1), regions, shares);
        var solves = Array.ConvertAll([0, world == "the smallest" ? regions[0] : 1], region => (Region: region, Grid: cut.SolveGrid(region), Ground: Solve(recipe, region)));
        foreach (var (region, grid, (before, after, _)) in solves)
        {
            var (moved, land) = (0.0, 0);
            for (var cell = 0; cell < grid.Count; cell++)
            {
                if (grid.BodyCell(cell) < 0)
                {
                    continue;
                }

                var change = after[cell] - before[cell];
                Assert.InRange(change, (-HeightLimits.Down * limit) - 0.01, (HeightLimits.Up * limit) + 0.01);
                Assert.True(before[cell] >= 0 == after[cell] >= 0, $"Region {region}: cell {cell} went from {before[cell]} m to {after[cell]} m.");
                if (change != 0 && waters.At(grid.BodyCell(cell), before[cell], out _) != Water.River)
                {
                    var isShore = before[cell] < 0 || Enumerable.Range(0, BodyGrid.Slots).Any(slot => grid.Neighbour(cell, slot) is >= 0 and var next && before[next] < 0);
                    Assert.False(isShore, $"Region {region}: the shore moved at cell {cell}.");
                    var bed = change < 0 ? wear.Bed.Sample(grid.Direction(cell), out _) : double.MinValue;
                    Assert.True(after[cell] >= Math.Min(before[cell], bed) - 0.01, $"Region {region}: a stream at cell {cell} lies at {after[cell]} m, deeper than a large river would at {bed:F0} m.");
                }

                (moved, land) = before[cell] >= 0 ? (moved + Math.Abs(change), land + 1) : (moved, land);
            }

            Assert.True(moved > 20 * limit * land, $"Region {region} moved by {moved / land:F1} m on average.");
        }

        // Free land where both are mixed.
        var (one, two) = (solves[0], solves[1]);
        var apart = new List<double>();
        for (var cell = 0; cell < one.Grid.Count; cell++)
        {
            var number = one.Grid.BodyCell(cell);
            if (number < 0 || one.Ground.Before[cell] < 0 || cut.Shares(number, regions, shares) is var count && !(regions[..count].Contains(one.Region) && regions[..count].Contains(two.Region)))
            {
                continue;
            }

            var other = two.Ground.After[two.Grid.IndexOfBody(number)];
            if (waters.At(number, one.Ground.Before[cell], out _) != Water.None)
            {
                Assert.True(one.Ground.After[cell] == other, $"Held water differs at cell {number}.");
            }
            else
            {
                apart.Add(Math.Abs(one.Ground.After[cell] - other));
            }
        }

        apart.Sort();
        Assert.True(apart.Count > 500, $"Only {apart.Count} cells of land are mixed between {one.Region} and {two.Region}.");
        Assert.True(apart[(int)(0.99 * apart.Count)] < 10 * limit, $"One cell in a hundred lies over {apart[(int)(0.99 * apart.Count)]:F1} m apart.");
        RiversAreTheSame(cut, wear, new MapShape(recipe, SharedBodies.Bake(recipe)), (one.Region, one.Ground.Kept), (two.Region, two.Ground.Kept));
    }

    // Two regions made from these two solves alone hold the same rivers to the bit where both say that they won't change, bends and
    // all, and rivers end in water.
    private static void RiversAreTheSame(BakeRegions cut, CoarseWear wear, MapShape shape, params (int Region, BodyMap Solve)[] solves)
    {
        var made = Array.ConvertAll(solves, own => Rivers(cut, wear, shape, own.Region, need => Array.Find(solves, solve => solve.Region == need).Solve));
        var (one, two) = (AssertSame(made[0], made[1]), AssertSame(made[1], made[0]));
        Assert.True(one > 100 && one == two, $"{one} and {two} reaches are the same.");

        var (rivers, dry, rises) = (made[0].Rivers, 0, 0);
        var ground = new FineGround(shape, BodyGrid.Whole(cut.FineSize));
        foreach (var river in rivers.Rivers)
        {
            dry += river.End == RiverEnd.DryGround ? 1 : 0;
            if (river.End == RiverEnd.Water)
            {
                var (cell, level) = (rivers.CellOf(river.First), rivers.LevelOf(river.First));
                Assert.True(wear.Waters.At(cell, ground.At(cell), out _) != Water.None || made[0].Lakes.ToArray().Any(lake => lake.Level == level), $"A river ends at cell {cell} as if in water, but there is none.");
            }
        }

        for (var node = 0; node < rivers.Nodes; node++)
        {
            rises += rivers.DownOf(node) is >= 0 and var down && rivers.LevelOf(down) > rivers.LevelOf(node) ? 1 : 0;
        }

        Assert.True(dry <= 0.01 * rivers.Rivers.Length && rises <= 0.01 * rivers.Nodes, $"{dry} of {rivers.Rivers.Length} rivers end on dry ground, and {rises} of {rivers.Nodes} reaches rise.");
    }

    // At a cube's corner, where three regions meet, from every solve they need: any two have the same rivers. And what a region said
    // wouldn't change, when only half of its solves were there, is as it was.
    [Fact]
    [Trait("Category", "Slow")]
    public void RegionRivers_AtACubesCorner_AreTheSame_WhoeverAsksAndWhateverIsMissing()
    {
        var recipe = new BodyRecipe { Seed = 1 };
        var (cut, wear, shape) = (new BakeRegions(64), Wear(recipe), new MapShape(recipe, SharedBodies.Bake(recipe)));
        Span<int> who = stackalloc int[BakeRegions.MostSharing];
        Span<double> shares = stackalloc double[BakeRegions.MostSharing];
        var regions = who[..cut.Shares(0, who, shares)].ToArray();
        Assert.Equal(3, regions.Length);
        var solves = regions.SelectMany(region => cut.Needs(region)).Distinct().ToDictionary(region => region, region => Solve(recipe, region).Kept);
        var made = Array.ConvertAll(regions, region => Rivers(cut, wear, shape, region, need => solves[need]));
        var (shared, kept) = (0, 0);
        for (var k = 0; k < 3; k++)
        {
            shared += AssertSame(made[k], made[(k + 1) % 3]);
            var early = Rivers(cut, wear, shape, regions[k], need => need == regions[k] || need % 2 == 0 ? solves[need] : null);
            kept += AssertSame(early, made[k]);
        }

        // Here rivers join others only in ground whose solves come later: a sixteenth of them were side rivers to some and not to others, by what was there.
        recipe = new BodyRecipe { Seed = 12 };
        (wear, shape) = (Wear(recipe), new MapShape(recipe, SharedBodies.Bake(recipe)));
        solves = cut.Needs(14).ToDictionary(region => region, region => Solve(recipe, region).Kept);
        kept += AssertSame(Rivers(cut, wear, shape, 14, need => need % 2 == 0 ? solves[need] : null), Rivers(cut, wear, shape, 14, need => solves[need]));
        Assert.True(shared > 100 && kept > 5_000, $"{shared} reaches in two regions, {kept} known early.");
    }

    // Water never runs up: from any place of a river of any size to the lake or the sea it ends in, over every joint. Rivers come down to the
    // hills' foot, each region works that out for itself, and where two solves differ a little a level could rise. These two bodies are the ones
    // on which it did.
    [Theory]
    [InlineData(338112)]
    [InlineData(12)]
    [InlineData(12, true)]
    [Trait("Category", "Slow")]
    public void Levels_OnEveryWayToTheSea_NeverRise(ulong seed, bool hasLakes = false)
    {
        var recipe = new BodyRecipe { Seed = seed, Lakes = hasLakes ? Lakes.Natural : new Lakes() };
        var (cut, wear, shape) = (new BakeRegions(64), Wear(recipe), new MapShape(recipe, SharedBodies.Bake(recipe)));
        var solves = new BodyMap[cut.Count];
        Parallel.For(0, cut.Count, region => solves[region] = Solve(recipe, region).Kept);
        var (large, small) = (Rises("the body", wear.BodyWaters.Rivers, _ => true), 0);
        for (var region = 0; region < cut.Count; region++)
        {
            var made = Rivers(cut, wear, shape, region, need => solves[need]);
            small += Rises($"region {region}", made.Rivers, cell => made.IsFinal(cell) && cut.RegionOf(cell) == region);
        }

        Assert.True(large > 1_000 && small > 10_000, $"{large} reaches of large rivers and {small} of small ones.");

        // Each reach from its own node to the next one's level or the joint's.
        static int Rises(string where, RiverNetwork rivers, Func<int, bool> isSeen)
        {
            var seen = 0;
            for (var node = 0; node < rivers.Nodes; node++)
            {
                if (rivers.DownOf(node) < 0 || !isSeen(rivers.CellOf(node)))
                {
                    continue;
                }

                var reach = rivers.Reach(node);
                var (from, to) = (reach.LevelAt(0), reach.LevelAt(1));
                Assert.True(to <= from + 0.001, $"In {where} a river of {RiverShape.WidthOf(rivers.DischargeOf(node)):F0} m rises by {to - from:F3} m, from {from:F2} m at cell {rivers.CellOf(node)}, {reach.At(0).Direction}. The levels of the nodes ahead: {string.Join(", ", Ahead(rivers, node).Take(8))}.");
                seen++;
            }

            return seen;
        }
    }

    // No river's water falls downstream by more than seeps or the air takes: inside a region and where small rivers join a large one by nothing at all, and where
    // one crosses into the next region, whose solve drains some land another way, by little a cell. Two such places on one river may add up. Before, these bodies
    // had 182, 145 and 1,516 joints where the large river had less, and up to 99 of 100 parts were lost at one.
    [Theory]
    [InlineData("Earth's size", 47)]
    [InlineData("Earth's size", 338112)]
    [InlineData("small and wet", 4)]
    [InlineData("with lakes the air takes water from", 12)]
    [Trait("Category", "Slow")]
    public void Water_OnEveryWayToTheSea_FallsByNoMoreThanSeeps(string world, ulong seed)
    {
        const double Seeps = 2.0 / RegionRivers.Carried;
        var recipe = world switch
        {
            "small and wet" => new BodyRecipe { Radius = 1_000_000, OceanShare = 0.4, RainFactor = 2, SmallestRiver = 2 },
            "with lakes the air takes water from" => new BodyRecipe { Lakes = Lakes.Natural },
            _ => new BodyRecipe(),
        } with { Seed = seed };
        var sums = RiverSums.Of(recipe, SharedBodies.Bake(recipe), threads: 4);
        Assert.True(sums.Cells is { Small: > 20_000, Large: > 1_000 }, $"{sums.Cells} cells of rivers.");

        var losses = sums.Gaps.Where(gap => gap.IsLoss).ToArray();
        var joints = losses.Where(gap => gap.Cause is RiverSums.Cause.Joint or RiverSums.Cause.Source && gap.Lost > (recipe.Lakes.Evaporation > 0 ? Seeps : 0)).ToArray();
        Assert.True(joints.Length == 0, $"Large rivers have less than small ones bring: {string.Join("; ", joints.Take(8))}.");
        var inside = losses.Where(gap => gap.Cause == RiverSums.Cause.Other && recipe.Lakes.Evaporation == 0 && gap.Lost > Seeps).ToArray();
        Assert.True(inside.Length == 0, $"Inside a region water is lost: {string.Join("; ", inside.Take(8))}.");
        var ways = losses.Where(gap => gap.Cause == RiverSums.Cause.Large ? gap.Width < gap.Widest * 0.99999 : gap.Lost > Seeps).ToArray();
        Assert.True(ways.Length == 0, $"Rivers lose more than seeps: {string.Join("; ", ways.Take(8))}.");
    }

    private static IEnumerable<string> Ahead(RiverNetwork rivers, int node)
    {
        for (; node >= 0; node = rivers.DownOf(node))
        {
            yield return FormattableString.Invariant($"{rivers.LevelOf(node):F2}");
        }
    }

    private static RegionRivers Rivers(BakeRegions cut, CoarseWear wear, MapShape shape, int region, Func<int, BodyMap?> solveOf)
    {
        var given = Array.ConvertAll(cut.Needs(region), need => solveOf(need));
        var made = RegionRivers.Of(cut, region, cut.Finish(region, RegionSolveGenerator.Layer, given).Cells, given, shape, wear.BodyWaters, least: 0.01);
        while (!made.RiverEnds.Go(1_000 + region))
        {
            // Pieces of any size give the same.
        }

        return made;
    }

    // Every reach of the first that both say is final is in the other. How many there are.
    private static int AssertSame(RegionRivers one, RegionRivers two)
    {
        var others = Enumerable.Range(0, two.Rivers.Nodes).Where(node => two.Rivers.DownOf(node) >= 0).GroupBy(two.Rivers.CellOf).ToDictionary(cell => cell.Key, cell => cell.ToArray());
        var same = 0;
        for (var node = 0; node < one.Rivers.Nodes; node++)
        {
            var cell = one.Rivers.CellOf(node);
            if (one.Rivers.DownOf(node) < 0 || !one.IsFinal(cell) || !two.IsFinal(cell))
            {
                continue;
            }

            // A lake's cell may be the source of several.
            var (reach, found) = (one.Rivers.Reach(node), false);
            foreach (var other in others.GetValueOrDefault(cell, []))
            {
                var there = two.Rivers.Reach(other);
                found |= there.At(0) == reach.At(0) && there.At(0.3) == reach.At(0.3) && there.At(1) == reach.At(1) && two.RiverEnds.Reach(other).End == one.RiverEnds.Reach(node).End && two.Rivers.Joins(other) == one.Rivers.Joins(node);
            }

            Assert.True(found, $"The river at cell {cell} isn't the same in both.");
            same++;
        }

        return same;
    }

    [Theory]
    [InlineData("no rain")]
    [InlineData("no relief, all land")]
    [InlineData("no relief, all sea")]
    public void Ground_WithoutWaterOrHeights_StaysToTheBit(string world)
    {
        var recipe = world switch
        {
            "no rain" => new BodyRecipe { Rainfall = 0 },
            _ => new BodyRecipe { Relief = 0, OceanShare = world.EndsWith("sea", StringComparison.Ordinal) ? 1 : 0 },
        } with { Seed = 1 };
        var (before, after, _) = Solve(recipe, 1);
        Assert.Equal(before, after);
    }

    // The region at a cube corner, on one thread and on a team of four as in a game. Without lakes, and with those the air takes water from:
    // less comes down the large rivers then, so the ground differs too.
    [Theory]
    [InlineData(false, "edf35d63f9aeb2d718f1492e203c51ce", "346aaabe675356000314128d1c55bb48")]
    [InlineData(true, "7d58f43540290fdf54fc3bf8bcdf4cc0", "8aa54c95463805e918be1b8977da9065")]
    public void Ground_OnAnyThreads_HasThePinnedBits(bool hasLakes, string pinnedGround, string pinnedRivers)
    {
        var recipe = new BodyRecipe { Seed = 1, Lakes = hasLakes ? Lakes.Natural : new Lakes() };
        var seen = new Watching();
        using (var launch = new BodyRegionsTests.Launch(threads: 4, stages: [new RegionHeightStage(), new RegionErosionStage(), seen]))
        {
            var ground = launch.Regions.Of(recipe, SharedBodies.Bake(recipe), 1);
            var node = ground.Cut.NodeOf(0);
            launch.Until(() => seen.Ground.ContainsKey(0) || ground.StateOf(node) == GroundState.Exact, "the region is solved", ground, node);
        }

        var (_, alone, kept) = Solve(recipe, 0);
        Assert.True(seen.Ground.TryGetValue(0, out var solved), "The stage failed, so the game got plain ground.");
        Assert.Equal(alone, solved);
        using var hash = new GoldenHash();
        hash.Add<float>(alone);

        // And its rivers, as far as this solve alone gives them.
        var (cut, wear) = (new BakeRegions(64), Wear(recipe));
        BodyMap?[] given = [.. cut.Needs(0).Select(need => need == 0 ? kept : null)];
        var made = RegionRivers.Of(cut, 0, cut.Finish(0, RegionSolveGenerator.Layer, given).Cells, given, new MapShape(recipe, SharedBodies.Bake(recipe)), wear.BodyWaters, least: 10);
        using var rivers = new GoldenHash();
        for (var node = 0; node < made.Rivers.Nodes; node++)
        {
            rivers.Add(made.Rivers.CellOf(node)).Add(made.Rivers.WaterOf(node)).Add(made.Rivers.LevelOf(node));
        }

        foreach (var lake in made.Lakes)
        {
            rivers.Add(lake.Id).Add(lake.Level).Add(lake.Cells);
        }

        Assert.True(made.Rivers.Nodes > 1_000, $"{made.Rivers.Nodes} nodes.");
        Assert.Equal((pinnedGround, pinnedRivers), (hash.ToString(), rivers.ToString()));
    }

    // Laid out once a body, as in a game, though more slowly: a game lays more at once and gets the same.
    private static CoarseWear Wear(BodyRecipe recipe) => Worn.GetOrAdd(recipe, static asked => new Lazy<CoarseWear>(() =>
    {
        var map = SharedBodies.Bake(asked);
        var wear = CoarseWear.Of(asked, map, new MapShape(asked, map))!;
        while (!wear.Lay(10) || !wear.BodyWaters.Ends.Go(10))
        {
        }

        return wear;
    })).Value;

    // The ground before and after, and what a game keeps of the solve.
    private static (float[] Before, float[] After, BodyMap Kept) Solve(BodyRecipe recipe, int region)
    {
        var map = SharedBodies.Bake(recipe);
        var (grid, body, context) = (new BakeRegions(64).SolveGrid(region), new BodyInput(recipe), new GenContext(new GenScratch(1 << 20)));
        var input = new RegionStageInput(grid, region, map, new MapShape(recipe, map), Wear(recipe), new BodyMap(grid));
        var before = new RegionHeightStage().For(body).Run(input, context);
        var after = new RegionErosionStage().For(body).Run(input with { Before = before }, context);
        var (was, isNow) = (before.Layer<float>("height").Values.ToArray(), after.Layer<float>("height").Values.ToArray());
        var change = new float[was.Length];
        for (var cell = 0; cell < change.Length; cell++)
        {
            change[cell] = grid.BodyCell(cell) < 0 ? 0 : (float)((double)isNow[cell] - was[cell]);
        }

        return (was, isNow, new BodyMap(grid, [new BodyLayer<float>(RegionSolveGenerator.Layer, change), after.Layer<int>(RegionRivers.Ways), after.Layer<float>(RegionRivers.Flow)]));
    }

    // A last stage that changes nothing and keeps what it was given.
    private sealed class Watching : RegionStage<NoParameters>
    {
        public ConcurrentDictionary<int, float[]> Ground { get; } = new();

        public override string Id => "watching";

        public override int Version => 1;

        protected override NoParameters Read(BodyInput body) => default;

        protected override ChangeLimit Limit(NoParameters parameters) => default;

        protected override BodyMap Run(NoParameters parameters, RegionStageInput input, GenContext context)
        {
            Ground[input.Region] = input.Before.Layer<float>("height").Values.ToArray();
            return input.Before;
        }
    }
}
