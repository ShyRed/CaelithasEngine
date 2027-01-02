using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// What the traveller's whole body does: goes, leaps, falls, lands, slides and swims (docs/design/sample-player.md). How high and how far they leap is the player's body's to say; this only poses them. One Frame allocates nothing.
internal sealed class TravellerMoves
{
    // From how fast up on somebody who leaves the ground has leapt, in m/s; else they walked off something.
    private const double Leaps = 1;

    // How far the ground is below them when they fall, in metres: less is a step down.
    private const double Falls = 0.3;

    // How long before they are on the ground they reach for it, in seconds, at the speed they have.
    private const double Reaches = 0.3;

    // From how fast on somebody who comes down goes straight on, in m/s. Feet that stood still for a landing would slide along with them.
    private const double GoesOn = 0.5;

    // The landing clip crouches to half its height in 0.1 s, and only that part of it is used: they go into it as fast as they come down and stop within Stops seconds, so the knees bend by some 70 degrees after a leap of theirs and by
    // 105 after a fall of 2 m. Gives: how many hip heights the clip's hips go down in a second.
    private const double Gives = 5;
    private const double Stops = 0.17;
    private const double Deepest = 0.09;

    // How long the way up takes, in seconds: at least, and for each m2/s2 they came down with. The clip has them back only in the pose that reaches for the ground, so they go its way for the first third alone, to push themselves up,
    // and then over into the gait, which stands. Their feet stay where they are until they are up.
    private const double StandsUp = 0.16;
    private const double StandsUpFrom = 0.017;
    private const double PushesUp = 0.33;

    // For how long their feet have to slide, and how fast, before they brace themselves, and for how long or how slow they stand again, in seconds and m/s: bumpy ground is too steep for a moment every few steps.
    private const double SlidesAfter = 0.1;
    private const double SlidesFrom = 0.6;

    // The same where they slide on over level ground: a stop on scree is over before that, and who walked onto ice only puts their feet together.
    private const double GlidesAfter = 0.25;
    private const double GlidesFrom = 1.5;
    private const double StandsAfter = 0.25;
    private const double StandsBelow = 0.25;
    private const double HeldAfter = 0.6;

    // How steep a rock is at most that they slide down with their feet on it, by how far it faces up: 72 degrees. What is steeper is a wall they touch, and while they stand, so is what is steeper than RaisedGround has it.
    public const double LeastUp = 0.31;

    // Slower than that they stand, in m/s; and for how long after a slide they may still come round, in seconds.
    private const double Still = 0.1;
    private const double ComesRoundWithin = 1.5;

    // How quickly they turn while they slide, as who braces themself doesn't spin round, and while they come round after that: half a second, in a few steps.
    private const double SlidingTurnPull = 6;
    private const double ComesRoundPull = 7.5;

    // And while they swim: a quarter turn takes about a second.
    private const double SwimmingTurnPull = 3.5;

    // Farther than that from one Frame to the next, in metres, somebody put them.
    private const double Elsewhere = 2;

    // How quickly the way down to what carries them changes, a second.
    private const double Settles = 12;

    private readonly GaitDriver _driver;
    private readonly BodyStates<Now> _states;
    private readonly BodyState<Now> _goes;
    private readonly BodyState<Now>? _reaches;
    private readonly BodyState<Now>? _lands;
    private readonly BodyState<Now> _slides;
    private readonly SlideStance _slide;
    private readonly BodyState<Now>? _swims;
    private readonly SwimStance? _swim;

    private RaisedGround? _ground;

    // How fast they came down in the last Frame with nothing under them, in m/s.
    private double _fell;

    // For how long they have been landing, in seconds.
    private double _landing;

    // For how long their feet slide, above 0, or have stood since, below.
    private double _slid;

    // Which way they slid, until they have come round to it.
    private double3 _slidTo;
    private bool _isStill;
    private double _turning;

    // Where they were in the last Frame.
    private double3 _place;

    // How they slide along the level, or did last, in m/s in the body-fixed frame.
    private double3 _way;

