using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>
/// Grows a bush from a <see cref="BushRecipe"/> on the tree code: a Tree Skeleton of stems rising from one root into a
/// crown by space colonisation, a near and a far Detail Level of stem tubes and dense leaf cards with the Wind Word in
/// every vertex, and an Impostor request.
/// </summary>
/// <remarks>
/// <para>
/// The skeleton, meshing, leaf merge and wind are <see cref="TreeGenerator"/>'s: the trunk is a stub at the root, so
/// every stem is an order-1 limb that sways (docs/design/flora-generators.md, "Bushes"). Level 0 is the near mesh;
/// one far mesh, merged from Level 0's leaves to cast the same silhouette, is Levels 1, 2 and 3 alike, and the
/// Impostor takes over from it. Bushes are small and many, so a third mesh would only cost memory
/// (docs/research/small-flora.md).
/// </para>
/// <para>
/// Submeshes use <see cref="TreeGenerator.BarkSlot"/> for the stems and <see cref="TreeGenerator.LeafSlot"/> for the
/// leaves. The scratch memory needs about 450 bytes per triangle of Level 0's budget plus 2 MiB; 4 MiB holds the
/// default budgets. Apart from its output's own arrays, a run allocates nothing.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var context = new GenContext(new GenScratch(4 &lt;&lt; 20));
/// TreeBundle bush = new BushGenerator().Generate(BushSpecies.Shrub(Seed.From(3)), context);
/// </code>
/// </example>
[Deterministic]
public sealed class BushGenerator : Generator<BushRecipe, TreeBundle>
{
    // Level 0 hands over at a quarter of the screen's height: about 5 m away for a 1.4 m bush at 60 degrees.
    private const float NearSwitchHeight = 0.25f;

    // The skeleton's and the colliders', whoever makes them (BushColliderGenerator).
    internal const int GameplayVersion = 1;

    /// <inheritdoc />
    public override string Id => "bush";

    /// <inheritdoc />
    public override int Version => GameplayVersion;

    /// <inheritdoc />
    public override int LookRevision => 1;

    /// <inheritdoc />
    /// <exception cref="ArgumentOutOfRangeException">A Recipe field is out of its range; the message names it.</exception>
    public override TreeBundle Generate(in BushRecipe recipe, in GenContext context)
    {
        var skeleton = Grow(recipe, context);
        var scratch = context.Scratch;
        var shape = Shape(recipe);

        // The far mesh is within every later level's budget; they do not rise, so Level 3's is the least.
        var details = recipe.Details;
        ReadOnlySpan<TreeMesher.MeshLevel> plan =
        [
            new(details.Of(0), 0, 0.25f, NearSwitchHeight),
            new(details.Of(3), 2, 0.1f, ImpostorRequest.DefaultSwitchScreenHeight),
        ];
        var levels = new DetailLevel[MeshBundle.LevelCount];
        TreeMesher.Build(skeleton, shape, scratch, plan, levels, context);
        levels[2] = levels[3] = levels[1];

        var mesh = MeshBundle.Create(levels, details, Fit(skeleton, recipe), ImpostorRequest.For(Vector3.Zero));
        return new TreeBundle(mesh, skeleton.ToSkeleton(), recipe.WindStiffness);
    }

    // The bush before any mesh: its Gameplay stage (ADR 0029), with Fit.
    internal static SkeletonDraft Grow(in BushRecipe recipe, in GenContext context)
    {
        Validate(recipe);
        var scratch = context.Scratch;
        var (nodes, limbs) = SpaceColonisation.Capacity;
        var skeleton = SkeletonDraft.Take(scratch, nodes, limbs);
        SpaceColonisation.Grow(ref skeleton, Shape(recipe), scratch, recipe.Stems, recipe.ShellBias);
        skeleton.Finish(recipe.Seed, recipe.Height);
        context.ThrowIfCancelled();
        return skeleton;
    }

