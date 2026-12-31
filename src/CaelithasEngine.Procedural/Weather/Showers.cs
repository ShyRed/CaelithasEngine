using CaelithasEngine.Core.Analysis;
using static CaelithasEngine.Procedural.Weather.WeatherCurves;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>The single showers that a wide area of rain is made of: some kilometres across, gone within the hour, most of them in the afternoon on land
/// and before dawn at sea.</summary>
/// <remarks>
/// <para>
/// Not a Kind of <see cref="WeatherRecipe.Kinds"/>: showers bring no rain of their own but share out what a Kind has in its area, as much of it as
/// <see cref="WeatherKind.Showery"/> says. They know nothing of the areas, so the mean stays the Climate's. They are as large under any
/// <see cref="WeatherRecipe.Size"/> and on any body.
/// </para>
/// <para>By the hour, from satellites and gauges: land has most from 15 to 18 h, often half as much again as in the mean and more, the sea from 4 to 8 h,
/// less than a quarter more (docs/research/procedural-weather-sources.md).</para>
/// </remarks>
[Deterministic]
public sealed record Showers : WeatherKind
{
    /// <summary>Creates Earth's; change them with <c>with</c>.</summary>
    public Showers()
        : base("showers")
    {
        Radius = 14_000;
        Life = 4_500;
        Spacing = 1.5;
        Wander = 2;
        FollowsBelts = false;
    }

    /// <summary>The share of them that is there at a time in the mean, 0.05 to 0.5: with fewer they are the heavier.</summary>
    public double Crowding { get; init; } = 0.4;

    /// <summary>Times how much more there are at their hour than in the mean, 0 to 1.2: 0 for as many at any hour.</summary>
    public double ByTheHour { get; init; } = 1;

    /// <inheritdoc/>
    public override WeatherChance ComesTo(in WeatherPlace place) => new(0, 1, 1);

    /// <inheritdoc/>
    [HotPath]
    public override WeatherEffect At(in WeatherSpot spot)
    {
        // A core with a softer rim, one side of it heavier, and no two of a size.
        var size = 0.55 + (0.45 * spot.Draw(3));
        var away = ((spot.East * spot.East) + (spot.Poleward * spot.Poleward)) / (size * size);
        var lean = 1 + (0.6 * ((spot.East * (spot.Draw(0) - 0.5)) + (spot.Poleward * (spot.Draw(1) - 0.5))) * 2);
        return new WeatherEffect { Rain = (0.3 + (1.4 * spot.Draw(2))) * lean * ((0.25 * Rise(1 - away)) + Rise((0.45 - away) / 0.35)) };
    }
}
