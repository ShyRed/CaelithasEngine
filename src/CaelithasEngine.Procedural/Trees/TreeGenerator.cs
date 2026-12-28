using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>
/// Grows a tree from a <see cref="TreeRecipe"/>: a Tree Skeleton with its roots, then four Detail Levels of bark tubes
/// and leaf cards with the Wind Word in every vertex, an Impostor request and colliders fitted to the skeleton.
/// </summary>
/// <remarks>
/// <para>
/// Conifers grow by Weber–Penn and broadleaves by self-organising growth, both written from the papers
/// (docs/research/flora-generators.md, docs/research/nature-self-organising-growth.md). The levels are made by rule from the one skeleton, so their silhouettes and
/// sway agree: each lands just under its budget, and every level keeps the same total leaf area
/// (docs/design/flora-generators.md, "Trees").
/// </para>
/// <para>
/// Submeshes use material slot <see cref="BarkSlot"/> for the bark and <see cref="LeafSlot"/> for the alpha-tested
/// leaves; the materials are the Recipe's <see cref="TreeRecipe.Bark"/> and <see cref="TreeRecipe.Leaves"/>. The
/// scratch memory needs about 450 bytes per triangle of Level 0's budget plus up to 7 MiB for self-organising growth; 16 MiB holds the default
/// budgets. Apart from its output's own arrays, a run allocates nothing.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var context = new GenContext(new GenScratch(16 &lt;&lt; 20));
/// TreeBundle birch = new TreeGenerator().Generate(TreeSpecies.Birch(Seed.From(3)), context);
/// DetailLevel near = birch.Mesh.Levels[0];
/// </code>
/// </example>
[Deterministic]
public sealed class TreeGenerator : Generator<TreeRecipe, TreeBundle>
{
    /// <summary>The material slot of the bark's Submesh.</summary>
    public const uint BarkSlot = 0;

    /// <summary>The material slot of the leaves' Submesh.</summary>
    public const uint LeafSlot = 1;

    /// <summary>The fewest triangles a tree's Detail Level may be given: a trunk and a few leaf cards.</summary>
    public const int MinLevelBudget = 32;

    // The skeleton's and the colliders', whoever makes them (TreeColliderGenerator).
    internal const int GameplayVersion = 8;

    /// <inheritdoc />
    public override string Id => "tree";

    /// <inheritdoc />
    public override int Version => GameplayVersion;

    /// <inheritdoc />
    public override int LookRevision => 5;

    /// <inheritdoc />
    /// <exception cref="ArgumentOutOfRangeException">A Recipe field is out of its range; the message names it.</exception>
    public override TreeBundle Generate(in TreeRecipe recipe, in GenContext context)
    {
        var skeleton = Grow(recipe, context);
        var levels = new DetailLevel[MeshBundle.LevelCount];
        Span<TreeMesher.MeshLevel> plan = stackalloc TreeMesher.MeshLevel[MeshBundle.LevelCount];
        TreeMesher.TreePlan(recipe.Details, plan);
        var caster = TreeMesher.Build(skeleton, recipe, context.Scratch, plan, levels, context, floor: 0, caster: true);
        var physics = TreePhysics.Fit(skeleton, recipe.Colliders, recipe.Height);
        var mesh = MeshBundle.Create(levels, recipe.Details, physics, ImpostorRequest.For(Vector3.Zero), caster);
        return new TreeBundle(mesh, skeleton.ToSkeleton(), recipe.WindStiffness);
    }

    // The tree before any mesh: its Gameplay stage (ADR 0029).
    internal static SkeletonDraft Grow(in TreeRecipe recipe, in GenContext context)
    {
        Validate(recipe);
        var scratch = context.Scratch;
        var (nodes, limbs) = recipe.Growth switch
        {
            TreeGrowth.WeberPenn => WeberPenn.Capacity(recipe),
            TreeGrowth.SelfOrganising => SelfOrganisingGrowth.Capacity,
            _ => SpaceColonisation.Capacity,
        };
        var (rootNodes, roots) = TreeRoots.Capacity(recipe);
        var skeleton = SkeletonDraft.Take(scratch, nodes + rootNodes, limbs + roots);
        switch (recipe.Growth)
        {
            case TreeGrowth.WeberPenn:
                WeberPenn.Grow(ref skeleton, recipe);
                break;
            case TreeGrowth.SelfOrganising:
                SelfOrganisingGrowth.Grow(ref skeleton, recipe, scratch);
                break;
            default:
                SpaceColonisation.Grow(ref skeleton, recipe, scratch);
                break;
        }

        TreeRoots.Grow(ref skeleton, recipe);
        skeleton.Finish(recipe.Seed, recipe.Height);
        context.ThrowIfCancelled();
        return skeleton;
    }

