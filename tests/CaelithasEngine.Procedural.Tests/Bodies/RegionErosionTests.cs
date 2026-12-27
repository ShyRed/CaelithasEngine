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
    [InlineData("the smallest")]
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
        foreach (var (region, grid, (before, after)) in solves)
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
        var (before, after) = Solve(recipe, 1);
        Assert.Equal(before, after);
    }

    // The region at a cube corner, on one thread and on a team of four as in a game.
    [Fact]
    public void Ground_OnAnyThreads_HasThePinnedBits()
    {
        var recipe = new BodyRecipe { Seed = 1 };
        var seen = new Watching();
        using (var launch = new BodyRegionsTests.Launch(threads: 4, stages: [new RegionHeightStage(), new RegionErosionStage(), seen]))
        {
            var ground = launch.Regions.Of(recipe, SharedBodies.Bake(recipe), 1);
            var node = ground.Cut.NodeOf(0);
            launch.Until(() => seen.Ground.ContainsKey(0) || ground.StateOf(node) == GroundState.Exact, "the region is solved", ground, node);
        }

        var alone = Solve(recipe, 0).After;
        Assert.True(seen.Ground.TryGetValue(0, out var solved), "The stage failed, so the game got plain ground.");
        Assert.Equal(alone, solved);
        using var hash = new GoldenHash();
        Assert.Equal("c117880c2a93e3f026eac63e4f641155", hash.Add<float>(alone).ToString());
    }

    // Laid out once a body, as in a game, though more slowly: a game lays more at once and gets the same.
    private static CoarseWear Wear(BodyRecipe recipe) => Worn.GetOrAdd(recipe, static asked => new Lazy<CoarseWear>(() =>
    {
        var map = SharedBodies.Bake(asked);
        var wear = CoarseWear.Of(asked, map, new MapShape(asked, map))!;
        while (!wear.Lay(10))
        {
        }

        return wear;
    })).Value;

    private static (float[] Before, float[] After) Solve(BodyRecipe recipe, int region)
    {
        var map = SharedBodies.Bake(recipe);
        var (grid, body, context) = (new BakeRegions(64).SolveGrid(region), new BodyInput(recipe), new GenContext(new GenScratch(1 << 20)));
        var input = new RegionStageInput(grid, region, map, new MapShape(recipe, map), Wear(recipe), new BodyMap(grid));
        var before = new RegionHeightStage().For(body).Run(input, context);
        var after = new RegionErosionStage().For(body).Run(input with { Before = before }, context);
        return (before.Layer<float>("height").Values.ToArray(), after.Layer<float>("height").Values.ToArray());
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
