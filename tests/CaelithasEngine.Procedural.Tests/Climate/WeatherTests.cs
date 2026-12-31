using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Tests.Bodies;
using CaelithasEngine.Procedural.Weather;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Procedural.Tests.Climate;

/// <summary>
/// A body's weather: the same bits for a place and time whoever asks and when, no dearer on day 9000, true to its Climate over the years,
/// without a jump anywhere, and a game's to change, override or leave out.
/// </summary>
public sealed class WeatherTests
{
    private const double Degree = Math.PI / 180;
    private const long Hour = 3_600_000_000;
    private const double Millimetres = 3.6e6;

    private static readonly BodyRecipe Earthlike = BodyRecipe.Temperate with { Seed = 47 };
    private static readonly BodyMap Map = SharedBodies.Bake(Earthlike, 32);
    private static readonly BodyWeather Earths = new(Map, Earthlike);

    // The hash is a Golden Test of Gameplay Output: other weather for the same body raises BodyWeather.Version.
    [Fact]
    public void Weather_OfAPlaceAndTime_HasTheSameBitsInAnyOrderOnAnyThread()
    {
        var places = Places(2_000, 5);
        var alone = new WeatherSample[places.Length];
        var allocated = 0L;
        for (var round = 0; round < 3; round++)
        {
            allocated = GC.GetAllocatedBytesForCurrentThread();
            for (var k = 0; k < places.Length; k++)
            {
                alone[k] = Earths.At(places[k], 100, TimeOf(k));
            }

            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        }

        var (other, together) = (new BodyWeather(Map, Earthlike), new WeatherSample[places.Length]);
        Parallel.For(0, places.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, k => together[places.Length - 1 - k] = other.At(places[^(k + 1)], 100, TimeOf(places.Length - 1 - k)));

        Assert.Equal(alone, together);
        Assert.Equal(0, allocated);
        using var hash = new GoldenHash();
        foreach (var sample in alone)
        {
            hash.Add(sample.Wind.X).Add(sample.Wind.Y).Add(sample.Wind.Z).Add(sample.Gusts).Add(sample.Temperature).Add(sample.Precipitation).Add(sample.SnowShare);
        }

        Assert.Equal("1ba2cb99adf8815ab74bfded31c20850", hash.ToString());

        // From 100 years before the epoch to 100 years after it.
        static UniverseTime TimeOf(int k) => new((k - 1_000) * 877L * Hour + (k * 1_234_567L));
    }

    [Fact]
    public void Weather_OnDay9000_AsksAsManySystemsAsOnDay1()
    {
        var counted = new Counted();
        var weather = new BodyWeather(Map, Earthlike, new WeatherRecipe { Kinds = [counted] });
        var places = Places(3_000, 9);
        var (first, late) = (AskedOn(1), AskedOn(9_000));

        Assert.InRange(late, 0.9 * first, 1.1 * first);
        Assert.InRange(first, 0.2, 8);

        double AskedOn(long day)
        {
            var before = counted.Asked;
            foreach (var place in places)
            {
                _ = weather.At(place, 0, new UniverseTime(day * 24 * Hour));
            }

            return (counted.Asked - before) / (double)places.Length;
        }
    }

    // Four places round each of eleven parallels, at moments of a century: as many as a place needs to come within a few percent. Single years
    // differ more, as on Earth.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Weather_OverTheYears_IsTheClimates(bool isTheGamesOwn)
    {
        // Squalls of the game's own: heavy rain in one corner, a wind that always blows east, heat. None of it may show in the mean.
        var weather = isTheGamesOwn ? new BodyWeather(Map, Earthlike, new WeatherRecipe { Kinds = [new Squalls()] }) : Earths;
        const int Moments = 1_500;
        var random = new Random(2);
        var (rain, wind, warm) = (new List<double>(), 0.0, 0.0);
        for (var parallel = 0; parallel < 11; parallel++)
        {
            for (var k = 0; k < 4; k++)
            {
                var place = Direction(-75 + (15 * parallel), (90 * k) + (8 * parallel));
                var (fell, should, push, heat, count) = (0.0, 0.0, default(double3), 0.0, 0);
                for (var moment = 0; moment < Moments; moment++)
                {
                    var time = new UniverseTime((long)(random.NextDouble() * 100 * 8_766 * Hour));
                    var (now, mean) = (weather.At(place, 0, time), weather.MeanAt(place, 0, time));
                    (fell, should, push, heat, count) = (fell + now.Precipitation, should + mean.Precipitation, push + (now.Wind - mean.Wind), heat + now.Temperature - mean.Temperature, count + 1);
                }

                rain.Add(fell / should);
                wind = Math.Max(wind, Math.Sqrt(double3.Dot(push, push)) / count);
                warm = Math.Max(warm, Math.Abs(heat / count));
            }
        }

        Assert.InRange(rain.Average(), 0.96, 1.04);
        Assert.All(rain, share => Assert.InRange(share, 0.6, 1.6));
        Assert.True(wind < 1 && warm < 0.5, $"The wind's mean is off by up to {wind:F2} m/s and the temperature's by {warm:F2} K.");
    }

