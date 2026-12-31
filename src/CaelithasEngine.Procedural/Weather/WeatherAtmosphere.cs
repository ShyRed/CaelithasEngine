using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>An Atmosphere whose air moves: another one's description and density with the wind of a <see cref="BodyWeather"/>.</summary>
/// <example>
/// <code>
/// IAtmosphere air = new WeatherAtmosphere(atmosphere, weather);
/// var push = air.Wind(direction, altitude: 12, clock.Now);    // m/s at the top of the mast
/// </code>
/// </example>
/// <param name="still">The Atmosphere, such as the Atmosphere Generator's.</param>
/// <param name="weather">Its weather.</param>
[GameplayOutput]
public sealed class WeatherAtmosphere(IAtmosphere still, BodyWeather weather) : IAtmosphere
{
    /// <summary>The weather its wind comes from.</summary>
    public BodyWeather Weather { get; } = weather ?? throw new ArgumentNullException(nameof(weather));

    /// <inheritdoc/>
    public AtmosphereDesc Desc { get; } = (still ?? throw new ArgumentNullException(nameof(still))).Desc;

    /// <inheritdoc/>
    public double Density(double altitude) => still.Density(altitude);

    /// <inheritdoc/>
    [HotPath]
    public double3 Wind(double3 direction, double altitude, UniverseTime time) => Weather.Air(direction, altitude, time).Wind;

    /// <inheritdoc/>
    [HotPath]
    public double3 MeanWind(double3 direction, double altitude, UniverseTime time) => Weather.MeanWind(direction, altitude, time);
}
