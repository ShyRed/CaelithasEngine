using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>Makes only the colliders and the mass of a tree, without its mesh: the same, to the bit, as
/// <see cref="TreeGenerator"/>'s.</summary>
/// <remarks>
/// So something can be in the way before it is seen, and on an Authority that never draws it. It has a key of its own with
/// <see cref="TreeGenerator"/>'s <see cref="TreeGenerator.Version"/>, and no Look Revision: a new look makes no new colliders.
/// </remarks>
/// <example>
/// <code>
/// PhysicsDescription trunk = new TreeColliderGenerator().Generate(TreeSpecies.Birch(Seed.From(3)), context);
/// </code>
/// </example>
[Deterministic]
public sealed class TreeColliderGenerator : Generator<TreeRecipe, PhysicsDescription>
{
    /// <inheritdoc/>
    public override string Id => "tree-colliders";

    /// <inheritdoc/>
    public override int Version => TreeGenerator.GameplayVersion;

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">A Recipe field is out of its range; the message names it.</exception>
    public override PhysicsDescription Generate(in TreeRecipe recipe, in GenContext context) =>
        TreePhysics.Fit(TreeGenerator.Grow(recipe, context), recipe.Colliders, recipe.Height);
}
