namespace CaelithasEngine.Rendering;

/// <summary>
/// How an Atmosphere's clouds draw (<see cref="RenderingSettings.Clouds"/>), where its <see cref="Atmospheres.AtmosphereInstance.Clouds"/>
/// names a layer: docs/design/clouds-and-weather-look.md gives the costs.
/// </summary>
public enum CloudQuality
{
    /// <summary>No clouds: a clear sky.</summary>
    Off,

    /// <summary>
    /// The low layer from a baked 2D field of <see cref="High"/>'s own clouds, each column of them kept as the heights it
    /// starts and ends at, traced at half the Scene Target's size behind what the surfaces cover, with a smaller shadow map: the same
    /// clouds in the same places at a small share of <see cref="High"/>'s cost, for low presets.
    /// </summary>
    Flat,

    /// <summary>The volumetric low layer, marched at a third of the Scene Target's width and height, one pixel in 16 a Frame, with its own history.</summary>
    High,
}
