using System.Collections.Immutable;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Rails;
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
/// Immutable. A read allocates nothing, and any thread may ask. Making one takes some 0.3 s on one thread for a map of 256² cells a face: do it once a body, on a worker,
/// never on the thread that draws. <see cref="With"/> is cheap.
/// </para>
/// <para>Not in it yet: the time of day, single showers, lightning, fog, and what valleys and ridges do to the wind.</para>
/// </remarks>
/// <example>
/// <code>
/// var weather = new BodyWeather(body.Bake!.Coarse!, body.Bake.Recipe);
/// var now = weather.At(direction, height: 350, clock.Now);
/// var isWet = now.Precipitation * 3.6e6 &gt; 0.2;                              // more than 0.2 mm an hour
/// var tomorrow = weather.At(direction, 350, clock.Now + 86_400_000_000);    // the forecast
/// var stormy = weather.With(storm);                                         // a WeatherOverride on top
/// </code>
/// </example>
[Deterministic]
[GameplayOutput]
public sealed class BodyWeather
{
    /// <summary>Goes up when the same body gets other weather.</summary>
    public const int Version = 1;

    /// <summary>The most Kinds a body has.</summary>
    public const int MostKinds = 16;

    // Bar. Mars has 0.006 and dust storms.
    private const double LeastAir = 0.001;

    // How steady the wind blows where no system adds anything, and metres of roughness of open ground: the logarithmic law is right up to
    // some hundred metres and good enough up to a kilometre, where the ground is no longer felt.
    private const double PlainGusts = 0.25;
    private const double Roughness = 0.05;
    private const double Measured = 10;
    private const double Unfelt = 1_000;

    // Snow turns to rain between these, in kelvin.
    private const double AllSnow = 273.15;
    private const double AllRain = 275.65;

    private readonly Tables _tables;
    private readonly ImmutableArray<WeatherOverride> _overrides;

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

    private BodyWeather(Tables tables, ImmutableArray<WeatherOverride> overrides) => (_tables, _overrides) = (tables, overrides);

    /// <summary>Whether the body has air for any weather.</summary>
    public bool HasAir => _tables.Ground is not null;

    /// <summary>What is laid over it.</summary>
    public ReadOnlySpan<WeatherOverride> Overrides => _overrides.AsSpan();

    /// <summary>The same weather with other overrides, in place of those it has; later ones go over earlier ones. It shares everything else, so it
    /// costs next to nothing.</summary>
    /// <param name="overrides">All that hold. None for the weather by itself.</param>
    public BodyWeather With(params ReadOnlySpan<WeatherOverride> overrides) => new(_tables, [.. overrides]);

    /// <summary>The weather at a place and time.</summary>
    /// <param name="direction">The unit direction from the body's centre, in the body-fixed frame.</param>
    /// <param name="height">Metres above the sea's level: higher is colder.</param>
    /// <param name="time">The instant, any.</param>
    [HotPath]
    public WeatherSample At(double3 direction, double height, UniverseTime time) => Read(direction, height, time, hasSystems: true);

    /// <summary>What the Climate says of a place at this time of year: the prevailing wind, the mean temperature and the year's rain spread over
    /// all of it. For a time so fast that single systems would flicker, and to compare with.</summary>
    /// <param name="direction">The unit direction.</param>
    /// <param name="height">Metres above the sea's level.</param>
    /// <param name="time">The instant.</param>
    [HotPath]
    public WeatherSample MeanAt(double3 direction, double height, UniverseTime time) => Read(direction, height, time, hasSystems: false);

    /// <summary>The wind alone, at any altitude, in m/s in the body-fixed frame: for less than <see cref="At"/> costs.</summary>
    /// <param name="direction">The unit direction.</param>
    /// <param name="altitude">Metres above the ground: none at 0, as at <see cref="At"/> at 10, half as much again at 200, and no more from
    /// 1,000 on.</param>
    /// <param name="time">The instant.</param>
    [HotPath]
    public double3 Wind(double3 direction, double altitude, UniverseTime time)
    {
        var sum = default(WeatherSum);
        if (_tables.Ground is { } ground)
        {
            var season = _tables.SeasonAt(time);
            Blow(ground, direction, DetMath.Cos(season), DetMath.Sin(season), time, hasSystems: true, isWindOnly: true, ref sum);
        }

        foreach (ref readonly var over in _overrides.AsSpan())
        {
            if (over.Wind is { } wind && over.WeightAt(direction, _tables.Radius, time) is > 0 and var weight)
            {
                sum.Wind += (Level(wind, direction) - sum.Wind) * weight;
            }
        }

        return sum.Wind * (DetMath.Log(1 + (Math.Clamp(altitude, 0, Unfelt) / Roughness)) * _tables.PerLog);
    }

