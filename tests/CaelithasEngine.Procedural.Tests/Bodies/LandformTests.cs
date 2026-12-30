using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Systems;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>Landforms a developer asks for: nothing of them in a body without, more of a kind only adds, and a pinned one stands where
/// and as high as asked, whatever else changes.</summary>
public sealed class LandformTests
{
    // At the size where volcanoes show. Only the ground: rivers and rain take most of a bake.
    private const int Size = 256;

    // Every cache entry and every region of a body made before there were Landforms or Surface Classes hangs on this.
    [Fact]
    public void Recipe_ThatAsksForNothingNew_KeepsTheKeyItHadBefore()
    {
        Assert.Equal("f6e4d1fad6b327375e2c82b4a020aea5", KeyOf(new BodyRecipe { Seed = 1 }));
        Assert.Equal("f6e4d1fad6b327375e2c82b4a020aea5", KeyOf(new BodyRecipe { Seed = 1, Landforms = new Landforms { VolcanoChains = 0, Archipelagos = 0, Islands = IslandShape.Clumps, Pins = [] } }));
        Assert.NotEqual("f6e4d1fad6b327375e2c82b4a020aea5", KeyOf(new BodyRecipe { Seed = 1, Landforms = Landforms.Natural }));
        Assert.Equal("f6e4d1fad6b327375e2c82b4a020aea5", KeyOf(new BodyRecipe { Seed = 1, SurfaceClasses = [.. SurfaceClasses.Default] }));
        Assert.NotEqual("f6e4d1fad6b327375e2c82b4a020aea5", KeyOf(new BodyRecipe { Seed = 1, SurfaceClasses = SurfaceClasses.None }));

        static string KeyOf(BodyRecipe recipe)
        {
            var writer = new RecipeWriter(stackalloc byte[512]);
            try
            {
                recipe.Write(ref writer);
                return writer.Hash().ToString("x32", null);
            }
            finally
            {
                writer.Dispose();
            }
        }
    }

    // A player who sees "as many as it would have" is told how many, and asking for that many makes the same ground.
    [Fact]
    public void Report_WhereTheAmountIsLeftToTheBody_SaysTheOneItIsMadeWith()
    {
        var open = new BodyRecipe { Seed = 5, Landforms = Landforms.Natural with { YoungRanges = null } };
        var told = open.Check().Landforms;
        Assert.InRange(told.VolcanoChains!.Value, 0.3, 2);
        Assert.InRange(told.SteepVolcanoes!.Value, 0.3, 2);
        Assert.InRange(told.OldRanges!.Value, 0.3, 2);
        Assert.InRange(told.YoungRanges!.Value, 0.6, 1.4);
        Assert.InRange((open with { Landforms = open.Landforms with { Archipelagos = null } }).Check().Landforms.Archipelagos!.Value, 0.3, 2);
        Assert.Equal(0, (open with { OceanShare = 1, Landforms = open.Landforms with { Archipelagos = null } }).Check().Landforms.Archipelagos);
        Assert.Equal(SharedBodies.Plain(SharedBodies.Ground(open with { Landforms = told }, 64)), SharedBodies.Plain(SharedBodies.Ground(open, 64)));
        Assert.Equal(0, (open with { Tectonics = new Tectonics { Style = TectonicStyle.None } }).Check().Landforms.OldRanges);
        Assert.Equal(0, (open with { Tectonics = new Tectonics { Style = TectonicStyle.None } }).Check().Landforms.YoungRanges);
        Assert.Equal(0, (open with { Radius = 1_000_000 }).Check().Landforms.VolcanoChains);

        // Craters: a dead body keeps them longest. One with a sea has none, whatever is asked, and says so.
        var bare = BodyRecipe.Rocky with { Landforms = new Landforms { ResurfacingAge = null } };
        Assert.InRange(bare.Check().Landforms.ResurfacingAge!.Value, 1, 4_200);
        Assert.Equal(CheckOutcome.Held, bare.Check().Checks[(int)BodyConstraint.Landforms].Outcome);
        var wet = new BodyRecipe { Seed = 5, Landforms = new Landforms { ResurfacingAge = 4_000 } };
        Assert.Equal((0, CheckOutcome.Unmet), (wet.Check().Landforms.ResurfacingAge, wet.Check().Checks[(int)BodyConstraint.Landforms].Outcome));
    }

