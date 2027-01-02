using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation;

/// <summary>Walks one creature over the ground: makes a <see cref="Pose"/> of where it goes, by its <see cref="Gait"/>.</summary>
/// <remarks>
/// <para>
/// It has one gait or several, slowest first, and goes over from one to the next within about three strides: every number of the two is mixed, and each foot's landing slides from the one's time to
/// the other's. It goes by the way walked, so one that stops half way over stands. Faster than its last gait is for, its strides get longer as far as the gait says (<see cref="Gait.Longest"/>), and then quicker.
/// </para>
/// <para>
/// The stride goes by the distance walked, and by the way the feet travel in a turn on the spot. A foot that is down keeps its
/// place on the body and never slides. One in the air aims at where it has to stand for the hip to pass over it in the
/// middle of its stance. One that rolls (<see cref="Gait.Roll"/>) lifts its heel as the body leaves it behind, over a toe that
/// keeps its place. A foot that already stands well skips its step, so a creature that stops squares up its feet and then
/// stands still.
/// </para>
/// <para>
/// Ground that changes is another Surface (<see cref="ISurface"/> is pure), and the feet that are down then go straight up or
/// down onto it, at once. That and a slide (<see cref="CreatureMotion.Slides"/>) are the only times a foot moves while it is down.
/// </para>
/// <para>
/// The body rides on the feet: at their mean height, tilted as the ground under them is, sinking as a foot takes weight and
/// leaning over those that stand. All of it is look: gameplay reads none of it.
/// </para>
/// <para>Owned by one thread. <see cref="Advance"/> allocates nothing and samples the ground once for each foot in the air.</para>
/// </remarks>
/// <example>
/// <code>
/// var driver = new GaitDriver(walker.Skeleton, walker.Gait);   // or with a second one: (hind.Skeleton, [hind.Gait, .. hind.Faster])
/// // Each Frame:
/// driver.Advance(ground, new CreatureMotion(direction, heading, speed), frame.Delta.TotalSeconds);
/// foreach (var stone in walker.Stones) { var (position, rotation) = driver.Pose.Place(stone.Bone, stone.Offset, stone.Turn); }
/// </code>
/// </example>
public sealed partial class GaitDriver
{
    // The longest time one call moves on: a hitch is a short jump.
    private const double MaxSeconds = 0.25;

    // Springs are worked in steps no longer than this, so that they behave alike at any Frame rate.
    private const double SpringStep = 1.0 / 120;

    // How fast feet go on stepping while the body stands or creeps, as a share of the stride's own rate.
    private const double RestlessRate = 0.62;

    // A foot within this share of a stride of its rest place stands well.
    private const double Tolerance = 0.055;

    // How far a foot may be from its rest place, by the way it goes to either side of it in a stance, before it steps out of turn.
    private const double LeftBehind = 1.25;

    // How long the first stride after a rest begins, as a share of a whole one.
    private const double FirstStride = 0.5;

    // How many strides going over from one gait to the next takes, but for its last hundredth, and how often its spring's own way fits into that.
    private const double OverStrides = 3;
    private const double OverPull = 6.6 / OverStrides;

    // How fast a foot's landing slides meanwhile, against the stride: at a half it takes half as long again or half as long.
    private const double Slides = 0.5;

    // At which share of the speed where a gait took over it goes back, if the gait doesn't say.
    private const double Back = 0.9;

    // How far ahead a step may aim, in seconds.
    private const double MaxAhead = 1.6;

    // How much of its length a leg stretches at most before the body sinks instead, and from where it begins to.
    private const float MaxStretch = 0.998f;
    private const float EasyStretch = 0.96f;

    // How long before a leg needs it the body begins to sink, in seconds: about what its spring takes.
    private const double SinkAhead = 0.3;

    // How much of its time on the ground a foot stands behind the body at most, beyond half of it.
    private const double MostTrail = 0.42;

    // A body that goes over its standing leg (Gait.Upright): how straight that leg gets, and a leg as it lands; how long before it lands a leg begins to pull the
    // body down, and how long after it gives way, in strides; how fast the body follows, a stride; and over how much the way from one leg to the other is rounded, as a
    // share of the leg.
    private const float CarryingStretch = 0.995f;
    private const float LandingStretch = 0.985f;
    private const double PullsBefore = 0.21;
    private const double GivesFor = 0.13;
    private const double FollowPull = 43;
    private const float Rounding = 0.007f;

    // From which share of half a stance's way to either side a foot begins to roll over its toe or back on its heel, and by which share
    // of its swing it is flat between the two.
    private const double RollFrom = 0.3;

    // The same for a body that goes over its standing leg: its heel stays down until the other foot is about to land, or the knee behind would bend too early.
    private const double UprightRollFrom = 0.6;
    private const double FlatBy = 0.5;

    // A hoof lies flat longer, as its pastern gives: from where it begins to roll over its toe.
    private const double HoofRollFrom = 0.4;

    // When in its swing a leg folds the most at its second joint beyond what the first does (Leg.Fold), and when it is done with that: soon after the foot
    // has left the ground, and well before it lands, or the joint would open faster than an animal's does.
    private const double FoldsMostAt = 0.4;
    private const double FoldsUntil = 0.7;

    private readonly Skeleton _skeleton;
    // How it goes now: one of its gaits, or while it goes over from one to another a mixture of both.
    private readonly Gait[] _gaits;
    private readonly int[] _mostInTheAirOf;
    private Numbers _gait;
    private int _mostInTheAir;

    // Which gait it goes for, and how far over it is: 0.5 is half way from the first to the second.
    private int _next;
    private double _over;
    private double _overSpeed;

    // When each foot lands now, as a share of the stride: the gait's, or on the way there.
    private readonly float[] _phases;
    private readonly Foot[] _feet;
    private readonly FootContact[] _contacts;
    private readonly LegIk _legs;
    private readonly double _turnRadius;
    private readonly double _middleAcross;
    private readonly double _middleAlong;
    private readonly double _spreadAcross;
    private readonly double _spreadAlong;
    private readonly bool _isUpright;
    private readonly int _neck = -1;

    private ISurface? _ground;
    private bool _stands;
    private double3 _place;
    private double _phase;

    // Strides since it last stood still.
    private double _walked;
    private double _activity;
    private double _bobLoad;
    private double _thud;
    private Spring _height;
    private Spring _pitch;
    private Spring _vault;

    // How far the ground falls on a metre ahead; only kept by a body with a gait that asks for it (Gait.Leans).
    private Spring _fall;
    private readonly bool _leans;
    private Spring _roll;
    private Spring _bob;
    private Spring _sink;
    private Spring _across;
    private Spring _along;
    private Spring _lookYaw;
    private Spring _lookPitch;

    /// <summary>A creature that stands at rest once it is first advanced.</summary>
    /// <param name="skeleton">Its bones and legs.</param>
    /// <param name="gaits">How it goes, the slowest first: a walk, or a walk and a run. Each but the last says from which speed the next takes over (<see cref="Gait.Until"/>).</param>
    /// <exception cref="ArgumentException">The skeleton has no legs, there is no gait, a gait's phases don't match them, its duty factor, stride or speed is out of range, or they don't go from slow to fast; or a leg of three segments has its knee and hock bend the same way.</exception>
    public GaitDriver(Skeleton skeleton, params ReadOnlySpan<Gait> gaits)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        if (skeleton.Legs.IsEmpty)
        {
            throw new ArgumentException("A gait needs legs, and this skeleton has none: place what doesn't walk by where it is, without a driver.", nameof(skeleton));
        }