    private static double3 Level(double3 wind, double3 direction) => wind - (direction * double3.Dot(wind, direction));

    private WeatherSample Read(double3 direction, double height, UniverseTime time, bool hasSystems)
    {
        var season = _tables.SeasonAt(time);
        var sum = new WeatherSum { Gusts = PlainGusts, Rain = hasSystems ? 0 : 1 };
        var temperature = _tables.Climate.At(direction, height, season);
        var rain = 0.0;
        if (_tables.Ground is { } ground)
        {
            Blow(ground, direction, DetMath.Cos(season), DetMath.Sin(season), time, hasSystems, isWindOnly: false, ref sum);
            temperature = Math.Max(BodyClimate.Least, temperature + sum.Warmer);
            rain = sum.Rain * _tables.Climate.RainAt(direction) / RainStage.Year;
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

    private void Blow(WeatherGround ground, double3 direction, double cosine, double sine, UniverseTime time, bool hasSystems, bool isWindOnly, ref WeatherSum sum)
    {
        Span<WeatherChance> chances = stackalloc WeatherChance[MostKinds];
        chances = chances[.._tables.Rings.Length];
        sum.Wind = ground.Read(direction, cosine, sine, chances) * _tables.WindFactor;
        if (!hasSystems)
        {
            return;
        }

        var shares = 0.0;
        for (var kind = 0; kind < chances.Length; kind++)
        {
            shares += _tables.Rings[kind].Rains ? chances[kind].RainShare : 0;
        }

        var added = default(WeatherSum);
        var moment = new WeatherMoment(
            direction,
            Math.Sqrt((direction.X * direction.X) + (direction.Y * direction.Y)),
            DetMath.Asin(Math.Clamp(direction.Z, -1, 1)),
            DetMath.Atan2(direction.Y, direction.X) / (2 * Math.PI),
            time);
        for (var kind = 0; kind < chances.Length; kind++)
        {
            var chance = chances[kind];
            _tables.Rings[kind].Add(moment, chance with { RainShare = isWindOnly || shares <= 0 ? 0 : chance.RainShare / shares }, ref added);
        }

        sum.Wind += Level(added.Wind, direction) * _tables.Storminess;
        sum.Warmer = added.Warmer * _tables.Storminess;
        sum.Gusts += added.Gusts * _tables.Storminess;
        sum.Rain = added.Rain;
    }

    /// <summary>All that doesn't change with the overrides.</summary>
    private sealed class Tables
    {
        private readonly Orbit? _around;
        private readonly long _year;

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
            _around = weather.AroundStar;
            _year = (long)(nature.Orbit.Year * 1e6);
            if (nature.Pressure < LeastAir)
            {
                return;
            }

            var ground = new WeatherGround(map, body, Climate, kinds, new GenContext(new GenScratch(0)));
            Ground = ground;
            var size = BodyRecipe.Within(nameof(weather), nameof(WeatherRecipe.Size), weather.Size, 0.01, 3);
            var belt = 90 / ground.Belts * (Math.PI / 180) * Radius / EarthsBelt;
            var seed = body.Seed.Derive("weather");
            Rings = new WeatherRings[kinds.Count];
            for (var k = 0; k < kinds.Count; k++)
            {
                Rings[k] = new WeatherRings(kinds[k], seed, Radius, kinds[k].FollowsBelts ? size * belt : size, ground.EastwardAt);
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

        public WeatherRings[] Rings { get; } = [];

        // 1 over the logarithm of the height at which wind is measured.
        public double PerLog { get; } = 1 / DetMath.Log(1 + (Measured / Roughness));

        public double SeasonAt(UniverseTime time) =>
            _around is { } orbit ? BodyClimate.SeasonAt(orbit, time) : time.PhaseOf(_year, UniverseTime.Epoch) * (2 * Math.PI / _year);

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
