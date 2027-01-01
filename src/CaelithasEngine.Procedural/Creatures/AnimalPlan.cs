using System.Collections.Immutable;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>What a kind of animal is built like, as numbers: its outline, its joints and how it walks.</summary>
/// <remarks>
/// All lengths are shares of the shoulder height, so one plan serves every size. They are read off a side view: ahead of the middle of
/// the body, and up from the ground. A plan is data alone: another animal is another plan, not other code (docs/design/animals.md).
/// </remarks>
[GameplayOutput]
public sealed partial record AnimalPlan
{
    /// <summary>The parts it is built of, the trunk first and each after the one it grows from.</summary>
    public required ImmutableArray<AnimalPart> Parts { get; init; }

    /// <summary>Its mass in kilograms at a shoulder height of one metre. It grows with the cube of the height.</summary>
    public required float Mass { get; init; }

    /// <summary>The square of its walking speed over gravity and the height of its hips (Froude's number).</summary>
    public required float Pace { get; init; }

    /// <summary>How far one stride goes at that speed, as a share of the shoulder height.</summary>
    public required float Stride { get; init; }

    /// <summary>For which share of a stride a foot is on the ground.</summary>
    public required float Duty { get; init; }

    /// <summary>How much longer a stride gets at most when it walks faster (<see cref="Gait.Longest"/>).</summary>
    public double Longest { get; init; } = 1.35;

    /// <summary>How high a foot lifts, as a share of the shoulder height.</summary>
    public float Lift { get; init; } = 0.085f;

    /// <summary>How far a foot rolls over its toe before it lifts, in radians (<see cref="Gait.Roll"/>).</summary>
    public float Roll { get; init; }

    /// <summary>How far a foot lands on its heel, in radians (<see cref="Gait.Strike"/>): 0 for one that walks on its toes or hooves, above for one on whole feet, such as a bear.</summary>
    public float Strike { get; init; }

    /// <summary>Its gaits beyond the walk, such as a trot, the slowest first. None for one that only walks.</summary>
    public ImmutableArray<AnimalGait> Faster { get; init; } = [];

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Parts.Length);
        foreach (var part in Parts)
        {
            part.Write(ref writer);
        }

        writer.Write(Mass);
        writer.Write(Pace);
        writer.Write(Stride);
        writer.Write(Duty);
        writer.Write(Lift);
        writer.Write(Roll);
        writer.Write(Strike);
        writer.Write(Longest);
        writer.Write(Faster.Length);
        foreach (var gait in Faster)
        {
            gait.Write(ref writer);
        }
    }
}

/// <summary>A gait of an <see cref="AnimalPlan"/> beyond its walk. Speeds are squares over gravity and the height of its hips (Froude's number), lengths shares of the shoulder height.</summary>
/// <param name="From">The speed from which on it takes over from the slower one.</param>
/// <param name="Pace">The speed the numbers are for.</param>
/// <param name="Stride">How far one stride goes at that speed.</param>
/// <param name="Duty">For which share of a stride a foot is on the ground; below a half it is off the ground with all of them for moments.</param>
/// <param name="Phases">When the left foot of each of the plan's leg parts lands, in their order, as a share of the stride. The right one's lands half a stride later, unless
/// <see cref="Right"/> says otherwise. In a trot the feet that are across from each other land together.</param>
[GameplayOutput]
public sealed record AnimalGait(float From, float Pace, float Stride, float Duty, ImmutableArray<float> Phases)
{
    /// <summary>When the right foot of each of them lands, for a gait whose sides aren't alike, such as a canter, a gallop or a limp. Empty, the default, is half a stride after the left one.</summary>
    public ImmutableArray<float> Right { get; init; } = [];

    /// <summary>The speed below which the slower one takes over again; 0 is a tenth of the speed below where this one did.</summary>
    public float Least { get; init; }

    /// <summary>How high a foot lifts.</summary>
    public float Lift { get; init; } = 0.12f;

    /// <summary>How far the body goes up and down.</summary>
    public float Bob { get; init; } = 0.04f;

    /// <summary>How far a foot rolls over its toe before it lifts, in radians.</summary>
    public float Roll { get; init; }

    /// <summary>How far a foot lands on its heel, in radians.</summary>
    public float Strike { get; init; }

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(From);
        writer.Write(Pace);
        writer.Write(Stride);
        writer.Write(Duty);
        writer.Write(Phases.Length);
        foreach (var phase in Phases)
        {
            writer.Write(phase);
        }

        writer.Write(Right.Length);
        foreach (var phase in Right)
        {
            writer.Write(phase);
        }

        writer.Write(Least);
        writer.Write(Lift);
        writer.Write(Bob);
        writer.Write(Roll);
        writer.Write(Strike);
    }
}

