using Brutal.Numerics;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Tests.Bodies;
using CaelithasEngine.Procedural.Weather;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Procedural.Tests.Climate;

/// <summary>The wind near the ground: one air for every reader, gusts as strong as the ground makes them, that travel with the wind however it turns,
/// and ground that slows, lifts and shelters.</summary>
public sealed class WindTests
{
    private const double Degree = Math.PI / 180;
    private const long Second = 1_000_000;

    private static readonly BodyRecipe Earthlike = BodyRecipe.Temperate with { Seed = 47 };
    private static readonly BodyWeather Earths = new(SharedBodies.Bake(Earthlike, 32), Earthlike);

    // The hash is a Golden Test of Gameplay Output, as WeatherTests' is of the weather. Without the ground's drag, and without what the sun moves, the bits are
    // those from before there was any.
    [Theory]
    [InlineData(1, 1, "7ff13b7686f8f1c346fcc6e8ae638eaa")]
    [InlineData(0, 1, "b34cf0817d398925d45e8bacb55c8628")]
    [InlineData(0, 0, "369e1bed2f21fd53d0553852b69aa510")]
    public void Air_AtASpotAndTime_IsOneForEveryReader(double drag, double sun, string golden)
    {
        var weather = new BodyWeather(SharedBodies.Bake(Earthlike, 32), Earthlike, new WeatherRecipe { GroundDrag = drag, Breezes = sun, SlopeWinds = sun, Thermals = sun });
        var random = new Random(4);
        var spots = Enumerable.Range(0, 800).Select(k => (Place: Direction(DetMath.Asin((2 * random.NextDouble()) - 1) / Degree, 360 * random.NextDouble()), Altitude: (double)(k % 40 * (k % 40)), Time: WindTime.AtRealPace(new((k - 400) * 987_654_321_987L)))).ToArray();
        var steady = new SteadyWind(new Plain()) { Mean = new double3(4, -7, 3), Seed = 9 };
        var alone = new (AirSample Air, double3 Steady)[spots.Length];
        var allocated = ParallelAllocations.EachTime(() =>
        {
            for (var k = 0; k < spots.Length; k++)
            {
                alone[k] = (weather.Air(spots[k].Place, spots[k].Altitude, spots[k].Time), steady.Wind(spots[k].Place, spots[k].Altitude, spots[k].Time));
            }
        });

        var atmosphere = new WeatherAtmosphere(new Plain(), weather);
        var together = new (double3 Air, double3 Steady)[spots.Length];
        Parallel.For(0, spots.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, k =>
        {
            var spot = spots[^(k + 1)];
            together[^(k + 1)] = (atmosphere.Wind(spot.Place, spot.Altitude, spot.Time), steady.Wind(spot.Place, spot.Altitude, spot.Time));
        });

        Assert.Equal(alone.Select(one => (one.Air.Wind, one.Steady)), together);
        Assert.Equal(alone.Select(one => one.Air.Mean), spots.Select(spot => atmosphere.MeanWind(spot.Place, spot.Altitude, spot.Time)));
        Assert.Equal(0, allocated);
        using var hash = new GoldenHash();
        foreach (var (air, constant) in alone)
        {
            hash.Add(air.Mean.X).Add(air.Mean.Y).Add(air.Mean.Z).Add(air.Gust.X).Add(air.Gust.Y).Add(air.Gust.Z).Add(constant.X).Add(constant.Y).Add(constant.Z);
            _ = sun > 0 ? hash.Add(double3.Dot(air.Thermal, air.Thermal)) : hash;
        }

        Assert.Equal(golden, hash.ToString());
    }

