using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// The traveller sits down on the bench by the tower's fire (docs/design/seats.md): on a key near it they walk before it, turn their back to it and sit; on the key, or as the player wants to walk, they get up again. The engine has the
// Seat and the way onto it; this has where the bench is, who walks there and when. Owned by the main thread; a Frame allocates nothing.
internal sealed class BenchSeat : PlayerSeat
{
    // From how near the key works, in metres from the seat along the ground.
    private const double Near = 2.2;

    // Off the plank's middle, away from the guard's hat, and on it a little behind its middle.
    private const float Aside = -0.2f;
    private const float Back = 0.01f;

    // What a cloak lies on there: the plank as three rods side by side, its two logs, and the ground as a ball so large that it is flat. Plank and logs a little thicker than they are, as cloth sags between the strips it hangs on.
    private const float Floor = 25;
    private const double Sags = 0.03;

    // Who sits breathes, shifts their weight now and then to one side or ahead, and looks round.
    public static RestPlan Rest { get; } = new()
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
    private double _time;

    // Whether they are on their way up.
    private bool _rises;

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

    // On and off towards the fire; the wall is behind it.
    public override void Fit(Skeleton skeleton, BoneNames names) => Walk = new SeatWalk(new Seated(skeleton, names, new Seat(_at, -Vector3.UnitZ)));

    // The plank, its logs and the ground.
    [HotPath]
    public override void Lay(SwingingChains hangs)
    {
        for (var i = 0; i < Things; i++)
        {
            var (from, to, radius) = _things[i];
            hangs.SetThing(i, from, to, radius);
        }
    }

    // Whether the key would sit them down here.
    public bool IsNear(double3 feet) => (feet - _place).Length() < Near;

    // What the player's body is to do in this Frame: which way it goes, as CharacterInput.Move; null where the player says so.
    // feet: where they stand. heading: which way their figure faces. pressed: whether the key went down. wants: whether the player wants to walk.
    [HotPath]
    public double3? Frame(double3 feet, double3 heading, bool pressed, bool wants, double seconds)
    {
        if (Walk is not { } walk)
        {
            return null;
        }

        _time += seconds;
        if (!walk.IsBusy)
        {
            if (pressed && IsNear(feet))
            {
                (_time, _rises) = (0, false);
                walk.Begin();
            }

            return null;
        }

        if (walk.IsOnTheWay && wants && _time > 0.2)
        {
            walk.Stop();
            return null;
        }

        // On the way down they may change their mind, and on the way up too. With something before the bench they stay, and may ask again.
        if (walk.Seated.IsActive && _rises)
        {
            _rises = !pressed || !walk.Seated.SitDown();
        }
        else if (walk.Seated.IsActive && (pressed || wants))
        {
            _rises = walk.Seated.GetUp(_hasRoom);
        }

        return walk.Frame(feet, heading, _place, _axes, seconds, _ground);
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

    [HotPath]
    public override void Apply(Pose pose, double seconds)
    {
        Walk?.Look(pose, seconds);
        Walk?.Seated.Apply(pose, _place, _axes, seconds, _ground);
    }
}
