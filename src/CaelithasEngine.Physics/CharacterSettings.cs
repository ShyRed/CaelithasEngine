using Brutal.Numerics;

namespace CaelithasEngine.Physics;

/// <summary>A Character's size and what it can do. The defaults are a grown person's.</summary>
/// <remarks>Rules of a game aren't here: what a fall does (<see cref="Character.LandingSpeed"/> says how hard it was), or who
/// gets slower uphill or under a load (a shorter <see cref="CharacterInput.Move"/>).</remarks>
/// <example>
/// <code>
/// var child = new CharacterSettings { Height = 1.2f, Radius = 0.22f, StepHeight = 0.3f, WalkSpeed = 1.1f };
/// player.Settings = player.Settings with { RunSpeed = 6 };    // at any time, but for the size
/// </code>
/// </example>
public sealed record CharacterSettings
{
    /// <summary>From the feet to the top of the head, in metres.</summary>
    public float Height { get; init; } = 1.8f;

    /// <summary>Half its width, in metres: it is an upright capsule.</summary>
    public float Radius { get; init; } = 0.3f;

    /// <summary>The steepest ground it stands on, in radians: 45° at first. On steeper ground it slides.</summary>
    public float MaxSlope { get; init; } = MathF.PI / 4;

    /// <summary>The highest step it takes without a jump, in metres; 0 for none.</summary>
    public float StepHeight { get; init; } = 0.4f;

    /// <summary>How high it jumps under 9.81 m/s², in metres; 0 for not at all. The same leap goes higher where less
    /// pulls.</summary>
    public float JumpHeight { get; init; } = 0.4f;

    /// <summary>Its speed along the ground, in m/s.</summary>
    public float WalkSpeed { get; init; } = 1.4f;

    /// <summary>The same with <see cref="CharacterInput.Run"/>.</summary>
    public float RunSpeed { get; init; } = 3.5f;

    /// <summary>Its speed afloat, against still liquid, in m/s.</summary>
    public float SwimSpeed { get; init; } = 1;

    /// <summary>How fast it gets to a speed and back to rest on the ground, in m/s².</summary>
    public float Acceleration { get; init; } = 12;

    /// <summary>How much of <see cref="Acceleration"/> it has in the air: 0 for none, 1 for all.</summary>
    public float AirControl { get; init; } = 0.2f;

    /// <summary>How rough steep ground is to slide on: 0 is ice. A slope slows a slide by this times its share of the pull.</summary>
    public float SlideFriction { get; init; } = 0.4f;

    /// <summary>Times the hold that slippery ground gives it (<see cref="GroundFriction"/>): 1 for boots, some 5 for spikes, less than 1 for bare soles or a
    /// clumsy one. Infinite for who never slips.</summary>
    public float Grip { get; init; } = 1;

    /// <summary>The depth from which on it floats, in metres over its feet; 0.72 of its height when null. Infinite for
    /// somebody who walks on the bottom.</summary>
    public float? FloatDepth { get; init; }

    /// <summary>How much of its speed wading takes, 0 to 1. All of that from half of <see cref="FloatDepth"/> on, nothing up
    /// to the ankles.</summary>
    public float WadeSlowdown { get; init; } = 0.5f;

    /// <summary>How much of a liquid's flow carries it along when it floats: 0 for not at all, 1 for all of it.</summary>
    public float Drift { get; init; } = 1;

    /// <summary>The layers that stop it.</summary>
    public LayerMask CollidesWith { get; init; } = Layers.Default;

    internal float DepthToFloat => FloatDepth ?? 0.72f * Height;

    internal void Validate()
    {
        Check(Radius, 0.01f, 100, nameof(Radius));
        Check(Height, 2 * Radius, 1_000, nameof(Height));
        Check(MaxSlope, 0, 1.55f, nameof(MaxSlope));
        Check(StepHeight, 0, Height, nameof(StepHeight));
        Check(JumpHeight, 0, 1_000, nameof(JumpHeight));
        Check(WalkSpeed, 0, 1_000, nameof(WalkSpeed));
        Check(RunSpeed, 0, 1_000, nameof(RunSpeed));
        Check(SwimSpeed, 0, 1_000, nameof(SwimSpeed));
        Check(Acceleration, 0.01f, 100_000, nameof(Acceleration));
        Check(AirControl, 0, 1, nameof(AirControl));
        Check(SlideFriction, 0, 100, nameof(SlideFriction));
        Check(Grip, 0.01f, float.PositiveInfinity, nameof(Grip));
        Check(DepthToFloat, 0.001f, float.PositiveInfinity, nameof(FloatDepth));
        Check(WadeSlowdown, 0, 1, nameof(WadeSlowdown));
        Check(Drift, 0, 1, nameof(Drift));
    }

    private static void Check(float value, float least, float most, string name)
    {
        if (!(value >= least && value <= most))
        {
            throw new ArgumentOutOfRangeException(name, value, $"A Character's {name} is {least} to {most}.");
        }
    }
}

/// <summary>What a Character wants from now on, until it is told something else.</summary>
public readonly record struct CharacterInput
{
    /// <summary>Which way, in the scene's frame. Only the part along the ground counts. A length of 1 is all of its speed, and
    /// less is slower.</summary>
    public double3 Move { get; init; }

    /// <summary>Whether it runs.</summary>
    public bool Run { get; init; }

    /// <summary>Whether it jumps. Set it when the key goes down: it is kept for a tenth of a second, so that a press just before
    /// landing counts and none is lost between two steps.</summary>
    public bool Jump { get; init; }
}

/// <summary>What a Character is held up by.</summary>
public enum Footing
{
    /// <summary>Ground it can stand on.</summary>
    Ground,

    /// <summary>Ground too steep to stand on: it slides.</summary>
    Steep,

    /// <summary>Nothing.</summary>
    Air,

    /// <summary>A liquid it floats in.</summary>
    Liquid,

    /// <summary>The scene, as the ground below isn't made yet: it stays where it is
    /// (<see cref="GroundColliders.StateAt"/>).</summary>
    Waiting,
}
