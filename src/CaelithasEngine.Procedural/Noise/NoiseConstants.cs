using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Noise;

/// <summary>
/// The numbers the noise functions and their shader copy share. This class is the source of truth:
/// <c>engine/shaders/noise-constants.slang</c> in Rendering states each one by hand, and a test compares every value
/// bit for bit, by name.
/// </summary>
/// <remarks>
/// Bump <see cref="Version"/> in the same change as anything that alters a noise function's output, on either side.
/// The parity probe reads it back from the shader, so a stale shader copy fails the probe at once.
/// </remarks>
[Deterministic]
public static class NoiseConstants
{
    /// <summary>The version of every noise function's output, CPU and GPU alike.</summary>
    public const uint Version = 1;

    /// <summary><c>pcg3d</c> and <c>pcg4d</c>'s LCG multiplier (Jarzynski and Olano, MIT, restated).</summary>
    public const uint PcgMultiplier = 1664525u;

    /// <summary><c>pcg3d</c> and <c>pcg4d</c>'s LCG increment.</summary>
    public const uint PcgIncrement = 1013904223u;

    /// <summary>The xorshift between <c>pcg3d</c>'s two mixing rounds.</summary>
    public const int PcgShift = 16;

    /// <summary>Gradient noise picks one of 16 gradient slots from the hash's top bits: <c>hash &gt;&gt; 28</c>.</summary>
    public const int GradientSlotShift = 28;

    /// <summary>A hash word becomes a fraction in [0, 1) from its top 24 bits: <c>(hash &gt;&gt; 8) · 2^-24</c>, exact in float.</summary>
    public const int UnitShift = 8;

    /// <summary>2^-24, the scale of <see cref="UnitShift"/>'s fraction.</summary>
    public const float UnitScale = 5.9604644775390625e-8f;

    /// <summary>The quintic fade <c>t³(t(6t − 15) + 10)</c>: its first coefficient.</summary>
    public const float FadeA = 6f;

    /// <summary>The fade's second coefficient.</summary>
    public const float FadeB = 15f;

    /// <summary>The fade's third coefficient.</summary>
    public const float FadeC = 10f;

    /// <summary>The fade's slope <c>30 (t(t − 1))²</c>: its coefficient.</summary>
    public const float FadeSlope = 30f;

    /// <summary>Worley noise's starting squared distance: more than any feature point of its 3 × 3 × 3 scan can be (12).</summary>
    public const float WorleyFar = 16f;

    /// <summary>The most octaves a shader's fBm takes.</summary>
    public const int MaxOctaves = 16;

    /// <summary>The 12 edge gradients, the first four repeated to fill 16 slots, as x, y and z.</summary>
    public static ReadOnlySpan<sbyte> Gradients =>
    [
        1, 1, 0, -1, 1, 0, 1, -1, 0, -1, -1, 0,
        1, 0, 1, -1, 0, 1, 1, 0, -1, -1, 0, -1,
        0, 1, 1, 0, -1, 1, 0, 1, -1, 0, -1, -1,
        1, 1, 0, -1, 1, 0, 1, -1, 0, -1, -1, 0,
    ];
}
