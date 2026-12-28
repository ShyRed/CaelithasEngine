using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Tests.Bodies;
using CaelithasEngine.Universe.Systems;

namespace CaelithasEngine.Procedural.Tests.Climate;

/// <summary>
/// A body's rain: Earth's belts on bodies like Earth, wet slopes and dry lees where the wind says so, no drop made or lost on
/// the way, what a game asks for, and nothing of the cube.
/// </summary>
/// <remarks>Nine methods, as belts, their lean, slopes, the cube, coasts, cool seas, transport and Recipe are parts of their own and each breaks in its own way.</remarks>
public sealed class RainTests
{
    private const double Degree = Math.PI / 180;

    // docs/plans/worlds-sessions-bake.md, W4b, "Done when".
    [Theory]
    [InlineData(47, 32)]
    [InlineData(1, 32)]
    [InlineData(47, 256, Traits = ["Category", "Slow"])]
    [InlineData(338112, 256, Traits = ["Category", "Slow"])]
    public void Rain_OnABodyLikeEarth_FallsInEarthsBelts(ulong seed, int size)
    {
        var map = SharedBodies.Bake(BodyRecipe.Temperate with { Seed = seed }, size);
        var (grid, rain, runoff, height) = (map.Grid, map.Layer<float>(RainStage.Rain), map.Layer<float>(RainStage.Runoff), map.Layer<float>("height"));
        var (sums, areas) = (new double[36], new double[36]);
        var (left, land) = (0.0, 0.0);
        for (var cell = 0; cell < grid.Count; cell++)
        {
            var band = Math.Min(35, (int)((DetMath.Asin(grid.Direction(cell).Z) / Degree + 90) / 5));
            sums[band] += rain[cell] * (double)grid.Area(cell);
            areas[band] += grid.Area(cell);
            left += height[cell] >= 0 ? runoff[cell] * (double)grid.Area(cell) : 0;
            land += height[cell] >= 0 ? grid.Area(cell) : 0;
        }

        var bands = Array.ConvertAll(Enumerable.Range(0, 36).ToArray(), band => sums[band] / areas[band]);
        var peak = bands.Max();
        Assert.InRange(Middle(Array.IndexOf(bands, peak)), -13, 13);
        foreach (var side in (int[])[-1, 1])
        {
            var (dry, wet) = (Extreme(side, 15, 40, lowest: true), Extreme(side, 40, 65, lowest: false));
            Assert.True(dry < 0.45 * peak && wet > 1.15 * dry && wet < 0.8 * peak, $"The {(side < 0 ? "south" : "north")} has {dry:F2} m in its dry belt, {wet:F2} m beyond and {peak:F2} m at the equator.");
            Assert.True(Extreme(side, 80, 90, lowest: false) < 0.5 * dry, "The poles are not dry.");
        }

        Assert.InRange(left / land, 0.27 / 2, 0.27 * 2);

        double Extreme(int side, double from, double to, bool lowest)
        {
            var some = bands.Where((_, band) => Middle(band) * side > from && Middle(band) * side < to);
            return lowest ? some.Min() : some.Max();
        }

        static double Middle(int band) => (band * 5) - 87.5;
    }

