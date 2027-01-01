using System.Collections.Immutable;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using static CaelithasEngine.Procedural.Weather.WeatherCurves;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>A finished body's weather: wind, temperature, rain and snow for any place and any time, past or to come.</summary>
/// <remarks>
/// <para>
/// A pure function of the body, the <see cref="WeatherRecipe"/>, the place and Universe Time (ADR 0030): the prevailing wind and the Climate's
/// mean, and on top the Weather Systems near by. A forecast is a read with a later time. A year's rain and wind come to the Climate's in the mean;
/// single years differ, as they do on Earth.
/// </para>
/// <para>
/// Nobody makes one by itself: a game that wants no weather has none and pays nothing. A body without air has none either
/// (<see cref="HasAir"/>): still air, no rain.
/// </para>
/// <para>
/// Immutable. A read allocates nothing, and any thread may ask. Making one takes some 0.5 s on one thread for a map of 256² cells a face: do it once a body, on a worker,
/// never on the thread that draws. <see cref="With"/> is cheap.
/// </para>
/// <para>Not in it yet: fog.</para>
/// </remarks>
/// <example>
/// <code>
/// var weather = new BodyWeather(body.Bake!.Coarse!, body.Bake.Recipe);
/// var now = weather.At(direction, height: 350, clock.Now);
/// var isWet = now.Precipitation * 3.6e6 &gt; 0.2;                              // more than 0.2 mm an hour
/// var tomorrow = weather.At(direction, 350, clock.Now + 86_400_000_000);    // the forecast
/// var stormy = weather.With(storm);                                         // a WeatherOverride on top
/// var sail = weather.Air(direction, altitude: 8, clock.WindNow).Wind;        // with this second's gust
/// </code>
/// </example>
[Deterministic]
[GameplayOutput]
public sealed class BodyWeather : IGustSource
{
    /// <summary>Goes up when the same body gets other weather.</summary>
    public const int Version = 5;

    /// <summary>The most Kinds a body has.</summary>
    public const int MostKinds = 16;

    /// <summary>How much the wind gusts where no Weather System adds anything, as <see cref="WeatherOverride.Gusts"/> and <see cref="WeatherSample.Gusts"/> have it: as
    /// strongly as open ground makes it by itself, which a <see cref="SteadyWind"/> does too.</summary>
    public const double PlainGusts = 0.25;

    // Cells along a face of a map that is made for the weather alone.
    private const int SmallMap = 32;

    // Bar. Mars has 0.006 and dust storms.
    private const double LeastAir = 0.001;

    // How many times as much as that where the weather says 1.
    private const double GustiestTimes = 2.5;

    // What the day's swing loses under rain, and millimetres an hour for all of it.
    private const double Overcast = 0.7;
    private const double Overcasts = 1;

    // Snow turns to rain between these, in kelvin.
    private const double AllSnow = 273.15;
    private const double AllRain = 275.65;

    // For each metre a second.
    private const double MillimetresAnHour = 3.6e6;

    // For each second and square metre.
    private const double AMinuteAndSquareKilometre = 6e7;

    private readonly Tables _tables;
    private readonly ImmutableArray<WeatherOverride> _overrides;
    private readonly IWindGround? _over;

    /// <summary>The weather of a body.</summary>
    /// <param name="map">A map of it, rain and all: <see cref="BodyBake.Coarse"/>.</param>
    /// <param name="body">What it was made from.</param>
    /// <param name="weather">What the weather is made from; null for Earth's.</param>
    /// <exception cref="ArgumentException">Two Kinds share a name, or there are more than <see cref="MostKinds"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A Kind's size, life or spacing makes no system.</exception>
    public BodyWeather(BodyMap map, in BodyRecipe body, WeatherRecipe? weather = null)
        : this(new Tables(map, body.Nearest(nameof(body)), weather ?? new WeatherRecipe()), [])
    {
    }

    private BodyWeather(Tables tables, ImmutableArray<WeatherOverride> overrides, IWindGround? over = null) => (_tables, _overrides, _over) = (tables, overrides, over);

