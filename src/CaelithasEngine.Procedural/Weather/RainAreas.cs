using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using static CaelithasEngine.Procedural.Weather.WeatherCurves;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>Areas of rain without a front, from one to some hundred kilometres wide, as warm wet air has them: most of the tropics' rain, and what
/// falls elsewhere beside the <see cref="Lows"/>.</summary>
/// <remarks>Each is a long patch with thicker and thinner places, in which most of the rain falls as single <see cref="Showers"/>.</remarks>
[Deterministic]
public sealed record RainAreas : WeatherKind
{
    /// <summary>Creates Earth's; change them with <c>with</c>.</summary>
    public RainAreas()
        : base("rain-areas")
    {
        Radius = 600_000;
        Life = 86_400;
        Spacing = 1.4;
        Showery = 0.85;
    }

    /// <inheritdoc/>
    public override WeatherChance ComesTo(in WeatherPlace place)
    {
        var warm = Rise((place.Temperature - 268) / 30);
        var wet = 1 - DetMath.Exp(-place.Rain / 1.5);
        return new(wet, wet, 0.05 + (0.95 * warm * warm * warm));
    }

    /// <inheritdoc/>
    [HotPath]
    public override WeatherEffect At(in WeatherSpot spot)
    {
        // Along and across a patch that lies any way, is of any size, and has an outline that winds.
        var (cos, sin) = (spot.Draw(0) - 0.5, spot.Draw(1) - 0.5);
        var straight = 1 / Math.Sqrt((cos * cos) + (sin * sin) + 1e-12);
        (cos, sin) = (cos * straight, sin * straight);
        var size = 0.5 + (0.45 * spot.Draw(2));
        var along = (spot.East * cos) + (spot.Poleward * sin);
        var across = (spot.Poleward * cos) - (spot.East * sin);
        across = (across + (0.12 * DetMath.Sin((5 * along) + (7 * spot.Draw(3))))) / (0.45 + (0.4 * spot.Draw(4)));
        var body = Hump(Math.Sqrt((along * along) + (across * across)) / size);
        if (body == 0)
        {
            return default;
        }

        var phase = 9 * spot.Draw(5);
        var thick = 1 + (0.7 * DetMath.Sin((8 * along) + (4 * across) + phase) * DetMath.Sin((5 * across) - (5 * along) + (2 * phase)));
        return new WeatherEffect
        {
            Rain = Math.Max(0, (body * thick) - 0.1),
            East = 5 * body * spot.East,
            Poleward = 5 * body * spot.Poleward,
            Warmer = -2 * body,
            Gusts = 0.3 * body,
        };
    }
}
