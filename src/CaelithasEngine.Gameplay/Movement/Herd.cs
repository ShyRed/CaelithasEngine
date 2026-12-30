using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Gameplay.Movement;

/// <summary>A member of a <see cref="Herd"/> after a Tick: all that a client needs to be told of it.</summary>
/// <param name="Id">Its number, from <see cref="Herd.Add"/>.</param>
/// <param name="Course">Where it is and how it goes.</param>
/// <param name="Habit">What it does, as a place in <see cref="HerdPlan.Habits"/>.</param>
/// <param name="IsLed">Whether the game moves it (<see cref="Herd.Lead"/>).</param>
/// <param name="Fright">How frightened it is.</param>
public readonly record struct HerdMember(int Id, Course Course, int Habit, bool IsLed = false, Fright Fright = Fright.None);

/// <summary>Some bodies that keep together: each does a few things in turn, goes by what its nearest neighbours do, and catches up when it is left behind.</summary>
/// <remarks>
/// <para>
/// Nobody leads. It is optional: a game makes one and ticks it itself, no Feature does, and without one nothing is paid for. It knows bodies
/// only as <see cref="SteeringPlan"/>s and what they do only as names, so deer, people on a market and loose stones are alike to it.
/// </para>
/// <para>
/// All look at where the others were a Tick ago, so their order doesn't matter, and its arithmetic is exact (ADR 0029): the same Seed and the
/// same calls move everybody alike on every machine.
/// </para>
/// <para>
/// Owned by one thread. <see cref="Tick"/> allocates nothing but once when there are more <c>others</c> than ever before. Each looks at all
/// members, which is meant for about a hundred. See docs/design/herds.md.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var herd = new Herd(plan, ground, home: default, seed);
/// var player = plan.KindOf("player");
/// var hind = herd.Add(new SteeringPlan(Radius: 0.8, Speed: 1.4), ground.Map.Standing(at, facing));
/// // Each Tick:
/// herd.Tick(others, [new Frightening(player, place, speed)], seconds);
/// foreach (ref readonly var member in herd.Members) { Tell(member); }
///
/// // Somebody rides one: the game moves it, each Tick before the herd's, until they get off. Shot, or tamed for good: it is out.
/// herd.Lead(hind, course);
/// herd.Release(hind);
/// herd.Remove(hind);
/// </code>
/// </example>
[Deterministic]
public sealed class Herd
{
    // How much nearer than where one has got used to it something has to come to be news again, in metres.
    private const double News = 2;

    // How far to either side of the way it faces it may set out, in radians.
    private const double Strays = 0.8;

    private readonly HerdPlan _plan;
    private readonly IOpenGround _ground;
    private readonly double2 _home;
    private readonly Seed _seed;

    // What one does who has to catch up.
    private readonly int _follows;

    // For each that frightens them: what one does who notices it, leaves and flees.
    private readonly (int Noticing, int Leaving, int Fleeing)[] _shy;

    private HerdMember[] _members = new HerdMember[8];
    private Mind[] _minds = new Mind[8];
    private Steering[] _bodies = new Steering[8];

    // Everybody a Tick ago.
    private Other[] _seen = new Other[8];
    private HerdMember[] _last = new HerdMember[8];
    private Other[] _near = new Other[8];
    private int _count;
    private int _added;

    /// <summary>A herd without members yet.</summary>
    /// <param name="plan">What they do and how close they keep.</param>
    /// <param name="ground">Where they may go.</param>
    /// <param name="home">The place they belong to, on the ground's map, if the plan has a <see cref="HerdPlan.Range"/>.</param>
    /// <param name="seed">Draws what each one does next.</param>
    /// <exception cref="ArgumentException">The plan has no habit that moves on, two of one name, or a number out of range: the message says which.</exception>
    public Herd(HerdPlan plan, IOpenGround ground, double2 home, Seed seed)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(ground);
        Check(plan);
        (_plan, _ground, _home, _seed) = (plan, ground, home, seed);
        _follows = -1;
        for (var i = 0; i < plan.Habits.Length; i++)
        {
            var habit = plan.Habits[i];
            _follows = habit is { Pace: > 0, Weight: > 0 } && (_follows < 0 || habit.Pace > plan.Habits[_follows].Pace) ? i : _follows;
        }

