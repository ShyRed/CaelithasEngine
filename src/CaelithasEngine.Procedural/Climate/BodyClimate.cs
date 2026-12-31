using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Rails;

namespace CaelithasEngine.Procedural.Climate;

/// <summary>A finished body's Climate: its temperatures for any place, height and time of year, and its rain.</summary>
/// <remarks>
/// A day's mean, without weather. One wave a year: what a high tilt or a long ellipse adds to it is left out, and
/// <see cref="BodyRecipe.Check"/> says when that matters. Immutable, allocates nothing on a read, and any thread may ask.
/// </remarks>
/// <example>
/// <code>
/// var climate = new BodyClimate(body);
/// var season = BodyClimate.SeasonAt(orbit, clock.Now);        // from the Rails: no new Bake for another time
/// var kelvin = climate.At(direction, height: 1_200, season);
/// var isDesert = climate.RainAt(direction) &lt; 0.25;
/// </code>
/// </example>
[Deterministic]
[GameplayOutput]
public sealed class BodyClimate
{
    /// <summary>The coldest any place gets, in kelvin: about what empty space has.</summary>
    public const double Least = 3;

    // 0 °C in kelvin.
    internal const double Freezing = 273.15;

    private readonly BodyField _mean;
    private readonly BodyField _cosine;
    private readonly BodyField _sine;
    private readonly BodyField _rain;
    private readonly BodyField _runoff;
    private readonly double _lapse;

    /// <summary>The Climate of a body, from the finest map it has.</summary>
    /// <exception cref="InvalidOperationException">It has no map yet.</exception>
    public BodyClimate(BodyBake body)
        : this(
            (body ?? throw new ArgumentNullException(nameof(body))).Coarse ?? body.Shape
                ?? throw new InvalidOperationException("The body has no map yet: wait until its Shape is there."),
            body.Recipe)
    {
    }

    /// <summary>The Climate of a body.</summary>
    /// <param name="map">A map of it.</param>
    /// <param name="recipe">What it was made from, or what was asked for.</param>
    public BodyClimate(BodyMap map, in BodyRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(map);
        _mean = Field(ClimateStage.Temperature);
        _cosine = Field(ClimateStage.Cosine);
        _sine = Field(ClimateStage.Sine);
        _rain = Field(RainStage.Rain);
        _runoff = Field(RainStage.Runoff);
        _lapse = BodyNature.Of(recipe.Nearest(nameof(recipe))).Lapse;

        // Nobody asks it for a Node's range.
        BodyField Field(string layer) => new(map, layer, unfinished: false, isForSamples: true);
    }

    /// <summary>The time of year, as an angle in radians: 0 when the body is nearest to its star.</summary>
    /// <param name="aroundStar">The orbit round the star, <see cref="BodyOrbit.AroundStar"/>.</param>
    /// <param name="time">The instant.</param>
    public static double SeasonAt(in Orbit aroundStar, UniverseTime time) => aroundStar.MeanAnomalyAt(time);

    /// <summary>The temperature of ground or air, in kelvin.</summary>
    /// <param name="direction">The unit direction from the body's centre, in the body-fixed frame.</param>
    /// <param name="height">Metres above the sea's level; ground below the sea has the sea's surface temperature, height 0.</param>
    /// <param name="season">From <see cref="SeasonAt"/>.</param>
    public double At(double3 direction, double height, double season) => Math.Max(
        Least,
        MeanAt(direction, height) + (_cosine.Sample(direction, out _) * DetMath.Cos(season)) + (_sine.Sample(direction, out _) * DetMath.Sin(season)));

    /// <summary>The mean over a year, in kelvin.</summary>
    /// <param name="direction">The unit direction.</param>
    /// <param name="height">Metres above the sea's level.</param>
    public double MeanAt(double3 direction, double height) => Math.Max(Least, _mean.Sample(direction, out _) - (_lapse * height));

    /// <summary>The rain and snow of a year, in metres of water a year of 365.25 days: Earth's mean is about 1.</summary>
    /// <param name="direction">The unit direction.</param>
    public double RainAt(double3 direction) => _rain.Sample(direction, out _);

    /// <summary>What of the year's rain doesn't go back into the air but into rivers and ice, in metres of water a year of 365.25
    /// days. At sea it is what land would have there.</summary>
    /// <param name="direction">The unit direction.</param>
    public double RunoffAt(double3 direction) => _runoff.Sample(direction, out _);

    /// <summary>The most water that ground so warm gives to the air over a year, in metres a year of 365.25 days: what a lake
    /// loses, or wet ground. It goes with the degrees above freezing (Holdridge 1959), so frozen ground gives none.</summary>
    /// <param name="direction">The unit direction.</param>
    /// <param name="height">Metres above the sea's level.</param>
    public double EvaporationAt(double3 direction, double height)
    {
        var mean = _mean.Sample(direction, out _) - (_lapse * height) - Freezing;
        var (cosine, sine) = (_cosine.Sample(direction, out _), _sine.Sample(direction, out _));

        // As many times of year as the rain has: a place that thaws for a month still gives something.
        var sum = 0.0;
        for (var season = 0; season < Winds.Seasons; season++)
        {
            var phase = season * (2 * Math.PI / Winds.Seasons);
            sum += RainStage.DryingAt(mean + (cosine * DetMath.Cos(phase)) + (sine * DetMath.Sin(phase)));
        }

        return sum / Winds.Seasons;
    }

    /// <summary>How far the warmest and the coldest time of year lie from the mean, in kelvin.</summary>
    /// <param name="direction">The unit direction.</param>
    public double SwingAt(double3 direction)
    {
        var (cosine, sine) = (_cosine.Sample(direction, out _), _sine.Sample(direction, out _));
        return Math.Sqrt((cosine * cosine) + (sine * sine));
    }
}
