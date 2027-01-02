using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation;

/// <summary>Poses a body whose feet slide: down a slope too steep to stand on, or over ice. It braces itself by how steep the ground is and how fast it goes, and its feet are on the ground.</summary>
/// <remarks>
/// <para>
/// It makes a whole pose, for a state of <see cref="BodyStates{T}"/> (<see cref="BodyStates{T}.AddPosed"/>): that carries a stride, a fall or a landing over into it and out of it again. When somebody slides is the game's to say, as
/// from <c>Character.Footing</c> and <c>Character.IsSlipping</c> in Physics, and where they slide to is the physics' alone.
/// </para>
/// <para>For any skeleton with legs; a <see cref="SlidePlan"/> says how. One for each body, owned by one thread. <see cref="Apply"/> allocates nothing and samples the ground once, and once for each foot.</para>
/// </remarks>
/// <example>
/// <code>
/// var slide = new SlideStance(human.Skeleton, human.Names, SlidePlan.OnTwoLegs);
/// var slides = states.AddPosed("slides", standsOnGround: true);
/// goes.To(slides, static (in Walker now) =&gt; now.IsSliding, fade: 0.3);
/// slides.To(goes, static (in Walker now) =&gt; !now.IsSliding, fade: 0.35);
///
/// // Each Frame, where the states say so:
/// if (states.Now == slides)
/// {
///     if (states.HasChanged)
///     {
///         slide.Begin();
///     }
///
///     pose.PutAt(walker.Place, walker.Heading);   // turning towards slide.Faces(up, heading, velocity)
///     slide.Apply(pose, ground, walker.Velocity, seconds);
/// }
///
/// states.Apply(pose, ground);
/// </code>
/// </example>
public sealed class SlideStance
{
    // How quickly it goes over to what the ground and its speed ask for, a second: most of the way in some 0.5 s.
    private const double Pull = 7.5;

    // How quickly the way it slides and the slope turn in its eyes, a second: a bump isn't another slope.
    private const double Evens = 7;

    // Slower than this, in m/s, nobody can tell which way it slides.
    private const double Still = 0.1;

    // How quickly its knees give and straighten again, a second, and how low its hips get by that, as a share of its legs' length.
    private const double Gives = 8;
    private const float Lowest = 0.42f;

    // How quickly a body gets faster or slower without its knees having to do with it, in m/s²: as it does in a fall, or sliding down ever faster.
    private const double Falls = 12;

    // The time a step of the physics takes, which may be longer than a Frame: then the speed changes in some Frames only, by as much as in all of a step.
    private const double LeastStep = 1.0 / 60;

    // How long after the physics a body is seen to stop at most, in seconds.
    private const double Behind = 0.05;

    // From how long on a Frame is a hitch, in seconds.
    private const double Hitch = 0.07;

    // Over how long it comes down where a leg is too short, in seconds: there are no steps to even out.
    private const double Settles = 0.25;

    // How much of the way the foot that goes first is lower its hips come down by.
    private const float LowerWith = 0.9f;

    private readonly Skeleton _skeleton;
    private readonly SlidePlan _plan;
    private readonly LegIk _legs;
    private readonly BoneTransform[] _feet;
    private readonly int[] _tracks;
    private readonly bool[] _isOfLegs;
    private readonly Vector3 _middle;
    private readonly Vector3 _joints;
    private readonly float _length;
    private readonly float _widest;

    private Lowering _lowering;
    private Glide _share;
    private Glide _slope;
    private Glide _side;

    // How far its hips are above where they ought to be, as its knees give when its body is stopped or thrown up; and how high that was in the last Frame, how fast it went up as it is seen and by the physics, and before that changed at once how long ago, in metres, m/s and seconds.
    private Glide _gives;
    private double _height;
    private double _goes;
    private double _rises;
    private double _before;
    private double _since;
    private double3 _way;
    private double3 _normal;
    private double _time;
    private int _turns;
    private bool _begins = true;

