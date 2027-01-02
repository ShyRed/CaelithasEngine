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

    /// <summary>A low-end GPU, such as an integrated one: drawn at half the output's size, grass to 40 m, no GTAO.</summary>
    Low,

    /// <summary>A mid-range GPU: drawn at 67% of the output's size, grass to 60 m.</summary>
    Medium,

    /// <summary>The one the exit criterion is measured on: drawn at 67% of the output's size, grass to 100 m.</summary>
    High,

    /// <summary>A fast GPU: drawn at the output's size, the forest out to 3 km.</summary>
    Ultra,
}

/// <summary>The sample's graphics settings, read from the <c>KingdomsGraphics</c> section of the settings file.</summary>
public sealed record KingdomsGraphics
{
    /// <summary>The art style.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<Shading>))]
    public Shading Shading { get; init; } = Shading.Photoreal;

    /// <summary>The Graphics Quality the player chose; null, the default, for the one that fits their GPU, picked at every start and never saved.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<GraphicsQuality>))]
    public GraphicsQuality? Quality { get; init; }

    /// <summary>
    /// The share of trees, shrubs and rocks the forest keeps, from 0 to 1, in place of the Quality's; null keeps the
    /// Quality's. The nightly counts the forest at full density on the software renderer's Quality with it.
    /// </summary>
    public double? Density { get; init; }

    /// <summary>Whether TAA is on, in place of the Quality's; null keeps the Quality's. Captures compare it off and on.</summary>
    public bool? TemporalAa { get; init; }

    /// <summary>The Render Scale, from 0.5 to 1, in place of the Quality's; null keeps the Quality's. Measuring runs compare scales with it.</summary>
    public float? RenderScale { get; init; }

    /// <summary>How much the upscale is sharpened, from 0 to 1, in place of the Quality's; null keeps the Quality's.</summary>
    public float? Sharpness { get; init; }

    /// <summary>The finest Detail Level of buildings, 0 to 3, in place of the Quality's; null keeps the Quality's. Captures compare levels with it.</summary>
    public int? BuildingLevel { get; init; }

    /// <summary>The finest Detail Level of people, 0 to 3, in place of the Quality's, or 4 to draw none; null keeps the Quality's. Captures compare levels with it, and a measurement what people cost.</summary>
    public int? PersonLevel { get; init; }

    /// <summary>How much sooner the player's own figure switches to coarser Detail Levels than the rest, below 0 later, in place of the Quality's; null leaves it to that.</summary>
    public float? FigureBias { get; init; }
}

