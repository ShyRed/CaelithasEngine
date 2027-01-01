using Brutal.Numerics;

namespace CaelithasEngine.Physics;

/// <summary>A Long Body's size, how it is steered and what it can cross. The defaults are a riding horse's, without a will of its own.</summary>
/// <remarks>Its own origin is on the ground in the middle between its fore and its hind feet. Rules of a game aren't here, and neither are a horse's gaits: how fast
/// it goes is told anew at any time (<see cref="LongBodyInput.Speed"/>).</remarks>
/// <example>
/// <code>
/// var cart = new LongBodySettings { Length = 2.6f, Radius = 0.6f, Height = 1.1f, StepHeight = 0.2f, Pivot = -0.4f, BackSpeed = 1 };    // turns about its axle
/// var horse = new LongBodySettings { Will = 0.6f };                                                                                 // goes round a tree by itself
/// </code>
/// </example>
public sealed record LongBodySettings
{
    /// <summary>From end to end, in metres.</summary>
    public float Length { get; init; } = 2.3f;

    /// <summary>Half its width, in metres. Its ends are round, seen from above.</summary>
    public float Radius { get; init; } = 0.35f;

    /// <summary>From the ground to its top, in metres.</summary>
    public float Height { get; init; } = 1.6f;

    /// <summary>How far its middle is ahead of the middle between its feet, in metres: a horse's head reaches farther out than its rump.</summary>
    public float Ahead { get; init; } = 0.2f;

    /// <summary>How far its fore feet or wheels are from its hind ones, in metres. The ground under both gives its tilt.</summary>
    public float Stance { get; init; } = 1;

    /// <summary>What is lower than this passes below it, in metres: it begins that high above the ground.</summary>
    public float StepHeight { get; init; } = 0.4f;

    /// <summary>How steeply its underside rises beyond its feet, in radians: 45° at first, as a horse's chest and head do, so that its nose clears a slope that
    /// begins before it. Its front then reaches over what is low. 0 is flat to the ends.</summary>
    public float Rake { get; init; } = MathF.PI / 4;

    /// <summary>What it turns about, in metres ahead of its origin: 0 is the middle, below 0 is nearer to its hind end, such as a cart's axle.</summary>
    public float Pivot { get; init; }

    /// <summary>The fastest it goes whatever it is told, in m/s.</summary>
    public float TopSpeed { get; init; } = 4.5f;

    /// <summary>The fastest it backs off, in m/s; 0 for not at all.</summary>
    public float BackSpeed { get; init; } = 0.8f;

    /// <summary>How quickly it gains speed, in m/s².</summary>
    public float Acceleration { get; init; } = 1.5f;

    /// <summary>How quickly it loses speed, in m/s². It never stops at once unless something stops it.</summary>
    public float Braking { get; init; } = 2.5f;

    /// <summary>How fast it turns where it stands, in radians a second; 0 for what must roll to turn.</summary>
    public float SpotTurn { get; init; } = 0.6f;

    /// <summary>How quickly it begins and ends a turn, in radians a second squared.</summary>
    public float TurnAcceleration { get; init; } = 2;

    /// <summary>The radius of its tightest bend, in metres, while it is slow enough for <see cref="SideGrip"/>.</summary>
    public float LeastBend { get; init; } = 2.5f;

    /// <summary>The most it is pushed sideways in a bend, in m/s²: a bend's radius is at least the speed's square over this. 2.9 gives 7 m at 4.5 m/s.</summary>
    public float SideGrip { get; init; } = 2.9f;

    /// <summary>Times the hold that slippery ground gives its feet or wheels (<see cref="GroundFriction"/>): 1 as for boots, some 4 for a horse with studs, less for iron
    /// wheels. Infinite for what never slips. Where the ground holds less than <see cref="Acceleration"/>, <see cref="Braking"/> or <see cref="SideGrip"/> asks, it has only that.</summary>
    public float Grip { get; init; } = 1;

    /// <summary>How fast what it rubs along may push it aside, in m/s. It never goes sideways by itself. With 0 it can't turn away from a wall it stands along.</summary>
    public float Give { get; init; } = 0.3f;

    /// <summary>From how steep ground on it gets slower, in radians: 15° at first.</summary>
    public float SlowSlope { get; init; } = MathF.PI / 12;