    // Walks along great circles over a pole, along the cube's edges and across every border of the rings that systems stand in, then on the spot
    // through time, with a storm of the game's on the way.
    [Fact]
    public void Weather_AlongAnyWalk_NeverJumps()
    {
        var pole = new double3(0, 0, 1);
        var weather = Earths.With(new WeatherOverride { Direction = pole, Radius = 900_000, Wind = new double3(20, 0, 0), Precipitation = 10 / Millimetres, Temperature = 250 });
        var random = Places(80, 3);
        var (most, where, blown) = (new double3(0, 0, 0), new string[3], (Most: 0.0, Last: default(double3)));
        for (var walk = 0; walk < 40; walk++)
        {
            // Every 22.5 degrees over the poles, 45 among them: there the cube's edges run.
            var from = walk < 8 ? Direction(0, walk * 22.5) : random[walk];
            var to = walk < 8 ? pole : random[walk + 40];
            to -= from * double3.Dot(from, to);
            to *= 1 / Math.Sqrt(double3.Dot(to, to));
            var last = default(WeatherSample);
            for (var step = 0; step <= 4_000; step++)
            {
                // 10 km a step, and then on the spot 5 minutes a step.
                var angle = Math.Min(step, 2_000) * 10_000 / Earthlike.Radius;
                var now = weather.At((from * Math.Cos(angle)) + (to * Math.Sin(angle)), 0, new UniverseTime((walk * 977L * Hour) + (Math.Max(0, step - 2_000) * Hour / 12)));
                var spot = weather.MeanWind((from * Math.Cos(angle)) + (to * Math.Sin(angle)), 10, WindTime.AtRealPace(new((walk * 977L * Hour) + (Math.Max(0, step - 2_000) * Hour / 12))));
                blown = (step > 0 ? Math.Max(blown.Most, Length(spot - blown.Last)) : blown.Most, spot);
                if (step > 0)
                {
                    var turn = now.Wind - last.Wind;
                    Note(0, Math.Sqrt(double3.Dot(turn, turn)));
                    Note(1, Math.Abs(now.Temperature - last.Temperature));
                    Note(2, Math.Abs(now.Precipitation - last.Precipitation) * Millimetres);
                }

                last = now;

                void Note(int which, double change)
                {
                    if (change > most[which])
                    {
                        most[which] = change;
                        where[which] = $"{change:F2} on walk {walk} at step {step}";
                    }
                }
            }
        }

        Assert.True(most.X < 4 && most.Y < 3 && most.Z < 1.5, $"Wind {where[0]}, temperature {where[1]}, rain {where[2]}.");
        Assert.True(blown.Most < 8, $"Over the ground the wind changes by {blown.Most:F1} m/s in a step.");
    }