    /// <summary>The weather of a body that has no Body Map, such as one whose ground a game makes in another way: over a small map of its own, made for this alone.</summary>
    /// <remarks>
    /// <para>
    /// <b>True of the body:</b> its belts of wind, its seasons and its day, how large and how fast its fronts are, for its size, mass, orbit and air. And the same
    /// recipes give the same weather on every machine, to the bit, as with any <see cref="BodyWeather"/>.
    /// </para>
    /// <para>
    /// <b>Not true of it:</b> where land and sea, coasts and hills lie. Those are the small map's and not what a player sees, so rain and drag are those of another
    /// place with the same Climate. Pick a <see cref="BodyRecipe.Seed"/> with land where the game plays (<see cref="GroundAt"/> tells), set
    /// <see cref="WeatherRecipe.Breezes"/> and <see cref="WeatherRecipe.SlopeWinds"/> to 0, and hand in the ground near by with <see cref="Over"/>.
    /// </para>
    /// <para>The map is made on the calling thread: that is work for a worker, never for the thread that draws.</para>
    /// </remarks>
    /// <param name="body">What such a body is made from.</param>
    /// <param name="weather">What the weather is made from; null for Earth's.</param>
    /// <param name="cells">The small map's cells along a face, a power of two from 16 to 256.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="cells"/> is no such number.</exception>
    public static BodyWeather WithoutMap(in BodyRecipe body, WeatherRecipe? weather = null, int cells = SmallMap)
    {
        if (cells is < 16 or > 256 || !System.Numerics.BitOperations.IsPow2(cells))
        {
            throw new ArgumentOutOfRangeException(nameof(cells), cells, "The small map needs a power of two from 16 to 256 cells along a face.");
        }

        return new(BodyBakes.BakeNow(body, cells, new GenScratch(1 << 20)), body, weather);
    }

    /// <summary>What picks the gusts of a body's weather. A <see cref="SteadyWind"/> with it that blows until the weather is made has the same gusts, so nobody sees
    /// one take over from the other.</summary>
    /// <param name="body">The body's <see cref="BodyRecipe.Seed"/>.</param>
    public static Seed GustSeedOf(Seed body) => body.Derive("gusts");

    /// <summary>Whether the body has air for any weather.</summary>
    public bool HasAir => _tables.Ground is not null;

    /// <summary>What is laid over it.</summary>
    public ReadOnlySpan<WeatherOverride> Overrides => _overrides.AsSpan();

    /// <summary>The same weather with other overrides, in place of those it has; later ones go over earlier ones. It shares everything else, so it
    /// costs next to nothing.</summary>
    /// <param name="overrides">All that hold. None for the weather by itself.</param>
    public BodyWeather With(params ReadOnlySpan<WeatherOverride> overrides) => new(_tables, [.. overrides], _over);

    /// <summary>The same weather over ground that the game knows better than the Body Map: its fields, woods and hills. The wind near the ground feels it, and
    /// thermals rise from it. It shares everything else.</summary>
    /// <param name="ground">The ground; null for the Body Map's again.</param>
    public BodyWeather Over(IWindGround? ground) => new(_tables, _overrides, ground);

    /// <summary>The weather at a place and time.</summary>
    /// <param name="direction">The unit direction from the body's centre, in the body-fixed frame.</param>
    /// <param name="height">Metres above the sea's level: higher is colder.</param>
    /// <param name="time">The instant, any.</param>
    [HotPath]
    public WeatherSample At(double3 direction, double height, UniverseTime time) => Read(direction, height, time, hasSystems: true);

    /// <summary>What the Climate says of a place at this time of year: the prevailing wind, the day's mean temperature and the season's rain spread
    /// over all of it. For a time so fast that single systems would flicker, and to compare with.</summary>
    /// <param name="direction">The unit direction.</param>
    /// <param name="height">Metres above the sea's level.</param>
    /// <param name="time">The instant.</param>
    [HotPath]
    public WeatherSample MeanAt(double3 direction, double height, UniverseTime time) => Read(direction, height, time, hasSystems: false);

    /// <summary>The air at a spot near the ground or high above it, with the gust of this second. Whoever asks for the same spot and time gets the same:
    /// grass, a banner, a sail.</summary>
    /// <param name="direction">The unit direction.</param>
    /// <param name="altitude">Metres above the ground.</param>
    /// <param name="time">The instant.</param>
    [HotPath]
    public AirSample Air(double3 direction, double altitude, WindTime time) => Air(direction, altitude, time, GroundAt(direction));