    // Rings of twelve islands round the body, each with hills from north to south: two under the trades, which come from the east,
    // and two under the westerlies. So many alike leave no large highs between them. The same islands without hills say what
    // hills do.
    [Fact]
    public void Rain_OverHills_FallsOnTheSideTheWindComesFrom()
    {
        var (hills, flat) = (Rain(600), Rain(0));
        foreach (var (latitude, windward) in ((double, int)[])[(13, 1), (-13, 1), (47, -1), (-47, -1)])
        {
            var (wet, dry) = (Mean(hills, latitude, windward * 2.5), Mean(hills, latitude, windward * -4));
            var (before, behind) = (Mean(flat, latitude, windward * 2.5), Mean(flat, latitude, windward * -4));
            Assert.True(wet > 1.3 * before && dry < 0.8 * behind && wet > 2 * dry, $"At {latitude} degrees {wet:F2} m before the hills and {dry:F2} m behind them; without them {before:F2} and {behind:F2}.");
        }

        static BodyMap Rain(double height) => RainOver(64, new BodyRecipe(), place =>
        {
            var (north, east) = OnIsland(place);
            return Math.Abs(Math.Abs(Math.Abs(north) - 30) - 17) < 10 && Math.Abs(east) < 6.5 ? 200 + (height * Math.Exp(-east * east / 4)) : -4_000;
        });

        static double Mean(BodyMap map, double latitude, double degreesEast)
        {
            var (sum, count) = (0.0, 0);
            for (var cell = 0; cell < map.Grid.Count; cell++)
            {
                var (north, east) = OnIsland(map.Grid.Direction(cell));
                if (Math.Abs(north - latitude) < 6 && Math.Abs(east - degreesEast) < 1.5)
                {
                    (sum, count) = (sum + map.Layer<float>(RainStage.Rain)[cell], count + 1);
                }
            }

            return sum / count;
        }

        // Degrees of latitude, and as many to the east of the nearest island's middle.
        static (double North, double East) OnIsland(double3 place)
        {
            var (north, east) = Angles(place);
            return (north, (((east + 375) % 30) - 15) * Math.Cos(north * Degree));
        }
    }

    // Hills turned by 45 degrees about the poles get the same rain, turned as well, though each now lies on other cells, and where a face's
    // edge ran there is the middle of one. Rain that hangs on how the cells lean differs by 10 to 20 percent, and steps at the edges.
    [Fact]
    public void Rain_OverHillsTurnedAgainstTheCells_TurnsWithThem()
    {
        var random = new Random(1);
        var (hills, seas) = (Waves(40, 20), Waves(12, 6));
        var half = Math.Sqrt(0.5);
        var (straight, turned) = (Over(place => place), Over(Turned));
        var (rain, other) = (new BodyField(straight, RainStage.Rain), new BodyField(turned, RainStage.Rain));
        var (off, all) = (0.0, 0.0);
        for (var cell = 0; cell < turned.Grid.Count; cell++)
        {
            var place = turned.Grid.Direction(cell);
            if (Ground(Turned(place)) >= 0)
            {
                var falls = rain.Sample(Turned(place));
                (off, all) = (off + Math.Abs(other.Sample(place) - falls), all + falls);
            }
        }

        Assert.True(off < 0.04 * all, $"The rain on land differs by {off / all:P1} between hills and the same ones turned.");

        // A small body, over whose cells the ground under the air is evened out.
        BodyMap Over(Func<double3, double3> turn) => RainOver(64, new BodyRecipe { Radius = 6_371_000 / 4 }, place => Ground(turn(place)));

        double3 Turned(double3 place) => new(half * (place.X - place.Y), half * (place.X + place.Y), place.Z);

        double Ground(double3 place) => Height(seas, place) < -1 ? -4_000 : Math.Max(1, 1_500 + (335 * Height(hills, place)));

        (double3 Along, double From)[] Waves(int many, double fast) => [.. Enumerable.Range(0, many).Select(_ =>
        {
            var (z, turn) = ((2 * random.NextDouble()) - 1, 2 * Math.PI * random.NextDouble());
            var across = Math.Sqrt(1 - (z * z));
            return (new double3(across * Math.Cos(turn), across * Math.Sin(turn), z) * fast, 2 * Math.PI * random.NextDouble());
        })];

        static double Height((double3 Along, double From)[] waves, double3 place) => waves.Sum(wave => Math.Sin(double3.Dot(wave.Along, place) + wave.From));
    }

