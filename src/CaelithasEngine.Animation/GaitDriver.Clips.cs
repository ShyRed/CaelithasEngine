using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation;

// Going by clips: the gait goes on being the clock and says where feet stand; hips, back, arms and the legs' way through the air come from the strides it is given.
public sealed partial class GaitDriver
{
    // How straight a leg gets that stands, and one in the air, which trails a little rather than snap straight.
    private const float StandingStretch = 0.9995f;
    private const float FlyingStretch = 0.99f;

    // From where on a leg that stands asks for its heel or the body to help.
    private const float ReachesTo = 0.998f;

    // From which share of that a leg is held back at all.
    private const float EasyStanding = 0.994f;
    private const float EasyFlying = 0.95f;

    // From which share of its swing a foot asks for the hips to be low enough as it lands.
    private const double AsksFrom = 0.4;

    // On a slope a foot asks sooner, and the body stays down for longer once it came down for one, by this much for each metre a metre ahead falls or rises: at every step uphill a hind leg is a little short, and a body that came down for it each
    // time and rose again between was pushed like one that stumbles.
    private const double AsksSooner = 10;
    private const double StaysDown = 30;

    // How often a spring's way fits into a stride as it goes over to what another speed asks for.
    private const double SpeedPull = 5;


    // How much further than the clip's a foot rolls at most for that, in radians.
    private const float MostRoll = 0.3f;

    // How many times as fast the body comes down where a foot that stands would slide.
    private const double Hurry = 5;

    // From how far to the side of the clip's place, as a share of the leg's length, a foot no longer does that, as when somebody turns on the heel; it is over at twice as far.
    private const float FarAside = 0.1f;

    // How far the body comes down at most for its feet, as a share of the leg's length: enough for a slope of some 25 degrees. And by how much a foot that stands may be out of reach before it lifts, whosever turn it is.
    private const float MostSunk = 0.14f;
    private const float MostDown = 0.03f;

    // The same for one on several legs whose gait only begins, within so many strides, or changes: which leg is due then says little, and the others carry.
    private const float MostBehind = 0.008f;
    private const double FirstSteps = 1.5;

    // From how fast sideways, in metres a second, or how fast round, in radians a second, somebody turns sharply.
    private const double Sideways = 0.3;
    private const double Swift = 2;

    // Up to which share of its time in the air a quick step may land for the foot to lift once more in time.
    private const double QuickUntil = 0.25;

    // For how long after that, in seconds, a foot may still be one that was left behind.
    private const double StillLeft = 0.6;

    // How far ahead in time a leg that stands asks for what it will need at the first step, in seconds.
    private const float LooksAhead = 0.15f;

    // And how much of its length at most: a leg that has only stood so far isn't where the clip has it.
    private const float MostAhead = 0.04f;

    // Within how many seconds somebody who turns faces their new way, and how far they turn in a step at most, in radians.
    private const double TurnsWithin = 0.15;
    private const double MostTurn = 0.8;

    // By how much roll that has set in, from flat on.
    private const float HeelIsUp = 0.2f;

    // A hoof that carries lies flat under the body: until its leg is so far behind, and then it is up on its tip by a radian for each so much, as shares of the leg's length. The pastern on it leans over by that and no more than so many radians. Behind goes by where the body will be in so many seconds.
    // How soon a hoof that landed on its tip comes down, in shares a second.
    private const float HoofTipsOver = 0.1f;
    private const float HoofIsFlat = 0.03f;
    private const float PasternLeans = 0.1f;
    private const double HoofFeelsAhead = 0.065;
    private const double HoofComesDown = 30;

    // How much of a stride a foot may be out of turn: one that lifts late still goes by the clip's own foot in the air for that long.
    private const double OutOfTurn = 0.04;

    // How fast a foot that lifts forgets that it stood elsewhere than the clip's did, a second, and as long before it lands it begins to go as the ground does. Slower, and both would show in the middle of its swing.
    private const float Forgets = 15;

