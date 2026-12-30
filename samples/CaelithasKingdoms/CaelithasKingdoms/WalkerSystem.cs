using Arch.Core;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Entities;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Core.Maths;

namespace CaelithasKingdoms;

/// <summary>What a walker is about: known to the Authority only.</summary>
/// <param name="Goal">Where it goes, in the metres of <see cref="WalkerGround"/>.</param>
/// <param name="Rest">How long it still stands, in seconds.</param>
/// <param name="Patience">How long it still tries to reach the goal, in seconds.</param>
/// <param name="Interest">How long it still stands and looks at the player, in seconds.</param>
/// <param name="HasMet">Whether the player is near and it has seen them.</param>
/// <param name="Drawn">How many random numbers it has drawn.</param>
[Component]
public partial record struct WalkerMind(double2 Goal, double Rest, double Patience, double Interest, bool HasMet, ulong Drawn);

/// <summary>Moves the walkers each Tick, and tells the client.</summary>
/// <remarks>
/// A walker picks a place, goes there round trees, rocks, steep ground, the others and the player, stands a while and picks the
/// next. There is no path search: each Tick it takes the open way nearest to its goal, and with none it turns on the spot.
/// When the player comes near it stops and looks at them, then goes on. Builds its query once and allocates nothing per Tick
/// after the first. Its arithmetic is exact (ADR 0029), so every machine moves them alike.
/// </remarks>
[Deterministic]
public sealed class WalkerSystem : ITickSystem
{
    /// <summary>How far they roam from the middle of the meadow, in metres.</summary>
    public const double Reach = 60;

    /// <summary>How near the player has to come to be looked at, in metres.</summary>
    public const double Near = 12;

    // How far the player has to go before a walker stops for them again.
    private const double Far = 16;

    // The room between a walker and anything else, in metres.
    private const double Room = 0.4;

    // In m/s², and in radians a second and a second squared: heavy things start, stop and turn slowly.
    private const double Push = 0.7;
    private const double MostTurn = 0.5;
    private const double TurnPush = 0.6;

    // The ways it tries, as turns from its goal: straight on, then ever further to either side.
    private const int Ways = 17;

    private readonly WalkerRules _rules;
    private readonly Query _walkers;
    private readonly double2[] _ways = new double2[Ways];
    private WalkerState[] _rows;
    private WalkerState[] _last;
    private readonly double2[] _starts;
    private WalkerGround? _ground;
    private double _age;
    private int _morning;

    /// <summary>Creates the walkers in <paramref name="world"/>.</summary>
    public WalkerSystem(World world, WalkerRules rules)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(rules);
        _rules = rules;
        (_rows, _last) = (new WalkerState[rules.Bodies.Length], new WalkerState[rules.Bodies.Length]);
        _starts = new double2[rules.Bodies.Length];
        for (var i = 0; i < rules.Bodies.Length; i++)
        {
            world.Create(new Walker(i, default, default, 0, 0), default(WalkerMind));
        }

        for (var i = 0; i < Ways; i++)
        {
            var angle = (i + 1) / 2 * (i % 2 == 0 ? 1 : -1) * (Math.PI / (Ways / 2));
            _ways[i] = new double2(DetMath.Cos(angle), DetMath.Sin(angle));
        }

