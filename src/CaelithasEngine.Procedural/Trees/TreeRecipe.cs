using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bark;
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

/// <summary>
/// The coarse light a tree grows in: the Recipe never sees its real neighbours, so trees stay instanced and cached,
/// and a forest picks one of these per tree from the stand's density around it.
/// </summary>
public enum TreeLight
{
    /// <summary>Open-grown: light reaches the crown from every side, so it keeps limbs low.</summary>
    Open,

    /// <summary>
    /// At a forest edge: neighbours as tall as the tree stand on its −X side, open ground on its +X side. The crown
    /// grows out over the open side and sheds its shaded limbs on the forest side; turn the instance so +X faces the clearing.
    /// </summary>
    Edge,

    /// <summary>Inside a closed stand: neighbours as tall as the tree on every side, so lower limbs are shed and the bole is clear.</summary>
    Interior,
}

/// <summary>The shape of a self-organised tree's crown envelope, outside which no bud is lit.</summary>
public enum TreeCrown
{
    /// <summary>An ellipsoid from the crown base to the top, its lower half a cylinder down to the ground: a broadleaf's dome.</summary>
    Rounded,

    /// <summary>A cone from its full radius at the crown base to a point at the top, a cylinder below: a spruce's spire.</summary>
    Conical,
}

/// <summary>How an axis of a self-organised tree continues from one growth unit to the next.</summary>
public enum TreeAxes
{
    /// <summary>Its terminal bud goes on growing, so the axis stays straight: a spruce's leader and limbs.</summary>
    Monopodial,

    /// <summary>
    /// Its terminal bud dies at the end of each growth unit and the last lateral bud takes over, so the axis zig-zags
    /// from unit to unit: a beech's or a birch's shoots.
    /// </summary>
    Sympodial,
}

/// <summary>
/// The architecture of one order of a self-organised tree's axes (Hallé and Oldeman's terms): how it continues, where
/// its lateral buds sit, at what angle they leave it, and how gravity bends it as the tree grows.
/// </summary>
/// <remarks>Angles are in radians. The defaults are monopodial axes with one bud a node in a golden-angle spiral, leaving at 0.8 rad, a little upright when young and drooping late.</remarks>
public readonly record struct TreeOrder : IRecipe
{
    /// <summary>Creates the default order: monopodial axes leaving at 0.8 rad in a golden-angle spiral, one bud a node.</summary>
    public TreeOrder()
    {
    }

    /// <summary>Monopodial or sympodial.</summary>
    public TreeAxes Axes { get; init; } = TreeAxes.Monopodial;

    /// <summary>A lateral of this order leaves its parent axis at this angle, from 0 to π. Ignored for the trunk.</summary>
    public float Angle { get; init; } = 0.8f;

    /// <summary>
    /// The turn about the axis between successive lateral buds (continuous branching) or successive whorls (rhythmic),
    /// from 0 to 2π: 2.4 (the golden angle) for a spiral, π for two ranks. On a limb or twig the turn counts from the
    /// horizontal, so π lays its laterals flat to either side, as a beech's or a spruce's spray.
    /// </summary>
    public float Divergence { get; init; } = 2.399963f;

    /// <summary>
    /// 0 for continuous branching, one lateral bud at every node; from 1 to 8 for rhythmic branching, this many buds in a
    /// whorl at the top of each growth unit and none between, as a spruce's tiers.
    /// </summary>
    public int Whorl { get; init; }

    /// <summary>
    /// This order's internode as a share of the growth step, from 0.25 to 1: a spruce's limbs grow units a third as
    /// long as its leader's, so its crown tapers to a spire.
    /// </summary>
    public float Internode { get; init; } = 1;

    /// <summary>
    /// A young tree's pull on this order's new internodes, from −1 to 1: positive grows them up (orthotropic), about 0
    /// keeps their angle (plagiotropic), negative hangs them (pendulous). It moves towards <see cref="LateGravitropism"/>
    /// as the tree grows.
    /// </summary>
    public float Gravitropism { get; init; } = 0.15f;

    /// <summary>The pull on this order's new internodes once the tree is at its full height, from −1 to 1.</summary>
    public float LateGravitropism { get; init; } = -0.05f;

    /// <inheritdoc />
    public void Write(ref RecipeWriter writer)
    {
        writer.Write((int)Axes);
        writer.Write(Angle);
        writer.Write(Divergence);
        writer.Write(Whorl);
        writer.Write(Internode);
        writer.Write(Gravitropism);
        writer.Write(LateGravitropism);
    }
}

