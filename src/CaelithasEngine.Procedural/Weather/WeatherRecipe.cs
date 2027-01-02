using CaelithasEngine.Universe;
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

    /// <summary>Times how much the wind gusts, 0 to 3: 0 for none, which also takes a third off the price of <see cref="BodyWeather.Air(Brutal.Numerics.double3, double, CaelithasEngine.Universe.Atmospheres.WindTime)"/>.</summary>
    public double Gustiness { get; init; } = 1;

    /// <summary>How rough each Surface Class is to the wind, in metres, by its name (<see cref="WindGround.Roughness"/>); <c>open</c> for those that
    /// aren't named.</summary>
    public IReadOnlyDictionary<string, double> Roughness { get; init; } = DefaultRoughness;

    /// <summary>The roughness of the default Surface Classes, after Davenport's table; bare ground that isn't in it by the size of what lies there.</summary>
    public static IReadOnlyDictionary<string, double> DefaultRoughness { get; } = new Dictionary<string, double>
    {
        ["open"] = 0.03, ["sea"] = 0.0002, ["shallows"] = 0.0002, ["lake"] = 0.0002, ["water ice"] = 0.0005, ["ice"] = 0.001, ["snow"] = 0.001, ["salt flat"] = 0.0005, ["mud flat"] = 0.001,
        ["beach"] = 0.005, ["hot desert"] = 0.005, ["polar desert"] = 0.005, ["cold desert"] = 0.01, ["tundra"] = 0.02, ["steppe"] = 0.03, ["savanna"] = 0.1, ["woodland"] = 0.5,
        ["boreal forest"] = 1, ["temperate forest"] = 1, ["temperate rain forest"] = 1, ["tropical seasonal forest"] = 1, ["tropical rain forest"] = 1.5,
        ["sand"] = 0.003, ["ash"] = 0.005, ["regolith"] = 0.005, ["dry shore"] = 0.005, ["river bed"] = 0.005, ["river bank"] = 0.01, ["old lava"] = 0.02, ["lava"] = 0.03,
        ["scree"] = 0.03, ["wet scree"] = 0.03, ["ochre scree"] = 0.03, ["dry scree"] = 0.03, ["cold scree"] = 0.03, ["volcano scree"] = 0.03, ["lava scree"] = 0.03,
        ["rock"] = 0.1, ["wet rock"] = 0.1, ["ochre rock"] = 0.1, ["dry rock"] = 0.1, ["cold rock"] = 0.1, ["volcano rock"] = 0.1, ["lava rock"] = 0.1,
    }.AsReadOnly();

    /// <summary>Times how much the ground slows the air above it, not only the lowest metres, 0 to 3: 0 for the same weather's wind over land and sea.
    /// By the <see cref="Roughness"/> of the land some 150 km around, so a coast lies between the two.</summary>
    public double GroundDrag { get; init; } = 1;

    /// <summary>How well each Surface Class warms the air in the sun, by its name (<see cref="WindGround.Heats"/>); <c>open</c> for those that aren't named.</summary>
    public IReadOnlyDictionary<string, double> Heating { get; init; } = DefaultHeating;

    /// <summary>How well the default Surface Classes do: what the sun's heat leaves for the air after it has dried the ground.</summary>
    public static IReadOnlyDictionary<string, double> DefaultHeating { get; } = new Dictionary<string, double>
    {
        ["open"] = 0.7, ["sea"] = 0, ["shallows"] = 0, ["lake"] = 0, ["water ice"] = 0.05, ["ice"] = 0.05, ["snow"] = 0.05, ["salt flat"] = 0.5, ["mud flat"] = 0.3,
        ["beach"] = 0.8, ["hot desert"] = 1, ["polar desert"] = 0.7, ["cold desert"] = 0.9, ["tundra"] = 0.45, ["steppe"] = 0.8, ["savanna"] = 0.8, ["woodland"] = 0.6,
        ["boreal forest"] = 0.55, ["temperate forest"] = 0.5, ["temperate rain forest"] = 0.4, ["tropical seasonal forest"] = 0.5, ["tropical rain forest"] = 0.4,
        ["sand"] = 1, ["ash"] = 1, ["regolith"] = 1, ["dry shore"] = 0.9, ["river bed"] = 0.2, ["river bank"] = 0.5, ["old lava"] = 1, ["lava"] = 1,
        ["scree"] = 0.95, ["wet scree"] = 0.8, ["ochre scree"] = 1, ["dry scree"] = 1, ["cold scree"] = 0.9, ["volcano scree"] = 1, ["lava scree"] = 1,
        ["rock"] = 0.95, ["wet rock"] = 0.8, ["ochre rock"] = 1, ["dry rock"] = 1, ["cold rock"] = 0.9, ["volcano rock"] = 1, ["lava rock"] = 1,
    }.AsReadOnly();

    /// <summary>Times the breeze that blows off the sea by day and off the land by night, 0 to 3.</summary>
    public double Breezes { get; init; } = 1;

    /// <summary>Times the wind that blows up slopes by day and down by night, 0 to 3.</summary>
    public double SlopeWinds { get; init; } = 1;

    /// <summary>Times how fast thermals rise, 0 to 3. They cost some 1.5 µs a read, over sunlit land alone.</summary>
    public double Thermals { get; init; } = 1;

    /// <summary>The single showers in areas of rain; null for even rain in all of them, which costs less.</summary>
    public Showers? Showers { get; init; } = new();

    /// <summary>Times how often lightning strikes under showers, 0 to 10: 0 for never. What a strike does is the game's rule.</summary>
    public double Lightning { get; init; } = 1;

    /// <summary>Times how far the day's afternoon and night lie apart, 0 to 3: 0 for the day's mean at every hour, which costs less.</summary>
    public double DaySwing { get; init; } = 1;

    /// <summary>Times how far wet and dry seasons lie apart, 0 to 5: 0 for the same rain all the year. The year's rain stays, and no season has less than
    /// none. The Climate's own seasons are weaker than Earth's in the tropics.</summary>
    public double RainSeasons { get; init; } = 1;

    /// <summary>The orbit round the star that tells the season, <c>BodyOrbit.AroundStar</c>. Null for a year that starts at
    /// the Universe epoch, with the body nearest to its star.</summary>
    public Orbit? AroundStar { get; init; }

    /// <summary>How the body turns, which tells the hour: <c>BodyPlace.Spin</c>. Null for the day and tilt of the Recipe's <c>BodyOrbit</c>, with noon at
    /// the prime meridian at some hour that no sky knows.</summary>
    public Spin? Spin { get; init; }
}
