using System.Collections.Immutable;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>What the bones of a <see cref="Skeleton"/> are called, so that one movement fits many bodies: a clip looks for its bones by
/// name, and leaves out those a body doesn't have.</summary>
/// <remarks>A body built like a person uses <see cref="HumanoidBones"/>, anything else names of its own.</remarks>
[GameplayOutput]
public sealed class BoneNames
{
    /// <summary>The names of a skeleton's bones.</summary>
    /// <param name="names">One for each bone, in the skeleton's order; empty for a bone nobody asks for.</param>
    /// <exception cref="ArgumentException">Two bones have the same name.</exception>
    public BoneNames(ImmutableArray<string> names)
    {
        for (var i = 0; i < names.Length; i++)
        {
            if (names[i].Length > 0 && names.IndexOf(names[i]) != i)
            {
                throw new ArgumentException($"Bones {names.IndexOf(names[i])} and {i} are both called '{names[i]}': a clip couldn't tell them apart.", nameof(names));
            }
        }

        All = names;
    }

    /// <summary>The names, in the skeleton's order.</summary>
    public ImmutableArray<string> All { get; }

    /// <summary>Which bone has a name, or −1 for none.</summary>
    public int IndexOf(string name) => string.IsNullOrEmpty(name) ? -1 : All.IndexOf(name);
}

/// <summary>The names of the bones of a body built like a person: those of VRM 1.0, which other tools know too.</summary>
public static class HumanoidBones
{
    /// <summary>The body, which carries legs and back.</summary>
    public const string Hips = "hips";

    /// <summary>The lowest part of the back.</summary>
    public const string Spine = "spine";

    /// <summary>The middle of the back.</summary>
    public const string Chest = "chest";

    /// <summary>The top of the back, which carries neck and shoulders.</summary>
    public const string UpperChest = "upperChest";

    /// <summary>The neck.</summary>
    public const string Neck = "neck";

    /// <summary>The head.</summary>
    public const string Head = "head";

    /// <summary>The left collarbone.</summary>
    public const string LeftShoulder = "leftShoulder";

    /// <summary>From the left shoulder to the elbow.</summary>
    public const string LeftUpperArm = "leftUpperArm";

    /// <summary>From the left elbow to the wrist.</summary>
    public const string LeftLowerArm = "leftLowerArm";

    /// <summary>The left hand.</summary>
    public const string LeftHand = "leftHand";

    /// <summary>The right collarbone.</summary>
    public const string RightShoulder = "rightShoulder";

    /// <summary>From the right shoulder to the elbow.</summary>
    public const string RightUpperArm = "rightUpperArm";

    /// <summary>From the right elbow to the wrist.</summary>
    public const string RightLowerArm = "rightLowerArm";

    /// <summary>The right hand.</summary>
    public const string RightHand = "rightHand";

    /// <summary>From the left hip to the knee.</summary>
    public const string LeftUpperLeg = "leftUpperLeg";

    /// <summary>From the left knee to the ankle.</summary>
    public const string LeftLowerLeg = "leftLowerLeg";

    /// <summary>The left foot.</summary>
    public const string LeftFoot = "leftFoot";

    /// <summary>The toes of the left foot.</summary>
    public const string LeftToes = "leftToes";

    /// <summary>From the right hip to the knee.</summary>
    public const string RightUpperLeg = "rightUpperLeg";

    /// <summary>From the right knee to the ankle.</summary>
    public const string RightLowerLeg = "rightLowerLeg";

    /// <summary>The right foot.</summary>
    public const string RightFoot = "rightFoot";

    /// <summary>The toes of the right foot.</summary>
    public const string RightToes = "rightToes";
}