/// <summary>A part of an <see cref="AnimalPlan"/>: a trunk, a neck, a leg, an ear. Its skin is a loft through cross-sections, and its bones begin at its joints.</summary>
/// <param name="Name">What it is called; its bones are named after it.</param>
/// <param name="Sections">Its cross-sections, from where it grows out of another part to its end; two at least.</param>
/// <param name="Joints">Where its bones begin, in the same order. None for a part that moves with the one it grows from.</param>
[GameplayOutput]
public sealed record AnimalPart(string Name, ImmutableArray<AnimalSection> Sections, ImmutableArray<AnimalJoint> Joints)
{
    /// <summary>The part it grows from, or −1 for the trunk.</summary>
    public int Onto { get; init; } = -1;

    /// <summary>How softly it flows into that part, as a share of the shoulder height.</summary>
    public float Blend { get; init; }

    /// <summary>How far around the joint both parts have a say on where the skin goes; twice the <see cref="Blend"/> if 0.</summary>
    public float Reach { get; init; }

    /// <summary>Whether there is another on the right, its mirror image. The sections are the left one's.</summary>
    public bool IsPaired { get; init; }

    /// <summary>Whether it ends flat, as a hoof does, and not round, as a snout.</summary>
    public bool EndsFlat { get; init; }

    /// <summary>What is hollow in it, such as an ear or a nostril: forms that are taken away from it and from all it grows on. None by default. For looks alone.</summary>
    public ImmutableArray<AnimalHollow> Hollows { get; init; } = [];

    /// <summary>Where it lies along the part it grows from, if it bends with that all along, as a mane or a comb of spikes does. For a part without joints; by default such a part moves with one bone, as an eye does.</summary>
    public AnimalCrest? Crest { get; init; }

    /// <summary>How it walks, if it is a leg.</summary>
    public AnimalLeg? Leg { get; init; }

    /// <summary>How it lags behind the body and swings, if it hangs loose, as a tail or an ear does; by default it is stiff. For looks alone.</summary>
    public AnimalLoose? Loose { get; init; }

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Name);
        writer.Write(Sections.Length);
        foreach (var section in Sections)
        {
            section.Write(ref writer);
        }

        writer.Write(Joints.Length);
        foreach (var joint in Joints)
        {
            writer.Write(joint.Ahead);
            writer.Write(joint.Up);
            writer.Write(joint.Side);
            writer.Write(joint.Along);
            writer.Write(joint.Bend);
            writer.Write(joint.Later);
        }

        writer.Write(Onto);
        writer.Write(Blend);
        writer.Write(Reach);
        writer.Write(IsPaired);
        writer.Write(EndsFlat);
        writer.Write(Leg is not null);
        if (Leg is { } leg)
        {
            writer.Write(leg.Phase);
            writer.Write(leg.Sole);
            writer.Write(leg.Toe);
            writer.Write(leg.KneeAhead);
            writer.Write(leg.Blade);
            writer.Write(leg.Heel);
            writer.Write(leg.Fold);
            writer.Write(leg.Right is not null);
            writer.Write(leg.Right ?? 0);
            writer.Write(leg.Hoof is not null);
            if (leg.Hoof is { } hoof)
            {
                writer.Write(hoof.Gives);
                writer.Write(hoof.Tucks);
            }
        }

        writer.Write(Hollows.Length);
        foreach (var hollow in Hollows)
        {
            hollow.Write(ref writer);
        }

        writer.Write(Crest is not null);
        if (Crest is { } crest)
        {
            writer.Write(crest.From);
            writer.Write(crest.To);
        }

        writer.Write(Loose is not null);
        if (Loose is { } loose)
        {
            writer.Write(loose.PullBack);
            writer.Write(loose.Drag);
        }
    }
}

/// <summary>A hollow in an <see cref="AnimalPart"/>, as a loft through cross-sections like the part itself. It may stick out of the skin where it opens.</summary>
/// <remarks>What it leaves of the part has to be two cells of the mesh thick, about 2 cm on a horse at a fineness of 1.6; thinner walls are refused.</remarks>
/// <param name="Sections">Its cross-sections, two at least.</param>
/// <param name="Blend">How round its edge is, as a share of the shoulder height.</param>
/// <param name="Fineness">How fine a mesh must be to hold its walls (<see cref="AnimalMeshRecipe.Fineness"/>): a coarser one is made without it.</param>
[GameplayOutput]
public sealed record AnimalHollow(ImmutableArray<AnimalSection> Sections, float Blend = 0.004f, float Fineness = 1)
{
    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Sections.Length);
        foreach (var section in Sections)
        {
            section.Write(ref writer);
        }

        writer.Write(Blend);
        writer.Write(Fineness);
    }
}

