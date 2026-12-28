using System.Text.Json.Serialization;
using CaelithasEngine.Rendering.Lights;

namespace CaelithasEngine.Rendering;

/// <summary>How many <see cref="LocalLight"/>s cast shadows, and how finely (<see cref="RenderingSettings.LocalShadows"/>).</summary>
/// <remarks>
/// A light that casts keeps a cube of six shadow maps. A light that stands still draws them once, and again only where
/// something near it changed; one that moves draws those in view every Frame. Which lights cast: the ones that light the
/// camera's surroundings most (docs/design/local-lights.md).
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<LocalShadowQuality>))]
public enum LocalShadowQuality
{
    /// <summary>Local lights cast no shadows.</summary>
    Off,

    /// <summary>One light, and only while it stands still; 512² a side, coarse casters, for integrated GPUs.</summary>
    Low,

    /// <summary>One light, 512² a side.</summary>
    Medium,

    /// <summary>Two lights, 512² a side.</summary>
    High,

    /// <summary>Four lights, 1024² a side, softer edges.</summary>
    Ultra,
}

// A LocalShadowQuality's numbers: how many lights cast, a face's side in texels, the filter's taps, whether only standing
// lights cast, how many faces draw a Frame at most, and whether casters draw their Caster Level, as in a cached cascade
// (cull.slang's cached mode), or the Detail Level of the nearest cascade's; and how long a shadow takes to fade in or out.
internal readonly record struct LocalShadowSettings(int Lights, int Size, int Taps, bool OnlyStanding, int Faces, bool CasterLevels, double FadeSeconds = 0.3)
{
    public static LocalShadowSettings Of(LocalShadowQuality quality, ShadowQuality sun, bool software) => (sun, software, quality) switch
    {
        (ShadowQuality.Off, _, _) or (_, true, _) or (_, _, LocalShadowQuality.Off) => default,
        (_, _, LocalShadowQuality.Low) => new LocalShadowSettings(1, 512, 1, OnlyStanding: true, Faces: 1, CasterLevels: true),
        (_, _, LocalShadowQuality.Medium) => new LocalShadowSettings(1, 512, 4, OnlyStanding: false, Faces: 6, CasterLevels: false),
        (_, _, LocalShadowQuality.High) => new LocalShadowSettings(2, 512, 4, OnlyStanding: false, LocalShadows.MostFaces, CasterLevels: false),
        _ => new LocalShadowSettings(LocalShadows.MostLights, 1024, 8, OnlyStanding: false, LocalShadows.MostFaces, CasterLevels: false),
    };
}