    /// <summary>The same over ground that the caller knows better than the Body Map does.</summary>
    /// <param name="direction">The unit direction.</param>
    /// <param name="altitude">Metres above the ground.</param>
    /// <param name="time">The instant.</param>
    /// <param name="ground">The ground there, <see cref="GroundAt"/> with a change or one's own.</param>
    [HotPath]
    public AirSample Air(double3 direction, double altitude, WindTime time, in WindGround ground) =>
        Sampled(direction, altitude, time, GustsAt(direction, altitude, time, ground, _tables.Gustiness > 0, hasThermals: _tables.Thermals > 0, out var thermals), thermals);

    /// <inheritdoc/>
    [HotPath]
    public GustPatterns GustsAt(double3 direction, double altitude, WindTime time) => GustsAt(direction, altitude, time, GroundAt(direction), _tables.Gustiness > 0, hasThermals: false, out _);

    /// <summary>The mean of <see cref="Air(double3, double, WindTime)"/> alone, to the bit, for three fifths of what that costs.</summary>
    /// <param name="direction">The unit direction.</param>
    /// <param name="altitude">Metres above the ground.</param>
    /// <param name="time">The instant.</param>
    [HotPath]
    public double3 MeanWind(double3 direction, double altitude, WindTime time) =>
        GustsAt(direction, altitude, time, GroundAt(direction), isGusty: false, hasThermals: false, out _).Mean;

    /// <summary>What is known of the ground at a place that matters to the wind, from <see cref="Over"/> or else the Body Map.</summary>
    /// <param name="direction">The unit direction.</param>
    [HotPath]
    public WindGround GroundAt(double3 direction) => _over?.GroundAt(direction) ?? _tables.Relief?.At(direction) ?? new WindGround();

    private static double3 Level(double3 wind, double3 direction) => wind - (direction * double3.Dot(wind, direction));

    /// <summary>The lightning that strikes the ground in an area within a span of time, in the order of time.</summary>
    /// <remarks>
    /// The same strikes for whoever asks, for whatever area and span, and in any order; spans that meet share none and miss none. A longer list than
    /// <paramref name="strikes"/> holds is no loss: ask again from <paramref name="listedTo"/>. It costs a read for every 100 km² and 20 s, so ask for
    /// what is near and each Tick for that Tick, not for a day. What a strike does, such as fire, is the game's rule.
    /// </remarks>
    /// <param name="search">The area and the span.</param>
    /// <param name="strikes">Takes them, one at least.</param>
    /// <param name="listedTo">Takes the instant up to which all are listed: the search's end, or where the list was full.</param>
    /// <returns>How many there are in the list.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The area is larger than <see cref="LightningSearch.MostRadius"/>, or there is no room for any.</exception>
    [HotPath]
    public int Strikes(in LightningSearch search, Span<LightningStrike> strikes, out UniverseTime listedTo)
    {
        if (!(search.Radius >= 0 && search.Radius <= LightningSearch.MostRadius) || strikes.IsEmpty)
        {
            throw new ArgumentOutOfRangeException(nameof(search), "A search needs a radius of 0 to 500 km and room for at least one strike.");
        }

        listedTo = search.To;
        var layers = LightningLayers();
        if (search.To <= search.From || layers == 0)
        {
            return 0;
        }

        var perRate = 1 / Math.Max(1e-9, search.Rate);
        var (first, last) = (BeatOf(search.From), BeatOf(new UniverseTime(search.To.Microseconds - 1)));
        var count = 0;
        for (var beat = first; beat <= last; beat++)
        {
            var from = count;
            var candidates = new WeatherLightning.Candidates(_tables.LightningSeed, search, _tables.Radius, beat, layers);
            while (candidates.MoveNext())
            {
                var strike = candidates.Current;
                if (strike.Time >= listedTo || candidates.Draw * WeatherLightning.Most >= LikelyAt(strike.Direction, strike.Time) * perRate)
                {
                    continue;
                }

                // Into its place by time. If there is no room the latest has to go, and the list ends before it.
                if (count == strikes.Length)
                {
                    if (strike.Time >= strikes[count - 1].Time)
                    {
                        listedTo = strike.Time;
                        continue;
                    }

                    listedTo = strikes[--count].Time;
                }

                var at = count++;
                for (; at > from && strikes[at - 1].Time > strike.Time; at--)
                {
                    strikes[at] = strikes[at - 1];
                }

                strikes[at] = strike;
            }

            if (listedTo < search.To)
            {
                break;
            }
        }

        // One of the same microsecond as the first that found no room comes with it next time. Only if they fill the whole list are the rest lost.
        for (; count > 0 && strikes[count - 1].Time >= listedTo; count--)
        {
            if (strikes[0].Time >= listedTo)
            {
                listedTo += 1;
                break;
            }
        }

        return count;

        static long BeatOf(UniverseTime time) => (time.Microseconds - time.PhaseOf(WeatherLightning.Beat, UniverseTime.Epoch)) / WeatherLightning.Beat;
    }