    // How far below them what carries them is, and how steep and how low a rock may be for their feet by default.
    private double _under;
    private double _mostTilt;
    private double _leastHeight;
    private readonly double _hips;

    // Without one of the three clips they go on by their gait in the air, as if they stood on the ground below.
    public TravellerMoves(Skeleton skeleton, BoneNames names, GaitDriver driver, ClipFile? leap, ClipFile? fall, ClipFile? land, ClipFile? ahead = null, ClipFile? still = null)
    {
        _driver = driver;
        _hips = skeleton.Bones[skeleton.Legs[0].Upper].Position.Y;
        _states = new BodyStates<Now>(skeleton, names);
        _slide = new SlideStance(skeleton, names, SlidePlan.OnTwoLegs with { Arms = ArmsOut() });
        var goes = _goes = _states.Add("goes");
        var slides = _slides = _states.AddPosed("slides", isCarried: true);
        if (ahead is not null && still is not null)
        {
            _swim = new SwimStance(skeleton, names, new SwimPlan { Strokes = Clip.From(ahead, "swims", skeleton, names), Treads = Clip.From(still, "treads water", skeleton, names) });
            _swims = _states.AddPosed("swims");
            Swims(goes);
            Swims(slides);
        }

        if (leap is null || fall is null || land is null)
        {
            Slides(goes);
            slides.To(goes, static (in Now now) => now.Stands, 0.35);
            GoesAshore();
            return;
        }

        // Reaching for the ground is how the landing begins: legs out, one ahead of the other.
        var down = Clip.From(land, "land", skeleton, names);
        var leaps = _states.Add("leaps", Clip.From(leap, "leap", skeleton, names));
        var falls = _states.Add("falls", Clip.From(fall, "fall", skeleton, names));
        _reaches = _states.Add("reaches", down);
        _lands = _states.Add("lands", down, standsOnGround: true);
        foreach (var stands in (ReadOnlySpan<BodyState<Now>>)[goes, _lands, slides])
        {
            stands.To(leaps, static (in Now now) => now.IsInAir && now.Rises > Leaps, 0.12).To(falls, static (in Now now) => now.IsInAir && now.Height > Falls, 0.3);
        }

        foreach (var other in (ReadOnlySpan<BodyState<Now>>)[_lands, leaps, falls, _reaches])
        {
            Swims(other);
        }

        _swims?.To(falls, static (in Now now) => now.IsInAir && now.Height > Falls, 0.3);
        GoesAshore();

        // Who comes down on a slope slides at once.
        foreach (var other in (ReadOnlySpan<BodyState<Now>>)[goes, _lands, leaps, falls, _reaches])
        {
            Slides(other);
        }

        slides.To(goes, static (in Now now) => now.Stands, 0.35);
        foreach (var flies in (ReadOnlySpan<BodyState<Now>>)[leaps, falls, _reaches])
        {
            flies.To(goes, static (in Now now) => !now.IsInAir && now.Speed > GoesOn, 0.2).To(_lands, static (in Now now) => !now.IsInAir, 0.12);
        }

        foreach (var flies in (ReadOnlySpan<BodyState<Now>>)[leaps, falls])
        {
            flies.To(_reaches, static (in Now now) => now.Height < -now.Rises * Reaches, 0.2);
        }

        leaps.To(falls, fade: 0.25);
        _lands.To(goes, static (in Now now) => now.Speed > GoesOn, 0.25);

        void Slides(BodyState<Now> from) => from.To(slides, static (in Now now) => now.Slides, 0.3);

        // Against a bank too steep to stand on they slide back at once, and don't stand up for a Frame.
        void GoesAshore() => _swims?.To(slides, static (in Now now) => !now.IsAfloat && now.IsSteep, 0.3).To(goes, static (in Now now) => !now.IsAfloat, 0.45);

        void Swims(BodyState<Now> from) => _ = _swims is { } swims ? from.To(swims, static (in Now now) => now.IsAfloat, 0.5) : null;
    }

    public Pose Pose => _driver.Pose;

