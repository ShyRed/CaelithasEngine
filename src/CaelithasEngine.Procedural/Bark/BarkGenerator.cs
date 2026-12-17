using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bark;

/// <summary>
/// The Bark Generator: one tileable tile of a species' bark at an age, as the maps a trunk's material needs, with the
/// furrow spacing, plate length and depth it measures (docs/design/flora-generators.md, "Bark").
/// </summary>
/// <remarks>
/// <para>
/// A weakness map sets where the outer bark is weak; <c>BarkFracture</c> grows furrows through it as the girth grows,
/// after Lefebvre and Neyret 2002, then cross breaks that cut the ridges into plates or scales. <c>BarkRaster</c>
/// carves them into a relief in metres, adds plate crowns, lifted scale edges, fibres, wrinkles, grain, flakes and
/// lenticels, then colour, roughness, and moss and lichen masks.
/// </para>
/// <para>
/// All of it is Visual Output (ADR 0029): nothing in the simulation reads bark. It still uses only exact arithmetic, so
/// Preview's checked-in previews match on every OS. Cost grows with <c>size²</c> plus the cracks' total length; the
/// Bench's <c>Bark.*</c> entries measure it.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var bark = new BarkGenerator().Generate(BarkSpecies.Conifer(Seed.From(3)) with { Size = 1024 }, context);
/// var spacing = bark.Statistics.FurrowSpacing;
/// </code>
/// </example>
[Deterministic]
public sealed class BarkGenerator : Generator<BarkRecipe, BarkBundle>
{
    /// <summary><see cref="Version"/> as a constant, which a bark material's key carries.</summary>
    internal const int CurrentVersion = 1;

    /// <summary><see cref="LookRevision"/> as a constant, which a bark material's key carries.</summary>
    internal const int CurrentLookRevision = 0;

    /// <inheritdoc/>
    public override string Id => "bark";

    /// <inheritdoc/>
    /// <remarks>Bark is all Visual Output, so only a change in what the Recipe means bumps it.</remarks>
    public override int Version => CurrentVersion;

    /// <inheritdoc/>
    public override int LookRevision => CurrentLookRevision;

    /// <inheritdoc/>
    public override BarkBundle Generate(in BarkRecipe recipe, in GenContext context)
    {
        Check(recipe);
        return BarkRaster.Draw(recipe, context);
    }

