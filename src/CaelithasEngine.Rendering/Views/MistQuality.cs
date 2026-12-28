namespace CaelithasEngine.Rendering;

/// <summary>
/// How finely an Atmosphere's mist draws (<see cref="RenderingSettings.Mist"/>), where its
/// <see cref="Atmospheres.AtmosphereInstance.Mist"/> names a layer: docs/design/mist.md gives the costs.
/// </summary>
public enum MistQuality
{
    /// <summary>No mist, and no pass, image or pipeline for it.</summary>
    Off,

    /// <summary>A grid of 160 × 90 × 64 Froxels a View.</summary>
    Medium,

    /// <summary>A grid of 160 × 90 × 128 Froxels a View.</summary>
    High,
}
