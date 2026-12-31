using CaelithasEngine.Core.Analysis;
using static CaelithasEngine.Procedural.Weather.WeatherCurves;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>Highs: wide dry systems with light winds that run round them the other way than round <see cref="Lows"/>, mild on their western
/// side and cool on their eastern. They bring no rain, and are why the wind isn't the same from one day to the next where no front comes, in the
/// trades too.</summary>
[Deterministic]
public sealed record Highs : WeatherKind
{
    // In radii: where the wind is strongest.
    private const double Calm = 0.4;

    /// <summary>Creates Earth's; change them with <c>with</c>.</summary>
    public Highs()
        : base("highs")
    {
        Radius = 1_500_000;
        Life = 5 * 86_400;
        Spacing = 1.8;
        Steering = 2.2;
        Wander = 3;
    }

    /// <summary>The strongest wind a mean high adds near the ground, in m/s.</summary>
    public double Wind { get; init; } = 9;

    /// <summary>How far its mild and cool side lie from the mean, in kelvin.</summary>
    public double Warmth { get; init; } = 4;

    /// <inheritdoc/>
    public override WeatherChance ComesTo(in WeatherPlace place) => new(0.6 + (0.4 * Rise((place.Belt - 0.4) / 0.8)));

    /// <inheritdoc/>
    [HotPath]
    public override WeatherEffect At(in WeatherSpot spot)
    {
        var (x, y) = (spot.East, spot.Poleward);
        var round = (0.4 + (1.2 * spot.Draw(0))) * 2 * Calm / ((x * x) + (y * y) + (Calm * Calm));

        // Round the middle, and a fifth as much out of it.
        return new WeatherEffect
        {
            East = Wind * round * (y + (0.2 * x)),
            Poleward = Wind * round * ((0.2 * y) - x),
            Warmer = -Warmth * round * x,
        };
    }
}