    // How many candidates each cell and beat needs for the most lightning there can be here: 0 for none at all. The heaviest showers on Earth have a
    // third of what one makes.
    private int LightningLayers()
    {
        var most = _tables is { Showers: not null, Ground: not null } ? _tables.Lightning / 3 : 0;
        foreach (ref readonly var over in _overrides.AsSpan())
        {
            most = Math.Max(most, (over.Lightning ?? 0) / (WeatherLightning.Most * AMinuteAndSquareKilometre));
        }

        return (int)Math.Clamp(Math.Ceiling(most), 0, WeatherLightning.MostLayers);
    }

    // Strikes a second for each square metre, at a place and time.
    private double LikelyAt(double3 direction, UniverseTime time)
    {
        var likely = 0.0;
        if (_tables.Lightning > 0 && _tables is { Showers: not null, Ground: not null })
        {
            var sum = default(WeatherSum);
            var season = _tables.Sun.SeasonAt(time);
            var showers = SystemsAt(direction, time, season, hasSystems: true, ref sum, out _, out var sea).Times(sum.Showers);
            likely = showers > 0 ? _tables.Lightning * WeatherLightning.Likely(showers, sea, _tables.Climate.At(direction, 0, season) - BodyClimate.Freezing) : 0;
        }

        foreach (ref readonly var over in _overrides.AsSpan())
        {
            likely += over.Strikes is { } wanted ? ((wanted / AMinuteAndSquareKilometre) - likely) * over.WeightAt(direction, _tables.Radius, time) : 0;
        }

        return likely;
    }

    // The systems over a place with their wind, and their rain in times what the Climate has there at this time of year, which is returned.
    private MeanRain SystemsAt(double3 direction, UniverseTime time, double season, bool hasSystems, ref WeatherSum sum, out double swing, out double sea)
    {
        Span<WeatherChance> chances = stackalloc WeatherChance[MostKinds];
        chances = chances[.._tables.Rings.Length];
        var prevailing = _tables.Ground!.Read(direction, DetMath.Cos(season), DetMath.Sin(season), chances, out swing, out var year, out sea) * _tables.WindFactor;

        Season(chances, year);
        if (hasSystems)
        {
            var moment = MomentOf(direction, time);
            var gusts = sum.Gusts;
            sum = default;
            Blow(moment, [time], prevailing, chances, hasRain: true, new Span<WeatherSum>(ref sum));
            sum.Gusts += gusts;
            if (sum.Showers > 0 && _tables.Showers is { } showers)
            {
                // The showers share out what the areas have for them. More of them at their hour, not heavier ones.
                var hour = _tables.ByTheHour > 0 ? WeatherSun.Showers(direction, _tables.Sun.At(time), sea, _tables.ByTheHour) : 1;
                var falls = default(WeatherSum);
                showers.Add(moment, new WeatherChance(0, Math.Clamp(_tables.Crowding * hour, 0.01, 1), 1), ref falls);
                var shared = sum.Showers * falls.Rain * hour;
                (sum.Rain, sum.Showers) = (sum.Rain - sum.Showers + shared, shared);
            }
            else
            {
                sum.Showers = 0;
            }
        }
        else
        {
            sum.Wind = prevailing;
        }

        return new(year, _tables.Climate.RainAt(direction));
    }

    // In a dry season it rains less often, not only less. Without seasons not even the last bit changes.
    private static void Season(Span<WeatherChance> chances, double year)
    {
        var often = Math.Sqrt(year);
        for (var kind = 0; kind < chances.Length; kind++)
        {
            var chance = chances[kind];
            chances[kind] = year == 1 ? chance : chance with { Wet = Math.Clamp(chance.Wet * often, WeatherGround.FewestWet, 1) };
        }
    }

