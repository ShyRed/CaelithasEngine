using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Gameplay.Movement;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// The traveller rides the saddled horse: on the key for using things beside it they walk to its stirrup and get on, the keys they walk by steer it by its paces, and on the same key it stops and they get off where there is room. The engine has
// the way over its back and the rider (docs/design/seats.md), the paces and the Long Body; this joins them, and has the sample's own rules: anybody may ride it, and nobody falls off. Owned by the main thread; a Frame allocates nothing.
internal sealed class SaddleSeat(SaddledHorse horse, PlayerBody player, ISurface ground) : PlayerSeat
{
    // From how near the key works, in metres from its middle along the ground.
    private const double Near = 2.4;

    // How slow it is before somebody gets off, in m/s.
    private const double Stands = 0.05;

    // How far from the stirrup somebody may come to stand where there is no room right below it, in metres.
    private const double Reach = 1.25;

    // How much higher the player's eyes are on it than on their feet, in metres.
    private const double Lifts = 0.68;

    // Cloth sags between its strips.
    private const float Sags = 0.03f;

    // How thick a rod stands for the saddle's cantle, in metres.
    private const float Cantle = 0.05f;

    // What the player's keys mean by where they look, and whether they just look around.
    public SightSteering Sight { get; } = new();

    private readonly Paces _paces = new(new PacePlan([1.5f, 3.3f, 4.5f]));
    private Rider? _rider;
    private int _bone;
    private Vector3 _joint;
    private TackRider? _at;
    private double _time;
    private bool _wantsOff;
    private bool _rises;
    private double _reach;
    private double3? _room;
    private ExitRoom? _hasRoom;
    private FootPlace _stood;

    // Whether the player is on it, and neither gets on nor off.
    public bool IsRiding => player.IsRiding;

    // Where their gait stands: where they got on, until they get off somewhere else.
    public override FootPlace? StandsOn => !IsBusy ? null : player.IsRiding ? _stood : player.Feet;

    // They hardly turn there, so quicker than before a bench.
    public override double TurnPull => Faces is null ? PlayerFigure.TurnPull : 8;

    public override bool HasHands => Share > 0.5f;

    public override double AtEase => IsSitting && horse.Speed < 0.3 ? 1 : 0;

    // Whether both reins are in the left hand, as the right one carries something.
    public bool HasOneHand { set => _rider?.OneHand = value ? 0 : null; }

    // How far their eyes are from where they would be over their feet, for the camera: over to the saddle and up, by how far they are on their way.
    public double3 Carries(double3 feet)
    {
        var share = Share;
        return share <= 0 ? default : (OnSaddle - feet) * (share * share * (3 - (2 * share)));
    }

    // Where feet would be whose eyes are a rider's. By the horse's body and not its back, so that the picture doesn't jog along.
    public double3 OnSaddle
    {
        get
        {
            var up = horse.Place * (1 / horse.Place.Length());
            return horse.Place + (up * Lifts) + (horse.Heading * (_joint.Z + (_at?.At.Z ?? 0)));
        }
    }

    public override void Fit(Skeleton skeleton, BoneNames names)
    {
        if (!horse.IsMade || horse.Tack.Tack is not { } tack)
        {
            return;
        }

        _rider = new Rider(skeleton, names, tack);
        _hasRoom = HasRoom;
        (_at, _bone) = (tack.Seats[0], tack.Names.IndexOf(tack.Seats[0].Bone));
        _joint = tack.Skeleton.Bones[_bone].Position;
        Walk = new SeatWalk(_rider.Seated);
    }

    public bool IsNear(double3 feet) => horse.IsReady && (feet - horse.Place).Length() < Near;

    // What the player's body is to do in this Frame while they don't ride: which way it goes, as CharacterInput.Move; null where the player says so. As of BenchSeat.
    [HotPath]
    public double3? Frame(double3 feet, double3 heading, bool pressed, bool wants, double seconds)
    {
        if (Walk is not { } walk || !horse.IsReady)
        {
            return null;
        }

        _time += seconds;
        var (place, axes) = horse.Pose.Place(_bone, default, Quaternion.Identity);
        if (!walk.IsBusy)
        {
            // It is theirs to walk round again once they stand.
            horse.IsSolid = true;
            _paces.Stands = false;
            if (pressed && IsNear(feet) && walk.Begin(walk.Nearest(feet, place, axes, ground)))
            {
                // She stands for it.
                (_time, _rises, _paces.Stands) = (0, false, true);
            }

            return null;
        }

        if (walk.IsOnTheWay && wants && _time > 0.2)
        {
            walk.Stop();
            return null;
        }

        // On the way up they may change their mind, and on the way down too.
        if (walk.Seated.IsActive && !walk.Seated.IsSitting && pressed)
        {
            _rises = _rises ? !walk.Seated.SitDown(walk.Seated.Exit) : walk.Seated.GetUp();
        }

        var goes = walk.Frame(feet, heading, place, axes, seconds, ground);
        if (walk.Seated.IsSitting && horse.Body is { } body)
        {
            (_stood, _rises, _wantsOff, horse.IsSolid, _paces.Stands) = (player.Feet, false, false, false, false);
            player.GetOn(body);
            Sight.Reset();
        }

        return goes;
    }

