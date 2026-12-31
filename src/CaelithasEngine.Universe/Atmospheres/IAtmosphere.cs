using Brutal.Numerics;

namespace CaelithasEngine.Universe.Atmospheres;

/// <summary>The Atmosphere seam: one Orbital Body's Atmosphere, a pure description every system reads.</summary>
/// <remarks>
/// Rendering builds its scattering tables from <see cref="Desc"/>, physics reads <see cref="Density"/> and audio the
/// speed of sound, so the horizon, the drag and the muffling agree. Implementations are pure and thread-safe; the
/// built-in ones come from <c>CaelithasEngine.Procedural</c>: the Atmosphere Generator's, whose air is still, and two that add
/// wind to any other: <c>WeatherAtmosphere</c>, a body's weather, and <c>SteadyWind</c>, one wind of the game's choice.
/// </remarks>
public interface IAtmosphere
{
    /// <summary>The physical description, the same for the life of the Atmosphere.</summary>
    AtmosphereDesc Desc { get; }

    /// <summary>Air density at <paramref name="altitude"/> metres above the ground, in kg/m³.</summary>
    double Density(double altitude);

    /// <summary>The wind at a place, with this second's gust, in m/s in the body-fixed frame: where the air moves to. Still
    /// air unless the implementation has one.</summary>
    /// <remarks>Gameplay Output: sails, wings, projectiles and sound read it. It allocates nothing.</remarks>
    /// <param name="direction">The unit direction from the body's centre, in the body-fixed frame.</param>
    /// <param name="altitude">Metres above the ground.</param>
    /// <param name="time">The instant: a <see cref="UniverseTime"/>, or with the gusts' own seconds where days are faster.</param>
    double3 Wind(double3 direction, double altitude, WindTime time) => default;

    /// <summary>The same wind over some minutes, without its gusts, for less: for a forecast, clouds or the trim of a sail.</summary>
    /// <param name="direction">The unit direction from the body's centre, in the body-fixed frame.</param>
    /// <param name="altitude">Metres above the ground.</param>
    /// <param name="time">The instant: a <see cref="UniverseTime"/>, or with the gusts' own seconds where days are faster.</param>
    double3 MeanWind(double3 direction, double altitude, WindTime time) => Wind(direction, altitude, time);
}
