using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>How a <see cref="TreeRecipe"/>'s Tree Skeleton grows.</summary>
public enum TreeGrowth
{
    /// <summary>Weber and Penn's parametric stems: a leader with tiers of limbs and twigs, for conifers.</summary>
    WeberPenn,

    /// <summary>Runions et al.'s space colonisation: limbs grow towards points in the crown; bushes still grow this way.</summary>
    SpaceColonisation,

    /// <summary>
    /// Palubicki et al.'s self-organising growth, for broadleaves: buds compete for light, resource follows it, and
    /// shaded limbs are shed, so crowns thin inside and a stand-grown tree keeps a clear bole.
    /// </summary>
    SelfOrganising,
}

/// <summary>Which colliders a <see cref="TreeGenerator"/> fits to the Tree Skeleton.</summary>
public enum TreeColliders
{
    /// <summary>None: the tree is mass only.</summary>
    None,

    /// <summary>Four to six capsules up the trunk: enough for a forest.</summary>
    Trunk,

    /// <summary>The trunk's capsules and up to eight on the largest limbs.</summary>
    Limbs,
}

/// <summary>The input of a <see cref="TreeGenerator"/>: a Seed, how the skeleton grows, its crown, leaves, budgets and materials.</summary>
/// <remarks>
/// Lengths are in metres, angles in radians, and the roots' in trunk radii. The defaults make a 12 m open-grown
/// broadleaf by self-organising growth, with a root flare and five surface roots; zero <see cref="FlareStrength"/>, <see cref="Roots"/> and <see cref="RootDepth"/>
/// give a bare trunk standing on the ground. <see cref="TreeSpecies"/> holds the
/// sample's species. Fields of one <see cref="Growth"/> are ignored by the others but still key the Recipe.
/// </remarks>
/// <example>
/// <code>
/// var oak = TreeSpecies.Broadleaf(Seed.From(5)) with { Height = 14 };
/// TreeBundle tree = new TreeGenerator().Generate(oak, context);
/// </code>
/// </example>
public readonly record struct TreeRecipe : IRecipe
{
    /// <summary>Creates the default Recipe: a 12 m open-grown broadleaf grown by self-organising growth.</summary>
    public TreeRecipe()
    {
    }

    /// <summary>Picks the tree: its lean, limbs, crown points and leaf placement.</summary>
    public Seed Seed { get; init; }

    /// <summary>How the skeleton grows.</summary>
    public TreeGrowth Growth { get; init; } = TreeGrowth.SelfOrganising;

    /// <summary>The height of the tree, in metres.</summary>
    public float Height { get; init; } = 12;

    /// <summary>The trunk's radius at the ground, in metres.</summary>
    public float TrunkRadius { get; init; } = 0.3f;

    /// <summary>Where the crown starts, as a share of the height.</summary>
    public float CrownBase { get; init; } = 0.3f;

    /// <summary>The crown's radius, as a share of the height.</summary>
    public float CrownRadius { get; init; } = 0.35f;

    /// <summary>Weber–Penn: limbs on the trunk.</summary>
    public int Limbs { get; init; } = 40;

    /// <summary>Weber–Penn: each limb's angle from the trunk, in radians.</summary>
    public float LimbAngle { get; init; } = 1.3f;

    /// <summary>Weber–Penn: how far a limb bends down over its length, in radians.</summary>
    public float Droop { get; init; } = 0.3f;

    /// <summary>Weber–Penn: twigs on the longest limb; shorter limbs get fewer, but at least one unless this is 0.</summary>
    public int Twigs { get; init; } = 6;

    /// <summary>Space colonisation: attraction points in the crown; more give finer branching.</summary>
    public int AttractionPoints { get; init; } = 1_200;

    /// <summary>
    /// Space colonisation and self-organising growth: the length of one growth step, an internode, in metres.
    /// Self-organising growth takes at least a fiftieth of <see cref="Height"/>.
    /// </summary>
    public float SegmentLength { get; init; } = 0.3f;

    /// <summary>Space colonisation: a point is reached within this many segment lengths.</summary>
    public float KillDistance { get; init; } = 2;

    /// <summary>Space colonisation: a point pulls nodes within this many segment lengths.</summary>
    public float InfluenceRadius { get; init; } = 6;

    /// <summary>Space colonisation: a pull upwards (positive) or downwards (negative) added to each step.</summary>
    public float Tropism { get; init; } = 0.1f;

    /// <summary>
    /// Self-organising growth: apical control, λ in the Borchert–Honda split, from 0.3 to 0.7. At each node resource
    /// splits between the axis and its lateral as λ times the axis's light to 1 − λ times the lateral's: above 0.5 the
    /// leader dominates (excurrent), below it the laterals catch up and the crown spreads (decurrent).
    /// </summary>
    public float ApicalControl { get; init; } = 0.5f;

    /// <summary>
    /// Self-organising growth: a lateral limb is shed when the light its buds gather, over its internodes, falls under
    /// this, from 0 to 1; a bud in open sky gathers 1. Higher thins the crown inside and raises a stand-grown tree's
    /// crown base.
    /// </summary>
    public float ShedThreshold { get; init; } = 0.2f;

    /// <summary>
    /// Self-organising growth: how much shade each internode's leaves cast on the buds below, from 0.1 to 2, 1 for a
    /// beech's. Below 1 suits sparse, small-leaved crowns such as a birch's, whose lower limbs then keep their light.
    /// </summary>
    public float LeafShade { get; init; } = 1;

    /// <summary>Self-organising growth: a lateral bud's angle from its axis, in radians, from 0 to π.</summary>
    public float BranchAngle { get; init; } = 0.8f;

    /// <summary>
    /// Self-organising growth: how strongly a young tree's shoots turn towards the least shaded way, from 0 to 2. It
    /// moves towards <see cref="LatePhototropism"/> as the tree grows.
    /// </summary>
    public float Phototropism { get; init; } = 0.3f;

    /// <summary>Self-organising growth: how strongly shoots turn towards light once the tree is at its full height, from 0 to 2.</summary>
    public float LatePhototropism { get; init; } = 0.3f;

    /// <summary>
    /// Self-organising growth: a young tree's pull on each new internode, upwards when positive, from −1 to 1. It
    /// moves towards <see cref="LateGravitropism"/> as the tree grows, so late shoots can droop.
    /// </summary>
    public float Gravitropism { get; init; } = 0.15f;

    /// <summary>Self-organising growth: the pull on new internodes once the tree is at its full height, from −1 to 1.</summary>
    public float LateGravitropism { get; init; } = -0.05f;

    /// <summary>
    /// Self-organising growth: how much a stand's neighbours, as tall as the tree, shade it from the side, from 0 in
    /// the open to 1 in a closed stand. Shaded lower limbs are shed, so a stand-grown tree has a high crown and a clear bole.
    /// </summary>
    public float StandShade { get; init; }

    /// <summary>The pipe model's exponent: a limb's radius to this power is the sum of its children's, usually 2 to 3.</summary>
    public float PipeExponent { get; init; } = 2.5f;

    /// <summary>One-sided leaf area over the crown's ground area; every Detail Level keeps the same total.</summary>
    public float LeafAreaIndex { get; init; } = 2.5f;

    /// <summary>The bark texture's tile height, in metres.</summary>
    public float BarkTileMetres { get; init; } = 1;

    /// <summary>How stiff the tree is in the wind: 1 is the default, 0 does not move. Passed to the renderer.</summary>
    public float WindStiffness { get; init; } = 1;

    /// <summary>Which colliders to fit.</summary>
    public TreeColliders Colliders { get; init; } = TreeColliders.Limbs;

    /// <summary>How much wider the trunk is at the ground than its <see cref="TrunkRadius"/>, as a share of it: 0 for none, at most 2.</summary>
    public float FlareStrength { get; init; } = 0.5f;

    /// <summary>How high the flare and the roots reach up the trunk, in trunk radii, from 0.5 to 20; at most half the trunk.</summary>
    public float FlareHeight { get; init; } = 3;

    /// <summary>The surface roots or buttresses around the trunk's foot: 0 for none, at most 16.</summary>
    public int Roots { get; init; } = 5;

    /// <summary>How far a root reaches beyond the flare, in trunk radii, from 0.5 to 20; each root varies by a quarter.</summary>
    public float RootLength { get; init; } = 4;

    /// <summary>A root's radius where it leaves the trunk, as a share of <see cref="TrunkRadius"/>, from 0.05 to 1; it tapers to a fifth of that.</summary>
    public float RootRadius { get; init; } = 0.45f;

    /// <summary>
    /// How far below the ground the trunk's foot and every root's tip sink, in trunk radii, from 0 to 10. A Generator
    /// cannot see the terrain, so this hides the seam on a slope: the foot covers slopes whose tangent is up to this over
    /// 1 + <see cref="FlareStrength"/>, 34° by default, and each root's tip sinks as steeply.
    /// </summary>
    public float RootDepth { get; init; } = 1;

    /// <summary>The chance, 0 to 1, that a root is a buttress: a tall, thin plate that climbs to the flare's top.</summary>
    public float ButtressChance { get; init; } = 0.1f;

    /// <summary>
    /// The side of a Level 0 leaf card, in metres, from 0.05 to 4: each card shows one Leaf Cluster of the leaf atlas,
    /// such as a twig of leaves, and the cards together carry the leaf area. <see cref="Leaves"/> must then be a
    /// leaf-cluster atlas, <see cref="MaterialTemplate.Twig"/>, <see cref="MaterialTemplate.Needles"/> or a baked one from
    /// <see cref="TwigMaterials.Atlas"/> with this side as its <see cref="TwigRecipe.Side"/>, whose cell 3 is a dense fan
    /// for merged cards. 0 for single leaves, as a bush's: cards sized by the budget, one leaf a card,
    /// and <see cref="Leaves"/> must then be a single-leaf atlas such as <see cref="MaterialTemplate.Leaf"/>. The
    /// Generator refuses a mismatch either way.
    /// </summary>
    /// <remarks>
    /// The mesher matches each Detail Level's silhouette to Level 0's by where a card's leaves are, from coverage tables
    /// measured on the <see cref="MaterialTemplate.Twig"/> and <see cref="MaterialTemplate.Needles"/> atlases. A baked
    /// atlas or a leaf-cluster graph of your own works, but those levels match its silhouette only as far as its leaves
    /// fall where theirs do: a twig up the card's middle from its bottom edge, its corners empty.
    /// </remarks>
    public float LeafCluster { get; init; } = 0.5f;

    /// <summary>
    /// Space colonisation: leaves grow on limbs up to this many times as thick as the finest twig, from 1 to 100; more
    /// fill the crown's interior, fewer keep leaves at the tips.
    /// </summary>
    public float LeafLimbRadius { get; init; } = 10;

    /// <summary>
    /// The triangle budget of each Detail Level: at least <see cref="TreeGenerator.MinLevelBudget"/> each, and none over
    /// the level before it.
    /// </summary>
    public DetailBudgets Details { get; init; } = DetailBudgets.Tree;

    /// <summary>The bark material, drawn on material slot <see cref="TreeGenerator.BarkSlot"/>.</summary>
    public MaterialRecipe Bark { get; init; } = MaterialRecipe.From(MaterialTemplate.Bark, Seed.From(1), 1024);

    /// <summary>The leaf material, a 2 × 2 atlas drawn on slot <see cref="TreeGenerator.LeafSlot"/>: clusters when <see cref="LeafCluster"/> is above 0, else single leaves.</summary>
    public MaterialRecipe Leaves { get; init; } = MaterialRecipe.From(MaterialTemplate.Twig, Seed.From(2), 1024);

    /// <inheritdoc />
    public void Write(ref RecipeWriter writer)
    {
        writer.Write(Seed);
        writer.Write((int)Growth);
        writer.Write(Height);
        writer.Write(TrunkRadius);
        writer.Write(CrownBase);
        writer.Write(CrownRadius);
        writer.Write(Limbs);
        writer.Write(LimbAngle);
        writer.Write(Droop);
        writer.Write(Twigs);
        writer.Write(AttractionPoints);
        writer.Write(SegmentLength);
        writer.Write(KillDistance);
        writer.Write(InfluenceRadius);
        writer.Write(Tropism);
        writer.Write(PipeExponent);
        writer.Write(LeafAreaIndex);
        writer.Write(BarkTileMetres);
        writer.Write(WindStiffness);
        writer.Write((int)Colliders);
        writer.Write(FlareStrength);
        writer.Write(FlareHeight);
        writer.Write(Roots);
        writer.Write(RootLength);
        writer.Write(RootRadius);
        writer.Write(RootDepth);
        writer.Write(ButtressChance);
        writer.Write(LeafCluster);
        writer.Write(LeafLimbRadius);
        writer.Write(Details);
        writer.Write(Bark);
        writer.Write(Leaves);
        writer.Write(ApicalControl);
        writer.Write(ShedThreshold);
        writer.Write(BranchAngle);
        writer.Write(Phototropism);
        writer.Write(Gravitropism);
        writer.Write(LateGravitropism);
        writer.Write(StandShade);
        writer.Write(LeafShade);
        writer.Write(LatePhototropism);
    }
}

