using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Tests.Bodies;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Stars;
using CaelithasEngine.Universe.Systems;

namespace CaelithasEngine.Procedural.Tests.Climate;

/// <summary>
/// A body's temperatures: Earth's from Earth's orbit, sound ones from any other, those a game asks for whatever physics says,
/// and seasons that follow Universe Time without a new Bake.
/// </summary>
public sealed class ClimateTests
{
    private const double Freezing = 273.15;

    // The share of land by latitude, south to north in steps of 10 degrees, measured on ETOPO 2022.
    private static readonly double[] EarthsLand =
        [1, 0.71, 0.10, 0.01, 0.03, 0.11, 0.23, 0.22, 0.24, 0.23, 0.26, 0.38, 0.43, 0.52, 0.57, 0.72, 0.31, 0.10];

    // docs/research/planet-climate.md, section 8, but for the contrast: its 59 °C counts the height of Antarctica's ice, and
    // these temperatures are for sea level.
    [Fact]
    public void Balance_OfEarth_GivesEarthsYear()
    {
        var land = Array.ConvertAll(Enumerable.Range(0, EnergyBalance.Bands).ToArray(), band => EarthsLand[(int)((Latitude(band) + 90) / 10)]);
        var earth = EnergyBalance.Solve(Balance(new BodyRecipe()), land, Context());
        var mean = Array.ConvertAll(Enumerable.Range(0, EnergyBalance.Bands).ToArray(), band => earth.Sea[band] + (land[band] * (earth.Land[band] - earth.Sea[band])) - Freezing);

        Assert.Equal(341.4, earth.MeanLight, 1.5);
        Assert.Equal(15, earth.Mean - Freezing, 1.5);
        Assert.Equal(27, mean.Max(), 1.5);
        Assert.InRange(Latitude(Array.IndexOf(mean, mean.Max())), -10, 10);
        Assert.InRange(mean.Max() - ((mean[0] + mean[^1]) / 2), 42, 56);
        Assert.InRange(Latitude(Array.FindLastIndex(mean, celsius => celsius > 0)), 52, 64);
        Assert.InRange(Latitude(Array.FindIndex(mean, celsius => celsius > 0)), -64, -52);

        // Inland, summers and winters lie far apart; at sea they hardly do, and they come later.
        var north = Band(50);
        Assert.InRange(Swing(earth.LandCosine[north], earth.LandSine[north]), 11, 20);
        Assert.InRange(Swing(earth.SeaCosine[north], earth.SeaSine[north]), 2, 6);
        var south = Band(-50);
        Assert.True((earth.LandCosine[north] * earth.LandCosine[south]) + (earth.LandSine[north] * earth.LandSine[south]) < 0, "The hemispheres' summers come together.");
    }