    // At 30 degrees the belts stand still: what makes one coast of a continent wet and the other a desert is the air round the
    // highs at sea.
    [Fact]
    public void Rain_OnAContinentAt30Degrees_WetsTheEastCoast()
    {
        var map = RainOver(64, new BodyRecipe(), place => Math.Abs(Angles(place).East - 20) < 25 && Math.Abs(place.Z) < 0.8 ? 100 : -4_000);
        foreach (var side in (int[])[-1, 1])
        {
            var (east, west) = (Mean(map, side * 30, 40, 45), Mean(map, side * 30, -5, 0));
            Assert.True(east > 1.6 * west, $"{east:F2} m on the east coast and {west:F2} m on the west coast, at {30 * side} degrees.");
        }
    }

    // Trades push a wide sea's warm water off to the west, so before a long coast to its east the sea is cool, and hardly any
    // rain falls there. An island is too short for that, and a sea within a continent too narrow: around both, rain is as it is
    // out at sea or more.
    [Fact]
    public void Rain_OverASea_FailsTowardsALongCoastToItsEast()
    {
        var map = RainOver(64, new BodyRecipe(), place =>
        {
            var (north, east) = Angles(place);
            var continent = Math.Abs(north) < 40 && east is > 0 and < 70 && !(Math.Abs(north) < 20 && east is > 30 and < 45);
            var island = (Math.Abs(Math.Abs(north) - 12) < 2 && east is > -90 and < -84) || (Math.Abs(north) < 2.5 && east is > -150 and < -144);
            return continent || island ? 100 : -4_000;
        });
        foreach (var north in (int[])[-12, 12])
        {
            var (coast, island, open, inland) = (Mean(map, north, -15, -5), Mean(map, north, -100, -92), Mean(map, north, -140, -120), Mean(map, north, 33, 42));
            Assert.True(coast < 0.3 * open && island > 0.8 * open && inland > 2 * coast, $"At {north} degrees {coast:F2} m before the coast, {island:F2} m west of the island, {inland:F2} m on the sea within and {open:F2} m far out.");
        }

        // The trades of both sides pull the sea apart along the equator, which cools it far beyond the coast.
        // An island does nothing there either.
        var (near, beside, far) = (Mean(map, 0, -35, -20), Mean(map, 0, -165, -155), Mean(map, 0, -140, -120));
        Assert.True(near < 0.75 * far && beside > 0.95 * far, $"On the equator {near:F2} m in the east, {beside:F2} m west of the island and {far:F2} m in the west.");
    }

    // Where the trades meet it rains most, and they meet in the half with more land. A body on a circle has the same rain when its
    // halves are swapped and it is turned half round, so that the land lies across the longitude of 180 degrees.
    [Fact]
    public void Rain_WithMoreLandInOneHalf_IsMostInThatHalf()
    {
        var (up, down) = (Over(1), Over(-1));
        for (var cell = 0; cell < up.Grid.Count; cell++)
        {
            var place = up.Grid.Direction(cell);
            var rain = up.Layer<float>(RainStage.Rain)[cell];
            Assert.Equal(rain, down.Layer<float>(RainStage.Rain)[up.Grid.CellAt(-place)], 0.02 * Math.Max(1, rain));
        }

        var (more, less) = (Mean(up, 7, -180, 180), Mean(up, -7, -180, 180));
        Assert.True(more > 1.1 * less, $"{more:F2} m at 7 degrees on the side with more land and {less:F2} m on the other.");

        static BodyMap Over(int side) => RainOver(32, new BodyRecipe { Orbit = new BodyOrbit { Eccentricity = 0 } }, place => Height(place * side));

        static double Height(double3 place) => Angles(place) is { North: > 20 and < 60, East: > -120 and < 120 } ? 100 : -4_000;
    }

