using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Ice on a body's water that no summer melts. Where it is thick enough it is the ground: creatures walk on its top, and plants, stones and colliders
/// take it for land. Elsewhere water stays open and carries nobody.</summary>
/// <remarks>
/// <para>
/// How thick it is comes from the Climate's year: what the cold time of year adds, by the root of its degree-days, less what the warm one melts. So the edge of
/// a polar sea's ice lies where a summer just melts what a winter made.
/// </para>
/// <para>Ice that comes and goes with the seasons isn't made: ground doesn't change with time.</para>
/// </remarks>
/// <example>
/// <code>
/// var arctic = recipe with { Ice = LastingIce.Natural };                                   // as the Climate has it
/// var risky = recipe with { Ice = LastingIce.Natural with { Thinnest = 0.05 } };           // carries a person, and hardly more: LiquidSample.LoadOn
/// var iceAge = recipe with { Ice = LastingIce.Natural with { Melt = 0.3 } };               // reaches far from the poles
/// </code>
/// </example>
public readonly record struct LastingIce : IRecipe
{
    // Metres by the root of a winter's degree-days: a windy lake without snow (docs/research/walking-on-ice.md).
    private const double Grows = 0.027;

    // And by each degree-day of thaw.
    private const double Melts = 0.006;

    private const double DaysInYear = 365.25;

    /// <summary>Creates the default, no ice; change it with <c>with</c>.</summary>
    public LastingIce()
    {
    }

    /// <summary>What the Climate gives.</summary>
    public static LastingIce Natural { get; } = new() { Growth = 1 };

    /// <summary>Times what the cold adds, 0 to 10: 0 for no ice, the default.</summary>
    public double Growth { get; init; }

    /// <summary>Times what the warmth melts, 0 to 100: with 0 ice lies wherever it ever freezes.</summary>
    public double Melt { get; init; } = 1;

    /// <summary>The thinnest ice that is ground, in metres, 0.01 to 10: 0.3 by default, which carries a loaded cart of three tons
    /// (<see cref="Universe.Surfaces.LiquidSample.LoadOn"/>). Where it would be thinner the water is open.</summary>
    public double Thinnest { get; init; } = 0.3;

    /// <summary>The thickest it gets, in metres, 0.01 to 100: 4 by default, as the warmth from below holds old sea ice at 2 to 4 m.</summary>
    public double Thickest { get; init; } = 4;

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Growth);
        writer.Write(Melt);
        writer.Write(Thinnest);
        writer.Write(Thickest);
    }

    internal LastingIce Nearest(string name) => this with
    {
        Growth = BodyRecipe.Within(name, nameof(Growth), Growth, 0, 10),
        Melt = BodyRecipe.Within(name, nameof(Melt), Melt, 0, 100),
        Thinnest = BodyRecipe.Within(name, nameof(Thinnest), Thinnest, 0.01, 10),
        Thickest = BodyRecipe.Within(name, nameof(Thickest), Thickest, 0.01, 100),
    };

    /// <summary>How thick it would be, in metres: under <see cref="Thinnest"/> it isn't there, and below 0 a summer melts more than a winter makes.</summary>
    /// <param name="mean">The year's mean, in degrees over the liquid's freezing point.</param>
    /// <param name="swing">How far the warmest time of year lies over the mean.</param>
    [Deterministic]
    internal double ThicknessAt(double mean, double swing)
    {
        // The year is one wave: how much of it lies over 0, as the area below it.
        var warm = 0.0;
        if (mean + swing > 0)
        {
            var part = swing > 0 ? Math.Clamp(mean / swing, -1, 1) : 1;
            var half = (Math.PI / 2) + DetMath.Asin(part);
            warm = DaysInYear / Math.PI * ((mean * half) + (swing * Math.Sqrt(Math.Max(0, 1 - (part * part)))));
        }

        var cold = Math.Max(0, warm - (DaysInYear * mean));
        return Math.Min(Thickest, (Growth * Grows * Math.Sqrt(cold)) - (Melt * Melts * warm));
    }
}
