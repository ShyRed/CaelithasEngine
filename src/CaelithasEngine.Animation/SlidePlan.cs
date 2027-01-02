namespace CaelithasEngine.Animation;

/// <summary>How a body holds itself while its feet slide, for a <see cref="SlideStance"/>: down a slope too steep to stand on, or over ice.</summary>
/// <remarks>Lengths are shares of a leg's, and angles are radians, so that one plan fits a tall body and a short one. Data alone: any number of bodies may share one.</remarks>
/// <example>
/// <code>
/// // A dog: straight ahead, all paws far apart, haunches low.
/// var dog = SlidePlan.OnFourLegs with { Crouch = 0.3f };
/// // Somebody who has done it all their life: nearly upright, and only once it gets fast.
/// var guide = SlidePlan.OnTwoLegs with { Crouch = 0.12f, Back = 0.1f, FullFrom = 5, Arms = null };
/// </code>
/// </example>
public sealed record SlidePlan
{
    /// <summary>A body built like a person: one side ahead, knees bent, leaning back against the slide. Its arms hang, until <see cref="Arms"/> says more.</summary>
    public static SlidePlan OnTwoLegs { get; } = new();

    /// <summary>A body on four legs or more: it faces the way it slides, its legs stand braced ahead and behind, and its haunches are low.</summary>
    public static SlidePlan OnFourLegs { get; } = new() { Turned = 0, Crouch = 0.15f, Apart = 0.15f, Follows = 1, Back = 0.08f, Sits = 0.05f, FootOut = 0, Sways = 0.015f };

    /// <summary>How far it turns to one side of the way it slides, 0 to face it. To which side goes by where it faced before.</summary>
    public float Turned { get; init; } = 1.05f;

    /// <summary>How far its hips come down, as a share of its legs' length.</summary>
    public float Crouch { get; init; } = 0.3f;

    /// <summary>How far the feet ahead and those behind stand from where they stand at rest, along the slide.</summary>
    public float Apart { get; init; } = 0.32f;

    /// <summary>How much of the slope its trunk tilts with: 0 upright, 1 square to the ground.</summary>
    public float Follows { get; init; } = 0.2f;

    /// <summary>How far its trunk leans back from there, against the slide.</summary>
    public float Back { get; init; } = 0.38f;

    /// <summary>How far its hips stay behind its feet.</summary>
    public float Sits { get; init; } = 0.2f;

    /// <summary>How far the foot that goes first turns towards the slide, as a share of the way there.</summary>
    public float FootOut { get; init; } = 0.5f;

    /// <summary>How far the trunk sways to keep its balance. Arms sway with it.</summary>
    public float Sways { get; init; } = 0.03f;

    /// <summary>How fast it slides once all of this holds, in m/s. Slower it is as much less.</summary>
    public double FullFrom { get; init; } = 2.5;

    /// <summary>How back, head and arms are held: with its right side ahead at the clip's beginning, straight ahead in the middle and with its left side ahead at the end. Null for a body that holds them as at rest. Legs and hips in it count for nothing.</summary>
    public Clip? Arms { get; init; }

    internal void Validate()
    {
        Check(Turned, 0, MathF.PI, nameof(Turned));
        Check(Crouch, 0, 0.7f, nameof(Crouch));
        Check(Apart, 0, 0.8f, nameof(Apart));
        Check(Follows, 0, 1, nameof(Follows));
        Check(Back, -1, 1, nameof(Back));
        Check(Sits, -0.5f, 0.5f, nameof(Sits));
        Check(FootOut, 0, 1, nameof(FootOut));
        Check(Sways, 0, 0.5f, nameof(Sways));
        Check((float)FullFrom, 0.01f, float.MaxValue, nameof(FullFrom));
    }

    private static void Check(float value, float least, float most, string name)
    {
        if (!(value >= least && value <= most))
        {
            throw new ArgumentOutOfRangeException(name, value, $"A plan's {name} is {least} to {most}.");
        }
    }
}