    /// <summary>For one body.</summary>
    /// <param name="skeleton">Its bones and legs.</param>
    /// <param name="names">What the bones are called, for the plan's <see cref="SlidePlan.Arms"/>.</param>
    /// <param name="plan">How it holds itself.</param>
    /// <exception cref="ArgumentException">It has no legs, or there isn't one name for each bone.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A number of the plan is out of range.</exception>
    public SlideStance(Skeleton skeleton, BoneNames names, SlidePlan plan)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(plan);
        plan.Validate();
        var count = skeleton.Bones.Length;
        if (skeleton.Legs.IsEmpty)
        {
            throw new ArgumentException("Feet slide, and this skeleton has no legs.", nameof(skeleton));
        }

        if (names.All.Length != count)
        {
            throw new ArgumentException($"The skeleton has {count} bones, and there are {names.All.Length} names.", nameof(names));
        }

        (_skeleton, _plan, _feet, _legs) = (skeleton, plan, new BoneTransform[skeleton.Legs.Length], new LegIk(skeleton));
        (_tracks, _isOfLegs) = (new int[count], new bool[count]);
        foreach (var leg in skeleton.Legs)
        {
            _isOfLegs[leg.Upper] = true;
            _middle += leg.Sole / skeleton.Legs.Length;
            _joints += skeleton.Bones[leg.Upper].Position / skeleton.Legs.Length;
        }

        for (var i = 0; i < count; i++)
        {
            _isOfLegs[i] |= i > 0 && _isOfLegs[skeleton.Bones[i].Parent];
            _tracks[i] = i > 0 && !_isOfLegs[i] && plan.Arms is { } arms && names.All[i].Length > 0 ? arms.Bones.IndexOf(names.All[i]) : -1;
        }