    private readonly StrideClips? _clips;
    private readonly FootShape[] _shapes = [];
    private readonly ClipFoot[] _clipFeet = [];
    private readonly bool _landsOtherwise;
    private bool _isChanging;
    private Lowering _lowering;

    // How fast the body goes to its left, in metres a second. Nobody walks sideways by these clips, but whoever turns faces where they are going only a moment later, and feet have to land where the body will be.
    private double _drift;
    private double _sinceTurn = double.PositiveInfinity;

    /// <summary>A body that goes by clips, standing at rest once it is first advanced.</summary>
    /// <remarks>The gait goes on being the clock: it says when a foot lands and where on the real ground it stands. Hips, back, arms and hands, and how the legs swing, are the clips'. Bones no clip moves stay as they hang.</remarks>
    /// <param name="skeleton">Its bones and legs: those the strides were made for.</param>
    /// <param name="strides">At least one, of a walk or a run.</param>
    /// <exception cref="ArgumentException">There is no stride, or they are for another skeleton.</exception>
    public GaitDriver(Skeleton skeleton, StrideClips strides)
        : this(skeleton, strides is null ? throw new ArgumentNullException(nameof(strides)) : strides.Gaits.AsSpan())
    {
        if (!ReferenceEquals(strides.Skeleton, skeleton))
        {
            throw new ArgumentException("The strides were made for another skeleton: they are fitted to one body.", nameof(strides));
        }

        _clips = strides;
        _shapes = [.. skeleton.Legs.Select(leg => new FootShape(leg, skeleton))];
        _clipFeet = new ClipFoot[skeleton.Legs.Length];
        _landsOtherwise = LandsOtherwise(_gaits);
    }

    // What a foot needs to know of its way by the clip, in the body's axes: how far it is from where the clip has it.
    private struct ClipFoot
    {
        public BoneTransform Ankle;
        public Quaternion Toes;
        public Vector3 Knee;

        // While it stands, and how fast that changes; from where and how fast that was as it lifted, it goes over to what it will be as it lands.
        public Vector3 At;
        public Vector3 Off;
        public Vector3 OffSpeed;
        public Vector3 LiftedOff;
        public Vector3 LiftedSpeed;
        public float LiftedRoll;
        public float LiftedToes;

        // How far a hoof may still be up on its tip from how it landed.
        public float Tips;
        public Vector3 LiftedKnee;
        public double LiftedAt;

        // How far the clip's own leg reaches now.
        public float Reach;

        // How far the heel came up to reach, and how much of its leg the landing will be short of.
        public float Heel;
        public float Lacks;

        // How much of its leg it is short of as it stands, however low the body is by then.
        public float Short;
        public bool IsBehind;
        public bool Stood;

        // It landed out of turn, and stays as it landed until its time has come.
        public bool IsEarly;
    }

    // Which stride goes with a speed: 0.5 is half way from the first to the second.
    private double StrideAt(double speed)
    {
        for (var i = 1; i < _gaits.Length; i++)
        {
            if (speed < _gaits[i].Speed)
            {
                return i - 1 + Math.Max(0, (speed - _gaits[i - 1].Speed) / (_gaits[i].Speed - _gaits[i - 1].Speed));
            }
        }

        return _gaits.Length - 1;
    }

