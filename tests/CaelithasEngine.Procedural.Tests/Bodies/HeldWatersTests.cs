using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>The rivers, lakes and seas all Bake Regions share: every large river of the coarse map is there and runs down to a lake
/// or the sea, without a gap and without crossing another.</summary>
public sealed class HeldWatersTests
{
    // Water that has come to the sea is gone from the map: a coarse cell of land with a piece of the sea in it sends none on, or the river below it would begin
    // as wide as the one that ended there (#697). A body without a sea has the waters it had before there was such a rule, to the bit.
    [Theory]
    [InlineData(1, 0.7, false)]
    [InlineData(3, 0.4, true)]
    [InlineData(1, 0, true)]
    public void Water_ThatHasComeToTheSea_RunsNoFarther(ulong seed, double ocean, bool hasLakes)
    {
        var recipe = new BodyRecipe { Seed = seed, OceanShare = ocean, Rainfall = 1, Lakes = hasLakes ? Lakes.Natural : new Lakes() };
        var map = SharedBodies.Bake(recipe);
        var (shape, fine) = (new MapShape(recipe, map), BodyGrid.Whole(BakeRegions.Fineness * map.Grid.Size));
        var (ground, body) = (new FineGround(shape, fine), new BodyInput(recipe));
        var wear = CoarseWear.Of(recipe, map, shape)!;
        var without = new HeldWaters(map, ground, HeightLimits.Of(body), recipe.Seed.Derive("river-ways"), 1 - RiverField.ShareOf(recipe, map), LakeParameters.Of(body));
        Assert.True(wear.Lay(int.MaxValue) && without.Lay(int.MaxValue));
        var waters = wear.Waters;

        var (height, lake) = (map.Layer<float>("height"), map.Layer<int>("lake"));
        var (atTheSea, less) = (0, 0);
        for (var block = 0; block < map.Grid.Count; block++)
        {
            var first = waters.FirstCellOf(block);
            var cells = Enumerable.Range(0, 16).Select(k => first + (k % 4) + (k / 4 * fine.Size));
            if (height[block] >= 0 && (lake[block] < 0 || waters.Taken.Contains(block)) && cells.Any(cell => waters.At(cell, ground.At(cell), out _) == Water.Sea))
            {
                atTheSea++;
                Assert.True(waters.NextOf(block) < 0 && !waters.IsHeld(block), $"Coarse cell {block} holds a piece of the sea and sends its water on to {waters.NextOf(block)}.");
            }

            less += waters.WaterOf(block) < without.WaterOf(block) ? 1 : 0;
            if (ocean == 0)
            {
                Assert.Equal((without.WaterOf(block), without.NextOf(block), without.IsHeld(block)), (waters.WaterOf(block), waters.NextOf(block), waters.IsHeld(block)));
            }
        }

        if (ocean > 0)
        {
            Assert.True(atTheSea > 50 && less > 50, $"{atTheSea} coarse cells of land hold a piece of the sea, {less} get less water.");
            return;
        }

        Assert.Equal((0, 0, without.RiverCells), (atTheSea, less, waters.RiverCells));
        Assert.All(Enumerable.Range(0, waters.RiverCells), river => Assert.Equal(without.RiverAt(river), waters.RiverAt(river)));
    }

