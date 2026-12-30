using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>A body's lakes hold what its Climate leaves them: as much water leaves each as comes, over its sill or into the air.</summary>
public sealed class LakeTests
{
    public static TheoryData<string> Worlds => ["like Earth", "a quarter of the rain", "hot, little sea", "no sea", "wet", "frozen"];

    // Worked out again from the layers alone, cell by cell, and not from what the stage added up.
    [Theory]
    [MemberData(nameof(Worlds))]
    public void Water_InEachBasin_LeavesAsItComes(string world)
    {
        var recipe = Recipe(world);
        var map = WithLakes(recipe, Lakes.Natural);
        var (grid, height) = (map.Grid, map.Layer<float>("height"));
        var (downstream, lake, level) = (map.Layer<byte>("downstream"), map.Layer<int>("lake"), map.Layer<float>("lake-level"));
        var (gives, loses) = Amounts(recipe, map);
        var lakes = Lake.Of(map).ToDictionary(one => one.Id);
        var loss = lakes.Keys.ToDictionary(id => id, _ => 0.0);
        var next = Enumerable.Range(0, grid.Count).Select(cell => downstream[cell] == DrainageStage.Ends ? -1 : grid.Neighbour(cell, downstream[cell])).ToArray();
        for (var cell = 0; cell < grid.Count; cell++)
        {
            Assert.Equal(lake[cell] < 0, float.IsNaN(level[cell]));
            if (lake[cell] >= 0)
            {
                Assert.Equal(lakes[lake[cell]].Level, level[cell]);
                loss[lake[cell]] += height[cell] <= level[cell] ? loses[cell] : 0;
            }
        }

        // Down from the sources: what comes to a cell, less what a full lake lost.
        var water = (double[])gives.Clone();
        var order = SourcesFirst(next);
        Assert.Equal(grid.Count, order.Count);
        var (reaches, lost, runs) = (0.0, 0.0, 0.0);
        foreach (var cell in order)
        {
            var isSea = next[cell] < 0 && height[cell] < 0 && lake[cell] < 0;
            runs += isSea ? 0 : gives[cell];
            if (next[cell] < 0)
            {
                reaches += isSea ? water[cell] - gives[cell] : 0;
                continue;
            }

            if (lake[cell] >= 0 && !lakes[lake[cell]].IsClosed && lake[next[cell]] != lake[cell])
            {
                Assert.True(water[cell] >= loss[lake[cell]] * (1 - 1e-9), $"A lake runs over with {water[cell]:E3} though it loses {loss[lake[cell]]:E3}.");
                water[cell] -= loss[lake[cell]];
                lost += loss[lake[cell]];
            }

            water[next[cell]] += water[cell];
        }

        // A basin that doesn't run over: all of its water goes into the air over the cells under water and a part of one more.
        foreach (var one in lakes.Values.Where(one => one.IsClosed))
        {
            var cells = Enumerable.Range(0, grid.Count).Where(cell => lake[cell] == one.Id).ToArray();
            var end = Assert.Single(cells, cell => next[cell] < 0);
            var above = cells.Where(cell => height[cell] > one.Level).Select(cell => loses[cell]).DefaultIfEmpty(0).Max();
            var most = Math.Max(above, cells.Max(cell => loses[cell]));
            Assert.InRange(water[end] - loss[one.Id], -1.01 * most, 1.01 * most);
            Assert.InRange(one.Level, height[end], double.PositiveInfinity);
            lost += water[end];
        }

        // Nothing is lost on the way: what runs off all land comes to the sea or goes into the air.
        var dry = order.Where(cell => next[cell] < 0 && lake[cell] < 0 && height[cell] >= 0).Sum(cell => water[cell]);
        Assert.InRange((reaches + lost + dry) / runs, 1 - 1e-9, 1 + 1e-9);
        Assert.InRange(dry / runs, 0, 1e-9);
    }

    // Seen from what a developer sets: more evaporation or less rain never gives more water, and without rain there is none.
    [Fact]
    public void Lakes_ShrinkWithTheRain_AndWithoutAnyThereAreNone()
    {
        var recipe = Recipe("hot, little sea");
        var before = Wet(SharedBodies.Through<DrainageStage>(recipe));

        // Unless asked for, every hollow stays full and the map is the one from before.
        Assert.Equal(SharedBodies.Plain(SharedBodies.Through<DrainageStage>(recipe)), SharedBodies.Plain(WithLakes(recipe, new Lakes())));
        foreach (var evaporation in (double[])[0.3, 1, 3, 30])
        {
            var wet = Wet(WithLakes(recipe, new Lakes { Evaporation = evaporation }));
            Assert.True(wet < before, $"With {evaporation} times the evaporation {wet} cells are under water, with less {before}.");
            before = wet;
        }

        var rainy = Wet(WithLakes(recipe, Lakes.Natural));
        Assert.InRange(Wet(WithLakes(recipe with { RainFactor = 0.25 }, Lakes.Natural)), 1, rainy - 1);
        Assert.Empty(Lake.Of(WithLakes(recipe with { Rainfall = 0 }, Lakes.Natural)));

        // A bed is as wide as wetter times filled it, and changes no water.
        var (narrow, wide) = (WithLakes(recipe, Lakes.Natural with { WetTimes = 1 }), WithLakes(recipe, Lakes.Natural with { WetTimes = 10 }));
        Assert.Equal(Wet(narrow), Wet(wide));
        Assert.True(Lake.Of(wide).Sum(one => one.Cells) > Lake.Of(narrow).Sum(one => one.Cells));
    }