    // The ground of one body with each kind, the same bits on every machine: Version and hash change together.
    [Theory]
    [InlineData(LandformKind.VolcanoChain, 64, "c565df63b69661514c3c5439610b5f33")]
    [InlineData(LandformKind.VolcanoChain, 256, "9884de17de96e1c4c26956d03c358d4d", Traits = ["Category", "Slow"])]
    [InlineData(LandformKind.OldRange, 64, "e8a29969a4d03bef0bdf8f3a35812f64")]
    [InlineData(LandformKind.OldRange, 256, "07a673eefc01351516a20ca78032c223", Traits = ["Category", "Slow"])]
    [InlineData(LandformKind.SteepVolcano, 64, "aad252d3d83b9f1ecefdeaad9d0bd8eb")]
    [InlineData(LandformKind.SteepVolcano, 256, "df21abc4afb08349936ff492f11245b2", Traits = ["Category", "Slow"])]
    [InlineData(LandformKind.Archipelago, 64, "4704c97e864417e4c5de8c84bd15fe0f")]
    [InlineData(LandformKind.Archipelago, 256, "26d8285c605472e2561b04c22c5a2d9f", Traits = ["Category", "Slow"])]
    public void Ground_WithLandforms_IsPinnedByAGoldenHash(LandformKind kind, int size, string expected)
    {
        var landforms = kind switch
        {
            LandformKind.OldRange => new Landforms { OldRanges = 1, Pins = [new LandformPin("worn", LandformKind.OldRange, 30, 60) { HeadingDegrees = 20 }] },
            LandformKind.Archipelago => new Landforms { Archipelagos = 2, Islands = IslandShape.HighAmongLow, Pins = [IslandGroundTests.InOpenSea(SharedBodies.Ground(new BodyRecipe { Seed = 1 }, size)) with { Height = 600, Width = 900_000 }] },
            LandformKind.SteepVolcano => new Landforms { SteepVolcanoes = 1, Pins = [new LandformPin("steep", LandformKind.SteepVolcano, 30, 60) { Height = 3_000 }] },
            _ => new Landforms { VolcanoChains = 2, Pins = [new LandformPin("one", LandformKind.Volcano, 30, 60) { Height = 5_000 }, new LandformPin("row", LandformKind.VolcanoChain, -10, -150) { HeadingDegrees = 45, Length = 2e6 }] },
        };
        var recipe = new BodyRecipe { Seed = 1, Landforms = landforms };
        using var hash = new GoldenHash();
        var map = SharedBodies.Ground(recipe, size);
        hash.Add<byte>(SharedBodies.Plain(map));
        var highest = double.NegativeInfinity;
        if (kind == LandformKind.Archipelago)
        {
            // Its islands stand on the ground alone, which the map says nothing of.
            var ground = new CoarseSurface(recipe, map);
            var middle = PlaceOf(landforms.Pins[0]);
            for (var k = 0; k < 500; k++)
            {
                var place = middle + (new double3(k % 25, k / 25, 0) * 1e-4);
                var sample = ground.Sample(place * (1 / Math.Sqrt(double3.Dot(place, place))));
                hash.Add(sample.Height).Add(sample.Normal.X);
                highest = Math.Max(highest, sample.Height);
            }

            Assert.True(highest > 0, $"No island there: {highest} m.");
        }

        Assert.Equal(expected, hash.ToString());
    }

