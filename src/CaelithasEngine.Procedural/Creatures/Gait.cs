using System.Collections.Immutable;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>How a creature walks: when each foot lands, how long it stands, and how far a stride goes.</summary>
/// <remarks>
/// Phases and shares are of one stride, from a foot's landing to its next. They follow the tables in
/// docs/research/skeletal-animation.md ("Procedural gaits for any number of legs"), and stride and speed follow
/// Froude's number, so a large creature walks slower for its size.
/// </remarks>
[GameplayOutput]
public sealed record Gait
{
    /// <summary>When each leg's foot lands, from 0 to 1, in the order of <see cref="Skeleton.Legs"/>.</summary>
    public required ImmutableArray<float> Phases { get; init; }

    /// <summary>The share of the stride a foot stands, above 0 and below 1.</summary>
    public required float Duty { get; init; }

    /// <summary>A stride's length at <see cref="Speed"/>, in metres.</summary>
    public required float Stride { get; init; }

    /// <summary>The speed the creature likes to walk at, in m/s.</summary>
    public required float Speed { get; init; }

    /// <summary>From which speed on the next faster gait takes over, in m/s, if the body has one (<c>GaitDriver</c>).</summary>
    public float Until { get; init; } = float.PositiveInfinity;

    /// <summary>Slower than this it goes back to the gait before it, in m/s. 0, the default, is a tenth below where it took over: with a gap between the two, one that goes at about that speed doesn't change to and fro.</summary>
    public float Least { get; init; }

    /// <summary>How much longer than <see cref="Stride"/> a stride gets at most when it goes faster than <see cref="Speed"/>, as a factor. From there on the steps get quicker.</summary>
    /// <remarks>Longer strides than the legs reach pull the body down: a hind's walk by 17 cm at 1.35, the default.</remarks>
    public double Longest { get; init; } = 1.35;

    /// <summary>How far the body goes up over the leg that carries it, as a share of the way there: 0, the default, for one that stays as low all the time as its longest step
    /// needs, with bent knees; 1 for a person, who goes over a nearly straight leg and is lowest while both feet are down.</summary>
    public float Upright { get; init; }

    /// <summary>How much farther behind its hip than ahead of it a foot stands, as a share of its time on the ground: 0, the default, for as far behind as ahead; 0.15 for a person who runs, whose foot
    /// lands nearly under the body and pushes off far behind it.</summary>
    public float Trail { get; init; }

    /// <summary>How much <see cref="Trail"/> grows for each metre that the ground falls on a metre ahead, and shrinks where it rises: 0, the default, for not at all, 1 for a person.</summary>
    /// <remarks>Downhill the leg that lands has farther to go, and pulled the body of a person who walks down by 17 cm at 8 degrees. With 1 it goes down as far on any slope as on level ground.</remarks>
    public float Leans { get; init; }

    /// <summary>How high a foot is lifted at most, in metres.</summary>
    public required float Lift { get; init; }

    /// <summary>How much higher than <see cref="Lift"/> a foot comes up behind the body, soon after it has left the ground, in metres: 0, the default, for a walk or a trot,
    /// about a quarter of the leg for a person who runs, whose lower leg is level then. The sole turns up behind with it.</summary>
    public float Kick { get; init; }

    /// <summary>How much later than evenly a foot goes ahead while it is in the air: 0, the default, for evenly; 0.4 for a person who runs, whose foot stays behind while it comes up.</summary>
    public float Late { get; init; }

    /// <summary>How far the body goes up and down, in metres.</summary>
    /// <remarks>In a walk it is lowest as a foot takes its weight. With a <see cref="Duty"/> below a half there are moments with no foot on the ground, as in a run or a trot: then it is lowest
    /// over the feet that stand, and highest in the air. That goes by the first leg's landing at 0 and half a stride later.</remarks>
    public float Bob { get; init; }

    /// <summary>How far the body leans at most over the feet that stand, in metres.</summary>
    public float Sway { get; init; }

    /// <summary>How far a foot rolls over its toe at most before it lifts, in radians: 0, the default, for one that stays flat until then, such as a stone.</summary>
    /// <remarks>
    /// Its heel rises as the body goes ahead of it, about <see cref="Leg.Toe"/>, which keeps its place. The ankle comes along that
    /// way, so a leg takes a longer stride before it has to pull the body down. A foot under the body, or ahead of it, lies flat.
    /// </remarks>
    public float Roll { get; init; }

    /// <summary>How far its toes are up as a foot lands on its heel, in radians, about <see cref="Leg.Heel"/>: 0, the default, for one that lands flat.</summary>
    /// <remarks>
    /// The other half of <see cref="Roll"/>: the leg ahead reaches further too, so the body goes down less between two steps. The foot
    /// is flat once the body comes over it. A person lands so, a deer on its toes doesn't.
    /// </remarks>
    public float Strike { get; init; }

    /// <summary>Bones that swing along with the stride, such as arms.</summary>
    public ImmutableArray<Swing> Swings { get; init; } = [];
}

/// <summary>A bone that swings ahead and back once a stride.</summary>
/// <param name="Bone">The bone.</param>
/// <param name="Phase">When it is furthest ahead, as a share of the stride.</param>
/// <param name="Angle">How far it swings to either side, in radians, at the gait's speed.</param>
/// <param name="Held">What it swings about, in radians from how it is at rest: an elbow that stays bent in a run. Above 0 is ahead for a bone that hangs, such as an arm, and back for one that stands
/// up, such as a spine, which leans ahead with less than 0.</param>
[GameplayOutput]
public readonly record struct Swing(int Bone, float Phase, float Angle, float Held = 0);