/// <summary>
/// What a species' branches measure, by order, from its Reference Set: the tests and Preview's flora report hold the
/// skeleton's <see cref="TreeSkeleton.Branching"/> to them. They do not change the output, so they are not part of the
/// Recipe's key. A range of 0 to 0 means "none".
/// </summary>
/// <param name="Angle">Each order's mean insertion angle from its parent axis, in degrees: order 1, then order 2.</param>
/// <param name="LengthRatio">Each order's mean length over its parent axis's length: order 1, then order 2.</param>
/// <param name="WidthRatio">Each order's mean base radius over its parent's radius where it leaves it: order 1, then order 2.</param>
public readonly record struct TreeTargets(
    ((double Min, double Max) Order1, (double Min, double Max) Order2) Angle,
    ((double Min, double Max) Order1, (double Min, double Max) Order2) LengthRatio,
    ((double Min, double Max) Order1, (double Min, double Max) Order2) WidthRatio);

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

    /// <summary>Self-organising growth: the crown envelope's shape.</summary>
    public TreeCrown Crown { get; init; } = TreeCrown.Rounded;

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
    /// Self-organising growth: the top share of the height, from 0 to 1, in which no limb on the trunk is shed, however
    /// dark. Whorls stand close under the leader and shade each other while they are young; without this a spruce loses
    /// whole whorls there and shows a bare pole under its tip.
    /// </summary>
    public float KeptTop { get; init; }

    /// <summary>
    /// Self-organising growth: how much longer the limbs' and twigs' internodes are in the <see cref="KeptTop"/> than
    /// their <see cref="TreeOrder.Internode"/>, from 1 to 4 and at most a whole step; it fades to 1 over as much height
    /// again below. A spruce's youngest whorls reach out fast, so its spire is broad and dense at once.
    /// </summary>
    public float TopVigour { get; init; } = 1;

    /// <summary>
    /// Self-organising growth, a conical crown: how much fuller than a straight cone the envelope's top half is, from 0
    /// to 4. 0 is a straight cone; 2.3 is about 2.5 times as wide as one a tenth of the way down, as a Norway spruce's spire is.
    /// </summary>
    public float Shoulder { get; init; }

    /// <summary>
    /// Self-organising growth: how much shade each internode's leaves cast on the buds below, from 0.1 to 2, 1 for a
    /// beech's. Below 1 suits sparse, small-leaved crowns such as a birch's, whose lower limbs then keep their light. A
    /// stand (<see cref="Light"/>) is of the tree's own kind, so it darkens the stand's shade too, unless
    /// <see cref="StandShade"/> says otherwise.
    /// </summary>
    public float LeafShade { get; init; } = 1;

    /// <summary>
    /// Self-organising growth: how dark a closed stand of the tree's kind is (<see cref="Light"/>), from 0.1 to 2, 1 for
    /// a beech stand's; 0 takes <see cref="LeafShade"/>. A dense crown need not make a dark stand: closed Norway spruce
    /// lets about 4% of the sky's light reach the floor and beech 1.3%, so a spruce stand is about 0.74 of a beech's,
    /// ln 0.04 / ln 0.013 (docs/research/nature-forest-light.md). The spruce takes 0.5, lighter still, as its own dense
    /// crown shades its low limbs too: that brings its stand-grown live crown to 0.65 of its height, within the measured 0.62
    /// to 0.75 (docs/research/nature-forest-context.md). At 0.8 it held only by needles inside the trunk.
    /// </summary>
    public float StandShade { get; init; }

    /// <summary>Self-organising growth: the trunk's architecture; its <see cref="TreeOrder.Angle"/> is unused.</summary>
    public TreeOrder TrunkAxis { get; init; } = new();

    /// <summary>Self-organising growth: the architecture of the limbs on the trunk, order 1.</summary>
    public TreeOrder LimbAxis { get; init; } = new() { Axes = TreeAxes.Sympodial };

    /// <summary>Self-organising growth: the architecture of every finer order, the limbs' laterals and theirs.</summary>
    public TreeOrder TwigAxis { get; init; } = new() { Axes = TreeAxes.Sympodial };

    /// <summary>
    /// Self-organising growth: the share of the height, from 0 to 1, past which the tree reiterates: limbs on the trunk
    /// grow upright as the trunk does and the leader loses its lead, so an old crown becomes several. 1 never.
    /// </summary>
    public float ReiterationAge { get; init; } = 1;

    /// <summary>
    /// Self-organising growth: how strongly a young tree's shoots turn towards the least shaded way, from 0 to 2. It
    /// moves towards <see cref="LatePhototropism"/> as the tree grows.
    /// </summary>
    public float Phototropism { get; init; } = 0.3f;

    /// <summary>Self-organising growth: how strongly shoots turn towards light once the tree is at its full height, from 0 to 2.</summary>
    public float LatePhototropism { get; init; } = 0.3f;

    /// <summary>
    /// Self-organising growth: the light the tree grows in. Neighbours shade it from the side as a stand as tall as
    /// the tree would, so its shaded lower limbs are shed: an interior tree keeps a high crown and a clear bole.
    /// </summary>
    public TreeLight Light { get; init; } = TreeLight.Open;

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
    /// The cards count from <see cref="LeafClusterFootprint"/>, the atlas's measured coverage, and the mesher matches
    /// each Detail Level's silhouette to Level 0's by where it says a card's leaves are, so give the footprint of the
    /// atlas in <see cref="Leaves"/>.
    /// </remarks>
    public float LeafCluster { get; init; } = 0.5f;

    /// <summary>
    /// Where the leaf-cluster atlas's leaves are, measured: Level 0 counts its cards by its coverage, and the coarser
    /// levels keep Level 0's silhouette by its blocks. Unused for single leaves.
    /// </summary>
    /// <remarks>
    /// <see cref="LeafClusterFootprint.Splatted"/> for <see cref="MaterialTemplate.Twig"/> and
    /// <see cref="MaterialTemplate.Needles"/>, a <see cref="TreeSpecies"/> preset's for its baked atlas, such as
    /// <see cref="TreeSpecies.BeechFootprint"/>, or <see cref="LeafClusterFootprint.Measure"/> of your own atlas.
    /// </remarks>
    public LeafClusterFootprint LeafClusterFootprint { get; init; } = LeafClusterFootprint.Splatted;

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

    /// <summary>The species' branch statistics by order from its Reference Set; not part of the key.</summary>
    public TreeTargets Targets { get; init; } = TreeSpecies.BeechTargets;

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
        writer.Write(Phototropism);
        writer.Write((int)Light);
        writer.Write(LeafShade);
        writer.Write(StandShade);
        writer.Write(LatePhototropism);
        writer.Write(TrunkAxis);
        writer.Write(LimbAxis);
        writer.Write(TwigAxis);
        writer.Write(ReiterationAge);
        writer.Write((int)Crown);
        writer.Write(LeafClusterFootprint);
        writer.Write(KeptTop);
        writer.Write(TopVigour);
        writer.Write(Shoulder);
    }
}

