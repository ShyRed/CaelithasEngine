namespace CaelithasEngine.Universe.Atmospheres;

/// <summary>The Atmosphere seam: one Orbital Body's Atmosphere, a pure description every system reads.</summary>
/// <remarks>
/// Rendering builds its scattering tables from <see cref="Desc"/>, physics reads <see cref="Density"/> and audio the
/// speed of sound, so the horizon, the drag and the muffling agree. Implementations are pure and thread-safe; the
/// built-in one comes from the Atmosphere Generator in <c>CaelithasEngine.Procedural</c>. Wind arrives with weather.
/// </remarks>
public interface IAtmosphere
{
    /// <summary>The physical description, the same for the life of the Atmosphere.</summary>
    AtmosphereDesc Desc { get; }

    /// <summary>Air density at <paramref name="altitude"/> metres above the ground, in kg/m³.</summary>
    double Density(double altitude);
}
