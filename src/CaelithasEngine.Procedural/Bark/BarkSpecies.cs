using Brutal.Numerics;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bark;

/// <summary>
/// The sample's barks: generic types, each standing in for a Central European species, with N5c's Reference Set and its
/// targets (docs/research/nature-bark-generator.md). Each is 0.8 m a tile, 1,280 texels a metre at 1024, as dense as the
/// near Leaf Cluster cards.
/// </summary>
public static class BarkSpecies
{
    /// <summary>A broadleaf's, from European beech: no furrows, 1 to 5 mm lenticels, sRGB luma 88 to 125 (10 to 18% albedo).</summary>
    public static readonly BarkTargets BeechTargets = new((0, 0), (0, 0), (0, 0), (1, 5), (88, 125));

    /// <summary>A birch's white stem at eye height: no furrows, lenticels 5 to 30 mm long, sRGB luma 115 to 185.</summary>
    public static readonly BarkTargets BirchTargets = new((0, 0), (0, 0), (0, 0), (5, 30), (115, 185));

    /// <summary>An old birch's base: black fissured plates 3 to 8 cm apart and 10 to 30 mm deep, sRGB luma 35 to 90.</summary>
    public static readonly BarkTargets BirchBaseTargets = new((3, 8), (3, 12), (10, 30), (0, 60), (35, 90));

    /// <summary>A conifer's, from Norway spruce: scales 2.5 to 7 cm across and 3 to 10 cm long, 2 to 6 mm deep, sRGB luma 70 to 115.</summary>
    public static readonly BarkTargets SpruceTargets = new((2.5, 7), (3, 10), (2, 6), (0, 0), (70, 115));

    /// <summary>A furrowed broadleaf's, from pedunculate oak: ridges 3 to 6 cm apart, plates 5 to 15 cm long, furrows 10 to 20 mm deep, sRGB luma 80 to 120.</summary>
    public static readonly BarkTargets OakTargets = new((3, 6), (5, 15), (10, 20), (0, 0), (80, 120));

    /// <summary>
    /// A beech-like broadleaf's: smooth, thin, silver-grey bark that never fractures, with fine fibres along the trunk,
    /// faint wrinkles around it, small lenticels, darker patches and crustose lichen spots; the default Recipe.
    /// </summary>
    public static BarkRecipe Broadleaf(Seed seed) => new()
    {
        Seed = seed,
        LenticelDensity = 1500,
        LenticelLength = (0.001, 0.0025),
        LenticelHeight = 0.0006,
        Outer = new double3(0.155, 0.16, 0.13),
        Lenticel = new double3(0.11, 0.105, 0.095),
        Aged = new double3(0.13, 0.135, 0.11),
        AgedCover = 0.5,
        Stain = new double3(0.12, 0.15, 0.08),
        StainCover = 0.3,
        Mottle = 0.08,
        Lichen = new double3(0.36, 0.37, 0.33),
        LichenTint = new double3(0.17, 0.21, 0.12),
        LichenCover = 0.15,
        PatchSize = 0.08,
    };

    /// <summary>
    /// A birch's white stem at a mature tree's eye height (age 0.5): white papery bark peeling in horizontal strips over
    /// a pinkish layer, with dark horizontal lenticels stretched by the girth. From age 0.6 it fractures into the black,
    /// knobbly plates of an old birch's base: see <see cref="BirchBase"/>.
    /// </summary>
    public static BarkRecipe Birch(Seed seed) => new()
    {
        Seed = seed,
        Age = 0.5,
        CrackOnset = 0.6,
        FurrowSpacing = (0.03, 0.055),
        Weakness = 0.8,
        WeaknessStretch = 2.5,
        Interlace = 0.7,
        PlateAspect = 1.5,
        FurrowWidth = 0.015,
        FurrowDepth = 0.02,
        BreakShare = 0.45,
        PlateRounding = 0.004,
        PlateCrown = 0.004,
        EdgeJitter = 0.003,
        Crust = 0.003,
        CrustSize = 0.015,
        PlateVariation = 0.25,
        Fibres = BarkFibres.Across,
        FibreSpacing = 0.004,
        FibreDepth = 0.0002,
        Wrinkles = 0,
        Grain = 0.0001,
        FlakeCover = 0.1,
        FlakeSize = 0.04,
        FlakeDepth = 0.0003,
        LenticelDensity = 3000,
        LenticelLength = (0.008, 0.02),
        LenticelHeight = 0.002,
        LenticelStretch = 1,
        Outer = new double3(0.45, 0.43, 0.39),
        Aged = new double3(0.045, 0.04, 0.035),
        AgedCover = 0.75,
        Stain = new double3(0.36, 0.27, 0.17),
        StainCover = 0.3,
        Under = new double3(0.33, 0.25, 0.19),
        Furrow = new double3(0.03, 0.025, 0.02),
        Lenticel = new double3(0.05, 0.045, 0.04),
        Lichen = new double3(0.3, 0.33, 0.27),
        LichenTint = new double3(0.3, 0.33, 0.27),
        Moss = new double3(0.05, 0.075, 0.02),
        Mottle = 0.15,
        LichenCover = 0.05,
        PatchSize = 0.03,
        Roughness = 0.6,
        FurrowRoughness = 0.9,
        Targets = BirchTargets,
    };

