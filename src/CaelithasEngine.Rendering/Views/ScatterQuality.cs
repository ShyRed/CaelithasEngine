using Brutal.Numerics;

namespace CaelithasEngine.Rendering;

/// <summary>
/// How far the GPU Scatter's instances, such as grass, draw (<see cref="RenderingSettings.Scatter"/>). Each keeps every
/// instance out to a near distance, then halves them as the distance doubles, widening the ones left so the ground
/// stays covered, and keeps none past a far distance, where they sink into the ground first.
/// </summary>
public enum ScatterQuality
{
    /// <summary>Every instance to 8 m, none past 40 m.</summary>
    Low,

    /// <summary>Every instance to 12 m, none past 60 m.</summary>
    Medium,

    /// <summary>Every instance to 15 m, none past 100 m.</summary>
    High,

    /// <summary>Every instance to 20 m, none past 130 m.</summary>
    Ultra,
}

// instances.slang's ViewConstants.scatter for a ScatterQuality: the distance that keeps every instance, the distance
// that keeps none, and the widest a far instance grows. docs/research/grass-rendering.md gives the numbers' sources;
// Low's and Medium's far distances are the budget's Quality table (docs/research/visual-foundation-budget.md).
internal static class ScatterDistances
{
    public const float MaxWiden = 2.5f;

    public static float4 Of(ScatterQuality quality) => quality switch
    {
        ScatterQuality.Low => new float4(8, 40, MaxWiden, 0),
        ScatterQuality.Medium => new float4(12, 60, MaxWiden, 0),
        ScatterQuality.Ultra => new float4(20, 130, MaxWiden, 0),
        _ => new float4(15, 100, MaxWiden, 0),
    };
}
