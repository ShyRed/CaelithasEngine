using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Tests.Bodies;
using CaelithasEngine.Procedural.Weather;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using CaelithasEngine.Universe.Rails;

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

    // The hash is a Golden Test of Gameplay Output: other weather for the same body raises BodyWeather.Version. A game that leaves a part out has
    // the very bits it had before there was that part; with all of them out they are those of the systems alone but for the year's angle, whose last bits
    // come from the orbit since there is a day. A body without a Body Map has the bits that a map of its own as small would give; the last row is a body unlike
    // Earth in all: small, cold, thin-aired, with a day of 8 hours.
    [Theory]
    [InlineData("all", "c1b58363edf1202c7e47f75519ad724b")]
    [InlineData("no drag", "2138402c2c4a0b7d7de2ee14eec45b0d")]
    [InlineData("no drag or showers", "5b69cd702fa603d841c00df745927fd3")]
    [InlineData("no drag, showers, day or seasons", "c3984f0c9d4bda4ad30e2bca74a682a4")]
    [InlineData("no map", "c1b58363edf1202c7e47f75519ad724b")]
    [InlineData("no map, cold, fast and thin-aired", "647b153f5d82cd8f7fa13917f6de633e")]
    public void Weather_OfAPlaceAndTime_HasTheSameBitsInAnyOrderOnAnyThread(string parts, string golden)
    {
        var recipe = parts switch
        {
            "all" or "no map" or "no map, cold, fast and thin-aired" => new WeatherRecipe(),
            "no drag" => new WeatherRecipe { GroundDrag = 0 },
            "no drag or showers" => new WeatherRecipe { GroundDrag = 0, Showers = null },
            _ => new WeatherRecipe { GroundDrag = 0, Showers = null, DaySwing = 0, RainSeasons = 0 },
        };
        var unlike = new BodyRecipe { Seed = 6, Radius = 3_400_000, MeanTemperature = 225, Pressure = 0.02, OceanShare = 0.2, Orbit = new BodyOrbit { Light = 590, Day = 8 * 3_600, Tilt = 0.6 } };
        var weather = Make();
        var places = Places(2_000, 5);
        var alone = new WeatherSample[places.Length];
        var allocated = ParallelAllocations.EachTime(() =>
        {
            for (var k = 0; k < places.Length; k++)
            {
                alone[k] = weather.At(places[k], 100, TimeOf(k));
            }
        });

        var (other, together) = (Make(), new WeatherSample[places.Length]);
        Parallel.For(0, places.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, k => together[places.Length - 1 - k] = other.At(places[^(k + 1)], 100, TimeOf(places.Length - 1 - k)));

        Assert.Equal(alone, together);
        Assert.Equal(0, allocated);
        using var hash = new GoldenHash();
        foreach (var sample in alone)
        {
            hash.Add(sample.Wind.X).Add(sample.Wind.Y).Add(sample.Wind.Z).Add(sample.Gusts).Add(sample.Temperature).Add(sample.Precipitation).Add(sample.SnowShare);
        }

        Assert.Equal(golden, hash.ToString());

        BodyWeather Make() => parts switch
        {
            "no map" => BodyWeather.WithoutMap(Earthlike),
            "no map, cold, fast and thin-aired" => BodyWeather.WithoutMap(unlike, cells: 16),
            _ => new BodyWeather(Map, Earthlike, recipe),
        };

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

    // Four places round each of eleven parallels, at moments of a century, spread evenly over the seasons and at any hour: as many as a place needs to
    // come within a few percent. The day, the seasons and the systems each leave the mean alone, and so do all of them together. Single years differ
    // more, as on Earth.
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
        var climate = new BodyClimate(Map, Earthlike);
        var year = new BodyOrbit().Year * 1e6;
        for (var parallel = 0; parallel < 11; parallel++)
        {
            for (var k = 0; k < 4; k++)
            {
                var place = Direction(-75 + (15 * parallel), (90 * k) + (8 * parallel));
                var (fell, should, push, heat, count) = (0.0, 0.0, default(double3), 0.0, 0);
                for (var moment = 0; moment < Moments; moment++)
                {
                    var time = new UniverseTime((long)((random.Next(100) + ((moment + random.NextDouble()) / Moments)) * year));
                    var (now, mean) = (weather.At(place, 0, time), weather.MeanAt(place, 0, time));
                    (fell, should, push, heat, count) = (fell + now.Precipitation, should + (climate.RainAt(place) / (365.25 * 86_400)), push + (now.Wind - mean.Wind), heat + now.Temperature - climate.MeanAt(place, 0), count + 1);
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
    // through time, with a storm of the game's on the way. Single showers are smaller than a step: they have walks of their own, with short ones.
    [Fact]
    public void Weather_AlongAnyWalk_NeverJumps()
    {
        var pole = new double3(0, 0, 1);
        var weather = new BodyWeather(Map, Earthlike, new WeatherRecipe { Showers = null }).With(new WeatherOverride { Direction = pole, Radius = 900_000, Wind = new double3(20, 0, 0), Precipitation = 10 / Millimetres, Temperature = 250 });
        var random = Places(80, 3);
        var (most, where, blown) = (new double3(0, 0, 0), new string[3], (Most: 0.0, Last: default(double3)));
        for (var walk = 0; walk < 18; walk++)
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

        var (shower, rained) = (0.0, 0);
        for (var walk = 0; walk < 80; walk++)
        {
            var last = 0.0;
            for (var step = 0; step <= 600; step++)
            {
                // 20 m and 3 s a step, north or south.
                var place = random[walk] + new double3(0, 0, step * 20 / Earthlike.Radius);
                var now = Earths.At(place * (1 / Length(place)), 0, new UniverseTime((walk * 977L * Hour) + (step * 3_000_000L))).Precipitation * Millimetres;
                (shower, rained, last) = (step > 0 ? Math.Max(shower, Math.Abs(now - last)) : shower, rained + (now > 5 ? 1 : 0), now);
            }
        }

        Assert.True(rained > 100 && shower < 1, $"On a short walk the rain changes by {shower:F2} mm/h in a step; {rained} steps in heavy rain.");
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

    // Whatever a day's length: warmest an eighth of it after noon, on land far more than at sea, and nothing in the mean. A body that keeps one face to
    // its star has no day at all.
    [Theory]
    [InlineData(24, 1)]
    [InlineData(60, 1.58)]
    [InlineData(8_766, 0)]
    public void Day_WarmsTheAfternoon_AndLeavesTheMean(double hours, double against24)
    {
        // The same map under another day. Both weathers have the same systems, so what differs is the day.
        const long Year = 8_766 * Hour;
        var length = (long)(hours * Hour);
        var orbit = Orbit.Pinned(1, Year, default);
        var body = Earthlike with { Orbit = new BodyOrbit { Day = hours * 3_600, Year = 8_766 * 3_600, Tilt = 0 } };
        var sky = new WeatherRecipe { RainSeasons = 0, AroundStar = orbit, Spin = Spin.FromOrbit(orbit, 0, length, 0) };
        var (with, without) = (new BodyWeather(Map, body, sky), new BodyWeather(Map, body, sky with { DaySwing = 0 }));
        var height = new BodyField(Map, HeightStage.Layer);
        var day = length == Year ? Year : (long)(length / (1 - (length / (double)Year)));
        var (land, sea, late) = ((Range: 0.0, Places: 0), (Range: 0.0, Places: 0), default(double2));
        for (var k = 0; k < 60; k++)
        {
            var (latitude, longitude) = (((k % 5) - 2) * 9, k * 47 % 360);
            var place = Direction(latitude, longitude);
            var (low, high, sum, warmest) = (double.MaxValue, double.MinValue, 0.0, 0.0);
            const int Steps = 48;
            for (var step = 0; step < Steps; step++)
            {
                var time = new UniverseTime((k * 11 * day) + (step * day / Steps));
                var warmer = with.At(place, 0, time).Temperature - without.At(place, 0, time).Temperature;

                // The star stands opposite to where the body is on its way, and the prime meridian turns below it. Hours count from noon.
                var hour = (longitude * Degree) - Math.PI - (2 * Math.PI * time.Microseconds * ((1.0 / Year) - (1.0 / length)));
                (low, warmest, high, sum) = (Math.Min(low, warmer), warmer > high ? hour : warmest, Math.Max(high, warmer), sum + warmer);
            }

            // Rain that comes and goes within the day damps some hours more than others.
            Assert.InRange(sum / Steps, (-0.15 * (high - low)) - 1e-9, (0.15 * (high - low)) + 1e-9);
            late += new double2(Math.Cos(warmest), Math.Sin(warmest));
            _ = height.Sample(place) > 0 ? land = (land.Range + high - low, land.Places + 1) : sea = (sea.Range + high - low, sea.Places + 1);
        }

        var (onLand, atSea) = (land.Range / land.Places, sea.Range / sea.Places);
        Assert.InRange(onLand, 7 * against24, 14 * against24);
        Assert.InRange(atSea, 0.6 * against24, 4 * against24);
        Assert.True(against24 == 0 || Math.Abs((Math.Atan2(late.Y, late.X) / (2 * Math.PI)) - 0.125) < 0.03, $"It is warmest {Math.Atan2(late.Y, late.X) / (2 * Math.PI):F2} of a day after noon.");
    }

    // Rain follows the sun: more in the summer half of the year on both sides of the equator, and twice a year by the equator of a body that leans far.
    // At Earth's tilt the Climate's rain follows only a little.
    [Theory]
    [InlineData(23.44, 1.03, 0)]
    [InlineData(45, 1.2, 0.2)]
    public void Rain_FollowsTheYear_AndKeepsItsSum(double tilt, double wetter, double twoWetSeasons)
    {
        var body = Earthlike with { Orbit = new BodyOrbit { Tilt = tilt * Degree } };
        var map = SharedBodies.Bake(body, 32);
        var (own, more, none) = (new BodyWeather(map, body), new BodyWeather(map, body, new WeatherRecipe { RainSeasons = 5 }), new BodyWeather(map, body, new WeatherRecipe { RainSeasons = 0 }));
        var climate = new BodyClimate(map, body);
        const int Steps = 24;
        var (summer, winter, twice, near) = (0.0, 0.0, 0, 0);
        for (var k = 0; k < 400; k++)
        {
            var latitude = ((k * 0.618) % 1 * 50) - 25;
            var place = Direction(latitude, k * 137.5);
            var mean = climate.RainAt(place) / (365.25 * 86_400);
            var (fell, sum, sumOfMore) = (new double[Steps], 0.0, 0.0);
            for (var step = 0; step < Steps; step++)
            {
                var time = new UniverseTime((long)(step * new BodyOrbit().Year * 1e6 / Steps));
                (fell[step], sum) = (own.MeanAt(place, 0, time).Precipitation / mean, sum + (own.MeanAt(place, 0, time).Precipitation / mean));
                var strong = more.MeanAt(place, 0, time).Precipitation / mean;
                Assert.True(strong >= 0);
                sumOfMore += strong;
                Assert.Equal(mean, none.MeanAt(place, 0, time).Precipitation, 1e-6 * mean);

                // The north's midsummer is 167 degrees past the point nearest to the star.
                var isSummer = Math.Cos((step * 2 * Math.PI / Steps) - (167.1 * Degree)) > 0 == latitude > 0;
                (summer, winter) = Math.Abs(latitude) < 8 ? (summer, winter) : isSummer ? (summer + fell[step], winter) : (summer, winter + fell[step]);
            }

            Assert.InRange(sum / Steps, 0.999, 1.001);
            Assert.InRange(sumOfMore / Steps, 0.999, 1.001);
            if (Math.Abs(latitude) < 12)
            {
                near++;
                twice += Enumerable.Range(0, Steps).Count(step => fell[step] > 1.05 && fell[step] > fell[(step + Steps - 1) % Steps] && fell[step] >= fell[(step + 1) % Steps]) >= 2 ? 1 : 0;
            }
        }

        Assert.True(summer > wetter * winter, $"The summer half has {summer / winter:F2} times the winter's rain.");
        Assert.True(twice >= twoWetSeasons * near, $"{twice} of {near} places by the equator have two wet seasons.");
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
