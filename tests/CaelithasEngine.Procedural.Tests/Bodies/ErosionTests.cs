using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>
/// Rivers at work on a body: they drain nearly all hollows, leave coasts where they were, the ground's mean temperature as it was
/// asked for and ground without water as it stood, cut deeper with more rain, and slope as their water says.
/// </summary>
public sealed class ErosionTests
{
    // Gravity, seas and heights at the ends of what a Recipe allows. Hardly any sea means that on coarser cells it could vanish,
    // and the rain with it.
    [Theory]
    [InlineData("Earth's size", 64)]
    [InlineData("hardly any sea", 64)]
    [InlineData("no sea", 64)]
    [InlineData("the smallest", 64)]
    [InlineData("the highest mountains", 64)]
    [InlineData("Earth's size", 256, Traits = ["Category", "Slow"])]
    [InlineData("hardly any sea", 256, Traits = ["Category", "Slow"])]
    public void Rivers_OnAnyBody_DrainItsHollows_AndLeaveItsCoasts(string world, int size)
    {
        var recipe = world switch
        {
            "hardly any sea" => new BodyRecipe { OceanShare = 0.01 },
            "no sea" => new BodyRecipe { OceanShare = 0, Rainfall = 1 },
            "the smallest" => new BodyRecipe { Radius = BodyRecipe.MinRadius, Rainfall = 1 },
            "the highest mountains" => new BodyRecipe { Tectonics = new() { Strength = 3 } },
            _ => new BodyRecipe(),
        } with { Seed = 1 };
        var before = Run(new DrainageStage(), Before(recipe, size), recipe);
        var after = Run(new DrainageStage(), Run(new ErosionStage(), before, recipe), recipe);
        var (grid, was, now) = (before.Grid, before.Layer<float>("height"), after.Layer<float>("height"));
        var (outlets, goal) = (before.Layer<byte>("downstream"), after.Layer<float>("goal"));
        var (shore, mouths) = (0, 0);
        for (var cell = 0; cell < grid.Count; cell++)
        {
            Expect(was[cell] >= 0 == now[cell] >= 0, cell, "no cell to change between land and sea");
            Expect(now[cell] <= goal[cell] && goal[cell] >= was[cell], cell, "ground between the water and where the crust pushes it");
            if (outlets[cell] == DrainageStage.Ends)
            {
                Expect(was[cell] == now[cell], cell, "the sea's floor as it was");
                continue;
            }

            // A valley as wide as a cell has flanks: deeper ones were drawn as strings of holes. Earth has hardly any over 300 m.
            var flank = Enumerable.Range(0, 4).Select(slot => grid.Neighbour(cell, slot)).MinBy(beside => now[beside]);
            Expect(
                now[cell] < 0 || now[flank] - now[cell] < (300 * HeightStage.ScaleOf(new BodyInput(recipe))) + 0.01 || (now[cell] == was[cell] && now[flank] == was[flank]),
                cell, "no gorge one cell wide");
            if (Enumerable.Range(0, BodyGrid.Slots).Any(slot => grid.Neighbour(cell, slot) is >= 0 and var next && (was[next] < 0 || outlets[next] == DrainageStage.Ends)))
            {
                Expect(now[cell] <= was[cell], cell, "no higher shore");
                (shore, mouths) = (shore + 1, mouths + (now[cell] < was[cell] ? 1 : 0));
            }
        }

        // Only where large rivers come out: those with the water of eight cells and Earth's runoff. The smallest body by itself has
        // five times that runoff, so two of its cells make one, and is given Earth's rain. Without a sea it is the ground round one cell.
        Assert.True(world == "no sea" || mouths < 0.15 * shore, $"{mouths} of {shore} cells at the shore were cut.");
        Assert.True(Highest(now) <= Math.Max(Highest(was), 9_000 * HeightStage.ScaleOf(new BodyInput(recipe))), $"Up to {Highest(now)} m, before {Highest(was)} m.");
        Assert.Equal(MeanOnTheGround(before), MeanOnTheGround(after), 0.01);
        Assert.True(UnderLakes(after) < 0.5 * UnderLakes(before), $"{UnderLakes(after):P1} of the land under lakes, before {UnderLakes(before):P1}.");

        void Expect(bool holds, int cell, string what)
        {
            if (!holds)
            {
                Assert.Fail($"Cell {cell}, before at {was[cell]} m and now at {now[cell]} m, pushed to {goal[cell]} m: expected {what}.");
            }
        }

        static float Highest(BodyLayer<float> heights) => heights.Values.ToArray().Max();

        // What a Recipe asks for is the ground's, and that lies lower now.
        double MeanOnTheGround(BodyMap map)
        {
            var (heights, warmth, lapse) = (map.Layer<float>("height"), map.Layer<float>("temperature"), BodyNature.Of(recipe).Lapse);
            var (sum, all) = (0.0, 0.0);
            for (var cell = 0; cell < grid.Count; cell++)
            {
                (sum, all) = (sum + ((warmth[cell] - (lapse * Math.Max(0, heights[cell]))) * grid.Area(cell)), all + grid.Area(cell));
            }

            return sum / all;
        }

        double UnderLakes(BodyMap map)
        {
            var (lakes, wet, land) = (map.Layer<int>("lake"), 0.0, 0.0);
            for (var cell = 0; cell < grid.Count; cell++)
            {
                (wet, land) = (wet + (lakes[cell] >= 0 ? grid.Area(cell) : 0), land + (outlets[cell] != DrainageStage.Ends ? grid.Area(cell) : 0));
            }

            return wet / land;
        }
    }

