using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation;

/// <summary>Puts a body on a <see cref="Seat"/>: sits it down from where it stands, keeps it there however the seat moves, and gets it up again.</summary>
/// <remarks>
/// <para>
/// It goes over the pose of a body that stands where it gets on or off (<see cref="Stand"/>), as a <see cref="GaitDriver"/> or a game leaves it, breath included (<see cref="RestMovements.Stand"/>); before an arm's
/// <see cref="Reach"/> and <see cref="SwingingChains"/>. While nobody sits the pose stays as it is to the bit, and costs nothing.
/// </para>
/// <para>
/// The way there and back is worked out, not played: the hips go to the seat, whatever its height, over feet that stay, and the trunk leans ahead to keep the weight over them. On the seat the hips are where it is in
/// that very Frame. The pelvis goes along as it tips, by a share and with a delay (<see cref="Seat.Pitch"/>, <see cref="Seat.Roll"/>), the back takes that up, and the head stays upright. A seat may move at any time, also
/// while somebody gets on.
/// </para>
/// <para>For any body with legs. What it lacks of a person's back and arms (<see cref="HumanoidBones"/>) is left out. Owned by one thread; <see cref="Apply(Pose, double3, doubleQuat, double, ISurface)"/> allocates nothing.</para>
/// </remarks>
/// <example>
/// <code>
/// var seated = new Seated(human.Skeleton, human.Names, bench);
/// var (place, heading) = seated.Stand(0, benchAt, benchAxes, ground);   // the game walks them there and turns them
/// seated.SitDown();
///
/// // Each Frame, after the gait, which stands at that place:
/// seated.Apply(driver.Pose, benchAt, benchAxes, seconds, ground);
///
/// // And later. Without room they stay seated.
/// if (seated.GetUp((at, way) => scene.HasRoom(new UniversePosition(frame, at))))
/// {
///     (place, heading) = seated.Stand(seated.Exit, benchAt, benchAxes, ground);   // where the gait stands from now on
/// }
/// </code>
/// </example>
public sealed partial class Seated
{
    // Whose lengths the numbers here are, by the height of the hips, in metres.
    private const float UsualHips = 0.92f;

    // How far the hips' joints are over what one sits on, and how far a palm is over the thigh's bone, in metres.
    private const float UsualUnder = 0.092f;
    private const float ThighThickness = 0.085f;

    // Where on the thigh a hand lies, as a share of the way from hip to knee.
    private const float OnThigh = 0.72f;

    // How far apart hip and ankle are with the knee at a right angle, as a share of the leg stretched: how far before the seat the feet stand.
    private const float AtEase = 0.707f;

    // How straight a leg may be to stand on the ground before a seat, else it hangs.
    private const float MostStretch = 0.94f;

    // How much further the trunk leans for a seat of no height than for one as high as the knees, in radians.
    private const float LowLean = 0.2f;

    // How near trunk and thigh come at most, in radians: a belly is between them, and on a low seat the knees stand high. And how far the trunk leans as a whole for how far the chest does.
    private const float LeastFold = 0.74f;
    private const float WholeTrunk = 0.8f;

    // How much of the lean is in the pelvis, and how much of it the head goes along with: one looks where one goes.
    private const float LeanAtPelvis = 0.6f;
    private const float LeanAtHead = 0.3f;

    // The same for arms that hang free: they swing a little ahead, against the trunk.
    private const float LeanAtArms = -0.25f;

    // How much of what the pelvis tips goes on into the chest.
    private const float TipsChest = 0.3f;

    // How far the pelvis rolls at most as the back gives, and how far the chest leans against it, in radians; and how far the head stays behind or ahead of a seat that is pushed, in metres.
    private const float MostGive = 0.2f;
    private const float MostLean = 0.3f;
    private const float MostSway = 0.06f;

    // How often a second the head would swing ahead and back by itself.
    private const float SwaysRate = 0.45f;

    // How quickly it goes over into the other way when somebody changes their mind, a second, and after how many seconds nothing is left of the old one.
    private const double Yields = 6;
    private const double Yielded = 1.5;

    // How far a foot that steps comes up, in metres.
    private const float StepHeight = 0.07f;

    private readonly Skeleton _skeleton;
    private readonly LegIk _legs;
    private readonly float _size;
    private readonly float _knee;
    private readonly Vector3 _hipsToMiddle;

    // How far along the back each bone is, from 0 at the pelvis to 1 at the chest and 2 at the head; −1 for what goes along with the bone it hangs on.
    private readonly float[] _along;
    private readonly bool[] _onLeg;
    private readonly bool[] _isArm;
    private readonly int[] _tracks;
    private readonly Reach?[] _arms = new Reach?[2];

    // The pose as it was given, and where its feet are, in the seat's own axes, once they are on it.
    private readonly BoneTransform[] _from;
    private readonly BoneTransform[] _held;
    private readonly Quaternion[] _deltas;
    private readonly BoneTransform[] _soles;

    // The poses it showed last, for when the seat is gone at once.
    private readonly BodyStates<int> _shown;

    private Doing _doing;
    private bool _begins;
    private bool _stays;
    private int _then = -1;
    private double _time;

    // What is left of the way it was on before it changed its mind: how far off, how fast that changed, and since when.
    private Moment _off;
    private Moment _offSpeed;
    private double _since = Yielded;
    private double _releases;
    private double _clipTime;
    private double3 _place;
    private doubleQuat _axes = doubleQuat.Identity;
    private ISurface? _ground;
    private Tip _pitch;
    private Tip _roll;
    private Spring _give;
    private float _gives;
    private Spring _sways;
    private double _went;
    private double3 _was;
    private float _leans;

    // How far ahead the head comes for each radian that the pelvis rolls, and that the chest leans, in metres.
    private readonly float _byPelvis;
    private readonly float _byChest;
    private readonly Vector3[] _pulls = new Vector3[2];

    private readonly float[] _feet = new float[2];
    private readonly float[] _hands = new float[2];
    private float _lean;

    /// <summary>A body that stands.</summary>
    /// <param name="skeleton">Its bones.</param>
    /// <param name="names">What they are called.</param>
    /// <param name="seat">What it is to sit on.</param>
    /// <exception cref="ArgumentException">There isn't one name for each bone; the body has no legs; the seat has no exit, faces up or down, has other than one place for each foot, more than two for hands, or a number that is out of range.</exception>
    public Seated(Skeleton skeleton, BoneNames names, Seat seat)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(seat);
        Check(skeleton, names, seat);
        (_skeleton, Seat, _legs) = (skeleton, seat, new LegIk(skeleton));
        var bones = skeleton.Bones;
        var middle = default(Vector3);
        foreach (var leg in skeleton.Legs)
        {
            middle += bones[leg.Upper].Position / skeleton.Legs.Length;
            _knee += bones[leg.Lower].Position.Y / skeleton.Legs.Length;
        }

