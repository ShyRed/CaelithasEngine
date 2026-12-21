using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Grass;

/// <summary>Makes a <see cref="SurfaceGrass"/>, which builds Grass Fields, from a <see cref="GrassFieldRecipe"/>.</summary>
/// <remarks>
/// Generating checks the Recipe and measures its noise once: about 8,000 noise samples fix the ranks that turn moisture,
/// drift and flower-kind noise into shares of the ground, so a drift cover of 15 % covers 15 % of open meadow. The
/// output is Visual Output (ADR 0029): a change in what it draws bumps <see cref="LookRevision"/>.
/// </remarks>
/// <example>
/// <code>
/// SurfaceGrass grass = new GrassFieldGenerator().Generate(recipe, new GenContext(new GenScratch(0)));
/// var scatter = surfaceScatter.WithMargin(grass.MarginFor(surfaceScatter));
/// </code>
/// </example>
[VisualOutput]
public sealed class GrassFieldGenerator : Generator<GrassFieldRecipe, SurfaceGrass>
{
    /// <inheritdoc/>
    public override string Id => "grass-field";

    /// <inheritdoc/>
    public override int Version => 1;

    /// <inheritdoc/>
    /// <remarks>1: litter under and past the crowns, ragged bare rims (#158). 2: a Recipe's own kind for the flowers
    /// outside drifts (N6c-2).</remarks>
    public override int LookRevision => 2;

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">A Recipe field is outside its documented range; the message names it.</exception>
    public override SurfaceGrass Generate(in GrassFieldRecipe recipe, in GenContext context)
    {
        Check(recipe);
        context.ThrowIfCancelled();
        return new SurfaceGrass(recipe);
    }

    private static void Check(in GrassFieldRecipe recipe)
    {
        var kinds = recipe.Kinds;
        if (kinds.IsDefaultOrEmpty || kinds.Length > GrassFieldTexel.Kinds)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), kinds.IsDefault ? 0 : kinds.Length, $"Expected 1 to {GrassFieldTexel.Kinds} kinds of grass.");
        }

        foreach (var kind in kinds)
        {
            if (!(kind.Height is >= 0.02f and <= 2 && kind.Light is >= 0 and <= 1 && kind.LightWidth is >= 0.05f and <= 2
                && kind.Moisture is >= 0 and <= 1 && kind.MoistureWidth is >= 0.05f and <= 2 && kind.Weight is >= 0 and <= 1))
            {
                throw new ArgumentOutOfRangeException(nameof(recipe), kind, "Expected a kind of grass 0.02 to 2 m tall, with its light and moisture from 0 to 1, their widths from 0.05 to 2, and a weight from 0 to 1.");
            }
        }

        if (!recipe.Layers.IsDefault)
        {
            foreach (var layer in recipe.Layers)
            {
                if (!(layer.Footprint is >= 0 and <= 16 && layer.Fade is >= 0 and <= 16 && layer.Crown is >= 0 and <= 32 && layer.Opacity is >= 0 and <= 1))
                {
                    throw new ArgumentOutOfRangeException(nameof(recipe), layer, "Expected a layer's footprint and fade from 0 to 16 m, its crown from 0 to 32 m and its opacity from 0 to 1.");
                }
            }
        }

        var problem = Range(recipe.CrownSoftness, 0, 16, "CrownSoftness")
            ?? Range(recipe.LitterShade, 0.1f, 1, "LitterShade")
            ?? Range(recipe.LightFloor, 0, 0.9f, "LightFloor")
            ?? Range(recipe.LightFull, recipe.LightFloor + 0.01f, 1, "LightFull")
            ?? Range(recipe.LightExponent, 0.1f, 4, "LightExponent")
            ?? Range(recipe.DryCover, 0, 1, "DryCover")
            ?? Range(recipe.MoistureScale, 1, 10_000, "MoistureScale")
            ?? Range(recipe.HollowGain, 0, 1_000, "HollowGain")
            ?? Range(recipe.HeightVariation, 0, 0.9f, "HeightVariation")
            ?? Range(recipe.HeightScale, 1, 10_000, "HeightScale")
            ?? Range(recipe.DriftCover, 0, 1, "DriftCover")
            ?? Range(recipe.DriftScale, 1, 10_000, "DriftScale")
            ?? Range(recipe.DriftFlowers, 0, 1, "DriftFlowers")
            ?? Range(recipe.ScatteredFlowers, 0, recipe.DriftFlowers, "ScatteredFlowers")
            ?? Range(recipe.ScatteredKind, -1, (recipe.FlowerKinds.IsDefault ? 0 : recipe.FlowerKinds.Length) - 1, "ScatteredKind");
        if (problem is not null)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), problem);
        }

        var flowers = recipe.FlowerKinds;
        if (!flowers.IsDefault)
        {
            if (flowers.Length > GrassFieldTexel.FlowerKinds)
            {
                throw new ArgumentOutOfRangeException(nameof(recipe), flowers.Length, $"Expected at most {GrassFieldTexel.FlowerKinds} flower kinds.");
            }

            var total = 0f;
            foreach (var weight in flowers)
            {
                if (Range(weight, 0, 1_000, "a flower kind's weight") is { } wrong)
                {
                    throw new ArgumentOutOfRangeException(nameof(recipe), wrong);
                }

                total += weight;
            }

            if (flowers.Length > 0 && !(total > 0))
            {
                throw new ArgumentOutOfRangeException(nameof(recipe), total, "Expected flower kinds whose weights sum above 0.");
            }
        }
    }

    /// <summary>A message when <paramref name="value"/> is outside <paramref name="min"/> to <paramref name="max"/>; null when it is inside.</summary>
    private static string? Range(float value, float min, float max, string name) =>
        value >= min && value <= max ? null : $"Expected {name} from {min} to {max}; it is {value}.";
}
