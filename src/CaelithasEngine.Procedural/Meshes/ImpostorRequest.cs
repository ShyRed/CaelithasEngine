using System.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Meshes;

/// <summary>Which directions an Impostor's views cover.</summary>
public enum ImpostorLayout
{
    /// <summary>The upper hemisphere only, for content standing on the ground and seen from above or level.</summary>
    HemiOctahedral,

    /// <summary>The whole sphere, for content often seen from below.</summary>
    Octahedral,
}

/// <summary>What the bake writes per texel, one texture per flag.</summary>
[Flags]
public enum ImpostorChannels
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>sRGB albedo with coverage in alpha.</summary>
    AlbedoCoverage = 1,

    /// <summary>Object-space normal with depth in alpha.</summary>
    NormalDepth = 2,

    /// <summary>Ambient occlusion.</summary>
    Occlusion = 4,
}

/// <summary>
/// Asks the renderer to bake an Octahedral Impostor of a mesh bundle: a grid of views on the GPU on first use, stored
/// in the Asset Cache under the bundle's key. Missing Impostors fall back to Level 3.
/// </summary>
/// <remarks>
/// The defaults are spike 1a's choice (docs/research/impostors.md, section 6): hemi-octahedral, 12 × 12 views in a
/// 2048-texel atlas, albedo with coverage and normal with depth, taking over from Level 3 at about 100 pixels of height
/// at 1080p. The bake frames the bundle's bounds; the pivot is where the Impostor's card turns.
/// </remarks>
/// <param name="Layout">Which directions the views cover.</param>
/// <param name="Views">Views along each side of the grid: 12 makes 144.</param>
/// <param name="AtlasSize">The atlas's side in texels.</param>
/// <param name="Channels">What each view stores.</param>
/// <param name="Pivot">Where the card turns, such as the base of a trunk.</param>
[VisualOutput]
public readonly record struct ImpostorRequest(ImpostorLayout Layout, int Views, int AtlasSize, ImpostorChannels Channels, Vector3 Pivot)
{
    /// <summary>
    /// The default <see cref="DetailLevel.SwitchScreenHeight"/> of Level 3 when an Impostor follows: 100 pixels at
    /// 1080p, where spike 1a's Impostor was as close to Level 0 as Level 3 was.
    /// </summary>
    public const float DefaultSwitchScreenHeight = 100f / 1080f;

    /// <summary>The default request for ground-bound content pivoting at <paramref name="pivot"/>.</summary>
    /// <param name="pivot">Where the card turns.</param>
    /// <returns>Hemi-octahedral, 12 × 12 views, 2048 texels, albedo with coverage and normal with depth.</returns>
    public static ImpostorRequest For(Vector3 pivot) =>
        new(ImpostorLayout.HemiOctahedral, 12, 2048, ImpostorChannels.AlbedoCoverage | ImpostorChannels.NormalDepth, pivot);
}
