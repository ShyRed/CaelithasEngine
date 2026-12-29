using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;

namespace CaelithasEngine.Procedural.Trees;

/// <summary>Makes only the colliders and the mass of a bush, without its mesh: the same, to the bit, as
/// <see cref="BushGenerator"/>'s.</summary>
/// <remarks>
/// So something can be in the way before it is seen, and on an Authority that never draws it. It has a key of its own with
/// <see cref="BushGenerator"/>'s <see cref="BushGenerator.Version"/>, and no Look Revision: a new look makes no new colliders.
/// </remarks>
/// <example>
/// <code>
/// PhysicsDescription bush = new BushColliderGenerator().Generate(recipe with { Blocks = true }, context);
/// </code>
/// </example>
[Deterministic]
public sealed class BushColliderGenerator : Generator<BushRecipe, PhysicsDescription>
{
    /// <inheritdoc/>
    public override string Id => "bush-colliders";

    /// <inheritdoc/>
    public override int Version => BushGenerator.GameplayVersion;

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">A Recipe field is out of its range; the message names it.</exception>
    public override PhysicsDescription Generate(in BushRecipe recipe, in GenContext context) =>
        BushGenerator.Fit(BushGenerator.Grow(recipe, context), recipe);
}
