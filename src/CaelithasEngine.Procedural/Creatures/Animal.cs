using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Physics;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>An animal's bones and how it walks: what a game's rules and the Animation package need of it. Its mesh is the <see cref="AnimalMeshGenerator"/>'s.</summary>
[GameplayOutput]
public sealed class Animal
{
    internal Animal(Skeleton skeleton, BoneNames names, Gait gait, PhysicsDescription physics, float height) =>
        (Skeleton, Names, Gait, Physics, Height) = (skeleton, names, gait, physics, height);

    /// <summary>Its bones and legs.</summary>
    public Skeleton Skeleton { get; }

    /// <summary>What its bones are called: the plan's part, with "left" or "right" before it and a number from its second bone on.</summary>
    public BoneNames Names { get; }

    /// <summary>How it walks.</summary>
    public Gait Gait { get; }

    /// <summary>Its mass, and what others run into: its trunk alone, in its axes at rest.</summary>
    public PhysicsDescription Physics { get; }

    /// <summary>How high it is at the shoulder, in metres.</summary>
    public float Height { get; }
}
