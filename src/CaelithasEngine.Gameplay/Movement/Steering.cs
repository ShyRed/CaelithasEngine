using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Gameplay.Movement;

/// <summary>How somebody moves who is steered: how much room they take, and how quickly they start, stop and turn.</summary>
/// <param name="Radius">The room they take, in metres.</param>
/// <param name="Speed">Their walking speed, in m/s.</param>
public sealed record SteeringPlan(double Radius, double Speed)
{
    /// <summary>The room they leave between themselves and anything else, in metres.</summary>
    public double Gap { get; init; } = 0.4;

    /// <summary>How fast they gain and lose speed, in m/s².</summary>
    public double Push { get; init; } = 0.7;

    /// <summary>The fastest they turn, in radians a second.</summary>
    public double MostTurn { get; init; } = 0.5;

    /// <summary>How fast they begin and end a turn, in radians a second squared.</summary>
    public double TurnPush { get; init; } = 0.6;
}

/// <summary>Where somebody is on a round body, and how they go: movement state, no pose.</summary>
/// <param name="Direction">Where they are: a unit direction from the body's centre.</param>
/// <param name="Heading">Which way they face, at right angles to <paramref name="Direction"/>.</param>
/// <param name="Speed">In m/s along their heading.</param>
/// <param name="TurnRate">In radians a second, to the left above 0.</param>
public readonly record struct Course(double3 Direction, double3 Heading, double Speed, double TurnRate);

/// <summary>Somebody else to keep clear of.</summary>
/// <param name="Place">Where, on the <see cref="FlatMap"/>.</param>
/// <param name="Radius">The room they take, in metres.</param>
/// <param name="Speed">How fast they go, in m/s: they come on until they have stopped too.</param>
/// <param name="Way">Which way they go, of unit length. Without it they might come on any way, which leaves no room beside somebody fast; and each with one is judged by itself.</param>
public readonly record struct Other(double2 Place, double Radius, double Speed, double2 Way = default);

/// <summary>Takes one kind of body over open ground without running into things or others, and without a jerk.</summary>
/// <remarks>
/// There is no path search: it takes the open way nearest to the wanted one, and with none it turns on the spot. A dead end deeper than
/// <see cref="LooksAhead"/> holds it. Its arithmetic is exact (ADR 0029), so every machine moves everybody alike. It keeps nothing between two
/// calls and allocates nothing, so one of them does for all who move alike.
/// </remarks>
/// <example>
/// <code>
/// var steering = new Steering(ground, new SteeringPlan(Radius: 0.4, Speed: 1.4));
/// // Each Tick:
/// var (way, speed) = steering.OpenWay(course, others, wanted);
/// course = steering.Step(course, others, way, speed, seconds);
/// </code>
/// </example>
[Deterministic]
public sealed class Steering
{
    /// <summary>How far it looks for an open way at a walk, in metres. Who goes faster looks half as far again as they need to stop.</summary>
    public const double LooksAhead = 4;

    // The ways it tries, as turns from the wanted one: straight on, then ever further to either side.
    private const int Ways = 17;

    // How many of them somebody fast tries who has to brake: up to 90 degrees to either side.
    private const int Brakes = 9;
    private static readonly double2[] Turns = [.. Enumerable.Range(0, Ways).Select(TurnAt)];

    private readonly IOpenGround _ground;

    /// <summary>Steering for one kind of body.</summary>
    /// <param name="ground">Where it may go.</param>
    /// <param name="plan">How it moves.</param>
    /// <exception cref="ArgumentOutOfRangeException">A number of the plan is out of range.</exception>
    public Steering(IOpenGround ground, SteeringPlan plan)
    {
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(plan);
        if (!(plan.Radius >= 0) || !(plan.Gap >= 0) || !(plan.Speed > 0) || !(plan.Push > 0) || !(plan.MostTurn > 0) || !(plan.TurnPush > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(plan), plan, "Who is steered has a Radius and a Gap of 0 m or more, and a Speed, Push, MostTurn and TurnPush above 0.");
        }

        (_ground, Plan) = (ground, plan);
    }

    /// <summary>How the body moves.</summary>
    public SteeringPlan Plan { get; }

