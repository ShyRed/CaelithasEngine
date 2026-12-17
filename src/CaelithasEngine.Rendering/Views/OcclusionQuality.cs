namespace CaelithasEngine.Rendering;

/// <summary>
/// How finely the Views' ambient occlusion (GTAO) searches the depth around each point (<see cref="RenderingSettings.AmbientOcclusion"/>):
/// XeGTAO's presets, at half resolution. The same Frame's sky ambient reads it, so it darkens creases, contact shadows
/// and the space under leaves; docs/design/sky-ambient.md gives the costs.
/// </summary>
public enum OcclusionQuality
{
    /// <summary>No ambient occlusion: only materials' own occlusion and the forest canopy darken the sky's light.</summary>
    Off,

    /// <summary>One slice of two steps each way: 4 samples per texel.</summary>
    Low,

    /// <summary>Two slices of two steps each way: 8 samples per texel.</summary>
    Medium,

    /// <summary>Three slices of three steps each way: 18 samples per texel, XeGTAO's default.</summary>
    High,
}
