using Brutal.Numerics;

namespace CaelithasEngine.Universe.Atmospheres;

/// <summary>The Atmosphere seam: one Orbital Body's Atmosphere, a pure description every system reads.</summary>
/// <remarks>
/// Rendering builds its scattering tables from <see cref="Desc"/>, physics reads <see cref="Density"/> and audio the
/// speed of sound, so the horizon, the drag and the muffling agree. Implementations are pure and thread-safe; the
/// built-in ones come from <c>CaelithasEngine.Procedural</c>: the Atmosphere Generator's, whose air is still, and
/// <c>WeatherAtmosphere</c>, which adds a body's weather to any other.
/// </remarks>
public interface IAtmosphere
{
    /// <summary>The physical description, the same for the life of the Atmosphere.</summary>
    AtmosphereDesc Desc { get; }

    /// <summary>Air density at <paramref name="altitude"/> metres above the ground, in kg/m³.</summary>
    double Density(double altitude);

    /// <summary>The wind at a place, in m/s in the body-fixed frame: where the air moves to. Still air unless the
    /// implementation has weather.</summary>
    /// <remarks>Gameplay Output: sails, wings, projectiles and sound read it. It allocates nothing.</remarks>
    /// <param name="direction">The unit direction from the body's centre, in the body-fixed frame.</param>
    /// <param name="altitude">Metres above the ground.</param>
    /// <param name="time">The instant.</param>
    double3 Wind(double3 direction, double altitude, UniverseTime time) => default;
}
