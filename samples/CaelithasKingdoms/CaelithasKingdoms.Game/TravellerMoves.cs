using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// What the traveller's whole body does: goes, leaps, falls, lands and slides (docs/design/sample-player.md). How high and how far they leap is the player's body's to say; this only poses them. One Frame allocates nothing.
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
    private const double StandsAfter = 0.25;
    private const double StandsBelow = 0.25;

    // How steep a rock is at most that they slide down with their feet on it, in radians; while they stand, what is steeper than RaisedGround has it is an edge.
    private const double SteepestRock = 1.25;

    // How much farther below them the ground may be than a slope has it before something else carries them, in metres; and how quickly the way down to that changes, a second.
    private const double OnGround = 0.05;
    private const double Settles = 12;

    private readonly GaitDriver _driver;
    private readonly BodyStates<Now> _states;
    private readonly BodyState<Now> _goes;
    private readonly BodyState<Now>? _reaches;
    private readonly BodyState<Now>? _lands;
    private readonly BodyState<Now> _slides;
    private readonly SlideStance _slide;

    private RaisedGround? _ground;

    // How fast they came down in the last Frame with nothing under them, in m/s.
    private double _fell;

    // For how long they have been landing, in seconds.
    private double _landing;

    // For how long their feet slide, above 0, or have stood since, below.
    private double _slid;

    // How they slide, or did last, in m/s in the body-fixed frame.
    private double3 _way;

    // How far below them what carries them is, and how steep a rock may be for their feet by default.
    private double _under;
    private double _mostTilt;
    private readonly double _hips;

    // Without one of the three clips they go on by their gait in the air, as if they stood on the ground below.
    public TravellerMoves(Skeleton skeleton, BoneNames names, GaitDriver driver, ClipFile? leap, ClipFile? fall, ClipFile? land)
    {
        _driver = driver;
        _hips = skeleton.Bones[skeleton.Legs[0].Upper].Position.Y;
        _states = new BodyStates<Now>(skeleton, names);
        _slide = new SlideStance(skeleton, names, SlidePlan.OnTwoLegs with { Arms = ArmsOut() });
        var goes = _goes = _states.Add("goes");
        var slides = _slides = _states.AddPosed("slides", standsOnGround: true);
        if (leap is null || fall is null || land is null)
        {
            Slides(goes);
            slides.To(goes, static (in Now now) => now.Stands, 0.35);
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
    }

    public Pose Pose => _driver.Pose;

    // Their feet on the ground, for the grass: none in the air.
    public ReadOnlySpan<FootContact> Feet => _states.TakesPose ? _driver.Feet : default;

    // Whether the clip of what they do bends their fingers; their gait leaves those as they are.
    public bool BendsFingers => !_states.TakesPose && !IsSliding;

    // Whether they brace themselves, as their feet slide.
    public bool IsSliding => _states.Now == _slides;

    // Which way they face then. up: of length 1. velocity: in m/s, in the body-fixed frame.
    public double3 Faces(double3 up, double3 heading, double3 velocity) => _slide.Faces(up, heading, velocity);

    // What they do now, for tests and the log.
    public string State => _states.Now.Name;

    // feet: where their body stands or flies, from the world's middle. rises: how fast they go up, in m/s. isInAir: whether nothing carries them. below: how far below their feet what carries them is, as on a slope.
    [HotPath]
    public void Frame(ISurface ground, in CreatureMotion motion, in FootPlace feet, double rises, bool isInAir, double seconds, double below = 0)
    {
        if (_ground is null || !ReferenceEquals(_ground.Surface, ground))
        {
            _ground = On(ground);
            _mostTilt = _ground.MostTilt;
        }

        var isSliding = motion.Slides != default;
        _way = isSliding ? motion.Slides : _way * (Math.Abs(motion.Speed) / Math.Max(_way.Length(), 0.01));
        if (!isInAir)
        {
            // Who comes down on a slope slides at once.
            var comesDown = _states.Now != _goes && _states.Now != _slides && _states.Now != _lands;
            _slid = isSliding ? Math.Max(_slid, comesDown ? SlidesAfter : 0) + seconds : Math.Min(_slid, 0) - seconds;

            // The ground itself is as far below them as it is, all the way to the foot of the slope; only a rock has to be guessed, and its stones change from step to step.
            var over = feet.Position.Length() - ground.Radius - ground.Sample(feet.Position * (1 / feet.Position.Length())).Height;
            var wanted = isSliding || IsSliding ? below : 0;
            _under = over < wanted + OnGround ? Math.Clamp(over, 0, wanted) : comesDown ? wanted : _under + ((wanted - _under) * (1 - Math.Exp(-Settles * seconds)));
        }

        _ground.MostTilt = isSliding || IsSliding ? SteepestRock : _mostTilt;
        var place = feet with { Position = feet.Position * (1 - (_under / feet.Position.Length())) };
        var under = _ground.Under(place, seconds);
        var height = place.Position.Length();
        var (up, stays) = (StandsUp + (StandsUpFrom * _fell * _fell), 0.0);
        if (_states.Now == _lands && !isInAir && _landing + seconds > Stops + (PushesUp * up))
        {
            stays = 0.6 * up;
            _states.Go(_goes, (1 - PushesUp) * up);
        }

        var state = _states.Advance(new Now(isInAir, height - ground.Radius - under.Sample(place.Position * (1 / height)).Height, rises, Math.Abs(motion.Speed), _slid, _way.Length()), seconds);
        if (state == _reaches)
        {
            _states.Time = 0;
        }
        else if (state == _lands)
        {
            // Already in this Frame, or the hips would stop for one.
            _landing = _states.HasChanged ? seconds : _landing + seconds;
            var (part, pushed) = (Math.Min(1, _landing / Stops), Math.Max(0, _landing - Stops) / up);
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

                _slide.Apply(_driver.Pose, under, _way, seconds);
            }
        }

        _states.Apply(_driver.Pose, under);
    }

    // Only once for each world.
    private static RaisedGround On(ISurface ground) => new(ground);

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

    private readonly record struct Now(bool IsInAir, double Height, double Rises, double Speed, double Slid, double Slide)
    {
        public bool Slides => !IsInAir && Slid > SlidesAfter && Slide > SlidesFrom;

        // On the ground again, or so slow that they do.
        public bool Stands => !IsInAir && (Slid < -StandsAfter || Slide < StandsBelow);
    }
}