    // The air holds the same water at a season's start and end, so what rains is what rose into it. And it is settled: twenty
    // times as strict changes nothing, also where rain differs a thousandfold between places and seasons, or a puddle is all the sea.
    [Theory]
    [InlineData("Earth's size", 32)]
    [InlineData("a small body", 32)]
    [InlineData("a large body", 32)]
    [InlineData("a puddle for a sea", 32)]
    [InlineData("hot summers", 32)]
    [InlineData("without a star", 32)]
    [InlineData("Earth's size", 256, Traits = ["Category", "Slow"])]
    [InlineData("a small body", 256, Traits = ["Category", "Slow"])]
    [InlineData("a puddle for a sea", 256, Traits = ["Category", "Slow"])]
    public void Air_InAnySeason_RainsWhatRoseIntoIt(string world, int size)
    {
        var temperate = BodyRecipe.Temperate with { Seed = 47 };
        var recipe = world switch
        {
            "a small body" => temperate with { Radius = 560_000, OceanShare = 0.5 },
            "a large body" => temperate with { Radius = 30_000_000 },
            "a puddle for a sea" => temperate with { OceanShare = 0.01 },
            "hot summers" => temperate with { OceanShare = 0.3, MeanTemperature = 360, TemperatureContrast = 2.4, SeasonSwing = 2.6, Orbit = new BodyOrbit { Light = 5_000, Day = 4e6, Tilt = 60 * Degree } },
            "without a star" => new BodyRecipe { Seed = 47, Orbit = new BodyOrbit { Light = 0 } },
            _ => temperate,
        };
        var (parameters, map) = (RainParameters.Of(recipe, BodyNature.Of(recipe)), SharedBodies.Bake(recipe, size));
        var context = new GenContext(new GenScratch(1 << 20));
        var (sky, settled) = (new RainStage.Sky(parameters, map, context), new RainStage.Sky(parameters, map, context));
        var (falls, better) = (new float[map.Grid.Count], new float[map.Grid.Count]);
        var (off, all) = (0.0, 0.0);
        for (var season = 0; season < Winds.Seasons; season++)
        {
            var (rain, evaporation, _) = sky.Solve(season, isWetEverywhere: false, falls);
            settled.Solve(season, isWetEverywhere: false, better, AirMoisture.Exact / 20);
            Assert.True(rain > 0 && Math.Abs(evaporation - rain) < (0.002 * rain) + 0.000_02, $"Season {season}: {rain} m rain and {evaporation} m rise.");
            off += falls.Zip(better, (one, other) => (double)Math.Abs(one - other)).Sum();
            all += better.Sum(value => (double)value);
        }

        Assert.True(off < 0.005 * all, $"Off by {off / all:P1}.");

        // Earth's wettest places have some 12 m a year. Slopes are far steeper on a small body, as mountains are as high there.
        Assert.True(world == "hot summers" || map.Layer<float>(RainStage.Rain).Values.ToArray().Max() < 18, "A cell drowns.");
    }

    // What mixes over the sides and corners of the cube's skewed cells mixes as over a sphere: a wave of degree 3 fades to the
    // share that theory gives, everywhere, at the cube's corners too.
    [Fact]
    public void Mixing_OfAWave_IsTheSpheres()
    {
        const double Fades = 1 / (0.14 * 0.14);
        var (grid, context) = (BodyGrid.Whole(32), new GenContext(new GenScratch(1 << 20)));
        var air = new AirMoisture(grid, context);
        var (weights, neighbours) = (AirMoisture.MixingWeights(grid, air.Neighbours, context), air.Neighbours);
        var wave = Array.ConvertAll(Enumerable.Range(0, grid.Count).ToArray(), cell => Wave(grid.Direction(cell)));
        var (now, next) = ((double[])wave.Clone(), new double[grid.Count]);
        for (var round = 0; round < 300; round++)
        {
            for (var cell = 0; cell < grid.Count; cell++)
            {
                var (sum, all) = (0.0, 0.0);
                for (var k = 8 * cell; k < (8 * cell) + 8; k++)
                {
                    Assert.True(weights.Span[k] >= 0);
                    (sum, all) = (sum + (weights.Span[k] * now[neighbours.Span[k]]), all + weights.Span[k]);
                }

                next[cell] = (sum + ((Fades + 12) * wave[cell] * air.Areas.Span[cell])) / (all + (Fades * air.Areas.Span[cell]));
            }

            (now, next) = (next, now);
        }

        var worst = Enumerable.Range(0, grid.Count).Max(cell => Math.Abs(now[cell] - wave[cell]));
        Assert.True(worst < 0.01 * wave.Max(), $"Off by up to {worst / wave.Max():P1} of the wave's height.");

        // x (5 z² − 1), turned so that no axis of the cube is its own.
        static double Wave(double3 place)
        {
            var (x, z) = (double3.Dot(place, new double3(0.6, 0.64, -0.48)), double3.Dot(place, new double3(0, 0.6, 0.8)));
            return x * ((5 * z * z) - 1);
        }
    }

