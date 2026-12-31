using System.Collections.Immutable;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Procedural.Humans;

/// <summary>A person's bones and how they walk: what a game's rules and the Animation package need of them. Their mesh is the <see cref="HumanMeshGenerator"/>'s.</summary>
[GameplayOutput]
public sealed class Human
{
    internal Human(Skeleton skeleton, BoneNames names, Gait gait, ImmutableArray<Gait> faster, float height, float eyeHeight) =>
        (Skeleton, Names, Gait, Faster, Height, EyeHeight) = (skeleton, names, gait, faster, height, eyeHeight);

    /// <summary>Their bones and legs, standing with the arms down.</summary>
    public Skeleton Skeleton { get; }

    /// <summary>What the bones are called: <see cref="HumanoidBones"/>.</summary>
    public BoneNames Names { get; }

    /// <summary>How they walk: a foot lands on its heel and rolls over the toes, and the arms swing against the legs.</summary>
    public Gait Gait { get; }

    /// <summary>The faster gaits, slowest first, for a <c>GaitDriver</c> after <see cref="Gait"/>: a run, with moments off the ground, elbows bent and the lower leg up behind.</summary>
    public ImmutableArray<Gait> Faster { get; }

    /// <summary>How tall they stand without shoes, in metres.</summary>
    public float Height { get; }

    /// <summary>How high their eyes are, in metres.</summary>
    public float EyeHeight { get; }
}