/// <summary>
/// The sample's tree species, each a <see cref="TreeRecipe"/> written in C#: its architecture (Hallé and Oldeman's
/// model), branch angles by order and light response from its Reference Set, with the targets its branches are held to
/// (docs/research/nature-species-architecture.md).
/// </summary>
public static class TreeSpecies
{
    /// <summary>
    /// European beech's branch targets by order, open-grown: limbs ascend at 31° to 56° in measured stands, widened;
    /// lengths and widths are estimates from the Reference Set's leafless crowns (no measured numbers were found).
    /// </summary>
    public static readonly TreeTargets BeechTargets = new(((30, 60), (35, 75)), ((0.2, 0.5), (0.3, 0.7)), ((0.35, 0.7), (0.5, 0.9)));

    /// <summary>
    /// Silver birch's branch targets by order, open-grown: ascending limbs and wide-angled hanging branchlets, from the
    /// Reference Set's photographs; no measured numbers by order were found.
    /// </summary>
    public static readonly TreeTargets BirchTargets = new(((25, 55), (40, 85)), ((0.25, 0.5), (0.2, 0.5)), ((0.3, 0.7), (0.5, 0.9)));

    /// <summary>
    /// Norway spruce's branch targets by order, open-grown: limbs at 83° to 84° measured, laterals at 40° to 70°;
    /// lengths and widths are estimates from the Reference Set's crowns.
    /// </summary>
    public static readonly TreeTargets SpruceTargets = new(((70, 95), (40, 70)), ((0.1, 0.3), (0.1, 0.35)), ((0.1, 0.3), (0.25, 0.6)));

