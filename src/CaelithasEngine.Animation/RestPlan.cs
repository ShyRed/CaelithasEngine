using System.Collections.Immutable;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Animation;

/// <summary>What a body does by itself now and then while it has nothing better to do: an ear that turns, a flick of the tail, a hand through the hair.</summary>
/// <remarks>Data alone: any thread may read it, and any number of <see cref="RestMovements"/> may be made of one.</remarks>
/// <example>
/// <code>
/// // A dog's tail that wags for a while every ten seconds or so, and a head it holds to one side for a few seconds, more seldom.
/// var rest = new RestPlan
/// {
///     Movements =
///     [
///         new RestMovement(["tail"], [wag, wagLonger], Every: (6, 15)),
///         new RestMovement(["head"], [tiltLeft, tiltRight], Every: (20, 60)) { Hold = (1.5, 4) },
///     ],
/// };
/// </code>
/// </example>
public sealed record RestPlan
{
    /// <summary>The movements. Each comes and goes by itself, so two may be under way at once; where they share a bone the later one goes over
    /// the earlier. One whose bones the body doesn't have is left out.</summary>
    public required ImmutableArray<RestMovement> Movements { get; init; }

    /// <summary>How it breathes; null, the default, for one that doesn't.</summary>
    public RestBreath? Breath { get; init; }

    /// <summary>How it shifts its weight from leg to leg; null, the default, for one that stands on all of them alike. For legs of two bones.</summary>
    public RestWeight? Weight { get; init; }
}

/// <summary>How a body breathes: its chest comes up and forward and goes back, and head and hands stay where they are.</summary>
/// <remarks>Lengths are a grown person's; a body with longer or shorter legs moves in proportion. Where the numbers come from: docs/design/standing.md.</remarks>
public sealed record RestBreath
{
    /// <summary>How often in a minute. A person at rest does it about 15 times.</summary>
    public float Rate { get; init; } = 15;

    /// <summary>How far the chest goes, in metres: 3 to 5 mm at rest, more out of breath.</summary>
    public float Rise { get; init; } = 0.004f;
}

/// <summary>How a body that stands shifts its weight: the hips go to one side and tilt, the leg there carries and is straight, the other one bends, and the back leans against it. The feet stay, and it stands upright.</summary>
/// <remarks>Lengths are a grown person's; a body with longer or shorter legs moves in proportion. Where the numbers come from: docs/design/standing.md.</remarks>
public sealed record RestWeight
{
    /// <summary>How long it stays on one side, in seconds.</summary>
    public Between Every { get; init; } = (18, 50);

    /// <summary>How far the hips go to that side at most, in metres.</summary>
    public float Aside { get; init; } = 0.032f;

    /// <summary>How far they tilt with it, in radians: down on the side that rests.</summary>
    public float Tilt { get; init; } = 0.055f;

    /// <summary>
    /// How else the feet stand than the gait leaves them: metres further to either side, metres that the left one is ahead of the right, and radians that the toes point outwards. None by
    /// default. Only for a body that never walks: another one's feet would slide into it.
    /// </summary>
    public (float Apart, float Ahead, float Outwards) Feet { get; init; }
}

/// <summary>One movement of a <see cref="RestPlan"/>: some bones that make one of a few clips now and then.</summary>
/// <param name="Bones">The bones it may move, with all that hangs on them, by name; never the body itself or its legs.</param>
/// <param name="Clips">The ways it goes, one of which is drawn each time. One in the list twice comes twice as often. Loops aren't meant for this.</param>
/// <param name="Every">How long it is still between one time and the next, in seconds.</param>
public sealed record RestMovement(ImmutableArray<string> Bones, ImmutableArray<Clip> Clips, Between Every)
{
    /// <summary>How long it stays as the clip's end has it, in seconds. 0, the default, for a clip that comes back by itself.</summary>
    public Between Hold { get; init; } = 0;

    /// <summary>How long it takes from there to where the pose has it, in seconds.</summary>
    public float Back { get; init; } = 0.5f;
}