    /// <summary>The open way nearest to a wanted one, and how fast it may be gone: at the walking speed, or 0 with none, when the way turns them round.</summary>
    /// <param name="course">Who.</param>
    /// <param name="others">All others near by, without themselves.</param>
    /// <param name="wanted">Where they want to go, of unit length.</param>
    [HotPath]
    public (double2 Way, double Speed) OpenWay(in Course course, ReadOnlySpan<Other> others, double2 wanted) => OpenWay(course, others, wanted, isFrightened: false);

    // Who is frightened must not stand still for long: standing too near to something, their first step has to be open too. A way that is open further on may lead nearer to it at
    // first, and they would stand there until they want another. Everybody else has the time.
    [HotPath]
    internal (double2 Way, double Speed) OpenWay(in Course course, ReadOnlySpan<Other> others, double2 wanted, bool isFrightened)
    {
        var (place, ahead) = (_ground.Map.PlaceAt(course.Direction), Flat.Unit(_ground.Map.WayOf(course.Heading)));
        var (best, most) = (ahead * -1, double.NegativeInfinity);
        var here = Here(others, place);
        var looks = LooksAheadAt(Plan, course.Speed);

        var first = isFrightened && course.Speed == 0 && here.Room < Plan.Radius + Plan.Gap ? Plan.Gap : 1;
        foreach (var turn in Turns)
        {
            var way = Flat.Turned(wanted, turn);

            // Rather near the wanted way, and a little rather the way they go already, so that they don't waver between two.
            var worth = turn.X + (0.4 * Flat.Dot(way, ahead));
            if (worth > most && IsOpen(others, place + (way * first), here) && IsOpen(others, place + (way * 1), here) && IsOpen(others, place + (way * 2.5), here) && IsOpen(others, place + (way * LooksAhead), here) && IsOpenBeyond(others, place, way, looks, here))
            {
                (best, most) = (way, worth);
            }
        }

        return (best, double.IsNegativeInfinity(most) ? 0 : Plan.Speed);
    }

    /// <summary>One Tick on. They turn the faster the further off they face, walk slower in a sharp turn, and never faster than they can stop in the open ground ahead.</summary>
    /// <param name="course">Who.</param>
    /// <param name="others">All others near by, without themselves.</param>
    /// <param name="way">Which way to go, of unit length.</param>
    /// <param name="speed">How fast, in m/s; 0 to stand and only turn that way.</param>
    /// <param name="seconds">How long the Tick is.</param>
    [HotPath]
    public Course Step(in Course course, ReadOnlySpan<Other> others, double2 way, double speed, double seconds)
    {
        var (place, ahead) = (_ground.Map.PlaceAt(course.Direction), Flat.Unit(_ground.Map.WayOf(course.Heading)));
        var cos = Flat.Dot(ahead, way);
        var turn = Turn(ahead, way, course.TurnRate);
        speed *= Math.Clamp((cos + 0.3) / 1.1, 0, 1);

        // Never into something: with too little open ground ahead to stop in, they slow down now.
        if (!CanStop(others, course, place, ahead, way))
        {
            speed = 0;

            // Faster than a walk the way they brake along matters: the first that is open of straight on and round to either side, and not the one they want just now.
            // With none, others are in the way, who may still give it, and what can't move counts alone.
            for (var i = 0; i < 2 * Brakes && course.Speed > Plan.Speed; i++)
            {
                var other = Flat.Turned(ahead, Turns[i % Brakes]);
                if (CanStop(i < Brakes ? others : [], course, place, ahead, other))
                {
                    turn = Turn(ahead, other, course.TurnRate);
                    break;
                }
            }
        }

        var turnRate = course.TurnRate + Math.Clamp(turn - course.TurnRate, -Plan.TurnPush * seconds, Plan.TurnPush * seconds);
        speed = course.Speed + Math.Clamp(speed - course.Speed, -Plan.Push * seconds, Plan.Push * seconds);
        var up = course.Direction;
        var heading = course.Heading + (Flat.Cross(up, course.Heading) * (turnRate * seconds));
        var direction = Flat.Unit(up + (heading * (speed * seconds / _ground.Map.Radius)));
        return new Course(direction, Flat.Unit(heading - (direction * Flat.Dot(heading, direction))), speed, turnRate);
    }

    // How far somebody at a speed looks for an open way.
    internal static double LooksAheadAt(SteeringPlan plan, double speed) => Math.Max(LooksAhead, 1.5 * speed * speed / (2 * plan.Push));