    private WeatherSample Read(double3 direction, double height, UniverseTime time, bool hasSystems)
    {
        var season = _tables.Sun.SeasonAt(time);
        var sum = new WeatherSum { Gusts = PlainGusts, Rain = hasSystems ? 0 : 1 };
        var temperature = _tables.Climate.At(direction, height, season);
        var rain = 0.0;
        if (_tables.Ground is not null)
        {
            var mean = SystemsAt(direction, time, season, hasSystems, ref sum, out var swing, out _);
            sum.Wind *= LeftNearGround(direction);
            rain = mean.Times(sum.Rain);
            temperature = Math.Max(BodyClimate.Least, temperature + sum.Warmer);
            if (hasSystems && _tables.DaySwing > 0)
            {
                // Under an area of rain noon is cooler and night warmer. The areas know nothing of the hour, so the day still adds up to 0; the single
                // showers do, but it is the clouds of the whole area that shade.
                swing *= _tables.DaySwing * (1 - (Overcast * Rise(mean.Times(sum.Clouds) * MillimetresAnHour / Overcasts)));
                temperature += WeatherSun.Warms(direction, _tables.Sun.At(time), swing, temperature);
            }
        }
        else
        {
            sum.Gusts = 0;
        }

        var gusts = Math.Min(1, sum.Gusts);
        foreach (ref readonly var over in _overrides.AsSpan())
        {
            var weight = over.WeightAt(direction, _tables.Radius, time);
            if (weight <= 0)
            {
                continue;
            }

            sum.Wind += over.Wind is { } wind ? (Level(wind, direction) - sum.Wind) * weight : default;
            gusts += over.Gusts is { } gust ? (gust - gusts) * weight : 0;
            rain += over.Precipitation is { } falls ? (falls - rain) * weight : 0;
            temperature += over.Temperature is { } warm ? (warm - temperature) * weight : 0;
        }

        return new WeatherSample
        {
            Wind = sum.Wind,
            Gusts = gusts,
            Temperature = temperature,
            Precipitation = rain,
            SnowShare = 1 - Rise((temperature - AllSnow) / (AllRain - AllSnow)),
        };
    }

    private AirSample Sampled(double3 direction, double altitude, WindTime time, in GustPatterns gusts, in ThermalAir thermals) => new(
        gusts.Mean,
        gusts.OldShare + gusts.NewShare > 0 ? gusts.At(direction, direction * (_tables.Radius + Math.Max(0, altitude))) : default,
        thermals.Share > 0 ? direction * Thermals.RiseAt(_tables.ThermalSeed, this, direction, _tables.Radius, Math.Max(0, altitude), time.Gusts, thermals) : default);

    /// <summary>What the ground at a place gives a thermal that rises from it.</summary>
    [HotPath]
    internal double WarmsAt(double3 source, in ThermalAir air)
    {
        // The Body Map knows no single wood, so its lee is only asked for where a game knows better.
        var upwind = _over is null ? 0 : GroundAt(Thermals.UpwindOf(source, air.Wind, _tables.Radius)).Roughness;
        return Thermals.GivenBy(source, GroundAt(source), upwind, air.Sun);
    }

