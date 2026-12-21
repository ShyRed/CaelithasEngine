using System.Collections.Immutable;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Grass;

/// <summary>
/// One kind of grass a Grass Field weighs, such as meadow grass or woodland grass: its height and the light and
/// moisture it does best in. Weights fall off from the optimum as a quartic bump, zero a width away.
/// </summary>
/// <param name="Height">Its height in metres where it grows best, from 0.02 to 2.</param>
/// <example>
/// <code>
/// var sedge = new GrassKind(0.7f) { Moisture = 0.9f, MoistureWidth = 0.3f };
/// </code>
/// </example>
[VisualOutput]
public readonly record struct GrassKind(float Height)
{
    /// <summary>The share of full daylight it does best in, from 0 to 1.</summary>
    public float Light { get; init; } = 1;

    /// <summary>How far from <see cref="Light"/> it still grows, from 0.05 to 2.</summary>
    public float LightWidth { get; init; } = 0.8f;

    /// <summary>The ground moisture it does best in, from 0 (dry) to 1 (wet).</summary>
    public float Moisture { get; init; } = 0.5f;

    /// <summary>How far from <see cref="Moisture"/> it still grows, from 0.05 to 2.</summary>
    public float MoistureWidth { get; init; } = 0.5f;

    /// <summary>Its weight at its optimum against the other kinds, from 0 to 1.</summary>
    public float Weight { get; init; } = 1;

    /// <summary>Writes every field, in declaration order.</summary>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Height);
        writer.Write(Light);
        writer.Write(LightWidth);
        writer.Write(Moisture);
        writer.Write(MoistureWidth);
        writer.Write(Weight);
    }
}

/// <summary>
/// What one CPU Scatter layer does to the grass: the bare ground at its instances, such as a trunk's base or a rock,
/// and the shade of its crowns. Sizes are at scale 1 and grow with each instance's scale.
/// </summary>
/// <param name="Footprint">The radius in metres of the bare disc at each instance, from 0: a trunk's root flare and
/// the litter at its base, or a rock.</param>
/// <param name="Fade">The metres past <paramref name="Footprint"/> over which the grass comes back to full, from 0.</param>
/// <param name="Crown">The radius in metres of the crown seen from above, from 0; 0 for a layer that casts no shade.</param>
/// <param name="Opacity">The share of daylight one crown stops at its middle, from 0 to 1: about 0.65 for a broadleaf
/// tree, which alone leaves the sky around it, while three overlapping let 5 % through, as a closed beech canopy does.</param>
/// <example>
/// <code>
/// var trees = new GrassFieldLayer(Footprint: 0.4f, Fade: 0.6f, Crown: 4, Opacity: 0.65f);
/// var rocks = new GrassFieldLayer(Footprint: 0.6f, Fade: 0.4f, Crown: 0, Opacity: 0);
/// </code>
/// </example>
[VisualOutput]
public readonly record struct GrassFieldLayer(float Footprint, float Fade, float Crown, float Opacity)
{
    /// <summary>Writes every field, in declaration order.</summary>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Footprint);
        writer.Write(Fade);
        writer.Write(Crown);
        writer.Write(Opacity);
    }
}