    // How fast they should turn from one way to another.
    private double Turn(double2 ahead, double2 way, double turnRate)
    {
        var (cos, sin) = (Flat.Dot(ahead, way), (ahead.X * way.Y) - (ahead.Y * way.X));
        var off = cos < 0 ? (sin < 0 ? -1.0 : 1.0) : sin;
        return Math.Abs(off) < 0.05 && Math.Abs(turnRate) < 0.05 ? 0 : Math.Clamp(off * 1.1, -Plan.MostTurn, Plan.MostTurn);
    }

    // Whether the way it takes to stop is open: they brake from now on and go on turning, by the rules they move by. A bend
    // tightens as they slow down, so a look straight ahead isn't enough.
    private bool CanStop(ReadOnlySpan<Other> others, in Course course, double2 place, double2 ahead, double2 way)
    {
        // In steps of a tenth of a second at a walk, and of no more than 16 cm.
        var step = Math.Min(0.1, 0.16 / Math.Max(course.Speed, 1));
        var here = Here(others, place);
        var (at, turnRate) = (place, course.TurnRate);
        for (var speed = course.Speed; speed > 0; speed -= Plan.Push * step)
        {
            turnRate += Math.Clamp(Turn(ahead, way, turnRate) - turnRate, -Plan.TurnPush * step, Plan.TurnPush * step);
            ahead = Flat.Unit(ahead + (new double2(-ahead.Y, ahead.X) * (turnRate * step)));
            at += ahead * (speed * step);
            if (!IsOpen(others, at, here))
            {
                return false;
            }
        }

        return IsOpen(others, at + (ahead * Plan.Gap), here);
    }

    // Whether the way is open from where a walk's look ends to where this one does.
    private bool IsOpenBeyond(ReadOnlySpan<Other> others, double2 place, double2 way, double looks, in (double2 Place, double Room) here)
    {
        for (var far = LooksAhead + 1.5; far <= looks; far += 1.5)
        {
            if (!IsOpen(others, place + (way * far), here))
            {
                return false;
            }
        }

        return true;
    }

    private (double2 Place, double Room) Here(ReadOnlySpan<Other> others, double2 place) => (place, RoomAt(others, place));

    // Whether they have room at a place. Where they have too little already, any place with more is open; and so for each of those whose way is known, or one of them near by would
    // hide the others.
    private bool IsOpen(ReadOnlySpan<Other> others, double2 at, in (double2 Place, double Room) here)
    {
        var need = Plan.Radius + Plan.Gap;
        var room = RoomAt(others, at);
        if (room < need && room <= here.Room + 0.01)
        {
            return false;
        }

        foreach (ref readonly var other in others)
        {
            if (Flat.Dot(other.Way, other.Way) > 0 && RoomBefore(other, at) is var left && left < need && left <= RoomBefore(other, here.Place) + 0.01)
            {
                return false;
            }
        }

        return true;
    }

    // How far a place is from the nearest thing and from all others whose way isn't known.
    private double RoomAt(ReadOnlySpan<Other> others, double2 at)
    {
        var room = _ground.RoomAt(at);
        foreach (ref readonly var other in others)
        {
            if (Flat.Dot(other.Way, other.Way) == 0)
            {
                // They come on until they have stopped too, so each leaves the other that much.
                var stops = other.Speed * other.Speed / (2 * Plan.Push);
                var way = other.Place - at;
                room = Math.Min(room, Math.Sqrt(Flat.Dot(way, way)) - other.Radius - stops);
            }
        }

        return room;
    }

    // How far a place is from somebody and from the stretch they still come on along.
    private double RoomBefore(in Other other, double2 at)
    {
        var way = other.Place - at;
        way += other.Way * Math.Clamp(-Flat.Dot(way, other.Way), 0, other.Speed * other.Speed / (2 * Plan.Push));
        return Math.Sqrt(Flat.Dot(way, way)) - other.Radius;
    }

    private static double2 TurnAt(int i)
    {
        var angle = (i + 1) / 2 * (i % 2 == 0 ? 1 : -1) * (Math.PI / (Ways / 2));
        return new double2(DetMath.Cos(angle), DetMath.Sin(angle));
    }
}