    private GustPatterns GustsAt(double3 direction, double altitude, WindTime when, in WindGround ground, bool isGusty, bool hasThermals, out ThermalAir thermals)
    {
        thermals = default;
        if (!HasAir && _overrides.IsEmpty)
        {
            return default;
        }

        var time = when.Time;
        var left = WindGusts.ShareAt(when.Rate);
        isGusty &= left > 0;
        hasThermals &= left > 0 && altitude > Weather.Thermals.Lowest;
        var (old, next) = WindGusts.CarriedFrom(when);
        var (longOld, longNext) = (time, time);
        var (now, before, after) = (default(WeatherSum), default(WeatherSum), default(WeatherSum));
        now.Gusts = PlainGusts;
        var (breeze, wave, clouds, free) = (default(double3), 0.0, 0.0, 1.0);
        if (_tables.Ground is { } climate)
        {
            // One look at the Climate does for all: a season doesn't change in a minute.
            var season = _tables.Sun.SeasonAt(time);
            Span<WeatherChance> chances = stackalloc WeatherChance[MostKinds];
            chances = chances[.._tables.Rings.Length];
            var prevailing = climate.Read(direction, DetMath.Cos(season), DetMath.Sin(season), chances, out var swing, out var year, out _) * _tables.WindFactor;

            // What the sun moves, only where it can move any: near a coast, on a slope, over land that it warms.
            breeze = _tables.Breezes > 0 && altitude < SunWinds.Highest ? _tables.Coasts?.BreezeAt(direction, Math.Max(0, altitude)) * _tables.Breezes ?? default : default;
            var hasWave = _tables.Sun.Strength > 0 && (breeze != default || (_tables.SlopeWinds > 0 && (ground.Slope != default || ground.Sinks > 0)));
            var sun = hasWave || hasThermals ? _tables.Sun.At(time) : default;
            wave = hasWave ? _tables.Sun.Breathes(direction, sun) : 0;
            var late = hasThermals ? _tables.Sun.Late(sun) : default;
            var depth = hasThermals ? Thermals.DepthOf(swing, double3.Dot(direction, late)) : 0;
            hasThermals &= altitude < 1.1 * depth;

            Span<UniverseTime> times = [time, old, next, default, default];
            Span<WeatherSum> sums = stackalloc WeatherSum[5];
            sums.Clear();
            var count = hasThermals ? 5 : isGusty ? 3 : 1;
            if (hasThermals)
            {
                (longOld, longNext) = Thermals.CarriedFrom(when);
                (times[3], times[4]) = (longOld, longNext);
            }

            // Under clouds the sun moves less. As for the day's warmth, those of the whole areas count, which know nothing of the hour.
            Season(chances, year);
            Blow(MomentOf(direction, time), times[..count], prevailing, chances, hasRain: hasWave || hasThermals, sums[..count]);
            (now, before, after) = (sums[0], sums[1], sums[2]);
            now.Gusts += PlainGusts;

            // What drifts goes with the air near the ground at any height, or it would be torn.
            var near = LeftNearGround(direction);
            var aloft = now.Wind * (GroundWind.LeftAt(near, altitude) - near);
            (now.Wind, before.Wind, after.Wind) = (now.Wind * near, before.Wind * near, after.Wind * near);
            if (hasWave || hasThermals)
            {
                clouds = Rise(new MeanRain(year, _tables.Climate.RainAt(direction)).Times(now.Clouds) * MillimetresAnHour / Overcasts);
                foreach (ref readonly var over in _overrides.AsSpan())
                {
                    clouds += over.Precipitation is { } falls ? (Rise(falls * MillimetresAnHour / Overcasts) - clouds) * over.WeightAt(direction, _tables.Radius, time) : 0;
                }

                breeze *= wave * (1 - (Overcast * clouds));
                (now.Wind, before.Wind, after.Wind) = (now.Wind + breeze, before.Wind + breeze, after.Wind + breeze);
                thermals = hasThermals ? new ThermalAir(now.Wind, (sums[3].Wind * near) + breeze, (sums[4].Wind * near) + breeze, late, depth, _tables.Thermals * left) : default;
            }

            now.Wind += near < 1 ? aloft : default;
        }

        now.Gusts = Math.Min(1, now.Gusts);
        foreach (ref readonly var over in _overrides.AsSpan())
        {
            var weight = over.WeightAt(direction, _tables.Radius, time);
            now.Gusts += over.Gusts is { } gust ? (gust - now.Gusts) * weight : 0;
            if (over.Wind is { } wind)
            {
                wind = Level(wind, direction);
                free *= 1 - weight;
                now.Wind += (wind - now.Wind) * weight;
                before.Wind += (wind - before.Wind) * over.WeightAt(direction, _tables.Radius, old);
                after.Wind += (wind - after.Wind) * over.WeightAt(direction, _tables.Radius, next);
                if (hasThermals)
                {
                    thermals = thermals with
                    {
                        Wind = thermals.Wind + ((wind - thermals.Wind) * weight),
                        Old = thermals.Old + ((wind - thermals.Old) * over.WeightAt(direction, _tables.Radius, longOld)),
                        Next = thermals.Next + ((wind - thermals.Next) * over.WeightAt(direction, _tables.Radius, longNext)),
                    };
                }
            }
        }

        thermals = thermals with { Share = thermals.Share * (1 - clouds) };
        var mean = GroundWind.At(now.Wind, direction, altitude, ground, out var spread);
        if (wave != 0 && _tables.SlopeWinds > 0)
        {
            mean += SunWinds.UpSlope(direction, Math.Max(0, altitude), ground) * (wave * _tables.SlopeWinds * free * (1 - (Overcast * clouds)));
        }

        if (!isGusty)
        {
            return default(GustPatterns) with { Mean = mean };
        }

        // The weather's gusts, 0 to 1, as times those that open land makes by itself.
        spread *= left * _tables.Gustiness * (now.Gusts < PlainGusts ? now.Gusts / PlainGusts : 1 + ((GustiestTimes - 1) * (now.Gusts - PlainGusts) / (1 - PlainGusts)));
        return WindGusts.At(_tables.GustSeed, Math.Max(0, altitude), when.Gusts, GroundWind.CarriesAt(before.Wind, ground), GroundWind.CarriesAt(after.Wind, ground), mean, spread);
    }

