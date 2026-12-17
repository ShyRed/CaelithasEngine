using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Leaves;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>How a <see cref="TwigRecipe"/>'s leaves stand on their shoots.</summary>
public enum TwigArrangement
{
    /// <summary>
    /// Alternate in two ranks, one leaf a node on opposite sides, as on a beech's or birch's horizontal shoots; the
    /// lower shoot carries short shoots with a few leaves bunched at their tips instead.
    /// </summary>
    Distichous,

    /// <summary>Spiral at the golden angle, all round every shoot, as a spruce's needles; the leaves are needles.</summary>
    Spiral,
}

/// <summary>
/// The reference statistics a species' twigs should meet, from N5b's Reference Set
/// (docs/research/nature-twig-generator.md): Preview prints the measured numbers beside them. They do not change the
/// output, so they are not part of the Recipe's key.
/// </summary>
/// <param name="Leaves">Leaves or needles on one twig, before occluded ones are dropped.</param>
/// <param name="Coverage">The share of a one-twig cell its leaves cover.</param>
/// <param name="DenseCoverage">The share of the dense cell, a fan of twigs, they cover.</param>
public readonly record struct TwigTargets((int Min, int Max) Leaves, (double Min, double Max) Coverage, (double Min, double Max) DenseCoverage);

/// <summary>
/// The input of a <see cref="TwigGenerator"/>: a Seed, the atlas's size, the card's side in metres, the species'
/// leaves and how its twigs grow.
/// </summary>
/// <remarks>
/// <para>
/// Lengths are in metres and angles in radians. A twig grows up its cell from the middle of the bottom edge, as the tree
/// mesher's Leaf Cluster cards expect, and lies roughly in the card's plane, seen from above: the card's front.
/// Ranges pick a value per twig, shoot or leaf from the Seed.
/// </para>
/// <para>
/// The defaults are a beech-like broadleaf's; <see cref="TwigSpecies"/> holds the sample's species and their sources.
/// <see cref="Targets"/> names each species' reference statistics.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var twigs = TwigSpecies.Birch(Seed.From(4)) with { Size = 1024 };
/// TwigBundle atlas = new TwigGenerator().Generate(twigs, context);
/// </code>
/// </example>
public readonly record struct TwigRecipe : IRecipe
{
    /// <summary>Creates the default Recipe: beech-like twigs in a 1024² atlas of 0.5 m cards.</summary>
    public TwigRecipe()
    {
    }

    /// <summary>Picks every twig's shoots, leaves and their angles, and the leaves' own shapes.</summary>
    public Seed Seed { get; init; }

    /// <summary>Texels along each side of the 2 × 2 atlas, a power of two from 64 to 2048.</summary>
    public int Size { get; init; } = 1024;

    /// <summary>A cell's side in metres, from 0.05 to 4: the Level 0 card's, <see cref="TreeRecipe.LeafCluster"/>.</summary>
    public double Side { get; init; } = 0.5;

    /// <summary>
    /// The species' leaves, drawn by the <see cref="LeafGenerator"/>; their Seed, size and cells are this Recipe's. The
    /// default is <see cref="LeafSpecies.Broadleaf"/> at 6 to 10 cm, the upper half of the flora's lengths: a forest
    /// beech's crown is mostly shade leaves, larger than sun leaves.
    /// </summary>
    public LeafRecipe Leaves { get; init; } = new() { Length = (0.06, 0.1) };

    /// <summary>How the leaves stand on their shoots.</summary>
    public TwigArrangement Arrangement { get; init; } = TwigArrangement.Distichous;

    /// <summary>The main shoot's length as a share of the cell's usable height, a range, 0.3 to 1.</summary>
    public (double Min, double Max) Length { get; init; } = (0.8, 0.92);

    /// <summary>The length between two nodes of a shoot, in metres, a range: each node bears a leaf or a short shoot (distichous) or may bear a side shoot (both).</summary>
    public (double Min, double Max) Internode { get; init; } = (0.018, 0.032);

    /// <summary>Distichous: the share of the main shoot, from its base, whose nodes bear short shoots instead of single leaves, 0 to 1.</summary>
    public double SpurShare { get; init; } = 0.2;

    /// <summary>Distichous: leaves bunched at a short shoot's tip, a range, 1 to 6.</summary>
    public (int Min, int Max) SpurLeaves { get; init; } = (2, 3);

    /// <summary>Distichous: a short shoot's length, in metres, a range.</summary>
    public (double Min, double Max) SpurLength { get; init; } = (0.004, 0.012);

    /// <summary>Side shoots on the main shoot, a range, 0 to 16, each in place of a node's leaf, on alternate sides.</summary>
    public (int Min, int Max) SideShoots { get; init; } = (3, 5);

    /// <summary>A side shoot's angle from its parent, 0.1 to 1.5.</summary>
    public double SideShootAngle { get; init; } = 0.6;

    /// <summary>A side shoot's length as a share of the parent shoot still to grow above it, a range, 0.1 to 1.</summary>
    public (double Min, double Max) SideShootLength { get; init; } = (0.6, 0.9);

    /// <summary>Orders of side shoots: 1 for side shoots on the main shoot only, 2 for side shoots on those too.</summary>
    public int Orders { get; init; } = 1;

    /// <summary>How far a shoot turns at each node, alternately, 0 to 0.6: a beech's zigzag.</summary>
    public double Zigzag { get; init; } = 0.2;

    /// <summary>A leaf's angle from its shoot in the card's plane, at the petiole's base, a range, 0 to 1.5.</summary>
    public (double Min, double Max) LeafAngle { get; init; } = (0.85, 1.2);

    /// <summary>How far a blade tilts out of the card's plane about its own axis, a range, 0 to 1.5: the leaf inclination.</summary>
    public (double Min, double Max) Inclination { get; init; } = (0.25, 0.45);

    /// <summary>How far a blade bends down away from the front by its tip, 0 to 1.5.</summary>
    public double Droop { get; init; } = 0.25;

    /// <summary>The V-fold along the midrib, each half's angle up out of the blade, 0 to 0.8.</summary>
    public double Fold { get; init; } = 0.12;

    /// <summary>A random roll of each blade about its axis, up to this either way, 0 to 1.5.</summary>
    public double Twist { get; init; } = 0.2;

    /// <summary>The size of the leaves at a shoot's tip as a share of those at its base, 0.2 to 1.</summary>
    public double TipScale { get; init; } = 0.95;

    /// <summary>Spiral: needles per metre of shoot, 100 to 5,000.</summary>
    public double NeedleDensity { get; init; } = 1_800;

    /// <summary>Spiral: a needle's angle from its shoot towards the tip, 0.2 to 1.5.</summary>
    public double NeedleAngle { get; init; } = 0.8;

    /// <summary>Spiral: how far needles above and below a shoot turn to its sides, 0 to 1, as on shade shoots.</summary>
    public double Flatten { get; init; } = 0.4;

    /// <summary>The main shoot's radius at its base and at its tip, in metres; side shoots are thinner.</summary>
    public (double Base, double Tip) ShootRadius { get; init; } = (0.0025, 0.0009);

    /// <summary>A current-year shoot's linear albedo.</summary>
    public double3 Shoot { get; init; } = new(0.12, 0.075, 0.04);

    /// <summary>The older wood's linear albedo, at the main shoot's base.</summary>
    public double3 Wood { get; init; } = new(0.13, 0.115, 0.1);

    /// <summary>A leaf that shows less than this share of itself behind the others is dropped, 0 to 1 (SpeedTree's overlap removal).</summary>
    public double DropBelow { get; init; } = 0.15;

    /// <summary>How far the baked normals follow one outward dome instead of each leaf's own, 0 to 1: SpeedTree's unified normals.</summary>
    public double Unify { get; init; } = 0.6;

    /// <summary>The dome's tilt at the cell's edge, 0 to 1.2.</summary>
    public double Bulge { get; init; } = 0.6;

    /// <summary>Twigs fanned from one base in the dense cell, cell 3, which merged cards show: 2 to 6.</summary>
    public int Fan { get; init; } = 3;

    /// <summary>The species' reference statistics; not part of the key.</summary>
    public TwigTargets Targets { get; init; } = TwigSpecies.BroadleafTargets;

    /// <inheritdoc/>
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write(Size);
        WriteShape(ref writer);
    }

    // Every field but the Seed and size, the leaves' with the Leaf Generator's Version and Look Revision: what a Leaf
    // Cluster atlas's texture op stores, so a change in the leaves changes the atlas's key.
    internal void WriteShape(ref RecipeWriter writer)
    {
        writer.Write(Side);
        writer.Write(LeafGenerator.CurrentVersion);
        writer.Write(LeafGenerator.CurrentLookRevision);
        Leaves.WriteShape(ref writer);
        writer.Write((int)Arrangement);
        writer.Write(Length.Min);
        writer.Write(Length.Max);
        writer.Write(Internode.Min);
        writer.Write(Internode.Max);
        writer.Write(SpurShare);
        writer.Write(SpurLeaves.Min);
        writer.Write(SpurLeaves.Max);
        writer.Write(SpurLength.Min);
        writer.Write(SpurLength.Max);
        writer.Write(SideShoots.Min);
        writer.Write(SideShoots.Max);
        writer.Write(SideShootAngle);
        writer.Write(SideShootLength.Min);
        writer.Write(SideShootLength.Max);
        writer.Write(Orders);
        writer.Write(Zigzag);
        writer.Write(LeafAngle.Min);
        writer.Write(LeafAngle.Max);
        writer.Write(Inclination.Min);
        writer.Write(Inclination.Max);
        writer.Write(Droop);
        writer.Write(Fold);
        writer.Write(Twist);
        writer.Write(TipScale);
        writer.Write(NeedleDensity);
        writer.Write(NeedleAngle);
        writer.Write(Flatten);
        writer.Write(ShootRadius.Base);
        writer.Write(ShootRadius.Tip);
        foreach (var colour in (ReadOnlySpan<double3>)[Shoot, Wood])
        {
            writer.Write(colour.X);
            writer.Write(colour.Y);
            writer.Write(colour.Z);
        }

        writer.Write(DropBelow);
        writer.Write(Unify);
        writer.Write(Bulge);
        writer.Write(Fan);
    }
}

