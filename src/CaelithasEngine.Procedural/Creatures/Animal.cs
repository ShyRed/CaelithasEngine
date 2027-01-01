using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Physics;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>An animal's bones and how it walks: what a game's rules and the Animation package need of it. Its mesh is the <see cref="AnimalMeshGenerator"/>'s.</summary>
[GameplayOutput]
public sealed class Animal
{
    internal Animal(Skeleton skeleton, BoneNames names, Gait gait, PhysicsDescription physics, float height, ImmutableArray<LoosePart> loose, ImmutableArray<Gait> faster) =>
        (Skeleton, Names, Gait, Physics, Height, Loose, Faster) = (skeleton, names, gait, physics, height, loose, faster);

    /// <summary>Its bones and legs.</summary>
    public Skeleton Skeleton { get; }

    /// <summary>What its bones are called: the plan's part, with "left" or "right" before it and a number from its second bone on.</summary>
    public BoneNames Names { get; }

    /// <summary>How it walks.</summary>
    public Gait Gait { get; }

    /// <summary>Its faster gaits, such as a trot, the slowest first. For looks alone: how fast it goes is a rule's to say.</summary>
    public ImmutableArray<Gait> Faster { get; }

    /// <summary>Its mass, and what others run into: its trunk alone, in its axes at rest.</summary>
    public PhysicsDescription Physics { get; }

    /// <summary>How high it is at the shoulder, in metres.</summary>
    public float Height { get; }

    /// <summary>What of it hangs loose, for looks alone: the Animation package makes a Chain Plan of it (<c>ChainPlan.Of</c>).</summary>
    public ImmutableArray<LoosePart> Loose { get; }
}

/// <summary>A tail or an ear of an <see cref="Animal"/>, which swings.</summary>
/// <param name="Bones">Its bones by name, each one's parent before it.</param>
/// <param name="Tip">From the last one's joint to where it ends, in metres.</param>
/// <param name="How">How it swings.</param>
[GameplayOutput]
public sealed record LoosePart(ImmutableArray<string> Bones, Vector3 Tip, AnimalLoose How);