    /// <summary>Refuses a Recipe out of range, naming the field.</summary>
    internal static void Check(in BarkRecipe r)
    {
        if (r.Size is < 16 or > 4096 || (r.Size & (r.Size - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(r), r.Size, "Size is the texels along a side, a power of two from 16 to 4096, such as 1024.");
        }

        Range(r.TileMetres, 0.1, 4, nameof(BarkRecipe.TileMetres));
        Range(r.Age, 0, 1, nameof(BarkRecipe.Age));
        Range(r.CrackOnset, 0, 1, nameof(BarkRecipe.CrackOnset));
        Range(r.FurrowSpacing.Young, 0.005, 0.5, nameof(BarkRecipe.FurrowSpacing));
        Range(r.FurrowSpacing.Old, 0.005, 0.5, nameof(BarkRecipe.FurrowSpacing));
        if (r.CrackOnset < 1 && r.TileMetres / Math.Min(r.FurrowSpacing.Young, r.FurrowSpacing.Old) > 51.2)
        {
            throw new ArgumentOutOfRangeException(nameof(r), r.TileMetres, "A tile holds at most about 50 furrow spacings: shrink TileMetres or widen FurrowSpacing.");
        }

        Range(r.Weakness, 0, 1, nameof(BarkRecipe.Weakness));
        Range(r.WeaknessStretch, 1, 8, nameof(BarkRecipe.WeaknessStretch));
        Range(r.Interlace, 0, 1, nameof(BarkRecipe.Interlace));
        if (r.PlateAspect != 0)
        {
            Range(r.PlateAspect, 0.5, 8, nameof(BarkRecipe.PlateAspect));
        }

        Range(r.FurrowWidth, 0, 0.1, nameof(BarkRecipe.FurrowWidth));
        Range(r.FurrowDepth, 0, 0.1, nameof(BarkRecipe.FurrowDepth));
        Range(r.BreakShare, 0, 1, nameof(BarkRecipe.BreakShare));
        Range(r.PlateRounding, 0, 0.05, nameof(BarkRecipe.PlateRounding));
        Range(r.PlateCrown, 0, 0.05, nameof(BarkRecipe.PlateCrown));
        Range(r.EdgeJitter, 0, 0.02, nameof(BarkRecipe.EdgeJitter));
        Range(r.Crust, 0, 0.02, nameof(BarkRecipe.Crust));
        Range(r.CrustSize, 0.002, 0.2, nameof(BarkRecipe.CrustSize));
        Range(r.PlateVariation, 0, 0.5, nameof(BarkRecipe.PlateVariation));
        Range(r.EdgeCurl, 0, 0.01, nameof(BarkRecipe.EdgeCurl));
        Range(r.ScaleLift, 0, 0.02, nameof(BarkRecipe.ScaleLift));
        if (!Enum.IsDefined(r.Fibres))
        {
            throw new ArgumentOutOfRangeException(nameof(r), r.Fibres, "Fibres is Along or Across.");
        }

        Range(r.FibreSpacing, 0.0005, 0.05, nameof(BarkRecipe.FibreSpacing));
        Range(r.FibreDepth, 0, 0.005, nameof(BarkRecipe.FibreDepth));
        Range(r.Wrinkles, 0, 0.005, nameof(BarkRecipe.Wrinkles));
        Range(r.WrinkleSpacing, 0.002, 0.2, nameof(BarkRecipe.WrinkleSpacing));
        Range(r.Grain, 0, 0.002, nameof(BarkRecipe.Grain));
        Range(r.FlakeCover, 0, 1, nameof(BarkRecipe.FlakeCover));
        Range(r.FlakeSize, 0.003, 0.5, nameof(BarkRecipe.FlakeSize));
        Range(r.FlakeDepth, 0, 0.01, nameof(BarkRecipe.FlakeDepth));
        Range(r.LenticelDensity, 0, 20_000, nameof(BarkRecipe.LenticelDensity));
        Range(r.LenticelLength.Min, 0.0005, 0.1, nameof(BarkRecipe.LenticelLength));
        Range(r.LenticelLength.Max, r.LenticelLength.Min, 0.1, nameof(BarkRecipe.LenticelLength));
        Range(r.LenticelHeight, 0.0002, 0.01, nameof(BarkRecipe.LenticelHeight));
        Range(r.LenticelStretch, 0, 8, nameof(BarkRecipe.LenticelStretch));
        foreach (var colour in (ReadOnlySpan<double3>)[r.Outer, r.Aged, r.Stain, r.Under, r.Furrow, r.Lenticel, r.Lichen, r.LichenTint, r.Moss])
        {
            Range(Math.Min(colour.X, Math.Min(colour.Y, colour.Z)), 0, 1, "a colour");
            Range(Math.Max(colour.X, Math.Max(colour.Y, colour.Z)), 0, 1, "a colour");
        }

        Range(r.AgedCover, 0, 1, nameof(BarkRecipe.AgedCover));
        Range(r.StainCover, 0, 1, nameof(BarkRecipe.StainCover));
        Range(r.Mottle, 0, 0.5, nameof(BarkRecipe.Mottle));
        Range(r.LichenCover, 0, 1, nameof(BarkRecipe.LichenCover));
        Range(r.MossCover, 0, 1, nameof(BarkRecipe.MossCover));
        Range(r.PatchSize, 0.005, 1, nameof(BarkRecipe.PatchSize));
        Range(r.Roughness, 0, 1, nameof(BarkRecipe.Roughness));
        Range(r.FurrowRoughness, 0, 1, nameof(BarkRecipe.FurrowRoughness));
    }

    private static void Range(double value, double min, double max, string name)
    {
        if (!(value >= min && value <= max))
        {
            throw new ArgumentOutOfRangeException(name, value, $"{name} must be from {min} to {max}.");
        }
    }
}
