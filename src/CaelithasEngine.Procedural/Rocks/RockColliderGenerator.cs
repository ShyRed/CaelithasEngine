using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;

namespace CaelithasEngine.Procedural.Rocks;

/// <summary>Makes only the colliders and the mass of a rock, without its mesh: the same, to the bit, as
/// <see cref="RockGenerator"/>'s.</summary>
/// <remarks>
/// So something can be in the way before it is seen, and on an Authority that never draws it. It has a key of its own with
/// <see cref="RockGenerator"/>'s <see cref="RockGenerator.Version"/>, and no Look Revision: a new look makes no new colliders.
/// </remarks>
/// <example>
/// <code>
/// PhysicsDescription boulder = new RockColliderGenerator().Generate(RockRecipe.From(RockShape.Boulder, Seed.From(7)), context);
/// </code>
/// </example>
[Deterministic]
public sealed class RockColliderGenerator : Generator<RockRecipe, PhysicsDescription>
{
    /// <inheritdoc/>
    public override string Id => "rock-colliders";

    /// <inheritdoc/>
    public override int Version => RockGenerator.GameplayVersion;

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">A Recipe field is out of its range; the message names it.</exception>
    public override PhysicsDescription Generate(in RockRecipe recipe, in GenContext context) =>
        RockGenerator.Make(recipe, context, isMeshWanted: false, out _);
}
