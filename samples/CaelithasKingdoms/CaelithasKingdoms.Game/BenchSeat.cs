using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// The traveller sits down on the bench by the tower's fire (docs/design/seats.md): on a key near it they walk before it, turn their back to it and sit; on the key, or as the player wants to walk, they get up again. The engine has the
// Seat and the way onto it; this has where the bench is, who walks there and when. Owned by the main thread; a Frame allocates nothing.
internal sealed class BenchSeat
{
    // From how near the key works, in metres from the seat along the ground.
    private const double Near = 2.2;

    // How near they come to the place before the bench, in metres, and how long they try, in seconds: a hat, a log or another person may be in the way.
    private const double There = 0.035;
    private const double Patience = 5;

    // From how far off they slow down.
    private const double Slows = 0.45;

    // How far they may still be turned from the way they face on the bench, as a cosine, and for how long their feet have to be still first: they take a last step to be side by side.
    private const double Turned = 0.995;
    private const double Stands = 0.1;

    // Off the plank's middle, away from the guard's hat, and on it a little behind its middle.
    private const float Aside = -0.2f;
    private const float Back = 0.01f;

    // What a cloak lies on there: the plank as three rods side by side, its two logs, and the ground as a ball so large that it is flat. Plank and logs a little thicker than they are, as cloth sags between the strips it hangs on.
    public const int Things = 6;
    private const float Floor = 25;
    private const double Sags = 0.03;

    // Who sits breathes, shifts their weight now and then to one side or ahead, and looks round.
    public static RestPlan AtEase { get; } = new()
    {
        Breath = new RestBreath(),
        Movements =
        [
            new([HumanoidBones.Spine], [Shifts(0.02f, 0.05f), Shifts(0.03f, -0.05f), Shifts(0.1f, 0.01f), Shifts(-0.05f, 0.02f)], Every: (7, 20)) { Hold = (5, 14), Back = 1.6f },
            new([HumanoidBones.Neck], [Looks(0.5f, 0.04f), Looks(-0.55f, 0.03f), Looks(0.3f, 0.12f), Looks(-0.25f, 0.1f)], Every: (4, 11)) { Hold = (1.5, 5), Back = 0.9f },
        ],
    };

    private readonly double3 _place;
    private readonly doubleQuat _axes;
    private readonly Vector3 _at;
    private readonly ISurface _ground;
    private readonly ExitRoom _hasRoom;
    private readonly (double3 From, double3 To, float Radius)[] _things = new (double3, double3, float)[Things];
    private Seated? _seated;
    private Doing _doing;
    private double _time;

    // Whether they are on their way up.
    private bool _rises;
    private double3 _stands;
    private readonly double3[] _feet = new double3[2];
    private double3 _faces;

    public BenchSeat(HomeBench bench, ISurface ground, ExitRoom hasRoom)
    {
        var site = bench.SeatAt;
        var axes = new Matrix4x4(
            (float)site.X.X, (float)site.X.Y, (float)site.X.Z, 0, (float)site.Y.X, (float)site.Y.Y, (float)site.Y.Z, 0,
            (float)site.Z.X, (float)site.Z.Y, (float)site.Z.Z, 0, 0, 0, 0, 1);
        var turn = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(axes));
        (_place, _axes, _ground, _hasRoom) = (site.Origin, new doubleQuat(turn.X, turn.Y, turn.Z, turn.W), ground, hasRoom);

        // A plank that sags lies lowest in its middle.
        // A rod is round at its ends, so it goes on a little beyond the plank: there it is as thick as elsewhere up to the plank's corners.
        var (half, wide, high) = (site.X * ((bench.Seat.Length / 2) + Sags), bench.Seat.Width / 2, bench.Seat.Thickness / 2);
        for (var i = 0; i < 3; i++)
        {
            var middle = site.Origin + (site.Z * ((i - 1) * (wide - (high / 2)))) - (site.Y * (bench.Seat.Sag / 3));
            _things[i] = (middle - half, middle + half, (float)(high + Sags));
        }

        for (var i = 0; i < 2; i++)
        {
            var (log, lies) = bench.Logs[i];
            var end = lies.X * ((log.Length - log.Thickness) / 2);
            _things[3 + i] = (lies.Origin - end, lies.Origin + end, (float)((log.Thickness / 2) + Sags));
        }

