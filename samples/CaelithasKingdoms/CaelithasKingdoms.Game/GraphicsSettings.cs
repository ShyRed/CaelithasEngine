using System.Text.Json.Serialization;
using CaelithasEngine.Rendering;

namespace CaelithasKingdoms.Game;

/// <summary>The art style the morning draws in: a Shading Preset.</summary>
public enum Shading
{
    /// <summary><see cref="ShadingPreset.Photoreal"/>.</summary>
    Photoreal,

    /// <summary><see cref="ShadingPreset.Anime"/>.</summary>
    Anime,
}

/// <summary>
/// The Graphics Quality: how much the forest draws and how finely, from what the software renderer manages in CI to
/// a fast desktop GPU. Each sets several rendering settings and the forest's own density and reach at once
/// (<see cref="QualityLevel"/>).
/// </summary>
public enum GraphicsQuality
{
    /// <summary>Mesa's lavapipe in CI: a third of the forest within 400 m, one shadow cascade, no parallax.</summary>
    Lavapipe,

    /// <summary>A low-end GPU.</summary>
    Low,

    /// <summary>A mid-range GPU.</summary>
    Medium,

    /// <summary>The default, and the one the exit criterion is measured on.</summary>
    High,

    /// <summary>A fast GPU: the forest out to 3 km.</summary>
    Ultra,
}

/// <summary>The sample's graphics settings, read from the <c>KingdomsGraphics</c> section of the settings file.</summary>
public sealed record KingdomsGraphics
{
    /// <summary>The art style.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<Shading>))]
    public Shading Shading { get; init; } = Shading.Photoreal;

    /// <summary>The Graphics Quality.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<GraphicsQuality>))]
    public GraphicsQuality Quality { get; init; } = GraphicsQuality.High;

    /// <summary>
    /// The share of trees, shrubs and rocks the forest keeps, from 0 to 1, in place of the Quality's; null keeps the
    /// Quality's. The nightly counts the forest at full density on the software renderer's Quality with it.
    /// </summary>
    public double? Density { get; init; }
}

/// <summary>What one <see cref="GraphicsQuality"/> sets.</summary>
/// <param name="Shadows">The sun's shadows.</param>
/// <param name="Grass">How far grass draws.</param>
/// <param name="Occlusion">GTAO's quality.</param>
/// <param name="Msaa">Samples per pixel.</param>
/// <param name="ParallaxSteps">Parallax occlusion mapping's most steps.</param>
/// <param name="DetailBias">How much sooner meshes switch to coarser Detail Levels.</param>
/// <param name="Density">The share of trees, shrubs and rocks the forest keeps.</param>
/// <param name="Reach">How far from the player the forest is placed, in metres.</param>
public readonly record struct QualityLevel(
    ShadowQuality Shadows, ScatterQuality Grass, OcclusionQuality Occlusion, Msaa Msaa, int ParallaxSteps, float DetailBias, double Density, double Reach)
{
    /// <summary>The settings of <paramref name="quality"/>.</summary>
    public static QualityLevel Of(GraphicsQuality quality) => quality switch
    {
        GraphicsQuality.Lavapipe => new(ShadowQuality.Minimal, ScatterQuality.Low, OcclusionQuality.Low, Msaa.Off, 0, 1f, 0.35, 400),
        GraphicsQuality.Low => new(ShadowQuality.Low, ScatterQuality.Low, OcclusionQuality.Low, Msaa.Off, 8, 1f, 0.6, 1_000),
        GraphicsQuality.Medium => new(ShadowQuality.Medium, ScatterQuality.Medium, OcclusionQuality.Medium, Msaa.Off, 16, 0.5f, 0.8, 1_500),
        GraphicsQuality.Ultra => new(ShadowQuality.High, ScatterQuality.Ultra, OcclusionQuality.High, Msaa.X4, 32, -0.5f, 1, 3_000),
        _ => new(ShadowQuality.High, ScatterQuality.High, OcclusionQuality.High, Msaa.Off, 32, 0f, 1, 2_000),
    };

    /// <summary>The settings of <paramref name="graphics"/>'s Quality, with its density if it sets one.</summary>
    public static QualityLevel Of(KingdomsGraphics graphics)
    {
        ArgumentNullException.ThrowIfNull(graphics);
        var level = Of(graphics.Quality);
        return graphics.Density is { } density ? level with { Density = Math.Clamp(density, 0.01, 1) } : level;
    }

    /// <summary>These settings applied over <paramref name="settings"/>.</summary>
    public RenderingSettings Apply(RenderingSettings settings) => settings with
    {
        Shadows = Shadows,
        Scatter = Grass,
        AmbientOcclusion = Occlusion,
        Msaa = Msaa,
        ParallaxSteps = ParallaxSteps,
        DetailBias = DetailBias,
    };
}

// Source-generated JSON, so the settings stay trim and AOT safe.
[JsonSerializable(typeof(KingdomsGraphics))]
internal sealed partial class KingdomsGraphicsJson : JsonSerializerContext;