    // Goes over to what its speed asks for within about a stride.
    private void MixBySpeed(double speed, double strides)
    {
        var aim = StrideAt(speed);
        if (strides == 0)
        {
            (_over, _overSpeed) = (aim, 0);
        }
        else
        {
            var left = _over - aim;
            var push = _overSpeed + (left * SpeedPull);
            var fade = Math.Exp(-SpeedPull * strides);
            (_over, _overSpeed) = (Math.Clamp(aim + ((left + (push * strides)) * fade), 0, _gaits.Length - 1), (_overSpeed - (push * SpeedPull * strides)) * fade);
        }

        Mix();
        var first = Math.Min((int)_over, _gaits.Length - 1);
        if (_over > first)
        {
            // How far a leg goes while it stands and how long it is in the air: stride and share each mixed by itself would ask for a longer way half way between than legs reach.
            var (a, b, part) = (_gaits[first], _gaits[first + 1], (float)(_over - first));
            var down = float.Lerp(a.Duty * a.Stride, b.Duty * b.Stride, part) / _gait.Speed;
            var air = float.Lerp((1 - a.Duty) * a.Stride / a.Speed, (1 - b.Duty) * b.Stride / b.Speed, part);
            _gait.Stand(_gait.Speed * (down + air), down / (down + air));
        }

        if (_landsOtherwise)
        {
            // While feet go over to another order, one may be left standing that has long lifted in the new one: it may lift then, as others carry the body.
            SlideLandings(strides);
            _isChanging = IsOnItsWay() || Math.Abs(_overSpeed) > 0.1;
        }
        else
        {
            _gait.Phases.CopyTo(_phases, 0);
        }
    }