    // While they ride: what the horse is told. way: which way the player wants to go, of any length, zero for nowhere. pace: a pace that something else than a tap picks, such as a stick or a run; null for none.
    [HotPath]
    public void Steer(double3 way, bool faster, bool slower, int? pace, bool pressed)
    {
        if (horse.Body is not { } body || Walk is not { } walk)
        {
            return;
        }

        _wantsOff = (_wantsOff ^ pressed) && !faster;
        _paces.Pace = pace ?? _paces.Pace;
        if (faster && way.Length() > 0)
        {
            // From standing the first tap is a walk already.
            _paces.Pace = Math.Max(_paces.Pace, 1);
            _paces.Faster();
        }

        if (slower)
        {
            _paces.Slower();
        }

        body.Input = _paces.Steer(_wantsOff ? default : way, body.Heading);
        if (_wantsOff && Math.Abs(body.Speed) < Stands)
        {
            _wantsOff = false;
            _reach = 0;
            if (walk.Seated.GetUp(_hasRoom) || GetUpFarther(walk.Seated))
            {
                (_rises, _paces.Stands) = (true, true);
                _rider!.EndAt(_room!.Value);
                player.GetOff(_room.Value);
            }
        }
    }

    // Beside a wall or among rocks they come down where there is some room, rather than not at all.
    private bool GetUpFarther(Seated seated)
    {
        _reach = Reach;
        return seated.GetUp(_hasRoom);
    }

    // Seen from over the saddle's middle, with their legs out of the way.
    private bool HasRoom(double3 at, double3 heading)
    {
        _room = player.RoomNear(at, OnSaddle + (horse.Place * (0.5 / horse.Place.Length())), _reach);
        return _room is not null;
    }

    // Which pace a stick means that is tilted so far, and which is nearest to a speed.
    public int PaceOf(double tilt)
    {
        _paces.TiltTo(tilt);
        return _paces.Pace;
    }

    public int PaceFor(float speed) => speed < 2.4f ? 1 : speed < 3.9f ? 2 : 3;

    // While nobody rides it stands, as while somebody gets on; word: where a run sends it by itself.
    [HotPath]
    public void Wait(LongBodyInput word)
    {
        if (horse.Body is { } body)
        {
            body.Input = _paces.Stands ? new LongBodyInput { Way = body.Heading } : word;
        }
    }

    // Something took the player elsewhere at once: they are on their feet there, and it stays.
    public void LetGo()
    {
        Walk?.Stop();
        Walk?.Seated.Release(0);
        (_rises, _wantsOff, _paces.Stands) = (false, false, false);
    }

    [HotPath]
    public override void Apply(Pose pose, double seconds)
    {
        Walk?.Look(pose, seconds);
        _rider?.Apply(pose, horse.Pose, horse.Lines, seconds, ground);
    }

    // Its back and its sides as rods from the croup to the withers.
    [HotPath]
    public override void Lay(SwingingChains hangs)
    {
        // Only from the iron on: who walks along her would have it caught between her and them, and scraped over their shoulders.
        if (!horse.IsMade || _at is not { } at || Share <= 0)
        {
            Clear(hangs);
            return;
        }

        // The croup lies as high as the seat's top, a little less than its cantle.
        var (radius, top) = (at.On.Wide, at.At.Y);
        Rod(0, new Vector3(0, top - radius, -0.72f), new Vector3(0, top - radius, 0.25f), radius + Sags);
        Rod(1, new Vector3(0, top - (1.9f * radius), -0.6f), new Vector3(0, top - (1.9f * radius), 0.3f), radius + Sags);

        // The saddle's cantle stands up behind them.
        Rod(2, at.At + new Vector3(-0.15f, at.On.Clear - Cantle, -0.2f), at.At + new Vector3(0.15f, at.On.Clear - Cantle, -0.2f), Cantle + Sags);
        for (var i = 3; i < Things; i++)
        {
            hangs.RemoveThing(i);
        }

        void Rod(int thing, Vector3 from, Vector3 to, float thick) =>
            hangs.SetThing(thing, horse.Pose.Place(_bone, from, Quaternion.Identity).Position, horse.Pose.Place(_bone, to, Quaternion.Identity).Position, thick);
    }
}