        _walkers = world.Query(new QueryDescription().WithAll<Walker, WalkerMind>());
    }

    /// <inheritdoc/>
    [HotPath]
    public void Tick(in TickContext tick)
    {
        // Once, in the first Tick, while nothing moves yet.
        var ground = _ground ??= LookAround();
        var told = _rules.Player.Read(long.MaxValue).To;
        var player = told.IsEmpty ? default : told[0];

        // By its number, not by a menu seen in between: the player may be back before the next Tick.
        var isNew = player.Morning != 0 && player.Morning != _morning;
        _morning = isNew ? player.Morning : _morning;
        var goes = player is { Morning: not 0, IsHeld: false };
        var seconds = 1.0 / tick.Game.Authority.TicksPerSecond;
        _age = isNew ? 0 : goes ? _age + seconds : _age;

        // All see where the others were a Tick ago, so the order they move in doesn't matter.
        (_rows, _last) = (_last, _rows);
        foreach (ref var chunk in _walkers)
        {
            var walkers = chunk.GetSpan<Walker>();
            var minds = chunk.GetSpan<WalkerMind>();
            for (var i = 0; i < chunk.Count; i++)
            {
                ref var walker = ref walkers[i];
                ref var mind = ref minds[i];
                if (isNew || Dot(walker.Direction, walker.Direction) == 0)
                {
                    (walker, mind) = Start(ground, walker.Id);
                }
                else if (goes)
                {
                    Move(ground, player, ref walker, ref mind, seconds);
                }

                _rows[walker.Id] = new WalkerState(walker, _age, player.Place, goes && mind.HasMet);
            }
        }

        _rules.Walkers.Write(tick.Timestamp, _rows, _morning);
    }

    private WalkerGround LookAround()
    {
        var ground = new WalkerGround(_rules.World.Ground, ForestRecipe.Sample, _rules.World.Point, Reach, _rules.Wall.AsSpan(), _rules.Obstacles.AsSpan());
        for (var i = 0; i < _starts.Length; i++)
        {
            _starts[i] = PickStart(ground, i);
        }

        return ground;
    }

    private void Move(WalkerGround ground, in PlayerState player, ref Walker walker, ref WalkerMind mind, double seconds)
    {
        var body = _rules.Bodies[walker.Id];
        var place = ground.PlaceAt(walker.Direction);
        var ahead = Unit(ground.Flat(walker.Heading));
        var (toPlayer, isNear) = Meet(ground, player, place, ref mind, seconds);
        var (way, wanted) = (ahead, 0.0);
        if (mind.Interest > 0)
        {
            way = isNear ? toPlayer : ahead;
        }
        else if (mind.Rest > 0)
        {
            mind.Rest -= seconds;
            if (mind.Rest <= 0)
            {
                PickGoal(ground, walker.Id, place, body.Radius, ref mind);
            }
        }
        else
        {
            mind.Patience -= seconds;
            var left = mind.Goal - place;
            if (Dot(left, left) < 1.5 * 1.5 || mind.Patience <= 0)
            {
                mind.Rest = 3 + (6 * Draw(walker.Id, ref mind));
            }
            else
            {
                (way, wanted) = FindWay(ground, player, walker.Id, place, ahead, Unit(left), body.Radius, body.Gait.Speed);
            }
        }

        // It turns the faster the further off it faces, starts and ends each turn softly, and walks slower in a sharp one.
        var cos = Dot(ahead, way);
        var turn = Turn(ahead, way, walker.TurnRate);
        wanted *= Math.Clamp((cos + 0.3) / 1.1, 0, 1);

        // Never into something: with too little open ground ahead to stop in, it slows down now.
        if (!CanStop(ground, player, walker, place, ahead, way, body.Radius))
        {
            wanted = 0;
        }

        var turnRate = walker.TurnRate + Math.Clamp(turn - walker.TurnRate, -TurnPush * seconds, TurnPush * seconds);
        var speed = walker.Speed + Math.Clamp(wanted - walker.Speed, -Push * seconds, Push * seconds);
        var up = walker.Direction;
        var heading = walker.Heading + (Cross(up, walker.Heading) * (turnRate * seconds));
        var direction = Unit(up + (heading * (speed * seconds / _rules.World.Ground.Radius)));
        walker = new Walker(walker.Id, direction, Unit(heading - (direction * Dot(heading, direction))), speed, turnRate);
    }

    // How fast it should turn from one way to another.
    private static double Turn(double2 ahead, double2 way, double turnRate)
    {
        var (cos, sin) = (Dot(ahead, way), (ahead.X * way.Y) - (ahead.Y * way.X));
        var off = cos < 0 ? (sin < 0 ? -1.0 : 1.0) : sin;
        return Math.Abs(off) < 0.05 && Math.Abs(turnRate) < 0.05 ? 0 : Math.Clamp(off * 1.1, -MostTurn, MostTurn);
    }

    // Whether the way it takes to stop is open: it brakes from now on and goes on turning, by the rules it moves by. A bend
    // tightens as it slows down, so a look straight ahead isn't enough.
    private bool CanStop(WalkerGround ground, in PlayerState player, in Walker walker, double2 place, double2 ahead, double2 way, double radius)
    {
        const double Step = 0.1;
        var (at, turnRate) = (place, walker.TurnRate);
        for (var speed = walker.Speed; speed > 0; speed -= Push * Step)
        {
            turnRate += Math.Clamp(Turn(ahead, way, turnRate) - turnRate, -TurnPush * Step, TurnPush * Step);
            ahead = Unit(ahead + (new double2(-ahead.Y, ahead.X) * (turnRate * Step)));
            at += ahead * (speed * Step);
            if (!IsOpen(ground, player, walker.Id, at, radius, place))
            {
                return false;
            }
        }

        return IsOpen(ground, player, walker.Id, at + (ahead * Room), radius, place);
    }

    // The player comes near: it stops and looks for some seconds, once; its head follows them until they are far again.
    private (double2 Way, bool IsNear) Meet(WalkerGround ground, in PlayerState player, double2 place, ref WalkerMind mind, double seconds)
    {
        if (Dot(player.Place, player.Place) == 0)
        {
            (mind.HasMet, mind.Interest) = (false, 0);
            return default;
        }

        var way = ground.PlaceAt(player.Place) - place;
        var distance = Math.Sqrt(Dot(way, way));
        if (distance < Near && !mind.HasMet)
        {
            (mind.HasMet, mind.Interest) = (true, 10);
        }
        else if (distance > Far)
        {
            (mind.HasMet, mind.Interest) = (false, 0);
        }

        mind.Interest = Math.Max(0, mind.Interest - seconds);
        return (distance > 0.01 ? way * (1 / distance) : default, distance is > 0.01 and < Far);
    }

    // The open way nearest to the goal's, and how fast to go it; with none, the way that turns it round.
    private (double2 Way, double Speed) FindWay(WalkerGround ground, in PlayerState player, int id, double2 place, double2 ahead, double2 goal, double radius, double speed)
    {
        var (best, most) = (ahead * -1, double.NegativeInfinity);
        foreach (var turn in _ways)
        {
            var way = new double2((goal.X * turn.X) - (goal.Y * turn.Y), (goal.X * turn.Y) + (goal.Y * turn.X));

            // Rather near the goal's way, and a little rather the way it goes already, so that it doesn't waver between two.
            var worth = turn.X + (0.4 * Dot(way, ahead));
            if (worth > most && IsOpen(ground, player, id, place + (way * 1), radius, place) && IsOpen(ground, player, id, place + (way * 2.5), radius, place)
                && IsOpen(ground, player, id, place + (way * 4), radius, place))
            {
                (best, most) = (way, worth);
            }
        }

        return (best, double.IsNegativeInfinity(most) ? 0 : speed);
    }

    // Whether it has room at a place. Where it has too little room already, any place with more is open.
    private bool IsOpen(WalkerGround ground, in PlayerState player, int id, double2 at, double radius, double2 from) =>
        RoomAt(ground, player, id, at) is var room && (room >= radius + Room || room > RoomAt(ground, player, id, from) + 0.01);

    // How far a place is from the nearest thing, the other walkers and the player.
    private double RoomAt(WalkerGround ground, in PlayerState player, int id, double2 at)
    {
        var room = ground.Clearance(at);
        foreach (ref readonly var other in _last.AsSpan())
        {
            if (other.Walker.Id != id && Dot(other.Walker.Direction, other.Walker.Direction) > 0)
            {
                var way = ground.PlaceAt(other.Walker.Direction) - at;

                // It comes on until it has stopped too, so each leaves the other that much.
                var stops = other.Walker.Speed * other.Walker.Speed / (2 * Push);
                room = Math.Min(room, Math.Sqrt(Dot(way, way)) - _rules.Bodies[other.Walker.Id].Radius - stops);
            }
        }

        if (_rules.StopsForPlayer && Dot(player.Place, player.Place) > 0)
        {
            var way = ground.PlaceAt(player.Place) - at;
            room = Math.Min(room, Math.Sqrt(Dot(way, way)) - 1.5);
        }

        return room;
    }

    // An open place some way off, in a few tries; with none it stands a little longer and tries again.
    private void PickGoal(WalkerGround ground, int id, double2 place, double radius, ref WalkerMind mind)
    {
        // Somewhere on the meadow, or for hinds that keep to a place somewhere there, and then rather nearer.
        var (middle, within) = _rules.Bodies[id].Animal is not null && _rules.HindsAt is { Within: < Reach } at ? (_starts[id], at.Within) : (default, Reach);
        var least = Math.Min(8, within / 2);
        for (var i = 0; i < 8; i++)
        {
            var goal = middle + (new double2((2 * Draw(id, ref mind)) - 1, (2 * Draw(id, ref mind)) - 1) * within);
            var way = goal - place;
            if (Dot(way, way) is var far && far > least * least && far < 40 * 40 && ground.Clearance(goal) >= radius + Room)
            {
                (mind.Goal, mind.Patience) = (goal, 90);
                return;
            }
        }

        mind.Rest = 1;
    }

    private double Draw(int id, ref WalkerMind mind) => _rules.Bodies[id].Seed.Derive("way").At(mind.Drawn++).ToUnitDouble();

    // In rows of three in the open meadow, on the slope to the forest: the nearest place there with room for it.
    private double2 PickStart(WalkerGround ground, int id)
    {
        var wanted = (Turned(255) * (12 + (7 * (id % 3)))) + (Turned(345) * (9 - (8 * (id / 3))));
        if (_rules.Bodies[id].Animal is not null && _rules.HindsAt is { } at)
        {
            // Side by side across the way there, each a little further back.
            wanted = (Turned(at.Bearing) * (at.Metres + (1.5 * id))) + (Turned(at.Bearing + 90) * (3.5 * id));
        }

        var place = wanted;
        for (var i = 1; i < 2_000 && !HasRoom(place); i++)
        {
            place = wanted + (Turned(i * 137.5) * (0.6 * Math.Sqrt(i)));
        }

        return place;

        bool HasRoom(double2 at)
        {
            var radius = _rules.Bodies[id].Radius;
            var isClear = ground.Clearance(at) >= radius + Room;
            for (var other = 0; other < id && isClear; other++)
            {
                var way = _starts[other] - at;
                isClear = Math.Sqrt(Dot(way, way)) >= radius + _rules.Bodies[other].Radius + Room;
            }

            return isClear;
        }
    }

    // Facing across the slope, each setting out a little after the last.
    private (Walker Walker, WalkerMind Mind) Start(WalkerGround ground, int id)
    {
        var direction = ground.DirectionAt(_starts[id]);
        var heading = ground.Along(Turned(165));
        var mind = new WalkerMind { Goal = _starts[id], Rest = 1.5 + (1.5 * id) };
        return (new Walker(id, direction, Unit(heading - (direction * Dot(heading, direction))), 0, 0), mind);
    }

    // A way by its bearing in degrees, from north over east.
    private static double2 Turned(double degrees) => new(DetMath.Sin(degrees * Math.PI / 180), DetMath.Cos(degrees * Math.PI / 180));

    private static double2 Unit(double2 v) => v * (1 / Math.Sqrt(Dot(v, v)));

    private static double3 Unit(double3 v) => v * (1 / Math.Sqrt(Dot(v, v)));

    private static double Dot(double2 a, double2 b) => (a.X * b.X) + (a.Y * b.Y);

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));
}