    // Their feet on the ground, for the grass: none in the air.
    public ReadOnlySpan<FootContact> Feet => _states.TakesPose ? _driver.Feet : default;

    // Whether the clip of what they do bends their fingers; their gait leaves those as they are.
    public bool BendsFingers => !_states.TakesPose && !IsSliding;

    // Whether they brace themselves, as their feet slide.
    public bool IsSliding => _states.Now == _slides;

    // Whether they float, and swim or tread water.
    public bool IsSwimming => _swims is { } swims && _states.Now == swims;

    // Whether they stand again after that and turn to where they slid.
    public bool ComesRound => _slidTo != default && _isStill && !IsSliding;

    // Which way they want to face: where they go; to the side of it while they slide; and who stands still after that looks where they slid, or they would stand side-on for good. up: of length 1. along: how they go along the level, in m/s in
    // the body-fixed frame.
    [HotPath]
    public double3 Faces(double3 up, double3 heading, double3 along)
    {
        var speed = along.Length();
        var way = speed > Still ? along * (1 / speed) : default;
        _isStill = way == default;
        if (IsSliding)
        {
            _slidTo = way == default ? _slidTo : way;
            return _slide.Faces(up, heading, along);
        }

        // They creep on for a moment after they stand up, and are done once they look there.
        var isDone = _slidTo == default || _slid < -ComesRoundWithin || (_isStill && double3.Dot(heading, _slidTo) > 0.9999);
        _slidTo = isDone ? default : way != default ? way : _slidTo;
        return way != default ? way : _slidTo != default ? _slidTo : heading;
    }

    // Turns a heading, of length 1 and level, to where it is wanted, over a spring that doesn't swing past. pull: how quickly, for who is on a seat; null for how they move now. Returns by how much, in radians to the left.
    [HotPath]
    public double Turn(ref double3 heading, double3 up, double3 wanted, double? pull, double seconds)
    {
        // A long Frame counts as a short one, or it would swing past.
        var step = Math.Min(seconds, 0.05);
        var left = wanted == default ? 0 : Math.Atan2(double3.Dot(double3.Cross(heading, wanted), up), double3.Dot(heading, wanted));
        var by = pull ?? (IsSliding ? SlidingTurnPull : IsSwimming ? SwimmingTurnPull : ComesRound ? ComesRoundPull : PlayerFigure.TurnPull);
        _turning += ((by * by * left) - (2 * by * _turning)) * step;
        var turn = _turning * step;
        var (sin, cos) = Math.SinCos(turn);
        heading = (heading * cos) + (double3.Cross(up, heading) * sin);
        return turn;
    }

    // Where they slid is over: nobody looked for a while, or they are elsewhere.
    public void Forget() => (_slidTo, _slid) = (default, 0);

    // What they do now, for tests and the log.
    public string State => _states.Now.Name;

