namespace CaelithasEngine.Rendering;

/// <summary>
/// How the sun's shadows draw (<see cref="RenderingSettings.Shadows"/>): how many cascades, how large, how far and how
/// soft. Every quality fits its cascades to the first View and snaps them to whole texels, so they do not shimmer as
/// the camera moves; docs/design/rendering-scene.md#lighting gives the numbers' sources.
/// </summary>
/// <remarks>A software renderer, such as Mesa's lavapipe, draws <see cref="Minimal"/> at most.</remarks>
public enum ShadowQuality
{
    /// <summary>No shadows: every surface the sun faces is lit.</summary>
    Off,

    /// <summary>One 512² cascade to 100 m, 2 × 2 filtering: what a software renderer draws.</summary>
    Minimal,

    /// <summary>Three 1024² cascades to 250 m, 2 × 2 filtering; shadows keep still in the wind and follow the sun in coarser steps, and far Impostors cast plainer shapes.</summary>
    Low,

    /// <summary>Four 2048² cascades to 1 km, 3 × 3 filtering.</summary>
    Medium,

    /// <summary>Four 2048² cascades to 1 km, 5 × 5 filtering, and alpha-tested Detail Level 2 casters in the nearest.</summary>
    High,
}
