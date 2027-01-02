namespace CaelithasEngine.Animation;

/// <summary>How a body holds itself while it floats in a liquid, for a <see cref="SwimStance"/>.</summary>
/// <remarks>Lengths are shares of a leg's, but for <see cref="StrokeWay"/> and <see cref="FloatDepth"/>, and metres for a body without legs; angles are radians. So one plan fits a tall body and a short one. Data alone: any number of bodies may share one.</remarks>
/// <example>
/// <code>
/// // A person by two clips: a stroke that lies in the water, and treading water.
/// var person = new SwimPlan { Strokes = breaststroke, Treads = treading };
/// // In tar: higher up in it, never level, and every movement takes three times as long.
/// var inTar = person with { Strokes = null, Upright = 0.1f, Pace = 0.33, FloatDepth = 1.3f };
/// // A dog paddles by its own gait, its nose up.
/// var dog = SwimPlan.Paddling with { Pitch = 0.3f };
/// </code>
/// </example>
public sealed record SwimPlan
{
    /// <summary>A body without clips, such as a deer: it stays upright and paddles by the gait it is given, only its back, neck and head out of the liquid.</summary>
    public static SwimPlan Paddling { get; } = new() { Upright = 0.15f, Pitch = 0.17f };

    /// <summary>What the whole body does as it swims ahead, a loop of one stroke; lying level, if it does. Null for a body that stays upright and gets ahead as <see cref="Treads"/> has it.</summary>
    public Clip? Strokes { get; init; }

    /// <summary>What it does while it stays where it is, a loop. Null, together with <see cref="Strokes"/>, for a body whose pose is given, as by its gait.</summary>
    public Clip? Treads { get; init; }

    /// <summary>How far one stroke takes it at <see cref="LevelAt"/>, in metres. Slower ones are shorter, too.</summary>
    public float StrokeWay { get; init; } = 1.5f;

    /// <summary>How quickly it treads the liquid: 1 as the clip was made, less in a thick one. Strokes go by their way, and a gait as fast as whoever drives it says.</summary>
    public double Pace { get; init; } = 1;

    /// <summary>From which speed through the liquid on it begins to lie down for its strokes, in m/s.</summary>
    public double LevelFrom { get; init; } = 0.15;

    /// <summary>And from which on it lies level.</summary>
    public double LevelAt { get; init; } = 0.9;

    /// <summary>How deep the liquid has to be before it begins to lie down; level it is where that is half a leg deeper. Near a shore it comes upright again in time to stand.</summary>
    public float LiesFrom { get; init; } = 1.45f;

    /// <summary>How far its hips are below the surface as it lies there.</summary>
    public float Level { get; init; } = 0.12f;

    /// <summary>The same while it is upright.</summary>
    public float Upright { get; init; } = 0.45f;

    /// <summary>How deep the physics floats it at rest, in metres from its feet to the surface, such as <c>CharacterSettings.FloatDepth</c>: what is deeper than that has fallen in, and is drawn where its body is. Null for where its hips, as deep as
    /// <see cref="Upright"/> has them, are as high over its feet as while it stands: for a person by these numbers that is the 1.3 m a <c>Character</c> floats at by itself.</summary>
    public float? FloatDepth { get; init; }

    /// <summary>How far its head is tilted up out of the liquid, about its hips, beyond what the clips or the gait have: of who lies level, and of who paddles.</summary>
    public float Pitch { get; init; } = 0.12f;

    internal void Validate()
    {
        Check(StrokeWay, 0.001f, 1_000, nameof(StrokeWay));
        Check((float)LevelFrom, 0, float.MaxValue, nameof(LevelFrom));
        Check((float)LevelAt, (float)LevelFrom + 0.001f, float.MaxValue, nameof(LevelAt));
        Check((float)Pace, 0, 100, nameof(Pace));
        Check(LiesFrom, 0, 1_000, nameof(LiesFrom));
        Check(Level, -2, 2, nameof(Level));
        Check(Upright, -2, 2, nameof(Upright));
        Check(FloatDepth ?? 1, 0.001f, 1_000, nameof(FloatDepth));
        Check(Pitch, -1.5f, 1.5f, nameof(Pitch));
        if (Strokes is { IsLoop: false } || Treads is { IsLoop: false } || (Strokes is not null && Treads is null))
        {
            throw new ArgumentException($"{nameof(Strokes)} and {nameof(Treads)} go on for as long as somebody swims: both are loops, and who has the one needs the other.");
        }
    }

    private static void Check(float value, float least, float most, string name)
    {
        if (!(value >= least && value <= most))
        {
            throw new ArgumentOutOfRangeException(name, value, $"A plan's {name} is {least} to {most}.");
        }
    }
}