    /// <summary>The beech's twigs, <see cref="TwigSpecies.Broadleaf"/>: <see cref="Broadleaf"/>'s leaf atlas, baked from N5a's beech leaves.</summary>
    public static readonly TwigRecipe BeechTwigs = TwigSpecies.Broadleaf(Seed.From(2));

    /// <summary>The spruce's sprays, <see cref="TwigSpecies.Conifer"/>: <see cref="Conifer"/>'s leaf atlas.</summary>
    public static readonly TwigRecipe SpruceTwigs = TwigSpecies.Conifer(Seed.From(12));

    /// <summary>The birch's twigs, <see cref="TwigSpecies.Birch"/>: <see cref="Birch"/>'s leaf atlas.</summary>
    public static readonly TwigRecipe BirchTwigs = TwigSpecies.Birch(Seed.From(22));

    /// <summary>
    /// <see cref="BeechTwigs"/>' footprint, measured on its atlas at 1,024 texels: 0.29 of a one-twig cell, a third
    /// less than a splatted atlas's 0.4, as leaves at their true size cover.
    /// </summary>
    public static readonly LeafClusterFootprint BeechFootprint = new(
        [0, 6, 7, 0, 4, 13, 10, 1, 6, 15, 13, 3, 2, 7, 5, 0],
        [1, 12, 7, 0, 11, 19, 18, 9, 13, 20, 19, 8, 1, 4, 6, 0]);

    /// <summary><see cref="SpruceTwigs"/>' footprint, measured on its atlas at 1,024 texels: 0.36 of a one-twig cell.</summary>
    public static readonly LeafClusterFootprint SpruceFootprint = new(
        [3, 6, 2, 1, 11, 18, 17, 7, 5, 18, 16, 3, 0, 4, 3, 0],
        [7, 9, 9, 6, 13, 20, 20, 13, 8, 15, 17, 3, 0, 0, 0, 0]);

    /// <summary><see cref="BirchTwigs"/>' footprint, measured on its atlas at 1,024 texels: 0.22 of a one-twig cell, the most open.</summary>
    public static readonly LeafClusterFootprint BirchFootprint = new(
        [0, 5, 5, 0, 0, 12, 8, 0, 4, 12, 9, 1, 2, 6, 4, 1],
        [0, 10, 7, 1, 5, 17, 18, 10, 10, 19, 19, 7, 1, 1, 7, 1]);

    /// <summary>The beech's bark, <see cref="BarkSpecies.Broadleaf"/> at 1,024 texels over its 0.8 m tile: 1,280 texels a metre.</summary>
    public static readonly BarkRecipe BeechBark = BarkSpecies.Broadleaf(Seed.From(1)) with { Size = 1024 };

    /// <summary>The spruce's bark, <see cref="BarkSpecies.Conifer"/> at 1,024 texels.</summary>
    public static readonly BarkRecipe SpruceBark = BarkSpecies.Conifer(Seed.From(11)) with { Size = 1024 };

    /// <summary>The birch's white stem, <see cref="BarkSpecies.Birch"/> at 1,024 texels.</summary>
    public static readonly BarkRecipe BirchBark = BarkSpecies.Birch(Seed.From(21)) with { Size = 1024 };

    /// <summary>
    /// A European beech grown in the open, about 12 m tall: Troll's model, with sympodial limbs ascending from a
    /// straight trunk, their finest shoots two-ranked in sloping sprays, under a decurrent, rounded crown that
    /// reiterates as it ages.
    /// </summary>
    /// <param name="seed">Picks the individual.</param>
    /// <returns>The Recipe.</returns>
    public static TreeRecipe Broadleaf(Seed seed) => new()
    {
        Seed = seed,
        CrownBase = 0.18f,
        ApicalControl = 0.53f,
        TrunkAxis = new() { Axes = TreeAxes.Monopodial, Gravitropism = 0.15f, LateGravitropism = -0.05f },
        LimbAxis = new() { Axes = TreeAxes.Sympodial, Angle = 0.85f, Gravitropism = 0.05f, LateGravitropism = -0.1f },
        TwigAxis = new() { Axes = TreeAxes.Sympodial, Angle = 0.9f, Divergence = MathF.PI, Gravitropism = 0, LateGravitropism = -0.1f },
        ShedThreshold = 0.12f,
        ReiterationAge = 0.7f,
        Targets = BeechTargets,
        Bark = BarkMaterials.Tile(BeechBark),
        BarkTileMetres = (float)BeechBark.TileMetres,
        Leaves = TwigMaterials.Atlas(BeechTwigs),
        LeafClusterFootprint = BeechFootprint,
    };

