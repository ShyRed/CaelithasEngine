using Brutal.Numerics;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Tests.Bodies;
using CaelithasEngine.Procedural.Weather;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Rails;

namespace CaelithasEngine.Procedural.Tests.Climate;

/// <summary>The single showers in a wide rain and their lightning: at their hour on land and at sea, the same strikes for whoever asks, and either
/// without the other where a game wants it so.</summary>
public sealed class ShowersTests
{
    private const double Degree = Math.PI / 180;
    private const long Minute = 60_000_000;
    private const double Millimetres = 3.6e6;

    private static readonly BodyRecipe Earthlike = BodyRecipe.Temperate with { Seed = 47 };
    private static readonly BodyMap Map = SharedBodies.Bake(Earthlike, 32);
    private static readonly BodyWeather Earths = new(Map, Earthlike);

    // The first wave of the rain over the day, from any hour of 60 days: land has most in the afternoon, the sea a little more before dawn.
    [Fact]
    public void Showers_ComeInTheAfternoonOnLand_AndBeforeDawnAtSea()
    {
        const long Day = 1_440 * Minute;
        const long Year = 525_960 * Minute;
        var orbit = Orbit.Pinned(1, Year, default);
        var body = Earthlike with { Orbit = new BodyOrbit { Tilt = 0 } };
        var weather = new BodyWeather(Map, body, new WeatherRecipe { AroundStar = orbit, Spin = Spin.FromOrbit(orbit, 0, Day, 0) });
        var height = new BodyField(Map, HeightStage.Layer);
        var random = new Random(4);
        var (sum, wave) = (new double[2], new double2[2]);
        for (var k = 0; k < 160_000; k++)
        {
            var (longitude, time) = (360 * random.NextDouble(), new UniverseTime((long)(random.NextDouble() * 60 * Day)));
            var place = Direction((40 * random.NextDouble()) - 20, longitude);
            var fell = weather.At(place, 0, time).Precipitation;
            var fromNoon = (longitude * Degree) - Math.PI - (2 * Math.PI * time.Microseconds * ((1.0 / Year) - (1.0 / Day)));
            var kind = height.Sample(place) > 0 ? 0 : 1;
            sum[kind] += fell;
            wave[kind] += new double2(Math.Cos(fromNoon), Math.Sin(fromNoon)) * (2 * fell);
        }

        var (land, sea) = (Hour(0), Hour(1));
        Assert.True(land.Most is > 15 and < 18 && land.Swing is > 0.35 and < 0.8, $"Land has most rain at {land.Most:F1} h, {land.Swing:P0} more than in the mean.");
        Assert.True(sea.Most is > 3 and < 9 && sea.Swing is > 0.05 and < 0.25, $"The sea has most rain at {sea.Most:F1} h, {sea.Swing:P0} more than in the mean.");

        (double Most, double Swing) Hour(int kind) =>
            ((36 + (Math.Atan2(wave[kind].Y, wave[kind].X) * 12 / Math.PI)) % 24, Math.Sqrt(double2.Dot(wave[kind], wave[kind])) / sum[kind]);
    }