    [Fact]
    public void Weather_IsTheGames_ToChangeOrLeaveOut()
    {
        // A dry body with nothing but storms of dust, which the engine doesn't have.
        var desert = BodyRecipe.Desert with { Seed = 5 };
        var dusty = new BodyWeather(SharedBodies.Bake(desert, 16), desert, new WeatherRecipe { Kinds = [new DustStorms()] });
        var places = Places(3_000, 1);
        var (windy, wet) = (0, 0);
        var (rained, moved) = (0, 0);
        var lows = new BodyWeather(Map, Earthlike, new WeatherRecipe { Kinds = [new Lows()] });
        var both = new BodyWeather(Map, Earthlike, new WeatherRecipe { Kinds = [new DustStorms(), new Lows()] });
        var none = new BodyWeather(Map, Earthlike, new WeatherRecipe { Kinds = [] });
        var rock = BodyRecipe.Rocky with { Seed = 3 };
        var airless = new BodyWeather(SharedBodies.Bake(rock, 16), rock);
        for (var k = 0; k < places.Length; k++)
        {
            var time = new UniverseTime(k * 31 * Hour);
            var (now, mean) = (dusty.At(places[k], 0, time), dusty.MeanAt(places[k], 0, time));
            windy += Length(now.Wind - mean.Wind) > 5 ? 1 : 0;
            wet += now.Precipitation > 0 ? 1 : 0;

            // Another Kind beside them moves no low and takes none of its rain.
            moved += Math.Abs(both.At(places[k], 0, time).Precipitation - lows.At(places[k], 0, time).Precipitation) * Millimetres > 1e-9 ? 1 : 0;
            Assert.Equal(none.MeanAt(places[k], 0, time).Wind, none.At(places[k], 0, time).Wind);
            rained += none.At(places[k], 0, time).Precipitation > 0 ? 1 : 0;
            Assert.Equal((default(double3), 0.0, 0.0), (airless.Air(places[k], 10, WindTime.AtRealPace(time)).Wind, airless.At(places[k], 0, time).Precipitation, airless.At(places[k], 0, time).Gusts));
        }

        Assert.InRange(windy, 0.02 * places.Length, 0.5 * places.Length);
        Assert.Equal((0, 0, 0), (wet, moved, rained));
        Assert.False(airless.HasAir);
        Assert.Contains("squalls", Assert.Throws<ArgumentException>(() => new BodyWeather(Map, Earthlike, new WeatherRecipe { Kinds = [new Squalls(), new Squalls()] })).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Override_HoldsInItsAreaAndTime_ForWindAndForecastToo()
    {
        var tower = Direction(40, 20);
        var (start, end) = (new UniverseTime(100 * Hour), new UniverseTime(103 * Hour));
        var storm = new WeatherOverride { Direction = tower, Radius = 5_000, Start = start, End = end, Wind = new double3(0, 0, 25), Precipitation = 20 / Millimetres, Gusts = 1, Temperature = 270 };
        var weather = Earths.With(storm);
        var air = new WeatherAtmosphere(new Plain(), weather);
        var during = weather.At(tower, 300, start + Hour);

        Assert.Equal((20.0, 1.0, 270.0, 1.0), (Math.Round(during.Precipitation * Millimetres, 9), during.Gusts, during.Temperature, during.SnowShare));
        Assert.Equal(25 * Math.Cos(40 * Degree), Length(during.Wind), 1e-9);
        Assert.Equal(0, double3.Dot(during.Wind, tower), 1e-9);
        Assert.Equal(Earths.At(tower, 300, start), weather.At(tower, 300, start));
        Assert.Equal(Earths.At(tower, 300, end + 1), weather.At(tower, 300, end + 1));
        Assert.Equal(Earths.At(Direction(40.1, 20), 300, start + Hour), weather.At(Direction(40.1, 20), 300, start + Hour));
        Assert.InRange(weather.At(Direction(40.036, 20), 300, start + Hour).Gusts, 0.4, 0.95);

        // The air at a spot is the same storm: over open land its mean at 10 m is the weather's, and the seam adds the gust.
        Assert.Equal(0, Length(weather.Air(tower, 10, WindTime.AtRealPace(start + Hour), new WindGround { Roughness = 0.05 }).Mean - during.Wind), 1e-9);
        Assert.Equal(weather.Air(tower, 10, WindTime.AtRealPace(start + Hour)).Wind, air.Wind(tower, 10, WindTime.AtRealPace(start + Hour)));
        Assert.Equal((new Plain().Density(10), default(double3)), (air.Density(10), ((IAtmosphere)new Plain()).Wind(tower, 10, WindTime.AtRealPace(start))));
    }

    private static double Length(double3 v) => Math.Sqrt(double3.Dot(v, v));

    private static double3 Direction(double latitude, double longitude) => new(
        DetMath.Cos(latitude * Degree) * DetMath.Cos(longitude * Degree), DetMath.Cos(latitude * Degree) * DetMath.Sin(longitude * Degree), DetMath.Sin(latitude * Degree));

    private static double3[] Places(int count, int seed)
    {
        var random = new Random(seed);
        return [.. Enumerable.Range(0, count).Select(_ => Direction(DetMath.Asin((2 * random.NextDouble()) - 1) / Degree, 360 * random.NextDouble()))];
    }

    private sealed class Plain : IAtmosphere
    {
        public AtmosphereDesc Desc => AtmosphereDesc.Earth;

        public double Density(double altitude) => Desc.Density(altitude);
    }

    private sealed record DustStorms() : WeatherKind("dust-storms")
    {
        public override WeatherChance ComesTo(in WeatherPlace place) => new(Systems: place.Rain < 0.2 ? 0.4 : 0);

        [HotPath]
        public override WeatherEffect At(in WeatherSpot spot) => new() { East = 40 * spot.Poleward, Gusts = 0.8, Warmer = -3 };
    }

    private sealed record Squalls : WeatherKind
    {
        public Squalls()
            : base("squalls") => (Radius, Life, Spacing) = (300_000, 40_000, 2);

        public override WeatherChance ComesTo(in WeatherPlace place) => new(1, 0.6, 1);

        [HotPath]
        public override WeatherEffect At(in WeatherSpot spot) =>
            new() { Rain = Math.Max(0, spot.East + spot.Poleward) * (1 + spot.Draw(0)) * (1 - spot.Age), East = 15 * (1 + spot.East), Warmer = 8 };
    }

    private sealed record Counted() : WeatherKind("counted")
    {
        public long Asked { get; private set; }

        public override WeatherChance ComesTo(in WeatherPlace place) => new(1);

        public override WeatherEffect At(in WeatherSpot spot)
        {
            Asked++;
            return default;
        }
    }
}
