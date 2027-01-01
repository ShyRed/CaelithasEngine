using System.Collections.Immutable;
using Arch.Core;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Entities;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Grass;

namespace CaelithasKingdoms;

/// <summary>A walker in the World, of stone, a hind or a horse: which one it is, where it stands on the home body and how it goes.</summary>
/// <param name="Id">Its number, which is also its place in <see cref="WalkerRules.Bodies"/>.</param>
/// <param name="Direction">Where it is: a unit direction from the body's centre, in the body-fixed frame.</param>
/// <param name="Heading">Which way it faces, at right angles to <paramref name="Direction"/>.</param>
/// <param name="Speed">In m/s along its heading.</param>
/// <param name="TurnRate">In radians a second, to the left above 0.</param>
[Component]
public partial record struct Walker(int Id, double3 Direction, double3 Heading, double Speed, double TurnRate);

/// <summary>What a client is told of a walker each Tick: movement state, no pose.</summary>
/// <param name="Walker">The walker.</param>
/// <param name="Age">How long the walkers have gone, in seconds: it stands still while they are held.</param>
/// <param name="LookAt">What it looks at, from the body's centre; meaningless unless <paramref name="Looks"/>.</param>
/// <param name="Looks">Whether it looks at something.</param>
/// <param name="Habit">What it does, as a place in its herd's <see cref="CaelithasEngine.Gameplay.Movement.HerdPlan.Habits"/>; 0 for one in no herd.</param>
public readonly record struct WalkerState(Walker Walker, double Age, double3 LookAt, bool Looks, byte Habit)
{
    /// <summary>The walker between two Ticks: at <paramref name="part"/> 0.5 it is half way.</summary>
    /// <remarks>For the picture only: its direction and heading are blended straight, so they are a hair short of a unit long.</remarks>
    [HotPath]
    public static WalkerState Between(in WalkerState from, in WalkerState to, double part)
    {
        var (a, b) = (from.Walker, to.Walker);
        return new WalkerState(
            new Walker(
                b.Id,
                a.Direction + ((b.Direction - a.Direction) * part),
                a.Heading + ((b.Heading - a.Heading) * part),
                double.Lerp(a.Speed, b.Speed, part),
                double.Lerp(a.TurnRate, b.TurnRate, part)),
            double.Lerp(from.Age, to.Age, part),
            from.Looks ? from.LookAt + ((to.LookAt - from.LookAt) * part) : to.LookAt,
            to.Looks,
            to.Habit);
    }
}

/// <summary>What the Authority is told of the player each Frame.</summary>
/// <param name="Place">The player's feet, from the home body's centre, in the body-fixed frame.</param>
/// <param name="Morning">Which morning is on, counted from 1, or 0 in the main menu. The walkers begin anew with each, and tell of
/// it by their snapshots' epoch.</param>
/// <param name="IsHeld">Whether time stands still for them: paused, on another world, or a run that settles.</param>
/// <param name="Scare">Something else that the animals shy from or look up at instead of the player, from the home body's centre: for a run that looks at them from the side. All 0 is nothing.</param>
public readonly record struct PlayerState(double3 Place, int Morning, bool IsHeld, double3 Scare = default);

/// <summary>Something that stands on the ground and is gone round.</summary>
/// <param name="Direction">Where it stands: a unit direction from the body's centre.</param>
/// <param name="Radius">How far it reaches around that, in metres.</param>
public readonly record struct Obstacle(double3 Direction, double Radius);

/// <summary>What the rules and the drawing need of a walker's body, whatever it is made of.</summary>
/// <param name="Seed">Its own Seed, which also draws its goals.</param>
/// <param name="Skeleton">Its bones and legs.</param>
/// <param name="Gait">How it walks, and how fast.</param>
/// <param name="Physics">What others run into.</param>
/// <param name="Radius">The room it takes, in metres.</param>
public sealed record WalkerBody(Seed Seed, Skeleton Skeleton, Gait Gait, PhysicsDescription Physics, double Radius)
{
    /// <summary>Its stones, if it is a Stone Walker.</summary>
    public StoneWalker? Stone { get; init; }

    /// <summary>Its faster gaits, for the picture; none for stone.</summary>
    public ImmutableArray<Gait> Faster { get; init; } = [];

    /// <summary>What it is made from, if it is an animal.</summary>
    public AnimalRecipe? Animal { get; init; }

    /// <summary>That animal, whose bones are this body's: what they are called, and what of it hangs loose.</summary>
    public Animal? Made { get; init; }

    /// <summary>A body of loose stones.</summary>
    public static WalkerBody Of(in StoneWalkerRecipe recipe, in GenContext context)
    {
        var walker = new StoneWalkerGenerator().Generate(recipe, context);
        return new WalkerBody(recipe.Seed, walker.Skeleton, walker.Gait, walker.Physics, walker.Radius) { Stone = walker };
    }

    /// <summary>An animal's. From nose to tail a deer is 1.6 times as long as it is high, and it turns about its middle.</summary>
    public static WalkerBody Of(in AnimalRecipe recipe, in GenContext context)
    {
        var animal = new AnimalGenerator().Generate(recipe, context);
        return new WalkerBody(recipe.Seed, animal.Skeleton, animal.Gait, animal.Physics, 0.8 * animal.Height) { Faster = animal.Faster, Animal = recipe, Made = animal };
    }
}