    // What a game sets is what falls, whatever the body has by itself, and a report names what is odd about it.
    [Fact]
    public void Rainfall_AskedFor_IsMet_AndReported()
    {
        // The last is cold with high mountains: without a ceiling 5 m of rain bring some of its cells more than 60.
        BodyRecipe[] worlds =
        [
            BodyRecipe.Temperate, BodyRecipe.Desert, BodyRecipe.Frozen, new() { OceanShare = 0.04 }, new() { OceanShare = 0, Orbit = new BodyOrbit { Light = 0 } }, new() { Mass = 1e300 },
            new() { Orbit = new BodyOrbit { Light = 50, Day = 9_129 }, Pressure = 8.1, TemperatureContrast = 2, SeasonSwing = 2.7, Radius = 433_981, Tectonics = new() { Strength = 3 } },
        ];
        foreach (var world in worlds)
        {
            var recipe = world with { Seed = 47 };
            var before = SharedBodies.Ground(recipe with { Rainfall = 0 }, 16);
            var (free, last) = (Means(recipe), (Rain: 0.0, Runoff: 0.0, Wettest: 0f));
            foreach (var asked in (double[])[0.1, 5])
            {
                var means = Means(recipe with { Rainfall = asked });
                Assert.Equal(asked, means.Rain, 0.001);
                Assert.True(means.Wettest <= RainStage.CeilingAt(asked) * 1.000_01, $"{recipe}: {asked} m of rain bring one cell {means.Wettest} m.");
                Assert.True(means.Runoff >= last.Runoff, $"{recipe}: {asked} m of rain leave {means.Runoff} m, less leave {last.Runoff} m.");
                last = means;
            }

            Assert.Equal(1.5 * free.Rain, Means(recipe with { RainFactor = 1.5 }).Rain, 0.001);
            Assert.Equal(0, Means(recipe with { RainFactor = 0 }).Rain);
            Assert.True(recipe.OceanShare == 0 == (free.Rain == 0), $"{recipe}: {free}");

            (double Rain, double Runoff, float Wettest) Means(in BodyRecipe changed)
            {
                var map = Run(new RainStage(), before, changed);
                var (rain, runoff) = (map.Layer<float>(RainStage.Rain), map.Layer<float>(RainStage.Runoff));
                var (fallen, left, all) = (0.0, 0.0, 0L);
                for (var cell = 0; cell < map.Grid.Count; cell++)
                {
                    Assert.True(runoff[cell] >= 0 && runoff[cell] <= rain[cell] && float.IsFinite(rain[cell]));
                    fallen += rain[cell] * (double)map.Grid.Area(cell);
                    left += runoff[cell] * (double)map.Grid.Area(cell);
                    all += map.Grid.Area(cell);
                }

                return (fallen / all, left / all, rain.Values.ToArray().Max());
            }
        }

        // Never without air. What is odd is named, and only what can't be is Unmet.
        var airless = new BodyRecipe { Pressure = 0, OceanShare = 0.5, Rainfall = 1 };
        Assert.Equal(0, new BodyClimate(BodyBakes.BakeNow(airless, 16, new GenScratch(1 << 20)), airless).RainAt(new double3(1, 0, 0)));
        Assert.Equal(CheckOutcome.Unmet, airless.Check().Checks[3].Outcome);
        Assert.Equal(new BodyCheck(BodyConstraint.Rain, CheckOutcome.BrokenByPin, BodyPin.Rainfall), (BodyRecipe.Desert with { Rainfall = 0.5 }).Check().Checks[3]);
        Assert.Equal(new BodyCheck(BodyConstraint.Rain, CheckOutcome.BrokenByPin, BodyPin.Rainfall), (BodyRecipe.Temperate with { Rainfall = 5 }).Check().Checks[3]);
        Assert.Equal(CheckOutcome.Held, (BodyRecipe.Temperate with { Rainfall = 1.5 }).Check().Checks[3].Outcome);

        // By itself it has 1.1 m, and its light could lift 3.1.
        Assert.Equal(CheckOutcome.Held, (BodyRecipe.Temperate with { RainFactor = 2.5 }).Check().Checks[3].Outcome);
        Assert.Equal(CheckOutcome.Held, (BodyRecipe.Ocean with { RainFactor = 3, Orbit = new BodyOrbit { Light = 0 } }).Check().Checks[3].Outcome);
        Assert.Equal(new BodyCheck(BodyConstraint.Rain, CheckOutcome.BrokenByPin, BodyPin.RainFactor), (BodyRecipe.Ocean with { RainFactor = 3 }).Check().Checks[3]);

        // A warm lake loses a metre or two a year, more in low country, and ice none.
        var body = BodyBakes.BakeNow(BodyRecipe.Temperate, 16, new GenScratch(1 << 20));
        var climate = new BodyClimate(body, BodyRecipe.Temperate);
        Assert.InRange(climate.EvaporationAt(new double3(1, 0, 0), 0), 1.2, 2);
        Assert.True(climate.EvaporationAt(new double3(1, 0, 0), 2_000) < climate.EvaporationAt(new double3(1, 0, 0), 0) - 0.5);
        Assert.Equal(0, climate.EvaporationAt(new double3(0, 0, 1), 3_000));

        // And what falls on the wettest place runs off but for what the warmth takes: no more than a lake there would lose.
        var fallen = body.Layer<float>(RainStage.Rain).Values;
        var wettest = body.Grid.Direction(fallen.IndexOf(fallen.ToArray().Max()));
        Assert.InRange(climate.RainAt(wettest) - climate.RunoffAt(wettest), 0.5, climate.EvaporationAt(wettest, 0));
    }