    [Theory]
    [InlineData("Earth's size", 64)]
    [InlineData("no sea", 64)]
    [InlineData("the smallest", 64)]
    [InlineData("hills of noise", 64)]
    [InlineData("dry basins", 64)]
    [InlineData("Earth's size", 256, Traits = ["Category", "Slow"])]
    [InlineData("wet", 256, Traits = ["Category", "Slow"])]
    [InlineData("dry basins", 256, Traits = ["Category", "Slow"])]
    public void Rivers_OfAnyBody_RunDownToALakeOrTheSea(string world, int size)
    {
        var recipe = world switch
        {
            "no sea" => new BodyRecipe { OceanShare = 0, Rainfall = 1 },
            "the smallest" => new BodyRecipe { Radius = BodyRecipe.MinRadius },
            "wet" => new BodyRecipe { Rainfall = 5 },
            "hills of noise" => new BodyRecipe { Valleys = 0 },
            "dry basins" => new BodyRecipe { OceanShare = 0.2, MeanTemperature = 300, Lakes = Lakes.Natural },
            _ => new BodyRecipe(),
        } with { Seed = 1 };
        var map = SharedBodies.Bake(recipe, size);
        var (coarse, fine, limits) = (map.Grid, BodyGrid.Whole(4 * size), HeightLimits.Of(new BodyInput(recipe)));
        var ground = new FineGround(new MapShape(recipe, map), fine);
        var noise = world == "hills of noise" ? 1 : 0;
        var body = LakeParameters.Of(new BodyInput(recipe));
        var waters = new HeldWaters(map, ground, limits, 7, noise, body);
        Assert.True(waters.Lay(int.MaxValue));
        var (downstream, lakes) = (map.Layer<byte>("downstream"), map.Layer<int>("lake"));
        var blocks = Enumerable.Range(0, coarse.Count).Where(block => waters.IsHeld(block) || Around(coarse, block).Any(waters.IsHeld)).ToArray();
        var rivers = blocks.SelectMany(CellsOf).Where(cell => At(cell, out _) == Water.River).ToArray();

        // A few reach further out to sea.
        Assert.InRange(rivers.Length, 0.99 * waters.RiverCells, waters.RiverCells);

        var (raised, dry, rises, straight) = (0, 0, 0, 0);
        foreach (var cell in rivers)
        {
            var (height, down) = (ground.At(cell), waters.DownOf(cell));
            At(cell, out var level);
            Assert.InRange(level, height - (HeightLimits.Down * limits.Scale) - 0.01, height + (HeightLimits.Up * limits.Scale) + 0.01);
            // Where noise makes the hills, some dip by half its strength: under the sea's level, if a river lay lower. A dry basin's floor may lie there.
            Assert.True(waters.IsInBed(cell, height) || level >= Math.Min(height, 0.49 * noise * Math.Min(ground.StrengthAt(cell), ground.MeanAt(cell))) - 0.01, $"A river lies at {level} m on ground of {height} m at cell {cell}.");
            raised += level > height + (100 * limits.Scale) ? 1 : 0;
            dry += down < 0 ? 1 : 0;
            straight += RunsStraight(cell) ? 1 : 0;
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

        // Of a dry basin the lowest fine cells are under water, as many as lose to the air what comes, to one of them: any more would have to be fed.
        var basins = Lake.Of(map).Where(lake => lake.IsClosed).ToArray();
        var (loses, filled) = (new OpenWater(body, map), 0);
        foreach (var basin in basins)
        {
            var bed = Enumerable.Range(0, coarse.Count).Where(block => lakes[block] == basin.Id).ToArray();
            if (waters.Taken.Contains(bed[0]))
            {
                // It lies under the sea's level and open to the sea, which fills it.
                Assert.DoesNotContain(bed.SelectMany(CellsOf), cell => At(cell, out _) == Water.Lake);
                continue;
            }

            // Wherever they lie: they reach out of the map's cells. One that has a way out there runs over, or is open to the sea.
            var end = bed.Single(block => downstream[block] == DrainageStage.Ends);
            var cells = waters.LakeWaters.Where(water => water.Lake == basin.Id).SelectMany(water => water.Cells).ToArray();
            var (lost, one) = (cells.Sum(LossOf), bed.SelectMany(CellsOf).Concat(cells).Max(LossOf));
            var isClosed = waters.NextOf(end) < 0 && !waters.Taken.Contains(end);
            Assert.InRange(waters.WaterOf(end) - lost, isClosed ? -one : double.NegativeInfinity, isClosed ? 2 * one : double.PositiveInfinity);
            filled += lost > 0 ? 1 : 0;
        }

        // Two lakes never touch: at least one dry cell lies between them, or one's level would end at the other as a wall.
        var wet = waters.LakeWaters.SelectMany(water => water.Cells.Select(cell => (cell, water))).ToDictionary(one => one.cell, one => one.water);
        Assert.DoesNotContain(wet, one => Around(fine, one.Key).Any(other => wet.TryGetValue(other, out var water) && water != one.Value));

        Assert.True(filled > basins.Length / 10 || basins.Length == 0, $"{filled} of {basins.Length} dry basins have water.");

        // On dry ground a river ends where a body without a sea takes the water in or a basin's bed is dry, and elsewhere next to never.
        Assert.True(dry <= (recipe.OceanShare == 0 ? 1 : 0) + basins.Length + (rivers.Length / 10_000) && rises < 0.01 * rivers.Length, $"{dry} rivers end on dry ground, {rises} cells rise, of {rivers.Length}.");
        Assert.True(raised < 0.1 * rivers.Length, $"{raised} of {rivers.Length} cells of rivers lie high above their ground.");

        // About a tenth, as on Earth's ground. It is a fifth to a quarter where every cell costs a river the same.
        Assert.True(straight < 0.15 * rivers.Length, $"{straight} of {rivers.Length} cells of rivers lie on a way straight for five cells.");

        // Every large river is there, and every lake it leaves lets it out, if noise hasn't lifted all of the lake's end.
        var large = Enumerable.Range(0, coarse.Count).Where(block => downstream[block] != DrainageStage.Ends && !waters.Taken.Contains(block) && waters.WaterOf(block) >= Erosion.LargeRiver(coarse.Count)).ToArray();
        var kept = large.Count(block => waters.IsHeld(block) && CellsOf(block).Any(cell => At(cell, out _) is Water.River or Water.Lake));
        var outflows = large.Where(block => lakes[block] >= 0 && lakes[coarse.Neighbour(block, downstream[block])] < 0 && CellsOf(block).Any(cell => At(cell, out _) == Water.Lake)).ToArray();
        var open = outflows.Count(block => CellsOf(block).Any(cell => At(cell, out _) == Water.Lake && LetsOut(cell, lakes[block])));
        Assert.True(large.Length > 200 && kept > 0.98 * large.Length, $"{kept} of {large.Length} coarse cells keep their river.");

        Assert.True(open == outflows.Length, $"{open} of {outflows.Length} lakes let their river out.");

        double LossOf(int cell) => loses.LossIn(waters.BlockOf(cell)) * Erosion.UnitsPerMetre * fine.Area(cell);

        // Whether the river runs on from here the same way for four steps.
        bool RunsStraight(int cell)
        {
            var slot = Enumerable.Range(0, BodyGrid.Slots).FirstOrDefault(slot => fine.Neighbour(cell, slot) == waters.DownOf(cell), -1);
            for (var steps = 0; steps < 4 && slot >= 0; steps++)
            {
                (cell, slot) = (waters.DownOf(cell), fine.Neighbour(cell, slot) == waters.DownOf(cell) ? slot : -1);
            }

            return slot >= 0;
        }

        IEnumerable<int> CellsOf(int block) => Enumerable.Range(0, 16).Select(k => waters.FirstCellOf(block) + (k % 4) + (k / 4 * fine.Size));

        // From one of a lake's cells over the lake and over ponds, which a river passes without a bed, to other water.
        bool LetsOut(int start, int lake)
        {
            var (seen, waiting) = (new HashSet<int> { start }, new Stack<int>([start]));
            while (waiting.TryPop(out var cell) && seen.Count < 2_000)
            {
                foreach (var next in Around(fine, cell).Where(seen.Add))
                {
                    var kind = At(next, out _);
                    var isOwn = kind == Water.Lake && lakes[waters.BlockOf(next)] == lake;
                    var runsIn = kind == Water.River && waters.DownOf(next) is >= 0 and var down && At(down, out _) == Water.Lake && lakes[waters.BlockOf(down)] == lake;
                    if ((kind == Water.River && !runsIn) || kind == Water.Sea || (kind == Water.Lake && !isOwn))
                    {
                        return true;
                    }

                    if (isOwn || (kind == Water.None && ground.At(next) < 0))
                    {
                        waiting.Push(next);
                    }
                }
            }

            return false;
        }

        Water At(int cell, out float level) => waters.At(cell, ground.At(cell), out level);
    }

    private static IEnumerable<int> Around(BodyGrid grid, int cell) =>
        Enumerable.Range(0, BodyGrid.Slots).Select(slot => grid.Neighbour(cell, slot)).Where(next => next >= 0);
}