        _follows = plan.Following is { } name ? Walks(name, nameof(plan.Following)) : _follows;
        _shy = [.. plan.Shy.Select(shy => (
            shy.Notices > 0 || shy.Leaves > 0 || shy.Flees > 0 || shy.FleesFromFast > 0 ? plan.IndexOf(Named(shy.Noticing, nameof(shy.Noticing), shy)) : 0,
            shy.Leaves > 0 ? Walks(Named(shy.Leaving, nameof(shy.Leaving), shy), nameof(shy.Leaving)) : 0,
            shy.Flees > 0 || shy.FleesFromFast > 0 ? Walks(Named(shy.Fleeing, nameof(shy.Fleeing), shy), nameof(shy.Fleeing)) : 0))];

        int Walks(string habit, string what) => plan.IndexOf(habit) is var at && plan.Habits[at].Pace > 0 ? at
            : throw new ArgumentException($"The herd's {what} is '{habit}', which stands: nobody would get anywhere. Name a habit with a Pace.", nameof(plan));

        static string Named(string? habit, string what, Shyness shy) =>
            habit ?? throw new ArgumentException($"The herd is shy of '{shy.Of}', but its {what} names no habit.", nameof(plan));
    }

    /// <summary>What they do and how close they keep.</summary>
    public HerdPlan Plan => _plan;

    /// <summary>Its members as the last Tick left them, in the order they were added. Good until the next call.</summary>
    public ReadOnlySpan<HerdMember> Members => _members.AsSpan(0, _count);

    /// <summary>Puts somebody in, at any time: at the start, born, or back from where the game had them.</summary>
    /// <param name="body">How they move. Members may differ.</param>
    /// <param name="course">Where they are now and how they go, such as <see cref="FlatMap.Standing"/>.</param>
    /// <returns>Their number in this herd. None is given twice.</returns>
    public int Add(SteeringPlan body, in Course course)
    {
        var steering = new Steering(_ground, body);
        if (_count == _members.Length)
        {
            Array.Resize(ref _members, 2 * _count);
            Array.Resize(ref _minds, 2 * _count);
            Array.Resize(ref _bodies, 2 * _count);
            Array.Resize(ref _seen, 2 * _count);
            Array.Resize(ref _last, 2 * _count);
        }

        _members[_count] = new HerdMember(_added, course, 0);
        _minds[_count] = new Mind { IsNew = true, IsUsedTo = double.PositiveInfinity };
        _bodies[_count] = steering;
        _count++;
        return _added++;
    }

    /// <summary>Takes somebody out for good: shot, caught or tamed. From the next Tick on nobody goes by them any more, unless they are among its <c>others</c>.</summary>
    /// <param name="id">Their number.</param>
    /// <exception cref="ArgumentException">There is no such member.</exception>
    public void Remove(int id)
    {
        var i = Find(id);
        _count--;
        _members.AsSpan(i + 1, _count - i).CopyTo(_members.AsSpan(i));
        _minds.AsSpan(i + 1, _count - i).CopyTo(_minds.AsSpan(i));
        _bodies.AsSpan(i + 1, _count - i).CopyTo(_bodies.AsSpan(i));
    }

    /// <summary>Says where a member is that the game moves for a while, as when somebody rides it: call it each Tick, before <see cref="Tick"/>. The others still keep clear of it and go by it.</summary>
    /// <param name="id">Its number.</param>
    /// <param name="course">Where it is now and how it goes.</param>
    /// <exception cref="ArgumentException">There is no such member.</exception>
    [HotPath]
    public void Lead(int id, in Course course)
    {
        ref var member = ref _members[Find(id)];
        member = member with { Course = course, IsLed = true };
    }

    /// <summary>Lets one that was led go its own way again, from where it is.</summary>
    /// <param name="id">Its number.</param>
    /// <exception cref="ArgumentException">There is no such member.</exception>
    public void Release(int id)
    {
        var i = Find(id);
        _members[i] = _members[i] with { IsLed = false };
        _minds[i].IsNew = true;
    }

    /// <summary>Moves everybody on.</summary>
    /// <param name="others">Whom they keep clear of and who isn't in the herd: players, other creatures, one that is ridden.</param>
    /// <param name="frightening">What may frighten them, if the plan is <see cref="HerdPlan.Shy"/> of anything.</param>
    /// <param name="seconds">How long the Tick is.</param>
    /// <exception cref="ArgumentOutOfRangeException">Something is of a kind the plan doesn't have.</exception>
    [HotPath]
    public void Tick(ReadOnlySpan<Other> others, ReadOnlySpan<Frightening> frightening, double seconds)
    {
        foreach (ref readonly var something in frightening)
        {
            if ((uint)something.Kind >= (uint)_shy.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(frightening), something.Kind, "The herd's plan is shy of nothing with this number. Take it from HerdPlan.KindOf.");
            }
        }

        if (_near.Length < others.Length + _count)
        {
            _near = Room(others.Length + _count);
        }

        double2 middle = default;
        for (var i = 0; i < _count; i++)
        {
            _last[i] = _members[i];

            // Those who are frightened run side by side, so they leave each other room only along the way they go. Calm ones have the time to keep clear all around.
            var way = _members[i].Fright == Fright.None ? default : Flat.Unit(_ground.Map.WayOf(_members[i].Course.Heading));
            _seen[i] = new Other(_ground.Map.PlaceAt(_members[i].Course.Direction), _bodies[i].Plan.Radius, _members[i].Course.Speed, way);
            middle += _seen[i].Place;
        }

        middle *= 1.0 / Math.Max(1, _count);
        for (var i = 0; i < _count; i++)
        {
            if (!_last[i].IsLed)
            {
                Move(i, others, frightening, middle, seconds);
            }
        }
    }

    private int Find(int id)
    {
        for (var i = 0; i < _count; i++)
        {
            if (_members[i].Id == id)
            {
                return i;
            }
        }

        throw new ArgumentException($"The herd has no member {id}. It may have been taken out.", nameof(id));
    }

    private static Other[] Room(int count) => new Other[count];

    private void Move(int i, ReadOnlySpan<Other> others, ReadOnlySpan<Frightening> frightening, double2 middle, double seconds)
    {
        ref var mind = ref _minds[i];
        ref readonly var last = ref _last[i];
        var (steering, course) = (_bodies[i], last.Course);
        var place = _seen[i].Place;
        var ahead = Flat.Unit(_ground.Map.WayOf(course.Heading));
        Span<int> nearest = stackalloc int[HerdPlan.MostNeighbours];
        nearest = Nearest(i, nearest);

        var wasFrightened = mind.Fright != Fright.None;
        var (kind, away) = Frighten(i, place, middle, nearest, frightening, seconds, ref mind);

        // Left behind, it goes after them until it is well among them again.
        var isLeft = mind.Fright < Fright.Leaves && nearest.Length > 0 && Distance(place, nearest[^1]) > (mind.IsLeft ? (_plan.Near + _plan.Far) / 2 : _plan.Far);
        if (mind.Fright >= Fright.Leaves)
        {
            (mind.Habit, mind.Way) = (mind.Fright == Fright.Flees ? _shy[kind].Fleeing : _shy[kind].Leaving, away);
        }
        else if (isLeft)
        {
            (mind.Habit, mind.Way) = (_follows, After(place, nearest));
        }
        else if (mind.Fright == Fright.Notices)
        {
            mind.Habit = _shy[kind].Noticing;
        }
        else
        {
            var does = _plan.Habits[mind.Habit];
            mind.Seconds -= seconds;
            mind.Metres -= course.Speed * seconds;

            // It brakes where it wants to stand, not beyond.
            var isThere = does.Pace > 0 && mind.Metres <= course.Speed * course.Speed / (2 * steering.Plan.Push);
            if (mind.IsNew || mind.IsLeft || wasFrightened || mind.Seconds <= 0 || isThere)
            {
                Choose(i, nearest, ahead, middle, ref mind);
            }
        }

        mind.IsLeft = isLeft;
        var habit = _plan.Habits[mind.Habit];
        var near = KeepNear(i, others, steering.Plan);
        var (way, speed) = habit.Pace > 0 ? steering.OpenWay(course, near, mind.Fright >= Fright.Leaves ? mind.Way : Round(mind.Way, place, frightening), mind.Fright != Fright.None)
            : habit.Facing == Facing.Neighbour && nearest.Length > 0 && Distance(place, nearest[0]) > 0 ? (Flat.Unit(_seen[nearest[0]].Place - place), 0)
            : (ahead, 0);
        _members[i] = new HerdMember(last.Id, steering.Step(course, near, way, speed * habit.Pace, seconds), mind.Habit, Fright: mind.Fright);
    }

    // How frightened it is now, of which kind of thing, and the way away from all that frighten it.
    private (int Kind, double2 Away) Frighten(int i, double2 place, double2 middle, ReadOnlySpan<int> nearest, ReadOnlySpan<Frightening> frightening, double seconds, ref Mind mind)
    {
        // What it sees by itself. One that goes away goes on until it is well away, so that it doesn't stop and start at the edge, and so
        // does one whose neighbour goes: that is how a fright runs through all of them.
        var (sees, kind, distance, away, all) = (Fright.None, mind.Kind, double.PositiveInfinity, default(double2), default(double2));
        foreach (ref readonly var something in frightening)
        {
            var shy = _plan.Shy[something.Kind];
            var way = place - something.Place;
            var far = Math.Sqrt(Flat.Dot(way, way));
            var most = mind.Fright == Fright.Flees || Has(nearest, Fright.Flees) ? shy.Safe : 0;
            var leaves = mind.Fright == Fright.Leaves || Has(nearest, Fright.Leaves) ? (shy.Leaves + Math.Max(shy.Leaves, shy.Notices)) / 2 : shy.Leaves;
            var fright = far < Math.Max(most, something.Speed >= shy.Fast ? Math.Max(shy.Flees, shy.FleesFromFast) : shy.Flees) ? Fright.Flees
                : far < leaves ? Fright.Leaves
                : far < shy.Notices ? Fright.Notices : Fright.None;
            if (fright > sees || (fright == sees && far < distance))
            {
                (sees, kind) = (fright, something.Kind);
            }

            distance = Math.Min(distance, far);
            if (far > 0 && far < Math.Max(shy.Safe, shy.Notices))
            {
                away += way * (1 / (far * far));
                all += (middle - something.Place) * (1 / (far * far));
            }
        }

        var being = _plan.Shy.IsEmpty ? null : _plan.Shy[kind];
        if (being is null)
        {
            return (0, default);
        }

        // Somebody who stays where they are is no news after a while, until they come nearer or have been gone.
        mind.IsUsedTo = mind.Fright == Fright.None && distance > being.Notices * 1.2 ? double.PositiveInfinity : mind.IsUsedTo;
        sees = sees == Fright.Notices && mind.Fright == Fright.None && distance > mind.IsUsedTo - News ? Fright.None : sees;
        if (sees > mind.Fright)
        {
            // It takes a moment to see it.
            mind.Reacts = mind.Reacts > 0 ? mind.Reacts - seconds : being.Reacts.At(Draw(i, ref mind));
            if (mind.Reacts <= 0)
            {
                (mind.Fright, mind.Kind, mind.Calm, mind.IsUsedTo) = (sees, kind, being.Calm.At(Draw(i, ref mind)), distance);
            }
        }
        else if (mind.Fright > Fright.Notices)
        {
            // Away far enough it stops and looks back.
            (mind.Fright, mind.Reacts) = (sees < mind.Fright && sees <= Fright.Notices ? Fright.Notices : sees, 0);
            mind.IsUsedTo = distance;
        }
        else if (mind.Fright == Fright.Notices)
        {
            (mind.Calm, mind.Reacts) = (mind.Calm - seconds, 0);
            if (distance < mind.IsUsedTo - News)
            {
                (mind.Calm, mind.IsUsedTo) = (being.Calm.At(Draw(i, ref mind)), distance);
            }

            mind.Fright = mind.Calm > 0 ? Fright.Notices : Fright.None;
        }

        if (mind.Fright < Fright.Leaves || Flat.Dot(away, away) == 0)
        {
            return (mind.Kind, mind.Way);
        }

        // The way that is away for all of them rather than each its own, or they would scatter, and drawing together; but never nearer to what it goes away from.
        away = Flat.Unit(away);
        var together = nearest.IsEmpty ? default : After(place, nearest) * 0.6;
        together += Flat.Dot(all, all) > 1e-9 ? Flat.Unit(all) * 1.5 : default;
        var towards = Math.Min(0, Flat.Dot(together, away));
        return (mind.Kind, Flat.Unit(away + together - (away * towards)));
    }

    // The same way, but round what frightens it, as when that has come between it and the others: no nearer than where it feels safe.
    private double2 Round(double2 way, double2 place, ReadOnlySpan<Frightening> frightening)
    {
        foreach (ref readonly var something in frightening)
        {
            var shy = _plan.Shy[something.Kind];
            var to = something.Place - place;
            var far = Math.Sqrt(Flat.Dot(to, to));
            if (far >= Math.Max(shy.Safe, shy.Leaves) || far == 0)
            {
                continue;
            }

            to *= 1 / far;
            var towards = Flat.Dot(way, to);
            if (towards > 0)
            {
                // Along the circle around it, to the side it goes to rather anyway.
                var side = new double2(-to.Y, to.X);
                way = side * (Flat.Dot(way, side) < 0 ? -1 : 1);
            }
        }

        return way;
    }

    private bool Has(ReadOnlySpan<int> members, Fright fright)
    {
        foreach (var member in members)
        {
            if (_last[member].Fright == fright)
            {
                return true;
            }
        }

        return false;
    }

    // What it does next, and where to.
    private void Choose(int i, ReadOnlySpan<int> nearest, double2 ahead, double2 middle, ref Mind mind)
    {
        var place = _seen[i].Place;
        var isCrowded = nearest.Length > 0 && Distance(place, nearest[0]) < _plan.Near;
        var all = 0.0;
        for (var h = 0; h < _plan.Habits.Length; h++)
        {
            all += Weight(h, nearest, isCrowded);
        }

        var drawn = Draw(i, ref mind) * all;
        var next = _follows;
        for (var h = 0; h < _plan.Habits.Length; h++)
        {
            var weight = Weight(h, nearest, isCrowded);
            if (weight > 0 && drawn < weight)
            {
                next = h;
                break;
            }

            drawn -= weight;
        }

        var habit = _plan.Habits[next];
        mind.Seconds = habit.Seconds.At(Draw(i, ref mind));
        if (mind.IsNew)
        {
            // In the middle of it already, or all of a new herd would do the next thing at about the same time.
            mind.Seconds *= Draw(i, ref mind);
        }

        (mind.Habit, mind.IsNew) = (next, false);
        if (habit.Pace > 0)
        {
            mind.Metres = habit.Metres.At(Draw(i, ref mind));
            mind.Way = Way(i, next, nearest, isCrowded, ahead, middle, (2 * Draw(i, ref mind)) - 1, mind.Metres);
        }
    }

    private double Weight(int habit, ReadOnlySpan<int> nearest, bool isCrowded)
    {
        var does = _plan.Habits[habit];
        if (isCrowded && does.Pace == 0)
        {
            return 0;
        }

        var weight = does.Weight;
        foreach (var other in nearest)
        {
            weight += _last[other].Habit == habit ? does.Weight * does.Catching : 0;
        }

        // Crowded, it moves on even if it hardly ever would.
        return isCrowded ? Math.Max(weight, 1e-9) : weight;
    }

    // Where it sets out: about the way it faces, or as those of its neighbours go who do the same; back towards the others the further out it is; and
    // never to a place beyond its range.
    private double2 Way(int i, int habit, ReadOnlySpan<int> nearest, bool isCrowded, double2 ahead, double2 middle, double stray, double metres)
    {
        var place = _seen[i].Place;
        var way = Flat.Turned(ahead, new double2(DetMath.Cos(stray * Strays), DetMath.Sin(stray * Strays)));
        foreach (var other in nearest)
        {
            if (_last[other].Habit == habit && _last[other].Course.Speed > 0)
            {
                way += Flat.Unit(_ground.Map.WayOf(_last[other].Course.Heading)) * 1.5;
            }
        }

        // Nothing until half way out, and stronger than all else at the end.
        var (back, most) = (middle - place, 0.5 * _plan.Far * Math.Sqrt(_count));
        var share = Math.Sqrt(Flat.Dot(back, back)) / most;
        way += share > 0.5 ? Flat.Unit(back) * (8 * (share - 0.5)) : default;
        if (isCrowded && Distance(place, nearest[0]) > 0)
        {
            way += Flat.Unit(place - _seen[nearest[0]].Place) * 1.5;
        }

        way = Flat.Dot(way, way) > 1e-6 ? Flat.Unit(way) : ahead;
        var end = place + (way * metres) - _home;
        var far = Math.Sqrt(Flat.Dot(end, end));
        if (far > _plan.Range)
        {
            var inside = (end * (0.6 * _plan.Range / far)) + _home - place;
            way = Flat.Dot(inside, inside) > 1e-6 ? Flat.Unit(inside) : ahead;
        }

        return way;
    }

    // Its nearest neighbours, the nearest first.
    private Span<int> Nearest(int i, Span<int> nearest)
    {
        Span<double> distances = stackalloc double[HerdPlan.MostNeighbours];
        var (place, count) = (_seen[i].Place, 0);
        for (var other = 0; other < _count; other++)
        {
            if (other == i)
            {
                continue;
            }

            var way = _seen[other].Place - place;
            var distance = Flat.Dot(way, way);
            if (count == _plan.Neighbours && distance >= distances[count - 1])
            {
                continue;
            }

            var at = count < _plan.Neighbours ? count++ : count - 1;
            for (; at > 0 && distances[at - 1] > distance; at--)
            {
                (distances[at], nearest[at]) = (distances[at - 1], nearest[at - 1]);
            }

            (distances[at], nearest[at]) = (distance, other);
        }

        return nearest[..count];
    }

    // Only those it could come near enough to within its look ahead: with a hundred members the others would cost the most.
    private ReadOnlySpan<Other> KeepNear(int i, ReadOnlySpan<Other> others, SteeringPlan body)
    {
        var (count, place) = (0, _seen[i].Place);
        var speed = _seen[i].Speed;
        var reach = Steering.LooksAheadAt(body, speed) + body.Radius + (2 * body.Gap);
        for (var other = 0; other < _count; other++)
        {
            if (other != i)
            {
                Keep(_seen[other]);
            }
        }

        foreach (ref readonly var other in others)
        {
            Keep(other);
        }

        return _near.AsSpan(0, count);

        void Keep(in Other other)
        {
            var way = other.Place - place;
            var most = reach + other.Radius + (other.Speed * other.Speed / (2 * body.Push));
            if (Flat.Dot(way, way) < most * most)
            {
                _near[count++] = other;
            }
        }
    }

    // The way after its neighbours: to the middle of them, or to the farthest if it stands in that middle already, between some that are all too far off.
    private double2 After(double2 place, ReadOnlySpan<int> nearest)
    {
        double2 way = default;
        foreach (var member in nearest)
        {
            way += (_seen[member].Place - place) * (1.0 / nearest.Length);
        }

        return Flat.Unit(Flat.Dot(way, way) > 1 ? way : _seen[nearest[^1]].Place - place);
    }

    private double Distance(double2 place, int member)
    {
        var way = _seen[member].Place - place;
        return Math.Sqrt(Flat.Dot(way, way));
    }

    private double Draw(int i, ref Mind mind) => _seed.At((ulong)_members[i].Id).At(mind.Drawn++).ToUnitDouble();

    private static void Check(HerdPlan plan)
    {
        if (plan.Habits.IsDefaultOrEmpty || plan.Habits.Length > 256 || !plan.Habits.Any(static habit => habit is { Pace: > 0, Weight: > 0 }))
        {
            throw new ArgumentException("A herd needs 1 to 256 habits, and one of them with a Pace and a Weight above 0: without it nobody could keep up.", nameof(plan));
        }

        if (plan.Neighbours is < 1 or > HerdPlan.MostNeighbours || !(plan.Near >= 0) || !(plan.Far > plan.Near) || !(plan.Range > 0))
        {
            throw new ArgumentException($"A herd goes by 1 to {HerdPlan.MostNeighbours} neighbours, its Near is 0 m or more, its Far beyond that and its Range above 0, not {plan.Neighbours}, {plan.Near}, {plan.Far} and {plan.Range}.", nameof(plan));
        }

        foreach (var shy in plan.Shy)
        {
            if (plan.Shy.Count(other => other.Of == shy.Of) > 1)
            {
                throw new ArgumentException($"The herd is shy of '{shy.Of}' twice: nobody could tell which one is meant.", nameof(plan));
            }

            var flees = Math.Max(shy.Flees, shy.FleesFromFast);
            if (!(shy.Notices >= 0) || !(shy.Leaves >= 0) || !(shy.Flees >= 0) || !(shy.FleesFromFast >= 0) || !(shy.Fast > 0) || (flees > 0 && !(shy.Safe > flees))
                || shy.Calm is not { From: > 0, To: > 0 } || shy.Reacts is not { From: >= 0, To: >= 0 })
            {
                throw new ArgumentException($"Shy of '{shy.Of}' needs distances of 0 m or more, a Fast above 0, a Safe beyond Flees and FleesFromFast, a Calm above 0 and a Reacts of 0 or more.", nameof(plan));
            }
        }

        foreach (var habit in plan.Habits)
        {
            if (plan.Habits.Count(other => other.Name == habit.Name) > 1)
            {
                throw new ArgumentException($"Two habits are called '{habit.Name}': nobody could tell which one is meant.", nameof(plan));
            }

            if (!(habit.Seconds is { From: > 0, To: > 0 }) || !(habit.Weight >= 0) || !(habit.Catching >= 0) || !(habit.Pace is >= 0 and <= 10)
                || (habit.Pace > 0 && !(habit.Metres is { From: > 0, To: > 0 })))
            {
                throw new ArgumentException($"The habit '{habit.Name}' needs Seconds above 0, a Weight and Catching of 0 or more, a Pace from 0 to 10, and with a Pace also Metres above 0.", nameof(plan));
            }
        }
    }

    // What a member is about. It is nobody's but the herd's.
    private struct Mind
    {
        public int Habit;
        public double Seconds;
        public double Metres;
        public double2 Way;
        public ulong Drawn;
        public bool IsLeft;

        // How frightened it is and of which kind of thing, how long until it is calm, how long until it has seen what is new, and how near what it has got used to is.
        public Fright Fright;
        public int Kind;
        public double Calm;
        public double Reacts;
        public double IsUsedTo;
        public bool IsNew;
    }
}
