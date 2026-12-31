using CaelithasEngine.Universe.Rails;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>What a body's weather is made from besides its Climate. The defaults are Earth's.</summary>
/// <remarks>It isn't part of the <c>BodyRecipe</c>: the same baked body may have any weather, or none.</remarks>
/// <example>
/// <code>
/// var calm = new WeatherRecipe { Storminess = 0.5 };
/// var quick = new WeatherRecipe { Size = 0.25 };                     // a front about once a day instead of every few
/// var steady = new WeatherRecipe { Kinds = [] };                     // the prevailing wind, and never any rain
/// var noFronts = new WeatherRecipe { Kinds = [new Highs(), new RainAreas()] };    // the same rain over the year, without fronts
/// </code>
/// </example>
public sealed record WeatherRecipe
{
    /// <summary>The Kinds of Weather System the body has, each with a name of its own. Rain falls only where one of them brings some: with
    /// <see cref="Lows"/> alone the equator stays dry.</summary>
    public IReadOnlyList<WeatherKind> Kinds { get; init; } = [new Lows(), new Highs(), new RainAreas()];

    /// <summary>Times what systems do to wind and temperature, 0 to 5. Rain stays the Climate's.</summary>
    public double Storminess { get; init; } = 1;

    /// <summary>Times the prevailing wind, 0 to 5. The systems travel as before.</summary>
    public double WindFactor { get; init; } = 1;

    /// <summary>Times how large systems are and how long they last, 0.01 to 3. The wind and their speed stay, so smaller ones follow each other
    /// sooner.</summary>
    /// <remarks>A read costs the same at any size. The smallest takes about a fifth more time to make, as it has thousands of rings.</remarks>
    public double Size { get; init; } = 1;

    /// <summary>The orbit round the star that tells the season, <c>BodyOrbit.AroundStar</c>. Null for a year that starts at
    /// the Universe epoch, with the body nearest to its star.</summary>
    public Orbit? AroundStar { get; init; }
}
