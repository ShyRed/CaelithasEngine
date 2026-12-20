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
    /// A flat layer at the low layer's height, drawn in the sky composite from a baked field of the same noise, with its
    /// shadows on the ground: the Low and Medium presets' clouds, at a small share of <see cref="High"/>'s cost.
    /// </summary>
    Flat,

    /// <summary>The volumetric low layer, marched at a third of the Scene Target's width and height, one pixel in 16 a Frame, with its own history.</summary>
    High,
}
