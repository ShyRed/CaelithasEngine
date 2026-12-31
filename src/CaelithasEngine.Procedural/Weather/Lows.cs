using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using static CaelithasEngine.Procedural.Weather.WeatherCurves;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>Lows of the middle latitudes with their fronts: air that runs round them, a wide band of rain ahead of the warm front, mild
/// air behind it, then the cold front with a narrow band, a sudden turn of the wind and cold air.</summary>
/// <remarks>
/// They come where the westerlies blow, and none at the equator or on a body with one belt of wind. Their size is Earth's: strongest wind
/// some 400 km from the middle, and nothing left of it at 1,500 km. A published radius of 500 to 600 km half way through their life counts only to where
/// pressure stops rising (Rudeva and Gulev 2007).
/// </remarks>
[Deterministic]
public sealed record Lows : WeatherKind
{
    // In radii: where the wind is strongest, half the width of the cold front, of its rain and of the warm front's rain.
    private const double Calm = 0.27;
    private const double FrontHalf = 0.035;
    private const double ColdRainHalf = 0.055;
    private const double WarmRainHalf = 0.14;

    /// <summary>Creates Earth's; change them with <c>with</c>.</summary>
    public Lows()
        : base("lows")
    {
        Radius = 1_500_000;
        Life = 4 * 86_400;
        Spacing = 1.5;
        Steering = 3;
        Showery = 0.15;
        Wander = 3;
    }

    /// <summary>The strongest wind a mean low adds near the ground, in m/s. Single ones have from two fifths of it to three fifths more.</summary>
    public double Wind { get; init; } = 15;

    /// <summary>How much the wind turns towards the equator as the cold front passes, in m/s.</summary>
    public double Shift { get; init; } = 8;

    /// <summary>How far mild and cold air lie from the mean, in kelvin.</summary>
    public double Warmth { get; init; } = 10;

    /// <inheritdoc/>
    public override WeatherChance ComesTo(in WeatherPlace place)
    {
        // Most amid the westerlies. Beyond them some come all the way to the pole.
        var away = (place.Belt - 1.6) / 0.75;
        var often = DetMath.Exp(-away * away);
        often = (away > 0 ? Math.Max(often, 0.35) : often) * Rise((place.Belt - 0.5) / 0.6) * Rise(place.Belts - 1);
        return new(often, often * (1 - DetMath.Exp(-place.Rain / 0.4)), often);
    }

    /// <inheritdoc/>
    [HotPath]
    public override WeatherEffect At(in WeatherSpot spot)
    {
        var strength = 0.4 + (1.2 * spot.Draw(0));

        // No two lie alike: each is turned by up to 30 degrees, and turns on as it grows old.
        var lean = (0.8 * (spot.Draw(1) - 0.5)) + (0.4 * (spot.Age - 0.5));
        var straight = 1 / Math.Sqrt(1 + (lean * lean));
        var (x, y) = ((spot.East + (lean * spot.Poleward)) * straight, (spot.Poleward - (lean * spot.East)) * straight);
        var south = Math.Max(0, -y);

        // Both fronts start at the middle. The cold one trails towards the equator and back to the west, the warm one runs ahead to
        // the east. How far a point lies behind the one and on the pole's side of the other:
        var ahead = x + (0.1 * south) + ((0.25 + (0.5 * spot.Draw(2))) * south * south);
        var beyond = y + (x > 0 ? (0.25 * x) + (0.3 * x * x) : 0);
        var onCold = Rise(south / 0.2);
        var onWarm = Rise(x / 0.15);
        var passed = 1 - Rise(0.5 + (ahead / (2 * FrontHalf)));
        var mild = 1 - Rise(0.5 + (beyond / 0.12));

        // Round the middle, and a third as much into it.
        var round = strength * 2 * Calm / ((x * x) + (y * y) + (Calm * Calm));
        var (hookX, hookY) = ((x + 0.05) / 0.28, (y - 0.08) / 0.28);
        var shift = Shift * strength * onCold * (0.5 - passed);
        return new WeatherEffect
        {
            Rain = strength * (((0.5 + spot.Draw(3)) * onCold * Hump((ahead + 0.02) / ColdRainHalf))
                + ((0.8 - (0.6 * spot.Draw(3))) * onWarm * Hump((beyond - 0.1) / WarmRainHalf))
                + (0.7 * Hump(Math.Sqrt((hookX * hookX) + (hookY * hookY))))),
            East = (Wind * round * (-spot.Poleward - (0.35 * spot.East))) - (0.5 * shift),
            Poleward = (Wind * round * (spot.East - (0.35 * spot.Poleward))) + shift,

            // Air from the equator is mild and air from the pole cold, and a front keeps the two apart.
            Warmer = Warmth * ((0.6 * strength * onCold * (((1 - passed) * mild) - passed)) + (0.5 * round * spot.East)),
            Gusts = strength * ((0.25 * Hump(((x * x) + (y * y)) / 0.5)) + (0.4 * onCold * Hump(ahead / 0.15))),
        };
    }
}
