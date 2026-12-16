namespace CaelithasEngine.Rendering;

/// <summary>
/// Multisample anti-aliasing of the Views (<see cref="RenderingSettings.Msaa"/>): how many depth and colour samples each
/// pixel of the Scene Target keeps while meshes, terrain and Impostors draw, resolved to one before the sky and post.
/// Cut-out leaves then cover a share of their pixel's samples by their alpha (alpha-to-coverage) instead of a dither.
/// </summary>
/// <remarks>A device that lacks a sample count draws the next lower one it has.</remarks>
public enum Msaa
{
    /// <summary>One sample: cut-outs dither.</summary>
    Off,

    /// <summary>Two samples per pixel.</summary>
    X2,

    /// <summary>Four samples per pixel, which every Vulkan device offers.</summary>
    X4,
}