/// <summary>How a loose <see cref="AnimalPart"/> swings about its place in the pose.</summary>
/// <param name="PullBack">The swings a second it would make about it: 2 for a tail that dangles, 4 for an upright ear.</param>
/// <param name="Drag">How fast a swing dies out, a second.</param>
[GameplayOutput]
public readonly record struct AnimalLoose(float PullBack, float Drag);

/// <summary>Where an <see cref="AnimalPart"/> lies along the one it grows from: each place of it hangs on the bones that the place beneath hangs on.</summary>
/// <param name="From">Where its first section is, counted in the other part's <see cref="AnimalPart.Sections"/>: 2.5 is halfway from the third to the fourth.</param>
/// <param name="To">Where its last one is.</param>
[GameplayOutput]
public readonly record struct AnimalCrest(float From, float To);

/// <summary>A cross-section of an <see cref="AnimalPart"/>, as a side view shows it: where it meets the outline, and how wide it is.</summary>
/// <param name="UpperAhead">The point on the outline above, or in front on a part that hangs down: how far ahead.</param>
/// <param name="UpperUp">How high that is.</param>
/// <param name="LowerAhead">The point below, or behind: how far ahead.</param>
/// <param name="LowerUp">How high that is.</param>
/// <param name="Wide">Half its width.</param>
/// <param name="Side">How far to the left its middle is.</param>
[GameplayOutput]
public readonly record struct AnimalSection(float UpperAhead, float UpperUp, float LowerAhead, float LowerUp, float Wide, float Side = 0)
{
    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(UpperAhead);
        writer.Write(UpperUp);
        writer.Write(LowerAhead);
        writer.Write(LowerUp);
        writer.Write(Wide);
        writer.Write(Side);
    }
}

/// <summary>Where a bone of an <see cref="AnimalPart"/> begins.</summary>
/// <param name="Ahead">How far ahead.</param>
/// <param name="Up">How high.</param>
/// <param name="Side">How far to the left.</param>
/// <param name="Along">Where on the skin the bone takes over from the one before, counted in <see cref="AnimalPart.Sections"/>: 2.5 is halfway from the third to the fourth.</param>
[GameplayOutput]
public readonly record struct AnimalJoint(float Ahead, float Up, float Side, float Along)
{
    /// <summary>Over how many sections to each side of that the skin goes over from the one bone to the other. More than the default bends a fleshy joint, such as a stifle, without a crease;
    /// less keeps a bony one, such as a hock, in shape.</summary>
    public float Bend { get; init; } = 0.8f;

    /// <summary>How many sections later than in front, or above, the bone takes over behind, or below, as the back of a thigh goes with the pelvis for longer than its front. Below 0 is earlier.</summary>
    public float Later { get; init; }
}

/// <summary>How a part walks. Its last joints are hip, knee, hock and ankle, or without a hock; one before them is a shoulder blade, and one after them a <see cref="Hoof"/>'s.</summary>
/// <param name="Phase">When in a stride the left one's foot lands, from 0 to 1. The right one's lands half a stride later, unless <see cref="Right"/> says otherwise.</param>
/// <param name="Sole">How far ahead the middle of its sole stands.</param>
/// <param name="Toe">How far ahead of the sole its tip is.</param>
/// <param name="KneeAhead">Whether the knee bends ahead, as a hind leg's does, and not back, as an elbow.</param>
/// <param name="Blade">How far a shoulder blade swings with it, in radians (<see cref="Creatures.Leg.Blade"/>); 0 without one.</param>
/// <param name="Heel">How far behind the sole its heel is.</param>
/// <param name="Fold">How far its second joint, a hock or a foreleg's knee, folds for each degree of the first as it swings (<see cref="Creatures.Leg.Fold"/>).</param>
[GameplayOutput]
public sealed record AnimalLeg(float Phase, float Sole, float Toe, bool KneeAhead, float Blade = 0, float Heel = 0, float Fold = 1)
{
    /// <summary>When the right one's foot lands, for one whose sides aren't alike, as it limps. Null, the default, is half a stride after the left one.</summary>
    public float? Right { get; init; }

    /// <summary>A hoof that turns against the pastern above it, with a joint of its own as the leg's last. Null, the default, for a foot that is one piece from the ankle down.</summary>
    public AnimalHoof? Hoof { get; init; }
}

/// <summary>How a hoof and the pastern over it move against each other: the hoof lies flat as long as it carries, and the pastern goes down on it.</summary>
/// <param name="Gives">How far the pastern goes down at the most while the leg bears weight at a gait's own speed, in radians (<see cref="Creatures.Leg.Gives"/>).</param>
/// <param name="Tucks">How far the hoof is bent back under the pastern at the most while it is in the air, in radians (<see cref="Creatures.Leg.Tucks"/>).</param>
[GameplayOutput]
public readonly record struct AnimalHoof(float Gives, float Tucks);