/// <summary>The sample's tree species, each a <see cref="TreeRecipe"/> written in C#.</summary>
public static class TreeSpecies
{
    /// <summary>A broad, rounded deciduous tree grown by self-organising growth in the open, about 12 m tall.</summary>
    /// <param name="seed">Picks the individual.</param>
    /// <returns>The Recipe.</returns>
    public static TreeRecipe Broadleaf(Seed seed) => new() { Seed = seed };

    /// <summary>A spruce-like conifer grown by Weber–Penn tiers, about 18 m tall.</summary>
    /// <param name="seed">Picks the individual.</param>
    /// <returns>The Recipe.</returns>
    public static TreeRecipe Conifer(Seed seed) => new()
    {
        Seed = seed,
        Growth = TreeGrowth.WeberPenn,
        Height = 18,
        TrunkRadius = 0.32f,
        CrownBase = 0.12f,
        CrownRadius = 0.22f,
        Limbs = 56,
        LimbAngle = 1.45f,
        Droop = 0.35f,
        Twigs = 7,
        LeafAreaIndex = 4,
        FlareStrength = 0.3f,
        Roots = 4,
        RootLength = 3.5f,
        RootRadius = 0.45f,
        ButtressChance = 0.05f,
        LeafCluster = 0.55f,
        Bark = MaterialRecipe.From(MaterialTemplate.Bark, Seed.From(11), 1024),
        Leaves = MaterialRecipe.From(MaterialTemplate.Needles, Seed.From(12), 1024),
    };

    /// <summary>
    /// A slender birch-like tree grown by space colonisation: a tall, narrow crown of thin, drooping limbs, about 15 m
    /// tall. It moves to self-organising growth with its species architecture (N7b).
    /// </summary>
    /// <param name="seed">Picks the individual.</param>
    /// <returns>The Recipe.</returns>
    public static TreeRecipe Birch(Seed seed) => new()
    {
        Seed = seed,
        Growth = TreeGrowth.SpaceColonisation,
        Height = 15,
        TrunkRadius = 0.18f,
        CrownBase = 0.35f,
        CrownRadius = 0.2f,
        AttractionPoints = 900,
        SegmentLength = 0.3f,
        InfluenceRadius = 5,
        Tropism = -0.15f,
        PipeExponent = 2.8f,
        LeafAreaIndex = 2,
        FlareStrength = 0.2f,
        FlareHeight = 2,
        Roots = 3,
        RootLength = 2.5f,
        RootRadius = 0.4f,
        ButtressChance = 0,
        LeafCluster = 0.4f,
        Bark = MaterialRecipe.From(MaterialTemplate.Bark, Seed.From(21), 1024),
        Leaves = MaterialRecipe.From(MaterialTemplate.Twig, Seed.From(22), 1024),
    };
}
