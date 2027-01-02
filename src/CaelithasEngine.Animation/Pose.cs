using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Animation;

/// <summary>Where every bone of a <see cref="Skeleton"/> is at one moment.</summary>
/// <remarks>Bones are in the creature's own axes (<see cref="Procedural.Creatures.Skeleton"/>), as floats, from an
/// <see cref="Origin"/> on the body, so that they stay exact however large the body is. Owned by one thread and written over by
/// each <see cref="GaitDriver.Advance"/>.</remarks>
public sealed class Pose
{
    private readonly BoneTransform[] _bones;

    /// <summary>The skeleton at rest.</summary>
    public Pose(Skeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        Skeleton = skeleton;
        _bones = new BoneTransform[skeleton.Bones.Length];
        for (var i = 0; i < _bones.Length; i++)
        {
            _bones[i] = new BoneTransform(skeleton.Bones[i].Position, Quaternion.Identity);
        }
    }

    /// <summary>The skeleton it poses.</summary>
    public Skeleton Skeleton { get; }

    /// <summary>The bones, in the skeleton's order.</summary>
    public ReadOnlySpan<BoneTransform> Bones => _bones;

    /// <summary>Where the creature's own origin is, from the body's centre in the body-fixed frame, in metres.</summary>
    /// <remarks>A <see cref="GaitDriver"/> sets it each Frame. For what no gait moves, such as a rope on a crane or somebody who falls, the game does (<see cref="PutAt"/>).</remarks>
    public double3 Origin { get; set; }

    /// <summary>The turn from the creature's axes to the body-fixed frame's.</summary>
    public doubleQuat Axes { get; set; } = doubleQuat.Identity;

    /// <summary>The bones to write, for who works a pose out: in the skeleton's order, each after the one it hangs on.</summary>
    /// <remarks>Joints and turns in the creature's axes, turns of length 1. A joint lies where the bone it hangs on has it, or the body comes apart: at that one's joint, and from there as far as at rest, turned as that one is.</remarks>
    /// <example>
    /// <code>
    /// // A clip at a time, for a Body State of a game's own (BodyStates.AddPosed). tracks: clip.Bones.IndexOf(names.All[i]) of each bone, or −1.
    /// var (bones, rest) = (pose.Writable, pose.Skeleton.Bones);
    /// for (var i = 0; i &lt; bones.Length; i++)
    /// {
    ///     var turn = tracks[i] &lt; 0 ? Quaternion.Identity : clip.TurnAt(tracks[i], time);
    ///     var on = rest[i].Parent;
    ///     bones[i] = on &lt; 0
    ///         ? new BoneTransform(rest[i].Position, turn)
    ///         : new BoneTransform(bones[on].Position + Vector3.Transform(rest[i].Position - rest[on].Position, bones[on].Rotation), Quaternion.Normalize(bones[on].Rotation * turn));
    /// }
    /// </code>
    /// </example>
    public Span<BoneTransform> Writable => _bones;

    /// <summary>Puts the creature somewhere, upright.</summary>
    /// <param name="place">Where its origin is, from the body's centre in the body-fixed frame, in metres: where its feet would stand.</param>
    /// <param name="heading">Which way it faces, about at right angles to <paramref name="place"/>.</param>
    [HotPath]
    public void PutAt(double3 place, double3 heading) => (Origin, Axes) = (place, GaitDriver.Upright(place, heading));

    /// <summary>Takes over where another pose is and the bones both have, which are the first of either: for what a body wears on bones of its own, such as tack beside a mane. What comes after them goes along stiffly, until chains or a game move it.</summary>
    /// <param name="body">The body's pose, or that of something else it wears.</param>
    /// <param name="bones">How many bones both have: all of the body's own.</param>
    /// <exception cref="ArgumentOutOfRangeException">One of them has fewer.</exception>
    /// <example>
    /// <code>
    /// // The horse goes by the hair's skeleton; its tack has the same bones first and then the reins'.
    /// driver.Advance(ground, motion, seconds);
    /// tackPose.Follow(driver.Pose, horse.Skeleton.Bones.Length);
    /// reins.Apply(tackPose, gravity, wind, seconds);
    /// </code>
    /// </example>
    [HotPath]
    public void Follow(Pose body, int bones)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (bones < 0 || bones > _bones.Length || bones > body._bones.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(bones), bones, $"One pose has {_bones.Length} bones and the other {body._bones.Length}.");
        }

        (Origin, Axes) = (body.Origin, body.Axes);
        body._bones.AsSpan(0, bones).CopyTo(_bones);
        for (var i = Math.Max(bones, 1); i < _bones.Length; i++)
        {
            var parent = Skeleton.Bones[i].Parent;
            ref readonly var on = ref _bones[parent];
            _bones[i] = new BoneTransform(on.Position + Vector3.Transform(Skeleton.Bones[i].Position - Skeleton.Bones[parent].Position, on.Rotation), on.Rotation);
        }
    }

    /// <summary>Where something that hangs on a bone is.</summary>
    /// <param name="bone">The bone.</param>
    /// <param name="offset">From the bone's joint, in the creature's axes at rest.</param>
    /// <param name="turn">Its turn at rest.</param>
    /// <returns>Its place from the body's centre in the body-fixed frame, and its turn into that frame's axes.</returns>
    [HotPath]
    public (double3 Position, doubleQuat Rotation) Place(int bone, Vector3 offset, Quaternion turn)
    {
        ref readonly var on = ref _bones[bone];
        var at = on.Position + Vector3.Transform(offset, on.Rotation);
        var turned = on.Rotation * turn;
        return (Origin + Rotate(Axes, new double3(at.X, at.Y, at.Z)), Rotation.Compose(Axes, new doubleQuat(turned.X, turned.Y, turned.Z, turned.W)));
    }

    // v turned by a unit quaternion: v + 2w(q × v) + 2q × (q × v).
    private static double3 Rotate(doubleQuat q, double3 v)
    {
        var axis = new double3(q.X, q.Y, q.Z);
        var twice = double3.Cross(axis, v) * 2;
        return v + (twice * q.W) + double3.Cross(axis, twice);
    }
}

/// <summary>A bone's joint and turn, in the creature's axes.</summary>
/// <param name="Position">Its joint, in metres from the creature's origin.</param>
/// <param name="Rotation">Its turn from rest.</param>
public readonly record struct BoneTransform(Vector3 Position, Quaternion Rotation);
