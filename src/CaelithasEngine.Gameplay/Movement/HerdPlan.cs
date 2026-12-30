using System.Collections.Immutable;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Gameplay.Movement;

/// <summary>How the members of a <see cref="Herd"/> spend their time and how close they keep: data that a game sets.</summary>
/// <example>
/// <code>
/// var grazing = new HerdPlan
/// {
///     Near = 3,
///     Far = 10,
///     Habits =
///     [
///         new Habit("graze") { Seconds = (5, 12) },
///         new Habit("look up") { Seconds = (4, 10), Weight = 0.2 },
///         new Habit("walk on") { Seconds = (10, 30), Weight = 0.1, Pace = 0.8, Metres = (5, 12), Catching = 5 },
///     ],
/// };
/// </code>
/// </example>
public sealed record HerdPlan
{
    /// <summary>The most neighbours a member goes by.</summary>
    public const int MostNeighbours = 8;

    /// <summary>What its members do, one thing at a time. At least one of them moves on (<see cref="Habit.Pace"/>), or nobody could keep up.</summary>
    public required ImmutableArray<Habit> Habits { get; init; }

    /// <summary>The name of the habit one has while it catches up. Null is the one with the greatest <see cref="Habit.Pace"/>.</summary>
    public string? Following { get; init; }

    /// <summary>By how many of the nearest each one goes, 1 to <see cref="MostNeighbours"/>.</summary>
    public int Neighbours { get; init; } = 2;

    /// <summary>Nearer than this to another, in metres from middle to middle, it moves apart with the next thing it does.</summary>
    public double Near { get; init; } = 1.5;

    /// <summary>Farther than this from one of its <see cref="Neighbours"/>, in metres, it leaves what it does and goes after them.</summary>
    /// <remarks>It also says how far all of them spread: about half of this times the square root of how many they are, to either side of their middle.</remarks>
    public double Far { get; init; } = 10;

    /// <summary>How far they go from the place they belong to, in metres; without an end by default.</summary>
    public double Range { get; init; } = double.PositiveInfinity;

    /// <summary>Which habit has a name, as <see cref="HerdMember.Habit"/> counts them. Look it up once, not each Tick.</summary>
    /// <exception cref="ArgumentException">None has it.</exception>
    public int IndexOf(string habit)
    {
        for (var i = 0; i < Habits.Length; i++)
        {
            if (Habits[i].Name == habit)
            {
                return i;
            }
        }

        throw new ArgumentException($"The herd has no habit '{habit}'. It has: {string.Join(", ", Habits.Select(static has => $"'{has.Name}'"))}.", nameof(habit));
    }
}

/// <summary>One thing that the members of a <see cref="Herd"/> do for a while. What it looks like is up to who draws them.</summary>
/// <param name="Name">What it is called, for <see cref="HerdPlan.IndexOf"/>.</param>
public sealed record Habit(string Name)
{
    /// <summary>For how long, in seconds: each time another time between the two. One that moves on also ends once it has gone its <see cref="Metres"/>.</summary>
    public required Between Seconds { get; init; }

    /// <summary>How often it is chosen, against the others' weights.</summary>
    public double Weight { get; init; } = 1;

    /// <summary>How much more often, for each of its neighbours that does it already: at 2, three times as often with one, five times with two.</summary>
    public double Catching { get; init; }

    /// <summary>How fast it goes meanwhile, as a share of its walking speed; 0, the default, stands.</summary>
    public double Pace { get; init; }

    /// <summary>How far it goes, in metres, if it has a <see cref="Pace"/>.</summary>
    public Between Metres { get; init; }

    /// <summary>Which way it faces, if it stands.</summary>
    public Facing Facing { get; init; }
}

/// <summary>Which way somebody faces who stands.</summary>
public enum Facing
{
    /// <summary>As they came.</summary>
    Ahead,

    /// <summary>The nearest of their neighbours, as people do who talk.</summary>
    Neighbour,
}