    /// <summary>An old birch's base: the <see cref="Birch"/> Recipe at age 1, black fissured plates with white remnants.</summary>
    public static BarkRecipe BirchBase(Seed seed) => Birch(seed) with
    {
        Age = 1, AgedCover = 0.64, StainCover = 0, FlakeCover = 0.02, LichenCover = 0.015, MossCover = 0.06, Targets = BirchBaseTargets,
    };

    /// <summary>
    /// A spruce-like conifer's: thin, grey to grey-brown bark broken into small scales of varied height and tone, whose
    /// thin edges curl and lift; fresh red-brown shows only where a scale has flaked off.
    /// </summary>
    public static BarkRecipe Conifer(Seed seed) => new()
    {
        Seed = seed,
        CrackOnset = 0.15,
        FurrowSpacing = (0.018, 0.026),
        Weakness = 0.8,
        WeaknessStretch = 1.6,
        Interlace = 0.8,
        PlateAspect = 1.3,
        FurrowWidth = 0.003,
        FurrowDepth = 0.005,
        BreakShare = 0.8,
        PlateRounding = 0.0015,
        PlateCrown = 0,
        EdgeCurl = 0.0025,
        EdgeJitter = 0.002,
        Crust = 0.0004,
        CrustSize = 0.006,
        PlateVariation = 0.5,
        ScaleLift = 0.004,
        FibreSpacing = 0.003,
        FibreDepth = 0.0001,
        Wrinkles = 0,
        Grain = 0.0002,
        FlakeCover = 0.12,
        FlakeSize = 0.012,
        FlakeDepth = 0.0012,
        Outer = new double3(0.148, 0.139, 0.131),
        Aged = new double3(0.198, 0.194, 0.185),
        AgedCover = 0.6,
        Under = new double3(0.15, 0.085, 0.055),
        Furrow = new double3(0.055, 0.048, 0.044),
        Lichen = new double3(0.3, 0.32, 0.28),
        LichenTint = new double3(0.26, 0.3, 0.2),
        Mottle = 0.12,
        LichenCover = 0.08,
        MossCover = 0.03,
        Roughness = 0.85,
        FurrowRoughness = 0.92,
        Targets = SpruceTargets,
    };

    /// <summary>
    /// An oak-like furrowed broadleaf's: deep furrows along the trunk between long grey ridges, cut by shallower cross
    /// breaks into plates, with orange-brown furrow floors and grey-green lichen on the ridges.
    /// </summary>
    public static BarkRecipe Furrowed(Seed seed) => new()
    {
        Seed = seed,
        CrackOnset = 0.15,
        FurrowSpacing = (0.02, 0.045),
        Weakness = 0.8,
        WeaknessStretch = 3,
        Interlace = 0.9,
        PlateAspect = 2.5,
        FurrowWidth = 0.008,
        FurrowDepth = 0.015,
        BreakShare = 0.35,
        PlateRounding = 0.004,
        PlateCrown = 0.003,
        EdgeJitter = 0.003,
        Crust = 0.002,
        CrustSize = 0.012,
        PlateVariation = 0.2,
        FibreSpacing = 0.003,
        FibreDepth = 0.0002,
        Wrinkles = 0,
        Grain = 0.0003,
        Outer = new double3(0.14, 0.125, 0.105),
        Aged = new double3(0.1, 0.085, 0.07),
        AgedCover = 0.35,
        Under = new double3(0.12, 0.08, 0.05),
        Furrow = new double3(0.11, 0.07, 0.045),
        Lichen = new double3(0.19, 0.22, 0.18),
        LichenTint = new double3(0.19, 0.22, 0.18),
        Mottle = 0.1,
        LichenCover = 0.35,
        PatchSize = 0.04,
        MossCover = 0.02,
        Roughness = 0.85,
        FurrowRoughness = 0.92,
        Targets = OakTargets,
    };
}