        if (gaits.IsEmpty)
        {
            throw new ArgumentException("A creature needs a gait at least.", nameof(gaits));
        }

        var until = 0f;
        for (var i = 0; i < gaits.Length; i++)
        {
            var gait = gaits[i];
            ArgumentNullException.ThrowIfNull(gait);
            if (gait.Phases.IsDefault || gait.Phases.Length != skeleton.Legs.Length)
            {
                throw new ArgumentException($"The gait needs one phase for each of the skeleton's {skeleton.Legs.Length} legs.", nameof(gaits));
            }

            if (!(gait.Duty is > 0 and < 1) || !(gait.Stride > 0) || !(gait.Speed > 0))
            {
                throw new ArgumentException("A gait's duty factor is above 0 and below 1, and its stride and speed are above 0.", nameof(gaits));
            }

            if (i + 1 < gaits.Length && !(gait.Until > until && float.IsFinite(gait.Until)))
            {
                throw new ArgumentException($"Gaits go from the slowest to the fastest, and each but the last says until which speed (Gait.Until): gait {i} says {gait.Until} m/s after {until}.", nameof(gaits));
            }

            if (i > 0 && !(gait.Least < gaits[i - 1].Until))
            {
                throw new ArgumentException($"Gait {i} takes over from {gaits[i - 1].Until} m/s on and goes back below {gait.Least} (Gait.Least): in between it would change to and fro all the time. Let it go back at a lower speed.", nameof(gaits));
            }

            until = gait.Until;
        }

        (_skeleton, _gaits) = (skeleton, gaits.ToArray());
        _mostInTheAirOf = [.. _gaits.Select(MostInTheAir)];
        _gait = new Numbers(gaits[0]);
        _mostInTheAir = _mostInTheAirOf[0];
        _phases = [.. gaits[0].Phases];
        Pose = new Pose(skeleton);
        var legs = skeleton.Legs;
        _feet = new Foot[legs.Length];
        _contacts = new FootContact[legs.Length];
        _leans = LeansAtAll(gaits);
        _legs = new LegIk(skeleton);
        for (var i = 0; i < legs.Length; i++)
        {
            var sole = legs[i].Sole;
            _turnRadius += Math.Sqrt((sole.X * sole.X) + (sole.Z * sole.Z)) / legs.Length;
            _middleAcross += sole.X / (double)legs.Length;
            _middleAlong += sole.Z / (double)legs.Length;
        }

        foreach (var leg in legs)
        {
            _spreadAcross += (leg.Sole.X - _middleAcross) * (leg.Sole.X - _middleAcross);
            _spreadAlong += (leg.Sole.Z - _middleAlong) * (leg.Sole.Z - _middleAlong);
        }

        // Feet all in a row across, as on two legs, say nothing of the slope ahead, and a single one, with no spread at all, of no
        // slope.
        _isUpright = _spreadAlong <= 0.1 * _spreadAcross;
        if (skeleton.Head > 0 && skeleton.Bones[skeleton.Head].Parent is > 0 and var neck && !Bears(neck))
        {
            _neck = neck;
        }

