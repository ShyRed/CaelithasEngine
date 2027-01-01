using Brutal.Numerics;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Tests.Bodies;
using CaelithasEngine.Procedural.Weather;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using CaelithasEngine.Universe.Rails;

namespace CaelithasEngine.Procedural.Tests.Climate;

/// <summary>The air that the sun moves: thermals where a glider pilot looks for them, a breeze that takes a boat out at dawn, winds up and down a slope, and a
/// body with one face to its star, which has the first alone.</summary>
public sealed class SunWindsTests
{
    private const double Degree = Math.PI / 180;
    private const long Hour = 3_600_000_000;
    private const long Day = 24 * Hour;
    private const long Year = 8_766 * Hour;

    private static readonly BodyRecipe Earthlike = BodyRecipe.Temperate with { Seed = 47 };
    private static readonly BodyMap Map = SharedBodies.Bake(Earthlike, 32);
    private static readonly BodyWeather Earths = Of(Day, new WeatherRecipe());

    // Clear sky and a light wind to the east and north everywhere, so that only sun and ground count.
    private static readonly WeatherOverride Fair = new() { Radius = double.PositiveInfinity, Precipitation = 0, Wind = new double3(1, 2, 2) };

    // Over the dry land that a glider flies, 30 km square. The same Seed has the same thermals over any ground, so what differs is the ground's doing.
    [Fact]
    public void Thermals_RiseWhereAPilotLooksForThem()
    {
        var (place, longitude) = DryLand();
        var (east, north) = Level(place);
        var noon = At(longitude, 13);
        var dark = Rises(new Even(new WindGround { Heats = 1 }), noon);

        Assert.InRange(dark.Most, 2, 9);
        Assert.InRange(dark.Mean, -0.02, 0.02);

        // Air sinks a fifteenth as fast as it rises, and three times that where some overlap: no wall round a thermal.
        Assert.InRange(dark.Least, -0.2 * dark.Most, -0.02 * dark.Most);
        Assert.InRange(Rises(new Even(new WindGround { Heats = 0.5, Roughness = 1 }), noon).Strength, 0.05 * dark.Strength, 0.6 * dark.Strength);
        Assert.Equal(0, Rises(new Even(new WindGround { Heats = 0 }), noon).Strength);
        Assert.Equal(0, Rises(new Even(new WindGround { Heats = 1 }), At(longitude, 1)).Strength);
        Assert.InRange(Rises(new Even(new WindGround { Heats = 1 }), At(longitude, 8)).Strength, 0, 0.6 * dark.Strength);

        // In the afternoon a slope that looks west has the sun, one that looks east has little.
        var (sunny, shady) = (Rises(new Even(new WindGround { Slope = east * 0.5 }), At(longitude, 16.5)), Rises(new Even(new WindGround { Slope = east * -0.5 }), At(longitude, 16.5)));
        Assert.True(sunny.Strength > 2 * shady.Strength, $"A sunny slope has {sunny.Strength:F2}, a shady one {shady.Strength:F2}.");

        // Woods in rows across the wind: a field in their lee gives more than one in the open.
        var (lee, open) = (Rises(new Even(new WindGround { Heats = 0.8, Roughness = 0.01 }, new WindGround { Heats = 0.8, Roughness = 1 }), noon), Rises(new Even(new WindGround { Heats = 0.8, Roughness = 0.01 }), noon));
        Assert.True(lee.Strength > 1.15 * open.Strength, $"The lee has {lee.Strength:F2}, the open field {open.Strength:F2}.");

        // Below 30 m there are none, so that who reads the map of the gusts, such as grass, has the very air of who asks for a spot.
        var fair = Earths.With(Fair).Over(new Even(new WindGround { Heats = 1 }));
        for (var k = 0; k < 400; k++)
        {
            var spot = Beside(place, east * (k * 50));
            var (air, gusts) = (fair.Air(spot, k % 30, noon), fair.GustsAt(spot, k % 30, noon));
            Assert.Equal(default, air.Thermal);
            Assert.Equal(air.Wind, gusts.Mean + gusts.At(spot, spot * (Earthlike.Radius + (k % 30))));
        }

        // Rain takes them, whatever lies below.
        var wet = Earths.With(Fair with { Precipitation = 3 / 3.6e6 }).Over(new Even(new WindGround { Heats = 1 }));
        Assert.Equal(default, wet.Air(place, 500, noon).Thermal);

        (double Mean, double Most, double Least, double Strength) Rises(IWindGround ground, WindTime time)
        {
            var weather = Earths.With(Fair).Over(ground);
            var (sum, squares, most, least) = (0.0, 0.0, 0.0, 0.0);
            const int Across = 120;
            for (var k = 0; k < Across * Across; k++)
            {
                var spot = Beside(place, (east * ((k % Across * 250.0) - 15_000)) + (north * ((k / Across * 250.0) - 15_000)));
                var rise = double3.Dot(weather.Air(spot, 500, time).Thermal, spot);
                (sum, squares, most, least) = (sum + rise, squares + (rise * rise), Math.Max(most, rise), Math.Min(least, rise));
            }

            return (sum / (Across * Across), most, least, Math.Sqrt(squares / (Across * Across)));
        }
    }