/// <summary>
/// The input of a <see cref="GrassFieldGenerator"/>: where grass grows on a Surface and how much, from the ground, the
/// CPU Scatter's instances and their shade.
/// </summary>
/// <remarks>
/// Lengths are in metres. The defaults are the temperate meadow and forest floor of the Reference Set in
/// <c>docs/research/nature-grass-field.md</c>: four kinds (meadow, wet, dry and woodland grass), density falling with
/// light from 70 % of daylight to none at 3 %, wet and dry patches about 30 m across, and flower drifts over about 20 %
/// of open meadow, so flowers cover 5 to 10 % of it. The ground rules match the terrain's: no grass where the ground shows rock, shore, sea or
/// snow.
/// </remarks>
/// <example>
/// <code>
/// var field = new GrassFieldRecipe
/// {
///     Seed = Seed.From(3),
///     Layers = [new GrassFieldLayer(0.4f, 0.6f, 4, 0.65f), default, new GrassFieldLayer(0.6f, 0.4f, 0, 0)],
/// };
/// SurfaceGrass grass = new GrassFieldGenerator().Generate(field, context);
/// </code>
/// </example>
[VisualOutput]
public readonly record struct GrassFieldRecipe : IRecipe
{
    /// <summary>Creates the default Recipe: a temperate meadow, with no Scatter layers.</summary>
    public GrassFieldRecipe()
    {
    }

    /// <summary>Picks the moisture, height and flower noise.</summary>
    public Seed Seed { get; init; }

    /// <summary>The kinds of grass, 1 to <see cref="GrassFieldTexel.Kinds"/>.</summary>
    public ImmutableArray<GrassKind> Kinds { get; init; } = DefaultKinds;

    /// <summary>One per CPU layer of the Scatter, in its order; layers past the end leave the grass alone.</summary>
    public ImmutableArray<GrassFieldLayer> Layers { get; init; } = [];

    /// <summary>The metres over which a crown's shade fades out at its rim, centred on the rim, from 0.</summary>
    public float CrownSoftness { get; init; } = 1.5f;

    /// <summary>The crowns' shade, one less the share of daylight they leave, at which their fallen leaves cover the
    /// ground, from 0.1 to 1. Litter starts at a shade of 0.05 and lies wherever crowns shade, under the grass or not:
    /// how much of it shows is the renderer's, by the grass's density.</summary>
    public float LitterShade { get; init; } = 0.5f;

    /// <summary>The share of daylight below which no grass grows, from 0: about the light compensation point.</summary>
    public float LightFloor { get; init; } = 0.03f;

    /// <summary>The share of daylight from which grass grows at full density, above <see cref="LightFloor"/> up to 1.</summary>
    public float LightFull { get; init; } = 0.7f;

    /// <summary>The curve's exponent between the two, from 0.1 to 4: below 1 the density holds up in half shade.</summary>
    public float LightExponent { get; init; } = 0.6f;

    /// <summary>The density on dry ground against wet, from 0 to 1: dry knolls carry more bare patches.</summary>
    public float DryCover { get; init; } = 0.8f;

    /// <summary>The wavelength in metres of the wet and dry patches, from 1.</summary>
    public float MoistureScale { get; init; } = 30;

    /// <summary>How much wetter hollows are and drier rises: moisture added per 1/m of the ground's curvature (its
    /// height's Laplacian), from 0. A bowl 1 m deep and 20 m across adds about 0.2.</summary>
    public float HollowGain { get; init; } = 5;

    /// <summary>How much the height varies across the meadow, as a share, from 0 to 0.9.</summary>
    public float HeightVariation { get; init; } = 0.3f;

    /// <summary>The wavelength in metres of the height variation, from 1.</summary>
    public float HeightScale { get; init; } = 8;

    /// <summary>The share of open ground inside a flower drift, from 0 to 1.</summary>
    public float DriftCover { get; init; } = 0.2f;

    /// <summary>The wavelength in metres of the drifts, about their spacing, from 1.</summary>
    public float DriftScale { get; init; } = 20;

    /// <summary>The share of Clumps that are flowers in a drift's middle, from 0 to 1.</summary>
    public float DriftFlowers { get; init; } = 0.4f;

    /// <summary>The share of Clumps that are flowers outside drifts, from 0 to <see cref="DriftFlowers"/>.</summary>
    public float ScatteredFlowers { get; init; } = 0.01f;

    /// <summary>The flower kind outside drifts' middles (where a drift is under half full), an index into
    /// <see cref="FlowerKinds"/>; -1 picks it by the kind noise there too.</summary>
    public int ScatteredKind { get; init; } = -1;

    /// <summary>The relative share of each flower kind among the drifts, 0 to <see cref="GrassFieldTexel.FlowerKinds"/>
    /// weights from 0; none for a field with no flowers.</summary>
    public ImmutableArray<float> FlowerKinds { get; init; } = [3, 2, 1];

    /// <summary>The kinds of the default Recipe: meadow, wet, dry and woodland grass.</summary>
    public static ImmutableArray<GrassKind> DefaultKinds { get; } =
    [
        new(0.55f) { Light = 1, LightWidth = 0.8f, Moisture = 0.5f, MoistureWidth = 0.45f },
        new(0.75f) { Light = 0.9f, LightWidth = 0.7f, Moisture = 0.9f, MoistureWidth = 0.3f, Weight = 0.9f },
        new(0.38f) { Light = 1, LightWidth = 0.7f, Moisture = 0.1f, MoistureWidth = 0.3f, Weight = 0.9f },
        new(0.3f) { Light = 0.15f, LightWidth = 0.35f, Moisture = 0.5f, MoistureWidth = 0.6f },
    ];

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        var kinds = Kinds.IsDefault ? [] : Kinds;
        writer.Write(kinds.Length);
        foreach (var kind in kinds)
        {
            kind.Write(ref writer);
        }

        var layers = Layers.IsDefault ? [] : Layers;
        writer.Write(layers.Length);
        foreach (var layer in layers)
        {
            layer.Write(ref writer);
        }

        writer.Write(CrownSoftness);
        writer.Write(LitterShade);
        writer.Write(LightFloor);
        writer.Write(LightFull);
        writer.Write(LightExponent);
        writer.Write(DryCover);
        writer.Write(MoistureScale);
        writer.Write(HollowGain);
        writer.Write(HeightVariation);
        writer.Write(HeightScale);
        writer.Write(DriftCover);
        writer.Write(DriftScale);
        writer.Write(DriftFlowers);
        writer.Write(ScatteredFlowers);
        writer.Write(ScatteredKind);
        var flowers = FlowerKinds.IsDefault ? [] : FlowerKinds;
        writer.Write(flowers.Length);
        foreach (var weight in flowers)
        {
            writer.Write(weight);
        }
    }
}