    // Published: along the wind a share of 1 / ln(z / z0) of it, across three quarters and upwards half of that.
    [Theory]
    [InlineData(0.0002, 10, 0.09)]
    [InlineData(0.03, 10, 0.17)]
    [InlineData(0.03, 100, 0.12)]
    [InlineData(1, 10, 0.43)]
    public void Gusts_AreAsStrongAsTheGroundMakesThem(double roughness, double altitude, double published)
    {
        var air = new SteadyWind(new Plain()) { Mean = new double3(0, 8, 0), Ground = new WindGround { Roughness = roughness }, Seed = 5 };
        var random = new Random(1);
        var (mean, sum, squares) = (0.0, default(double3), default(double3));
        var byShare = new double[6];
        const int Moments = 20_000;
        for (var k = 0; k < Moments; k++)
        {
            // Along the meridian where that wind blows due east.
            var place = Direction((160 * random.NextDouble()) - 80, 0);
            
            // A minute at a time, from which one pattern fades and the next grows: gusts are as strong at any part of it.
            var time = WindTime.AtRealPace(new(((long)(random.NextDouble() * 5e7) * 60 * Second) + (long)(((k % 6) + random.NextDouble()) * 10 * Second)));
            var now = air.Air(place, altitude, time, air.Ground);
            var up = double3.Dot(now.Gust, place);
            byShare[k % 6] += double3.Dot(now.Gust, now.Gust);
            var parts = new double3(now.Gust.Y, Length(now.Gust - (place * up) - new double3(0, now.Gust.Y, 0)), up);
            (mean, sum, squares) = (mean + (now.Mean.Y / Moments), sum + (new double3(now.Gust.Y, 0, up) * (1.0 / Moments)), squares + (new double3(parts.X * parts.X, parts.Y * parts.Y, parts.Z * parts.Z) * (1.0 / Moments)));
        }

        var (along, across, upward) = (Math.Sqrt(squares.X), Math.Sqrt(squares.Y), Math.Sqrt(squares.Z));
        Assert.InRange(along / mean, 0.75 * published, 1.25 * published);
        Assert.InRange(across / along, 0.7, 0.8);
        Assert.InRange(upward / along, 0.2, 0.55);
        Assert.All(byShare, share => Assert.InRange(share / byShare.Average(), 0.9, 1.1));
        Assert.InRange(Math.Abs(sum.X) + Math.Abs(sum.Z), 0, 0.05 * along);
    }

    // A game turns the wind right round within two minutes. Who goes along with it at the eddies' speed feels nearly the same gust all the way, then as
    // before and as on day 9000; who stands still doesn't. Nor does it matter how fast the day goes by, as in the sample, whose days are 20 times as fast.
    [Fact]
    public void Gusts_WhileTheWindTurns_StillTravelWithIt()
    {
        var (first, second) = (new double3(5, 15, 3), new double3(-18, 6, 0));
        foreach (var (start, rate) in ((long, int)[])[(0, 1), (9_000 * 86_400 * Second, 1), (0, 20)])
        {
            var before = new WeatherOverride { Radius = double.PositiveInfinity, Start = new(start - (900 * Second)), RampIn = 0, Wind = first, Gusts = 0.25 };
            var turning = Earths.With(before, new WeatherOverride { Radius = double.PositiveInfinity, Start = new(start), RampIn = 120 * rate, Wind = second });
            var random = new Random(7);
            var (stands, goes, all) = (0.0, 0.0, 0.0);
            for (var k = 0; k < 4_000; k++)
            {
                var passed = (long)(random.NextDouble() * 120 * Second);
                var (place, time) = (Direction(10 + random.NextDouble(), 30 + random.NextDouble()), At(passed));
                var here = turning.Air(place, 10, time, new WindGround());
                var gust = here.Gust * (1 / Length(here.Mean));

                // The eddies go 1.43 times as fast as the wind at 10 m.
                var there = place + (here.Mean * (1.43 * 1.5 / Earthlike.Radius));
                stands += Squared(Later(place) - gust);
                goes += Squared(Later(there * (1 / Length(there))) - gust);
                all += Squared(gust);

                double3 Later(double3 at)
                {
                    var air = turning.Air(at, 10, At(passed + (1_500 * 1_000)), new WindGround());
                    return air.Gust * (1 / Length(air.Mean));
                }
            }

            WindTime At(long passed) => rate == 1 ? WindTime.AtRealPace(new(start + passed)) : new WindTime(new(start + (passed * rate)), new(passed + 77_000), rate);

            Assert.True(goes < 0.4 * stands && stands < 1.2 * all, $"In a second and a half {stands / all:P0} of a gust changes for who stands, {goes / all:P0} for who goes along.");
        }

        // Where a day goes by in minutes the wind turns within seconds, and no gust is left.
        var noon = new UniverseTime(50_000 * Second);
        Assert.Equal(default, Earths.Air(Direction(50, 10), 10, new WindTime(noon, noon, 60)).Gust);
        Assert.Equal(Earths.MeanWind(Direction(50, 10), 10, WindTime.AtRealPace(noon)), Earths.Air(Direction(50, 10), 10, new WindTime(noon, noon, 300)).Wind);
    }