    // feet: where their body stands or flies, from the world's middle. rises: how fast they go up, in m/s. isInAir: whether nothing carries them. slides: how their feet slide, if they do. swims: how they move through the water, if they float.
    [HotPath]
    public void Frame(ISurface ground, in CreatureMotion motion, in FootPlace feet, double rises, bool isInAir, double seconds, in Slide slides = default, in Swim swims = default)
    {
        if (_ground is null || !ReferenceEquals(_ground.Surface, ground))
        {
            _ground = On(ground);
            (_mostTilt, _leastHeight) = (_ground.MostTilt, _ground.LeastHeight);
        }

        if ((feet.Position - _place).Length() > Elsewhere)
        {
            Forget();
        }

        _place = feet.Position;
        var up = feet.Position * (1 / feet.Position.Length());
        var isSliding = slides.Velocity != default && !isInAir;
        var level = slides.Velocity - (up * double3.Dot(slides.Velocity, up));
        _way = isSliding ? level : _way * (isInAir ? 1 : Math.Abs(motion.Speed) / Math.Max(_way.Length(), 0.01));

        // Who comes down on a slope slides at once.
        var comesDown = !isInAir && _states.Now != _goes && _states.Now != _slides && _states.Now != _lands;
        _slid = isInAir ? _slid : isSliding ? Math.Max(_slid, comesDown && slides.IsSteep ? SlidesAfter : 0) + seconds : Math.Min(_slid, 0) - seconds;
        Sink(ground, feet.Position, up, isSliding && (IsSliding || comesDown) ? slides.Below : 0, comesDown && isSliding, seconds);
        _ground.MostTilt = IsSliding ? Math.Acos(LeastUp) : _mostTilt;

        // Their body is that much higher over a steep Surface, which still carries them.
        _ground.LeastHeight = _leastHeight + (isSliding ? slides.Below : 0);
        var place = feet with { Position = feet.Position - (up * _under) };
        var under = _ground.Under(place, seconds);
        var height = place.Position.Length();
        var (takes, stays) = (StandsUp + (StandsUpFrom * _fell * _fell), 0.0);
        if (_states.Now == _lands && !isInAir && _landing + seconds > Stops + (PushesUp * takes))
        {
            stays = 0.6 * takes;
            _states.Go(_goes, (1 - PushesUp) * takes);
        }

        var state = _states.Advance(new Now(isInAir, height - ground.Radius - under.Sample(place.Position * (1 / height)).Height, rises, Math.Abs(motion.Speed), _slid, _way.Length(), slides.IsSteep, swims.IsAfloat), seconds);
        if (state == _reaches)
        {
            _states.Time = 0;
        }
        else if (state == _lands)
        {
            // Already in this Frame, or the hips would stop for one.
            _landing = _states.HasChanged ? seconds : _landing + seconds;
            var (part, pushed) = (Math.Min(1, _landing / Stops), Math.Max(0, _landing - Stops) / takes);
            _states.Time = Math.Min(Deepest, _fell / (Gives * _hips) * Stops / 2) * part * (2 - part) * (1 - (2 * pushed * pushed));
        }

        _fell = isInAir ? -rises : _fell;
        if (_states.TakesPose)
        {
            if (_states.HasChanged)
            {
                _driver.GoOnFrom(_driver.Pose, stays);
            }

            _driver.Advance(under, motion, seconds);
        }
        else
        {
            _driver.Pose.PutAt(place.Position, motion.Heading);
            if (state == _slides)
            {
                if (_states.HasChanged)
                {
                    _slide.Begin();
                }

                _slide.Apply(_driver.Pose, under, _way + (up * rises), seconds);
            }
            else if (state == _swims)
            {
                if (_states.HasChanged)
                {
                    _swim!.Begin();
                }

                _swim!.Apply(_driver.Pose, swims.Depth + _under, swims.Through, seconds, ground);
            }
        }

        _states.Apply(_driver.Pose, under);
    }

    // Only once for each world.
    private static RaisedGround On(ISurface ground) => new(ground);

    // Lowers them onto what carries them, softly but for who comes down onto it. The ground itself is never higher than it is: at the foot of a slope it comes up to them.
    private void Sink(ISurface ground, double3 feet, double3 up, double below, bool atOnce, double seconds)
    {
        if (below == 0 && _under == 0)
        {
            return;
        }

        var over = feet.Length() - ground.Radius - ground.Sample(up).Height;
        _under = Math.Clamp(atOnce ? below : _under + ((below - _under) * (1 - Math.Exp(-Settles * seconds))), 0, Math.Max(over, 0));
        _under = below == 0 && _under < 1e-4 ? 0 : _under;
    }

