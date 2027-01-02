using Arch.Core;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Entities;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Gameplay.Movement;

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
/// next. How it gets there is <see cref="Steering"/>'s. Hinds, horses, and stone walkers that keep together, are a <see cref="Herd"/> each, which this ticks.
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

    private readonly WalkerRules _rules;
    private readonly Query _walkers;
    private readonly SteeringPlan[] _plans;
    private Steering[] _steering = [];

    // The herds, and which of the bodies are in each.
    private readonly List<(Herd Herd, int First, int Count)> _herds = [];
    private readonly Other[] _others;
    private static readonly int ByHinds = WalkerHerds.Hinds.KindOf(WalkerHerds.Player);
    private static readonly int ByHorses = WalkerHerds.Horses.KindOf(WalkerHerds.Player);
    private readonly Frightening[] _frightening = new Frightening[1];
    private (double2 Place, double Speed)? _player;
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

        // Heavy things start, stop and turn slowly, as the plan's own numbers have it. An animal is quicker.
        _plans = [.. rules.Bodies.Select(static body => body.Animal is null
            ? new SteeringPlan(body.Radius, body.Gait.Speed)
            : new SteeringPlan(body.Radius, body.Gait.Speed) { Push = 1, MostTurn = 0.9, TurnPush = 1.2 })];

        // The player is one more to keep clear of.
        _others = new Other[rules.Bodies.Length + 1];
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
        if (isNew || (_herds.Count == 0 && IsInHerd(_rules.Bodies.Length - 1)))
        {
            Gather(ground);
        }
        else if (goes)
        {
            See(ground, player, seconds);
            foreach (var (herd, first, count) in _herds)
            {
                herd.Tick(Others(ground, player, first, count), first >= _rules.StoneCount ? Frightens(_rules.IsHorse(first) ? ByHorses : ByHinds) : [], seconds);
            }
        }

        foreach (var (herd, first, _) in _herds)
        {
            foreach (ref readonly var member in herd.Members)
            {
                _rows[first + member.Id] = new WalkerState(Of(first + member.Id, member.Course), _age, player.Place, Looks: member.Fright == Fright.Notices, (byte)member.Habit);
            }
        }

        foreach (ref var chunk in _walkers)
        {
            var walkers = chunk.GetSpan<Walker>();
            var minds = chunk.GetSpan<WalkerMind>();
            for (var i = 0; i < chunk.Count; i++)
            {
                ref var walker = ref walkers[i];
                ref var mind = ref minds[i];
                if (IsInHerd(walker.Id))
                {
                    walker = _rows[walker.Id].Walker;
                    continue;
                }

                if (isNew || Dot(walker.Direction, walker.Direction) == 0)
                {
                    (walker, mind) = Start(ground, walker.Id);
                }
                else if (goes)
                {
                    Move(ground, player, ref walker, ref mind, seconds);
                }

                _rows[walker.Id] = new WalkerState(walker, _age, player.Place, goes && mind.HasMet, 0);
            }
        }

        _rules.Walkers.Write(tick.Timestamp, _rows, _morning);
    }

    // The player as the animals see them. How fast they go is worked out from where they were a Tick ago, evened out over some Ticks, as they are told of once a Frame.
    private void See(WalkerGround ground, in PlayerState player, double seconds)
    {
        var from = Dot(player.Scare, player.Scare) > 0 ? player.Scare : player.Place;
        if (Dot(from, from) == 0)
        {
            _player = null;
            return;
        }

        var place = ground.Map.PlaceAt(from);
        var way = place - (_player?.Place ?? place);
        var speed = _player?.Speed ?? 0;
        _player = (place, speed + ((Math.Sqrt(Dot(way, way)) / seconds) - speed) * 0.2);
    }

    private ReadOnlySpan<Frightening> Frightens(int kind)
    {
        if (_player is not { } seen)
        {
            return default;
        }

        _frightening[0] = new Frightening(kind, seen.Place, seen.Speed);
        return _frightening;
    }

    private WalkerGround LookAround()
    {
        var ground = new WalkerGround(_rules.World.Ground, ForestRecipe.Sample, _rules.World.Point, Reach, _rules.Wall.AsSpan(), _rules.Obstacles.AsSpan());

        _steering = [.. _plans.Select(plan => new Steering(ground, plan))];
        for (var i = 0; i < _starts.Length; i++)
        {
            _starts[i] = PickStart(ground, i);
        }

        return ground;
    }

    // New herds where they begin: the hinds, the horses, and the stone walkers if they keep together.
    private void Gather(WalkerGround ground)
    {
        _herds.Clear();
        var (stone, hinds, horses) = (_rules.StoneCount, _rules.HindCount, _rules.HorseCount);
        if (_rules.KeepsTogether && stone > 0)
        {
            Add(WalkerHerds.Company, 0, stone, default);
        }

        if (hinds > 0)
        {
            Add(WalkerHerds.Hinds with { Range = _rules.HindsAt.Within }, stone, hinds, _starts[stone]);
        }

        if (horses > 0)
        {
            Add(WalkerHerds.Horses with { Range = _rules.HorsesAt.Within }, stone + hinds, horses, _starts[stone + hinds]);
        }

        void Add(HerdPlan plan, int first, int count, double2 home)
        {
            var herd = new Herd(plan, ground, home, Seed.From(64).At((ulong)first));
            for (var i = first; i < first + count; i++)
            {
                herd.Add(_plans[i], ground.Map.Standing(_starts[i], Facing(i)));
            }

            _herds.Add((herd, first, count));
        }
    }

    private bool IsInHerd(int id) => id >= _rules.StoneCount || _rules.KeepsTogether;

    private static Walker Of(int id, in Course course) => new(id, course.Direction, course.Heading, course.Speed, course.TurnRate);

    private void Move(WalkerGround ground, in PlayerState player, ref Walker walker, ref WalkerMind mind, double seconds)
    {
        var (body, steering) = (_rules.Bodies[walker.Id], _steering[walker.Id]);
        var course = new Course(walker.Direction, walker.Heading, walker.Speed, walker.TurnRate);
        var others = Others(ground, player, walker.Id, 1);
        var place = ground.Map.PlaceAt(walker.Direction);
        var ahead = Unit(ground.Map.WayOf(walker.Heading));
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
                (way, wanted) = steering.OpenWay(course, others, Unit(left));
            }
        }

        course = steering.Step(course, others, way, wanted, seconds);
        walker = Of(walker.Id, course);
    }

    // Everybody a walker or a herd, which are so many from the first, keeps clear of: the other walkers where they were a Tick ago, and the player with
    // room to look at them, if it stops for them.
    private ReadOnlySpan<Other> Others(WalkerGround ground, in PlayerState player, int first, int own)
    {
        var count = 0;
        foreach (ref readonly var other in _last.AsSpan())
        {
            if ((other.Walker.Id < first || other.Walker.Id >= first + own) && Dot(other.Walker.Direction, other.Walker.Direction) > 0)
            {
                _others[count++] = new Other(ground.Map.PlaceAt(other.Walker.Direction), _rules.Bodies[other.Walker.Id].Radius, other.Walker.Speed);
            }
        }

        if (_rules.StopsForPlayer && Dot(player.Place, player.Place) > 0)
        {
            _others[count++] = new Other(ground.Map.PlaceAt(player.Place), 1.5, 0);
        }

        return _others.AsSpan(0, count);
    }

    // The player comes near: it stops and looks for some seconds, once; its head follows them until they are far again.
    private (double2 Way, bool IsNear) Meet(WalkerGround ground, in PlayerState player, double2 place, ref WalkerMind mind, double seconds)
    {
        if (Dot(player.Place, player.Place) == 0)
        {
            (mind.HasMet, mind.Interest) = (false, 0);
            return default;
        }

        var way = ground.Map.PlaceAt(player.Place) - place;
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

    // An open place some way off, in a few tries; with none it stands a little longer and tries again.
    private void PickGoal(WalkerGround ground, int id, double2 place, double radius, ref WalkerMind mind)
    {
        for (var i = 0; i < 8; i++)
        {
            var goal = new double2((2 * Draw(id, ref mind)) - 1, (2 * Draw(id, ref mind)) - 1) * Reach;
            var way = goal - place;
            if (Dot(way, way) is var far && far > 8 * 8 && far < 40 * 40 && ground.RoomAt(goal) >= radius + _steering[id].Plan.Gap)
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
        if (id >= _rules.StoneCount)
        {
            // Around the place they belong to, as loosely as they keep.
            var isHorse = _rules.IsHorse(id);
            var (at, own) = isHorse ? (_rules.HorsesAt, id - _rules.StoneCount - _rules.HindCount) : (_rules.HindsAt, id - _rules.StoneCount);
            wanted = (Turned(at.Bearing) * at.Metres) + (Turned(own * 137.5) * ((isHorse ? 4 : 3.2) * Math.Sqrt(own)));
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
            var isClear = ground.RoomAt(at) >= radius + _steering[id].Plan.Gap;
            for (var other = 0; other < id && isClear; other++)
            {
                var way = _starts[other] - at;
                isClear = Math.Sqrt(Dot(way, way)) >= radius + _rules.Bodies[other].Radius + _steering[id].Plan.Gap;
            }

            return isClear;
        }
    }

    // Each sets out a little after the last.
    private (Walker Walker, WalkerMind Mind) Start(WalkerGround ground, int id) =>
        (Of(id, ground.Map.Standing(_starts[id], Facing(id))), new WalkerMind { Goal = _starts[id], Rest = 1.5 + (1.5 * id) });

    // Stone walkers face across the slope, animals about the same way, but no two alike.
    private double2 Facing(int id) => Turned(id < _rules.StoneCount ? 165 : 165 + (((id * 77) % 140) - 70));

    // A way by its bearing in degrees, from north over east.
    private static double2 Turned(double degrees) => new(DetMath.Sin(degrees * Math.PI / 180), DetMath.Cos(degrees * Math.PI / 180));

    private static double2 Unit(double2 v) => v * (1 / Math.Sqrt(Dot(v, v)));

    private static double Dot(double2 a, double2 b) => (a.X * b.X) + (a.Y * b.Y);

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
}
