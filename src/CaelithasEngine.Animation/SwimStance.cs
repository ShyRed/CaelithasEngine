using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation;

/// <summary>Poses a body that floats in a liquid: level and with strokes as it swims ahead, upright while it stays, at the liquid's surface, and with its feet on the bed where that is too near for them.</summary>
/// <remarks>
/// <para>
/// It makes a whole pose, for a state of <see cref="BodyStates{T}"/> (<see cref="BodyStates{T}.AddPosed"/>), which carries a walk or a fall over into it and out of it again. By the clips of a <see cref="SwimPlan"/>, or, for a body that has
/// none, of the pose it is given, such as a <see cref="GaitDriver"/>'s, which it only tilts and puts into the liquid.
/// </para>
/// <para>
/// How fast it strokes and whether it lies goes by its speed through the liquid, not over the ground: who is carried by a river treads water. Where it floats to is the physics' alone. One for each body, owned by one thread.
/// <see cref="Apply"/> allocates nothing, and samples the bed once, and once for each foot.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var swim = new SwimStance(human.Skeleton, human.Names, new SwimPlan { Strokes = breaststroke, Treads = treading });
/// var swims = states.AddPosed("swims");
/// goes.To(swims, static (in Walker now) =&gt; now.IsAfloat, fade: 0.5);
/// swims.To(goes, static (in Walker now) =&gt; now.IsGrounded, fade: 0.4);
///
/// // Each Frame, where the states say so; with a Character of the physics:
/// if (states.Now == swims)
/// {
///     if (states.HasChanged)
///     {
///         swim.Begin();
///     }
///
///     // The depth where the pose is, which isn't quite where the physics last asked for it, and not at all where a gait on a raised floor has it.
///     pose.PutAt(walker.Place, walker.Heading);
///     var height = pose.Origin.Length();
///     var liquid = ground.SampleLiquid(pose.Origin / height);
///     swim.Apply(pose, liquid.DepthAt(height - ground.Radius), walker.Velocity - liquid.Flow, seconds, ground);
/// }
/// </code>
/// </example>
public sealed class SwimStance
{
    // How quickly it lies down and comes upright again, a second: most of the way in a second.
    private const double Pull = 4;

    // How much deeper than it floats it goes under before it is its body that says how high it is, as a share of its legs' length.
    private const float Under = 0.1f;

    // Over how much more than that depth it goes from upright to level, as a share of its legs' length.
    private const double Shallows = 0.5;

    // Strokes of somebody who hardly moves are shorter by down to this much, and there are never fewer in a second: nobody stops in the middle of one.
    private const double ShortestStroke = 0.5;
    private const double LeastRate = 0.3;

    private readonly Skeleton _skeleton;
    private readonly SwimPlan _plan;
    private readonly LegIk _legs;
    private readonly int[] _strokes;
    private readonly int[] _treads;
    private readonly float _height;
    private readonly float _length;
    private readonly Vector3 _joints;
    private readonly float _strokesAt;
    private readonly float _treadsAt;

    private Glide _level;
    private double _stroke;
    private double _tread;
    private bool _begins = true;

    /// <summary>For one body.</summary>
    /// <param name="skeleton">Its bones, and its legs if it has any.</param>
    /// <param name="names">What the bones are called, for the plan's clips.</param>
    /// <param name="plan">How it holds itself.</param>
    /// <exception cref="ArgumentException">There isn't one name for each bone, or a clip of the plan is no loop or lacks the other one.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A number of the plan is out of range.</exception>
    public SwimStance(Skeleton skeleton, BoneNames names, SwimPlan plan)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(plan);
        plan.Validate();
        var count = skeleton.Bones.Length;
        if (names.All.Length != count)
        {
            throw new ArgumentException($"The skeleton has {count} bones, and there are {names.All.Length} names.", nameof(names));
        }

        (_skeleton, _plan, _legs) = (skeleton, plan, new LegIk(skeleton));
        (_strokes, _treads) = (Tracks(plan.Strokes), Tracks(plan.Treads));
        (_strokesAt, _treadsAt) = (Mean(plan.Strokes), Mean(plan.Treads));
        (_height, _length, _joints) = (1, 1, skeleton.Bones[0].Position);
        if (!skeleton.Legs.IsEmpty)
        {
            _height = skeleton.Legs.Average(leg => skeleton.Bones[leg.Upper].Position.Y);
            _length = Enumerable.Range(0, skeleton.Legs.Length).Average(_legs.Length);
            _joints = skeleton.Legs.Aggregate(Vector3.Zero, (sum, leg) => sum + skeleton.Bones[leg.Upper].Position) / skeleton.Legs.Length;
        }

        int[] Tracks(Clip? clip) => [.. names.All.Select(name => clip is not null && name.Length > 0 ? clip.Bones.IndexOf(name) : -1)];