    internal static PhysicsDescription Fit(scoped in SkeletonDraft skeleton, in BushRecipe recipe)
    {
        var physics = TreePhysics.Fit(skeleton, TreeColliders.None, recipe.Height);
        if (!recipe.Blocks)
        {
            return physics;
        }

        // One upright capsule around the stems and the crown's lower part, so the bush stops a walker.
        var radius = Math.Min(0.6f * recipe.Spread * recipe.Height, 0.4f * recipe.Height);
        var top = Math.Max(radius, (0.75f * recipe.Height) - radius);
        ReadOnlySpan<CapsuleCollider> capsule = [new CapsuleCollider(new Vector3(0, radius, 0), new Vector3(0, top, 0), radius)];
        return new PhysicsDescription(physics.Mass, physics.CentreOfMass, capsules: capsule);
    }

    // The tree Recipe the shared code reads: a crown from near the ground, the root as thick as its stems by the pipe
    // model. `default` skips the tree's material defaults, which the skeleton and mesher never read, and its Leaf
    // Clusters: a bush's cards are single leaves, sized by its budget.
    private static TreeRecipe Shape(in BushRecipe recipe)
    {
        const float pipe = 2.5f;
        return default(TreeRecipe) with
        {
            Seed = recipe.Seed,
            Growth = TreeGrowth.SpaceColonisation,
            Height = recipe.Height,
            TrunkRadius = recipe.StemRadius * (float)DetMath.Pow(recipe.Stems, 1.0 / pipe),
            CrownBase = 0.1f,
            CrownRadius = recipe.Spread,
            AttractionPoints = recipe.AttractionPoints,
            SegmentLength = recipe.SegmentLength,
            KillDistance = 2,
            InfluenceRadius = 6,
            Tropism = 0.15f,
            PipeExponent = pipe,
            LeafAreaIndex = recipe.LeafAreaIndex,
            LeafLimbRadius = 4,
            BarkTileMetres = 0.25f,
            WindStiffness = recipe.WindStiffness,
            Colliders = TreeColliders.None,
            Details = recipe.Details,
        };
    }

    private static void Validate(in BushRecipe recipe)
    {
        Range(recipe.Height, 0.1f, 10, nameof(BushRecipe.Height));
        Range(recipe.Spread, 0.1f, 2, nameof(BushRecipe.Spread));
        Range(recipe.StemRadius, 0.001f, 0.2f, nameof(BushRecipe.StemRadius));
        Range(recipe.ShellBias, 0, 0.9f, nameof(BushRecipe.ShellBias));
        Range(recipe.SegmentLength, 0.005f, 1, nameof(BushRecipe.SegmentLength));
        Range(recipe.LeafAreaIndex, 0, 20, nameof(BushRecipe.LeafAreaIndex));
        Range(recipe.WindStiffness, 0, 10, nameof(BushRecipe.WindStiffness));
        Count(recipe.Stems, 2, 32, nameof(BushRecipe.Stems));
        Count(recipe.AttractionPoints, 1, SpaceColonisation.MaxNodes, nameof(BushRecipe.AttractionPoints));
        var details = recipe.Details;
        if (details.Of(0) > 200_000 || details.Of(3) < TreeGenerator.MinLevelBudget
            || details.Of(1) > details.Of(0) || details.Of(2) > details.Of(1) || details.Of(3) > details.Of(2))
        {
            throw new ArgumentOutOfRangeException(
                nameof(recipe),
                details,
                $"A bush's Detail Levels need budgets of {TreeGenerator.MinLevelBudget} to 200,000 triangles, none over the level before it, such as DetailBudgets.Bush; a low-poly Level 3 gets a quarter of Level3.");
        }

        if (recipe.Bark.Graph is null || recipe.Leaves.Graph is null)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), "A bush needs its Bark and Leaves material Recipes, such as MaterialRecipe.From(MaterialTemplate.Leaf, seed, 1024).");
        }

        static void Range(float value, float min, float max, string name)
        {
            if (!(value >= min && value <= max))
            {
                throw new ArgumentOutOfRangeException(name, value, $"BushRecipe.{name} must be from {min} to {max}.");
            }
        }

        static void Count(int value, int min, int max, string name)
        {
            if (value < min || value > max)
            {
                throw new ArgumentOutOfRangeException(name, value, $"BushRecipe.{name} must be from {min} to {max}.");
            }
        }
    }
}