    // A storm on land for ten minutes. The hash is a Golden Test: other strikes raise BodyWeather.Version.
    [Fact]
    public void Strikes_AreTheSame_ForWhoeverAsks()
    {
        var (from, to) = (new UniverseTime(77_777 * Minute), new UniverseTime(77_787 * Minute));
        var whole = new LightningSearch { Radius = 200_000, From = from, To = to };
        var all = List(Earths, whole, 4_096);
        for (var k = 0; k < 60; k++)
        {
            var other = whole with { Direction = Direction((k % 5 * 10) - 20, k * 47) };
            if (List(Earths, other with { To = from + Minute }, 4_096).Length * 10 > all.Length)
            {
                (whole, all) = (other, List(Earths, other, 4_096));
            }
        }

        Assert.InRange(all.Length, 60, 2_000);
        Assert.Equal(all.OrderBy(strike => strike.Time), all);
        Assert.All(all, strike => Assert.True(strike.Time >= from && strike.Time < to && Away(strike, whole.Direction) <= 200_000 && strike.Strength is >= 0 and < 1));

        // Another peer, Tick by Tick from several threads, the last one first; with room for three at a time; and a smaller area inside.
        var (peer, ticks) = (new BodyWeather(Map, Earthlike), new LightningStrike[600][]);
        Parallel.For(0, ticks.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, k =>
            ticks[^(k + 1)] = List(peer, whole with { From = from + ((ticks.Length - 1 - k) * Minute / 60), To = from + ((ticks.Length - k) * Minute / 60) }, 64));
        Assert.Equal(all, ticks.SelectMany(tick => tick));
        Assert.Equal(all, List(peer, whole, 3));
        var middle = all[all.Length / 2].Direction;
        Assert.Equal(all.Where(strike => Away(strike, middle) <= 30_000), List(peer, whole with { Direction = middle, Radius = 30_000 }, 64).Where(strike => Away(strike, whole.Direction) <= 200_000));

        // At 20 times the pace the same storm has a 20th of the strikes, all of them among these.
        var fast = List(Earths, whole with { Rate = 20 }, 64);
        Assert.InRange(fast.Length, 1, all.Length / 8);
        Assert.Subset(all.ToHashSet(), fast.ToHashSet());

        using var hash = new GoldenHash();
        foreach (var strike in all)
        {
            hash.Add(strike.Direction.X).Add(strike.Direction.Y).Add(strike.Direction.Z).Add(strike.Time.Microseconds).Add(strike.Strength);
        }

        Assert.Equal("e1cd3284464231b0d9b01a822feadef2", hash.ToString());
        Assert.Throws<ArgumentOutOfRangeException>(() => Earths.Strikes(whole with { Radius = 500_001 }, new LightningStrike[1], out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => Earths.Strikes(whole, [], out _));
    }

    // A farm that wants rain on its fields and nothing that burns the barn; a moor with lightning from a dry sky; and fair weather over a storm.
    [Fact]
    public void ShowersAndLightning_GoWithoutEachOther()
    {
        var farm = new BodyWeather(Map, Earthlike, new WeatherRecipe { Lightning = 0 });
        var moor = new WeatherOverride { Direction = Direction(50, 10), Radius = 3_000, Edge = 0, Precipitation = 0, Lightning = 0.5 };
        var haunted = farm.With(moor);
        var fair = Earths.With(new WeatherOverride { Radius = double.PositiveInfinity, Precipitation = 0 });
        var random = new Random(8);
        var (heavy, struck) = (0, 0);
        for (var k = 0; k < 40_000 && heavy < 40; k++)
        {
            // Wherever the farm's weather has a cloudburst, the same one brings lightning where the game leaves that in.
            var (place, time) = (Direction((50 * random.NextDouble()) - 25, 360 * random.NextDouble()), new UniverseTime(k * 777 * Minute));
            if (farm.At(place, 0, time).Precipitation * Millimetres < 15)
            {
                continue;
            }

            var search = new LightningSearch { Direction = place, Radius = 15_000, From = time + (-5 * Minute), To = time + (5 * Minute) };
            heavy++;
            struck += List(Earths, search, 512).Length;
            Assert.Equal(Earths.At(place, 0, time), farm.At(place, 0, time));
            Assert.Empty(List(farm, search, 512));
            Assert.Empty(List(fair, search, 512));
        }

        Assert.True(heavy == 40 && struck > 15, $"{struck} strikes round {heavy} places in heavy rain.");

        // Half a strike a minute on each of 28 km2 for an hour, and none beside them.
        var hour = new LightningSearch { Direction = moor.Direction, Radius = 20_000, From = new(5 * Minute), To = new(65 * Minute) };
        var strikes = List(haunted, hour, 2_048);
        Assert.InRange(strikes.Length, 0.85 * 848, 1.15 * 848);
        Assert.All(strikes, strike => Assert.True(Away(strike, moor.Direction) <= 3_000 && haunted.At(strike.Direction, 0, strike.Time).Precipitation == 0));
    }

    // All strikes of a search, asked for again and again if there is no room for them at once.
    private static LightningStrike[] List(BodyWeather weather, LightningSearch search, int room)
    {
        var (all, some) = (new List<LightningStrike>(), new LightningStrike[room]);
        while (search.From < search.To)
        {
            var count = weather.Strikes(search, some, out var listedTo);
            Assert.True(listedTo > search.From);
            all.AddRange(some.AsSpan(0, count));
            search = search with { From = listedTo };
        }

        return [.. all];
    }

    private static double Away(LightningStrike strike, double3 from) => Math.Acos(Math.Min(1, double3.Dot(strike.Direction, from))) * Earthlike.Radius;

    private static double3 Direction(double latitude, double longitude) => new(
        DetMath.Cos(latitude * Degree) * DetMath.Cos(longitude * Degree), DetMath.Cos(latitude * Degree) * DetMath.Sin(longitude * Degree), DetMath.Sin(latitude * Degree));
}
