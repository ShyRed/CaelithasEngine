using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Procedural.Humans;

/// <summary>A person's bones and how they walk: what a game's rules and the Animation package need of them. Their mesh is the <see cref="HumanMeshGenerator"/>'s.</summary>
[GameplayOutput]
public sealed class Human
{
    internal Human(Skeleton skeleton, BoneNames names, Gait gait, float height, float eyeHeight) =>
        (Skeleton, Names, Gait, Height, EyeHeight) = (skeleton, names, gait, height, eyeHeight);

    /// <summary>Their bones and legs, standing with the arms down.</summary>
    public Skeleton Skeleton { get; }

    /// <summary>What the bones are called: <see cref="HumanoidBones"/>.</summary>
    public BoneNames Names { get; }

    /// <summary>How they walk without clips: a foot lands on its heel and rolls over the toes, and the arms swing against the legs. A run is a recorded one (<c>StrideClips</c>); without one they walk faster.</summary>
    public Gait Gait { get; }

    /// <summary>How tall they stand without shoes, in metres.</summary>
    public float Height { get; }

    /// <summary>How high their eyes are, in metres.</summary>
    public float EyeHeight { get; }
}