        _hipsToMiddle = middle - bones[0].Position;
        _size = middle.Y / UsualHips;
        Under = UsualUnder * _size;
        (_from, _deltas) = (new BoneTransform[bones.Length], new Quaternion[bones.Length]);
        _shown = new BodyStates<int>(skeleton, names);
        _shown.Add("sits");
        (_held, _soles) = (new BoneTransform[skeleton.Legs.Length], new BoneTransform[skeleton.Legs.Length]);
        (_along, _onLeg, _isArm, _tracks) = (new float[bones.Length], new bool[bones.Length], new bool[bones.Length], new int[bones.Length]);
        foreach (var arm in (ReadOnlySpan<int>)[names.IndexOf(HumanoidBones.LeftUpperArm), names.IndexOf(HumanoidBones.RightUpperArm)])
        {
            if (arm >= 0)
            {
                _isArm[arm] = true;
            }
        }

        Array.Fill(_along, -1);
        _along[0] = 0;
        foreach (var leg in skeleton.Legs)
        {
            _onLeg[leg.Upper] = true;
        }

        for (var i = 0; i < bones.Length; i++)
        {
            _onLeg[i] |= i > 0 && _onLeg[bones[i].Parent];
            _tracks[i] = seat.Pose is { } clip && names.All[i].Length > 0 && i > 0 && !_onLeg[i] ? clip.Bones.IndexOf(names.All[i]) : -1;
        }

        // The back's bones that there are share what is between pelvis and chest, and those above it what is between chest and head.
        Share([HumanoidBones.Spine, HumanoidBones.Chest, HumanoidBones.UpperChest], 0);
        Share([HumanoidBones.Neck, HumanoidBones.Head], 1);
        // Down the back from the head: how much each bone's turn carries it ahead, for what turns with the pelvis and what with the chest.
        for (int above = skeleton.Head, bone; above > 0; above = bone)
        {
            bone = bones[above].Parent;
            var (arm, along) = (bones[above].Position.Y - (bone == 0 ? middle.Y : bones[bone].Position.Y), Math.Max(_along[bone], 0));
            var (low, neck) = (Math.Clamp(along, 0, 1), 1 - Math.Clamp(along - 1, 0, 1));
            _byPelvis += arm * (1 - low) * neck;
            _byChest += arm * low * neck;
        }

        for (var side = 0; side < 2 && (seat.Hands.Length > side || (seat.Hands.IsEmpty && seat.Pose is null)); side++)
        {
            _arms[side] = Arm(skeleton, names, isLeft: side == 0);
        }