        // A single leg is as far from the middle as nothing.
        _widest = 1e-4f;
        for (var i = 0; i < skeleton.Legs.Length; i++)
        {
            var away = skeleton.Legs[i].Sole - _middle;
            _length += _legs.Length(i) / skeleton.Legs.Length;
            _widest = MathF.Max(_widest, new Vector2(away.X, away.Z).Length());
        }
    }

    /// <summary>How much of the plan holds now, from 0 for who hardly slides to 1.</summary>
    public double Share => _share.Value;

    /// <summary>The next <see cref="Apply"/> is the first of a new slide: it begins as the body stands and braces itself from there.</summary>
    public void Begin() => (_begins, _turns) = (true, 0);

    /// <summary>Which way it is to face while it slides: to the side of the slide it is nearer to now, and then to that one until the next <see cref="Begin"/>.</summary>
    /// <param name="up">The way up where it is, of length 1.</param>
    /// <param name="heading">Which way it faces.</param>
    /// <param name="slides">How it slides, in m/s in the body-fixed frame.</param>
    /// <returns>A direction of length 1; <paramref name="heading"/> for who hardly slides.</returns>
    [HotPath]
    public double3 Faces(double3 up, double3 heading, double3 slides)
    {
        var along = slides - (up * double3.Dot(slides, up));
        var speed = along.Length();
        if (speed < Still)
        {
            return heading;
        }

        along *= 1 / speed;
        var left = double3.Cross(up, along);
        _turns = _turns != 0 ? _turns : double3.Dot(heading, left) < 0 ? -1 : 1;
        var (sin, cos) = Math.SinCos(_plan.Turned * _turns);
        return (along * cos) + (left * sin);
    }

    /// <summary>Poses the body where it is.</summary>
    /// <param name="pose">A pose of this skeleton, put where the body is (<see cref="Pose.PutAt"/>). All its bones are written.</param>
    /// <param name="ground">The ground, exact.</param>
    /// <param name="slides">How its body moves, up and down too, in m/s in the body-fixed frame: the speed the physics has, such as <c>Character.Velocity</c>.</param>
    /// <param name="seconds">The time since the last call, 0 or more.</param>
    /// <exception cref="ArgumentException">The pose is another skeleton's, or <paramref name="ground"/> is for looking only.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or not a number.</exception>
    [HotPath]
    public void Apply(Pose pose, ISurface ground, double3 slides, double seconds)
    {
        ArgumentNullException.ThrowIfNull(pose);
        ArgumentNullException.ThrowIfNull(ground);
        if (!ReferenceEquals(pose.Skeleton, _skeleton))
        {
            throw new ArgumentException("The pose is another skeleton's.", nameof(pose));
        }

        if (ground.IsForLookingOnly)
        {
            throw new ArgumentException("This ground is for looking only: feet on it would float or sink once finer ground takes its place. Slide on the body's exact ground.", nameof(ground));
        }

        if (!(seconds >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "Time goes on by 0 seconds or more.");
        }

        var back = new doubleQuat(-pose.Axes.X, -pose.Axes.Y, -pose.Axes.Z, pose.Axes.W);
        var up = pose.Origin * (1 / pose.Origin.Length());
        Look(ground.Sample(up).Normal, up, slides, seconds);

        // Seen from the body: which way it slides, along the level, and how far the ground falls that way.
        var (way, normal) = (InBody(back, _way), InBody(back, _normal));
        var level = new Vector3(way.X, 0, way.Z);
        level = level.LengthSquared() > 1e-8f ? Vector3.Normalize(level) : Vector3.UnitZ;
        var falls = Math.Atan2(Vector3.Dot(normal, level), Math.Max(normal.Y, 0.05f));
        var wanted = Smooth(Math.Clamp(slides.Length() / _plan.FullFrom, 0, 1));
        if (_begins)
        {
            (_share, _slope, _side, _begins) = (new Glide(0), new Glide(falls), new Glide(level.X), false);
            (_gives, _height, _since) = (new Glide(0), pose.Origin.Length(), double.PositiveInfinity);
            _goes = _rises = double3.Dot(slides, up);
            _lowering.Reset();
        }

        Give(pose.Origin.Length(), double3.Dot(slides, up), seconds);
        _share.Advance(wanted, Pull, seconds);
        _slope.Advance(falls, Pull, seconds);
        _side.Advance(level.X, Pull, seconds);
        _time += seconds;
        Write(pose, ground, level, seconds);
    }

    // Its knees take up what its body does at once: the foot of a slope stops that within a step, and a bump throws it up. rises: how fast the body goes up by the physics.
    private void Give(double height, double rises, double seconds)
    {
        var usual = Falls * Math.Max(seconds, LeastStep);
        (_before, _since) = Math.Abs(rises - _rises) > usual ? (_rises, 0) : (_before, _since + seconds);
        _rises = rises;

        // It goes by where the body is seen, which comes a step behind and may stop a little before. Faster than now and than before is a jump to another place, or a while in which nobody looked; in a hitch the physics doesn't keep up.
        var other = _since > Behind ? rises : _before;
        var goes = seconds is > 0 and < Hitch ? Math.Clamp((height - _height) / seconds, Math.Min(Math.Min(rises, other), 0) - usual, Math.Max(Math.Max(rises, other), 0) + usual) : _goes;
        var faster = goes - _goes;
        _gives.Push(Math.Clamp(faster, -usual, usual) - faster);
        _gives.Advance(0, Gives, seconds);
        (_goes, _height) = (goes, height);
    }

    // The way it slides and the slope, evened out.
    private void Look(double3 normal, double3 up, double3 slides, double seconds)
    {
        var along = slides - (up * double3.Dot(slides, up));
        var speed = along.Length();
        var part = _begins ? 1 : 1 - Math.Exp(-Evens * seconds);
        _way = speed < Still ? _way - (up * double3.Dot(_way, up)) : _way + (((along * (1 / speed)) - _way) * part);
        _normal = _begins ? normal : _normal + ((normal - _normal) * part);
    }

    private void Write(Pose pose, ISurface ground, Vector3 level, double seconds)
    {
        var (share, slope, side) = ((float)_share.Value, (float)_slope.Value, (float)_side.Value);
        var sways = _plan.Sways * share;
        var sway = new Vector2((MathF.Sin(Wave(0.61)) * 0.6f) + (MathF.Sin(Wave(1.07)) * 0.4f), (MathF.Sin(Wave(0.47)) * 0.5f) + (MathF.Sin(Wave(0.89)) * 0.5f));

        // About the axis across the slide, ahead above 0: with the slope, and back against the slide.
        var across = Vector3.Cross(Vector3.UnitY, level);
        var lean = Quaternion.CreateFromAxisAngle(across, (_plan.Follows * slope) - (_plan.Back * share) + (sways * sway.X)) * Quaternion.CreateFromAxisAngle(level, sways * sway.Y);

        // Feet ahead stand further ahead and those behind further behind. A steep slope leaves less room: one leg would be straight and the other folded up.
        var flat = MathF.Cos(slope);
        var apart = (_plan.Apart * _length * flat * flat * share) + (_widest * (flat - 1));

        // The foot that goes first stands lower there, and its knee is to stay bent: the hips come down with it by most of that, unless the trunk tilts down after it anyway.
        var lower = (_widest + apart) * MathF.Abs(MathF.Tan(slope)) * LowerWith * (1 - _plan.Follows);
        var hips = _joints - (new Vector3(0, (_plan.Crouch * share * _length) + lower, 0)) - (level * (_plan.Sits * share * _length * flat));

        // However hard it is stopped, it never sits down, and thrown up it gets no longer than its legs are.
        var room = MathF.Max(hips.Y - _middle.Y - (Lowest * _length), 0.01f * _length);
        var bent = (_plan.Crouch * share * _length) + lower + (0.02f * _length);
        var gives = (float)_gives.Value;
        hips.Y += gives < 0 ? room * MathF.Tanh(gives / room) : bent * MathF.Tanh(gives / bent);
        var bones = pose.Writable;
        var rest = _skeleton.Bones;
        bones[0] = new BoneTransform(hips + Vector3.Transform(rest[0].Position - _joints, lean), lean);
        var at = _plan.Arms is { } clip ? clip.Seconds * Math.Clamp(0.5 + (0.5 * side) + (sways * sway.X), 0, 1) : 0;
        for (var i = 1; i < bones.Length; i++)
        {
            ref readonly var on = ref bones[rest[i].Parent];
            var turn = _tracks[i] < 0 ? Quaternion.Identity : Quaternion.Slerp(Quaternion.Identity, _plan.Arms!.TurnAt(_tracks[i], at), share);
            bones[i] = new BoneTransform(on.Position + Vector3.Transform(rest[i].Position - rest[rest[i].Parent].Position, on.Rotation), Quaternion.Normalize(on.Rotation * turn));
        }

        // Every foot where the ground is, tilted as that is.
        var (facing, need) = (MathF.Atan2(level.X, level.Z), 0f);
        for (var i = 0; i < _feet.Length; i++)
        {
            var leg = _skeleton.Legs[i];
            var first = Vector3.Dot(leg.Sole - _middle, level) / _widest;
            var sole = new Vector3(leg.Sole.X, 0, leg.Sole.Z) + (level * (first * apart));
            var (under, faces) = FeetOnGround.Under(pose, ground, sole);
            var turn = Quaternion.Normalize(FeetOnGround.Onto(faces) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, facing * _plan.FootOut * share * Math.Clamp(first, 0, 1)));
            _feet[i] = new BoneTransform(sole + new Vector3(0, under, 0) + Vector3.Transform(rest[leg.Foot].Position - leg.Sole, turn), turn);
            need = MathF.Max(need, LegIk.Missing(bones[leg.Upper].Position - _feet[i].Position, FeetOnGround.MostStretch * _legs.Length(i)));
        }

        // A leg that is too short brings the hips down. Each knee points where its foot does.
        _lowering.Advance(need, Settles, seconds);
        foreach (ref var bone in bones)
        {
            bone = bone with { Position = bone.Position - new Vector3(0, (float)_lowering.Sunk, 0) };
        }

        for (var i = 0; i < _feet.Length; i++)
        {
            var leg = _skeleton.Legs[i];
            if (leg.Hoof >= 0)
            {
                bones[leg.Hoof] = bones[leg.Hoof] with { Rotation = _feet[i].Rotation };
            }

            _legs.Bend(i, bones, _feet[i], Vector3.Transform(leg.Pole, _feet[i].Rotation), folds: 1);
        }

        _legs.CarryToes(bones);

        float Wave(double often) => (float)((_time * often * Math.Tau) % Math.Tau);
    }

    private static Vector3 InBody(doubleQuat back, double3 v)
    {
        var turned = FeetOnGround.Turned(back, v);
        return new Vector3((float)turned.X, (float)turned.Y, (float)turned.Z);
    }

    private static double Smooth(double x) => x * x * (3 - (2 * x));
}
