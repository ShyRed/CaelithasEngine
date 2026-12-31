using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;
using static CaelithasEngine.Procedural.Weather.WeatherCurves;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>Weather that a game wants somewhere for a while, whatever would be there otherwise: an area, a time with ramps, and what to
/// set. Give it to <see cref="BodyWeather.With"/>.</summary>
/// <example>
/// <code>
/// // A spell's storm, 5 km wide, for ten minutes:
/// var storm = new WeatherOverride
/// {
///     Direction = tower, Radius = 5_000, Start = clock.Now, End = clock.Now + 600_000_000,
///     Precipitation = 20 / 3.6e6, Gusts = 1,
/// };
/// // Fair weather everywhere, for as long as the quest lasts:
/// var fair = new WeatherOverride { Radius = double.PositiveInfinity, Precipitation = 0 };
/// </code>
/// </example>
[Deterministic]
public readonly record struct WeatherOverride
{
    /// <summary>Creates one that sets nothing, for ever, over a kilometre.</summary>
    public WeatherOverride()
    {
    }

    /// <summary>The unit direction of its middle, in the body-fixed frame.</summary>
    public double3 Direction { get; init; } = new(0, 0, 1);

    /// <summary>How far it reaches, in metres along the ground. Infinite for the whole body.</summary>
    public double Radius { get; init; } = 1_000;

    /// <summary>The share of <see cref="Radius"/> over which it fades out at its edge, 0 to 1. With 0 the weather jumps there.</summary>
    public double Edge { get; init; } = 0.4;

    /// <summary>When it begins to be felt.</summary>
    public UniverseTime Start { get; init; } = new(long.MinValue / 2);

    /// <summary>When it is gone.</summary>
    public UniverseTime End { get; init; } = new(long.MaxValue / 2);

    /// <summary>Seconds from <see cref="Start"/> until it is there in full. With 0 the weather jumps.</summary>
    public double RampIn { get; init; } = 60;

    /// <summary>Seconds before <see cref="End"/> from which on it fades.</summary>
    public double RampOut { get; init; } = 60;

    /// <summary>The wind it brings, m/s in the body-fixed frame. Null leaves the wind alone.</summary>
    public double3? Wind { get; init; }

    /// <summary>The gusts it brings, 0 to 1. Null leaves them alone.</summary>
    public double? Gusts { get; init; }

    /// <summary>The rain or snow it brings, in metres of water a second. Null leaves it alone.</summary>
    public double? Precipitation { get; init; }

    /// <summary>The temperature it brings, in kelvin. Null leaves it alone.</summary>
    public double? Temperature { get; init; }

    /// <summary>The lightning it brings, in strikes to the ground for each square kilometre and minute: a violent storm on Earth has 0.02, and more than 3
    /// count as 3. It needs no rain. Null leaves what the showers bring, or none where <see cref="Precipitation"/> is 0.</summary>
    public double? Lightning { get; init; }

    /// <summary><see cref="Lightning"/>, or none from a sky that it clears.</summary>
    internal double? Strikes => Lightning ?? (Precipitation <= 0 ? 0 : null);

    /// <summary>How much of it there is at a place and time, 0 to 1.</summary>
    /// <param name="direction">The unit direction.</param>
    /// <param name="radius">The body's radius, in metres.</param>
    /// <param name="time">The instant.</param>
    [HotPath]
    internal double WeightAt(double3 direction, double radius, UniverseTime time)
    {
        if (time <= Start || time >= End)
        {
            return 0;
        }

        // The chord, which is as good as the arc for all but the largest.
        var away = direction - Direction;
        var metres = double.IsPositiveInfinity(Radius) ? 0 : Math.Sqrt(double3.Dot(away, away)) * radius;
        if (metres >= Radius)
        {
            return 0;
        }

        var edge = Radius * Edge;
        var near = edge > 0 && double.IsFinite(edge) ? Rise((Radius - metres) / edge) : 1;
        return near * Ramp(time - Start, RampIn) * Ramp(End - time, RampOut);

        static double Ramp(long microseconds, double seconds) => seconds > 0 ? Rise(microseconds / (seconds * UniverseTime.MicrosecondsPerSecond)) : 1;
    }
}