        void Share(ReadOnlySpan<string> chain, int from)
        {
            Span<int> found = stackalloc int[chain.Length];
            var count = 0;
            foreach (var name in chain)
            {
                if (names.IndexOf(name) is > 0 and var bone)
                {
                    found[count++] = bone;
                }
            }

            for (var i = 0; i < count; i++)
            {
                _along[found[i]] = from + ((i + 1f) / count);
            }
        }
    }

    private enum Doing
    {
        Stands,
        SitsDown,
        Sits,
        GetsUp,
        LetsGo,
    }

    /// <summary>What it sits on.</summary>
    public Seat Seat { get; }

    /// <summary>The exit it came by or goes to, from <see cref="Seat.Exits"/>.</summary>
    public int Exit { get; private set; }

    /// <summary>Whether it changes the pose: it sits down, sits, gets up or lets go.</summary>
    public bool IsActive => _doing != Doing.Stands;

    /// <summary>Whether it sits, and neither sits down nor gets up.</summary>
    public bool IsSitting => _doing == Doing.Sits;

    /// <summary>How far the hips are on their way from where they stand to the seat, from 0 to 1.</summary>
    public float Share { get; private set; }

    /// <summary>How far a foot is on its way to its place on the seat, from 0, where it stands, to 1.</summary>
    /// <param name="leg">Which one, as the skeleton lists them.</param>
    public float FootOn(int leg) => _feet[leg & 1];

    /// <summary>How far a hand is on its way to its place on the seat, from 0 to 1: on a thigh, at a rein.</summary>
    /// <param name="side">0 for the left one, 1 for the right.</param>
    public float HandOn(int side) => _hands[side];

    /// <summary>What of a foot stands on its place of <see cref="Seat.Feet"/>: from the foot's joint, in the body's axes at rest.</summary>
    /// <param name="leg">Which one.</param>
    public Vector3 HoldOf(int leg) => _skeleton.Legs[leg].Sole - _skeleton.Bones[_skeleton.Legs[leg].Foot].Position + new Vector3(0, 0, Seat.Ball * _size);

    /// <summary>How far the hips' joints are over the seat's top, in metres: by the body's size, for one in ordinary clothes.</summary>
    /// <exception cref="ArgumentOutOfRangeException">It is negative or not finite.</exception>
    public float Under
    {
        get;
        set => field = value >= 0 && float.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "Hips are 0 metres over a seat or more.");
    }

    /// <summary>Where the body stands to get on or off: there the pose is to be that <see cref="Apply(Pose, double3, doubleQuat, double, ISurface)"/> is given.</summary>
    /// <param name="exit">Which exit.</param>
    /// <param name="place">Where the thing's origin is, from the body's centre in the body-fixed frame, in metres.</param>
    /// <param name="axes">The turn from the thing's axes to that frame's.</param>
    /// <param name="ground">The ground to stand on, exact; null for the height that the exit itself has, on a deck, say.</param>
    /// <returns>The place between its feet, and which way it faces.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The seat has no such exit.</exception>
    public (double3 Place, double3 Heading) Stand(int exit, double3 place, doubleQuat axes, ISurface? ground = null)
    {
        if (exit < 0 || exit >= Seat.Exits.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(exit), exit, $"The seat has {Seat.Exits.Length} exits, counted from 0.");
        }

        var (at, facing) = Seat.Exits[exit];
        var sits = place + Turned(axes, Wide(Seat.At));
        var up = Unit(sits);
        var heading = Level(Turned(axes, Wide(facing ?? Seat.Facing)), up);
        if (at is { } given)
        {
            var stands = place + Turned(axes, Wide(given));
            return (ground is null ? stands : On(ground, stands), heading);
        }

        // As far ahead as the feet are at ease under a seat of this height.
        var length = _legs.Length(0);
        var ankle = _skeleton.Bones[_skeleton.Legs[0].Foot].Position.Y;
        var high = ground is null ? _knee : (float)(double3.Dot(sits, up) - double3.Dot(On(ground, sits), up));
        var ahead = Ahead(high + Under - ankle, length) + _hipsToMiddle.Z + _skeleton.Bones[0].Position.Z - _skeleton.Bones[_skeleton.Legs[0].Foot].Position.Z;
        var before = sits + (Level(Turned(axes, Wide(Seat.Facing)), up) * ahead);
        return (ground is null ? before - (up * high) : On(ground, before), heading);
    }

    /// <summary>Whether the body can get on by an exit from where it stands there. Only a way over a back has a limit (<see cref="SeatExit.Over"/>): the foot has to get up to its place, which is no higher than about the hips. Who can't needs something to stand on, and an exit there.</summary>
    /// <param name="exit">Which exit.</param>
    /// <param name="place">Where the thing's origin is, as in <see cref="Stand"/>.</param>
    /// <param name="axes">The turn from the thing's axes to that frame's.</param>
    /// <param name="ground">The ground to stand on; null for the height that the exit itself has.</param>
    /// <exception cref="ArgumentOutOfRangeException">The seat has no such exit.</exception>
    public bool Reaches(int exit, double3 place, doubleQuat axes, ISurface? ground = null)
    {
        var (stands, _) = Stand(exit, place, axes, ground);
        if (Seat.Exits[exit].Over is null)
        {
            return true;
        }

        var leg = NearLeg(Seat.Exits[exit]);
        var foot = place + Turned(axes, Wide(Seat.Feet[leg]));
        return double3.Dot(foot - stands, Unit(stands)) + _skeleton.Bones[_skeleton.Legs[leg].Foot].Position.Y < StepsUp * _skeleton.Bones[_skeleton.Legs[leg].Upper].Position.Y;
    }

    /// <summary>Sits down from an exit, where the body stands. It begins with the next <see cref="Apply(Pose, double3, doubleQuat, double, ISurface)"/>. Who is getting up by that exit turns back on the way.</summary>
    /// <param name="exit">From which exit.</param>
    /// <returns>False if it can't from there: it is on the seat or on its way to it, gets up elsewhere, or lets go of it.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The seat has no such exit.</exception>
    public bool SitDown(int exit = 0)
    {
        if (exit < 0 || exit >= Seat.Exits.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(exit), exit, $"The seat has {Seat.Exits.Length} exits, counted from 0.");
        }

        if (_doing == Doing.GetsUp && exit == Exit)
        {
            TurnBack(Doing.SitsDown);
            return true;
        }

        if (IsActive)
        {
            return false;
        }

        (_doing, Exit, _time, _clipTime, _begins, _then, _since) = (Doing.SitsDown, exit, 0, 0, true, -1, Yielded);
        (_way, _waySpeed) = (0, 0);
        _shown.Reset();
        return true;
    }

    /// <summary>Is on the seat at once, as after a load, or once a movement of the game's own has brought the body there.</summary>
    /// <param name="exit">Which exit it counts as having come by.</param>
    /// <exception cref="ArgumentOutOfRangeException">The seat has no such exit.</exception>
    public void Put(int exit = 0)
    {
        _doing = Doing.Stands;
        SitDown(exit);
        (_time, _way) = (Seat.Moves.Down, Seat.Moves.Over.Seconds);
    }

    /// <summary>
    /// Gets up, by the exit it came by if there is room, else by the first that has some. Who is still sitting down turns back on the way; if that is to be by another exit they sit down first.
    /// </summary>
    /// <param name="hasRoom">Whether there is room at a place, asked now for one exit after the other; null for always.</param>
    /// <returns>True if it does, or does already: <see cref="Exit"/> says where to. False if no exit has room, and it stays seated; or if it stands.</returns>
    public bool GetUp(ExitRoom? hasRoom = null)
    {
        if (_doing is not (Doing.SitsDown or Doing.Sits))
        {
            return _doing == Doing.GetsUp;
        }

        for (var i = -1; i < Seat.Exits.Length; i++)
        {
            var exit = i < 0 ? Exit : i;
            if (i == Exit)
            {
                continue;
            }

            var (place, heading) = Stand(exit, _place, _axes, _ground);
            if (hasRoom is null || hasRoom(place, heading))
            {
                if (_doing == Doing.Sits)
                {
                    Rise(exit);
                }
                else if (exit == Exit)
                {
                    TurnBack(Doing.GetsUp);
                }
                else
                {
                    _then = exit;
                }

                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Lets go of the seat at once, wherever it is on it: the seat is gone, or something threw the body off. It goes over into the poses it is given from now on, of somebody who stands or falls, from how it was and how fast it moved.
    /// </summary>
    /// <param name="fade">How long that takes at most, in seconds.</param>
    /// <exception cref="ArgumentOutOfRangeException">The fade is negative or not finite.</exception>
    public void Release(double fade = 0.6)
    {
        if (!(fade >= 0 && double.IsFinite(fade)))
        {
            throw new ArgumentOutOfRangeException(nameof(fade), fade, "To let go takes 0 seconds or more.");
        }

        if (_doing is Doing.Stands or Doing.LetsGo)
        {
            return;
        }

        (_doing, _time, _releases, _then, Share) = (Doing.LetsGo, 0, fade, -1, 0);
        _shown.Begin(fade, keepsWay: true);
    }

    /// <summary>Moves it on, and puts the body on a seat that is on a bone of another one.</summary>
    /// <param name="pose">The pose, as the body stands. It is changed.</param>
    /// <param name="on">The other body's pose in this Frame, once all is done to it.</param>
    /// <param name="bone">The bone, by its number: <c>names.IndexOf(seat.Bone)</c> of the other body.</param>
    /// <param name="seconds">The time since the last call.</param>
    /// <param name="ground">The ground, exact, for feet that go somewhere else than they stand; null for a level floor at the pose's origin.</param>
    /// <exception cref="ArgumentException">The pose is another skeleton's.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or not a number, or the other body has no such bone.</exception>
    [HotPath]
    public void Apply(Pose pose, Pose on, int bone, double seconds, ISurface? ground = null)
    {
        ArgumentNullException.ThrowIfNull(on);
        if (bone < 0 || bone >= on.Bones.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(bone), bone, "The body one sits on has no such bone.");
        }

        var (place, axes) = on.Place(bone, default, Quaternion.Identity);
        var (rest, carries) = (on.Skeleton.Bones, on.Bones[bone]);
        for (var side = 0; side < Seat.Hands.Length; side++)
        {
            _pulls[side] = default;
            if (Seat.Hands[side].Pull is { } pull)
            {
                if (pull.Bone < 0 || pull.Bone >= rest.Length)
                {
                    throw new ArgumentOutOfRangeException(nameof(on), pull.Bone, "A hand goes along with a bone that the body one sits on doesn't have.");
                }

                var pulls = on.Bones[pull.Bone];
                var now = Vector3.Transform(pulls.Position + Vector3.Transform(pull.At, pulls.Rotation) - carries.Position, Quaternion.Conjugate(carries.Rotation));
                var way = (now - (rest[pull.Bone].Position + pull.At - rest[bone].Position)) * pull.Share;

                // Ahead and up, not across: the head turned aside, a hand that followed it would draw its rein through the neck.
                way -= Side(Seat.Facing) * Vector3.Dot(way, Side(Seat.Facing));

                // Softly up to the most, or a hand would stop dead there.
                var far = way.Length();
                _pulls[side] = far < 1e-6f || pull.Most <= 0 ? default : way * (pull.Most * MathF.Tanh(far / pull.Most) / far);
            }
        }

        Apply(pose, place, axes, seconds, ground);
    }

    /// <summary>Moves it on, and puts the body on a seat that is on a thing.</summary>
    /// <param name="pose">The pose, as the body stands. It is changed.</param>
    /// <param name="place">Where the thing's origin is in this Frame, from the body's centre in the body-fixed frame, in metres.</param>
    /// <param name="axes">The turn from the thing's axes to that frame's.</param>
    /// <param name="seconds">The time since the last call.</param>
    /// <param name="ground">The ground, exact, for feet that go somewhere else than they stand; null for a level floor at the pose's origin.</param>
    /// <exception cref="ArgumentException">The pose is another skeleton's.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or not a number.</exception>
    [HotPath]
    public void Apply(Pose pose, double3 place, doubleQuat axes, double seconds, ISurface? ground = null)
    {
        ArgumentNullException.ThrowIfNull(pose);
        if (!ReferenceEquals(pose.Skeleton, _skeleton))
        {
            throw new ArgumentException("This pose is of another skeleton than the one that sits.", nameof(pose));
        }

        if (!(seconds >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "Time goes on by 0 seconds or more.");
        }

        (_place, _axes, _ground) = (place, axes, ground);
        if (!IsActive)
        {
            return;
        }

        Advance(seconds);
        if (!IsActive || _doing == Doing.LetsGo)
        {
            Array.Clear(_feet);
            Array.Clear(_hands);
        }

        if (!IsActive)
        {
            return;
        }

        if (_doing == Doing.LetsGo)
        {
            Show(pose, seconds);
            return;
        }

        // The seat in the pose's axes: Z ahead, Y up from it. How far that is turned from the way the body stands, and how it tips.
        var back = new doubleQuat(-pose.Axes.X, -pose.Axes.Y, -pose.Axes.Z, pose.Axes.W);
        var turn = Narrow(Universe.Rotation.Compose(back, axes));
        var frame = new Frame(turn, Narrow(Turned(back, place - pose.Origin)));
        var seat = Quaternion.Normalize(turn * Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(Seat.Facing.X, Seat.Facing.Z)));
        var ahead = Vector3.Transform(Vector3.UnitZ, seat);
        var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(ahead.X, ahead.Z));
        var tips = Turns(Quaternion.Conjugate(yaw) * seat);
        _pitch.Advance(tips.X, Seat.Pitch, seconds, _begins);
        _roll.Advance(tips.Z, Seat.Roll, seconds, _begins);

        // On the way over a back only what its own way leaves to the seat counts here.
        var over = _doing == Doing.Sits ? null : WayOver;
        var moment = over is null ? Total(_doing, _time, _since).Within() : new Moment(ShareOver(), 0, 0, 0, 0);
        Share = moment.Hips;
        var bones = pose.Writable;
        bones.CopyTo(_from);
        if (Seat.Pose is not null)
        {
            Hold(moment.Hips);
        }

        // The hips, and the back over them.
        var hips = _from[0].Position + Vector3.Transform(_hipsToMiddle, _from[0].Rotation);
        var sits = frame.At + Vector3.Transform(Seat.At + new Vector3(0, Under, 0), turn);
        if (Seat.Give is { } give)
        {
            // The trunk lags behind by so much; the little that saddle and clothes give, the hips do.
            _give.Advance((place + Turned(axes, Wide(Seat.At))).Length(), give.Rate, give.Damping, seconds, _begins);
            sits.Y += give.Lift * MathF.Tanh(_give.Behind * 0.4f / MathF.Max(give.Lift, 1e-4f)) * moment.Hips;
        }

        (_gives, _leans) = (0, 0);
        if (Seat.Give is { } gives)
        {
            // The pelvis rolls as the trunk lags, and as the seat tips. By how far that carries the head off, and by how far the seat is pushed from under it, the chest leans the other way.
            var at = place + Turned(axes, Wide(Seat.At));
            _went = _begins ? 0 : _went + double3.Dot(at - _was, Turned(pose.Axes, Wide(Vector3.Transform(Vector3.UnitZ, yaw))));
            _was = at;
            _sways.Advance(_went, SwaysRate, 0.7f, seconds, _begins);
            _gives = ((MathF.Tanh(_give.Behind * gives.Roll / MostGive) * MostGive) + _pitch.Value) * moment.Hips;
            var stays = MathF.Tanh(_sways.Behind * gives.Steady / (MostSway * _size)) * MostSway * _size * moment.Hips;
            _leans = _byChest > 0.05f * _size ? Math.Clamp((stays - (_byPelvis * _gives)) / _byChest, -MostLean, MostLean) : 0;
        }

        if (_begins)
        {
            Begin(pose, ground, yaw, sits, frame);
        }

        if (over is not null)
        {
            Climb(pose, bones, over, yaw, hips, sits, frame);
            _begins = false;
            Show(pose, seconds);
            return;
        }

        (_feet[0], _feet[1], _hands[0], _hands[1]) = (moment.First, moment.Second, moment.Hands, moment.Hands);
        Lean(bones, moment, yaw, Vector3.Lerp(hips, sits, moment.Hips));
        Bend(bones, moment, yaw, frame);
        for (var side = 0; side < 2; side++)
        {
            if (_arms[side] is { } arm && moment.Hands > 0)
            {
                var (palm, faces) = HandOf(bones, side, yaw, frame);
                arm.Hold(palm, faces, moment.Hands);
                arm.Apply(pose, 0);
            }
        }

        for (var i = 0; i < _held.Length && _stays; i++)
        {
            _held[i] = frame.In(_from[_skeleton.Legs[i].Foot]);
        }

        _begins = false;
        Show(pose, seconds);
    }

    // Notes the pose, and puts over it what is left of the way from the seat.
    private void Show(Pose pose, double seconds)
    {
        _shown.Advance(0, seconds);
        _shown.Apply(pose);
    }

    private void Advance(double seconds)
    {
        _time += seconds;
        _clipTime += seconds;
        _since += seconds;
        if (WayOver is not null && _doing is (Doing.SitsDown or Doing.GetsUp))
        {
            AdvanceOver(seconds);
            return;
        }

        if (_doing == Doing.LetsGo && _time > _releases)
        {
            _doing = Doing.Stands;
        }
        else if (_doing == Doing.SitsDown && _time >= Seat.Moves.Down && _since >= Yielded)
        {
            _doing = Doing.Sits;
            if (_then >= 0)
            {
                Rise(_then);
            }
        }
        else if (_doing == Doing.GetsUp && _time >= Seat.Moves.Up && _since >= Yielded)
        {
            (_doing, Share) = (Doing.Stands, 0);
        }
    }

    private void Rise(int exit)
    {
        // Feet that stood before the seat all along stand there still. To another exit they step.
        _stays &= exit == Exit;
        (_doing, Exit, _time, _then) = (Doing.GetsUp, exit, 0, -1);
        (_way, _waySpeed) = (Seat.Moves.Over.Seconds, 0);
    }

    // Goes the other way from here: from where in that one the hips are now, and what else is off, and how fast it moved, dies out.
    private void TurnBack(Doing to)
    {
        if (WayOver is not null)
        {
            (_doing, _then) = (to, -1);
            return;
        }

        const double Tick = 1e-3;
        var (was, before) = (Total(_doing, _time, _since), Total(_doing, _time - Tick, _since - Tick));
        var (from, until) = (0.0, (double)(to == Doing.GetsUp ? Seat.Moves.Up : Seat.Moves.Down));
        for (var i = 0; i < 24; i++)
        {
            var middle = (from + until) / 2;
            (from, until) = At(to, middle).Hips > was.Hips == (to == Doing.GetsUp) ? (middle, until) : (from, middle);
        }

        (_doing, _time, _since, _then) = (to, from, 0, -1);
        _off = was - At(to, from);
        _offSpeed = (was - before - (At(to, from) - At(to, from - Tick))) * (float)(1 / Tick);
    }

    private Moment Total(Doing doing, double time, double since)
    {
        var moment = At(doing, time);
        return since >= Yielded ? moment : moment + ((_off + ((_offSpeed + (_off * (float)Yields)) * (float)since)) * (float)Math.Exp(-Yields * since));
    }

    // How far each part of the body is at this moment. Down: the hips go back and down as the trunk leans, which comes up again once they are on the seat. Up: the trunk leans first, then the hips leave the seat.
    private Moment At(Doing doing, double time)
    {
        if (doing == Doing.Sits)
        {
            return new Moment(1, 0, 1, 1, 1);
        }

        if (doing == Doing.SitsDown)
        {
            var t = (float)(time / Math.Max(Seat.Moves.Down, 1e-6));
            return new Moment(Over(t, 0.06f, 0.78f), Seat.Moves.LeanDown * Over(t, 0, 0.44f) * (1 - Over(t, 0.52f, 1)), Over(t, 0.3f, 0.82f), Over(t, 0.5f, 0.84f), Over(t, 0.64f, 0.98f));
        }

        var up = (float)(time / Math.Max(Seat.Moves.Up, 1e-6));
        return new Moment(1 - Over(up, 0.24f, 0.95f), Seat.Moves.LeanUp * Over(up, 0, 0.42f) * (1 - Over(up, 0.42f, 1)), 1 - Over(up, 0.3f, 0.8f), 1 - Over(up, 0.1f, 0.5f), 1 - Over(up, 0.36f, 0.8f));
    }

    // Where the feet go, decided once, as it begins: where they stand, if one can sit so.
    private void Begin(Pose pose, ISurface? ground, Quaternion yaw, Vector3 sits, in Frame frame)
    {
        _stays = Seat.Feet.IsEmpty;
        for (var i = 0; i < _held.Length && _stays; i++)
        {
            var (leg, foot) = (_skeleton.Legs[i], _from[_skeleton.Legs[i].Foot]);
            var length = _legs.Length(i);
            var way = Vector3.Transform(foot.Position - sits, Quaternion.Conjugate(yaw));
            var turned = Turns(Quaternion.Conjugate(yaw) * foot.Rotation).Y;
            _stays = way.Z > 0.15f * length && way.Length() < MostStretch * length && MathF.Abs(way.X - Hip(leg).X) < 0.2f * length && MathF.Abs(turned) < 0.6f;
        }

        for (var i = 0; i < _held.Length; i++)
        {
            _held[i] = frame.In(_stays ? _from[_skeleton.Legs[i].Foot] : Seat.Feet.IsEmpty ? Before(i, pose, ground, yaw, sits) : OnPlace(i, frame, yaw));
        }

        var first = _skeleton.Legs[0];
        var hip = sits + Vector3.Transform(Hip(first), yaw);
        var thigh = (_skeleton.Bones[first.Lower].Position - _skeleton.Bones[first.Upper].Position).Length();
        var (knee, _) = TwoBoneIk.Solve(hip, frame.Out(_held[0]).Position, Vector3.Transform(new Vector3(0, 1, 1), yaw), thigh, _legs.Length(0) - thigh);
        var most = ((MathF.PI / 2) - LeastFold - MathF.Asin(Math.Clamp((knee.Y - hip.Y) / thigh, -1, 1))) / WholeTrunk;
        _lean = MathF.Min(LowLean * Math.Clamp(1 - ((sits.Y - Under) / _knee), 0, 1), most - Seat.Moves.LeanUp);
    }

    // From the middle of the hips to one of them, at rest.
    private Vector3 Hip(in Leg leg) => _skeleton.Bones[leg.Upper].Position - _skeleton.Bones[0].Position - _hipsToMiddle;

    // A foot whose sole is at a place of the seat's own.
    private BoneTransform OnPlace(int i, in Frame frame, Quaternion yaw)
    {
        var leg = _skeleton.Legs[i];
        return new BoneTransform(frame.At + Vector3.Transform(Seat.Feet[i], frame.Turn) + Vector3.Transform(-HoldOf(i), yaw), yaw);
    }

    // A foot on the ground before the seat, or that hangs where the leg doesn't reach it.
    private BoneTransform Before(int i, Pose pose, ISurface? ground, Quaternion yaw, Vector3 sits)
    {
        var leg = _skeleton.Legs[i];
        var (length, ankle) = (_legs.Length(i), _skeleton.Bones[leg.Foot].Position - leg.Sole);
        var hip = sits + Vector3.Transform(Hip(leg), yaw);
        var (under, tilt) = Ground(pose, ground, hip + Vector3.Transform(new Vector3(0, 0, AtEase * length), yaw));
        var high = hip.Y - under - ankle.Y;
        if (high < MostStretch * length)
        {
            var sole = hip + Vector3.Transform(new Vector3(0, 0, Ahead(high, length)), yaw);
            var turn = Quaternion.Normalize(tilt * yaw);
            return new BoneTransform(new Vector3(sole.X, under, sole.Z) + Vector3.Transform(ankle with { Z = 0, X = 0 }, turn), turn);
        }

        // The thigh lies on the seat, the shin hangs, the toes a little lower than the heel.
        var thigh = (_skeleton.Bones[leg.Lower].Position - _skeleton.Bones[leg.Upper].Position).Length();
        return new BoneTransform(hip + Vector3.Transform(new Vector3(0, thigh - length, thigh) * 0.985f, yaw), Quaternion.Normalize(yaw * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.35f)));
    }

    // How far ahead of the hip an ankle so far below it is at ease: with the knee at a right angle, or less bent on a high seat.
    private static float Ahead(float high, float length) => MathF.Sqrt(MathF.Max((AtEase * AtEase * length * length) - (high * high), 0.05f * length * length));

    // The pose's back, arms and head go over into those of the seat's clip.
    private void Hold(float share)
    {
        var (clip, rest) = (Seat.Pose!, _skeleton.Bones);
        var at = clip.IsLoop ? _clipTime : Math.Min(_clipTime, clip.Seconds);
        for (var i = 0; i < _from.Length; i++)
        {
            _deltas[i] = _from[i].Rotation;
        }

        for (var i = 1; i < _from.Length; i++)
        {
            if (_onLeg[i])
            {
                continue;
            }

            var on = rest[i].Parent;
            var local = Quaternion.Conjugate(_deltas[on]) * _deltas[i];
            local = _tracks[i] < 0 ? local : Quaternion.Slerp(local, clip.TurnAt(_tracks[i], at), share);
            _from[i] = new BoneTransform(_from[on].Position + Vector3.Transform(rest[i].Position - rest[on].Position, _from[on].Rotation), Quaternion.Normalize(_from[on].Rotation * local));
        }
    }

    // Turns pelvis, back and head, each about the pose's own axes, and carries along what hangs on them. Legs are only brought to where their hips are.
    private void Lean(Span<BoneTransform> bones, in Moment moment, Quaternion yaw, Vector3 middle)
    {
        var rest = _skeleton.Bones;
        var lean = MathF.Max(moment.Lean * (1 + (_lean / MathF.Max(Seat.Moves.LeanUp, 0.1f))), 0);
        var (tipsAhead, tipsAside) = (_pitch.Value * moment.Hips, _roll.Value * moment.Hips);
        var facing = Quaternion.Slerp(Quaternion.Identity, yaw, moment.Hips);
        for (var i = 0; i < bones.Length; i++)
        {
            var along = _along[i];
            if (_isArm[i])
            {
                _deltas[i] = Quaternion.Normalize(_deltas[rest[i].Parent] * Quaternion.CreateFromAxisAngle(Vector3.UnitX, (LeanAtArms - 1) * lean));
            }
            else if (along < 0)
            {
                _deltas[i] = _deltas[rest[i].Parent];
            }
            else
            {
                // From the pelvis to the chest, and from there to the head.
                var (low, high) = (Math.Clamp(along, 0, 1), Math.Clamp(along - 1, 0, 1));
                var tips = Mix(1, TipsChest, 0);
                var pitch = Mix(LeanAtPelvis, 1, LeanAtHead) * lean;
                pitch += (Mix(-Seat.Pelvis, Seat.Chest, 0) * moment.Hips) + (Seat.Give is null ? tipsAhead * tips : 0) + Mix(_gives, _leans, 0);
                _deltas[i] = Quaternion.Normalize(facing * About(new Vector3(pitch, 0, tipsAside * tips)));

                float Mix(float pelvis, float chest, float head) => ((pelvis + ((chest - pelvis) * low)) * (1 - high)) + (head * high);
            }

            var turn = Quaternion.Normalize(_deltas[i] * _from[i].Rotation);
            var place = i == 0 ? middle - Vector3.Transform(_hipsToMiddle, turn) : bones[rest[i].Parent].Position + Vector3.Transform(_from[i].Position - _from[rest[i].Parent].Position, _deltas[rest[i].Parent]);
            bones[i] = new BoneTransform(place, turn);
        }
    }

    // Bends the legs from the hips to where the feet are, and carries along what hangs on them.
    private void Bend(Span<BoneTransform> bones, in Moment moment, Quaternion yaw, in Frame frame)
    {
        for (var i = 0; i < _soles.Length; i++)
        {
            var leg = _skeleton.Legs[i];
            var foot = _from[leg.Foot];
            var share = _stays ? 0 : moment.Feet(i);
            if (share > 0)
            {
                var held = frame.Out(_held[i]);
                var lift = share < 1 ? StepHeight * _size * MathF.Sin(MathF.PI * share) : 0;

                // Up first, then over, or the sole would brush the ground as it sets off and lands.
                var over = share * share * (3 - (2 * share));
                foot = new BoneTransform(Vector3.Lerp(foot.Position, held.Position, over) + new Vector3(0, lift, 0), Quaternion.Slerp(foot.Rotation, held.Rotation, over));
            }

            // The knee goes on from where it points as one stands, and over a seat it points ahead and up.
            var (hip, knee, ankle) = (_from[leg.Upper].Position, _from[leg.Lower].Position, _from[leg.Foot].Position);
            var line = Vector3.Normalize(ankle - hip);
            var out_ = knee - hip - (line * Vector3.Dot(knee - hip, line));
            var pole = Vector3.Normalize(leg.Pole);
            var stands = out_.LengthSquared() > 1e-4f * _size * _size ? Vector3.Normalize(out_) : pole;
            var bent = Vector3.Normalize(Vector3.Transform(pole, yaw) + new Vector3(0, 1.2f, 0) + (Vector3.Transform(new Vector3(Hip(leg).X, 0, 0), yaw) * (1.2f / _size)));
            _legs.BendOn(i, bones, foot, Vector3.Lerp(stands, bent, moment.Hips));
        }

        CarryLegs(bones);
    }

    // Takes along what hangs on the legs once they are bent.
    private void CarryLegs(Span<BoneTransform> bones)
    {
        var rest = _skeleton.Bones;
        for (var i = 1; i < bones.Length; i++)
        {
            if (!_onLeg[i])
            {
                continue;
            }

            var on = rest[i].Parent;
            if (!IsLeg(i))
            {
                bones[i] = new BoneTransform(bones[on].Position + Vector3.Transform(_from[i].Position - _from[on].Position, _deltas[on]), Quaternion.Normalize(_deltas[on] * _from[i].Rotation));
            }

            _deltas[i] = IsLeg(i) ? Quaternion.Normalize(bones[i].Rotation * Quaternion.Conjugate(_from[i].Rotation)) : _deltas[on];
        }
    }

    // Where the seat has a hand in this Frame, and which way its palm faces.
    private (Vector3 At, Vector3? Facing) HandOf(ReadOnlySpan<BoneTransform> bones, int side, Quaternion yaw, in Frame frame) => Seat.Hands.Length > side
        ? (frame.At + Vector3.Transform(Seat.Hands[side].At + _pulls[side], frame.Turn), Seat.Hands[side].Facing is { } way ? Vector3.Transform(way, frame.Turn) : null)
        : ThighOf(bones, side, yaw);

    // To the left of somebody who faces this way.
    private static Vector3 Side(Vector3 facing) => Vector3.Normalize(Vector3.Cross(Vector3.UnitY, facing));

    private bool IsLeg(int bone)
    {
        foreach (ref readonly var leg in _skeleton.Legs.AsSpan())
        {
            if (bone == leg.Upper || bone == leg.Lower || bone == leg.Foot || bone == leg.Cannon)
            {
                return true;
            }
        }

        return false;
    }

    // The top of a thigh, and the way a palm faces that lies on it.
    private (Vector3 At, Vector3? Facing) ThighOf(ReadOnlySpan<BoneTransform> bones, int side, Quaternion yaw)
    {
        var leg = _skeleton.Legs[Math.Min(side, _skeleton.Legs.Length - 1)];
        var (hip, knee) = (bones[leg.Upper].Position, bones[leg.Lower].Position);
        var along = Vector3.Normalize(knee - hip);
        var left = Vector3.Transform(Vector3.UnitX, yaw);
        var up = Vector3.Normalize(Vector3.Cross(along, left));
        return (Vector3.Lerp(hip, knee, OnThigh) + (up * (ThighThickness * _size)), -up);
    }

    private static Reach? Arm(Skeleton skeleton, BoneNames names, bool isLeft)
    {
        var (upper, hand) = isLeft ? (HumanoidBones.LeftUpperArm, HumanoidBones.LeftHand) : (HumanoidBones.RightUpperArm, HumanoidBones.RightHand);
        if (names.IndexOf(upper) < 0 || names.IndexOf(hand) is not (>= 0 and var wrist))
        {
            return null;
        }

        // The palm's middle is near the knuckles, and it faces the body as the arm hangs.
        var inwards = isLeft ? -Vector3.UnitX : Vector3.UnitX;
        var knuckle = names.IndexOf(isLeft ? HumanoidBones.LeftMiddleProximal : HumanoidBones.RightMiddleProximal);
        var along = knuckle >= 0 ? skeleton.Bones[knuckle].Position - skeleton.Bones[wrist].Position : new Vector3(0, -0.05f * skeleton.Bones[0].Position.Y, 0);
        var front = Vector3.Normalize(inwards - (along * (Vector3.Dot(inwards, along) / along.LengthSquared())));
        return new Reach(skeleton, names, new ReachPlan(upper, hand, (along * 0.8f) + (front * (along.Length() * 0.2f))) { Front = front, Bend = new Vector3(isLeft ? 0.3f : -0.3f, -0.6f, -0.7f) });
    }

    // How high the ground is over the pose's origin at a point, and how it tilts, in the pose's axes.
    private static (float Height, Quaternion Tilt) Ground(Pose pose, ISurface? ground, Vector3 at)
    {
        if (ground is null)
        {
            return (0, Quaternion.Identity);
        }

        var back = new doubleQuat(-pose.Axes.X, -pose.Axes.Y, -pose.Axes.Z, pose.Axes.W);
        var direction = Unit(pose.Origin + Turned(pose.Axes, Wide(at)));
        var sample = ground.Sample(direction);
        var normal = Narrow(Turned(back, sample.Normal));
        return (Narrow(Turned(back, (direction * (ground.Radius + sample.Height)) - pose.Origin)).Y, Quaternion.Normalize(new Quaternion(normal.Z, 0, -normal.X, 1 + normal.Y)));
    }

    private static double3 On(ISurface ground, double3 place)
    {
        var direction = Unit(place);
        return direction * (ground.Radius + ground.Sample(direction).Height);
    }

    private static void Check(Skeleton skeleton, BoneNames names, Seat seat)
    {
        if (names.All.Length != skeleton.Bones.Length)
        {
            throw new ArgumentException($"The skeleton has {skeleton.Bones.Length} bones, and there are {names.All.Length} names.", nameof(names));
        }

        if (skeleton.Legs.IsEmpty)
        {
            throw new ArgumentException("A body without legs has no hips to sit on: hang it on the seat's place itself.", nameof(skeleton));
        }

        var (moves, feet) = (seat.Moves, seat.Feet.IsDefault ? 0 : seat.Feet.Length);
        if (seat.Exits.IsDefaultOrEmpty)
        {
            throw new ArgumentException("A seat needs an exit to get on and off, such as SeatExit.Ahead.", nameof(seat));
        }

        if (seat.Hands.IsDefault || seat.Feet.IsDefault)
        {
            throw new ArgumentException("A seat without places for hands or feet has empty lists of them, not none.", nameof(seat));
        }

        if (feet != 0 && feet != skeleton.Legs.Length)
        {
            throw new ArgumentException($"The seat has {feet} places for feet, and the body {skeleton.Legs.Length} legs: name one for each, or none.", nameof(seat));
        }

        if (seat.Hands.Length > 2 || (seat.Facing with { Y = 0 }).LengthSquared() < 0.5f * seat.Facing.LengthSquared() || seat.Facing.LengthSquared() < 1e-6f)
        {
            throw new ArgumentException("A seat has places for two hands at most, and faces along its own level, not up or down.", nameof(seat));
        }

        foreach (var exit in seat.Exits)
        {
            if (exit.Over is { } over && (exit.At is null || feet != 2 || over.Holds.IsDefault || !float.IsFinite(over.Clear) || !(over.Wide >= 0 && float.IsFinite(over.Wide)) || !(moves.Over is { Step: > 0, Spring: > 0, Swing: > 0, Fall: > 0, Find: > 0, Bend: > 0.1f and < 2.4f } && float.IsFinite(moves.Over.Seconds) && moves.Back > 0)))
            {
                throw new ArgumentException("A way over a back is for two legs: it starts at a place beside the seat, needs places for both feet and a time of its own for each part, its knee bends by 0.1 to 2.4, and its height and width are numbers.", nameof(seat));
            }
        }

        if (seat.Give is { } give && !(give.Rate > 0 && give.Damping >= 0 && give.Roll >= 0 && give.Lift >= 0 && float.IsFinite(give.Rate + give.Damping + give.Roll + give.Lift)))
        {
            throw new ArgumentException("A back gives at a rate above 0, and its damping, roll and lift are 0 or more.", nameof(seat));
        }

        foreach (var hand in seat.Hands)
        {
            if (hand.Pull is { } pull && !(pull.Share is >= 0 and <= 1 && pull.Most >= 0))
            {
                throw new ArgumentException("A hand goes along with a pull by a share from 0 to 1, and 0 metres or more.", nameof(seat));
            }
        }

        foreach (var number in (ReadOnlySpan<float>)[moves.Down, moves.Up, moves.Back, moves.LeanDown, moves.LeanUp, seat.Pitch.Seconds, seat.Roll.Seconds, seat.Pitch.Share, seat.Roll.Share])
        {
            if (!(number >= 0 && float.IsFinite(number)) || seat.Pitch.Share > 1 || seat.Roll.Share > 1)
            {
                throw new ArgumentException("A seat's times, leans and shares are 0 or more, and a share is at most 1.", nameof(seat));
            }
        }
    }

    // How much of a way is gone at a moment between its beginning and its end: without a jerk at either.
    private static float Over(float t, float from, float to)
    {
        var x = Math.Clamp((t - from) / (to - from), 0, 1);
        return x * x * x * (10 + (x * ((6 * x) - 15)));
    }

    // A turn as an axis times its angle, and back.
    private static Vector3 Turns(Quaternion turn)
    {
        turn = turn.W < 0 ? -turn : turn;
        var axis = new Vector3(turn.X, turn.Y, turn.Z);
        var sin = axis.Length();
        return sin < 1e-7f ? axis * 2 : axis * (2 * MathF.Atan2(sin, turn.W) / sin);
    }

    private static Quaternion About(Vector3 turns)
    {
        var angle = turns.Length();
        return angle < 1e-7f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(turns / angle, angle);
    }

    private static double3 Wide(Vector3 v) => new(v.X, v.Y, v.Z);

    private static Vector3 Narrow(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    private static Quaternion Narrow(doubleQuat q) => Quaternion.Normalize(new Quaternion((float)q.X, (float)q.Y, (float)q.Z, (float)q.W));

    private static double3 Unit(double3 v) => v * (1 / v.Length());

    private static double3 Level(double3 v, double3 up) => Unit(v - (up * double3.Dot(v, up)));

    private static double3 Turned(doubleQuat q, double3 v)
    {
        var axis = new double3(q.X, q.Y, q.Z);
        var twice = double3.Cross(axis, v) * 2;
        return v + (twice * q.W) + double3.Cross(axis, twice);
    }

    // How far hips, hands and each foot are on their way to the seat, from 0 to 1, and how far the trunk leans, in radians.
    private readonly record struct Moment(float Hips, float Lean, float Hands, float First, float Second)
    {
        public float Feet(int leg) => (leg & 1) == 0 ? First : Second;

        public Moment Within() => new(Math.Clamp(Hips, 0, 1), MathF.Max(Lean, 0), Math.Clamp(Hands, 0, 1), Math.Clamp(First, 0, 1), Math.Clamp(Second, 0, 1));

        public static Moment operator +(Moment a, Moment b) => new(a.Hips + b.Hips, a.Lean + b.Lean, a.Hands + b.Hands, a.First + b.First, a.Second + b.Second);

        public static Moment operator -(Moment a, Moment b) => a + (b * -1);

        public static Moment operator *(Moment a, float by) => new(a.Hips * by, a.Lean * by, a.Hands * by, a.First * by, a.Second * by);
    }

    // The seat's own axes in the pose's.
    private readonly record struct Frame(Quaternion Turn, Vector3 At)
    {
        public BoneTransform In(in BoneTransform bone) => new(Vector3.Transform(bone.Position - At, Quaternion.Conjugate(Turn)), Quaternion.Normalize(Quaternion.Conjugate(Turn) * bone.Rotation));

        public BoneTransform Out(in BoneTransform bone) => new(At + Vector3.Transform(bone.Position, Turn), Quaternion.Normalize(Turn * bone.Rotation));
    }

    // How far a trunk is behind its seat going up or down, below 0 as it is pushed up: a weight on a spring, worked out exactly for a seat that goes evenly within a Frame, so that it is the same at any rate of Frames.
    private struct Spring
    {
        private double _seat;
        private double _speed;
        private bool _isNew;

        public float Behind;

        public void Advance(double seat, double rate, double damping, double seconds, bool begins)
        {
            if (begins)
            {
                (_speed, Behind, _seat, _isNew) = (0, 0, seat, true);
                return;
            }

            // So far in one Frame is no movement: the seat was put elsewhere.
            if (seconds <= 0 || Math.Abs(seat - _seat) > 2)
            {
                _seat = seat;
                return;
            }

            // On a seat that goes already they go as fast.
            var goes = (seat - _seat) / seconds;
            (_speed, _isNew) = (_isNew ? goes : _speed, false);
            var (pull, loss) = (Math.Tau * rate, Math.Min(damping, 0.999));
            var (dies, swings) = (pull * loss, pull * Math.Sqrt(1 - (loss * loss)));
            var (off, speed) = ((double)Behind, _speed - goes);
            var (sin, cos) = Math.SinCos(swings * seconds);
            var (left, side) = (Math.Exp(-dies * seconds), (speed + (dies * off)) / swings);
            Behind = (float)(left * ((off * cos) + (side * sin)));
            _speed = goes + (left * ((((side * swings) - (dies * off)) * cos) - (((off * swings) + (dies * side)) * sin)));
            _seat = seat;
        }
    }

    // One way a seat tips, as the pelvis goes along with it: a share of it, behind it over a spring that never swings past.
    private struct Tip
    {
        private float _speed;

        public float Value;

        public void Advance(float tips, SeatFollow follow, double seconds, bool begins)
        {
            var goal = tips * follow.Share;
            if (begins || follow.Seconds <= 0)
            {
                (Value, _speed) = (goal, 0);
                return;
            }

            // A spring lags behind what moves evenly by twice its own time.
            var pull = 2 / follow.Seconds;
            var (away, t, left) = (Value - goal, (float)seconds, (float)Math.Exp(-pull * seconds));
            var sum = _speed + (away * pull);
            (Value, _speed) = (goal + ((away + (sum * t)) * left), (_speed - (sum * pull * t)) * left);
        }
    }
}
