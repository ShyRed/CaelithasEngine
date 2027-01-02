using System.Collections.Immutable;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Physics;

namespace CaelithasEngine.Gameplay.Movement;

/// <summary>The speeds a steered body is ridden, driven or pushed at, one of which somebody picks: a horse's walk, trot and canter, a cart's one.</summary>
/// <param name="Speeds">In m/s, the slowest first.</param>
public sealed record PacePlan(ImmutableArray<float> Speeds)
{
    /// <summary>How far to a side of where it faces the way may be before it slows down for the bend, in radians.</summary>
    public double Bends { get; init; } = 0.8;

    /// <summary>How far before it goes at its first pace.</summary>
    public double Turns { get; init; } = 2.2;

    /// <summary>How far a stick is tilted for the first pace, from 0 to 1; the others share what is left.</summary>
    public double Tilt { get; init; } = 0.15;
}

/// <summary>Turns what a player or an AI wants of a steered body, a way and a pace, into what a <see cref="LongBody"/> is told. Keys that are tapped, keys that are held and a stick all do.</summary>
/// <remarks>
/// It knows nobody who rides and nothing that is ridden. How quickly the body starts, stops and turns is the body's own (<see cref="LongBodySettings"/>), and so is its will. Owned by one thread; it allocates nothing.
/// </remarks>
/// <example>
/// <code>
/// var paces = new Paces(new PacePlan([1.5f, 3.3f, 4.5f]));
///
/// // Each Frame: a tap goes a pace up or down, and letting go of the way stops it.
/// if (input.Pressed(Faster)) { paces.Faster(); }
/// if (input.Pressed(Slower)) { paces.Slower(); }
/// horse.Input = paces.Steer(eyes.WayOf(input.Value(Move)), horse.Heading);
///
/// // With a key that is held instead:
/// paces.Pace = input.Held(Run) ? 3 : 1;
/// </code>
/// </example>
public sealed class Paces
{
    // How far a stick has to come back before it counts as the pace below, so that a hand that trembles doesn't change it.
    private const double Sticks = 0.05;

    private readonly PacePlan _plan;

    /// <summary>A body that stands.</summary>
    /// <param name="plan">Its paces.</param>
    /// <exception cref="ArgumentException">The plan has no pace, or one that isn't faster than the one before it, or a number out of its range.</exception>
    public Paces(PacePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Speeds.IsDefaultOrEmpty || !(plan.Turns > plan.Bends && plan.Bends >= 0) || !(plan.Tilt is > 0 and < 1))
        {
            throw new ArgumentException("A plan has one pace at least, bends before it turns, and a tilt between 0 and 1.", nameof(plan));
        }

        var before = 0f;
        foreach (var speed in plan.Speeds)
        {
            if (!(speed > before && float.IsFinite(speed)))
            {
                throw new ArgumentException($"Each pace is faster than the one before it, and the first than 0, not {speed} m/s after {before}.", nameof(plan));
            }

            before = speed;
        }

        _plan = plan;
    }

    /// <summary>Which pace is asked for, from 1; 0 for none, to stand. It is kept within the plan's.</summary>
    public int Pace { get; set => field = Math.Clamp(value, 0, _plan.Speeds.Length); }

    /// <summary>Whether it is to stand whatever it is told, while somebody gets on, say. It forgets its pace then.</summary>
    public bool Stands { get; set; }

    /// <summary>One pace faster. From standing it is the first.</summary>
    public void Faster() => Pace++;

    /// <summary>One pace slower, down to standing.</summary>
    public void Slower() => Pace--;

    /// <summary>Picks the pace by how far a stick is tilted.</summary>
    /// <param name="tilt">From 0 to 1.</param>
    public void TiltTo(double tilt)
    {
        var all = _plan.Speeds.Length;
        for (var pace = all; pace > 0; pace--)
        {
            // The last one begins a little before the stick's own end.
            var from = _plan.Tilt + ((0.97 - _plan.Tilt) * (pace - 1) / Math.Max(all - 0.7, 1));
            if (tilt >= from - (pace <= Pace ? Sticks : 0))
            {
                Pace = pace;
                return;
            }
        }

        Pace = 0;
    }

    /// <summary>What the body is told in this Frame.</summary>
    /// <param name="way">Which way it is to go, of any length; zero to stop, softly.</param>
    /// <param name="heading">Which way it faces.</param>
    [HotPath]
    public LongBodyInput Steer(double3 way, double3 heading)
    {
        if (Stands || !(way.Length() > 1e-3))
        {
            Pace = 0;
            return new LongBodyInput { Way = heading };
        }

        Pace = Math.Max(Pace, 1);
        var off = Math.Acos(Math.Clamp(double3.Dot(way, heading) / (way.Length() * heading.Length()), -1, 1));
        var slows = Math.Clamp((off - _plan.Bends) / (_plan.Turns - _plan.Bends), 0, 1);
        var (first, speed) = (_plan.Speeds[0], _plan.Speeds[Pace - 1]);
        return new LongBodyInput { Way = way, Speed = (float)(speed + ((first - speed) * slows)) };
    }
}