    // On another Seed, with chains around it and with the pins in another order: each keeps its place and height, on land and in the sea,
    // and what else is asked holds. Ground from noise alone is quick to make.
    [Theory]
    [InlineData(TectonicStyle.None)]
    [InlineData(TectonicStyle.Plates, Traits = ["Category", "Slow"])]
    public void Pins_OnAnotherSeedAndAmongOthers_StandWhereAndAsHighAsAsked(TectonicStyle style)
    {
        LandformPin[] pins =
        [
            new("one", LandformKind.Volcano, 12, -40) { Height = 5_000, Width = 240_000 },
            new("two", LandformKind.Volcano, -35, 100) { Height = 3_000 },

            // So near that both summits share cells.
            new("beside two", LandformKind.Volcano, -35, 100.7) { Height = 2_500 },
            new("three", LandformKind.Volcano, 60, 10) { Height = 4_000, Width = 500_000 },
        ];
        foreach (var seed in (ulong[])[3, 4])
        {
            var plain = new BodyRecipe { Seed = seed, OceanShare = 0.6, Tectonics = new Tectonics { Style = style } };
            var before = SharedBodies.Through<HeightStage>(plain, Size);
            var ground = new BodyField(before, "height");
            var recipe = plain with { Landforms = new Landforms { VolcanoChains = 1, Pins = [.. pins] } };
            var map = SharedBodies.Through<HeightStage>(recipe, Size);
            var field = new BodyField(map, "height");

            // No ground sinks but by what the sea rises, all of it alike.
            var rose = 0f;
            for (var cell = 0; cell < map.Grid.Count; cell++)
            {
                rose = Math.Max(rose, before.Layer<float>("height")[cell] - map.Layer<float>("height")[cell]);
            }

            foreach (var pin in pins)
            {
                var place = PlaceOf(pin);
                var asked = Math.Max(0, ground.Sample(place) - rose) + pin.Height!.Value;
                Assert.True(Math.Abs(field.Sample(place) - asked) < 0.02 * asked, $"Seed {seed}: '{pin.Name}' stands at {field.Sample(place):F0} m, asked for {asked:F0}.");
                Assert.Equal(255, map.Layer<byte>("young")[map.Grid.CellAt(place)], 30.0);
            }

            var (heights, sea, all) = (map.Layer<float>("height"), 0L, 0L);
            for (var cell = 0; cell < map.Grid.Count; cell++)
            {
                (sea, all) = (heights[cell] < 0 ? sea + map.Grid.Area(cell) : sea, all + map.Grid.Area(cell));
            }

            Assert.Equal(0.6, (double)sea / all, 0.001);
            Array.Reverse(pins);
            var other = SharedBodies.Through<HeightStage>(recipe with { Landforms = recipe.Landforms with { Pins = [.. pins] } }, Size);
            Assert.True(SharedBodies.Plain(map).AsSpan().SequenceEqual(SharedBodies.Plain(other)), $"Seed {seed}: another order of the pins gives other bits.");
        }

        LandformPin islands = new("islands", LandformKind.Archipelago, 0, 0);
        Assert.Equal(CheckOutcome.Held, Outcome(0.6));
        Assert.Equal(CheckOutcome.Unmet, Outcome(1));
        Assert.Equal((CheckOutcome.Held, CheckOutcome.Unmet), (Outcome(0.6, islands), Outcome(0, islands)));

        // Of two steep ones too near to each other the later is left out, and who asks hears of it.
        LandformPin steep = new("steep", LandformKind.SteepVolcano, 48, 11), far = new("far", LandformKind.SteepVolcano, 48, 13), near = new("near", LandformKind.SteepVolcano, 48, 11.3);
        Assert.Equal(CheckOutcome.Held, Outcome(0.6, steep, far));
        Assert.Equal(CheckOutcome.Unmet, Outcome(0.6, steep, far, near));

        CheckOutcome Outcome(double sea, params LandformPin[] more) =>
            new BodyRecipe { OceanShare = sea, Landforms = new Landforms { Pins = [.. pins, .. more] } }.Check().Checks[(int)BodyConstraint.Landforms].Outcome;
    }

    // Twice as many chains: no ground sinks but for the few metres the sea rises, and beside a summit, which keeps its height where another
    // chain now lifts the floor under it. And more islands stand in deep sea.
    [Fact]
    [Trait("Category", "Slow")]
    public void Chains_MoreOfThem_OnlyAdd()
    {
        var plain = new BodyRecipe { Seed = 5 };
        var maps = Array.ConvertAll([0.0, 1, 2], amount => SharedBodies.Through<HeightStage>(plain with { Landforms = new Landforms { VolcanoChains = amount } }, Size).Layer<float>("height"));
        var islands = new int[maps.Length];
        for (var k = 1; k < maps.Length; k++)
        {
            for (var cell = 0; cell < maps[0].Count; cell++)
            {
                Assert.True(maps[k][cell] > maps[k - 1][cell] - 100, $"Cell {cell} sank from {maps[k - 1][cell]} to {maps[k][cell]} m.");
                islands[k] += maps[0][cell] < -3_000 && maps[k][cell] > 0 ? 1 : 0;
            }
        }

        Assert.True(islands[1] > 20 && islands[2] > islands[1], $"{islands[1]} and {islands[2]} cells of deep sea are islands now.");
    }