    // How much of the weather's wind the ground leaves. Not of an Override's, which a game gives as it wants it, nor of what the sun moves.
    private double LeftNearGround(double3 direction) => _tables is { GroundDrag: > 0, Relief: { } relief } ? relief.LeavesAt(direction, _tables.GroundDrag) : 1;

    private static WeatherMoment MomentOf(double3 direction, UniverseTime time) => new(
        direction,
        Math.Sqrt((direction.X * direction.X) + (direction.Y * direction.Y)),
        DetMath.Asin(Math.Clamp(direction.Z, -1, 1)),
        DetMath.Atan2(direction.Y, direction.X) / (2 * Math.PI),
        time);

    // The wind of all systems at some instants, and at the first one the rest too, with rain if it is asked for.
    private void Blow(in WeatherMoment moment, ReadOnlySpan<UniverseTime> times, double3 prevailing, ReadOnlySpan<WeatherChance> chances, bool hasRain, Span<WeatherSum> sums)
    {
        var shares = 0.0;
        for (var kind = 0; kind < chances.Length; kind++)
        {
            shares += _tables.Rings[kind].Rains ? chances[kind].RainShare : 0;
        }

        var showers = 0.0;
        for (var kind = 0; kind < chances.Length; kind++)
        {
            var chance = chances[kind];
            var before = sums[0].Rain;
            _tables.Rings[kind].AddAll(moment, times, chance with { RainShare = !hasRain || shares <= 0 ? 0 : chance.RainShare / shares }, sums);
            showers += (sums[0].Rain - before) * _tables.Rings[kind].Showery;
        }

        foreach (ref var sum in sums)
        {
            sum.Wind = prevailing + (Level(sum.Wind, moment.Place) * _tables.Storminess);
        }

        ref var now = ref sums[0];
        (now.Warmer, now.Gusts) = (now.Warmer * _tables.Storminess, now.Gusts * _tables.Storminess);
        (now.Clouds, now.Showers) = (now.Rain, showers);
    }

    // What the Climate has of rain: this time of year's share, and metres a year.
    private readonly record struct MeanRain(double Year, double Metres)
    {
        // In metres a second.
        public double Times(double share) => share * Year * Metres / RainStage.Year;
    }