        var up = site.Origin * (1 / site.Origin.Length());
        var under = up * (ground.Radius + ground.Sample(up).Height - Floor);
        _things[5] = (under, under, Floor);
        _at = new Vector3(Aside, (float)((bench.Seat.Thickness / 2) - (bench.Seat.Sag / 3)), Back);
    }

    private enum Doing
    {
        Nothing,
        Walks,
        Turns,
        Sits,
    }

    // Whether it has the player: they don't walk by themselves then.
    public bool IsBusy => _doing != Doing.Nothing;

    public bool IsSitting => _seated is { IsSitting: true };

    // Which way their figure is to face; null for where they walk.
    public double3? Faces => _doing is Doing.Turns or Doing.Sits ? _faces : null;

    // How quickly they turn, as PlayerFigure has it: calmly round before the bench, in about a second.
    public double TurnPull => Faces is null ? PlayerFigure.TurnPull : 4.5;

    // How far they are on their way down, from 0 to 1.
    public float Share => _seated?.Share ?? 0;

    // Fits it to who sits there. On and off towards the fire; the wall is behind it.
    public void Fit(Skeleton skeleton, BoneNames names) => _seated = new Seated(skeleton, names, new Seat(_at, -Vector3.UnitZ));

    public bool IsFitted => _seated is not null;

    // Puts plank and ground under what hangs on somebody near a bench, and takes them away elsewhere.
    [HotPath]
    public static void Lay(SwingingChains hangs, BenchSeat? bench)
    {
        for (var i = 0; i < Things; i++)
        {
            if (bench is null)
            {
                hangs.RemoveThing(i);
            }
            else
            {
                var (from, to, radius) = bench._things[i];
                hangs.SetThing(i, from, to, radius);
            }
        }
    }

    // Whether the key would sit them down here.
    public bool IsNear(double3 feet) => (feet - _place).Length() < Near;

    // What the player's body is to do in this Frame: which way it goes, as CharacterInput.Move; null where the player says so.
    // feet: where they stand. heading: which way their figure faces. pressed: whether the key went down. wants: whether the player wants to walk.
    [HotPath]
    public double3? Frame(double3 feet, double3 heading, bool pressed, bool wants, double seconds)
    {
        if (_seated is not { } seated)
        {
            return null;
        }

        _time += seconds;
        switch (_doing)
        {
            case Doing.Nothing:
                if (pressed && IsNear(feet))
                {
                    (_stands, _faces) = seated.Stand(0, _place, _axes, _ground);
                    (_doing, _time) = (Doing.Walks, 0);
                }

                return null;
            case Doing.Walks:
                var way = _stands - feet;
                var up = feet * (1 / feet.Length());
                way -= up * double3.Dot(way, up);
                var left = way.Length();
                if (left < There)
                {
                    (_doing, _time) = (Doing.Turns, 0);
                    return default(double3);
                }

                if (_time > Patience || (wants && _time > 0.2))
                {
                    _doing = Doing.Nothing;
                    return null;
                }

                return way * (Math.Clamp(left / Slows, 0.12, 1) / left);
            case Doing.Turns:
                _time = double3.Dot(heading, _faces) > Turned ? _time : 0;
                if (_time > Stands)
                {
                    seated.SitDown();
                    (_doing, _rises) = (Doing.Sits, false);
                }

                return default(double3);
            default:
                if (!seated.IsActive)
                {
                    _doing = Doing.Nothing;
                    return null;
                }

                // On the way down they may change their mind, and on the way up too. With something before the bench they stay, and may ask again.
                if (_rises)
                {
                    _rises = !pressed || !seated.SitDown();
                }
                else if (pressed || wants)
                {
                    _rises = seated.GetUp(_hasRoom);
                }

                return default(double3);
        }
    }

    // The trunk ahead and to the left, in radians, and all of it slowly.
    private static Clip Shifts(float ahead, float left) => Slowly("shifts", HumanoidBones.Spine, 1.6, Quaternion.CreateFromAxisAngle(Vector3.UnitX, ahead) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -left));

    // The head to the left and down.
    private static Clip Looks(float left, float down) => Slowly("looks", HumanoidBones.Neck, 0.5 + (0.5 * Math.Abs(left)), Quaternion.CreateFromAxisAngle(Vector3.UnitY, left) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, down));

    // Begins and ends without a jerk.
    private static Clip Slowly(string name, string bone, double seconds, Quaternion to)
    {
        var draft = new ClipDraft(name, seconds);
        for (var i = 0; i <= 8; i++)
        {
            var x = i / 8f;
            draft.Turn(bone, x * seconds, Quaternion.Slerp(Quaternion.Identity, to, x * x * (3 - (2 * x))));
        }

        return draft.Build();
    }

    // Puts their pose on the bench, once their gait and breath are in it.
    [HotPath]
    public void Apply(Pose pose, double seconds)
    {
        for (var i = 0; i < _feet.Length && _doing == Doing.Turns; i++)
        {
            var foot = pose.Place(pose.Skeleton.Legs[i].Foot, default, Quaternion.Identity).Position;
            (_time, _feet[i]) = ((foot - _feet[i]).Length() < 0.001 ? _time : 0, foot);
        }

        _seated?.Apply(pose, _place, _axes, seconds, _ground);
    }
}