    // Old ranges lie on land without young mountains and are as high after erosion as real ones, whose crests stand 390 to 890 m over the
    // land around (docs/research/volcanoes-and-old-ranges.md). Twice as many leave the first ones as they are.
    [Fact]
    [Trait("Category", "Slow")]
    public void OldRanges_StandOnQuietLand_AsHighAsRealOnes()
    {
        var plain = new BodyRecipe { Seed = 5 };
        var bodies = Array.ConvertAll([0.0, 1, 2], amount => plain with { Landforms = new Landforms { OldRanges = amount } });
        var before = Array.ConvertAll(bodies, body => SharedBodies.Through<HeightStage>(body, Size));
        var (height, uplift) = (before[0].Layer<float>("height"), before[0].Layer<float>("uplift"));
        var (after, bare) = (SharedBodies.Ground(bodies[1], Size).Layer<float>("height"), SharedBodies.Ground(plain, Size).Layer<float>("height"));
        var crests = new List<float>();
        for (var cell = 0; cell < height.Count; cell++)
        {
            var (raised, twice) = (before[1].Layer<float>("uplift")[cell] - uplift[cell], before[2].Layer<float>("uplift")[cell] - uplift[cell]);
            Assert.True(raised >= 0 && twice >= raised, $"Cell {cell} was raised by {raised} m, and by {twice} with twice as many.");
            if (raised > 900)
            {
                Assert.True(height[cell] > -300 && uplift[cell] < 1_500, $"A crest at cell {cell}, on ground at {height[cell]} m with a belt of {uplift[cell]} m.");
                crests.Add(after[cell] - bare[cell]);
            }
        }

        crests.Sort();
        Assert.True(crests.Count > 100, $"{crests.Count} cells of crest.");
        Assert.InRange(crests[crests.Count / 2], 390, 1_100);
    }

    // Steep volcanoes stand on dry land, most of them beside high young mountains, and twice as many leave the first ones as they are. A
    // pinned one is there too, on another Seed as well.
    [Fact]
    [Trait("Category", "Slow")]
    public void SteepVolcanoes_StandOnLandByYoungMountains_AndMoreOnlyAdd()
    {
        LandformPin pin = new("it", LandformKind.SteepVolcano, 48, 11) { Height = 3_000, Width = 40_000 };
        foreach (var seed in (ulong[])[5, 6])
        {
            var plain = new BodyRecipe { Seed = seed };
            var maps = Array.ConvertAll([0.0, 1, 2], amount => SharedBodies.Through<HeightStage>(plain with { Landforms = new Landforms { SteepVolcanoes = amount, Pins = [pin] } }, Size));
            var (grid, height, uplift) = (maps[0].Grid, maps[0].Layer<float>("height"), maps[0].Layer<float>("uplift"));
            var (few, many) = (maps[1].Layer<int>("steep"), maps[2].Layer<int>("steep"));
            var pinned = maps[0].Layer<int>("steep")[grid.CellAt(PlaceOf(pin))];
            Assert.NotEqual(0, pinned);
            Assert.Equal(pinned, few[grid.CellAt(PlaceOf(pin))]);
            var (all, high) = (new Dictionary<int, double>(), new HashSet<int>());
            for (var cell = 0; cell < grid.Count; cell++)
            {
                if (few[cell] == 0 || few[cell] == pinned)
                {
                    continue;
                }

                Assert.Equal(few[cell], many[cell]);
                Assert.True(height[cell] > 0, $"Seed {seed}: number {few[cell]} reaches cell {cell} at {height[cell]} m.");
                all[few[cell]] = all.GetValueOrDefault(few[cell]) + maps[1].Layer<float>("uplift")[cell] - uplift[cell];
                for (var other = 0; other < BodyGrid.Slots; other++)
                {
                    if (grid.Neighbour(cell, other) is >= 0 and var near && uplift[near] > 500)
                    {
                        high.Add(few[cell]);
                    }
                }
            }

            Assert.InRange(all.Count, 40, 160);
            Assert.All(all, one => Assert.True(one.Value > 5, $"Seed {seed}: number {one.Key} raises its cells by {one.Value} m."));
            Assert.True(high.Count > 0.6 * all.Count, $"Seed {seed}: {high.Count} of {all.Count} stand by young mountains.");
        }
    }