    [Theory]
    [InlineData("no air")]
    [InlineData("no rain")]
    public void Ground_WithoutWater_StaysToTheBit(string world)
    {
        var recipe = world == "no air" ? new BodyRecipe { Seed = 1, Pressure = 0, OceanShare = 0.5 } : new BodyRecipe { Seed = 1, Rainfall = 0 };
        var before = Before(recipe, 64);
        var after = Run(new ErosionStage(), before, recipe);
        foreach (var layer in (string[])["height", "temperature"])
        {
            Assert.True(before.Layer<float>(layer).Values.SequenceEqual(after.Layer<float>(layer).Values), layer);
        }

        Assert.True(before.Layer<float>("height").Values.SequenceEqual(after.Layer<float>("goal").Values));
    }

    // An island with ridges, and no crust that rises when it is worn: that would lift a valley together with the land around it.
    // Where it does rise, it does so alike on a map of any size.
    [Fact]
    public void MoreRain_OnTheSameLand_CutsDeeper_AndCrustRisesOnAMapOfAnySize()
    {
        var (grid, fine) = (BodyGrid.Whole(64), BodyGrid.Whole(128));
        var (ground, same) = (Ridges(grid), Ridges(fine));
        var (dry, wet) = (Worn(grid, ground, 0.27), Worn(grid, ground, 0.54));
        var land = Enumerable.Range(0, grid.Count).Where(cell => ground[cell] >= 0).ToArray();
        Assert.True(land.Count(cell => wet[cell] <= dry[cell]) > 0.97 * land.Length);
        Assert.True(land.Average(cell => wet[cell]) < 0.95 * land.Average(cell => dry[cell]));

        var (lifted, liftedFine) = (Mean(ground, Goal(grid, ground)), Mean(same, Goal(fine, same)));
        Assert.True(lifted > 1.1 * Mean(ground, ground), $"Pushed to {lifted} m on average.");
        Assert.Equal(lifted, liftedFine, 0.06 * lifted); // finer cells carry less water each, so a little less is worn

        static float[] Ridges(BodyGrid grid) => Array.ConvertAll(
            Enumerable.Range(0, grid.Count).ToArray(),
            cell => grid.Direction(cell) is var place && place.X > 0.8 ? (float)(200 + (3_000 * (place.X - 0.8) / 0.2) + (300 * Math.Sin(25 * place.Y))) : -4_000);

        static float[] Goal(BodyGrid grid, float[] ground)
        {
            Worn(grid, ground, 0.54, out var erosion, highest: 8_000);
            return erosion.Goal.ToArray();
        }

        static double Mean(float[] ground, float[] heights) => ground.Zip(heights).Where(cell => cell.First >= 0).Average(cell => (double)cell.Second);
    }