    // Back, head and arms of who slides: the arm ahead held out low before them, the other one high and out behind. It begins with their right side ahead and ends with their left.
    private static Clip ArmsOut()
    {
        var draft = new ClipDraft("slides", seconds: 2);
        Side(0, HumanoidBones.RightUpperArm, HumanoidBones.RightLowerArm, HumanoidBones.LeftUpperArm, HumanoidBones.LeftLowerArm, -1);
        draft.Turn(HumanoidBones.LeftUpperArm, 1, X(-0.35f) * Z(0.75f)).Turn(HumanoidBones.LeftLowerArm, 1, X(-0.5f))
            .Turn(HumanoidBones.RightUpperArm, 1, X(-0.35f) * Z(-0.75f)).Turn(HumanoidBones.RightLowerArm, 1, X(-0.5f))
            .Turn(HumanoidBones.Spine, 1, X(0.12f)).Turn(HumanoidBones.Chest, 1, X(0.1f)).Turn(HumanoidBones.Neck, 1, X(-0.05f)).Turn(HumanoidBones.Head, 1, X(-0.05f));
        Side(2, HumanoidBones.LeftUpperArm, HumanoidBones.LeftLowerArm, HumanoidBones.RightUpperArm, HumanoidBones.RightLowerArm, 1);
        return draft.Build();

        // left: 1 with their left side ahead, −1 with their right. The head looks where they slide to.
        void Side(double at, string armAhead, string forearmAhead, string armBehind, string forearmBehind, float left) => draft
            .Turn(armAhead, at, X(-0.55f) * Z(0.75f * left)).Turn(forearmAhead, at, X(-0.55f))
            .Turn(armBehind, at, X(0.25f) * Z(-1.45f * left)).Turn(forearmBehind, at, X(-0.5f))
            .Turn(HumanoidBones.Spine, at, Y(0.15f * left) * X(0.15f)).Turn(HumanoidBones.Chest, at, Y(0.15f * left) * X(0.1f))
            .Turn(HumanoidBones.Neck, at, Y(0.3f * left)).Turn(HumanoidBones.Head, at, Y(0.35f * left));

        static Quaternion X(float angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle);
        static Quaternion Y(float angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle);
        static Quaternion Z(float angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle);
    }

    private readonly record struct Now(bool IsInAir, double Height, double Rises, double Speed, double Slid, double Pace, bool IsSteep, bool IsAfloat)
    {
        public bool Slides => !IsInAir && (IsSteep ? Slid > SlidesAfter && Pace > SlidesFrom : Slid > GlidesAfter && Pace > GlidesFrom);

        // On the ground again, or so slow that they do. Where it is too steep who is slow only begins to slide, unless something holds them there.
        public bool Stands => !IsInAir && (Slid < -StandsAfter || (Pace < StandsBelow && (!IsSteep || Slid > HeldAfter)));
    }
}

// How somebody's feet slide. Velocity: of their body, in m/s in the body-fixed frame. Below: how far below their feet what carries them is, in metres. IsSteep: down what is too steep to stand on, and not on over level ground.
internal readonly record struct Slide(double3 Velocity, double Below, bool IsSteep)
{
    // Whether somebody slides on where they no longer want to, as on ice.
    public static bool IsGliding(Character body) => body.IsSlipping && double3.Dot(body.Input.Move, body.Velocity) <= 0;

    // None for who walks. Their body is round below and touches a slope beside them: so far below their feet the slope is. Of a wall they only touch, nothing is.
    [HotPath]
    public static Slide Of(Character body)
    {
        var isSteep = body.Footing == Footing.Steep;
        var level = double3.Dot(body.GroundNormal, body.Up);
        return isSteep || IsGliding(body) ? new Slide(body.Velocity, level > TravellerMoves.LeastUp ? body.Settings.Radius * ((1 / level) - 1) : 0, isSteep) : default;
    }
}

// How somebody floats, if they do. Through: how they move through the water, in m/s in the body-fixed frame. Depth: from their feet up to its surface, in metres.
internal readonly record struct Swim(double3 Through, double Depth, bool IsAfloat)
{
    // feet: where they are drawn. The physics last asked for the depth up to a step before that. velocity: of their body.
    [HotPath]
    public static Swim Of(ISurface ground, double3 feet, double3 velocity, bool isAfloat)
    {
        if (!isAfloat)
        {
            return new Swim(velocity, 0, false);
        }

        var liquid = ground.SampleLiquid(feet * (1 / feet.Length()));
        return new Swim(velocity - liquid.Flow, liquid.DepthAt(feet.Length() - ground.Radius), true);
    }
}