/// <summary>Where a herd belongs.</summary>
/// <param name="Bearing">Which way from the start, in degrees from north over east.</param>
/// <param name="Metres">How far that way.</param>
/// <param name="Within">How far from there they go, in metres.</param>
public readonly record struct HindPlace(double Bearing, double Metres, double Within = 20)
{
    /// <summary>In the open meadow, where the grass is short.</summary>
    public static HindPlace Usual { get; } = new(165, 24);

    /// <summary>Where the horse grazes: in sight of the tower, and some 40 m from the one that waits there.</summary>
    public static HindPlace Horses { get; } = new(25, 44, 11);
}

/// <summary>The walkers' rules, shared by all who host them: who they are and where they begin.</summary>
public sealed class WalkerRules
{
    /// <summary>The most Stone Walkers: each of their stones is an instance of its own, which costs the main thread.</summary>
    public const int Most = 10;

    /// <summary>The most hinds.</summary>
    public const int MostHinds = 12;

    /// <summary>The most horses.</summary>
    public const int MostHorses = 4;

    /// <summary>The rules for <paramref name="count"/> Stone Walkers and <paramref name="hinds"/> red deer hinds and <paramref name="horses"/> horses on a morning's home body, with its field wall and tower or without. The tower stands past their reach.</summary>
    /// <exception cref="ArgumentOutOfRangeException">There is none, or more than <see cref="Most"/> of stone, <see cref="MostHinds"/> hinds or <see cref="MostHorses"/> horses.</exception>
    public WalkerRules(DawnWorld world, int count, bool hasStructures = false, bool stopsForPlayer = true, int hinds = 0, HindPlace? hindsAt = null, bool keepsTogether = false, int horses = 0, HindPlace? horsesAt = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfNegative(hinds);
        ArgumentOutOfRangeException.ThrowIfNegative(horses);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(horses, MostHorses);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count + hinds + horses, nameof(count));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Most);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hinds, MostHinds);
        (World, StopsForPlayer, KeepsTogether, HindsAt, HorsesAt) = (world, stopsForPlayer, keepsTogether, hindsAt ?? HindPlace.Usual, horsesAt ?? HindPlace.Horses);
        (StoneCount, HindCount, HorseCount) = (count, hinds, horses);
        Wall = hasStructures ? HomeWall.Sample.On(world.Ground, world.Point * (1 / world.Point.Length())).Strips : [];
        Obstacles = [new Obstacle(world.ModelDirection, 0.6)];
        var seed = Seed.From(61);
        var context = new GenContext(new GenScratch(0));
        Bodies = [.. Enumerable.Range(0, count + hinds + horses).Select(i => i < count
            ? WalkerBody.Of(StoneWalkerRecipe.From((i % 3) switch { 0 => 4, 1 => 2, _ => 6 }, seed.At((ulong)i)), context)
            : i < count + hinds ? WalkerBody.Of(AnimalRecipe.From(AnimalPlan.RedDeerHind, height: 1.05f, seed.At((ulong)i)), context)

            // All of one body, but each with a mind of its own.
            : WalkerBody.Of(HomeHorse.Grazing, context) with { Seed = seed.At((ulong)i) })];
        Walkers = new Snapshots<WalkerState>(count + hinds + horses);
        Player = new Snapshots<PlayerState>(1);
    }

    /// <summary>The morning's world, whose ground they walk on.</summary>
    public DawnWorld World { get; }

    /// <summary>The ground under the field wall, which they go round; empty without one.</summary>
    public ImmutableArray<GrassStrip> Wall { get; }

    /// <summary>What else they go round: the model before the start, 1.2 m tall and less than that wide.</summary>
    public ImmutableArray<Obstacle> Obstacles { get; }

    /// <summary>Whether they go round the player and stop before them. If not, they walk on, and push whoever stands in their way and has a
    /// body.</summary>
    public bool StopsForPlayer { get; }

    /// <summary>Whether the stone walkers are a herd (<see cref="WalkerHerds.Company"/>), and not each on its own.</summary>
    public bool KeepsTogether { get; }

    /// <summary>Where the hinds belong. They are a herd in any case (<see cref="WalkerHerds.Hinds"/>).</summary>
    public HindPlace HindsAt { get; }

    /// <summary>Where the horses belong: a herd too (<see cref="WalkerHerds.Horses"/>), even if it is one.</summary>
    public HindPlace HorsesAt { get; }

    /// <summary>How many of the <see cref="Bodies"/> are of stone.</summary>
    public int StoneCount { get; }

    /// <summary>How many are hinds.</summary>
    public int HindCount { get; }

    /// <summary>How many are horses.</summary>
    public int HorseCount { get; }

    /// <summary>Whether one of the <see cref="Bodies"/> is a horse.</summary>
    /// <param name="id">Its number.</param>
    public bool IsHorse(int id) => id >= StoneCount + HindCount;

    /// <summary>The walkers' bodies: first those of stone, then the hinds, then the horses.</summary>
    public ImmutableArray<WalkerBody> Bodies { get; }

    /// <summary>From the Authority to the client.</summary>
    public Snapshots<WalkerState> Walkers { get; }

    /// <summary>From the client to the Authority.</summary>
    public Snapshots<PlayerState> Player { get; }
}
