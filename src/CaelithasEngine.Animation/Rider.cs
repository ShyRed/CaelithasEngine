using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation;

/// <summary>Somebody on a saddle, all of a Frame in its order: where they stand to get on, the <see cref="Animation.Seated"/> itself, fists round the reins, and reins and stirrups in their hands and under their feet.</summary>
/// <remarks>
/// It knows no horse: what is ridden is whatever wears the <see cref="TackBundle"/>, and how that goes is somebody else's to say. Nor does it know who may ride what, or for how long: that is the game's. Who sits on something without tack
/// needs a <see cref="Animation.Seated"/> alone. Owned by one thread; <see cref="Apply"/> allocates nothing.
/// </remarks>
/// <example>
/// <code>
/// var rider = new Rider(human.Skeleton, human.Names, tack);
/// rider.Seated.SitDown();
///
/// // Each Frame, after the mount's whole pose and the rider's own gait:
/// rider.Apply(walker.Pose, horse.Pose, lines, seconds, ground);
/// lines.Apply(tackPose, gravity, wind, seconds);
/// </code>
/// </example>
public sealed class Rider
{
    // How long fists take to close and to open, and how soon a rein or an iron is where a hand or a foot is, in seconds.
    private const double Closes = 0.25;
    private const double Takes = 0.15;

    // From how far off their exit they may begin, in metres.
    private const double Near = 0.5;

    // How far to a side a mouth goes before its rein begins to slip, and by when all that was taken up is out again, as shares of the rein's length.
    private const float StartsToSlip = 0.018f;
    private const float Slipped = 0.09f;

    // How much of a rein's end a hand and its sleeve hide, in metres.
    private const float BehindFist = 0.08f;

    private readonly Skeleton _skeleton;
    private readonly PoseLayers _layers;
    private readonly Clip[] _fists = new Clip[2];
    private readonly PoseLayer?[] _fingers = new PoseLayer?[2];
    private readonly int[] _wrists = new int[2];
    private readonly Vector3[] _reins = new Vector3[2];
    private readonly Line[] _lines;
    private readonly int _bone;

    // How far from their exit they began to get on, and how far turned from the way they face there, to the left in radians: it is left behind as the foot goes up.
    private double3 _off;
    private double _aside;
    private bool _wasActive;
    private double3? _ends;

    /// <summary>A rider who stands.</summary>
    /// <param name="skeleton">The rider's bones.</param>
    /// <param name="names">What they are called.</param>
    /// <param name="tack">What the mount wears.</param>
    /// <param name="seat">Which of its seats is theirs.</param>
    /// <param name="sits">The seat as a game has changed it, from <see cref="Seat.Of(TackBundle, int)"/>; null for that one as it is.</param>
    /// <exception cref="ArgumentException">The body can't sit on it, as of <see cref="Animation.Seated"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The tack has no such seat.</exception>
    public Rider(Skeleton skeleton, BoneNames names, TackBundle tack, int seat = 0, Seat? sits = null)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(tack);
        sits ??= Seat.Of(tack, seat);
        (_skeleton, Seated, _layers) = (skeleton, new Seated(skeleton, names, sits), new PoseLayers(skeleton, names));
        _bone = tack.Names.IndexOf(sits.Bone ?? throw new ArgumentException("A rider's seat is on a bone of what they ride.", nameof(sits)));
        _lines = [.. tack.Lines.Select((line, at) => LineOf(line, at)).Where(static line => line.IsOwn)];
        for (var side = 0; side < 2; side++)
        {
            var (left, prefix) = (side == 0, side == 0 ? "left" : "right");
            _wrists[side] = names.IndexOf(prefix + "Hand");
            if (_wrists[side] < 0 || names.IndexOf(prefix + "IndexProximal") is not (>= 0 and var index) || names.IndexOf(prefix + "MiddleProximal") is not (>= 0 and var middle))
            {
                continue;
            }

            // A rein comes in between ring and little finger, in the fold of the closed fingers. Where one bone bends all but the index finger, as people's here does, that is about as far beside it again as the two are apart.
            var wrist = At(_wrists[side]);
            var last = names.IndexOf(prefix + "LittleProximal") is >= 0 and var little ? Vector3.Lerp(At(little), At(middle), 0.25f) : At(middle) + ((At(middle) - At(index)) * 1.5f);
            var along = Vector3.Normalize(At(middle) - wrist);
            var across = At(index) - At(middle);
            var palm = Vector3.Normalize(Vector3.Cross(along, across)) * (left ? 1 : -1);
            _reins[side] = last - wrist + (along * 0.012f) + (palm * 0.022f);
            _fists[side] = HandPose.Rein.AddTo(new ClipDraft("rein", seconds: 1), 0, skeleton, names, left).Build();
            _fingers[side] = _layers.Add(prefix + "ThumbMetacarpal", prefix + "IndexProximal", prefix + "MiddleProximal", prefix + "RingProximal", prefix + "LittleProximal");
        }

