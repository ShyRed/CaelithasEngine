using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>A creature's bones and legs at rest, standing on flat ground: what a <c>Pose</c> of the Animation package moves.</summary>
/// <remarks>
/// In the creature's own axes, in metres: +Y up, +Z ahead and +X to its left, with the origin on the ground below it.
/// Every bone's own axes are the creature's at rest. Bone 0 is the body, and a parent comes before its children.
/// </remarks>
[GameplayOutput]
public sealed class Skeleton
{
    /// <summary>The most bones a skeleton may have.</summary>
    public const int MaxBones = 128;

    /// <summary>The most legs a skeleton may have.</summary>
    public const int MaxLegs = 8;

    /// <summary>A skeleton of these bones and legs.</summary>
    /// <param name="bones">The bones, the body first and parents before their children.</param>
    /// <param name="legs">The legs; their bones are among <paramref name="bones"/>.</param>
    /// <param name="head">The bone that turns to look at something, or −1 for none.</param>
    /// <exception cref="ArgumentException">There are no bones or too many, a parent comes after its child, or a leg's bones don't follow each other.</exception>
    public Skeleton(ImmutableArray<Bone> bones, ImmutableArray<Leg> legs, int head = -1)
    {
        if (bones.IsDefaultOrEmpty || bones.Length > MaxBones || bones[0].Parent != -1)
        {
            throw new ArgumentException($"A skeleton has 1 to {MaxBones} bones, and the first is the body, with parent -1.", nameof(bones));
        }

        for (var i = 1; i < bones.Length; i++)
        {
            if (bones[i].Parent < 0 || bones[i].Parent >= i)
            {
                throw new ArgumentException($"Bone {i}'s parent is {bones[i].Parent}: a parent comes before its children.", nameof(bones));
            }
        }

        if (legs.IsDefault || legs.Length > MaxLegs)
        {
            throw new ArgumentException($"A skeleton has 0 to {MaxLegs} legs.", nameof(legs));
        }

        foreach (var leg in legs)
        {
            if ((uint)leg.Upper >= (uint)bones.Length || (uint)leg.Lower >= (uint)bones.Length || (uint)leg.Foot >= (uint)bones.Length
                || bones[leg.Lower].Parent != leg.Upper || leg.Cannon >= bones.Length
                || (leg.Cannon < 0 ? bones[leg.Foot].Parent != leg.Lower : bones[leg.Cannon].Parent != leg.Lower || bones[leg.Foot].Parent != leg.Cannon))
            {
                throw new ArgumentException($"{leg}: the lower bone hangs on the upper one, and the foot on the lower one, or on a cannon that does.", nameof(legs));
            }

            if (leg.Hoof >= bones.Length || (leg.Hoof >= 0 && bones[leg.Hoof].Parent != leg.Foot) || !(leg.Gives is >= 0 and <= 1) || !(leg.Tucks is >= 0 and <= 2))
            {
                throw new ArgumentException($"{leg}: a hoof hangs on the foot, which gives by 0 to 1 radians, and tucks by 0 to 2.", nameof(legs));
            }

            if (leg.Fold is not (>= 0.25f and <= 4))
            {
                throw new ArgumentException($"{leg}: the second joint folds 0.25 to 4 times as far as the first.", nameof(legs));
            }

            if (leg.Blade != 0 && (bones[leg.Upper].Parent <= 0 || legs.Count(other => bones[other.Upper].Parent == bones[leg.Upper].Parent) > 1))
            {
                throw new ArgumentException($"{leg}: the bone that swings with a leg is a shoulder blade of its own, not the body or one that bears another leg too.", nameof(legs));
            }
        }

        if (head < -1 || head >= bones.Length)
        {
            throw new ArgumentException($"The head is one of the {bones.Length} bones, or -1 for none, not {head}.", nameof(head));
        }

        (Bones, Legs, Head) = (bones, legs, head);
        Joints = [.. bones.Select(static bone => bone.Position)];
    }

    /// <summary>The bones, the body first.</summary>
    public ImmutableArray<Bone> Bones { get; }

    /// <summary>Each bone's joint at rest, as a mesh that bends takes them (<c>MeshBones</c>, <c>MeshBundle.Create</c>).</summary>
    public ImmutableArray<Vector3> Joints { get; }

    /// <summary>The legs.</summary>
    public ImmutableArray<Leg> Legs { get; }

    /// <summary>The bone that turns to look at something, or −1 for none.</summary>
    public int Head { get; }
}

/// <summary>A bone at rest.</summary>
/// <param name="Parent">The bone it hangs on, or −1 for the body.</param>
/// <param name="Position">Its joint, about which it turns.</param>
[GameplayOutput]
public readonly record struct Bone(int Parent, Vector3 Position);

/// <summary>A leg of two segments and a foot, as a person's, or of three, as a deer's or an insect's.</summary>
/// <param name="Upper">The bone from the hip to the knee.</param>
/// <param name="Lower">The bone from the knee to the ankle, or to the hock of a leg of three segments.</param>
/// <param name="Foot">The foot, from the ankle down.</param>
/// <param name="Sole">Where the foot stands at rest, on the ground: its height is 0.</param>
/// <param name="Pole">Where the knee points, from the line between hip and ankle.</param>
/// <param name="Cannon">
/// The third segment, from the hock to the ankle, or −1 for a leg of two. The hock bends against the knee, and both fold and stretch
/// together, much as tendons couple them in a horse (<paramref name="Fold"/>).
/// </param>
/// <param name="Toe">How far ahead of the sole the tip of the foot is, in metres, about which it rolls (<see cref="Gait.Roll"/>).</param>
/// <param name="Blade">
/// How far the bone it hangs on swings with it, in radians, ahead and back: a shoulder blade, which carries the shoulder along and so
/// makes a stride longer. 0, the default, for a leg that hangs on the body itself. Only a bone that bears this one leg can.
/// </param>
/// <param name="Heel">How far behind the sole the back of the foot is, in metres, on which it lands (<see cref="Gait.Strike"/>).</param>
/// <param name="Fold">
/// How far a leg of three segments folds at its second joint for each degree of the first, at the most, while it swings: 1, the default, for both alike, as
/// a hind leg does. A foreleg folds more there: its first joint is the elbow, its second the knee. 0.25 to 4. A leg that stands folds alike at both, and one
/// of two segments has no use for it.
/// </param>
[GameplayOutput]
public readonly record struct Leg(int Upper, int Lower, int Foot, Vector3 Sole, Vector3 Pole, int Cannon = -1, float Toe = 0, float Blade = 0, float Heel = 0, float Fold = 1)
{
    /// <summary>A hoof that turns against the foot it hangs on, a horse's pastern, or −1, the default, for a foot of one piece. The sole is then the hoof's.</summary>
    public int Hoof { get; init; } = -1;

    /// <summary>How far the foot goes down behind its hoof at the most while the leg bears weight, in radians at a gait's own speed: the hoof lies flat and the fetlock sinks.</summary>
    public float Gives { get; init; }

    /// <summary>How far the hoof is bent back under the foot at the most while it is in the air, in radians.</summary>
    public float Tucks { get; init; }
}
