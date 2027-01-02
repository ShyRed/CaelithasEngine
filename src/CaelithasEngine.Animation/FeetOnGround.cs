using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation;

/// <summary>Puts the feet of any pose on the ground that is really there: a pose made for level ground, by a <see cref="Clip"/> or by a game, on a slope, over a hollow or on a step.</summary>
/// <remarks>
/// <para>
/// A pose stands on a level floor at its <see cref="Pose.Origin"/>. Each foot goes up or down from there by what the ground under it does, tilted as the ground is, and its leg bends after it; one that is
/// lifted in the pose stays as high over the ground as it was over the floor. On level ground nothing changes, to the bit.
/// </para>
/// <para>
/// Where a leg is too short for that, the heel of a foot that has one comes up a little first. Only what is left lowers the body: softly, by what its feet asked for within the last <see cref="Settling"/>, so that it
/// doesn't bob with each step. It never tilts the body: how a trunk lies on a slope is for whoever makes the pose to say.
/// </para>
/// <para>
/// A <see cref="GaitDriver"/> places the feet itself and needs none of this. It goes after everything that moves hips or legs, such as <see cref="PoseLayers"/> or a <see cref="Reach"/> that bends the back, and
/// before an arm's reach and <see cref="SwingingChains"/>. Owned by one thread. <see cref="Apply"/> allocates nothing and samples the ground once for each foot.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var feet = new FeetOnGround(guard.Skeleton);
///
/// // Each Frame: the pose of somebody who stands, then the ground under them.
/// feet.Apply(pose, ground, seconds);
/// figure.SetPose(pose.Bones);
/// </code>
/// </example>
public sealed class FeetOnGround
{
    // How straight a leg gets.
    internal const float MostStretch = 0.998f;

    // A foot higher over the floor than this share of its leg stands no more: it isn't tilted, and asks for nothing.
    private const float Lifted = 0.15f;

    // So little between where a foot is and where it should be is nothing, in metres.
    private const float Nothing = 1e-5f;

    private readonly Skeleton _skeleton;
    private readonly LegIk _legs;
    private readonly BoneTransform[] _feet;
    private readonly FootShape[] _shapes;
    private readonly float[] _missing;
    private readonly Quaternion[] _tilts;
    private Lowering _lowering;

    /// <summary>For one body.</summary>
    /// <param name="skeleton">Its bones and legs.</param>
    /// <exception cref="ArgumentException">It has no legs, or one of three segments whose knee and hock bend the same way.</exception>
    public FeetOnGround(Skeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        if (skeleton.Legs.IsEmpty)
        {
            throw new ArgumentException("There are no feet to put on the ground: this skeleton has no legs.", nameof(skeleton));
        }

        (_skeleton, _legs) = (skeleton, new LegIk(skeleton));
        (_feet, _missing, _tilts) = (new BoneTransform[skeleton.Legs.Length], new float[skeleton.Legs.Length], new Quaternion[skeleton.Legs.Length]);
        _shapes = [.. skeleton.Legs.Select(leg => new FootShape(leg, skeleton))];
    }

    /// <summary>Over how long the body evens out what its feet ask of it, in seconds: about a stride. 0.8 by default.</summary>
    public double Settling { get; set; } = 0.8;

    /// <summary>How far the body is lowered now, in metres.</summary>
    public float Sunk => (float)_lowering.Sunk;

    /// <summary>The next pose is a new beginning, as after a jump to another place: the body is then as low as it has to be, at once.</summary>
    public void Reset() => _lowering.Reset();