    // Gameplay Output: where water stands and ends is the same on every machine and any number of threads.
    [Fact]
    public void Stage_NaturalLakes_GivesThePinnedLayers()
    {
        using var hash = new GoldenHash();
        var map = LakeStage.Of(new LakeParameters(Recipe("a quarter of the rain").Seed.Derive("routing"), BodyNature.Of(Recipe("a quarter of the rain")).Lapse, Lakes.Natural),
            SharedBodies.Through<DrainageStage>(Recipe("a quarter of the rain")), new GenContext(new GenScratch(1 << 20)));
        hash.Add<byte>(SharedBodies.Plain(map));
        Assert.Equal("bfa17f553f47ae0b4b58b32fd45b3f00", hash.ToString());
    }

    // The Caspian: 291 km³ of rivers a year over what 0.96 m of evaporation leave of 0.2 m of rain. It has some 386,000 km².
    [Fact]
    public void ALake_WithTheCaspiansWater_IsAsLargeAsTheCaspian()
    {
        const double Earth = 5.101e8, Land = 3.6e6;
        var grid = BodyGrid.Whole(128);
        var middle = grid.Direction(grid.Count / 12);
        var away = Enumerable.Range(0, grid.Count).Select(cell => Math.Acos(Math.Clamp(double3.Dot(grid.Direction(cell), middle), -1, 1))).ToArray();
        var rim = Math.Acos(1 - (2 * Land / Earth));

        // A bowl that falls to the sea outside its rim as steeply as inside, so that no cell beyond drains into it.
        var height = away.Select(angle => (float)(1100 - (1000 * Math.Abs(angle - rim) / rim))).ToArray();
        long Units(int cell, double metres) => (long)(metres * LakeBalance.UnitsPerMetre) * grid.Area(cell);
        var inBowl = Enumerable.Range(0, grid.Count).Where(cell => away[cell] < rim).ToArray();
        var area = inBowl.Sum(cell => grid.Area(cell)) * Earth / (4 * Math.PI * (1L << 40));

        // What the land around the water gives.
        var runoff = 291.0 / (area - (291.0 / 0.76 * 1000)) * 1000;
        var balance = new LakeBalance(
            grid, 5, height, [.. Enumerable.Range(0, grid.Count).Select(cell => Units(cell, runoff))], [.. Enumerable.Range(0, grid.Count).Select(cell => Units(cell, runoff + 0.96 - 0.2))], new GenContext(new GenScratch(1 << 20)));
        balance.Solve();

        var end = Assert.Single(balance.Ends);
        var water = new List<int>();
        var (_, part) = balance.Spread(end, 1, water);

        // By what cells really cover: at a cube's edge that is 0.6 of the mean.
        Assert.InRange((water.Sum(cell => grid.Area(cell)) + (part * grid.Area(end))) * Earth / (4 * Math.PI * (1L << 40)), 365_000, 400_000);
    }

    private static BodyRecipe Recipe(string world) => world switch
    {
        "a quarter of the rain" => new BodyRecipe { RainFactor = 0.25 },
        "hot, little sea" => new BodyRecipe { OceanShare = 0.2, MeanTemperature = 300 },
        "no sea" => new BodyRecipe { OceanShare = 0, Rainfall = 0.3 },
        "wet" => new BodyRecipe { Rainfall = 3 },
        "frozen" => BodyRecipe.Frozen,
        _ => new BodyRecipe(),
    } with { Seed = 47 };

    private static BodyMap WithLakes(BodyRecipe recipe, Lakes lakes)
    {
        var map = SharedBodies.Through<DrainageStage>(recipe);
        return map.Overlay(LakeStage.Of(new LakeParameters(recipe.Seed.Derive("routing"), BodyNature.Of(recipe).Lapse, lakes), map, new GenContext(new GenScratch(1 << 20))));
    }

    private static int Wet(BodyMap map)
    {
        var (height, lake) = (map.Layer<float>("height"), map.Layer<int>("lake"));
        var levels = Lake.Of(map).ToDictionary(one => one.Id, one => one.Level);
        return Enumerable.Range(0, map.Grid.Count).Count(cell => lake[cell] >= 0 && height[cell] < levels[lake[cell]]);
    }

    private static (double[] Gives, double[] Loses) Amounts(BodyRecipe recipe, BodyMap map)
    {
        var (grid, lapse) = (map.Grid, BodyNature.Of(recipe).Lapse);
        var (height, rain, runoff) = (map.Layer<float>("height"), map.Layer<float>("rain"), map.Layer<float>("runoff"));
        var (mean, cosine, sine) = (map.Layer<float>("temperature"), map.Layer<float>("season-cosine"), map.Layer<float>("season-sine"));
        var (gives, loses) = (new double[grid.Count], new double[grid.Count]);
        for (var cell = 0; cell < grid.Count; cell++)
        {
            var loss = LakeStage.LossAt(mean[cell] - (lapse * Math.Max(0, height[cell])) - 273.15, cosine[cell], sine[cell]);
            gives[cell] = Whole(runoff[cell]) * grid.Area(cell);
            loses[cell] = Whole(Math.Max(0, runoff[cell] + loss - rain[cell])) * grid.Area(cell);
        }

        return (gives, loses);

        static double Whole(double metres) => Math.Floor(metres * LakeBalance.UnitsPerMetre);
    }

    private static List<int> SourcesFirst(int[] next)
    {
        var donors = new int[next.Length];
        foreach (var other in next.Where(other => other >= 0))
        {
            donors[other]++;
        }

        var order = Enumerable.Range(0, next.Length).Where(cell => donors[cell] == 0).ToList();
        for (var done = 0; done < order.Count; done++)
        {
            if (next[order[done]] is >= 0 and var other && --donors[other] == 0)
            {
                order.Add(other);
            }
        }

        return order;
    }
}