        // How high the hips are in a clip, all through it: its own floor says nothing about a liquid's surface.
        static float Mean(Clip? clip) => clip is null ? 0 : Enumerable.Range(0, 32).Average(at => clip.HipsAt(at * clip.Seconds / 32).Y);
    }

    /// <summary>The next <see cref="Apply"/> is the first after something else: it is upright, and begins with a stroke.</summary>
    public void Begin() => _begins = true;

    /// <summary>Poses the body where it is.</summary>
    /// <param name="pose">A pose of this skeleton, put where the body is (<see cref="Pose.PutAt"/>). By clips all its bones are written; without, it is as the body paddles, on a level floor anywhere near, such as a <see cref="RaisedGround"/> somewhat over the bed.</param>
    /// <param name="depth">How far the liquid's surface is over the pose's origin, in metres.</param>
    /// <param name="through">How it moves through the liquid, in m/s in the body-fixed frame: its velocity without the liquid's own.</param>
    /// <param name="seconds">The time since the last call, 0 or more.</param>
    /// <param name="bed">The ground below the liquid, exact, which its feet don't go into; null where there is none within reach.</param>
    /// <exception cref="ArgumentException">The pose is another skeleton's, or <paramref name="bed"/> is for looking only.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or not a number.</exception>
    [HotPath]
    public void Apply(Pose pose, double depth, double3 through, double seconds, ISurface? bed = null)
    {
        ArgumentNullException.ThrowIfNull(pose);
        if (!ReferenceEquals(pose.Skeleton, _skeleton))
        {
            throw new ArgumentException("The pose is another skeleton's.", nameof(pose));
        }

        if (bed is { IsForLookingOnly: true })
        {
            throw new ArgumentException("This ground is for looking only: feet would be in it once finer ground takes its place. Swim over the body's exact ground.", nameof(bed));
        }

        if (!(seconds >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "Time goes on by 0 seconds or more.");
        }

        var up = pose.Origin * (1 / pose.Origin.Length());
        var speed = (through - (up * double3.Dot(through, up))).Length();
        var below = bed is null ? double.PositiveInfinity : depth - FeetOnGround.Under(pose, bed, default).Height;

        // Who fell in goes under with their body and comes up with it, upright: no deeper below the surface than where the physics floats them, and a little.
        var deepest = (_plan.FloatDepth ?? _joints.Y + (_plan.Upright * _length)) + (Under * _length);
        var surface = (float)Math.Min(depth, deepest);
        var lies = _plan.Strokes is null ? 0
            : Smooth((speed - _plan.LevelFrom) / (_plan.LevelAt - _plan.LevelFrom)) * Smooth((below - (_plan.LiesFrom * _length)) / (Shallows * _length)) * (1 - Smooth((depth - deepest) / (Under * _length)));
        if (_begins)
        {
            (_level, _stroke, _begins) = (new Glide(0), 0, false);
        }

        _level.Advance(lies, Pull, seconds);
        var fast = Math.Clamp(speed / _plan.LevelAt, ShortestStroke * ShortestStroke, 1);
        _stroke = Wrap(_stroke + (Math.Max(speed / (_plan.StrokeWay * Math.Sqrt(fast)), LeastRate) * seconds));
        if (_plan.Treads is { } treads)
        {
            _tread = Wrap(_tread + (_plan.Pace * seconds / treads.Seconds));
            Write(pose, treads, surface);
        }
        else
        {
            Put(pose.Writable, _joints, surface - (_plan.Upright * _length), _plan.Pitch);
        }

        if (bed is not null)
        {
            Stand(pose, bed);
        }
    }

    private void Write(Pose pose, Clip treads, float surface)
    {
        var bones = pose.Writable;
        var rest = _skeleton.Bones;
        var level = (float)Math.Clamp(_level.Value, 0, 1);
        var (strokes, stroke, tread) = (_plan.Strokes, _stroke * (_plan.Strokes?.Seconds ?? 0), _tread * treads.Seconds);
        var hips = treads.HipsAt(tread) - new Vector3(0, _treadsAt, 0);
        hips = (strokes is null ? hips : Vector3.Lerp(hips, strokes.HipsAt(stroke) - new Vector3(0, _strokesAt, 0), level)) * _height;
        for (var i = 0; i < bones.Length; i++)
        {
            var turn = _treads[i] < 0 ? Quaternion.Identity : treads.TurnAt(_treads[i], tread);
            turn = strokes is null ? turn : Quaternion.Slerp(turn, _strokes[i] < 0 ? Quaternion.Identity : strokes.TurnAt(_strokes[i], stroke), level);
            var on = rest[i].Parent;
            bones[i] = on < 0
                ? new BoneTransform(new Vector3(rest[i].Position.X + hips.X, rest[i].Position.Y, rest[i].Position.Z + hips.Z), turn)
                : new BoneTransform(bones[on].Position + Vector3.Transform(rest[i].Position - rest[on].Position, bones[on].Rotation), Quaternion.Normalize(bones[on].Rotation * turn));
        }

        Put(bones, bones[0].Position, surface - (float.Lerp(_plan.Upright, _plan.Level, level) * _length) + hips.Y, _plan.Pitch * level);
    }

    // The whole body tilted about a place on it, head up, and that place at a height.
    private static void Put(Span<BoneTransform> bones, Vector3 about, float height, float pitch)
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -pitch);
        var to = about with { Y = height };
        for (var i = 0; i < bones.Length; i++)
        {
            bones[i] = new BoneTransform(to + Vector3.Transform(bones[i].Position - about, turn), Quaternion.Normalize(turn * bones[i].Rotation));
        }
    }

    // Feet that would be in the bed are on it, and their legs bend.
    private void Stand(Pose pose, ISurface bed)
    {
        var bones = pose.Writable;
        for (var i = 0; i < _skeleton.Legs.Length; i++)
        {
            var leg = _skeleton.Legs[i];
            var bearing = leg.Hoof < 0 ? leg.Foot : leg.Hoof;
            var sole = bones[bearing].Position + Vector3.Transform(leg.Sole - _skeleton.Bones[bearing].Position, bones[bearing].Rotation);
            var (ground, _) = FeetOnGround.Under(pose, bed, sole);
            if (sole.Y < ground)
            {
                var foot = bones[leg.Foot];
                _legs.BendOn(i, bones, foot with { Position = foot.Position + new Vector3(0, ground - sole.Y, 0) }, Vector3.Transform(leg.Pole, bones[leg.Upper].Rotation));
                _legs.CarryToes(bones, i, Quaternion.Identity);
            }
        }
    }

    private static double Wrap(double x) => x - Math.Floor(x);

    private static double Smooth(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - (2 * x));
    }
}