        Vector3 At(int bone) => skeleton.Bones[bone].Position;

        Line LineOf(TackHanging line, int at)
        {
            var first = tack.Skeleton.Bones[tack.Names.IndexOf(line.Bones[0])];
            var (length, before) = (line.Tip.Length(), first.Position);
            foreach (var name in line.Bones)
            {
                var joint = tack.Skeleton.Bones[tack.Names.IndexOf(name)].Position;
                (length, before) = (length + Vector3.Distance(joint, before), joint);
            }

            return new Line(at, line.Side >= 0 ? 0 : 1, line.IsStirrup, line.Seat == seat, first.Parent, first.Position - tack.Skeleton.Bones[first.Parent].Position, length);
        }
    }

    /// <summary>Their way onto the seat, on it and off it.</summary>
    public Seated Seated { get; }

    /// <summary>The hand that holds all reins, 0 for the left one and 1 for the right, while the other one is busy; null, the default, for one in each.</summary>
    public int? OneHand { get; set; }

    /// <summary>How much of a rein they take up behind the fist as the mount goes straight, as a share of its length. As its head turns aside they let the outer one slip, which has to go round the neck, and take up more of the inner one, which would sag onto it. 0 for reins held at their very end.</summary>
    /// <exception cref="ArgumentOutOfRangeException">It is negative or not finite.</exception>
    public float TakesUp
    {
        get;
        set => field = value >= 0 && float.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "A rein is taken up by a share of 0 or more.");
    } = 0.05f;

    /// <summary>Where they come to stand as they get off, if not right at the exit, such as where <c>PhysicsScene.RoomNear</c> found room: they get down as always, and over there as the foot leaves the stirrup.</summary>
    /// <param name="place">Between their feet, from the body's centre in the body-fixed frame, in metres.</param>
    public void EndAt(double3 place) => _ends = place;

    /// <summary>Moves it on: puts the body where it gets on or off, then onto the seat, closes its fists, and says to the tack's lines who holds them. Before the lines' own <see cref="SwingingChains.Apply"/>.</summary>
    /// <param name="pose">The rider's pose, as they stand. It is changed. While they don't sit, get on or off it stays as it is.</param>
    /// <param name="mount">The pose of what they ride in this Frame, once all is done to it.</param>
    /// <param name="lines">What swings of its tack, as of <see cref="ChainPlan.Of(TackBundle)"/>; null where nothing does.</param>
    /// <param name="seconds">The time since the last call.</param>
    /// <param name="ground">The ground they get on from, exact; null for the height that the exit has.</param>
    /// <exception cref="ArgumentException">A pose is another skeleton's.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or not a number.</exception>
    [HotPath]
    public void Apply(Pose pose, Pose mount, SwingingChains? lines, double seconds, ISurface? ground = null)
    {
        ArgumentNullException.ThrowIfNull(pose);
        ArgumentNullException.ThrowIfNull(mount);
        if (Seated.IsActive)
        {
            var (place, axes) = mount.Place(_bone, default, Quaternion.Identity);
            var (at, heading) = Seated.Stand(Seated.Exit, place, axes, ground);
            if (!_wasActive)
            {
                var up = at * (1 / at.Length());
                var stands = new double3(pose.Axes.X, pose.Axes.Y, pose.Axes.Z);
                var twice = double3.Cross(stands, new double3(0, 0, 1)) * 2;
                var ahead = new double3(0, 0, 1) + (twice * pose.Axes.W) + double3.Cross(stands, twice);
                _off = pose.Origin - at;
                _aside = Math.Atan2(double3.Dot(double3.Cross(heading, ahead), up), double3.Dot(heading, ahead));

                // Put on it from elsewhere, as after a load, they begin right there.
                (_off, _aside) = _off.Length() < Near && Seated.Share <= 0 && !Seated.IsSitting ? (_off, _aside) : (default, 0);
            }

            if (_ends is { } ends)
            {
                (_off, _aside, _ends) = (ends - at, 0, null);
            }

            var left = 1 - Math.Max(Seated.FootOn(0), Seated.FootOn(1));
            var (sin, cos) = Math.SinCos(_aside * left);
            pose.PutAt(at + (_off * left), (heading * cos) + (double3.Cross(at * (1 / at.Length()), heading) * sin));
        }

        _wasActive = Seated.IsActive;

        Seated.Apply(pose, mount, _bone, seconds, ground);
        for (var side = 0; side < 2; side++)
        {
            if (_fingers[side] is { } fingers && HasRein(side) != fingers.Clip is not null)
            {
                if (fingers.Clip is null)
                {
                    fingers.Play(_fists[side], Closes);
                }
                else
                {
                    fingers.Stop(Closes);
                }
            }
        }

        _layers.Apply(pose, seconds);
        for (var i = 0; i < _lines.Length && lines is not null; i++)
        {
            Hold(ref _lines[i], pose, mount, lines);
        }
    }

    // Takes a line while a hand or a foot is there for it, and lays it down or drops it afterwards, once.
    private void Hold(ref Line line, Pose pose, Pose mount, SwingingChains lines)
    {
        var side = line.IsStirrup ? line.Side : OneHand ?? line.Side;
        var takes = line.IsStirrup ? Seated.FootOn(side) >= 1 : HasRein(side);
        if (takes)
        {
            var place = line.IsStirrup
                ? pose.Place(_skeleton.Legs[side].Foot, Seated.HoldOf(side), Quaternion.Identity).Position
                : pose.Place(_wrists[side], _reins[side], Quaternion.Identity).Position;
            if (!line.IsStirrup)
            {
                // Behind the fist, on along the way it comes from where it is buckled.
                var comes = place - mount.Place(line.On, line.From, Quaternion.Identity).Position;
                place += comes * (Math.Min(TakesUp * line.Length * (1 - Aside(line, mount)), BehindFist) / Math.Max(comes.Length(), 1e-3));
            }

            lines.HoldAt(line.At, place, Takes);
        }
        else if (line.IsHeld)
        {
            lines.HoldByPlan(line.At, 2 * Takes);
        }

        line.IsHeld = takes;
    }

    // How far what a rein is buckled to has turned away to the other side, as seen from the seat: from 1, when its rein goes round the neck, to -0.5 for one that it has turned towards, whose rein is slack.
    private float Aside(in Line line, Pose mount)
    {
        var (rest, seat, on) = (mount.Skeleton.Bones, mount.Bones[_bone], mount.Bones[line.On]);
        var now = Vector3.Transform(on.Position + Vector3.Transform(line.From, on.Rotation) - seat.Position, Quaternion.Conjugate(seat.Rotation));
        var way = now - (rest[line.On].Position + line.From - rest[_bone].Position);
        var across = Vector3.Dot(way, Vector3.Normalize(Vector3.Cross(Vector3.UnitY, Seated.Seat.Facing))) * (line.Side == 0 ? -1 : 1);
        var part = Math.Clamp(((MathF.Abs(across) / line.Length) - StartsToSlip) / (Slipped - StartsToSlip), 0, 1);
        return part * part * (3 - (2 * part)) * (across > 0 ? 1 : -0.5f);
    }

    private bool HasRein(int side) => _wrists[side] >= 0 && !Seated.Seat.Hands.IsEmpty && (OneHand ?? side) == side && Seated.HandOn(side) > 0.5f;

    private record struct Line(int At, int Side, bool IsStirrup, bool IsOwn, int On, Vector3 From, float Length)
    {
        public bool IsHeld { get; set; }
    }
}