/// <summary>
/// What one <see cref="GraphicsQuality"/> sets: the Quality table, from the budget research's visual target and cost per
/// preset (docs/research/visual-foundation-budget.md, docs/design/sample-game.md).
/// </summary>
/// <param name="Shadows">The sun's shadows.</param>
/// <param name="Grass">How far grass draws.</param>
/// <param name="Occlusion">GTAO's quality.</param>
/// <param name="TemporalAa">Whether TAA smooths edges and leaves over Frames; MSAA is off while it is on.</param>
/// <param name="RenderScale">The share of the output's width and height the Views draw at while TAA is on, which TAA then upscales.</param>
/// <param name="Sharpness">How much the upscale is sharpened, 0 to 1, while TAA is on; null for the Render Scale's own rule.</param>
/// <param name="Msaa">Samples per pixel.</param>
/// <param name="ParallaxSteps">Parallax occlusion mapping's most steps.</param>
/// <param name="DetailBias">How much sooner meshes switch to coarser Detail Levels.</param>
/// <param name="Density">The share of trees, shrubs and rocks the forest keeps.</param>
/// <param name="Reach">How far from the player the forest is placed, in metres.</param>
/// <param name="Clouds">How the clouds draw: the volumetric layer at High and Ultra, the flat one at Low and Medium, none on lavapipe.</param>
/// <param name="TerrainGrid">How finely the ground's Nodes are drawn: half at Low alone, for an integrated GPU.</param>
/// <param name="OrbitReach">How much farther the ground's fine levels reach from space: at High and Ultra, where small craters and rivers show from there.</param>
/// <param name="PlainImpostors">Whether far trees show the nearest of their baked views alone: at Low alone, for the same GPU.</param>
/// <param name="FarDetailBias">How much sooner still they switch past Detail Level 0, which near trees keep: at Low alone.</param>
/// <param name="Mantle">Whether tall shrubs and young beeches close the forest's edge: not at Low, whose GPU has no time left for them, nor on lavapipe.</param>
/// <param name="Mist">How finely the mist with light shafts draws: at Ultra alone.</param>
/// <param name="HexTiling">Whether bare ground is read through hexagons, so that its textures' repeat doesn't show: not at Low, where patches of colour take its place, nor on lavapipe.</param>
/// <param name="FineLight">Whether steep ground is lit twice as finely as it is drawn: not at Low, whose GPU has no time left for it, nor on lavapipe.</param>
/// <param name="BuildingLevel">The finest Detail Level of buildings on the GPU: 1 at Low and on lavapipe, which saves about half their memory; 0 leaves none out.</param>
/// <param name="LocalShadows">How many torches and fires cast shadows: at Low one that stands, at Ultra four.</param>
/// <param name="Stones">How far stones lie on other worlds' ground: none of the small ones at Low, whose GPU has no time left for them, and none on lavapipe.</param>
/// <param name="Effects">How many particles of dust, sparks and the like draw, and how finely.</param>
/// <param name="SwingHeight">How small on the screen, as a share of its height, an animal is whose mane and tail no longer swing (ChainPlan.SwitchScreenHeight): 25 m off for a horse at High, half as far at Low.</param>
/// <param name="PersonLevel">The finest Detail Level of people on the GPU: 1 at Low and on lavapipe, 8,000 triangles in place of 20,000.</param>
/// <param name="FigureBias">How much sooner the player's own figure switches to coarser Detail Levels than the rest, below 0 later (<c>MeshInstance.DetailBias</c>): at Low, which else takes its eyes and brows from 3 to 4 m on.</param>
/// <param name="ClearWater">How one sees into the water: bent by its ripples; at Low straight through, without a copy of the picture; not on lavapipe.</param>
public readonly record struct QualityLevel(
    ShadowQuality Shadows,
    ScatterQuality Grass,
    OcclusionQuality Occlusion,
    bool TemporalAa,
    float RenderScale,
    float? Sharpness,
    Msaa Msaa,
    int ParallaxSteps,
    float DetailBias,
    double Density,
    double Reach,
    CloudQuality Clouds = CloudQuality.High,
    TerrainGrid TerrainGrid = TerrainGrid.Full,
    bool PlainImpostors = false,
    float FarDetailBias = 0,
    bool Mantle = true,
    MistQuality Mist = MistQuality.Off,
    bool HexTiling = true,
    bool FineLight = true,
    int BuildingLevel = 0,
    LocalShadowQuality LocalShadows = LocalShadowQuality.High,
    StoneQuality Stones = default,
    EffectQuality Effects = EffectQuality.High,
    double OrbitReach = 1,
    int PersonLevel = 0,
    float FigureBias = 0,
    float SwingHeight = 0.05f,
    ClearWater ClearWater = ClearWater.Bent)
{
    /// <summary>The settings of <paramref name="quality"/>.</summary>
    /// <remarks>
    /// No Quality sets the sharpness: the Render Scale's own rule applies (RenderingSettings.Sharpness), 0.5 from 67% down
    /// and 0.25 at 100%, so a Render Scale from the settings file sharpens as its scale asks. Cascades
    /// stay the Shadow Quality's: fewer than the budget's 3 at Medium would move more casters into the cascade drawn every
    /// Frame, which costs more here (docs/plans/nature-results-baseline.md).
    /// </remarks>
    public static QualityLevel Of(GraphicsQuality quality) => quality switch
    {
        GraphicsQuality.Lavapipe => new(ShadowQuality.Minimal, ScatterQuality.Low, OcclusionQuality.Low, false, 1f, null, Msaa.Off, 0, 1f, 0.35, 400, CloudQuality.Off, Mantle: false, HexTiling: false, FineLight: false, BuildingLevel: 1, Effects: EffectQuality.Low, PersonLevel: 1, SwingHeight: 0.1f, ClearWater: ClearWater.Off),
        GraphicsQuality.Low => new(ShadowQuality.Low, ScatterQuality.Low, OcclusionQuality.Off, true, 0.5f, null, Msaa.Off, 8, 1f, 0.6, 1_000, CloudQuality.Flat, TerrainGrid.Half, PlainImpostors: true, FarDetailBias: 1, Mantle: false, HexTiling: false, FineLight: false, BuildingLevel: 1, LocalShadows: LocalShadowQuality.Low, Stones: new(300, 0.35, 0.012f), Effects: EffectQuality.Low, PersonLevel: 1, FigureBias: -1, SwingHeight: 0.1f, ClearWater: ClearWater.Blended),
        GraphicsQuality.Medium => new(ShadowQuality.Medium, ScatterQuality.Medium, OcclusionQuality.Medium, true, 0.67f, null, Msaa.Off, 16, 0.5f, 0.8, 1_500, CloudQuality.Flat, LocalShadows: LocalShadowQuality.Medium, Stones: new(450, 0, 0.007f), Effects: EffectQuality.Medium),
        GraphicsQuality.Ultra => new(ShadowQuality.High, ScatterQuality.Ultra, OcclusionQuality.High, true, 1f, null, Msaa.X4, 32, -0.5f, 1, 3_000, Mist: MistQuality.High, LocalShadows: LocalShadowQuality.Ultra, Stones: new(900, 0, 0.003f), Effects: EffectQuality.Ultra, OrbitReach: 4, SwingHeight: 0.03f),
        _ => new(ShadowQuality.High, ScatterQuality.High, OcclusionQuality.High, true, 0.67f, null, Msaa.Off, 32, 0f, 1, 2_000, Stones: new(600, 0, 0.0045f), OrbitReach: 4),
    };

    /// <summary>The settings of <paramref name="graphics"/>'s Quality, with its density, TAA, Render Scale and sharpness if it sets them; High's where it names no Quality.</summary>
    public static QualityLevel Of(KingdomsGraphics graphics)
    {
        ArgumentNullException.ThrowIfNull(graphics);
        var level = Of(graphics.Quality ?? GraphicsQuality.High);
        // Soft mist works against Anime's flat tones.
        level = graphics.Shading == Shading.Anime ? level with { Mist = MistQuality.Off } : level;
        level = graphics.Density is { } density ? level with { Density = Math.Clamp(density, 0.01, 1) } : level;
        level = graphics.RenderScale is { } scale ? level with { RenderScale = Math.Clamp(scale, 0.5f, 1f) } : level;
        level = graphics.Sharpness is { } sharpness ? level with { Sharpness = Math.Clamp(sharpness, 0f, 1f) } : level;
        level = graphics.BuildingLevel is { } finest ? level with { BuildingLevel = Math.Clamp(finest, 0, 3) } : level;
        level = graphics.PersonLevel is { } person ? level with { PersonLevel = Math.Clamp(person, 0, 4) } : level;
        level = graphics.FigureBias is { } bias && float.IsFinite(bias) ? level with { FigureBias = bias } : level;
        return graphics.TemporalAa is { } taa ? level with { TemporalAa = taa } : level;
    }

    /// <summary>Whether <paramref name="other"/> places the same forest: the same grass reach, density, reach and mantle.</summary>
    public bool PlacesSameForest(in QualityLevel other) =>
        Grass == other.Grass && Density == other.Density && Reach == other.Reach && Mantle == other.Mantle;

    /// <summary>These settings applied over <paramref name="settings"/>.</summary>
    public RenderingSettings Apply(RenderingSettings settings) => settings with
    {
        Shadows = Shadows,
        LocalShadows = LocalShadows,
        Scatter = Grass,
        AmbientOcclusion = Occlusion,
        ClearWater = ClearWater,
        TemporalAa = TemporalAa,
        RenderScale = RenderScale,
        Sharpness = Sharpness,
        Msaa = Msaa,
        ParallaxSteps = ParallaxSteps,
        DetailBias = DetailBias,
        Clouds = Clouds,
        TerrainGrid = TerrainGrid,
        OrbitReach = OrbitReach,
        PlainImpostors = PlainImpostors,
        FarDetailBias = FarDetailBias,
        Mist = Mist,
        HexTiling = HexTiling,
        FineLight = FineLight,
        Effects = Effects,
    };
}

/// <summary>How far another world's stones are shown at one Graphics Quality; which lie where is the same at each.</summary>
/// <param name="Reach">How far any is placed at most, in metres; 0 for none.</param>
/// <param name="Smallest">Smaller ones are left out, by their diameter in metres.</param>
/// <param name="End">The share of the screen's height below which one isn't drawn (<see cref="CaelithasEngine.Rendering.Bodies.StoneScatter.Of"/>).</param>
public readonly record struct StoneQuality(double Reach, double Smallest, float End);

// Source-generated JSON, so the settings stay trim and AOT safe.
[JsonSerializable(typeof(KingdomsGraphics))]
internal sealed partial class KingdomsGraphicsJson : JsonSerializerContext;