/// <summary>
/// The sample's twigs, one per tree species, with the reference statistics and shoot measurements of N5b's Reference
/// Set (docs/research/nature-twig-generator.md). Each takes its leaves from <see cref="LeafSpecies"/>.
/// </summary>
public static class TwigSpecies
{
    /// <summary>A broadleaf's, from European beech: 30 to 110 leaves on a 0.5 m spray of several shoots, distichous, short petioles.</summary>
    public static readonly TwigTargets BroadleafTargets = new((30, 110), (0.2, 0.42), (0.27, 0.6));

    /// <summary>A birch's, from silver birch: 40 to 130 leaves on a 0.4 m spray, mostly on short shoots, long petioles, open: little overlap.</summary>
    public static readonly TwigTargets BirchTargets = new((40, 130), (0.15, 0.36), (0.27, 0.6));

    /// <summary>A conifer's spray, from Norway spruce: 10,000 to 40,000 needles on a 0.55 m spray.</summary>
    public static readonly TwigTargets ConiferTargets = new((10_000, 40_000), (0.26, 0.45), (0.32, 0.6));

    /// <summary>
    /// A beech-like broadleaf's spray: zigzag shoots with distichous leaves facing the light in a mosaic, short shoots of
    /// two or three leaves on the main shoot's older part, three to five side shoots; the default Recipe.
    /// </summary>
    public static TwigRecipe Broadleaf(Seed seed) => new() { Seed = seed };

