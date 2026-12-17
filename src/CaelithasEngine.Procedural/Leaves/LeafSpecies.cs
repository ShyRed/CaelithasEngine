using Brutal.Numerics;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Leaves;

/// <summary>
/// The sample's leaves: generic types, each standing in for a Central European species, with the reference statistics
/// N0a read from floras (docs/research/nature-leaf-reference.md) and the shapes and optics of N5a's research
/// (docs/research/nature-leaf-generator.md).
/// </summary>
public static class LeafSpecies
{
    /// <summary>A broadleaf's, from European beech: 4 to 10 cm, aspect 1.4 to 2.5, 5 to 9 vein pairs, a tooth at each vein's end.</summary>
    public static readonly LeafTargets BeechTargets = new((4, 10), (1.4, 2.5), (5, 9), (5, 12));

    /// <summary>A birch's, from silver birch: 3 to 7.5 cm, aspect 1.0 to 1.5, 5 to 8 vein pairs, doubly serrate with 12 to 27 teeth a side.</summary>
    public static readonly LeafTargets BirchTargets = new((3, 7.5), (1.0, 1.5), (5, 8), (12, 27));

    /// <summary>A lobed broadleaf's, from pedunculate oak: 7 to 15 cm, 3 to 7 lobes and vein pairs a side.</summary>
    public static readonly LeafTargets OakTargets = new((7, 15), (1.3, 2.6), (3, 7), (3, 9));

    /// <summary>A conifer's needle, from Norway spruce: 1 to 2.5 cm long and 1 to 2 mm wide, one vein.</summary>
    public static readonly LeafTargets SpruceTargets = new((1, 2.5), (5, 25), (0, 0), (0, 0));

    /// <summary>
    /// A beech-like broadleaf: elliptic to ovate, rounded base, short point, wavy margin with a small tooth at each of
    /// 5 to 8 straight secondaries, a glossy upper face and a paler, matt lower one; the default Recipe.
    /// </summary>
    public static LeafRecipe Broadleaf(Seed seed) => new() { Seed = seed };

    /// <summary>
    /// A birch-like leaf: rhombic to deltoid, widest low, truncate base, long acuminate tip, a long petiole, doubly
    /// serrate with a large tooth at each secondary's end, and open veinlets.
    /// </summary>
    public static LeafRecipe Birch(Seed seed) => new()
    {
        Seed = seed,
        Length = (0.03, 0.075),
        Aspect = (1.1, 1.45),
        WidestAt = 0.3,
        BaseRoundness = 1.3,
        TipShoulder = 1.45,
        TipAcumen = 1.0,
        TipPoint = 2.0,
        Petiole = (0.25, 0.35),
        Asymmetry = 0.04,
        SecondaryPairs = (5, 8),
        SecondaryAngle = 0.95,
        SecondaryArch = 0.05,
        Tertiaries = 5,
        Veinlets = Venation.Open,
        VeinletSpacing = 0.014,
        ToothDepth = 0.06,
        MinorTeeth = 2,
        MinorDepth = 0.55,
        LobeDepth = 0,
        Undulation = 0.012,
        Front = new double3(0.075, 0.14, 0.04),
        Back = new double3(0.105, 0.2, 0.055),
        Vein = new double3(0.11, 0.18, 0.05),
        Stalk = new double3(0.12, 0.06, 0.03),
        Transmittance = new double3(0.065, 0.14, 0.035),
        FrontRoughness = 0.47,
        BackRoughness = 0.82,
        Targets = BirchTargets,
    };

    /// <summary>
    /// An oak-like lobed leaf: obovate, widest above the middle, 5 to 7 rounded lobes a side with one secondary to each,
    /// deep sinuses, a short petiole and closed veinlets.
    /// </summary>
    public static LeafRecipe Lobed(Seed seed) => new()
    {
        Seed = seed,
        Length = (0.07, 0.15),
        Aspect = (1.6, 2.3),
        WidestAt = 0.62,
        BaseRoundness = 2.5,
        TipShoulder = 2.2,
        TipAcumen = 0.9,
        Petiole = (0.03, 0.06),
        Asymmetry = 0.08,
        SecondaryPairs = (4, 6),
        SecondaryAngle = 1.05,
        SecondaryArch = 0.15,
        Tertiaries = 4,
        Veinlets = Venation.Closed,
        VeinletSpacing = 0.02,
        ToothDepth = 0,
        LobeDepth = 0.4,
        Undulation = 0.02,
        Front = new double3(0.045, 0.09, 0.025),
        Back = new double3(0.08, 0.14, 0.05),
        Vein = new double3(0.08, 0.12, 0.035),
        Transmittance = new double3(0.035, 0.09, 0.02),
        FrontRoughness = 0.42,
        BackRoughness = 0.8,
        Targets = OakTargets,
    };

    /// <summary>A spruce-like needle: linear, 1 to 2.5 cm, acute, one vein on a short peg, dark and barely translucent.</summary>
    public static LeafRecipe Needle(Seed seed) => new()
    {
        Seed = seed,
        Length = (0.01, 0.025),
        Aspect = (9, 16),
        WidestAt = 0.45,
        BaseRoundness = 3,
        TipShoulder = 2.5,
        TipAcumen = 1.6,
        Petiole = (0.04, 0.08),
        Asymmetry = 0,
        SecondaryPairs = (0, 0),
        Tertiaries = 0,
        ToothDepth = 0,
        LobeDepth = 0,
        Undulation = 0,
        VeinRelief = 0.3,
        Front = new double3(0.03, 0.065, 0.028),
        Back = new double3(0.035, 0.075, 0.035),
        Vein = new double3(0.04, 0.075, 0.03),
        Stalk = new double3(0.07, 0.06, 0.03),
        Transmittance = new double3(0.01, 0.025, 0.008),
        FrontRoughness = 0.45,
        BackRoughness = 0.6,
        Variation = 0.05,
        Age = 0.1,
        Blemishes = 0.2,
        Holes = 0,
        Targets = SpruceTargets,
    };
}