    // Whoever drifts with the air a few hundred metres up stays in his thermal, also where a day passes 20 times as fast, and after twenty minutes all are others.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Thermals_DriftWithTheWind_AndLastSomeTenMinutes(double rate)
    {
        var (place, longitude) = DryLand();
        var weather = Earths.With(Fair).Over(new Even(new WindGround { Heats = 1 }));
        var noon = At(longitude, 13).Time;
        var wind = Fair.Wind!.Value;
        wind = (wind - (place * double3.Dot(wind, place))) * 1.56;
        var (east, north) = Level(place);

        // Within a minute a tenth of them begin or end. Who stays where he is has lost his after two.
        var (minute, stays, five, over) = (Alike(60, 1), Alike(120, 0), Alike(300, 1), Alike(1_200, 1));
        Assert.True(minute > 0.85 && stays < 0.4 && five is > 0.3 and < 0.8 && Math.Abs(over) < 0.2, $"{minute:F2} after a minute, {stays:F2} for who stays two, {five:F2} after five, {over:F2} after twenty.");

        // The correlation of what rises now with what rises so many seconds of the Ticks later, seen by who goes along or stays.
        double Alike(double seconds, double along)
        {
            var (both, first, second) = (0.0, 0.0, 0.0);
            for (var k = 0; k < 10_000; k++)
            {
                var spot = (east * ((k % 100 * 200.0) - 10_000)) + (north * ((k / 100 * 200.0) - 10_000));
                var now = Rise(spot, 0);
                var then = Rise(spot + (wind * (along * seconds)), seconds);
                (both, first, second) = (both + (now * then), first + (now * now), second + (then * then));
            }

            // With days so fast it may be evening by then, with none at all.
            return second > 0 ? both / Math.Sqrt(first * second) : 0;
        }

        double Rise(double3 metres, double seconds)
        {
            var spot = Beside(place, metres);
            return double3.Dot(weather.Air(spot, 500, new WindTime(noon + (long)(seconds * rate * 1e6), new UniverseTime((long)((5_000 + seconds) * 1e6)), rate)).Thermal, spot);
        }
    }

    // A boat that leaves at dawn has the land behind it; in the afternoon the sea blows home. Over the day it comes to nothing, and inland there is none.
    [Fact]
    public void Breeze_TakesABoatOutAtDawn_AndHomeInTheAfternoon()
    {
        var clear = new WeatherOverride { Radius = double.PositiveInfinity, Precipitation = 0 };
        var (weather, calm) = (Earths.With(clear), Of(Day, new WeatherRecipe { Breezes = 0 }).With(clear));
        var height = new BodyField(Map, HeightStage.Layer);
        var (coasts, without) = (0, 0);
        for (var k = 0; k < 1_500; k++)
        {
            var (latitude, longitude) = ((k * 0.618 % 1 * 60) - 30, k * 137.5 % 360);
            var place = Direction(latitude, longitude);
            var home = Breeze(15);
            if (Length(home) < 2)
            {
                without += Length(home) == 0 ? 1 : 0;
                continue;
            }

            // Along it land rises from the sea, some 300 km to each side on so coarse a map.
            coasts++;
            var inland = home * (300_000 / Length(home));
            Assert.True(height.Sample(Beside(place, inland)) > height.Sample(Beside(place, inland * -1)));
            Assert.InRange(double3.Dot(Breeze(5), home) / Length(home) / Length(home), -0.95, -0.35);
            var sum = default(double3);
            for (var hour = 0; hour < 24; hour++)
            {
                sum += Breeze(hour);
            }

            Assert.InRange(Length(sum) / 24, 0, 0.01 * Length(home));

            double3 Breeze(double hour)
            {
                var time = At(longitude, hour);
                return calm.MeanWind(place, 10, time) is var still ? weather.MeanWind(place, 10, time) - still : default;
            }
        }

        Assert.True(coasts > 60 && without > 300, $"{coasts} places by a coast, {without} without any breeze.");
    }

