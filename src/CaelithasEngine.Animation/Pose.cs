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

    internal Span<BoneTransform> Writable => _bones;

    /// <summary>Puts the creature somewhere, upright.</summary>
    /// <param name="place">Where its origin is, from the body's centre in the body-fixed frame, in metres: where its feet would stand.</param>
    /// <param name="heading">Which way it faces, about at right angles to <paramref name="place"/>.</param>
    [HotPath]
    public void PutAt(double3 place, double3 heading) => (Origin, Axes) = (place, GaitDriver.Upright(place, heading));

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
