using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>How a <see cref="TreeRecipe"/>'s Tree Skeleton grows.</summary>
public enum TreeGrowth
{
    /// <summary>Weber and Penn's parametric stems: a leader with tiers of limbs and twigs, for conifers.</summary>
    WeberPenn,

    /// <summary>Runions et al.'s space colonisation: limbs grow towards points in the crown, for broadleaves.</summary>
    SpaceColonisation,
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
/// Lengths are in metres, angles in radians. The defaults make a 12 m broadleaf; <see cref="TreeSpecies"/> holds the
/// sample's species. Fields of one <see cref="Growth"/> are ignored by the other but still key the Recipe.
/// </remarks>
/// <example>
/// <code>
/// var oak = TreeSpecies.Broadleaf(Seed.From(5)) with { Height = 14 };
/// TreeBundle tree = new TreeGenerator().Generate(oak, context);
/// </code>
/// </example>
public readonly record struct TreeRecipe : IRecipe
{
    /// <summary>Creates the default Recipe: a 12 m broadleaf grown by space colonisation.</summary>
    public TreeRecipe()
    {
    }

    /// <summary>Picks the tree: its lean, limbs, crown points and leaf placement.</summary>
    public Seed Seed { get; init; }

    /// <summary>How the skeleton grows.</summary>
    public TreeGrowth Growth { get; init; } = TreeGrowth.SpaceColonisation;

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

    /// <summary>Space colonisation: the length of one growth step, in metres.</summary>
    public float SegmentLength { get; init; } = 0.3f;

    /// <summary>Space colonisation: a point is reached within this many segment lengths.</summary>
    public float KillDistance { get; init; } = 2;

    /// <summary>Space colonisation: a point pulls nodes within this many segment lengths.</summary>
    public float InfluenceRadius { get; init; } = 6;

    /// <summary>Space colonisation: a pull upwards (positive) or downwards (negative) added to each step.</summary>
    public float Tropism { get; init; } = 0.1f;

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

    /// <summary>
    /// The triangle budget of each Detail Level: at least <see cref="TreeGenerator.MinLevelBudget"/> each, and none over
    /// the level before it.
    /// </summary>
    public DetailBudgets Details { get; init; } = DetailBudgets.Tree;

    /// <summary>The bark material, drawn on material slot <see cref="TreeGenerator.BarkSlot"/>.</summary>
    public MaterialRecipe Bark { get; init; } = MaterialRecipe.From(MaterialTemplate.Bark, Seed.From(1), 1024);

    /// <summary>The leaf material, a 2 × 2 atlas drawn on slot <see cref="TreeGenerator.LeafSlot"/>.</summary>
    public MaterialRecipe Leaves { get; init; } = MaterialRecipe.From(MaterialTemplate.Leaf, Seed.From(2), 1024);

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
        writer.Write(Details);
        writer.Write(Bark);
        writer.Write(Leaves);
    }
}

/// <summary>The sample's tree species, each a <see cref="TreeRecipe"/> written in C#.</summary>
public static class TreeSpecies
{
    /// <summary>A broad, rounded deciduous tree grown by space colonisation, about 12 m tall.</summary>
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
        Bark = MaterialRecipe.From(MaterialTemplate.Bark, Seed.From(11), 1024),
        Leaves = MaterialRecipe.From(MaterialTemplate.Leaf, Seed.From(12), 1024),
    };

    /// <summary>A slender birch-like tree: a tall, narrow crown of thin, drooping limbs, about 15 m tall.</summary>
    /// <param name="seed">Picks the individual.</param>
    /// <returns>The Recipe.</returns>
    public static TreeRecipe Birch(Seed seed) => new()
    {
        Seed = seed,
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
        Bark = MaterialRecipe.From(MaterialTemplate.Bark, Seed.From(21), 1024),
        Leaves = MaterialRecipe.From(MaterialTemplate.Leaf, Seed.From(22), 1024),
    };
}