    // Where ice can tip a body over, a year of any length: the balance itself meets the mean, not a shift at its end.
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(30)]
    public void Balance_MeanAskedFor_IsMet_HoweverLongTheYear(double years)
    {
        var land = new double[EnergyBalance.Bands];
        Array.Fill(land, 0.3);
        foreach (var mean in (double[])[213, 243, 253, 258, 263, 268, 288, 328])
        {
            var input = Balance(new BodyRecipe { MeanTemperature = mean });
            Assert.Equal(mean, EnergyBalance.Solve(input with { Year = years * input.Year }, land, Context()).Mean, 0.3);
        }

        Array.Fill(land, 1);
        var ellipse = Balance(new BodyRecipe { MeanTemperature = 393, OceanShare = 0 }) with { Eccentricity = 0.8, Year = years * 3.2e7 };
        Assert.Equal(393, EnergyBalance.Solve(ellipse, land, Context()).Mean, 0.5);
    }

    // Orbits and air of any kind. That more light never cools a body holds as asked here, starting warm: a frozen one stays
    // frozen under light that would keep a warm one warm, so it is no law between two bodies.
    [Fact]
    public void Balance_OfAnyBody_IsFinite_AndWarmsWithMoreLightFromAWarmStart()
    {
        var land = new double[EnergyBalance.Bands];
        for (var seed = 0UL; seed < 40; seed++)
        {
            var draw = Seed.From(seed).Derive("corner");
            double Pick(int k) => draw.At((ulong)k).ToUnitDouble();
            Array.Fill(land, seed % 3 == 0 ? 1 : Pick(0));
            var input = new BalanceInput(
                Light: 20 * DetMath.Pow(200, Pick(1)), Eccentricity: seed % 4 == 0 ? 0.8 * Pick(2) : 0.02, Tilt: Math.PI * Pick(3), Midsummer: 6 * Pick(4),
                Year: 86_400 * DetMath.Pow(7_000, Pick(5)) * 5, Air: seed % 5 == 0 ? 0 : 10 * Pick(6) * Pick(6), Greenhouse: seed % 5 == 0 ? 0 : 3 * Pick(7),
                Transport: seed % 5 == 0 ? 0 : 4 * Pick(8) * Pick(8), HasWater: seed % 3 != 0, Mean: null);
            var balance = EnergyBalance.Solve(input, land, Context());
            var brighter = EnergyBalance.Solve(input with { Light = 1.05 * input.Light }, land, Context());

            for (var band = 0; band < EnergyBalance.Bands; band++)
            {
                double[] all = [balance.Land[band], balance.Sea[band], balance.LandCosine[band], balance.LandSine[band], balance.SeaCosine[band], balance.SeaSine[band]];
                Assert.True(all.All(double.IsFinite) && Math.Min(all[0], all[1]) > BodyClimate.Least, $"{input}: {string.Join(' ', all)}");
            }

            Assert.True(brighter.Mean >= balance.Mean, $"{input}: {balance.Mean} K, and with more light {brighter.Mean} K.");
        }

        // Where the sun stands high at the poles they are the warm end.
        Array.Fill(land, 0.3);
        var upright = EnergyBalance.Solve(Balance(new BodyRecipe()), land, Context());
        var lying = EnergyBalance.Solve(Balance(new BodyRecipe()) with { Tilt = 85 * Math.PI / 180 }, land, Context());
        Assert.True(upright.Sea[0] < upright.Sea[EnergyBalance.Bands / 2] - 30 && lying.Sea[0] > lying.Sea[EnergyBalance.Bands / 2] + 5);
    }

    // The whole way to the ground of a finished body, its heights counted.
    [Theory]
    [InlineData("-60 °C", CheckOutcome.BrokenByPin)]
    [InlineData("55 °C", CheckOutcome.BrokenByPin)]
    [InlineData("15 °C", CheckOutcome.Held)]
    [InlineData("55 °C and dry", CheckOutcome.BrokenByPin)]
    [InlineData("three times the contrast", CheckOutcome.Held)]
    [InlineData("Temperate", CheckOutcome.Held)]
    [InlineData("Desert", CheckOutcome.BrokenByPin)]
    [InlineData("Ocean", CheckOutcome.Held)]
    [InlineData("Frozen", CheckOutcome.BrokenByPin)]
    public void Mean_AskedFor_IsMetOnTheGround_AndReported(string world, CheckOutcome expected)
    {
        var recipe = world switch
        {
            "-60 °C" => new BodyRecipe { MeanTemperature = 213.15 },
            "55 °C" => new BodyRecipe { MeanTemperature = 328.15 },
            "15 °C" => new BodyRecipe { MeanTemperature = 288.15 },
            "55 °C and dry" => new BodyRecipe { MeanTemperature = 328.15, OceanShare = 0 },
            "three times the contrast" => new BodyRecipe { MeanTemperature = 288.15, TemperatureContrast = 3 },
            "Temperate" => BodyRecipe.Temperate,
            "Desert" => BodyRecipe.Desert,
            "Ocean" => BodyRecipe.Ocean,
            _ => BodyRecipe.Frozen,
        } with { Seed = 47 };
        var map = SharedBodies.Bake(recipe, 32);
        var (climate, height) = (new BodyClimate(map, recipe), map.Layer<float>("height"));
        var (sum, area, warmest) = (0.0, 0L, 0.0);
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            var (place, above) = (map.Grid.Direction(cell), Math.Max(0, height[cell]));
            sum += climate.MeanAt(place, above) * map.Grid.Area(cell);
            area += map.Grid.Area(cell);
            for (var month = 0; month < 12; month++)
            {
                warmest = Math.Max(warmest, climate.At(place, above, month * Math.PI / 6));
            }
        }

        Assert.Equal(recipe.MeanTemperature!.Value, sum / area, 0.5);
        Assert.True(world != "Frozen" || (warmest < Freezing && recipe.Check().Warmest < Freezing), $"A frozen body thaws: {warmest} K.");
        Assert.Equal(expected, recipe.Check().Checks[(int)BodyConstraint.MeanTemperature].Outcome);
    }

    // The map is one body's at any size, with hot summers inside its continents and not at sea.
    [Fact]
    public void Map_OfAnySize_IsTheSameBody_AndSwingsInland()
    {
        var recipe = new BodyRecipe { Seed = 47 };
        var ((map, coarse), fine) = (Bake(recipe, 32), Bake(recipe, 64).Climate);
        var (height, inland, atSea) = (map.Layer<float>("height"), new List<double>(), new List<double>());
        var (mean, swing) = (new List<double>(), new List<double>());
        for (var cell = 0; cell < map.Grid.Count; cell += 3)
        {
            var place = map.Grid.Direction(cell);
            mean.Add(Math.Abs(fine.MeanAt(place, 0) - coarse.MeanAt(place, 0)));
            swing.Add(Math.Abs(fine.SwingAt(place) - coarse.SwingAt(place)));
            if (Math.Abs(place.Z) is > 0.6 and < 0.85)
            {
                (height[cell] < 0 ? atSea : inland).Add(coarse.SwingAt(place));
            }
        }

        Assert.True(inland.Average() > 1.8 * atSea.Average(), $"Land swings by {inland.Average():F1} K, sea by {atSea.Average():F1}.");
        Assert.True(mean.Average() < 0.8 && swing.Average() < 0.8, $"Two sizes differ by {mean.Average():F2} K in the mean and {swing.Average():F2} K in the seasons.");
    }

    // What a game sets reaches the ground it stands on: contrast and seasons to the factor, height by the air's lapse.
    [Fact]
    public void Map_TakesItsFactors()
    {
        // Without rain, as contrast changes rain, that the rivers, and those the ground whose mean is asked for.
        var recipe = new BodyRecipe { Seed = 47, MeanTemperature = 288, Rainfall = 0 };
        var (map, climate) = Bake(recipe, 32);
        var (tripled, still) = (Bake(recipe with { TemperatureContrast = 3, SeasonSwing = 3 }, 32).Climate, Bake(recipe with { TemperatureContrast = 0, SeasonSwing = 0 }, 32).Climate);
        var bare = Bake(recipe with { Pressure = 0 }, 16).Climate;
        var middle = still.MeanAt(new double3(1, 0, 0), 0);
        for (var cell = 0; cell < map.Grid.Count; cell += 3)
        {
            var place = map.Grid.Direction(cell);
            var (mean, swing) = (climate.MeanAt(place, 0), climate.SwingAt(place));
            Assert.Equal(3 * (mean - middle), tripled.MeanAt(place, 0) - middle, 0.01);
            Assert.Equal(3 * swing, tripled.SwingAt(place), 0.01);
            Assert.Equal(middle, still.MeanAt(place, 0), 1e-9);
            Assert.Equal(0, still.SwingAt(place), 1e-9);
        }

        Assert.Equal(6.5, climate.MeanAt(new double3(0, 1, 0), 1_000) - climate.MeanAt(new double3(0, 1, 0), 2_000), 0.01);
        Assert.Equal(0, bare.MeanAt(new double3(0, 1, 0), 1_000) - bare.MeanAt(new double3(0, 1, 0), 2_000), 0.01);

        // No factor takes a place below what empty space has: not in the mean, nor in the coldest season.
        var cold = new BodyRecipe
        {
            Seed = 0x9c87e2e0b69ab2ac, Radius = 20_000, Relief = 0, OceanShare = 0.4858611165755691, TemperatureContrast = 3, SeasonSwing = 3,
            Orbit = new BodyOrbit { Light = 6000, Tilt = 0.07162235539277642, Midsummer = 4.8469788034283, Day = 100_000_000, Year = 48_998_533.46978112 },
        };
        var coldMap = SharedBodies.Through<ClimateStage>(cold, 32);
        var (means, cosines, sines) = (coldMap.Layer<float>(ClimateStage.Temperature), coldMap.Layer<float>(ClimateStage.Cosine), coldMap.Layer<float>(ClimateStage.Sine));
        var coldest = Enumerable.Range(0, coldMap.Grid.Count).Min(cell => means[cell] - Swing(cosines[cell], sines[cell]));
        Assert.Equal(BodyClimate.Least, means.Values.ToArray().Min());
        Assert.Equal(BodyClimate.Least, coldest, 1e-3);
        Assert.True(SharedBodies.Ground(cold, 32).Layer<float>(ClimateStage.Temperature).Values.ToArray().Min() >= BodyClimate.Least);
        Assert.True(cold.Check().Coldest >= BodyClimate.Least);
    }

    // Midsummer by the sun of the Rails, which the sky shows too: the north is warmest within a quarter of a year after it, the
    // south half a year apart, in this year as in any other.
    [Fact]
    public void Season_FollowsUniverseTime()
    {
        var tried = 0;
        for (var star = 0; star < 6; star++)
        {
            // Under a star like the Sun: near a red dwarf, as most stars are, a body keeps one face to it and has no seasons.
            // Every third home turns backwards.
            var system = new StarSystemGenerator().Generate(
                new StarSystemRecipe(5, new StarId(default, star), new SystemBrief { HabitableHome = true, StarMass = Star.SolarMass, HomeAxialTilt = star % 3 == 0 ? 150 * Math.PI / 180 : null }), Context());
            foreach (var index in (int[])[system.Home, system.Moon])
            {
                var orbit = BodyOrbit.Of(system, index);
                var around = BodyOrbit.AroundStar(system, index);
                if (orbit.Tilt < 0.1)
                {
                    continue;
                }

                tried++;
                var recipe = new BodyRecipe { Seed = 1, Orbit = orbit };
                var climate = new BodyClimate(SharedBodies.Bake(recipe, 16), recipe);
                var turn = Rotation.Normalize(system.Bodies[index].Spin.Pole);
                var pole = new double3(2 * ((turn.X * turn.Z) + (turn.W * turn.Y)), 2 * ((turn.Y * turn.Z) - (turn.W * turn.X)), 1 - (2 * ((turn.X * turn.X) + (turn.Y * turn.Y))));
                UniverseTime Day(int day) => new((long)(around.PeriodMicroseconds * (7 + (day / 360.0))));
                var days = Enumerable.Range(0, 360).ToArray();
                var midsummer = days.MaxBy(day => -double3.Dot(around.PositionAt(Day(day)), pole) / double3.Distance(around.PositionAt(Day(day)), double3.Zero));
                double At(double z, int day) => climate.At(new double3(Math.Sqrt(1 - (z * z)), 0, z), 0, BodyClimate.SeasonAt(around, Day(day)));

                Assert.InRange((days.MaxBy(day => At(0.8, day)) - midsummer + 360) % 360, 0, 95);
                Assert.InRange((days.MaxBy(day => At(-0.8, day)) - midsummer + 180 + 360) % 360, 0, 95);
                Assert.Equal(At(0.8, 10), At(0.8, 370), 1e-6);
            }
        }

        Assert.True(tried >= 5, $"Only {tried} bodies with seasons.");
    }

    // Air and sea: what mass, light and Seed allow, on twins of bodies we know and on generated homes.
    [Fact]
    public void Nature_OfGeneratedBodies_IsSensible()
    {
        var homes = new List<BodyReport>();
        for (var star = 0; star < 40; star++)
        {
            var system = new StarSystemGenerator().Generate(new StarSystemRecipe(5, new StarId(default, star), new SystemBrief { HabitableHome = true }), Context());
            homes.Add(Report(system.Bodies[system.Home].Mass, system.Bodies[system.Home].Radius, BodyOrbit.Of(system, system.Home), (ulong)star));
        }

        for (var seed = 0UL; seed < 8; seed++)
        {
            var (moon, mars) = (Twin(7.35e22, 1_737_000, 1_361), Twin(6.42e23, 3_390_000, 590));
            var (venus, titan) = (Twin(4.87e24, 6_052_000, 2_601), Twin(1.345e23, 2_575_000, 15));
            Assert.Equal((BodyFamily.Bare, 0, 0), (moon.Family, moon.Pressure, moon.OceanShare));
            Assert.InRange(mars.Pressure, 0.01, 0.25);
            Assert.True(venus.Pressure > 0.2 && venus.OceanShare == 0 && venus.MeanTemperature > 300, "A twin of Venus is hot, with air and no sea.");
            Assert.True(titan.Pressure > 0.005 && titan.MeanTemperature < 120, "A twin of Titan keeps some air, as it is so cold.");

            BodyReport Twin(double mass, double radius, double light) => Report(mass, radius, new BodyOrbit { Light = light }, seed);
        }

        Assert.All(homes, home => Assert.InRange(home.Pressure, 0.1, 10));
        Assert.InRange(homes.Count(home => home.MeanTemperature > Freezing), 28, 38);
        Assert.Contains(homes, home => home.Family == BodyFamily.Frozen);
        Assert.Equal(BodyFamily.Bare, (BodyRecipe.Rocky with { Orbit = new BodyOrbit() }).Check().Family);
        Assert.Contains(homes, home => home.Family == BodyFamily.Dry);

        // What a Pin breaks is named, and so is what the Climate can't show; the body is made all the same.
        Assert.Equal(new BodyCheck(BodyConstraint.Sea, CheckOutcome.BrokenByPin, BodyPin.OceanShare), new BodyRecipe { Pressure = 0, OceanShare = 0.5 }.Check().Checks[1]);
        Assert.Equal(CheckOutcome.Unmet, new BodyRecipe { Orbit = new BodyOrbit { Day = 3e7, Year = 3e7 } }.Check().Checks[2].Outcome);
        Assert.All(new BodyRecipe().Check().Checks.ToArray(), check => Assert.Equal(CheckOutcome.Held, check.Outcome));

        static BodyReport Report(double mass, double radius, BodyOrbit orbit, ulong seed) =>
            new BodyRecipe { Seed = seed, Radius = radius, Mass = mass, Orbit = orbit }.Check();
    }

    private static (BodyMap Map, BodyClimate Climate) Bake(BodyRecipe recipe, int size)
    {
        var map = SharedBodies.Bake(recipe, size);
        return (map, new BodyClimate(map, recipe));
    }

    private static BalanceInput Balance(in BodyRecipe recipe) => ClimateParameters.Of(recipe, BodyNature.Of(recipe)).Balance;

    private static GenContext Context() => new(new GenScratch(1 << 16));

    private static double Swing(double cosine, double sine) => Math.Sqrt((cosine * cosine) + (sine * sine));

    private static double Latitude(int band) => DetMath.Asin(EnergyBalance.Middle(band)) * 180 / Math.PI;

    private static int Band(double latitude) => (int)((DetMath.Sin(latitude * Math.PI / 180) + 1) * EnergyBalance.Bands / 2);
}