    // Archipelagos lie on shelves alone, more of them only add, and every cell of one stays sea, so that the sea's share holds and rain and
    // rivers find what they would without. Every other cell keeps its height to the bit.
    [Fact]
    [Trait("Category", "Slow")]
    public void Archipelagos_LieOnShelves_AndMoreOnlyAdd()
    {
        foreach (var seed in (ulong[])[5, 11])
        {
            var plain = new BodyRecipe { Seed = seed };
            var maps = Array.ConvertAll([0.0, 2, 6], amount => SharedBodies.Through<HeightStage>(plain with { Landforms = new Landforms { Archipelagos = amount } }, Size));
            var (grid, height) = (maps[0].Grid, maps[0].Layer<float>("height"));
            var (few, many) = (maps[1].Layer<byte>("drowned"), maps[2].Layer<byte>("drowned"));
            var (shelf, some, more) = (0L, 0L, 0L);
            for (var cell = 0; cell < grid.Count; cell++)
            {
                Assert.True(many[cell] >= few[cell], $"Seed {seed}: more of them leave out cell {cell}.");
                Assert.Equal(height[cell] < 0, maps[2].Layer<float>("height")[cell] < 0);
                shelf += height[cell] is < 0 and > -260 ? grid.Area(cell) : 0;
                (some, more) = (some + (few[cell] > 0 ? grid.Area(cell) : 0), more + (many[cell] > 0 ? grid.Area(cell) : 0));
                if (many[cell] == 0)
                {
                    Assert.Equal(height[cell], maps[2].Layer<float>("height")[cell]);
                }
                else
                {
                    Assert.InRange(height[cell], -261, 0);
                }
            }

            // Some of the shelf asked for lies too near the open sea.
            Assert.InRange((double)some / shelf, 0.05, 0.1);
            Assert.InRange((double)more / shelf, 0.17, 0.3);
        }
    }

    // Rivers have only begun on a young volcano, so on rainy land it still stands after erosion, where an old one is worn down.
    [Fact]
    [Trait("Category", "Slow")]
    public void Erosion_OnRainyLand_SparesAYoungVolcano_AndWearsAnOldOne()
    {
        var plain = new BodyRecipe { Seed = 47, OceanShare = 0.7, MeanTemperature = 288 };
        var before = SharedBodies.Through<HeightStage>(plain, Size);
        var ground = new BodyField(before, "height");
        LandformPin pin = new("it", LandformKind.Volcano, -52, 80) { Height = 4_000, Width = 220_000 };
        Assert.InRange(ground.Sample(PlaceOf(pin)), 50, 2_000);
        var (young, old) = (Summit(0), Summit(40));

        Assert.InRange(young, 3_200, 5_000);
        Assert.True(old < 0.5 * young, $"After 40 million years {old:F0} m are left, of a young one {young:F0} m.");

        double Summit(double age)
        {
            var worn = new BodyField(SharedBodies.Ground(plain with { Landforms = new Landforms { Pins = [pin with { Age = age }] } }, Size), "height");
            return worn.Sample(PlaceOf(pin)) - ground.Sample(PlaceOf(pin));
        }
    }

    private static double3 PlaceOf(in LandformPin pin)
    {
        var (latitude, longitude) = (pin.LatitudeDegrees * Math.PI / 180, pin.LongitudeDegrees * Math.PI / 180);
        var across = DetMath.Cos(latitude);
        return new double3(across * DetMath.Cos(longitude), across * DetMath.Sin(longitude), DetMath.Sin(latitude));
    }
}