    // Whether feet land in another order in one stride than in another, as in a trot and a canter. A person's walk and run differ by some hundredths, which is how well a landing is known.
    private static bool LandsOtherwise(Gait[] gaits)
    {
        for (var i = 1; i < gaits.Length; i++)
        {
            for (var leg = 0; leg < gaits[i].Phases.Length; leg++)
            {
                var way = gaits[i].Phases[leg] - gaits[i - 1].Phases[leg];
                if (MathF.Abs(way - MathF.Round(way)) > 0.05f)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The two strides it is between, and how much of it is the second.
    private (StrideClip First, StrideClip Second, float Part) Strides()
    {
        var clips = _clips!.Clips;
        var first = Math.Min((int)_over, clips.Count - 1);
        return (clips[first], clips[Math.Min(first + 1, clips.Count - 1)], (float)(_over - first));
    }

    private Quaternion ClipTurn(int bone)
    {
        var (first, second, part) = Strides();
        return part > 0 ? Quaternion.Slerp(first.Turn(bone, _phase), second.Turn(bone, _phase), part) : first.Turn(bone, _phase);
    }

    private Vector3 ClipHips()
    {
        var (first, second, part) = Strides();
        return part > 0 ? Vector3.Lerp(first.Hips(_phase), second.Hips(_phase), part) : first.Hips(_phase);
    }

    // Where the hip of a leg is now. The leg's own time runs a little faster or slower, for it to stand as long as the gait says.
    private Vector3 ClipHip(int leg)
    {
        var (first, second, part) = Strides();
        return part > 0 ? Vector3.Lerp(first.Hip(leg, _phase), second.Hip(leg, _phase), part) : first.Hip(leg, _phase);
    }

    private LegMoment ClipLeg(int leg, double since)
    {
        var (first, second, part) = Strides();
        var moment = first.Leg(leg, since, _gait.Duty);
        return part > 0 ? LegMoment.Mix(moment, second.Leg(leg, since, _gait.Duty), part) : moment;
    }

    private void Drift(in BodyFrame body, double turnRate, double seconds)
    {
        if (_clips is not null && seconds > 0)
        {
            _drift += ((-body.In(_place).X / seconds) - _drift) * (1 - Math.Exp(-seconds * 25));
            _sinceTurn = Math.Abs(_drift) > Sideways || Math.Abs(turnRate) > Swift ? 0 : _sinceTurn + seconds;
        }
    }

    // How far ahead of its feet's height the body's has to aim to be there on an even slope: a spring that follows something steady trails it by twice the way that goes in one over its pull. A horse that cantered down 15 degrees was
    // carried 18 cm too high by that, more than it can sink, and its forelegs hung over the ground; up the same slope it went as much too low. By clips alone, whose hips are to be where they were recorded.
    // Up a slope not before its first steps are done: who stood has legs as long as standing takes, and the first long step uphill asks for more.
    private double Leads(double speed)
    {
        if (_clips is null)
        {
            return 0;
        }

        var leads = -2 / HeightPull * _fall.Value * speed;
        return leads > 0 ? leads * Smooth(Math.Clamp((_walked / FirstSteps) - 1, 0, 1)) : leads;
    }

    // How far it goes to its left in a time: that ends as soon as it faces its new way.
    private double Drifts(double seconds) => _drift * TurnsWithin * (1 - Math.Exp(-seconds / TurnsWithin));

    // How far it turns in a time. By clips no farther than somebody turns in a step: a turn on the heel is over long before the foot lands.
    private double Turns(double rate, double seconds) => _clips is null ? rate * seconds : Math.Clamp(rate * seconds, -MostTurn, MostTurn);

    // Whether any foot still lands at another time than the gait has it land. How the gaits are mixed comes to rest only little by little, so the last thousandths of a stride don't count: it would go on changing for good.
    private bool IsOnItsWay()
    {
        for (var i = 0; i < _phases.Length; i++)
        {
            var way = _gait.Phases[i] - _phases[i];
            if (MathF.Abs(way - MathF.Round(way)) > 0.003f)
            {
                return true;
            }
        }

        return false;
    }

    // Whether somebody who turns has left a foot so far behind that the body would have to crouch for it: it lifts. Never on the way straight on, where a foot is out of reach for a moment at each step down a steep slope: it would
    // lift before its time, and in a few strides both legs would swing together. While the gait changes only one that is behind its hip was left: one that has just landed ahead, where a steep slope falls away, comes within reach.
    private bool IsOutOfReach(int leg) =>
        _clips is not null
        && ((_sinceTurn < StillLeft && _clipFeet[leg].Short > MostDown * _legs.Length(leg))
            || (_landsOtherwise && (_isChanging || _walked < FirstSteps) && _clipFeet[leg].IsBehind && _clipFeet[leg].Short > MostBehind * _legs.Length(leg)));

    // A foot in the air turns on to where the body faces by now, by the share of what is left. Mixed between where it pointed and where it will, it would spin round at once when somebody turns back.
    private static double3 TurnsTo(double3 heading, in BodyFrame body, double part, double before)
    {
        var way = body.Along(heading);
        var (sin, cos) = Math.SinCos(Math.Atan2(way.X, way.Z) * (1 - ((part - before) / Math.Max(1e-6, 1 - before))));
        return (body.Left * sin) + (body.Ahead * cos);
    }

    // How fast a foot that lifts at this share of its stride swings, in swings a stride: for it to land when its turn comes, or, where that is too far off, by a quick step before which it lifts once more. One that just took a quick step
    // each time would land too early, stand for too long, be out of reach and lift too early again: somebody who turned once would limp for good.
    private double FindsItsTurn(double share, double swing)
    {
        var quick = share + swing;
        var isSoon = share < _gait.Duty ? quick - _gait.Duty > QuickUntil * swing : quick - 1 < (1 - QuickUntil) * swing;
        return isSoon ? 1 / Math.Max(0.2 * swing, 1 - share) : 1 / swing;
    }

    // What feet have to keep up with: the way ahead and to the side.
    private CreatureMotion WholeWay(in CreatureMotion motion) =>
        _drift == 0 ? motion : motion with { Speed = Math.CopySign(Math.Sqrt((motion.Speed * motion.Speed) + (_drift * _drift)), motion.Speed) };

    // Where a foot stands that is right under the body's place, on the way.
    private Vector3 Under(int leg)
    {
        var sole = _skeleton.Legs[leg].Sole;
        if (_clips is null)
        {
            return sole;
        }

        var (first, second, part) = Strides();
        return sole + Vector3.Lerp(first.Beside(leg), second.Beside(leg), part);
    }

    // How much of the pose is the clips': none while it stands.
    private float ClipShare() => _clips is null ? 0 : (float)Smooth(Math.Clamp(_activity * 1.15, 0, 1));

    // Where a foot is by the clip and the ground together.
    private void PlaceByClip(int leg, in CreatureMotion motion, in BodyFrame body, float share, double rate, double seconds)
    {
        ref readonly var foot = ref _feet[leg];
        ref var by = ref _clipFeet[leg];
        var since = Wrap(_phase - _phases[leg]);
        var up = new Vector3(0, (float)_height.Value, 0);
        var sole = OnSole(foot.Normal, foot.Heading, body);
        var place = ToSingle(body.In(foot.Place)) - up;
        LegMoment now;
        Vector3 at;
        if (foot.IsDown)
        {
            // One that stands on for longer goes on by the clip for a moment, then rolls back to how it lands. One that landed out of turn waits for its time.
            var late = _gait.Duty + OutOfTurn;
            by.IsEarly = since > Math.Max(OutOfTurn, 2 * rate * seconds) && (by.IsEarly || (!by.Stood && !_begins));
            since = by.IsEarly ? 0 : since;
            var moment = Math.Min(since, late);
            now = ClipLeg(leg, moment).Down;
            now = since > late ? LegMoment.Mix(now, ClipLeg(leg, 0).Down, (float)Smooth(Math.Min(1, (since - late) / (0.9 - late)))) : now;
            now = now with { Roll = _shapes[leg].Rolls(now.Roll + FollowsLeg(leg, place, sole, now)) };
            if (_shapes[leg].IsHoof)
            {
                // The clip's stride goes on as the body stops or turns on the spot, and by its time alone a hoof that carries would go up on its tip.
                var most = (_skeleton.Legs[leg].Sole.Z - place.Z + (float)(motion.Speed * HoofFeelsAhead)) / (HoofTipsOver * _legs.Length(leg));
                now = now with { Roll = MathF.Min(now.Roll, PasternLeans + MathF.Max(0, most)), Toes = MathF.Min(now.Toes, MathF.Max(by.Tips, most - (HoofIsFlat / HoofTipsOver))) };
                by.Tips *= (float)Math.Exp(-HoofComesDown * seconds);
            }

            at = Standing(leg, place, sole, now.Partly(share));
            var off = at - now.Ankle;
            by.OffSpeed = !by.Stood ? default : seconds > 0 ? (off - by.Off) / (float)seconds : by.OffSpeed;
            (by.At, by.Off, by.Stood, by.LiftedRoll, by.LiftedToes, by.LiftedKnee, by.LiftedAt) = (at, off, true, now.Roll, now.Toes, now.Knee, moment);
        }
        else
        {
            var moment = _gait.Duty + (foot.Swung * (1 - _gait.Duty));
            if (by.Stood)
            {
                (by.LiftedOff, by.LiftedSpeed, by.Stood) = (by.Off, by.OffSpeed, false);
                if (moment < by.LiftedAt || moment - by.LiftedAt > 2 * rate * seconds)
                {
                    // It lifts out of turn, as when somebody stops or turns on the spot, and the clip's leg isn't where it was while this one stood.
                    (by.LiftedOff, by.LiftedAt) = (by.At - ClipLeg(leg, _gait.Duty).Ankle, _gait.Duty);
                }
            }

            now = ClipLeg(leg, moment);
            var (landing, whole) = (ClipLeg(leg, 0).Down, rate > 0 ? 1 / (foot.Pace * rate) : 0);

            // Where the place it lands on will be, seen from the body once that has gone on.
            var left = (1 - foot.Swung) * whole;
            var (way, turn) = ((float)(motion.Speed * left), (float)Turns(motion.TurnRate, left));
            var there = ToSingle(body.In(foot.To));
            there -= new Vector3((turn * there.Z) + (float)Drifts(left), 0, way - (turn * there.X));

            // On a slope the body has gone down or up by then, too. Without that a leg asked for far too much downhill, and uphill for what it lacked only as it landed.
            var falls = (float)_fall.Value;
            there.Y += falls * way;
            var lands = Standing(leg, there, OnSole(foot.ToNormal, body.Ahead, body), landing) - up - landing.Ankle;
            by.Lacks = LegIk.Missing(landing.Hip - landing.Ankle - lands, ReachesTo * _legs.Length(leg));
            var (first, second, part) = Strides();
            var settles = (Vector3.Lerp(first.Settles(leg), second.Settles(leg), part) * (float)rate) - new Vector3(0, -falls * (float)motion.Speed, (float)motion.Speed);

            // From how far off and how fast it was as it lifted, which it soon forgets, to how it will be as it lands: neither place nor speed jumps.
            var t = (float)foot.Swung;
            var time = (float)whole;
            var (pull, gone) = (MathF.Max(Forgets, 7 / MathF.Max(time, 1e-3f)), t * time);
            var stood = MathF.Max(gone, by.LiftedAt < moment && rate > 0 ? (float)((moment - by.LiftedAt) / rate) : 0);
            var (goes, comes) = (settles * -(time - gone) * MathF.Exp(-pull * (time - gone)), lands * (float)Smooth(foot.Swung));
            var off = ((by.LiftedOff + ((by.LiftedSpeed + (by.LiftedOff * pull)) * stood)) * MathF.Exp(-pull * stood)) + goes + comes;
            at = now.Ankle + off;

            // Its toes go over from how they stood to the clip's, and to how they will stand.
            var lifted = ClipLeg(leg, by.LiftedAt);
            var fades = (float)(1 - Smooth(Math.Min(1, 2 * foot.Swung)));
            now = now with { Toes = float.Lerp(now.Toes, now.Stands, (float)Smooth(Math.Clamp((foot.Swung - 0.7) / 0.3, 0, 1))) };
            now = now with
            {
                Roll = now.Roll + ((by.LiftedRoll - lifted.Roll) * fades),
                Toes = now.Toes + ((by.LiftedToes - lifted.Toes) * fades),
                Knee = now.Knee + ((by.LiftedKnee - lifted.Knee) * fades),
            };
            by.Tips = MathF.Max(0, now.Toes);
        }

        // While it isn't all the clips' yet, a foot rolls less, but about the same points of its sole.
        now = now.Partly(share);
        by.Ankle = new BoneTransform(foot.IsDown ? at : Vector3.Lerp(Standing(leg, place, sole, now), at, share), sole * About(now.Roll));
        (by.Toes, by.Knee, by.Reach) = (sole * About(now.Toes), now.Knee, (now.Hip - now.Ankle).Length());
    }

    // How much further a foot whose heel is up rolls over its ball for the leg to be as straight as the clip's. Where it stands is a little off the clip's place, always; a leg that is nearly straight would turn that into a jerk
    // of thigh and knee, and at the ankle nobody sees it.
    private float FollowsLeg(int leg, Vector3 place, Quaternion sole, in LegMoment now)
    {
        const float Little = 0.01f;
        if (_shapes[leg].IsHoof)
        {
            return 0;
        }

        var aside = MathF.Abs(Standing(leg, place, sole, now).X - now.Ankle.X) / _legs.Length(leg);
        var up = (float)(Smooth(Math.Clamp(now.Roll / HeelIsUp, 0, 1)) * (1 - Smooth(Math.Clamp((aside / FarAside) - 1, 0, 1))));
        if (up == 0)
        {
            return 0;
        }

        var (hip, reach, more) = (ClipHip(leg) - new Vector3(0, (float)_lowering.Sunk, 0), (now.Hip - now.Ankle).Length(), 0f);
        for (var i = 0; i < 3; i++)
        {
            var own = (hip - Standing(leg, place, sole, now with { Roll = _shapes[leg].Rolls(now.Roll + more) })).Length();
            var slope = ((hip - Standing(leg, place, sole, now with { Roll = _shapes[leg].Rolls(now.Roll + more + Little) })).Length() - own) / Little;
            more = Math.Clamp(more + ((own - reach) / MathF.Max(0.02f, -slope)), -2 * MostRoll, 2 * MostRoll);
        }

        // Never past flat, into the ground.
        return MathF.Max(up * MostRoll * MathF.Tanh(more / MostRoll), -now.Roll);
    }

    // Lowers the body where its legs don't reach, softly, after its heels came up a little.
    private void SinkByClip(Span<BoneTransform> bones, double sink, float share, double speed, double rate, double seconds)
    {
        var need = 0f;
        var steep = Math.Abs(_fall.Value);
        var asksFrom = AsksFrom * Math.Max(0, 1 - (AsksSooner * steep));
        for (var i = 0; i < _feet.Length; i++)
        {
            ref var by = ref _clipFeet[i];
            var length = _legs.Length(i);
            if (_feet[i].IsDown)
            {
                // Once the body is over the foot its heel may come up, about the ball, which stays.
                var missing = LegIk.Missing(bones[_skeleton.Legs[i].Upper].Position - by.Ankle.Position, ReachesTo * length);
                var since = Wrap(_phase - _phases[i]);
                var up = MostHeel(i, since);
                by.Heel = Math.Clamp(missing - (float)_lowering.Sunk, 0, up);
                by.Short = missing - (float)_lowering.Sunk;
                by.IsBehind = by.Ankle.Position.Z < bones[_skeleton.Legs[i].Upper].Position.Z;
                need = MathF.Max(need, MathF.Min(missing - up, MostSunk * length));

                // At each foot's first step after standing also what it will be short of in a moment, by where the clip has the leg then and how the ground rises: uphill the hips have to be lower than somebody stands, and come too late if
                // they wait for it. Later on they are low enough from the strides before.
                var (then, first) = (since + (LooksAhead * rate), (float)(1 - Smooth(Math.Clamp(_walked / 1.5, 0, 1))));
                if (then < _gait.Duty && first > 0)
                {
                    var moment = ClipLeg(i, then).Down;
                    var climbs = new Vector3(0, (float)(_fall.Value * speed * LooksAhead), 0);
                    need = MathF.Max(need, first * MathF.Min(LegIk.Missing(moment.Hip - moment.Ankle - by.Off - climbs, ReachesTo * length) - MostHeel(i, then), MostAhead * length));
                }
            }
            else
            {
                by.Short = 0;

                // In the air it asks for no more than it needs to land. A leg swings out farther than that, and the body would come down for nothing.
                need = MathF.Max(need, MathF.Min(by.Lacks, MostSunk * length) * (float)Smooth(Math.Clamp((_feet[i].Swung - asksFrom) / (1 - asksFrom), 0, 1)));
            }

            var heel = by.Heel * share * (_feet[i].IsDown ? 1 : (float)(1 - Smooth(Math.Min(1, 2 * _feet[i].Swung))));
            if (heel > 0)
            {
                by.Ankle = _shapes[i].HeelUp(by.Ankle, heel);
            }
        }

        _lowering.Advance(need, 1 / Math.Max(0.7, rate), seconds, Hurry, 1 + (StaysDown * steep));
        var down = new Vector3(0, (float)(sink + ((_lowering.Sunk - sink) * share)), 0);
        for (var i = 0; i < bones.Length; i++)
        {
            bones[i] = bones[i] with { Position = bones[i].Position - down };
        }
    }

    // How far a heel may come up by that share of the stride since its foot landed: the body has to be over it first. One that landed a moment before its time has only just begun, however large that share is.
    private float MostHeel(int leg, double since) =>
        _shapes[leg].Toes < 0 || _clipFeet[leg].IsEarly || since > 1 - OutOfTurn ? 0 : Lowering.MostHeel * _legs.Length(leg) * (float)Smooth(Math.Clamp((since / _gait.Duty * 1.5) - 0.5, 0, 1));

    private void BendByClip(int leg, Span<BoneTransform> bones, float share)
    {
        ref readonly var by = ref _clipFeet[leg];
        var upper = _skeleton.Legs[leg].Upper;
        var hip = bones[upper].Position;
        var way = by.Ankle.Position - hip;
        var (reach, length) = (way.Length(), _legs.Length(leg));
        var asks = _feet[leg].IsDown ? 1 : (float)Math.Max(1 - Smooth(Math.Min(1, _feet[leg].Swung / 0.2)), Smooth(Math.Clamp((_feet[leg].Swung - 0.5) / 0.5, 0, 1)));

        // One in the air gets as straight as the clip's own: held back before, its thigh would swing on and back once more as it lands.
        var own = by.Reach / length;
        var (easy, most) = (float.Lerp(Math.Clamp(own, EasyFlying, EasyStanding), EasyStanding, asks) * length, float.Lerp(Math.Clamp(own + 0.005f, FlyingStretch, StandingStretch), StandingStretch, asks) * length);
        var foot = by.Ankle;
        if (reach > easy)
        {
            // Softly no straighter than that; what is missing the foot trails.
            foot = foot with { Position = hip + (way * ((easy + ((most - easy) * (1 - MathF.Exp(-(reach - easy) / (most - easy))))) / reach)) };
        }

        var knee = Vector3.Transform(by.Knee, bones[0].Rotation);
        var pole = Vector3.Transform(_skeleton.Legs[leg].Pole, bones[_skeleton.Bones[upper].Parent].Rotation);
        if (_skeleton.Legs[leg].Cannon >= 0)
        {
            // Of the many ways a leg of three bones reaches its foot it takes the clip's: knee and hock go on from how that has them.
            _legs.BendOn(leg, bones, foot, OnItsSide(Vector3.Lerp(pole, knee, share), pole, foot.Position - hip), asBent: true);
            return;
        }

        _legs.Bend(leg, bones, foot, Vector3.Lerp(pole, knee, share), (float)Folds(_feet[leg], _skeleton.Legs[leg].Fold));
    }

    // Where a leg's upper joint points, but always to the side it does at rest. The clip's way is for the clip's foot: where a hoof still stands that has long lifted there, as a gait changes, that way can lie along the leg,
    // and an elbow went from one side to the other within a Frame.
    private static Vector3 OnItsSide(Vector3 towards, Vector3 pole, Vector3 way)
    {
        const float Least = 0.25f;
        var along = Vector3.Normalize(way);
        var side = pole - (along * Vector3.Dot(pole, along));
        var length = side.Length();
        if (length < 1e-3f)
        {
            return towards;
        }

        side /= length;
        return towards + (side * MathF.Max(0, Least - Vector3.Dot(towards, side)));
    }

    // Where the ankle is over a foot that stands: on its heel, flat, or rolled over its ball and toes.
    private Vector3 Standing(int leg, Vector3 place, Quaternion sole, in LegMoment moment) => place + Vector3.Transform(_shapes[leg].Over(moment.Roll, moment.Toes) - new Vector3(0, moment.Gives, 0), sole);

    private static Quaternion About(float roll) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, roll);

    // The turn of a sole that lies on ground of this slope and points this way.
    private static Quaternion OnSole(double3 normal, double3 heading, in BodyFrame body)
    {
        var up = ToSingle(body.Along(normal));
        var left = Vector3.Normalize(Vector3.Cross(up, ToSingle(body.Along(heading))));
        return Quaternion.CreateFromRotationMatrix(Rows(left, up, Vector3.Cross(left, up)));
    }
}
