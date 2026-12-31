using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>A flash of lightning that reaches the ground.</summary>
/// <param name="Direction">Where: the unit direction from the body's centre, in the body-fixed frame.</param>
/// <param name="Time">When.</param>
/// <param name="Strength">How strong against others, 0 to 1, even among them: for its light and thunder.</param>
[GameplayOutput]
public readonly record struct LightningStrike(double3 Direction, UniverseTime Time, double Strength);

/// <summary>Which strikes to list, for <see cref="BodyWeather.Strikes"/>: an area and a span of time.</summary>
/// <example>
/// <code>
/// // Each Tick, what struck within 20 km since the last one:
/// Span&lt;LightningStrike&gt; strikes = stackalloc LightningStrike[16];
/// var search = new LightningSearch { Direction = town, Radius = 20_000, From = before, To = clock.Now, Rate = clock.WarpRate };
/// var count = weather.Strikes(search, strikes, out var listedTo);    // listedTo is clock.Now unless 16 weren't enough
/// </code>
/// </example>
[GameplayOutput]
public readonly record struct LightningSearch
{
    /// <summary>The largest <see cref="Radius"/>, in metres.</summary>
    public const double MostRadius = 500_000;

    /// <summary>Creates a search that finds nothing yet.</summary>
    public LightningSearch()
    {
    }

    /// <summary>The unit direction of the area's middle.</summary>
    public double3 Direction { get; init; } = new(0, 0, 1);

    /// <summary>How far it reaches, in metres, up to <see cref="MostRadius"/>.</summary>
    public double Radius { get; init; } = 20_000;

    /// <summary>The first instant that counts.</summary>
    public UniverseTime From { get; init; }

    /// <summary>The first that no longer does, so spans that meet share no strike and miss none.</summary>
    public UniverseTime To { get; init; }

    /// <summary>Times as fast as the Ticks that Universe Time runs, <see cref="UniverseClock.WarpRate"/>. A storm passes sooner by it, and has as many
    /// times fewer strikes: so there are never more of them a second for who stands in it.</summary>
    public double Rate { get; init; } = 1;
}