    /// <summary>All that doesn't change with the overrides.</summary>
    private sealed class Tables
    {
        public Tables(BodyMap map, in BodyRecipe body, WeatherRecipe weather)
        {
            ArgumentNullException.ThrowIfNull(map);
            var kinds = weather.Kinds;
            if (kinds.Count > MostKinds)
            {
                throw new ArgumentException($"The weather has {kinds.Count} Kinds and may have {MostKinds}.", nameof(weather));
            }

            for (var k = 0; k < kinds.Count; k++)
            {
                Check(kinds[k]);
                for (var other = 0; other < k; other++)
                {
                    if (kinds[other].Name == kinds[k].Name)
                    {
                        throw new ArgumentException($"Two of the weather's Kinds are called '{kinds[k].Name}': give each a name of its own.", nameof(weather));
                    }
                }
            }

            var nature = BodyNature.Of(body);
            Climate = new BodyClimate(map, body);
            Radius = body.Radius;
            Storminess = BodyRecipe.Within(nameof(weather), nameof(WeatherRecipe.Storminess), weather.Storminess, 0, 5);
            WindFactor = BodyRecipe.Within(nameof(weather), nameof(WeatherRecipe.WindFactor), weather.WindFactor, 0, 5);
            Gustiness = BodyRecipe.Within(nameof(weather), nameof(WeatherRecipe.Gustiness), weather.Gustiness, 0, 3);
            GustSeed = GustSeedOf(body.Seed);
            LightningSeed = body.Seed.Derive("lightning");
            ThermalSeed = body.Seed.Derive("thermals");
            Lightning = BodyRecipe.Within(nameof(weather), nameof(WeatherRecipe.Lightning), weather.Lightning, 0, 10);
            Sun = new WeatherSun(nature, weather.AroundStar, weather.Spin);
            DaySwing = BodyRecipe.Within(nameof(weather), nameof(WeatherRecipe.DaySwing), weather.DaySwing, 0, 3) * Sun.Strength;
            if (nature.Pressure < LeastAir)
            {
                return;
            }

            var ground = new WeatherGround(map, body, Climate, kinds, BodyRecipe.Within(nameof(weather), nameof(WeatherRecipe.RainSeasons), weather.RainSeasons, 0, 5), new GenContext(new GenScratch(0)));
            Ground = ground;
            Relief = new WindRelief(map, body, weather.Roughness, weather.Heating);
            Breezes = BodyRecipe.Within(nameof(weather), nameof(WeatherRecipe.Breezes), weather.Breezes, 0, 3);
            GroundDrag = BodyRecipe.Within(nameof(weather), nameof(WeatherRecipe.GroundDrag), weather.GroundDrag, 0, 3);
            SlopeWinds = BodyRecipe.Within(nameof(weather), nameof(WeatherRecipe.SlopeWinds), weather.SlopeWinds, 0, 3);
            Thermals = BodyRecipe.Within(nameof(weather), nameof(WeatherRecipe.Thermals), weather.Thermals, 0, 3);
            Coasts = Breezes > 0 && Sun.Strength > 0 ? SunWinds.Of(map, Radius) : null;
            var size = BodyRecipe.Within(nameof(weather), nameof(WeatherRecipe.Size), weather.Size, 0.01, 3);
            var belt = 90 / ground.Belts * (Math.PI / 180) * Radius / EarthsBelt;
            var seed = body.Seed.Derive("weather");
            Rings = new WeatherRings[kinds.Count];
            for (var k = 0; k < kinds.Count; k++)
            {
                Rings[k] = new WeatherRings(kinds[k], seed, Radius, kinds[k].FollowsBelts ? size * belt : size, ground.EastwardAt);
            }

            if (weather.Showers is { } showers && Array.Exists(Rings, rings => rings is { Rains: true, Showery: > 0 }))
            {
                Check(showers);
                Showers = new WeatherRings(showers, seed, Radius, 1, ground.EastwardAt);
                Crowding = BodyRecipe.Within(nameof(weather), nameof(showers.Crowding), showers.Crowding, 0.05, 0.5);
                ByTheHour = BodyRecipe.Within(nameof(weather), nameof(showers.ByTheHour), showers.ByTheHour, 0, 1.2) * Sun.HasDays;
            }
        }

        // Metres from one edge of a belt to the other.
        private static double EarthsBelt => 30 * (Math.PI / 180) * 6_371_000;

        public double Radius { get; }

        public double Storminess { get; }

        public double WindFactor { get; }

        public BodyClimate Climate { get; }

        // Null without air.
        public WeatherGround? Ground { get; }

        // Null where all rain is even.
        public WeatherRings? Showers { get; }

        public double Crowding { get; }

        public double ByTheHour { get; }

        public double Lightning { get; }

        public Seed LightningSeed { get; }

        public Seed ThermalSeed { get; }

        public double Breezes { get; }

        public double SlopeWinds { get; }

        public double GroundDrag { get; }

        public double Thermals { get; }

        // Null where no sea meets any land, or no day does.
        public SunWinds? Coasts { get; }

        public WeatherRings[] Rings { get; } = [];

        public double Gustiness { get; }

        public Seed GustSeed { get; }

        // Null without air.
        public WindRelief? Relief { get; }

        public WeatherSun Sun { get; }

        // What the recipe asks for times what the body has.
        public double DaySwing { get; }

        private static void Check(WeatherKind kind)
        {
            if (!(kind.Radius > 0 && kind.Life > 0 && kind.Spacing is >= 1 and <= 20 && kind.Wander >= 0
                && double.IsFinite(kind.Radius) && double.IsFinite(kind.Life) && double.IsFinite(kind.Steering) && double.IsFinite(kind.Wander)))
            {
                throw new ArgumentOutOfRangeException(nameof(kind), kind, $"'{kind.Name}' needs a Radius and a Life above 0, a Spacing of 1 to 20 and a finite Steering and Wander.");
            }
        }
    }
}