    // A body's mean rain within 4 degrees of a latitude and between two longitudes.
    private static double Mean(BodyMap map, double latitude, double from, double to)
    {
        var (sum, count) = (0.0, 0);
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            var (north, east) = Angles(map.Grid.Direction(cell));
            if (Math.Abs(north - latitude) < 4 && east > from && east < to)
            {
                (sum, count) = (sum + map.Layer<float>(RainStage.Rain)[cell], count + 1);
            }
        }

        return sum / count;
    }

    // The Climate over ground of our own.
    private static BodyMap RainOver(int size, BodyRecipe recipe, Func<double3, double> ground)
    {
        var grid = BodyGrid.Whole(size);
        var map = new BodyMap(grid, [new BodyLayer<float>("height", Array.ConvertAll(Enumerable.Range(0, grid.Count).ToArray(), cell => (float)ground(grid.Direction(cell))))]);
        return Run(new RainStage(), Run(new ClimateStage(), map, recipe), recipe);
    }

    private static BodyMap Run(BodyStage stage, BodyMap before, in BodyRecipe recipe) => before.Overlay(new BodyStageGenerator(stage).Generate(
        new BodyStageRecipe { Work = stage.For(new BodyInput(recipe)), Size = before.Grid.Size, BeforeKey = 0, CoarserKey = 0, Before = before }, new GenContext(new GenScratch(1 << 20))));

    private static (double North, double East) Angles(double3 place) => (Math.Asin(place.Z) / Degree, Math.Atan2(place.Y, place.X) / Degree);
}