    // The sample's days, 20 times as fast, over a body without a Body Map, while the sharpest front of half a year goes by. Whoever stands still never feels a gust change
    // from one Frame to the next by more than in a steady wind that is as gusty and carries its eddies as fast.
    [Fact]
    public void Gusts_FrameByFrameThroughAFront_ChangeNoFasterThanInASteadyWind()
    {
        var weather = BodyWeather.WithoutMap(Earthlike, new WeatherRecipe { Size = 0.25, Breezes = 0, SlopeWinds = 0 }, cells: 16);
        var place = Enumerable.Range(0, 360).Select(k => Direction(45, k)).First(at => weather.GroundAt(at).Roughness > 0.01);
        var front = Enumerable.Range(0, 180 * 72).Select(k => new UniverseTime(k * 1200 * Second)).MaxBy(TurnsAt);
        Assert.True(TurnsAt(front) > 30, $"The front turns the wind by {TurnsAt(front):F0} degrees in a minute.");

        const int Frames = 90 * 60;
        var moments = Enumerable.Range(0, Frames).Select(frame => new WindTime(front + (frame * Second / 3), new(frame * Second / 60), 20)).ToArray();
        var (carries, spread) = (0.0, 0.0);
        foreach (var moment in moments)
        {
            var gusts = weather.GustsAt(place, 5, moment);
            (carries, spread) = (Math.Max(carries, Math.Max(Length(gusts.Old.Carries), Length(gusts.New.Carries))), Math.Max(spread, Length(gusts.Spread)));
        }

        var east = new double3(-place.Y, place.X, 0) * (1 / Math.Sqrt((place.X * place.X) + (place.Y * place.Y)));
        var plain = new SteadyWind(new Plain()) { Mean = east, Seed = 3 }.GustsAt(place, 5, moments[0]);
        var speed = carries / Length(plain.New.Carries);
        var steady = new SteadyWind(new Plain()) { Mean = east * speed, Seed = 3, Gustiness = spread / (speed * Length(plain.Spread)) };
        var (turning, still) = (MostChange(weather), MostChange(steady));
        Assert.True(turning < 1.2 * still, $"From Frame to Frame a gust changes by {turning:F3} m/s in the front, by {still:F3} m/s in a steady wind.");

        double TurnsAt(UniverseTime time)
        {
            var (a, b) = (weather.At(place, 0, time).Wind, weather.At(place, 0, time + (1200 * Second)).Wind);
            return Math.Min(Length(a), Length(b)) < 4 ? 0 : Math.Acos(Math.Clamp(double3.Dot(a, b) / (Length(a) * Length(b)), -1, 1)) / Degree;
        }

        double MostChange(IGustSource air)
        {
            var spots = Enumerable.Range(0, 9).Select(k => place + (Direction(40 * k, 70 * k) * (k * 15 / Earthlike.Radius))).Select(at => at * (1 / Length(at))).ToArray();
            var (last, most) = (new double3[spots.Length], 0.0);
            for (var frame = 0; frame < Frames; frame++)
            {
                var gusts = air.GustsAt(place, 5, moments[frame]);
                for (var k = 0; k < spots.Length; k++)
                {
                    var gust = gusts.At(spots[k], spots[k] * (Earthlike.Radius + 5));
                    most = frame == 0 ? 0 : Math.Max(most, Length(gust - last[k]));
                    last[k] = gust;
                }
            }

            return most;
        }
    }

    [Fact]
    public void Ground_SlowsLiftsAndShelters_AndCostsNothingWhereThereIsNone()
    {
        var (place, east) = (new double3(1, 0, 0), new double3(0, 8, 0));
        var air = new SteadyWind(new Plain()) { Mean = east, Gustiness = 0 };
        double3 At(double altitude, WindGround ground) => air.Air(place, altitude, default, ground).Mean;

        // Faster with every metre as far up as the ground is felt, none at the bottom, the same for all ground from 200 m on.
        var (sea, meadow, forest) = (new WindGround { Roughness = 0.0002 }, new WindGround(), new WindGround { Roughness = 1 });
        foreach (var ground in (WindGround[])[sea, meadow, forest, meadow with { Above = 700 }, meadow with { Above = -700 }])
        {
            Assert.Equal(default, At(0, ground));
            Assert.All(Enumerable.Range(1, 55), k => Assert.True(At(k * k / 4.0, ground).Y > At((k - 1) * (k - 1) / 4.0, ground).Y));
        }

        Assert.InRange(At(10, sea).Y / At(10, meadow).Y, 1.1, 1.3);
        Assert.InRange(At(10, forest).Y / At(10, meadow).Y, 0.6, 0.75);
        Assert.Equal(At(300, sea).Y, At(300, forest).Y, 1e-9);

        // Against a slope it slows and climbs, along it neither; down the other side it sinks.
        var climb = At(30, meadow with { Slope = new double3(0, 0.3, 0) });
        Assert.InRange(climb.Y / At(30, meadow).Y, 0.45, 0.6);
        Assert.InRange(climb.X, 1, 3);
        Assert.Equal(At(30, meadow), At(30, meadow with { Slope = new double3(0, 0, 0.3) }));
        Assert.InRange(At(30, meadow with { Slope = new double3(0, -0.3, 0) }).X, -3, -1);
        Assert.InRange(At(10, meadow with { Above = 1_000 }).Y / 8, 1.4, 1.8);
        Assert.InRange(At(10, meadow with { Above = -800 }).Y / 8, 0.4, 0.6);
        Assert.InRange(Length(At(10, meadow with { Above = 0.001 }) - At(10, meadow)) + Length(At(2, meadow with { Above = 0.001 }) - At(2, meadow)), 0, 1e-3);

        // No kind of ground of the engine's own is forgotten.
        Assert.All(SurfaceClasses.Default.Concat(SurfaceClasses.Lifeless), row => Assert.True(WeatherRecipe.DefaultRoughness.ContainsKey(row.Name) && WeatherRecipe.DefaultHeating.ContainsKey(row.Name), row.Name));

        // A body all of one level has the same open ground everywhere, and air over it is the weather's own.
        var flat = BodyRecipe.Ocean with { Seed = 2 };
        var ocean = new BodyWeather(SharedBodies.Bake(flat, 16), flat);
        Assert.All((double3[])[place, Direction(40, 70), Direction(-80, 10)], at => Assert.Equal((default(double3), 0.0), (ocean.GroundAt(at).Slope, ocean.GroundAt(at).Above)));
    }

