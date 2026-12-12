using Brutal.Numerics;

namespace CaelithasEngine.Rendering.Output;

/// <summary>A test pattern for an HDR calibration screen: two rectangles the final pass fills with absolute luminance, over the scene and the UI.</summary>
/// <remarks>
/// The levels skip the tonemapper, paper white and any shoulder, so a pixel of the pattern is exactly its nits on an
/// HDR display, as Microsoft's Xbox HDR calibration sample asks (research/hdr-calibration.md). A display shows nothing
/// brighter than its real peak, so an inner block at the player's peak setting on an outer block at 10,000 nits
/// disappears once the setting reaches the display's peak. In SDR both blocks clip to white. Set it with
/// <see cref="Renderer.CalibrationPattern"/>; <see cref="OutputColor.EncodeNits"/> is its CPU twin.
/// </remarks>
/// <param name="Outer">The outer block as (left, top, right, bottom), each a fraction of the window from its top left.</param>
/// <param name="OuterNits">The outer block's luminance in nits.</param>
/// <param name="Inner">The inner block, drawn over the outer one, in the same units.</param>
/// <param name="InnerNits">The inner block's luminance in nits.</param>
public readonly record struct CalibrationPattern(float4 Outer, float OuterNits, float4 Inner, float InnerNits);