    [Fact]
    public void Slope_HasWindUpByDay_AndDownByNight()
    {
        var (place, longitude) = DryLand();
        var (east, _) = Level(place);
        var ground = new WindGround { Slope = east * 0.4 };
        var (weather, still) = (Earths, Of(Day, new WeatherRecipe { SlopeWinds = 0 }));
        var (up, down) = (Along(15), Along(3));

        Assert.InRange(double3.Dot(up, east), 1, 4);
        Assert.InRange(double3.Dot(down, east), -3, -0.5);
        Assert.Equal(0.4 * double3.Dot(up, east), double3.Dot(up, place), 1e-9);
        Assert.Equal(0, Length(weather.MeanWind(place, 1_500, At(longitude, 15)) - still.MeanWind(place, 1_500, At(longitude, 15))), 1e-3);

        double3 Along(double hour) =>
            weather.Air(place, 20, At(longitude, hour), ground).Mean - still.Air(place, 20, At(longitude, hour), ground).Mean;
    }

    // Noon never ends on one side of it: its thermals never do either, and nothing breathes in and out.
    [Fact]
    public void Body_WithOneFaceToItsStar_HasThermalsForEver_AndNoBreeze()
    {
        const double Noon = 320;
        var bound = Of(Year, new WeatherRecipe(), Noon);
        var still = Of(Year, new WeatherRecipe { Breezes = 0, SlopeWinds = 0 }, Noon);
        var ground = new Even(new WindGround { Heats = 1 });
        var fair = bound.With(Fair).Over(ground);
        var (lit, dark) = (0, 0);
        for (var k = 0; k < 4_000; k++)
        {
            // The star stands over land, at 320 degrees of longitude, all the year.
            var (longitude, time) = (k * 137.5 % 360, WindTime.AtRealPace(new UniverseTime(k * 7L * Hour)));
            var place = Direction((k * 0.618 % 1 * 40) - 20, longitude);
            Assert.Equal(still.MeanWind(place, 10, time), bound.MeanWind(place, 10, time));
            var away = Math.Abs(Math.IEEERemainder(longitude - Noon, 360));
            var hasOne = fair.Air(place, 400, time).Thermal != default;
            (lit, dark) = away < 50 ? (lit + (hasOne ? 1 : 0), dark) : away > 95 ? (lit, dark + (hasOne ? 1 : 0)) : (lit, dark);
        }

        Assert.True(lit > 30, $"{lit} thermals by day.");
        Assert.Equal(0, dark);
    }

    // The star stands opposite to where the body is on its way, and the prime meridian turns below it.
    private static BodyWeather Of(long day, WeatherRecipe recipe, double noonAt = 180)
    {
        var orbit = Orbit.Pinned(1, Year, default);
        var body = Earthlike with { Orbit = new BodyOrbit { Day = day / 1e6, Year = Year / 1e6, Tilt = 0 } };
        return new BodyWeather(Map, body, recipe with { AroundStar = orbit, Spin = Spin.FromOrbit(orbit, 0, day, (180 - noonAt) * Degree) });
    }

    // When it is so many hours o'clock at a longitude, on some day.
    private static WindTime At(double longitude, double hour)
    {
        var turns = ((hour - 12) / 24) - (longitude / 360) + 0.5;
        return WindTime.AtRealPace(new UniverseTime((long)((turns + 40) / ((1.0 / Day) - (1.0 / Year)))));
    }

    private static (double3 Place, double Longitude) DryLand()
    {
        var (climate, height) = (new BodyClimate(Map, Earthlike), new BodyField(Map, HeightStage.Layer));
        var longitudes = Enumerable.Range(0, 360).Where(k => height.Sample(Direction(15, k)) > 100);
        var driest = longitudes.MinBy(k => climate.RainAt(Direction(15, k)));
        return (Direction(15, driest), driest);
    }

    private static (double3 East, double3 North) Level(double3 place)
    {
        var east = new double3(-place.Y, place.X, 0) * (1 / Math.Sqrt((place.X * place.X) + (place.Y * place.Y)));
        return (east, double3.Cross(place, east));
    }

    private static double3 Beside(double3 place, double3 metres)
    {
        var at = place + (metres * (1 / Earthlike.Radius));
        return at * (1 / Length(at));
    }

    private static double Length(double3 v) => Math.Sqrt(double3.Dot(v, v));

    private static double3 Direction(double latitude, double longitude) => new(
        DetMath.Cos(latitude * Degree) * DetMath.Cos(longitude * Degree), DetMath.Cos(latitude * Degree) * DetMath.Sin(longitude * Degree), DetMath.Sin(latitude * Degree));

    // One ground, or two in strips of 300 m from south to north.
    private sealed class Even(WindGround ground, WindGround? other = null) : IWindGround
    {
        public WindGround GroundAt(double3 direction) => other is { } wood && (long)Math.Floor(direction.Z * Earthlike.Radius / 300) % 2 != 0 ? wood : ground;
    }
}
