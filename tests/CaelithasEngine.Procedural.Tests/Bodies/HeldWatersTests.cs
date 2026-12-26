using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>The rivers, lakes and seas all Bake Regions share: every large river of the coarse map is there and runs down to a lake
/// or the sea, without a gap and without crossing another.</summary>
public sealed class HeldWatersTests
{
    [Theory]
    [InlineData("Earth's size", 64)]
    [InlineData("no sea", 64)]
    [InlineData("the smallest", 64)]
    [InlineData("Earth's size", 256, Traits = ["Category", "Slow"])]
    [InlineData("wet", 256, Traits = ["Category", "Slow"])]
    public void Rivers_OfAnyBody_RunDownToALakeOrTheSea(string world, int size)
    {
        var recipe = world switch
        {
            "no sea" => new BodyRecipe { OceanShare = 0, Rainfall = 1 },
            "the smallest" => new BodyRecipe { Radius = BodyRecipe.MinRadius },
            "wet" => new BodyRecipe { Rainfall = 5 },
            _ => new BodyRecipe(),
        } with { Seed = 1 };
        var map = SharedBodies.Bake(recipe, size);
        var (coarse, fine, limits) = (map.Grid, BodyGrid.Whole(4 * size), HeightLimits.Of(new BodyInput(recipe)));
        var ground = new FineGround(new MapShape(recipe, map), fine);
        var waters = new HeldWaters(map, ground, limits);
        var (downstream, lakes) = (map.Layer<byte>("downstream"), map.Layer<int>("lake"));
        var blocks = Enumerable.Range(0, coarse.Count).Where(block => waters.IsHeld(block) || Around(coarse, block).Any(waters.IsHeld)).ToArray();
        var rivers = blocks.SelectMany(CellsOf).Where(cell => At(cell, out _) == Water.River).ToArray();

        // A few reach further out to sea.
        Assert.InRange(rivers.Length, 0.99 * waters.RiverCells, waters.RiverCells);

        var (raised, dry, rises) = (0, 0, 0);
        foreach (var cell in rivers)
        {
            var (height, down) = (ground.At(cell), waters.DownOf(cell));
            At(cell, out var level);
            Assert.InRange(level, height - (HeightLimits.Down * limits.Scale) - 0.01, height + (HeightLimits.Up * limits.Scale) + 0.01);
            raised += level > height + (100 * limits.Scale) ? 1 : 0;
            dry += down < 0 ? 1 : 0;
            if (down >= 0)
            {
                // A lake may stand higher than its banks can be raised.
                Assert.NotEqual(Water.None, At(down, out var below));
                rises += below > level ? 1 : 0;
                Assert.True(below <= level || level > height + (0.99 * HeightLimits.Up * limits.Scale), $"The river rises from {level} m to {below} m at cell {cell}.");
            }

            for (var slot = 4; slot < BodyGrid.Slots; slot++)
            {
                if (fine.Neighbour(cell, slot) == down && fine.Neighbour(cell, (slot & 1) == 0 ? 0 : 1) is >= 0 and var one && fine.Neighbour(cell, slot < 6 ? 2 : 3) is >= 0 and var other)
                {
                    Assert.False(waters.DownOf(one) == other || waters.DownOf(other) == one, $"Two rivers cross beside cell {cell}.");
                }
            }
        }

        // On dry ground a river ends where a body without a sea takes the water in, and elsewhere next to never.
        Assert.True(dry <= (recipe.OceanShare == 0 ? 1 : 0) + (rivers.Length / 10_000) && rises < 0.01 * rivers.Length, $"{dry} rivers end on dry ground, {rises} cells rise, of {rivers.Length}.");
        Assert.True(raised < 0.1 * rivers.Length, $"{raised} of {rivers.Length} cells of rivers lie high above their ground.");

        // Every large river is there, and every lake it leaves lets it out.
        var large = Enumerable.Range(0, coarse.Count).Where(block => downstream[block] != DrainageStage.Ends && waters.WaterOf(block) >= Erosion.LargeRiver(coarse.Count)).ToArray();
        var kept = large.Count(block => waters.IsHeld(block) && CellsOf(block).Any(cell => At(cell, out _) is Water.River or Water.Lake));
        var outflows = large.Where(block => lakes[block] >= 0 && lakes[coarse.Neighbour(block, downstream[block])] < 0).ToArray();
        var open = outflows.Count(block => CellsOf(block).Concat(CellsOf(coarse.Neighbour(block, downstream[block]))).Any(cell => At(cell, out _) == Water.River));
        Assert.True(large.Length > 200 && kept > 0.98 * large.Length, $"{kept} of {large.Length} coarse cells keep their river.");

        // One or two lie right at the next water.
        Assert.True(open >= 0.97 * outflows.Length, $"{open} of {outflows.Length} lakes let their river out.");

        IEnumerable<int> CellsOf(int block) => Enumerable.Range(0, 16).Select(k => waters.FirstCellOf(block) + (k % 4) + (k / 4 * fine.Size));

        Water At(int cell, out float level) => waters.At(cell, ground.At(cell), out level);
    }

    private static IEnumerable<int> Around(BodyGrid grid, int cell) =>
        Enumerable.Range(0, BodyGrid.Slots).Select(slot => grid.Neighbour(cell, slot)).Where(next => next >= 0);
}