        bool Bears(int bone)
        {
            foreach (var leg in legs)
            {
                if (skeleton.Bones[leg.Upper].Parent == bone)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>The pose of the last <see cref="Advance"/>; the skeleton at rest before the first.</summary>
    public Pose Pose { get; }

    /// <summary>The feet, in the order of the skeleton's legs.</summary>
    public ReadOnlySpan<FootContact> Feet => _contacts;

    /// <summary>Moves the creature on by <paramref name="seconds"/>, and poses it.</summary>
    /// <param name="ground">The ground it walks on, exact.</param>
    /// <param name="motion">Where it is now. A place more than two strides from the last one is a jump: it stands there at rest.</param>
    /// <param name="seconds">The time since the last call, 0 or more; more than a quarter of a second counts as one.</param>
    /// <exception cref="ArgumentException"><paramref name="ground"/> is for looking only (<see cref="ISurface.IsForLookingOnly"/>).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or not a number.</exception>
    [HotPath]
    public void Advance(ISurface ground, in CreatureMotion motion, double seconds)
    {
        ArgumentNullException.ThrowIfNull(ground);
        if (ground.IsForLookingOnly)
        {
            throw new ArgumentException("This ground is for looking only: feet on it would float or sink once finer ground takes its place. Walk on the body's exact ground.", nameof(ground));
        }

        if (!(seconds >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "Time goes on by 0 seconds or more.");
        }

        seconds = Math.Min(seconds, MaxSeconds);
        var body = new BodyFrame(motion.Direction, motion.Heading, ground.Radius);
        _begins = false;
        if (_from is not null || !_stands || (body.Place - _place).Length() > 2 * _gait.Stride)
        {
            Stand(ground, motion, body);
        }

        if (!ReferenceEquals(ground, _ground) && _ground is not null)
        {
            for (var i = 0; i < _feet.Length; i++)
            {
                ref var foot = ref _feet[i];
                if (foot.IsDown)
                {
                    (foot.Place, foot.Normal) = OnGround(ground, foot.Place);
                }
                else
                {
                    (foot.From, foot.FromNormal) = OnGround(ground, foot.From);
                }
            }
        }

        if (motion.Slides != default)
        {
            Slide(ground, motion.Slides * seconds);
        }

        Drift(body, motion.TurnRate, seconds);
        _ground = ground;
        _place = body.Place;
        if (_leans)
        {
            var fall = Fall(ground, body);
            for (var left = seconds; left > 1e-9; left -= SpringStep)
            {
                _fall.Advance(fall, 7, 1, Math.Min(left, SpringStep));
            }
        }

        var rate = StrideRate(WholeWay(motion), body);
        _phase = Wrap(_phase + (rate * seconds));
        GoOver(Math.Abs(WholeWay(motion).Speed), rate * seconds);
        _walked = rate == 0 ? 0 : _walked + (rate * seconds);
        _stays = rate == 0 ? _stays - seconds : 0;
        for (var i = 0; i < _feet.Length; i++)
        {
            Step(i, ground, motion, body, rate, seconds);
        }

        Ride(motion, body, rate, seconds);
        Write(motion, body, rate, seconds);
    }

    // Takes the feet along, those in the air too, or they would be behind when they land.
    private void Slide(ISurface ground, double3 way)
    {
        for (var i = 0; i < _feet.Length; i++)
        {
            ref var foot = ref _feet[i];
            (foot.From, foot.FromNormal) = OnGround(ground, foot.From + way);
            if (foot.IsDown)
            {
                (foot.Place, foot.Normal) = OnGround(ground, foot.Place + way);
            }
        }
    }

    private static bool LeansAtAll(ReadOnlySpan<Gait> gaits)
    {
        foreach (var gait in gaits)
        {
            if (gait.Leans != 0)
            {
                return true;
            }
        }

        return false;
    }

    // How far the ground falls on a metre ahead, over a step's length.
    private double Fall(ISurface ground, in BodyFrame body)
    {
        var half = _gait.Stride / 4.0;
        return Math.Clamp((ground.Sample(Unit(body.Out(0, 0, -half))).Height - ground.Sample(Unit(body.Out(0, 0, half))).Height) / (2 * half), -1, 1);
    }

    // How much farther behind than ahead a foot stands here, as a share of its time on the ground.
    private double Trails() => _leans ? Math.Clamp(_gait.Trail + (_gait.Leans * _fall.Value), -0.3, MostTrail) : _gait.Trail;

    // Puts every foot at its rest place, at once, or goes on from a pose.
    private void Stand(ISurface ground, in CreatureMotion motion, in BodyFrame body)
    {
        _fall = new Spring(_leans ? Fall(ground, body) : 0);
        for (var i = 0; i < _feet.Length; i++)
        {
            var (place, normal) = OnGround(ground, body.Out(_skeleton.Legs[i].Sole));
            _feet[i] = new Foot { IsDown = true, Place = place, Normal = normal, Heading = body.Ahead, From = place, FromNormal = normal, FromHeading = body.Ahead, To = place, ToNormal = normal };
        }

        _stands = true;
        _phase = 0;
        (_next, _over, _overSpeed) = (0, 0, 0);
        Mix();
        _gait.Phases.CopyTo(_phases, 0);
        _walked = 0;
        _activity = 0;
        _drift = 0;
        Array.Clear(_clipFeet);
        if (_from is { } pose)
        {
            _from = null;
            GoOn(pose, ground, motion, body);
        }

        var (height, pitch, roll) = Footing(body);
        _height = new Spring(height);
        _pitch = new Spring(pitch);
        _roll = new Spring(roll);
        (_bob, _sink, _vault, _across, _along, _lookYaw, _lookPitch, _thud) = (default, default, default, default, default, default, default, 0);
        (_lowering, _drift, _sinceTurn, _place) = (default, 0, double.PositiveInfinity, body.Place);
    }

    // Strides a second: by the way the body and, in a turn, the feet go, and on until every foot stands well.
    private double StrideRate(in CreatureMotion motion, in BodyFrame body)
    {
        var rate = Way(motion) / Stride(motion);
        var least = RestlessRate * _gait.Speed / _gait.Stride;
        return rate < least && _stays <= 0 && !StandsWell(body) ? least : rate;
    }

    // How fast the body and, in a turn, the feet go.
    private double Way(in CreatureMotion motion) => Math.Abs(motion.Speed) + (Math.Abs(motion.TurnRate) * _turnRadius);

    // Slower means shorter strides too, not only fewer (Alexander: a stride goes by about the 0.6th power of speed). So is the first
    // one after a rest: all feet stand side by side then, and the last to step would be left far behind by a whole one.
    private double Stride(in CreatureMotion motion) =>
        _gait.Stride * Math.Clamp(Math.Pow(Way(motion) / _gait.Speed, 0.6), 0.5, _gait.Longest) * (FirstStride + ((1 - FirstStride) * Smooth(Math.Min(1, _walked))));

    private bool StandsWell(in BodyFrame body)
    {
        for (var i = 0; i < _feet.Length; i++)
        {
            if (!_feet[i].IsDown || Astray(i, body.Out(_skeleton.Legs[i].Sole), body) > Tolerance * _gait.Stride)
            {
                return false;
            }
        }

        return true;
    }

    // How far a foot stands from where it should, along the ground.
    private double Astray(int leg, double3 aim, in BodyFrame body)
    {
        var way = aim - _feet[leg].Place;
        way -= body.Up * double3.Dot(way, body.Up);
        return way.Length();
    }

    private void Step(int leg, ISurface ground, in CreatureMotion motion, in BodyFrame body, double rate, double seconds)
    {
        ref var foot = ref _feet[leg];
        foot.HasLanded = false;
        var share = Wrap(_phase - _phases[leg]);
        var swing = 1 - _gait.Duty;
        if (foot.IsDown)
        {
            if (_stays > 0 && rate == 0)
            {
                return;
            }

            // Its time to step, or late in it; or left so far behind that it can't wait for its time.
            var window = (share - _gait.Duty) / swing;
            var astray = Astray(leg, Aim(leg, motion, body, rate, 0), body);
            var isLeftBehind = Astray(leg, body.Out(_skeleton.Legs[leg].Sole), body) > LeftBehind * _gait.Duty / 2 * Stride(motion) * (1 + (2 * Math.Abs(Trails()))) || IsOutOfReach(leg);
            if (!(window is >= 0 and < 0.5 && astray > Tolerance * _gait.Stride) && !isLeftBehind)
            {
                return;
            }

            // It waits for another to land rather than have more in the air than the gait does: one that stops in the middle of a stride
            // has feet left behind on both sides, and would hang over the ground.
            if (InTheAir() >= _mostInTheAir)
            {
                return;
            }

            foot.LiftedRoll = Roll(leg, body, 0);
            foot.LiftedFlex = Flex(leg, body, 0);
            foot.IsDown = false;
            foot.Swung = 0;
            foot.Pace = _clips is not null ? FindsItsTurn(share, swing) : isLeftBehind || window < 0 ? 1 / swing : 1 / (swing * (1 - window));
            if (_clips is not null && window >= 0 && window * swing <= rate * seconds)
            {
                // As far through the air as the clip is by now. Begun with this whole Frame, it would be ahead of the clip and land a Frame early: a jerk at either end.
                foot.Pace = 1 / swing;
                foot.Swung = window - (foot.Pace * rate * seconds);
            }

            (foot.From, foot.FromNormal, foot.FromHeading) = (foot.Place, foot.Normal, foot.Heading);
        }

        if (_gaits.Length > 1 && _phases[leg] != _gait.Phases[leg])
        {
            // It is on its way to another time to land: as fast as it takes to be there then.
            foot.Pace = Math.Clamp((1 - foot.Swung) / Math.Max(1e-3, 1 - share), 0.5 / swing, 2 / swing);
        }

        var swung = foot.Swung + (foot.Pace * rate * seconds);
        foot.Swung = Math.Min(1, swung);

        // By clips a foot that landed between two Frames stands where it was then, and not a Frame's way farther ahead.
        var (to, normal) = OnGround(ground, Aim(leg, motion, body, rate, _clips is null ? foot.Swung : swung));
        (foot.To, foot.ToNormal) = (to, normal);
        if (foot.Swung >= 1)
        {
            foot.IsDown = foot.HasLanded = true;
            (foot.Place, foot.Normal, foot.Heading) = (to, normal, body.Ahead);
            _bobLoad += 1;
            return;
        }

        var (before, part) = (Smooth(Math.Max(0, foot.Swung - (foot.Pace * rate * seconds))), Smooth(foot.Swung));
        var step = (to - foot.From).Length();
        var full = Math.Clamp(step / (0.6 * _gait.Stride), 0.35, 1);
        var lift = _gait.Lift * full * Math.Sin(Math.PI * Math.Pow(foot.Swung, 0.85));
        foot.Place = foot.From + ((to - foot.From) * part) + (body.Up * lift);
        foot.Normal = Unit((foot.FromNormal * (1 - part)) + (normal * part));
        foot.Heading = _clips is null ? Unit((foot.FromHeading * (1 - part)) + (body.Ahead * part)) : TurnsTo(foot.Heading, body, part, before);
    }

    // How far a foot is rolled, once the body has gone on by so many metres: above 0 over its toe with the heel up, below 0 back on its
    // heel with the toes up. While it is down by how far it is from its rest place, so one that stands well lies flat; and in the air
    // from how it lifted back to flat, and on to how it lands.
    private float Roll(int leg, in BodyFrame body, double further)
    {
        if (_gait.Roll == 0 && _gait.Strike == 0)
        {
            return 0;
        }

        ref readonly var foot = ref _feet[leg];
        if (!foot.IsDown)
        {
            return foot.Swung < FlatBy
                ? foot.LiftedRoll * (float)(1 - Smooth(foot.Swung / FlatBy))
                : RollAt(leg, foot.To, body.Ahead, body, 0) * (float)Smooth((foot.Swung - FlatBy) / (1 - FlatBy));
        }

        return RollAt(leg, foot.Place, foot.Heading, body, further);
    }

    // How far behind its rest place a foot stands, as a share of the way it goes to either side of it in a stance.
    private double Behind(int leg, double3 place, double3 heading, in BodyFrame body, double further)
    {
        var behind = double3.Dot(body.Out(_skeleton.Legs[leg].Sole) - place, heading) + further;
        var share = behind / (_gait.Duty * _gait.Stride / 2);
        return share / (1 + (2 * Math.Sign(share) * Trails()));
    }

    // How far a hoof is bent against the foot over it, once the body has gone on by so many metres: while it is down as far as the foot gives under the weight, most in the middle of its stand and
    // not at all as it lands and lifts, and in the air as far as it is tucked under.
    private float Flex(int leg, in BodyFrame body, double further)
    {
        ref readonly var foot = ref _feet[leg];
        ref readonly var limb = ref _skeleton.Legs.ItemRef(leg);
        if (limb.Hoof < 0)
        {
            return 0;
        }

        return foot.IsDown
            ? FlexAt(leg, foot.Place, foot.Heading, body, further)
            : (foot.LiftedFlex * (float)(1 - Smooth(Math.Min(1, foot.Swung / FlatBy)))) + (limb.Tucks * (float)InSwing(foot.Swung));
    }

    // The same for a foot that stands at a place.
    private float FlexAt(int leg, double3 place, double3 heading, in BodyFrame body, double further)
    {
        ref readonly var limb = ref _skeleton.Legs.ItemRef(leg);
        return limb.Hoof < 0 ? 0 : limb.Gives * (float)(Math.Min(1.3, _activity) * Smooth(1 - Math.Min(1, Math.Abs(Behind(leg, place, heading, body, further)))));
    }

    // How far a foot that stands at a place is rolled.
    private float RollAt(int leg, double3 place, double3 heading, in BodyFrame body, double further)
    {
        var share = Behind(leg, place, heading, body, further);
        var from = share <= 0 ? RollFrom : _skeleton.Legs[leg].Hoof >= 0 ? HoofRollFrom : RollFrom + ((UprightRollFrom - RollFrom) * _gait.Upright);
        var part = (float)Smooth(Math.Clamp((Math.Abs(share) - from) / (1 - from), 0, 1));
        return share > 0 ? _gait.Roll * part : -_gait.Strike * part;
    }

    // How a leg's shoulder blade is turned, once the body has gone on by so many metres: with its foot, which is ahead of its rest
    // place as it lands and behind as it lifts.
    private Quaternion Blade(int leg, in BodyFrame body, double further)
    {
        var ahead = body.In(_feet[leg].Place).Z - _skeleton.Legs[leg].Sole.Z - further;
        var angle = _skeleton.Legs[leg].Blade * Math.Clamp(ahead / (_gait.Duty * _gait.Stride / 2), -1, 1);
        return Quaternion.CreateFromAxisAngle(Vector3.UnitX, (float)-angle);
    }

    // Where a leg's hip is on the body, once that has gone on by so many metres.
    private Vector3 Hip(int leg, ReadOnlySpan<BoneTransform> bones, in BodyFrame body, double further)
    {
        var upper = _skeleton.Legs[leg].Upper;
        if (_skeleton.Legs[leg].Blade == 0 || further == 0)
        {
            return bones[upper].Position;
        }

        var rest = _skeleton.Bones;
        var blade = rest[upper].Parent;
        return bones[blade].Position + Vector3.Transform(rest[upper].Position - rest[blade].Position, bones[rest[blade].Parent].Rotation * Blade(leg, body, further));
    }

    private int InTheAir()
    {
        var count = 0;
        foreach (ref readonly var foot in _feet.AsSpan())
        {
            count += foot.IsDown ? 0 : 1;
        }

        return count;
    }

    // The most feet a gait has in the air at once, which is so just after one of them lifts. One that lands in that moment doesn't count.
    private static int MostInTheAir(Gait gait)
    {
        const double Rounding = 1e-5;
        var most = 1;
        foreach (var lifting in gait.Phases)
        {
            var count = 0;
            foreach (var phase in gait.Phases)
            {
                var share = Wrap(lifting + gait.Duty - phase);
                count += share > gait.Duty - Rounding && share < 1 - Rounding ? 1 : 0;
            }

            most = Math.Max(most, count);
        }

        return most;
    }

    // Where a foot that has swung so far has to land: its rest place under where the body will be in the middle of its stance.
    private double3 Aim(int leg, in CreatureMotion motion, in BodyFrame body, double rate, double swung)
    {
        if (rate <= 0)
        {
            return body.Out(_skeleton.Legs[leg].Sole);
        }

        var pace = _feet[leg].IsDown ? 1 / (1 - _gait.Duty) : _feet[leg].Pace;
        var ahead = Math.Min(MaxAhead, (((1 - swung) / pace) + (_gait.Duty / 2) - (_gait.Duty * Trails())) / rate);
        var turn = Turns(motion.TurnRate, ahead);
        var way = motion.Speed * ahead;
        var (sin, cos) = Math.SinCos(turn);
        var (halfSin, halfCos) = Math.SinCos(turn / 2);
        var sole = Under(leg);
        return body.Out(
            (sole.X * cos) + (sole.Z * sin) + (way * halfSin) + Drifts(ahead),
            0,
            (sole.Z * cos) - (sole.X * sin) + (way * halfCos));
    }

    // The body on its feet: its height, tilt, bob, lean and look, each eased by a spring.
    private void Ride(in CreatureMotion motion, in BodyFrame body, double rate, double seconds)
    {
        var (height, pitch, roll) = Footing(body);
        height += Leads(motion.Speed);
        var pace = Math.Min(1.3, rate * _gait.Stride / _gait.Speed);
        var (across, along) = Weight(rate);
        var (yaw, nod) = Look(motion, body);

        // A landing pushes the body down: Bob deep, shared by the feet that land in half a stride, and over a few Frames, or it
        // would look like a hiccup.
        _thud += _bobLoad * 2 / _feet.Length * Blend(Thud(_gait.From), Thud(_gait.To)) * BobPull * 2.2 * pace;
        _bobLoad = 0;
        for (var left = seconds; left > 1e-9; left -= SpringStep)
        {
            var step = Math.Min(left, SpringStep);
            _activity += (pace - _activity) * (1 - Math.Exp(-step * 5));
            _height.Advance(height, HeightPull, 1, step);
            _pitch.Advance(pitch, 7, 1, step);
            _roll.Advance(roll, 7, 1, step);
            var push = _thud * (1 - Math.Exp(-step * 15));
            _thud -= push;
            _bob.Push(-push);
            _bob.Advance(0, BobPull, 0.45, step);
            _across.Advance(across, 9, 1, step);
            _along.Advance(along, 9, 1, step);
            _lookYaw.Advance(yaw, 3.4, 1, step);
            _lookPitch.Advance(nod, 3.4, 1, step);
        }
    }

    private const double BobPull = 13;

    // How quickly the body's height follows its feet.
    private const double HeightPull = 13;

    // By which share of a slope's angle a body on two legs leans into it, uphill ahead and downhill back. More by clips: somebody who runs is recorded leaning ahead, and downhill seemed to fall.
    private const double LeansIn = 0.35;
    private const double LeansInByClip = 0.7;

    // Where the feet say the body is: the ground's mean height under them, and how it tilts ahead and to the left.
    private (double Height, double Pitch, double Roll) Footing(in BodyFrame body)
    {
        var (sum, ahead, across, slope) = (0.0, 0.0, 0.0, 0.0);
        for (var i = 0; i < _feet.Length; i++)
        {
            ref readonly var foot = ref _feet[i];

            // Under a foot in the air, the ground between where it was and where it lands.
            var part = foot.IsDown ? 1 : Smooth(foot.Swung);
            var at = foot.IsDown ? foot.Place : foot.From + ((foot.To - foot.From) * part);
            var height = double3.Dot(at - body.Place, body.Up);
            var sole = _skeleton.Legs[i].Sole;
            sum += height;

            // From the middle of the feet: heights are from the reference sphere, hundreds of metres, and would tip a creature whose
            // feet don't balance about its own middle.
            ahead += height * (sole.Z - _middleAlong);
            across += height * (sole.X - _middleAcross);
            slope -= double3.Dot(foot.Normal, body.Ahead) / Math.Max(0.2, double3.Dot(foot.Normal, body.Up));
        }

        var count = Math.Max(1, _feet.Length);
        var pitch = _isUpright ? 0 : 0.8 * Math.Atan(ahead / _spreadAlong);

        // On two legs it leans into the slope instead, so that its weight stays over its feet.
        var lean = _isUpright ? -(_clips is null ? LeansIn : LeansInByClip) * Math.Atan(slope / count) : 0;
        var roll = _spreadAcross > 0 ? (_isUpright ? 0.3 : 0.7) * Math.Atan(across / _spreadAcross) : 0;
        return (sum / count, pitch + lean, roll);
    }

    // Where the weight is, from the middle: over the feet that stand, a little before they do, as a body shifts its weight before
    // it lifts a foot.
    private (double Across, double Along) Weight(double rate)
    {
        if (rate <= 0)
        {
            return default;
        }

        const double Lead = 0.12;
        const double Ramp = 0.14;
        var (total, across, along) = (0.0, 0.0, 0.0);
        for (var i = 0; i < _feet.Length; i++)
        {
            var share = Wrap(_phase + (Lead * rate) - _phases[i]);
            var stands = share < _gait.Duty ? Math.Min(1, Math.Min(share, _gait.Duty - share) / Ramp) : 0;
            var weight = 0.05 + Smooth(stands);
            total += weight;
            across += weight * _skeleton.Legs[i].Sole.X;
            along += weight * _skeleton.Legs[i].Sole.Z;
        }

        return (Math.Clamp(0.7 * across / total, -_gait.Sway, _gait.Sway), Math.Clamp(0.3 * along / total, -_gait.Sway / 2, _gait.Sway / 2));
    }

    // The head's turn: to what it looks at, as far as a neck goes, or a little into a turn.
    private (double Yaw, double Pitch) Look(in CreatureMotion motion, in BodyFrame body)
    {
        if (_skeleton.Head < 0)
        {
            return default;
        }

        if (motion.LookAt is not { } point)
        {
            return (Math.Clamp(motion.TurnRate * 0.7, -0.6, 0.6), 0);
        }

        var eye = _skeleton.Bones[_skeleton.Head].Position;
        var way = body.In(point) - new double3(eye.X, eye.Y + _height.Value, eye.Z);
        var flat = Math.Sqrt((way.X * way.X) + (way.Z * way.Z));
        return (Math.Clamp(Math.Atan2(way.X, way.Z), -1.15, 1.15), Math.Clamp(Math.Atan2(way.Y, flat) - _pitch.Value, -0.6, 0.6));
    }

    // Poses the bones: the body from its springs, what hangs on it, then the legs down to their feet.
    private void Write(in CreatureMotion motion, in BodyFrame body, double rate, double seconds)
    {
        var bones = Pose.Writable;
        var rest = _skeleton.Bones;
        Pose.Origin = body.Place + (body.Up * _height.Value);
        Pose.Axes = body.Axes;

        // Its body is lowest as a foot lands and highest over a standing leg, twice a stride. With moments in the air it is the other way round.
        // Between two gaits the one way fades out while the other fades in: neither is ever hurried or turned round.
        var rise = Blend(Rise(_gait.From), Rise(_gait.To));
        var lean = _isUpright ? 0.3 * _across.Value / Math.Max(0.1, rest[0].Position.Y) : 0;
        var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitX, (float)-_pitch.Value) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)(_roll.Value - lean));
        bones[0] = new BoneTransform(rest[0].Position + new Vector3((float)_across.Value, (float)(_bob.Value + rise), (float)_along.Value), tilt);