    // Where rivers have the upper hand and the push is the same everywhere, the slope falls with the root of the water: the
    // exponent of the model (docs/research/real-land.md has 0.225 to 0.575 for half of Earth's rivers).
    [Fact]
    public void Slope_OfSettledRivers_FallsWithTheRootOfTheirWater()
    {
        var grid = BodyGrid.Whole(128);
        var ground = Array.ConvertAll(Enumerable.Range(0, grid.Count).ToArray(), cell => grid.Direction(cell).X > 0.5 ? 2_000f : -4_000);
        var worn = Worn(grid, ground, 100);
        var drained = Drained(grid, worn, out var receivers, out _);
        var (n, x, y, xx, xy) = (0, 0.0, 0.0, 0.0, 0.0);
        for (var cell = 0; cell < grid.Count; cell++)
        {
            if (ground[cell] >= 0 && worn[cell] < 0.1 * ground[cell] && receivers[cell] is >= 0 and var next && ground[next] >= 0 && worn[next] < worn[cell])
            {
                var slope = Math.Log((worn[cell] - worn[next]) / double3.Distance(grid.Direction(cell), grid.Direction(next)));
                var water = Math.Log(drained[cell]);
                (n, x, y, xx, xy) = (n + 1, x + water, y + slope, xx + (water * water), xy + (water * slope));
            }
        }

        Assert.True(n > 1_000);
        Assert.Equal(-0.5, ((n * xy) - (x * y)) / ((n * xx) - (x * x)), 0.05);
    }

    private static BodyMap Before(in BodyRecipe recipe, int size)
    {
        var none = new BodyMap(BodyGrid.Whole(size));
        return Run(new ClimateStage(), Run(new HeightStage(), Run(new PlateStage(), none, recipe), recipe), recipe);
    }

    private static BodyMap Run(BodyStage stage, BodyMap before, in BodyRecipe recipe) => before.Overlay(new BodyStageGenerator(stage).Generate(
        new BodyStageRecipe { Work = stage.For(new BodyInput(recipe)), Size = before.Grid.Size, BeforeKey = 0, CoarserKey = 0, Before = before }, new GenContext(new GenScratch(1 << 20))));

    // Everywhere the same rock, and as much runoff, in metres a year.
    private static float[] Worn(BodyGrid grid, float[] ground, double runoff) => Worn(grid, ground, runoff, out _, highest: 0);

    private static float[] Worn(BodyGrid grid, float[] ground, double runoff, out Erosion erosion, double highest)
    {
        var worn = (float[])ground.Clone();
        var rock = new float[grid.Count];
        Array.Fill(rock, 1);
        var water = Array.ConvertAll(Enumerable.Range(0, grid.Count).ToArray(), cell => (long)(runoff * Erosion.UnitsPerMetre) * grid.Area(cell));
        erosion = new Erosion(grid, 1, ground, highest, low: 100, new GenContext(new GenScratch(1 << 20)));
        erosion.Wear(water, rock, worn);

        // These lands have no hollows, and rivers must not make any: all ground stands above the ground its water goes to.
        Drained(grid, worn, out _, out var surface);
        Assert.All(Enumerable.Range(0, grid.Count).Where(cell => ground[cell] >= 0), cell => Assert.Equal(worn[cell], surface[cell]));
        return worn;
    }

    private static long[] Drained(BodyGrid grid, float[] heights, out int[] receivers, out float[] surface)
    {
        var drainage = new Drainage(grid, 1, new GenContext(new GenScratch(1 << 20)));
        drainage.FindOutlets(heights);
        drainage.Route(heights);
        drainage.Accumulate(Array.ConvertAll(Enumerable.Range(0, grid.Count).ToArray(), grid.Area));
        (receivers, surface) = (drainage.Receiver.ToArray(), drainage.Water.ToArray());
        return drainage.Drained.ToArray();
    }
}