    // Measured: 3.3 m/s at Earth's land stations, which among crops and trees is 3.9 to 4.3 over open grass, and 6.6 at buoys.
    [Fact]
    public void Drag_SlowsTheAirOverLand_WithoutAStepAtACoastOrUpwards()
    {
        var height = new BodyField(SharedBodies.Bake(Earthlike, 32), "height");
        var random = new Random(8);
        var (land, sea, lands, seas) = (0.0, 0.0, 0, 0);
        for (var k = 0; k < 40_000; k++)
        {
            var place = Direction(DetMath.Asin((2 * random.NextDouble()) - 1) / Degree, 360 * random.NextDouble());
            var time = WindTime.AtRealPace(new((long)(random.NextDouble() * 365 * 86_400 * Second)));
            var isLand = height.Sample(place) > 0;
            var wind = Length(Earths.Air(place, 10, time, new WindGround { Roughness = isLand ? 0.03 : 0.0002 }).Mean);
            (land, lands, sea, seas) = isLand ? (land + wind, lands + 1, sea, seas) : (land, lands, sea + wind, seas + 1);
        }

        Assert.InRange(land / lands, 4, 4.5);
        Assert.InRange(sea / seas, 6.4, 7.2);

        // A glider climbs out of it: more of the wind is left with every metre, and all of it from where no ground is felt.
        var still = new WeatherRecipe { Breezes = 0, SlopeWinds = 0 };
        var (braked, free) = (new BodyWeather(SharedBodies.Bake(Earthlike, 32), Earthlike, still), new BodyWeather(SharedBodies.Bake(Earthlike, 32), Earthlike, still with { GroundDrag = 0 }));
        var noon = WindTime.AtRealPace(new(50_000 * Second));
        double Left(double3 place, double altitude) => Length(braked.MeanWind(place, altitude, noon)) / Length(free.MeanWind(place, altitude, noon));
        var inland = Enumerable.Range(0, 200).Select(k => Direction(50, 1.8 * k)).MinBy(place => Left(place, 10));
        Assert.InRange(Left(inland, 10), 0.6, 0.8);
        Assert.All(Enumerable.Range(1, 120), k => Assert.InRange(Left(inland, 10 + (10 * k)) - Left(inland, 10 * k), -1e-9, 0.01));
        Assert.Equal(1, Left(inland, 1_000), 1e-9);

        // And whoever walks round the body on the parallel of 50 degrees, over every coast there, meets no step in 5 km.
        Assert.All(Enumerable.Range(0, 5_000), k => Assert.InRange(Math.Abs(Left(Direction(50, k * 0.072), 10) - Left(Direction(50, (k + 1) * 0.072), 10)), 0, 0.02));
    }

    private static double Length(double3 v) => Math.Sqrt(double3.Dot(v, v));

    private static double Squared(double3 v) => double3.Dot(v, v);

    private static double3 Direction(double latitude, double longitude) => new(
        DetMath.Cos(latitude * Degree) * DetMath.Cos(longitude * Degree), DetMath.Cos(latitude * Degree) * DetMath.Sin(longitude * Degree), DetMath.Sin(latitude * Degree));

    private sealed class Plain : IAtmosphere
    {
        public AtmosphereDesc Desc => AtmosphereDesc.Earth;

        public double Density(double altitude) => Desc.Density(altitude);
    }
}
