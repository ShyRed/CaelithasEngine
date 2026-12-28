using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Rocks;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>A creature made of loose stones: its bones, how it walks, and which stone hangs on which bone.</summary>
/// <remarks>The stones' meshes are the <see cref="RockGenerator"/>'s, one for each of <see cref="Rocks"/>.</remarks>
[GameplayOutput]
public sealed class StoneWalker
{
    internal StoneWalker(Skeleton skeleton, Gait gait, ImmutableArray<RockRecipe> rocks, ImmutableArray<WalkerStone> stones, float mass, float radius) =>
        (Skeleton, Gait, Rocks, Stones, Mass, Radius) = (skeleton, gait, rocks, stones, mass, radius);

    /// <summary>Its bones and legs.</summary>
    public Skeleton Skeleton { get; }

    /// <summary>How it walks.</summary>
    public Gait Gait { get; }

    /// <summary>The different stones it is made of; several of <see cref="Stones"/> may share one.</summary>
    public ImmutableArray<RockRecipe> Rocks { get; }

    /// <summary>Its stones, 12 to 20.</summary>
    public ImmutableArray<WalkerStone> Stones { get; }

    /// <summary>Its mass in kilograms.</summary>
    public float Mass { get; }

    /// <summary>The room it takes on the ground, as a circle's radius around it, in metres.</summary>
    public float Radius { get; }
}

/// <summary>One stone of a <see cref="StoneWalker"/>.</summary>
/// <param name="Rock">Which of <see cref="StoneWalker.Rocks"/> it is.</param>
/// <param name="Bone">The bone it hangs on.</param>
/// <param name="Offset">Its middle from the bone's joint, in the creature's axes at rest.</param>
/// <param name="Turn">Its turn at rest, from the rock's axes to the creature's.</param>
/// <param name="Scale">Its size, as a multiple of the rock's.</param>
[GameplayOutput]
public readonly record struct WalkerStone(int Rock, int Bone, Vector3 Offset, Quaternion Turn, float Scale);
