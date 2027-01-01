using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>A body's lakes hold what its Climate leaves them: as much water leaves each as comes, over its sill or into the air.</summary>
public sealed class LakeTests
{
    public static TheoryData<string> Worlds => ["like Earth", "a quarter of the rain", "hot, little sea", "no sea", "wet", "frozen", "basins that fill up"];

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

        // And the balance itself knows of none that it had to leave as it was.
        var balance = new LakeBalance(
            grid, recipe.Seed.Derive("routing"), height.Memory, Array.ConvertAll(gives, one => (long)one), Array.ConvertAll(loses, one => (long)one), new GenContext(new GenScratch(1 << 20)));
        balance.Solve();
        Assert.Equal(0, balance.LeftFull);

        // None stands over the lowest way out of it: there it runs over. A basin whose rivers brought more than it loses once filled up to its highest summit.
        foreach (var one in lakes.Values)
        {
            var floor = Enumerable.Range(0, grid.Count).Where(cell => lake[cell] == one.Id).MinBy(cell => height[cell]);
            Assert.True(one.Level <= WayOutOf(floor) + 0.01, $"A lake stands at {one.Level} m, and the lowest way out of it lies at {WayOutOf(floor)} m.");
        }

        // Nothing is lost on the way: what runs off all land comes to the sea or goes into the air.
        var dry = order.Where(cell => next[cell] < 0 && lake[cell] < 0 && height[cell] >= 0).Sum(cell => water[cell]);
        Assert.InRange((reaches + lost + dry) / runs, 1 - 1e-9, 1 + 1e-9);
        Assert.InRange(dry / runs, 0, 1e-9);

        // From a lake's floor always on over the lowest ground reached, until that is lower than the floor or the sea.
        double WayOutOf(int floor)
        {
            var (waiting, seen, way) = (new PriorityQueue<int, float>([(floor, height[floor])]), new HashSet<int> { floor }, double.NegativeInfinity);
            while (waiting.TryDequeue(out var cell, out var tall))
            {
                if (tall < height[floor] || (height[cell] < 0 && lake[cell] < 0 && next[cell] < 0))
                {
                    return way;
                }

                way = Math.Max(way, tall);
                waiting.EnqueueRange(Enumerable.Range(0, BodyGrid.Slots).Select(slot => grid.Neighbour(cell, slot)).Where(other => other >= 0 && seen.Add(other)).Select(other => (other, height[other])));
            }

            return double.PositiveInfinity;
        }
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

    // One hollow over six tenths of a body, in five metres of rain, and an air that takes a hundred times as much as on Earth: more than whole numbers
    // hold, were it all counted. It dries up, however wide its bed, and doesn't gain water by losing it.
    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public void ALake_AsLargeAsItsBody_DriesUpInAFurnace(double wetTimes)
    {
        var grid = BodyGrid.Whole(32);
        var away = Enumerable.Range(0, grid.Count).Select(cell => Math.Acos(Math.Clamp(grid.Direction(cell).X, -1, 1))).ToArray();

        // Its rim lies near the far side, around a pit that is the body's lowest place.
        float[] Fill(Func<int, double> of) => [.. Enumerable.Range(0, grid.Count).Select(cell => (float)of(cell))];
        var map = new BodyMap(
            grid,
            [
                new BodyLayer<float>("height", Fill(cell => away[cell] < 1.8 ? 100 + (300 * away[cell]) : 640 - (2_000 * (away[cell] - 1.8)) is var fall && fall > 5 ? fall : 1 + (Math.PI - away[cell]))),
                new BodyLayer<float>("rain", Fill(_ => 5)), new BodyLayer<float>("runoff", Fill(_ => 4)), new BodyLayer<float>("temperature", Fill(_ => 330)),
                new BodyLayer<float>("season-cosine", Fill(_ => 0)), new BodyLayer<float>("season-sine", Fill(_ => 0)),
            ]);
        var made = map.Overlay(new BodyStageGenerator(new DrainageStage()).Generate(
            new BodyStageRecipe { Work = new DrainageStage().For(new BodyInput(new BodyRecipe())), Size = grid.Size, BeforeKey = 0, CoarserKey = 0, Before = map }, new GenContext(new GenScratch(1 << 20))));
        Assert.True(Lake.Of(made).Max(one => one.Cells) > 0.5 * grid.Count);

        var lakes = Lake.Of(made.Overlay(LakeStage.Of(new LakeParameters(1, 0, new Lakes { Evaporation = 100, WetTimes = wetTimes }), made, new GenContext(new GenScratch(1 << 20)))));
        Assert.All(lakes, one => Assert.True(one.IsClosed));
        var water = lakes.Max(one => one.Level);
        Assert.InRange(water, 0, 100 + (300 * 1.0));
        Assert.True(wetTimes == 1 || lakes.Max(one => one.Cells) > 0.5 * grid.Count);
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
            grid, 5, height, Enumerable.Range(0, grid.Count).Select(cell => Units(cell, runoff)).ToArray(), Enumerable.Range(0, grid.Count).Select(cell => Units(cell, runoff + 0.96 - 0.2)).ToArray(), new GenContext(new GenScratch(1 << 20)));
        balance.Solve();

        var end = Assert.Single(balance.Ends);
        var water = new List<int>();
        var part = balance.Spread(end, 1, water).Part;