        // On more than two legs it tilts about the point over its middle, not about its first bone. One whose first bone is its pelvis would else lift its chest far off its forelegs on a slope.
        if (!_isUpright && rest[0].Position.Z != 0)
        {
            var off = new Vector3(0, 0, rest[0].Position.Z);
            bones[0] = bones[0] with { Position = bones[0].Position + (Vector3.Transform(off, tilt) - off) };
        }

        var share = ClipShare();
        if (share > 0)
        {
            // It leans into a slope as ever, but shifts its weight and goes up and down as the clip does.
            var slope = Quaternion.CreateFromAxisAngle(Vector3.UnitX, (float)-_pitch.Value) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)_roll.Value);
            var middle = new Vector3(0, 0, _isUpright ? 0 : rest[0].Position.Z);
            bones[0] = new BoneTransform(Vector3.Lerp(bones[0].Position, rest[0].Position + ClipHips() + (Vector3.Transform(middle, slope) - middle), share), Quaternion.Slerp(bones[0].Rotation, Quaternion.Normalize(slope * ClipTurn(0)), share));
        }

        var look = _neck < 0 ? 1f : 0.6f;
        for (var i = 1; i < bones.Length; i++)
        {
            ref readonly var on = ref bones[rest[i].Parent];
            var turn = i == _skeleton.Head ? Turn(look) : i == _neck ? Turn(1 - look) : Quaternion.Identity;
            bones[i] = new BoneTransform(on.Position + Vector3.Transform(rest[i].Position - rest[rest[i].Parent].Position, on.Rotation), on.Rotation * turn);
            Swing(ref bones[i], i, _gait.From, 1 - _gait.Part);
            Swing(ref bones[i], i, _gait.To, _gait.Part);
            if (share > 0 && _clips!.Moves(i))
            {
                bones[i] = bones[i] with { Rotation = Quaternion.Slerp(bones[i].Rotation, Quaternion.Normalize(on.Rotation * ClipTurn(i) * turn), share) };
            }

            for (var leg = 0; leg < _feet.Length; leg++)
            {
                if (_skeleton.Legs[leg].Blade != 0 && rest[_skeleton.Legs[leg].Upper].Parent == i)
                {
                    // A clip that moves the blade itself has it as it was.
                    var own = share > 0 && _clips!.Moves(i) ? 1 - share : 1;
                    bones[i] = bones[i] with { Rotation = bones[i].Rotation * (own == 1 ? Blade(leg, body, 0) : Quaternion.Slerp(Quaternion.Identity, Blade(leg, body, 0), own)) };
                }
            }
        }

        for (var i = 0; i < _clipFeet.Length; i++)
        {
            PlaceByClip(i, motion, body, share, rate, seconds);
        }

        Sink(bones, motion, body, rate, seconds);
        for (var i = 0; i < _feet.Length; i++)
        {
            if (_clips is not null)
            {
                BendByClip(i, bones, share);
                _contacts[i] = new FootContact(_feet[i].Place, _feet[i].Normal, _feet[i].IsDown, _feet[i].HasLanded);
                continue;
            }

            var pole = Vector3.Transform(_skeleton.Legs[i].Pole, bones[rest[_skeleton.Legs[i].Upper].Parent].Rotation);
            var flex = Flex(i, body, 0);
            _legs.Bend(i, bones, Ankle(i, _feet[i].Place, body, Roll(i, body, 0), flex), pole, (float)Folds(_feet[i], _skeleton.Legs[i].Fold));
            if (_skeleton.Legs[i].Hoof is >= 0 and var hoof)
            {
                bones[hoof] = bones[hoof] with { Rotation = bones[_skeleton.Legs[i].Foot].Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitX, flex) };
            }

            ref readonly var foot = ref _feet[i];
            _contacts[i] = new FootContact(foot.Place, foot.Normal, foot.IsDown, foot.HasLanded);
        }

        _legs.CarryToes(bones);
        for (var i = 0; i < _clipFeet.Length; i++)
        {
            if (_shapes[i].Toes is >= 0 and var toes)
            {
                bones[toes] = bones[toes] with { Rotation = _clipFeet[i].Toes };
            }
        }

        Quaternion Turn(float part) =>
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)_lookYaw.Value * part) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, (float)-_lookPitch.Value * part);
    }

    // Swings a bone along with the stride, as one of the gaits has it, by its share.
    private void Swing(ref BoneTransform bone, int index, Gait gait, double part)
    {
        if (part == 0)
        {
            return;
        }

        foreach (var swing in gait.Swings)
        {
            if (swing.Bone == index)
            {
                var angle = swing.Angle * Math.Min(1.2, _activity) * Math.Cos(2 * Math.PI * (_phase - swing.Phase)) * part;
                bone = bone with { Rotation = bone.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitX, (float)-angle) };
            }
        }
    }

    // How far a gait's way up and down is that of a run and not a walk's: with feet that stand for less than half of the stride.
    private static double Flies(Gait gait) => gait.Duty >= 0.5f ? 0 : Smooth(Math.Clamp((0.5 - gait.Duty) / 0.08, 0, 1));

    // How deep a landing pushes it: not where it is in the air between two steps, where the landing is part of its way up and down.
    private static double Thud(Gait gait) => gait.Bob * (1 - Flies(gait));

    // How high a gait has the body just now, from its middle height.
    private double Rise(Gait gait) => -0.5 * gait.Bob * Math.Min(1, _activity) * Math.Cos(4 * Math.PI * (_phase - (Flies(gait) * gait.Duty / 2)));

    // Between what the two gaits have; with one alone its own, to the bit.
    private double Blend(double from, double to) => _gait.Part == 0 ? from : from + ((to - from) * _gait.Part);

    // Goes on from gait to gait by the way it has gone, in strides: half way over it stays there if it stops, and nothing goes by the time.
    private void GoOver(double speed, double strides)
    {
        if (_clips is not null)
        {
            MixBySpeed(speed, strides);
            return;
        }

        if (_gaits.Length == 1)
        {
            return;
        }

        if (_next + 1 < _gaits.Length && speed > _gaits[_next].Until)
        {
            _next++;
        }
        else if (_next > 0 && speed < (_gaits[_next].Least > 0 ? _gaits[_next].Least : Back * _gaits[_next - 1].Until))
        {
            _next--;
        }

        // Standing, with every foot in its place, it begins anew with whatever gait it needs. Else by a spring that doesn't swing past, so that one that turns back half way does it
        // softly, too.
        var (left, pull) = (_over - _next, OverPull);
        if (strides == 0 || (Math.Abs(left) < 0.002 && Math.Abs(_overSpeed) < 0.01))
        {
            (left, _overSpeed) = (0, 0);
        }
        else
        {
            var push = _overSpeed + (left * pull);
            var fade = Math.Exp(-pull * strides);
            (left, _overSpeed) = ((left + (push * strides)) * fade, (_overSpeed - (push * pull * strides)) * fade);
        }

        SlideLandings(strides);
        if (_next + left != _over)
        {
            _over = Math.Clamp(_next + left, 0, _gaits.Length - 1);
            Mix();
        }
    }

    // When each foot lands goes over to when the gait has it land.
    private void SlideLandings(double strides)
    {
        for (var i = 0; i < _phases.Length; i++)
        {
            // A foot lands sooner or later only while it is in the air. If that slid while it stands, it would stand too long and hold the body back.
            var way = _gait.Phases[i] - _phases[i];
            if (way != 0 && (strides == 0 || !_feet[i].IsDown))
            {
                way -= MathF.Round(way);
                var most = (float)(Slides * strides);
                _phases[i] = strides == 0 || MathF.Abs(way) <= most ? _gait.Phases[i] : (float)Wrap(_phases[i] + Math.Clamp(way, -most, most));
            }
        }
    }

    // The numbers of where it is between two gaits.
    private void Mix()
    {
        var first = Math.Min((int)_over, _gaits.Length - 1);
        var part = _over - first;
        if (part == 0)
        {
            _gait.Set(_gaits[first]);
            _mostInTheAir = _mostInTheAirOf[first];
            return;
        }

        _gait.Set(_gaits[first], _gaits[first + 1], (float)part);
        _mostInTheAir = Math.Max(_mostInTheAirOf[first], _mostInTheAirOf[first + 1]);
    }

    // Lowers the body so that every leg reaches the foot it stands on: ahead of time and softly, and what is still missing at once.
    // A foot in the air asks for nothing; it trails a little instead.
    private void Sink(Span<BoneTransform> bones, in CreatureMotion motion, in BodyFrame body, double rate, double seconds)
    {
        var (soon, now) = (0f, 0f);
        for (var i = 0; i < _feet.Length; i++)
        {
            ref readonly var foot = ref _feet[i];
            var hip = Hip(i, bones, body, 0);
            var length = _legs.Length(i);

            // The moment it asks for: as far ahead as it stands, or when it lands.
            var ahead = SinkAhead;
            if (rate > 0)
            {
                ahead = foot.IsDown ? Math.Clamp((_gait.Duty - Wrap(_phase - _phases[i])) / rate, 0, SinkAhead) : (1 - foot.Swung) / (foot.Pace * rate);
            }

            if (ahead <= SinkAhead)
            {
                var (way, turn) = ((float)(motion.Speed * ahead), (float)(motion.TurnRate * ahead));
                var there = foot.IsDown ? Hip(i, bones, body, way) : hip;
                var then = there + new Vector3(turn * there.Z, 0, way - (turn * there.X));
                soon = MathF.Max(soon, LegIk.Missing(then - Ankle(i, foot.IsDown ? foot.Place : foot.To, body, foot.IsDown ? Roll(i, body, way) : RollAt(i, foot.To, body.Ahead, body, way), foot.IsDown ? Flex(i, body, way) : FlexAt(i, foot.To, body.Ahead, body, way)).Position, EasyStretch * length));
            }

            if (foot.IsDown)
            {
                now = MathF.Max(now, LegIk.Missing(hip - Ankle(i, foot.Place, body, Roll(i, body, 0), Flex(i, body, 0)).Position, MaxStretch * length));
            }
        }

        var most = 0.45f * _skeleton.Bones[0].Position.Y;
        soon = MathF.Min(soon, most);
        for (var left = seconds; left > 1e-9; left -= SpringStep)
        {
            _sink.Advance(soon, 13, 1, Math.Min(left, SpringStep));
        }

        // What has to be at once is where the spring goes on from, or the body would jump up again when the foot lifts.
        _sink.Raise(MathF.Min(now, most));
        var sink = MathF.Max(0, (float)_sink.Value);
        if (_gait.Upright != 0)
        {
            sink += (Vault(bones, motion, body, rate, seconds, MathF.Min(now, most)) - sink) * _gait.Upright;
        }

        if (_clips is not null)
        {
            SinkByClip(bones, sink, ClipShare(), motion.Speed, rate, seconds);
            return;
        }

        for (var i = 0; i < bones.Length; i++)
        {
            bones[i] = bones[i] with { Position = bones[i].Position - new Vector3(0, sink, 0) };
        }
    }

    // How far a body comes down that goes over its standing leg: no farther than its legs need now, and in time for the one that lands.
    private float Vault(ReadOnlySpan<BoneTransform> bones, in CreatureMotion motion, in BodyFrame body, double rate, double seconds, float least)
    {
        var need = 0f;
        for (var i = 0; i < _feet.Length; i++)
        {
            ref readonly var foot = ref _feet[i];
            var length = _legs.Length(i);
            var hip = Hip(i, bones, body, 0);
            float own;
            if (foot.IsDown)
            {
                var since = rate > 0 ? Wrap(_phase - _phases[i]) : 1;
                var stretch = LandingStretch + ((CarryingStretch - LandingStretch) * (float)Smooth(Math.Min(1, since / GivesFor)));
                own = LegIk.Missing(hip - Ankle(i, foot.Place, body, Roll(i, body, 0), Flex(i, body, 0)).Position, stretch * length);
            }
            else
            {
                var left = (1 - foot.Swung) / foot.Pace;
                if (rate <= 0 || left >= PullsBefore)
                {
                    continue;
                }

                var (way, turn) = ((float)(motion.Speed * left / rate), (float)(motion.TurnRate * left / rate));
                var then = hip + new Vector3(turn * hip.Z, 0, way - (turn * hip.X));
                own = LegIk.Missing(then - Ankle(i, foot.To, body, RollAt(i, foot.To, body.Ahead, body, way), FlexAt(i, foot.To, body.Ahead, body, way)).Position, LandingStretch * length) * (float)Smooth(1 - (left / PullsBefore));
            }

            // The larger of the two, but round where they cross.
            var round = Rounding * length;
            var apart = need - own;
            need = need == 0 || own == 0 ? MathF.Max(need, own) : (need + own + MathF.Sqrt((apart * apart) + (round * round)) - (round / 4)) / 2;
        }

        need = MathF.Min(need, 0.45f * _skeleton.Bones[0].Position.Y);
        var pull = Math.Max(13, FollowPull * rate);
        for (var left = seconds; left > 1e-9; left -= SpringStep)
        {
            _vault.Advance(need, pull, 1, Math.Min(left, SpringStep));
        }

        _vault.Raise(least);
        return MathF.Max(0, (float)_vault.Value);
    }

    // The foot bone with the foot at a place: turned to its heading, with its sole on the ground's slope, and rolled over its toe or heel. With a hoof all that is the hoof's, and the foot bone stands on it, bent back by flex.
    private BoneTransform Ankle(int leg, double3 place, in BodyFrame body, float roll, float flex = 0)
    {
        var (foot, hoof) = (_skeleton.Legs[leg].Foot, _skeleton.Legs[leg].Hoof);
        if (hoof < 0)
        {
            return Bearing(leg, foot, place, body, roll);
        }

        var under = Bearing(leg, hoof, place, body, roll);
        var turn = under.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -flex);
        return new BoneTransform(under.Position + Vector3.Transform(_skeleton.Bones[foot].Position - _skeleton.Bones[hoof].Position, turn), turn);
    }

    // The bone that bears a leg's sole, with that at a place.
    private BoneTransform Bearing(int leg, int bone, double3 place, in BodyFrame body, float roll)
    {
        ref readonly var foot = ref _feet[leg];
        var up = ToSingle(body.Along(foot.Normal));
        var ahead = ToSingle(body.Along(foot.Heading));
        var left = Vector3.Normalize(Vector3.Cross(up, ahead));
        ahead = Vector3.Cross(left, up);
        var turn = Quaternion.CreateFromRotationMatrix(Rows(left, up, ahead));
        var sole = ToSingle(body.In(place) - new double3(0, _height.Value, 0));
        var (_, _, _, at, _, _, toe, _, heel, _) = _skeleton.Legs[leg];
        var ankle = _skeleton.Bones[bone].Position - at;
        if (roll != 0)
        {
            var tip = new Vector3(0, 0, roll > 0 ? toe : -heel);
            var over = Quaternion.CreateFromAxisAngle(Vector3.UnitX, roll);
            return new BoneTransform(sole + Vector3.Transform(tip + Vector3.Transform(ankle - tip, over), turn), turn * over);
        }

        return new BoneTransform(sole + Vector3.Transform(ankle, turn), turn);
    }

    private static (double3 Place, double3 Normal) OnGround(ISurface ground, double3 at)
    {
        var direction = Unit(at);
        var sample = ground.Sample(direction);
        return (direction * (ground.Radius + sample.Height), sample.Normal);
    }

    private static Matrix4x4 Rows(Vector3 x, Vector3 y, Vector3 z) => new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);

    private static double Wrap(double x) => x - Math.Floor(x);

    // How far a leg's second joint folds now for each radian of the first: alike while the foot stands, to the bit.
    private static double Folds(in Foot foot, float fold)
    {
        if (fold == 1 || foot.IsDown || foot.Swung >= FoldsUntil)
        {
            return 1;
        }

        return 1 + ((fold - 1) * InSwing(foot.Swung));
    }

    // How far through its folding a leg is that has swung so far: up soon after it has left the ground, and down again well before it lands.
    private static double InSwing(double swung) =>
        swung >= FoldsUntil ? 0 : swung < FoldsMostAt ? Smooth(swung / FoldsMostAt) : 1 - Smooth((swung - FoldsMostAt) / (FoldsUntil - FoldsMostAt));

    private static double Smooth(double x) => x * x * (3 - (2 * x));

    private static double3 Unit(double3 v) => v / v.Length();

    private static Vector3 ToSingle(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    // A gait's numbers, or a mixture of two. Of one alone they are the gait's own, to the bit.
    private struct Numbers
    {
        public Numbers(Gait gait)
        {
            Phases = new float[gait.Phases.Length];
            (From, To) = (gait, gait);
            Set(gait);
        }

        public float[] Phases { get; }

        public Gait From { get; private set; }

        public Gait To { get; private set; }

        // How much of it is the second's.
        public float Part { get; private set; }

        public float Duty { get; private set; }

        public float Stride { get; private set; }

        public float Speed { get; private set; }

        public double Longest { get; private set; }

        public float Lift { get; private set; }

        public float Trail { get; private set; }

        public float Leans { get; private set; }

        public float Upright { get; private set; }

        public float Bob { get; private set; }

        public float Sway { get; private set; }

        public float Roll { get; private set; }

        public float Strike { get; private set; }

        public void Stand(float stride, float duty) => (Stride, Duty) = (stride, duty);

        public void Set(Gait gait)
        {
            (From, To, Part) = (gait, gait, 0);
            gait.Phases.CopyTo(Phases);
            (Duty, Stride, Speed, Lift) = (gait.Duty, gait.Stride, gait.Speed, gait.Lift);
            (Bob, Sway, Roll, Strike, Longest) = (gait.Bob, gait.Sway, gait.Roll, gait.Strike, gait.Longest);
            (Trail, Leans, Upright) = (gait.Trail, gait.Leans, gait.Upright);
        }

        public void Set(Gait from, Gait to, float part)
        {
            (From, To, Part) = (from, to, part);
            for (var i = 0; i < Phases.Length; i++)
            {
                // The shorter way round the stride.
                var way = to.Phases[i] - from.Phases[i];
                way -= MathF.Round(way);
                Phases[i] = (float)Wrap(from.Phases[i] + (way * part));
            }

            (Duty, Stride, Speed, Lift) = (Between(from.Duty, to.Duty), Between(from.Stride, to.Stride), Between(from.Speed, to.Speed), Between(from.Lift, to.Lift));
            (Trail, Leans, Upright) = (Between(from.Trail, to.Trail), Between(from.Leans, to.Leans), Between(from.Upright, to.Upright));
            (Bob, Sway, Roll, Strike) = (Between(from.Bob, to.Bob), Between(from.Sway, to.Sway), Between(from.Roll, to.Roll), Between(from.Strike, to.Strike));
            Longest = from.Longest + ((to.Longest - from.Longest) * part);

            float Between(float a, float b) => a + ((b - a) * part);
        }
    }

    private struct Foot
    {
        public bool IsDown;
        public bool HasLanded;
        public double Swung;
        public double Pace;
        public float LiftedRoll;
        public float LiftedFlex;
        public double3 Place;
        public double3 Normal;
        public double3 Heading;
        public double3 From;
        public double3 FromNormal;
        public double3 FromHeading;
        public double3 To;
        public double3 ToNormal;
    }

    // The axes of a creature that stands upright at a place and faces a way.
    internal static doubleQuat Upright(double3 place, double3 heading) => new BodyFrame(place, heading, 1).Axes;

    // The creature's axes where it is on the body, from its place on the reference sphere.
    private readonly struct BodyFrame
    {
        public readonly double3 Place;
        public readonly double3 Up;
        public readonly double3 Ahead;
        public readonly double3 Left;

        public BodyFrame(double3 direction, double3 heading, double radius)
        {
            Up = Unit(direction);
            Ahead = Unit(heading - (Up * double3.Dot(heading, Up)));
            Left = double3.Cross(Up, Ahead);
            Place = Up * radius;
        }

        public doubleQuat Axes
        {
            get
            {
                var q = Quaternion(Left, Up, Ahead);
                return Universe.Rotation.Normalize(q);
            }
        }

        public double3 Out(Vector3 at) => Out(at.X, at.Y, at.Z);

        public double3 Out(double x, double y, double z) => Place + (Left * x) + (Up * y) + (Ahead * z);

        public double3 In(double3 at) => Along(at - Place);

        public double3 Along(double3 way) => new(double3.Dot(way, Left), double3.Dot(way, Up), double3.Dot(way, Ahead));

        // The unit quaternion turning the unit axes onto x, y and z (Shepperd's method, from the largest diagonal term).
        private static doubleQuat Quaternion(double3 x, double3 y, double3 z)
        {
            var trace = x.X + y.Y + z.Z;
            if (trace > 0)
            {
                var s = Math.Sqrt(trace + 1) * 2;
                return new doubleQuat((y.Z - z.Y) / s, (z.X - x.Z) / s, (x.Y - y.X) / s, s / 4);
            }

            if (x.X > y.Y && x.X > z.Z)
            {
                var s = Math.Sqrt(1 + x.X - y.Y - z.Z) * 2;
                return new doubleQuat(s / 4, (y.X + x.Y) / s, (z.X + x.Z) / s, (y.Z - z.Y) / s);
            }

            if (y.Y > z.Z)
            {
                var s = Math.Sqrt(1 + y.Y - x.X - z.Z) * 2;
                return new doubleQuat((y.X + x.Y) / s, s / 4, (z.Y + y.Z) / s, (z.X - x.Z) / s);
            }

            var t = Math.Sqrt(1 + z.Z - x.X - y.Y) * 2;
            return new doubleQuat((z.X + x.Z) / t, (z.Y + y.Z) / t, t / 4, (x.Y - y.X) / t);
        }
    }

    // A damped spring towards a target.
    private struct Spring(double value)
    {
        private double _speed;

        public double Value { get; private set; } = value;

        public void Push(double speed) => _speed += speed;

        // To a value at least.
        public void Raise(double least) => Value = Math.Max(Value, least);

        // Semi-implicit Euler: stable for these pulls at the steps used.
        public void Advance(double target, double pull, double damping, double seconds)
        {
            _speed += ((pull * pull * (target - Value)) - (2 * damping * pull * _speed)) * seconds;
            Value += _speed * seconds;
        }
    }
}