    /// <summary>
    /// A birch-like twig: a slender, dark shoot with most leaves on short shoots of two or three, on long petioles that
    /// let the blades hang and turn, so the cluster is open.
    /// </summary>
    public static TwigRecipe Birch(Seed seed) => new()
    {
        Seed = seed,
        Side = 0.4,
        Leaves = LeafSpecies.Birch(seed),
        Length = (0.82, 0.95),
        Internode = (0.012, 0.025),
        SpurShare = 0.75,
        SpurLeaves = (2, 3),
        SpurLength = (0.006, 0.02),
        SideShoots = (3, 5),
        SideShootAngle = 0.45,
        SideShootLength = (0.55, 0.9),
        Zigzag = 0.08,
        LeafAngle = (0.6, 1.2),
        Inclination = (0.3, 0.7),
        Droop = 0.4,
        Fold = 0.08,
        Twist = 0.45,
        TipScale = 0.9,
        ShootRadius = (0.0018, 0.0006),
        Shoot = new double3(0.07, 0.035, 0.025),
        Wood = new double3(0.09, 0.06, 0.05),
        Targets = BirchTargets,
    };

    /// <summary>
    /// A spruce-like spray: an orange-brown shoot with alternate side shoots, and their own, longest low down, all
    /// clothed in needles spiralling round them and turned partly to the sides.
    /// </summary>
    public static TwigRecipe Conifer(Seed seed) => new()
    {
        Seed = seed,
        Side = 0.55,
        Leaves = LeafSpecies.Needle(seed),
        Arrangement = TwigArrangement.Spiral,
        Length = (0.85, 0.95),
        Internode = (0.015, 0.03),
        SideShoots = (14, 16),
        SideShootAngle = 1.05,
        SideShootLength = (0.55, 0.9),
        Orders = 2,
        Zigzag = 0.04,
        TipScale = 0.8,
        NeedleDensity = 3_000,
        NeedleAngle = 0.75,
        Flatten = 0.85,
        ShootRadius = (0.003, 0.0012),
        Shoot = new double3(0.17, 0.085, 0.035),
        Wood = new double3(0.12, 0.07, 0.04),
        Unify = 0.5,
        Targets = ConiferTargets,
    };
}
