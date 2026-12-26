using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>The rivers, lakes and seas all Bake Regions share: every large river of the coarse map is there, and runs down to a lake
/// or the sea without a gap.</summary>
public sealed class HeldWatersTests
{
    [Theory]
    [InlineData("Earth's size")]
    [InlineData("no sea")]
    [InlineData("the smallest")]
    public void Rivers_OfAnyBody_RunDownToALakeOrTheSea(string world)
    {
        var recipe = world switch
        {
            "no sea" => new BodyRecipe { OceanShare = 0, Rainfall = 1 },
            "the smallest" => new BodyRecipe { Radius = BodyRecipe.MinRadius },
            _ => new BodyRecipe(),
        } with { Seed = 1 };
        var map = SharedBodies.Bake(recipe);
        var (coarse, fine, limits) = (map.Grid, BodyGrid.Whole(256), HeightLimits.Of(new BodyInput(recipe)));
        var ground = new FineGround(new MapShape(recipe, map), fine);
        var waters = new HeldWaters(map, ground, limits);
        var (downstream, lakes) = (map.Layer<byte>("downstream"), map.Layer<int>("lake"));
        var (raised, found, rivers) = (0, new HashSet<int>(), new Dictionary<int, float>());
        var reached = new Stack<int>();
        var most = HeightLimits.Up * limits.Scale;
        foreach (var block in Enumerable.Range(0, coarse.Count).Where(block => waters.IsHeld(block) || Around(coarse, block).Any(waters.IsHeld)))
        {
            foreach (var cell in Enumerable.Range(0, 16).Select(k => waters.FirstCellOf(block) + (k % 4) + (k / 4 * 256)))
            {
                var height = ground.At(cell);
                if (waters.At(cell, height, out var level) != Water.River)
                {
                    continue;
                }

                found.Add(block);
                rivers.Add(cell, level);
                Assert.InRange(level, height - (HeightLimits.Down * limits.Scale) - 0.01, height + most + 0.01);
                raised += level > height + (100 * limits.Scale) ? 1 : 0;

                // Its mouth: a lake, the sea or a pond, or where a body without a sea takes the water in. A lake may stand higher than
                // its banks can be raised.
                var isMouth = Around(fine, cell).Any(next => ground.At(next) < 0 || waters.At(next, ground.At(next), out _) is Water.Lake or Water.Sea);
                if (isMouth || level > height + (0.99 * most) || downstream[block] == DrainageStage.Ends)
                {
                    reached.Push(cell);
                }
            }
        }

        // From the mouths up along rivers that never fall on the way there: that must reach all of them.
        var left = new Dictionary<int, float>(rivers);
        while (reached.TryPop(out var cell))
        {
            if (left.Remove(cell))
            {
                foreach (var next in Around(fine, cell).Where(next => left.TryGetValue(next, out var level) && level >= rivers[cell]))
                {
                    reached.Push(next);
                }
            }
        }

        Assert.True(left.Count == 0, $"{left.Count} of {rivers.Count} cells of rivers have no way down, such as {left.Keys.FirstOrDefault()}.");

        // Every coarse cell with a large river has some of it, but for a few whose ground is all below the sea.
        var large = Enumerable.Range(0, coarse.Count).Where(block => waters.IsHeld(block) && lakes[block] < 0).ToArray();
        Assert.Equal(waters.RiverCells, rivers.Count);
        Assert.True(large.Length > 200 && large.Count(found.Contains) > 0.97 * large.Length, $"{large.Count(found.Contains)} of {large.Length} coarse cells keep their river.");
        Assert.True(raised < 0.1 * rivers.Count, $"{raised} of {rivers.Count} cells of rivers lie high above their ground.");
    }

    private static IEnumerable<int> Around(BodyGrid grid, int cell) =>
        Enumerable.Range(0, BodyGrid.Slots).Select(slot => grid.Neighbour(cell, slot)).Where(next => next >= 0);
}