    /// <summary>The steepest ground it goes onto, in radians, in any direction: 30° at first. A ledge between its fore and hind feet counts as such ground.</summary>
    public float MaxSlope { get; init; } = MathF.PI / 6;

    /// <summary>The share of its speed that is left at <see cref="MaxSlope"/>.</summary>
    public float SteepPace { get; init; } = 0.35f;

    /// <summary>The deepest liquid it wades in, in metres over its feet: to the belly. Infinite for what doesn't care.</summary>
    public float WadeDepth { get; init; } = 0.8f;

    /// <summary>The share of its speed that is left at <see cref="WadeDepth"/>.</summary>
    public float WadePace { get; init; } = 0.5f;

    /// <summary>How much will of its own it has, 0 to 1: the share of a right angle by which it leaves the way it is told, to get round something. With any will it
    /// also brakes in time before what it can't cross. With 0 it looks at nothing: it goes on until something stops it.</summary>
    public float Will { get; init; }

    /// <summary>The room it leaves beside what it goes round by itself, in metres.</summary>
    public float Gap { get; init; } = 0.25f;

    /// <summary>The layers that stop it and carry it.</summary>
    public LayerMask CollidesWith { get; init; } = Layers.Default;

    // What can't change while it is in a scene.
    internal bool HasShapeOf(LongBodySettings other) =>
        (Length, Radius, Height, Ahead, Stance, StepHeight, Rake) == (other.Length, other.Radius, other.Height, other.Ahead, other.Stance, other.StepHeight, other.Rake);

    internal void Validate()
    {
        Check(Radius, 0.05f, 100, nameof(Radius));
        Check(Length, 2 * Radius, 1_000, nameof(Length));
        Check(StepHeight, 0, 100, nameof(StepHeight));
        Check(Height, StepHeight + 0.1f, 1_000, nameof(Height));
        Check(Ahead, -Length / 2, Length / 2, nameof(Ahead));
        Check(Stance, 0.05f, Length, nameof(Stance));
        Check(Rake, 0, 1.4f, nameof(Rake));
        Check(Pivot, -Length, Length, nameof(Pivot));
        Check(TopSpeed, 0, 100, nameof(TopSpeed));
        Check(BackSpeed, 0, 100, nameof(BackSpeed));
        Check(Acceleration, 0.01f, 100_000, nameof(Acceleration));
        Check(Braking, 0.01f, 100_000, nameof(Braking));
        Check(SpotTurn, 0, 100, nameof(SpotTurn));
        Check(TurnAcceleration, 0.01f, 100_000, nameof(TurnAcceleration));
        Check(LeastBend, 0.01f, 10_000, nameof(LeastBend));
        Check(SideGrip, 0.01f, 1_000, nameof(SideGrip));
        Check(Grip, 0.01f, float.PositiveInfinity, nameof(Grip));
        Check(Give, 0, 100, nameof(Give));
        Check(MaxSlope, 0.01f, 1.2f, nameof(MaxSlope));
        Check(SlowSlope, 0, MaxSlope, nameof(SlowSlope));
        Check(SteepPace, 0.01f, 1, nameof(SteepPace));
        Check(WadeDepth, 0, float.PositiveInfinity, nameof(WadeDepth));
        Check(WadePace, 0.01f, 1, nameof(WadePace));
        Check(Will, 0, 1, nameof(Will));
        Check(Gap, 0, 100, nameof(Gap));
    }

    private static void Check(float value, float least, float most, string name)
    {
        if (!(value >= least && value <= most))
        {
            throw new ArgumentOutOfRangeException(name, value, $"A Long Body's {name} is {least} to {most}.");
        }
    }
}

/// <summary>What a Long Body is told from now on, until it is told something else: a rider's word, or whoever pushes a cart.</summary>
public readonly record struct LongBodyInput
{
    /// <summary>Which way to go, in the scene's frame, of any length. Only the part along the ground counts. Zero is the way it faces.</summary>
    /// <remarks>It turns there as fast as its speed allows. Backing off, this is where its front is to point.</remarks>
    public double3 Way { get; init; }

    /// <summary>How fast, in m/s: 0 to stand, and only turn, and below 0 to back off.</summary>
    public float Speed { get; init; }
}