        // By what cells really cover: at a cube's edge that is 0.6 of the mean.
        Assert.InRange((water.Sum(cell => grid.Area(cell)) + (part * grid.Area(end))) * Earth / (4 * Math.PI * (1L << 40)), 365_000, 400_000);
    }

    // Lakes as a flood leaves them, at most a dry cell apart and hundreds of metres above one another, on ground that is far from fitting them.
    [Fact]
    public void Ground_AroundLakes_GoesUnderEachLevelAndOverIt_WithoutALeap()
    {
        var grid = BodyGrid.Whole(64);
        var (levels, cells) = Scattered(grid);
        var field = new LakeField(grid, levels, cells, 1);
        var beds = new LakeField(grid, [], [], 1) { Beds = field };
        var lakes = cells.ToDictionary(one => one.Cell, one => one.Lake);
        var random = new Random(4);
        var side = Math.PI / 2 / grid.Size;
        foreach (var (cell, lake) in cells)
        {
            // Every one of its cells has water in its middle, at its level, on any ground.
            var near = field.At(grid.Direction(cell));
            var (smooth, _) = near.Ground(levels[lake] + 300, 200);
            Assert.True(near.Weight > LakeField.Shore && near.Level == levels[lake] && smooth < levels[lake], $"Cell {cell} of lake {lake} at {levels[lake]} m has ground at {smooth} m.");
        }

        var (shores, last) = (0, cells.Count);
        for (var n = 0; n < 4_000; n++)
        {
            // Two cells across a lake's edge, in steps of a thousandth of a cell.
            var middle = grid.Direction(cells[random.Next(last)].Cell);
            var way = new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
            way *= side * 1e-3 / way.Length();
            var place = middle + (way * (random.NextDouble() * 2_000));
            place *= 1 / place.Length();
            var next = place + way;
            next *= 1 / next.Length();
            var (here, there) = (field.At(place), field.At(next));
            foreach (var over in (double[])[-300, 0, 300])
            {
                var (a, b) = (here.Ground(500 + over, 250), there.Ground(500 + over, 250));
                Assert.True(Math.Abs(a.Smooth - b.Smooth) < 6 && Math.Abs(a.Strength - b.Strength) < 6 && Math.Abs(here.River(500 + over) - there.River(500 + over)) < 12, $"Leaps from {a} to {b} at {place}.");
                if (here.Weight is >= 0.3 and < LakeField.Holds)
                {
                    // Where the water's level ends the ground stands over it, its deepest gullies too, and a river is still as high as the lake.
                    var level = here.Nearest;
                    Assert.True(a.Smooth - (0.82 * a.Strength) > level, $"The land lies at {a.Smooth} m, with gullies of {0.82 * a.Strength}, beside water at {level} m.");
                    shores++;
                }

                // A river in a valley stays in it all the way, a brook too: however far its level goes, the land beside goes no less.
                Assert.True(here.Weight >= LakeField.Shore || here.River(500 + over - 2) <= here.Ground(500 + over, 250, byRiver: 1).Smooth + 1e-6, $"A river at {here.River(500 + over - 2)} m runs over its land at {a.Smooth} m, weight {here.Weight}.");
                Assert.True(here.Weight >= LakeField.Shore || beds.At(place).River(500 + over - 2) <= beds.At(place).Filled(500 + over, byRiver: 1, 0, out _) + 1e-6, $"A river runs over the land beside a dry bed at {place}, weight {here.Weight}.");
                Assert.True(here.Weight < LakeField.Holds || here.Weight > LakeField.Shore || Math.Abs(here.Level - here.River(here.Level)) < 1e-6, "A river has the lake's level at its shore.");
            }

            // Between what levels a Node's lakes lie holds for all its places, and far from any there is none.
            var (lowest, highest) = field.LevelsIn(CubeSphere.NodeAt(place, 9));
            Assert.True(here.IsNone || (lowest <= highest && (double.IsInfinity(here.Level) || (here.Level >= lowest && here.Level <= highest))));
        }

        Assert.InRange(shores, 100, int.MaxValue);
        var far = Enumerable.Range(0, grid.Count).First(cell => !lakes.ContainsKey(cell) && Around(cell).All(one => !lakes.ContainsKey(one) && Around(one).All(two => !lakes.ContainsKey(two))));
        Assert.Equal((true, (450.0, 90.0)), (field.At(grid.Direction(far)).IsNone, field.At(grid.Direction(far)).Ground(450, 90)));

        IEnumerable<int> Around(int cell) => Enumerable.Range(0, BodyGrid.Slots).Select(slot => grid.Neighbour(cell, slot)).Where(other => other >= 0);
    }

    // Where a large river ends in a lake or comes out of one, there is water at that lake's level: on small bodies and wet ones too.
    [Theory]
    [InlineData(0.7, 1, 6_371_000)]
    [InlineData(0.7, 5, 6_371_000)]
    [InlineData(0.3, 1, 1_000_000)]
    public void HeldLakes_WhereRiversMeetThem_HaveWaterAtTheirLevel(double ocean, double rain, double radius)
    {
        var recipe = new BodyRecipe { Seed = 1, OceanShare = ocean, Rainfall = rain, Radius = radius, Lakes = new Lakes { HaveWater = true } };
        var map = SharedBodies.Bake(recipe);
        var fine = BodyGrid.Whole(map.Grid.Size * BakeRegions.Fineness);
        var ground = new FineGround(new MapShape(recipe, map), fine);
        var waters = new HeldWaters(map, ground, HeightLimits.Of(new BodyInput(recipe)), recipe.Seed.Derive("river-ways"), 0, LakeParameters.Of(new BodyInput(recipe)));
        Assert.True(waters.Lay(int.MaxValue));

        // The waters let go of the ground they were laid on.
        var field = LakeField.Of(map, waters, RiverField.SizeOf(radius, fine.Size), 0.0065);
        var met = 0;
        for (var river = 0; river < waters.RiverCells; river++)
        {
            var (cell, _, _) = waters.RiverAt(river);
            if (waters.DownOf(cell) is >= 0 and var down && waters.At(down, ground.At(down), out var level) == Water.Lake)
            {
                var near = field.At(fine.Direction(down));
                Assert.True(near.Weight > LakeField.Shore, $"A river ends at cell {down}, which has {near.Weight} of a lake.");
                Assert.Equal(level, near.Level, 1e-3);
                Assert.True(near.Ground(ground.At(down), 100).Smooth < level);
                met++;
            }
        }

        Assert.InRange(met, 5, int.MaxValue);
    }

    // On finer ground a lake ends where the land stands higher than its water, or beside another water, and nowhere at a border of the map's cells. What comes
    // to it leaves it: over its lowest way out, or into the air.
    [Theory]
    [MemberData(nameof(Worlds))]
    public void Shores_OnFinerGround_FollowIt_AndNoWaterIsLost(string world)
    {
        var recipe = Recipe(world) with { Lakes = Lakes.Natural };
        var map = SharedBodies.Bake(recipe);
        var ((held, ground, fine), grid) = (WatersOf(recipe, map), map.Grid);
        var (air, waterOf) = (new OpenWater(LakeParameters.Of(new BodyInput(recipe)), map), new Dictionary<int, LakeWater>());
        foreach (var water in held.LakeWaters)
        {
            water.Cells.ForEach(cell => waterOf.Add(cell, water));
        }

        var (shores, borders) = (0, 0);
        foreach (var (cell, water) in waterOf)
        {
            Assert.Equal((Water.Lake, water.Level), (held.At(cell, ground.At(cell), out var level), level));
            Assert.True(ground.At(cell) < water.Level, $"Ground at {ground.At(cell)} m stands out of a lake at {water.Level} m.");
            foreach (var beside in Around(cell).Where(other => waterOf.GetValueOrDefault(other) != water))
            {
                Assert.False(waterOf.ContainsKey(beside), $"Lakes at {water.Level} and {waterOf.GetValueOrDefault(beside)?.Level} m touch.");
                Assert.True(
                    ground.At(beside) >= water.Level || held.At(beside, ground.At(beside), out _) == Water.Sea || Around(beside).Any(other => waterOf.TryGetValue(other, out var next) && next != water),
                    $"A lake at {water.Level} m ends beside ground at {ground.At(beside)} m.");
                shores++;
                borders += held.BlockOf(beside) != held.BlockOf(cell) ? 1 : 0;
            }
        }

        // Of a cell's 32 edges to cells around in one of 4 x 4, over sides and corners, 14 in 32 go out of that.
        Assert.InRange(shores, 100, int.MaxValue);
        Assert.InRange(borders / (double)shores, 0, 0.45);

        // So does the bed of a dry basin, where the land stands higher than its brim, and all of its lake lies in it.
        foreach (var bed in held.Beds)
        {
            foreach (var cell in bed.Cells)
            {
                Assert.Equal((true, bed.Ends), (held.IsInBed(cell), held.BedIn(cell)));
                Assert.True(ground.At(cell) < bed.Brim || waterOf.GetValueOrDefault(cell)?.Lake == bed.Lake, $"Ground at {ground.At(cell)} m stands out of a bed up to {bed.Brim} m.");
                foreach (var beside in Around(cell).Where(other => !held.IsInBed(other)))
                {
                    Assert.True(
                        ground.At(beside) >= bed.Brim || Around(beside).Append(beside).Any(other => waterOf.GetValueOrDefault(other)?.Lake is { } next ? next != bed.Lake : IsOfAnotherBed(other, bed) || held.At(other, ground.At(other), out _) == Water.Sea),
                        $"A bed up to {bed.Brim} m ends beside ground at {ground.At(beside)} m.");
                }
            }

            Assert.All(waterOf.Where(one => one.Value.Lake == bed.Lake), one => Assert.True(held.IsInBed(one.Key)));
        }

        Assert.InRange(held.Beds.Count, world == "hot, little sea" ? 5 : 0, int.MaxValue);

        // What is missing below a lake's coarse cells is what its cells lose, or all that came.
        var (lakeOf, runoff, downstream) = (map.Layer<int>("lake"), map.Layer<float>("runoff"), map.Layer<byte>("downstream"));
        var (missing, came) = (new Dictionary<int, double>(), new Dictionary<int, double>());
        for (var block = 0; block < grid.Count; block++)
        {
            var gives = lakeOf[block] < 0 && downstream[block] == DrainageStage.Ends ? 0 : (long)(runoff[block] * Erosion.UnitsPerMetre) * grid.Area(block);
            var comes = gives + Enumerable.Range(0, BodyGrid.Slots).Select(slot => held.DonorOver(block, slot)).Where(donor => donor >= 0).Sum(donor => (double)held.WaterOf(donor));
            if (lakeOf[block] < 0)
            {
                Assert.Equal(comes, held.WaterOf(block));
                continue;
            }

            missing[lakeOf[block]] = missing.GetValueOrDefault(lakeOf[block]) + comes - held.WaterOf(block);
            came[lakeOf[block]] = Math.Max(came.GetValueOrDefault(lakeOf[block]), held.NextOf(block) < 0 ? held.WaterOf(block) : 0);
        }

        var (losses, most) = (new Dictionary<int, double>(), new Dictionary<int, double>());
        foreach (var (cell, water) in waterOf)
        {
            var loses = air.LossIn(held.BlockOf(cell)) * Erosion.UnitsPerMetre * fine.Area(cell);
            losses[water.Lake] = losses.GetValueOrDefault(water.Lake) + loses;
            most[water.Lake] = Math.Max(most.GetValueOrDefault(water.Lake), loses);
        }

        foreach (var (lake, less) in missing)
        {
            var loses = losses.GetValueOrDefault(lake);
            Assert.True(less > 0 || came[lake] > 0 || loses == 0, $"Lake {lake} loses {loses:E3} and nothing is missing.");
            if (less > 0)
            {
                Assert.InRange(less - loses, -1 - (1e-9 * less), 1 + (2 * most.GetValueOrDefault(lake)));
            }
            else if (losses.ContainsKey(lake) && loses > 0)
            {
                Assert.InRange(came[lake] - loses, -2 * most[lake], 2 * most[lake]);
            }
        }

        IEnumerable<int> Around(int cell) => Enumerable.Range(0, BodyGrid.Slots).Select(slot => fine.Neighbour(cell, slot)).Where(other => other >= 0);

        bool IsOfAnotherBed(int cell, LakeBed bed) => held.IsInBed(cell) && !bed.Cells.Contains(cell);
    }

    // The ground a game stands on: hills, rivers and lakes together, on Earth's size and a small moon.
    [Theory]
    [InlineData(1, 1, 64, 6_000)]
    [InlineData(0.0625, 1, 64, 60_000, Traits = ["Category", "Slow"])]
    [InlineData(1, 4, 64, 60_000, Traits = ["Category", "Slow"])]
    [InlineData(1, 1, 256, 60_000, Traits = ["Category", "Slow"])]
    [InlineData(1, 1, 64, 6_000, 1)]
    public void Ground_WithLakes_HoldsThem_AndRiversMeetThemWithoutAStep(double size, double rain, int cellsAcross, int places, double young = 0)
    {
        var recipe = new BodyRecipe { Seed = 1, Radius = size * 6_371_000, Rainfall = rain, Lakes = Lakes.Natural, Relief = 1 + young, Landforms = new Landforms { YoungRanges = young } };
        var map = SharedBodies.Bake(recipe, cellsAcross);
        var shape = new MapShape(recipe, map);
        var wear = CoarseWear.Of(recipe, map, shape)!;
        wear.Lay(int.MaxValue);
        wear.BodyWaters.Ends.Go(int.MaxValue);
        var fine = BodyGrid.Whole(BakeRegions.Fineness * map.Grid.Size);
        var (coarse, held) = (new FineGround(shape, fine), wear.Waters);
        var lakes = wear.BodyWaters.Lakes!;
        var field = new RiverField(recipe.Seed, recipe.Radius, fine.Size, wear.BodyWaters, 1, lakes);
        var ground = new MapGround(shape, field, shape.LevelErrors(octaves: MapGround.SmoothOctaves));
        var random = new Random(5);

        // Under water in the middle of each of its cells, at the level all regions hold.
        var cells = Enumerable.Range(0, map.Grid.Count).Where(block => map.Layer<int>("lake")[block] >= 0)
            .SelectMany(block => Enumerable.Range(0, 16).Select(k => held.FirstCellOf(block) + (k % 4) + (k / 4 * fine.Size)))
            .Where(cell => held.At(cell, coarse.At(cell), out _) == Water.Lake && lakes.At(fine.Direction(cell)).Weight > LakeField.Shore).ToArray();
        Assert.InRange(cells.Length, 50, int.MaxValue);
        var rims = cells.Where(cell => Enumerable.Range(0, BodyGrid.Slots).Any(slot => fine.Neighbour(cell, slot) is >= 0 and var other && held.At(other, coarse.At(other), out _) != Water.Lake)).ToArray();
        var islands = 0;
        foreach (var cell in cells)
        {
            held.At(cell, coarse.At(cell), out var level);
            var (height, stands, _) = At(fine.Direction(cell));
            Assert.Equal(level, stands, 1e-3);
            islands += height >= level ? 1 : 0;
        }

        Assert.True(islands < 0.03 * cells.Length, $"{islands} of {cells.Length} cells are islands.");

        // Around each lake, where its water's level ends, the ground stands over it, but for a river's bed. One in a dry bed has its level up to that one's edge.
        var (shores, low, wrong) = (0, 0, new List<string>());
        for (var n = 0; n < places; n++)
        {
            var cellNear = n % 10 == 0 ? rims[random.Next(rims.Length)] : cells[random.Next(cells.Length)];
            var place = Near(fine.Direction(cellNear), 2 * Math.PI / 2 / fine.Size);
            var near = lakes.At(place);
            if (n % 10 == 0 && !HasLevel(place))
            {
                // On the line itself: past it a river that leaves the lake takes its valley down below that.
                var (outside, inside) = (place, place);
                inside = fine.Direction(cellNear);
                for (var k = 0; k < 40; k++)
                {
                    var middle = Unit(outside + inside);
                    (outside, inside) = HasLevel(middle) ? (outside, middle) : (middle, inside);
                }

                shores++;
                var (height, _, water) = At(outside);
                var line = lakes.At(inside).Stands;
                if (height < line - 0.01 && !(water.Level > height))
                {
                    low++;
                    wrong.Add($"{line - height:F2} m");
                }
            }

            // Three metres on, then always the half that differs more: what is left is a leap.
            var (a, b) = (place, Near(place, 3 * field.Size / recipe.Radius));
            for (var k = 0; k < 12; k++)
            {
                var middle = Unit(a + b);
                (a, b) = Math.Abs(At(a).Height - At(middle).Height) > Math.Abs(At(middle).Height - At(b).Height) ? (a, middle) : (middle, b);
            }

            Assert.True(Math.Abs(At(a).Height - At(b).Height) < 0.05 * field.Size, $"The ground leaps by {At(a).Height - At(b).Height} m at {a}, weight {near.Weight}.");
        }

        Assert.InRange(shores, places / 300, int.MaxValue);
        Assert.True(low == 0, $"{low} of {shores} places beside a lake's water lie below it: {string.Join("; ", wrong.Take(8))}.");

        // Along each river into a lake and out of one: water all the way, falling, and at the shore no step.
        var (met, steps) = (0, new List<string>());
        var ends = wear.BodyWaters.Ends;
        for (var node = 0; node < ends.Rivers.Nodes; node++)
        {
            if (ends.Rivers.DownOf(node) < 0 || !ends.HasWater(node))
            {
                continue;
            }

            var reach = ends.Reach(node);
            if (lakes.At(reach.At(0).Direction).Weight < LakeField.Shore == lakes.At(reach.At(reach.End).Direction).Weight < LakeField.Shore)
            {
                continue;
            }

            met++;
            var last = double.NaN;
            for (var k = 0; k <= 2_000; k++)
            {
                var (height, stands, _) = At(reach.At(reach.End * k / 2_000).Direction);
                var top = Math.Max(height, stands);
                if (top > last + (0.5 * field.Size) || height > stands)
                {
                    steps.Add($"{(height > stands ? "dry by " : "up by ")}{(height > stands ? height - stands : top - last):F2} m at {k / 2000.0:F2}, weight {lakes.At(reach.At(reach.End * k / 2_000).Direction).Weight:F2}");
                    break;
                }

                last = top;
            }
        }

        Assert.InRange(met, cellsAcross == 256 ? 100 : 10, int.MaxValue);
        Assert.True(steps.Count <= 0.02 * met, $"{steps.Count} of {met} rivers don't run evenly into their lake: {string.Join("; ", steps.Take(12))}.");

        bool HasLevel(double3 place) => double.IsFinite(lakes.At(place).Stands);

        (double Height, double Stands, RiverWater Water) At(double3 place)
        {
            var height = ground.Height(place, 0, null, null, isSparse: true, grid: 0, out var water);
            return (height, water.Highest(0), water);
        }

        double3 Near(double3 place, double most)
        {
            var way = new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5);
            return Unit(place + (way * (most * random.NextDouble() / way.Length())));
        }

        static double3 Unit(double3 way) => way * (1 / way.Length());
    }

    // As a game gets it, from exact ground: water to float on, one class for it, the same for a whole Node, and ice where it is cold. Without asking for
    // it there is none.
    [Fact]
    public void ExactGround_AtALake_HasItsWater_ItsClassAndItsIce()
    {
        var recipe = new BodyRecipe
        {
            Seed = 1, Lakes = Lakes.Natural, SurfaceClasses = SurfaceClasses.Default.Before("lake", new SurfaceClass("clear shallows") { LakeBed = (0, 0.7), Liquid = SurfaceLiquid.Lake }),
        };
        var map = SharedBodies.Bake(recipe);
        var (waters, coarse, grid) = WatersOf(recipe, map);
        var full = Lake.Of(map).Where(one => !one.IsClosed).Select(one => one.Id).ToHashSet();
        var largest = waters.LakeWaters.Where(water => full.Contains(water.Lake) && water.Level > 5).MaxBy(water => water.Cells.Count)!;
        var (place, level) = (grid.Direction(largest.Cells.MinBy(coarse.At)), largest.Level);
        var node = CubeSphere.NodeAt(place, 9);
        using var launch = new BodyRegionsTests.Launch();
        var (ground, plain) = (launch.Regions.Of(recipe, map, 1), launch.Regions.Of(recipe with { Lakes = new Lakes() }, SharedBodies.Bake(recipe with { Lakes = new Lakes() }), 2));
        launch.UntilExact(ground, node);
        launch.UntilExact(plain, node);
        Assert.True(ground.TryGround(node, out var surface) && plain.TryGround(node, out _));

        var chunk = new SurfaceChunk();
        surface.Build(node, chunk);
        var liquid = new LiquidSample[SurfaceChunk.TileLength];
        surface.BuildLiquid(node, liquid);
        var (bounds, wet) = (surface.LiquidBounds(node), 0);
        for (var k = 0; k < 65 * 65; k += 7)
        {
            var (i, j) = (k % 65, k / 65);
            var direction = CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads);
            var (here, at) = (surface.SampleLiquid(direction), liquid[SurfaceChunk.IndexOf(i, j)]);
            Assert.Equal((here.Level, here.IsLake, here.FrozenShare), (at.Level, at.IsLake, at.FrozenShare));
            Assert.True(at.Kind is null || at.Level <= bounds.Max, $"Water at {at.Level} m over its Node's highest, {bounds.Max}.");
            if (at.IsLake && at.DepthAt(chunk.Heights[SurfaceChunk.IndexOf(i, j)]) > 1)
            {
                Assert.Equal(level, at.Level, 1e-3);

                // A row may ask how far inside the bed it is, of a full lake too. The edges' noise moves that by a little.
                var bed = at.LakeBed!.Value;
                Assert.Equal(here.LakeBed, at.LakeBed);
                Assert.True(surface.SampleClass(direction)?.Name is var name && (Math.Abs(bed - 0.7) < 0.03 ? name is "lake" or "clear shallows" : name == (bed < 0.7 ? "clear shallows" : "lake")), $"{name} at {bed}.");
                Assert.InRange(at.FrozenShare, 0, 1);
                wet++;
            }
        }

        Assert.InRange(wet, 20, int.MaxValue);
        Assert.True(plain.TryGround(node, out var dry) && !dry.SampleLiquid(place).IsLake);

        // On a dry basin's floor lies salt, at each point of a Node and at a place alone, and no water: also where it lies under the sea's level.
        // Few bodies have a floor there.
        var arid = new BodyRecipe { Seed = 14, OceanShare = 0.3, MeanTemperature = 298, Lakes = Lakes.Natural };
        var flat = launch.Regions.Of(arid, SharedBodies.Bake(arid), 3);
        launch.UntilExact(flat, new NodeId(0, 9, 0, 0));
        var beds = flat.Wear!.BodyWaters.Lakes!;
        var cells = BodyGrid.Whole(4 * beds.Size);
        var classes = new ushort[SurfaceChunk.TileLength];
        foreach (var (least, most) in (ReadOnlySpan<(double, double)>)[(50, double.PositiveInfinity), (double.NegativeInfinity, -5)])
        {
            // But where a region gives it up to a river of its own.
            var floors = Enumerable.Range(0, cells.Count).Where(cell => beds.At(cells.Direction(cell)) is { Weight: < 0.2, Beds: { Weight: > 0.55, Nearest: var at } } && at > least && at < most).Select(cell => cells.Direction(cell));
            var (salt, pan) = floors.Select(floor => (Node: CubeSphere.NodeAt(floor, 14), Ground: GroundOf(CubeSphere.NodeAt(floor, 14)))).First(one => one.Ground.SampleLiquid(CubeSphere.LatticeDirection(one.Node, 1, 1, 2)).LakeBed > 0.1);
            pan.Build(salt, chunk);
            pan.BuildClasses(chunk, classes);
            var salty = 0;
            for (var k = 0; k < 65 * 65; k += 7)
            {
                var direction = CubeSphere.LatticeDirection(salt, k % 65, k / 65, SurfaceChunk.Quads);
                if (pan.SampleLiquid(direction) is { RiverWidth: <= 0 } under)
                {
                    Assert.True(under.DepthAt(pan.Sample(direction).Height) == 0 && pan.SampleClass(direction)?.Name == "salt flat", $"{pan.SampleClass(direction)?.Name} at {direction}.");
                    salty += pan.Classes[SurfaceChunk.UnpackClasses(classes[SurfaceChunk.IndexOf(k % 65, k / 65)]).First].Name == "salt flat" ? 1 : 0;
                }
            }

            Assert.InRange(salty, 100, int.MaxValue);
        }

        // The map has it too, under the sea's level as well, where all other land is sea. But not for a body whose ground has no beds.
        var (dryMap, under0) = (SharedBodies.Bake(arid), 0);
        for (var cell = 0; cell < dryMap.Grid.Count; cell++)
        {
            var (height, isIn) = (dryMap.Layer<float>("height")[cell], dryMap.Layer<int>("lake")[cell] >= 0);
            var name = arid.SurfaceClasses[dryMap.Layer<byte>("class")[cell]].Name;
            Assert.True(height >= 0 || isIn || name is "sea" or "shallows", $"{name} at {height} m in the sea.");
            under0 += height < 0 && name == "salt flat" ? 1 : 0;
        }

        Assert.InRange(under0, 1, int.MaxValue);
        Assert.Contains("salt flat", Names(arid));
        Assert.DoesNotContain("salt flat", Names(arid with { Lakes = new Lakes { Evaporation = 1 } }));

        static IEnumerable<string> Names(BodyRecipe of) => SharedBodies.Bake(of).Layer<byte>("class") is var rows ? Enumerable.Range(0, 6 * 64 * 64).Select(cell => of.SurfaceClasses[rows[cell]].Name).Distinct() : [];

        ISurface GroundOf(NodeId at)
        {
            launch.UntilExact(flat, at);
            Assert.True(flat.TryGround(at, out var exact));
            return exact;
        }

        // A lake is frozen for as much of the year as its air is, all of it on a frozen world.
        var cold = BodyRecipe.Frozen with { Seed = 1, Lakes = Lakes.Natural };
        var ice = SharedBodies.Bake(cold);
        var fine = BodyGrid.Whole(BakeRegions.Fineness * ice.Grid.Size);
        var shape = new MapShape(cold, ice);
        var wear = CoarseWear.Of(cold, ice, shape)!;
        wear.Lay(int.MaxValue);
        var frozen = LakeField.Of(ice, wear.Waters, 1, BodyNature.Of(cold).Lapse);
        var inIce = Enumerable.Range(0, fine.Count).Select(cell => frozen.At(fine.Direction(cell))).Where(near => near.Weight > LakeField.Shore).ToArray();
        Assert.NotEmpty(inIce);
        Assert.All(inIce, near => Assert.Equal(1, near.FrozenShare));
    }

    // Around a basin under the sea's level: the sea takes it, or the land keeps it dry with all low ground about it. So nowhere does the sea stand over one
    // place and not over the next, both of them lower than it: that would be a wall of water. In front of a player it hung in the air (#671).
    [Theory]
    [InlineData(2, 0.3)]
    [InlineData(3, 0.4)]
    [InlineData(7, 0.4)]
    public void Sea_AroundABasinUnderItsLevel_EndsAtLand(ulong seed, double ocean)
    {
        var recipe = new BodyRecipe { Seed = seed, OceanShare = ocean, MeanTemperature = 298, Lakes = Lakes.Natural };
        var low = LowBasins.Of(recipe, SharedBodies.Bake(recipe));
        Assert.True(low.Dry + low.Taken > 0, "No basin of it lies under the sea's level.");
        Assert.True(low.Walls.Count == 0 && low.Points > 1_000, $"{low}: {string.Join(", ", low.Walls.Take(5))}");
    }

    // What a Node promises, where it is hardest to keep: at the edges of lakes, on steep coasts and in flat land, from Nodes of a thousand kilometres to
    // some metres. Both as for ground with rivers alone (ValleyLimits): bounds for every point, the error for all but one of 10,000, and of 1,000 where
    // walls stand behind the shore (YoungRanges).
    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(0.0625, 1, 1)]
    [InlineData(1, 4, 2, Traits = ["Category", "Slow"])]
    [InlineData(1.5, 1, 3, Traits = ["Category", "Slow"])]
    [InlineData(1, 1, 1, true)]
    [InlineData(1, 1, 1, false, 1)]
    public void BoundsAndErrors_AtShores_Hold(double size, double rain, ulong seed, bool hasVolcano = false, double young = 0)
    {
        var recipe = new BodyRecipe { Seed = seed, Radius = size * 6_371_000, Rainfall = rain, Lakes = Lakes.Natural, Relief = 1 + young, Landforms = new Landforms { YoungRanges = young } };
        var map = SharedBodies.Bake(recipe);
        if (hasVolcano)
        {
            // Where a full lake is deepest, and as narrow as there are any, so that water is left all around: a usual one is an island 30 km wide.
            var (waters, before, grid) = WatersOf(recipe, map);
            var full = Lake.Of(map).Where(one => !one.IsClosed).Select(one => one.Id).ToHashSet();
            var (_, middle) = waters.LakeWaters.Where(water => full.Contains(water.Lake)).SelectMany(water => water.Cells.Select(cell => (Deep: water.Level - before.At(cell), Cell: cell))).Max();
            var at = grid.Direction(middle);
            var pin = new LandformPin("in a lake", LandformKind.SteepVolcano, Math.Asin(at.Z) * 180 / Math.PI, Math.Atan2(at.Y, at.X) * 180 / Math.PI) { Width = 12_000, Height = 1_200 };
            recipe = recipe with { Landforms = new Landforms { Pins = [pin] } };
            map = SharedBodies.Bake(recipe);
        }

        var shape = new MapShape(recipe, map);
        var wear = CoarseWear.Of(recipe, map, shape)!;
        wear.Lay(int.MaxValue);
        wear.BodyWaters.Ends.Go(int.MaxValue);
        var fine = BodyGrid.Whole(BakeRegions.Fineness * map.Grid.Size);
        var coarse = new FineGround(shape, fine);
        var lakes = wear.BodyWaters.Lakes!;
        var ground = new MapGround(shape, new RiverField(recipe.Seed, recipe.Radius, fine.Size, wear.BodyWaters, 1, lakes), shape.LevelErrors(octaves: MapGround.SmoothOctaves));
        var errors = ground.LevelErrors(shape.Strongest);
        var shores = Enumerable.Range(0, fine.Count).Where(cell => lakes.At(fine.Direction(cell)).Weight is > 0 and < LakeField.Shore).ToArray();
        Assert.InRange(shores.Length, 100, int.MaxValue);

        // A steep volcano at a lake keeps its shape: it stands on the lake's ground and rises out of the water.
        var met = 0;
        foreach (var cone in shape.Steep is { } steep ? steep.Cones : [])
        {
            if (lakes.At(cone.Place) is { Weight: > 0 } near)
            {
                var alone = shape.StrengthAt(cone.Place, 0, out var rise);
                var (smooth, _) = near.Ground(shape.Map.Sample(cone.Place), alone);
                Assert.True(Height(cone.Place) > smooth + (0.7 * rise), $"A volcano of {rise} m is {Height(cone.Place) - smooth} m high at a lake.");
                shores[met++] = fine.CellAt(cone.Place);
            }
        }

        Assert.True(!hasVolcano || met > 0, "The volcano stands at no lake.");
        var (outside, over, points, farthest, first) = (0, 0, 0, 0.0, "");
        var gate = new object();
        Parallel.For(3, 19, new ParallelOptions { MaxDegreeOfParallelism = 4 }, level =>
        {
            var random = new Random(level);
            for (var n = 0; n < 250; n++)
            {
                var place = fine.Direction(shores[random.Next(shores.Length)]);
                place += new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5) * (2 / (double)fine.Size);
                var node = CubeSphere.NodeAt(place * (1 / place.Length()), level);
                var bounds = ground.Bounds(node);
                var error = ground.NodeError(node, level, errors[level], ground.LakesIn(node, null), RiverLevels.None);
                for (var k = 0; k < 12; k++)
                {
                    // A place in one of the Node's triangles, and what is drawn there.
                    var (i, j, flip) = (random.Next(SurfaceChunk.Quads), random.Next(SurfaceChunk.Quads), random.Next(2));
                    var (u, v) = (random.NextDouble(), random.NextDouble());
                    (u, v) = u + v > 1 ? (1 - u, 1 - v) : (u, v);
                    var (a, b, c) = (At(i + flip, j + flip), At(i + 1 - flip, j + flip), At(i + flip, j + 1 - flip));
                    var (x, y) = (i + flip + ((1 - (2 * flip)) * u), j + flip + ((1 - (2 * flip)) * v));
                    var scale = 1.0 / ((long)SurfaceChunk.Quads << level);
                    var here = Height(CubeSphere.Direction(node.Face, (((long)node.X * SurfaceChunk.Quads) + x) * scale, (((long)node.Y * SurfaceChunk.Quads) + y) * scale));
                    var off = Math.Abs((a * (1 - u - v)) + (b * u) + (c * v) - here);
                    lock (gate)
                    {
                        points++;
                        farthest = Math.Max(farthest, off / error);
                        over += off > error ? 1 : 0;
                        foreach (var height in (ReadOnlySpan<double>)[a, b, c, here])
                        {
                            if (height < bounds.Min || height > bounds.Max)
                            {
                                outside++;
                                first = first.Length > 0 ? first : $"{height:F1} m isn't in {bounds.Min:F1} to {bounds.Max:F1} on level {level}";
                            }
                        }
                    }
                }

                double At(int i, int j) => Height(CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads));
            }
        });

        Assert.True(outside == 0, $"{outside} heights lie outside their Node's Bounds: {first}.");
        Assert.True(over <= 5 + (points / (young > 0 ? 1_000 : 10_000)), $"{over} of {points} points lie farther off than the error says, the farthest {farthest:F1} times.");

        double Height(double3 place) => ground.Height(place, 0, null, null, isSparse: true, grid: 0, out _);
    }

    // Blots of one to some twenty cells, none beside another's.
    private static (double[] Levels, List<(int Cell, int Lake)> Cells) Scattered(BodyGrid grid)
    {
        var random = new Random(9);
        var (levels, cells, of) = (new List<double>(), new List<(int, int)>(), new Dictionary<int, int>());
        for (var lake = 0; lake < 900; lake++)
        {
            var open = new Queue<int>([random.Next(grid.Count)]);
            var (size, most) = (0, random.Next(1, 20));
            while (size < most && open.TryDequeue(out var cell))
            {
                var beside = Enumerable.Range(0, BodyGrid.Slots).Select(slot => grid.Neighbour(cell, slot)).Where(other => other >= 0).ToArray();
                if (of.ContainsKey(cell) || beside.Any(other => of.TryGetValue(other, out var there) && there != levels.Count))
                {
                    continue;
                }

                of.Add(cell, levels.Count);
                cells.Add((cell, levels.Count));
                size++;
                foreach (var other in beside.Where(_ => random.Next(3) > 0))
                {
                    open.Enqueue(other);
                }
            }

            if (size > 0)
            {
                levels.Add(random.Next(0, 1_000));
            }
        }

        return ([.. levels], cells);
    }

    private static BodyRecipe Recipe(string world) => world switch
    {
        "a quarter of the rain" => new BodyRecipe { RainFactor = 0.25 },
        "hot, little sea" => new BodyRecipe { OceanShare = 0.2, MeanTemperature = 300 },
        "no sea" => new BodyRecipe { OceanShare = 0, Rainfall = 0.3 },
        "wet" => new BodyRecipe { Rainfall = 3 },
        "frozen" => BodyRecipe.Frozen,
        "basins that fill up" => new BodyRecipe { OceanShare = 0.3, MeanTemperature = 298 },
        _ => new BodyRecipe(),
    } with { Seed = Seed.From(world == "basins that fill up" ? 7UL : 47UL) };

    // The waters that all regions of a body share, and the ground they were made from.
    private static (HeldWaters Held, FineGround Ground, BodyGrid Fine) WatersOf(BodyRecipe recipe, BodyMap map)
    {
        var (shape, fine) = (new MapShape(recipe, map), BodyGrid.Whole(BakeRegions.Fineness * map.Grid.Size));
        var wear = CoarseWear.Of(recipe, map, shape)!;
        wear.Lay(int.MaxValue);
        return (wear.Waters, new FineGround(shape, fine), fine);
    }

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