    /// <summary>Puts the feet on the ground.</summary>
    /// <param name="pose">A pose of this skeleton. Its origin is where the body stands, on the ground.</param>
    /// <param name="ground">The ground, exact.</param>
    /// <param name="seconds">The time since the last call, 0 or more.</param>
    /// <exception cref="ArgumentException">The pose is another skeleton's, or <paramref name="ground"/> is for looking only (<see cref="ISurface.IsForLookingOnly"/>).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or not a number.</exception>
    [HotPath]
    public void Apply(Pose pose, ISurface ground, double seconds)
    {
        ArgumentNullException.ThrowIfNull(pose);
        ArgumentNullException.ThrowIfNull(ground);
        if (!ReferenceEquals(pose.Skeleton, _skeleton))
        {
            throw new ArgumentException("The pose is another skeleton's.", nameof(pose));
        }

        if (ground.IsForLookingOnly)
        {
            throw new ArgumentException("This ground is for looking only: feet on it would float or sink once finer ground takes its place. Stand on the body's exact ground.", nameof(ground));
        }

        if (!(seconds >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "Time goes on by 0 seconds or more.");
        }

        var bones = pose.Writable;
        var need = 0f;
        for (var i = 0; i < _feet.Length; i++)
        {
            var leg = _skeleton.Legs[i];
            ref readonly var foot = ref bones[leg.Foot];

            // Where the sole is over the floor of the pose, and what the ground is there.
            var bearing = leg.Hoof < 0 ? leg.Foot : leg.Hoof;
            var sole = bones[bearing].Position + Vector3.Transform(leg.Sole - _skeleton.Bones[bearing].Position, bones[bearing].Rotation);
            var (height, normal) = Under(pose, ground, sole);
            var length = _legs.Length(i);
            var stands = 1 - Smooth(Math.Clamp(sole.Y / (Lifted * length), 0, 1));
            var tilt = Quaternion.Slerp(Quaternion.Identity, Onto(normal), stands);
            var under = new Vector3(sole.X, 0, sole.Z);
            var place = under + new Vector3(0, height, 0) + Vector3.Transform(foot.Position - under, tilt);
            var turn = Quaternion.Normalize(tilt * foot.Rotation);

            // It may always be as straight as the pose has it, so that level ground asks for nothing.
            var hip = bones[leg.Upper].Position;
            var missing = stands * LegIk.Missing(hip - place, MathF.Max(MostStretch * length, (hip - foot.Position).Length()));
            _feet[i] = new BoneTransform(place, turn);
            (_missing[i], _tilts[i]) = (missing, tilt);
            need = MathF.Max(need, missing - MostHeel(i));
        }

        _lowering.Advance(need, Math.Max(1e-3, Settling), seconds);
        if (Sunk > Nothing)
        {
            foreach (ref var bone in bones)
            {
                bone = bone with { Position = bone.Position - new Vector3(0, Sunk, 0) };
            }
        }

        for (var i = 0; i < _feet.Length; i++)
        {
            var leg = _skeleton.Legs[i];
            var heel = MathF.Min(_missing[i] - Sunk, MostHeel(i));
            if (heel > 0)
            {
                // What the body isn't down for the heel comes up.
                _feet[i] = _shapes[i].HeelUp(_feet[i], heel);
            }

            if ((bones[leg.Foot].Position - _feet[i].Position).LengthSquared() > Nothing * Nothing || Quaternion.Dot(bones[leg.Foot].Rotation, _feet[i].Rotation) < 1 - 1e-6f)
            {
                // The knee goes on pointing where the thigh has it, however straight the leg is.
                _legs.BendOn(i, bones, _feet[i], Vector3.Transform(leg.Pole, bones[leg.Upper].Rotation));
                _legs.CarryToes(bones, i, _tilts[i]);
            }
        }
    }

    /// <summary>Puts one foot somewhere else than on the ground, as on a hold of a wall, a rung or a pedal; its leg bends after it, as far as it reaches.</summary>
    /// <remarks>It needs no <see cref="Apply"/>. The knee goes on pointing where the thigh has it, toes stay as bent as they were, and the body and the other feet stay where they are.</remarks>
    /// <param name="pose">A pose of this skeleton.</param>
    /// <param name="leg">Which of <see cref="Skeleton.Legs"/>.</param>
    /// <param name="sole">Where the middle of its sole is to be, in the creature's axes.</param>
    /// <param name="turn">How the foot is turned from rest, in the same axes.</param>
    /// <exception cref="ArgumentException">The pose is another skeleton's.</exception>
    /// <exception cref="ArgumentOutOfRangeException">There is no such leg.</exception>
    [HotPath]
    public void Put(Pose pose, int leg, Vector3 sole, Quaternion turn)
    {
        ArgumentNullException.ThrowIfNull(pose);
        if (!ReferenceEquals(pose.Skeleton, _skeleton))
        {
            throw new ArgumentException("The pose is another skeleton's.", nameof(pose));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(leg);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(leg, _feet.Length);
        var bones = pose.Writable;
        var limb = _skeleton.Legs[leg];
        var (knee, was) = (Vector3.Transform(limb.Pole, bones[limb.Upper].Rotation), bones[limb.Foot].Rotation);
        _legs.BendOn(leg, bones, new BoneTransform(sole + Vector3.Transform(_skeleton.Bones[limb.Foot].Position - limb.Sole, turn), turn), knee);
        _legs.CarryToes(bones, leg, turn * Quaternion.Conjugate(was));
        if (limb.Hoof >= 0)
        {
            bones[limb.Hoof] = bones[limb.Hoof] with { Rotation = turn };
        }
    }

    // How far a foot's heel comes up at most: hooves and stones have none.
    private float MostHeel(int leg) => _skeleton.Legs[leg] is { Toe: > 0, Cannon: < 0 } && _shapes[leg].Toes >= 0 ? Lowering.MostHeel * _legs.Length(leg) : 0;

    // How high the ground is over the pose's floor under a point, and which way it faces, both in the body's axes.
    internal static (float Height, Vector3 Normal) Under(Pose pose, ISurface ground, Vector3 at)
    {
        var axes = pose.Axes;
        var place = pose.Origin + Turned(axes, new double3(at.X, 0, at.Z));
        var direction = place / place.Length();
        var sample = ground.Sample(direction);
        var back = new doubleQuat(-axes.X, -axes.Y, -axes.Z, axes.W);
        var off = Turned(back, (direction * (ground.Radius + sample.Height)) - place);
        var normal = Turned(back, sample.Normal);
        return ((float)off.Y, new Vector3((float)normal.X, (float)normal.Y, (float)normal.Z));
    }

    // The turn of a foot on level ground onto ground that faces another way.
    internal static Quaternion Onto(Vector3 normal) => Quaternion.Normalize(new Quaternion(normal.Z, 0, -normal.X, 1 + normal.Y));

    internal static double3 Turned(doubleQuat q, double3 v)
    {
        var axis = new double3(q.X, q.Y, q.Z);
        var twice = double3.Cross(axis, v) * 2;
        return v + (twice * q.W) + double3.Cross(axis, twice);
    }

    private static float Smooth(float x) => x * x * (3 - (2 * x));
}
