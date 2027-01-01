using System.Collections.Immutable;
using Brutal.Numerics;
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

    /// <summary>The name of the habit one has while it catches up. Null is the fastest of those with a <see cref="Habit.Weight"/>.</summary>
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

    /// <summary>What frightens them, and how. Nothing by default.</summary>
    public ImmutableArray<Shyness> Shy { get; init; } = [];

    /// <summary>Which number something that frightens has, for <see cref="Frightening.Kind"/>. Look it up once, not each Tick.</summary>
    /// <param name="of">What it is called in <see cref="Shyness.Of"/>.</param>
    /// <exception cref="ArgumentException">Nothing of that name frightens them.</exception>
    public int KindOf(string of)
    {
        for (var i = 0; i < Shy.Length; i++)
        {
            if (Shy[i].Of == of)
            {
                return i;
            }
        }

        throw new ArgumentException($"The herd isn't shy of '{of}'. It is of: {string.Join(", ", Shy.Select(static shy => $"'{shy.Of}'"))}.", nameof(of));
    }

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

/// <summary>How the members of a <see cref="Herd"/> shy from one kind of thing: they stop and look, walk off, flee. Distances are in metres; one of 0 never comes to it.</summary>
/// <param name="Of">What it is called, such as "player" or "dog". The game says each Tick who of them is where (<see cref="Frightening"/>).</param>
/// <example>
/// <code>
/// // As in a park. A wild herd has other numbers, and sheep before a dog only flee.
/// new Shyness("player") { Notices = 25, Noticing = "look up", Leaves = 15, Leaving = "walk on", Flees = 8, Fleeing = "run", Fast = 2.2, FleesFromFast = 20, Safe = 35 }
/// </code>
/// </example>
public sealed record Shyness(string Of)
{
    /// <summary>Nearer than this it stops what it does for the habit <see cref="Noticing"/>, until it is calm again. Whoever then stays where they are is no news any more; two metres nearer is.</summary>
    public double Notices { get; init; }

    /// <summary>The name of the habit of one that has noticed something, and of one that looks back after it left.</summary>
    public string? Noticing { get; init; }

    /// <summary>Nearer than this it goes away.</summary>
    public double Leaves { get; init; }

    /// <summary>The name of the habit with which it does.</summary>
    public string? Leaving { get; init; }

    /// <summary>Nearer than this it flees.</summary>
    public double Flees { get; init; }

    /// <summary>The name of the habit with which it does.</summary>
    public string? Fleeing { get; init; }

    /// <summary>From this speed on, in m/s, something is fast.</summary>
    public double Fast { get; init; } = double.PositiveInfinity;

    /// <summary>Nearer than this it flees from something fast.</summary>
    public double FleesFromFast { get; init; }

    /// <summary>How far away one that flees stops.</summary>
    public double Safe { get; init; }

    /// <summary>How long it stands and looks before it is itself again, in seconds.</summary>
    public Between Calm { get; init; } = (5, 10);

    /// <summary>How long it takes to see what happens, in seconds. It also is how a fright runs through the herd, from neighbour to neighbour.</summary>
    public Between Reacts { get; init; } = (0.2, 1);
}

/// <summary>Something that may frighten a <see cref="Herd"/>, as it is in this Tick.</summary>
/// <param name="Kind">What it is, from <see cref="HerdPlan.KindOf"/>.</param>
/// <param name="Place">Where, on the ground's <see cref="FlatMap"/>.</param>
/// <param name="Speed">How fast it goes, in m/s.</param>
public readonly record struct Frightening(int Kind, double2 Place, double Speed);

/// <summary>How frightened a member of a <see cref="Herd"/> is.</summary>
public enum Fright
{
    /// <summary>Not at all.</summary>
    None,

    /// <summary>It has seen something, and looks.</summary>
    Notices,

    /// <summary>It goes away from something.</summary>
    Leaves,

    /// <summary>It flees.</summary>
    Flees,
}

/// <summary>Which way somebody faces who stands.</summary>
public enum Facing
{
    /// <summary>As they came.</summary>
    Ahead,

    /// <summary>The nearest of their neighbours, as people do who talk.</summary>
    Neighbour,
}