    private static void Validate(in TreeRecipe recipe)
    {
        Positive(recipe.Height, nameof(TreeRecipe.Height));
        Positive(recipe.TrunkRadius, nameof(TreeRecipe.TrunkRadius));
        Positive(recipe.CrownRadius, nameof(TreeRecipe.CrownRadius));
        Positive(recipe.SegmentLength, nameof(TreeRecipe.SegmentLength));
        Positive(recipe.KillDistance, nameof(TreeRecipe.KillDistance));
        Positive(recipe.BarkTileMetres, nameof(TreeRecipe.BarkTileMetres));
        Range(recipe.CrownBase, 0, 0.9f, nameof(TreeRecipe.CrownBase));
        Range(recipe.LimbAngle, 0, MathF.PI, nameof(TreeRecipe.LimbAngle));
        Range(recipe.Droop, -MathF.PI, MathF.PI, nameof(TreeRecipe.Droop));
        Range(recipe.Tropism, -1, 1, nameof(TreeRecipe.Tropism));
        Range(recipe.PipeExponent, 1.5f, 4, nameof(TreeRecipe.PipeExponent));
        Range(recipe.LeafAreaIndex, 0, 20, nameof(TreeRecipe.LeafAreaIndex));
        Range(recipe.WindStiffness, 0, 10, nameof(TreeRecipe.WindStiffness));
        Range(recipe.InfluenceRadius, recipe.KillDistance, 64, nameof(TreeRecipe.InfluenceRadius));
        Range(recipe.FlareStrength, 0, 2, nameof(TreeRecipe.FlareStrength));
        Range(recipe.FlareHeight, 0.5f, 20, nameof(TreeRecipe.FlareHeight));
        Range(recipe.RootLength, 0.5f, 20, nameof(TreeRecipe.RootLength));
        Range(recipe.RootRadius, 0.05f, 1, nameof(TreeRecipe.RootRadius));
        Range(recipe.RootDepth, 0, 10, nameof(TreeRecipe.RootDepth));
        Range(recipe.ButtressChance, 0, 1, nameof(TreeRecipe.ButtressChance));
        Range(recipe.LeafLimbRadius, 1, 100, nameof(TreeRecipe.LeafLimbRadius));
        Range(recipe.ApicalControl, 0.3f, 0.7f, nameof(TreeRecipe.ApicalControl));
        Range(recipe.ShedThreshold, 0, 1, nameof(TreeRecipe.ShedThreshold));
        Range(recipe.Phototropism, 0, 2, nameof(TreeRecipe.Phototropism));
        Range(recipe.LatePhototropism, 0, 2, nameof(TreeRecipe.LatePhototropism));
        Range(recipe.LeafShade, 0.1f, 2, nameof(TreeRecipe.LeafShade));
        if (recipe.StandShade != 0)
        {
            Range(recipe.StandShade, 0.1f, 2, nameof(TreeRecipe.StandShade));
        }
        Range(recipe.ReiterationAge, 0, 1, nameof(TreeRecipe.ReiterationAge));
        Axis(recipe.TrunkAxis, nameof(TreeRecipe.TrunkAxis));
        Axis(recipe.LimbAxis, nameof(TreeRecipe.LimbAxis));
        Axis(recipe.TwigAxis, nameof(TreeRecipe.TwigAxis));
        Range(recipe.KeptTop, 0, 1, nameof(TreeRecipe.KeptTop));
        Range(recipe.Shoulder, 0, 4, nameof(TreeRecipe.Shoulder));
        Range(recipe.TopVigour, 1, 4, nameof(TreeRecipe.TopVigour));
        if (recipe.TopVigour > 1 && recipe.TopVigour * MathF.Max(recipe.LimbAxis.Internode, recipe.TwigAxis.Internode) > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.TopVigour, "TreeRecipe.TopVigour must keep the limbs' and twigs' Internode within one step.");
        }
        if (!Enum.IsDefined(recipe.Growth))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Growth, "TreeRecipe.Growth must be a TreeGrowth.");
        }

        if (!Enum.IsDefined(recipe.Crown))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Crown, "TreeRecipe.Crown must be a TreeCrown.");
        }

        if (!Enum.IsDefined(recipe.Light))
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), recipe.Light, "TreeRecipe.Light must be a TreeLight.");
        }

        if (recipe.LeafCluster != 0)
        {
            Range(recipe.LeafCluster, 0.05f, 4, nameof(TreeRecipe.LeafCluster));
            if (recipe.LeafClusterFootprint is not { IsValid: true })
            {
                throw new ArgumentOutOfRangeException(
                    nameof(recipe),
                    "TreeRecipe.LeafClusterFootprint needs 16 blocks of 0 to 20 twentieths for the one-twig cells and for the dense cell, each covering something, such as LeafClusterFootprint.Measure gives.");
            }
        }
        Count(recipe.Roots, 0, 16, nameof(TreeRecipe.Roots));
        Count(recipe.Limbs, 1, 256, nameof(TreeRecipe.Limbs));
        Count(recipe.Twigs, 0, 32, nameof(TreeRecipe.Twigs));
        Count(recipe.AttractionPoints, 1, SpaceColonisation.MaxNodes, nameof(TreeRecipe.AttractionPoints));
        // The trunk alone takes two rings of 8 sides at Level 0, and the draft is sized for Level 0, so every level
        // needs room for that and none may ask for more than the level before it.
        var details = recipe.Details;
        if (details.Of(0) > 1_000_000 || details.Of(3) < MinLevelBudget
            || details.Of(1) > details.Of(0) || details.Of(2) > details.Of(1) || details.Of(3) > details.Of(2))
        {
            throw new ArgumentOutOfRangeException(
                nameof(recipe),
                details,
                $"A tree's Detail Levels need budgets of {MinLevelBudget} to 1,000,000 triangles, none over the level before it, such as DetailBudgets.Tree; a low-poly Level 3 gets a quarter of Level3.");
        }

        if (recipe.Bark.Graph is null || recipe.Leaves.Graph is null)
        {
            throw new ArgumentOutOfRangeException(nameof(recipe), "A tree needs its Bark and Leaves material Recipes, such as MaterialRecipe.From(MaterialTemplate.Bark, seed, 1024).");
        }

        if (recipe.LeafCluster > 0 != recipe.Leaves.Graph.DrawsLeafClusters)
        {
            throw new ArgumentOutOfRangeException(
                nameof(recipe),
                recipe.LeafCluster > 0
                    ? "A tree with a TreeRecipe.LeafCluster card side needs a leaf-cluster atlas for its Leaves, such as MaterialTemplate.Twig, MaterialTemplate.Needles or TwigMaterials.Atlas."
                    : "A tree with single-leaf cards (TreeRecipe.LeafCluster 0) needs a single-leaf atlas for its Leaves, such as MaterialTemplate.Leaf.");
        }

        static void Positive(float value, string name)
        {
            if (!float.IsFinite(value) || value <= 0)
            {
                throw new ArgumentOutOfRangeException(name, value, $"TreeRecipe.{name} must be positive and finite.");
            }
        }

        static void Range(float value, float min, float max, string name)
        {
            if (!(value >= min && value <= max))
            {
                throw new ArgumentOutOfRangeException(name, value, $"TreeRecipe.{name} must be from {min} to {max}.");
            }
        }

        static void Axis(in TreeOrder axis, string name)
        {
            Range(axis.Angle, 0, MathF.PI, name + "." + nameof(TreeOrder.Angle));
            Range(axis.Divergence, 0, 2 * MathF.PI, name + "." + nameof(TreeOrder.Divergence));
            Range(axis.Gravitropism, -1, 1, name + "." + nameof(TreeOrder.Gravitropism));
            Range(axis.LateGravitropism, -1, 1, name + "." + nameof(TreeOrder.LateGravitropism));
            Count(axis.Whorl, 0, 8, name + "." + nameof(TreeOrder.Whorl));
            Range(axis.Internode, 0.25f, 1, name + "." + nameof(TreeOrder.Internode));
            if (!Enum.IsDefined(axis.Axes))
            {
                throw new ArgumentOutOfRangeException(name, axis.Axes, $"TreeRecipe.{name}.Axes must be a TreeAxes.");
            }
        }

        static void Count(int value, int min, int max, string name)
        {
            if (value < min || value > max)
            {
                throw new ArgumentOutOfRangeException(name, value, $"TreeRecipe.{name} must be from {min} to {max}.");
            }
        }
    }
}

/// <summary>What a <see cref="TreeGenerator"/> or <see cref="BushGenerator"/> returns: the Mesh Bundle, the Tree Skeleton it was made from and the wind's stiffness.</summary>
/// <remarks>
/// In this bundle each vertex's <see cref="Core.Assets.MeshFileVertex.Color"/> is the Wind Word, not a colour: RGBA8
/// unorm with R in the low byte, holding the branch lever weight, the phase, the flutter and the size. The renderer
/// bends the trunk by height over the bounds, sways limbs by the lever squared and flutters leaves.
/// </remarks>
public sealed class TreeBundle
{
    internal TreeBundle(MeshBundle mesh, TreeSkeleton skeleton, float windStiffness)
    {
        Mesh = mesh;
        Skeleton = skeleton;
        WindStiffness = windStiffness;
    }

    /// <summary>The four Detail Levels, Impostor request and colliders.</summary>
    public MeshBundle Mesh { get; }

    /// <summary>The limbs every level was made from.</summary>
    public TreeSkeleton Skeleton { get; }

    /// <summary>How stiff the tree is in the wind, from the Recipe: 1 is the default, 0 does not move.</summary>
    public float WindStiffness { get; }
}