    /// <summary>
    /// A Norway spruce grown in the open, about 18 m tall: between Rauh's and Massart's models, a monopodial leader with
    /// a whorl of six near-horizontal limbs each growth unit, their laterals in sloping pairs that hang as they age,
    /// and a conical crown to the ground under a dense spire.
    /// </summary>
    /// <param name="seed">Picks the individual.</param>
    /// <returns>The Recipe.</returns>
    public static TreeRecipe Conifer(Seed seed) => new()
    {
        Seed = seed,
        Height = 18,
        TrunkRadius = 0.32f,
        CrownBase = 0.05f,
        CrownRadius = 0.25f,
        Crown = TreeCrown.Conical,
        ApicalControl = 0.7f,
        ShedThreshold = 0.1f,
        KeptTop = 0.4f,
        TopVigour = 1.6f,
        Shoulder = 2.3f,
        LeafShade = 1.4f,
        StandShade = 0.5f,
        PipeExponent = 2,
        TrunkAxis = new() { Axes = TreeAxes.Monopodial, Whorl = 6, Divergence = 2.399963f, Gravitropism = 0.6f, LateGravitropism = 0.6f },
        LimbAxis = new() { Axes = TreeAxes.Monopodial, Angle = 1.35f, Whorl = 2, Internode = 0.3f, Divergence = 0, Gravitropism = 0.05f, LateGravitropism = -0.1f },
        TwigAxis = new() { Axes = TreeAxes.Monopodial, Angle = 0.9f, Internode = 0.3f, Divergence = MathF.PI, Gravitropism = -0.15f, LateGravitropism = -0.3f },
        Phototropism = 0.15f,
        LatePhototropism = 0.15f,
        LeafAreaIndex = 4,
        LeafLimbRadius = 20,
        FlareStrength = 0.3f,
        Roots = 4,
        RootLength = 3.5f,
        RootRadius = 0.45f,
        ButtressChance = 0.05f,
        LeafCluster = 0.55f,
        Targets = SpruceTargets,
        Bark = BarkMaterials.Tile(SpruceBark),
        BarkTileMetres = (float)SpruceBark.TileMetres,
        Leaves = TwigMaterials.Atlas(SpruceTwigs),
        LeafClusterFootprint = SpruceFootprint,
    };

    /// <summary>
    /// A silver birch grown in the open, about 15 m tall: Rauh's model made sympodial, an excurrent leader, ascending
    /// limbs in a 2/5 spiral and long, thin pendulous branchlets that carry leaves down most of a light, sparse crown.
    /// </summary>
    /// <param name="seed">Picks the individual.</param>
    /// <returns>The Recipe.</returns>
    public static TreeRecipe Birch(Seed seed) => new()
    {
        Seed = seed,
        Height = 15,
        TrunkRadius = 0.18f,
        CrownBase = 0.22f,
        CrownRadius = 0.28f,
        SegmentLength = 0.35f,
        ApicalControl = 0.5f,
        ShedThreshold = 0.18f,
        LeafShade = 0.65f,
        TrunkAxis = new() { Axes = TreeAxes.Monopodial, Divergence = 2.513274f, Gravitropism = 0.3f, LateGravitropism = 0.15f },
        LimbAxis = new() { Axes = TreeAxes.Sympodial, Angle = 0.85f, Divergence = 2.513274f, Gravitropism = 0.25f, LateGravitropism = 0.1f },
        TwigAxis = new() { Axes = TreeAxes.Sympodial, Angle = 0.9f, Divergence = 2.513274f, Gravitropism = -0.5f, LateGravitropism = -0.7f },
        PipeExponent = 2.8f,
        LeafAreaIndex = 2,
        LeafLimbRadius = 12,
        FlareStrength = 0.2f,
        FlareHeight = 2,
        Roots = 3,
        RootLength = 2.5f,
        RootRadius = 0.4f,
        ButtressChance = 0,
        LeafCluster = 0.4f,
        Targets = BirchTargets,
        Bark = BarkMaterials.Tile(BirchBark),
        BarkTileMetres = (float)BirchBark.TileMetres,
        Leaves = TwigMaterials.Atlas(BirchTwigs),
        LeafClusterFootprint = BirchFootprint,
    };
}
