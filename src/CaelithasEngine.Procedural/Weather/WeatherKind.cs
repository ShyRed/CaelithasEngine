using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>A kind of Weather System a body can have, such as <see cref="Lows"/>: how large its systems are, how long they last,
/// where they come and what they do. A game derives its own.</summary>
/// <remarks>
/// <para>
/// The Kind only describes one system; <see cref="BodyWeather"/> does the rest. It spreads the systems evenly over the body and
/// over time, lets the prevailing wind carry them, and fades each one in and out in time and towards its edge. So a Kind can't make the
/// weather jump as long as <see cref="At"/> itself is smooth.
/// </para>
/// <para>
/// <b>It can't spoil the Climate either.</b> <see cref="WeatherEffect.Rain"/> is in units of its own: a place gets its Climate's rain over the
/// years, shared among the Kinds, at every latitude. Whatever a Kind adds to wind and temperature in the mean is taken away again.
/// </para>
/// <para>Both methods must be pure, as they run on any thread and must give the same bits everywhere: use <c>DetMath</c>. <see cref="At"/>
/// runs several times a read, so it allocates nothing.</para>
/// </remarks>
/// <example>
/// <code>
/// sealed record DustStorms() : WeatherKind("dust-storms")
/// {
///     public override WeatherChance ComesTo(in WeatherPlace place) => new(Systems: place.Rain &lt; 0.2 ? 0.3 : 0);
///     public override WeatherEffect At(in WeatherSpot spot) => new() { East = 12 * spot.Poleward, Gusts = 0.8 };
/// }
/// var weather = new BodyWeather(map, body, new WeatherRecipe { Kinds = [new DustStorms()] });
/// </code>
/// </example>
/// <param name="Name">Tells it from the body's other Kinds and picks its systems with the Seed: leaving another Kind out moves none of
/// these.</param>
public abstract record WeatherKind(string Name)
{
    /// <summary>How far a system reaches from its middle, in metres, where belts of wind are as wide as Earth's
    /// (<see cref="FollowsBelts"/>).</summary>
    public double Radius { get; init; } = 500_000;

    /// <summary>How long a system lasts from its first breath to its last, in seconds. It is at its strongest half way.</summary>
    public double Life { get; init; } = 2 * 86_400;

    /// <summary>How far neighbours are apart, in times their <see cref="Radius"/>, 1 to 20.</summary>
    public double Spacing { get; init; } = 2.6;

    /// <summary>How fast the systems travel, in times the prevailing wind near the ground at their latitude. What reaches high up is carried by the
    /// stronger wind there: <see cref="Lows"/> have 3, which gives them some 10 m/s.</summary>
    public double Steering { get; init; } = 1.6;

    /// <summary>How fast each may stray from that by itself, in m/s, to any side.</summary>
    public double Wander { get; init; } = 2;

    /// <summary>Whether <see cref="Radius"/> and <see cref="Life"/> shrink with the width of the body's belts of wind, as fronts do on a small
    /// or fast body. False for what is as large everywhere, such as a thunderstorm.</summary>
    public bool FollowsBelts { get; init; } = true;

    /// <summary>How much of its rain falls as single <see cref="Showers"/>, 0 to 1, and the rest evenly.</summary>
    public double Showery { get; init; }

    /// <summary>How often it comes to a place. Asked once for some thousand places when a <see cref="BodyWeather"/> is made.</summary>
    /// <param name="place">The place's Climate.</param>
    public abstract WeatherChance ComesTo(in WeatherPlace place);

    /// <summary>What one system does at a point of itself, at its full strength.</summary>
    /// <param name="spot">The point.</param>
    public abstract WeatherEffect At(in WeatherSpot spot);
}

/// <summary>The Climate of a place, for a <see cref="WeatherKind"/> to say how often it comes there.</summary>
public readonly record struct WeatherPlace
{
    /// <summary>The latitude, in radians.</summary>
    public double Latitude { get; init; }

    /// <summary>How many belts of wind lie between the equator and here: on Earth 1.5 is 45°, amid the westerlies.</summary>
    public double Belt { get; init; }

    /// <summary>How many belts the body has to a pole, 1 to 7: Earth 3. A body with one turns too slowly for fronts.</summary>
    public double Belts { get; init; }

    /// <summary>The year's mean temperature of the ground, in kelvin.</summary>
    public double Temperature { get; init; }

    /// <summary>The year's rain, in metres.</summary>
    public double Rain { get; init; }

    /// <summary>1 at sea, 0 on land.</summary>
    public double Sea { get; init; }
}

/// <summary>How often a <see cref="WeatherKind"/> comes to a place.</summary>
/// <param name="Systems">The share of its systems that are felt there, 0 to 1.</param>
/// <param name="Wet">The share that brings rain there, 0 to 1. With fewer it rains less often, but more at once: the year's rain stays the
/// Climate's.</param>
/// <param name="RainShare">How much of the place's rain comes with this Kind, against the others' shares: 0 for none.</param>
public readonly record struct WeatherChance(double Systems, double Wet = 0, double RainShare = 0);

/// <summary>A point of a Weather System.</summary>
/// <param name="East">How far east of its middle, in times its radius.</param>
/// <param name="Poleward">How far towards the nearer pole, in times its radius. So a Kind looks the same on both halves of a body, and air
/// round a low always runs from east to pole.</param>
/// <param name="Age">0 when it begins, 1 when it is gone.</param>
/// <param name="Seed">This system's own, for what differs from one to the next.</param>
public readonly record struct WeatherSpot(double East, double Poleward, double Age, Seed Seed)
{
    /// <summary>A number of this system's own, 0 to 1: the same at each of its points.</summary>
    /// <param name="index">Which.</param>
    [HotPath]
    public double Draw(ulong index) => Seed.At(index).ToUnitDouble();
}

/// <summary>What a Weather System does at one of its points. All 0 for nothing.</summary>
public readonly record struct WeatherEffect
{
    /// <summary>How much it rains against the Kind's other points, never below 0. The unit doesn't matter.</summary>
    public double Rain { get; init; }

    /// <summary>Wind it adds to the east, in m/s.</summary>
    public double East { get; init; }

    /// <summary>Wind it adds towards the nearer pole, in m/s.</summary>
    public double Poleward { get; init; }

    /// <summary>How much warmer it makes the air, in kelvin.</summary>
    public double Warmer { get; init; }

    /// <summary>How much more it gusts, 0 to 1.</summary>
    public double Gusts { get; init; }
}
