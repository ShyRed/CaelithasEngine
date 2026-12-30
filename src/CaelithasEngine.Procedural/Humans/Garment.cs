using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Procedural.Humans;

/// <summary>A Garment that lies close to the skin: the body's own surface moved out by its thickness, wherever it covers a bone.</summary>
/// <remarks>
/// It bends as the body does, and what it hides isn't built. Its edge is a hem of its thickness, cut where <see cref="Covers"/> ends to the
/// millimetre. Take one of these and change it, or write one of your own: a sock covers a foot, a bandage a stretch of an arm.
/// </remarks>
/// <example>
/// <code>
/// var shortSleeves = Garment.Shirt with
/// {
///     Colour = new(0.35f, 0.08f, 0.06f),
///     Covers = [.. Garment.Shirt.Covers.Where(cover => !cover.Bone.EndsWith("LowerArm", StringComparison.Ordinal))],
/// };
/// </code>
/// </example>
[VisualOutput]
public sealed record Garment
{
    /// <summary>What it is called, for messages.</summary>
    public required string Name { get; init; }

    /// <summary>What it covers, bone by bone. Two stretches of one bone add up.</summary>
    public required ImmutableArray<GarmentCover> Covers { get; init; }

    /// <summary>Its colour, linear, from 0 to 1.</summary>
    public required Vector3 Colour { get; init; }

    /// <summary>How thick it is, in metres, from 0.001 to 0.05.</summary>
    public float Thickness { get; init; } = 0.003f;

    /// <summary>How high its creases are, in metres, from 0 to 0.02.</summary>
    public float Folds { get; init; }

    /// <summary>How far one crease is from the next, in metres.</summary>
    public float FoldSize { get; init; } = 0.06f;

    /// <summary>How wide a hollow it spans instead of following the skin into it, in metres, from 0 to 0.1: 0 for a stocking that shows every toe, 0.05 for a boot.</summary>
    public float Bridging { get; init; }

    /// <summary>How uneven its colour is, as a share of it.</summary>
    public float Mottle { get; init; } = 0.12f;

    /// <summary>A shirt of linen or wool to the wrists and over the hips. Put on before the hose it is tucked in.</summary>
    public static Garment Shirt { get; } = new()
    {
        Name = "shirt", Colour = new(0.10f, 0.13f, 0.17f), Thickness = 0.005f, Folds = 0.006f, FoldSize = 0.07f, Bridging = 0.05f,
        Covers =
        [
            new(HumanoidBones.Hips), new(HumanoidBones.Spine), new(HumanoidBones.Chest), new(HumanoidBones.UpperChest), new(HumanoidBones.Neck, To: 0.15f),
            .. Both("Shoulder"), .. Both("UpperArm"), .. Both("LowerArm", to: 0.96f),
        ],
    };

    /// <summary>Hose from the waist to the toes.</summary>
    public static Garment Hose { get; } = new()
    {
        Name = "hose", Colour = new(0.075f, 0.085f, 0.06f), Thickness = 0.003f, Folds = 0.002f, FoldSize = 0.05f, Bridging = 0.03f,
        Covers = [new(HumanoidBones.Hips), new(HumanoidBones.Spine, To: 0.5f), .. Both("UpperLeg"), .. Both("LowerLeg"), .. Both("Foot"), .. Both("Toes")],
    };

    /// <summary>Boots to below the calf.</summary>
    public static Garment Boots { get; } = new()
    {
        Name = "boots", Colour = new(0.05f, 0.028f, 0.016f), Thickness = 0.009f, Folds = 0.004f, FoldSize = 0.04f, Bridging = 0.05f,
        Covers = [.. Both("LowerLeg", from: 0.52f), .. Both("Foot"), .. Both("Toes")],
    };

    /// <summary>Gloves over the wrist.</summary>
    public static Garment Gloves { get; } = new()
    {
        Name = "gloves", Colour = new(0.05f, 0.028f, 0.017f), Thickness = 0.002f,
        Covers =
        [
            .. Both("LowerArm", from: 0.86f), .. Both("Hand"),
            .. Fingers("Thumb", ["Metacarpal", "Proximal", "Distal"]), .. Fingers("Index", ["Proximal", "Intermediate", "Distal"]), .. Fingers("Middle", ["Proximal", "Intermediate", "Distal"]),
        ],
    };

    /// <summary>A linen cap over hair and ears, as worn under a hood or a helm.</summary>
    public static Garment Cap { get; } = new()
    {
        Name = "cap", Colour = new(0.36f, 0.32f, 0.24f), Thickness = 0.006f, Folds = 0.002f, FoldSize = 0.05f, Bridging = 0.04f,
        Covers = [new(HumanoidBones.Head, From: 0.52f), new(HumanoidBones.Head, To: 0.12f, Lean: MathF.PI / 2), new(HumanoidBones.Neck, From: 0.55f)],
    };

    /// <summary>A scarf round the neck and over mouth and nose.</summary>
    public static Garment Scarf { get; } = new()
    {
        Name = "scarf", Colour = new(0.20f, 0.055f, 0.035f), Thickness = 0.008f, Folds = 0.006f, FoldSize = 0.04f, Bridging = 0.04f,
        Covers = [new(HumanoidBones.Neck), new(HumanoidBones.Head, To: 0.17f, Lean: 0.12f)],
    };

    // What the Generator puts on everybody first, so that no Recipe makes a person without clothes. Under anything else it isn't built.
    internal static Garment Underwear { get; } = new()
    {
        Name = "underwear", Colour = new(0.34f, 0.31f, 0.25f), Thickness = 0.0015f, Bridging = 0.02f,
        Covers = [new(HumanoidBones.Hips), new(HumanoidBones.Spine), new(HumanoidBones.Chest), new(HumanoidBones.UpperChest, To: 0.62f), .. Both("UpperLeg", to: 0.15f)],
    };

    internal void Check()
    {
        if (Covers.IsDefaultOrEmpty)
        {
            throw new ArgumentException($"The {Name} covers nothing: name at least one bone.", nameof(Covers));
        }

        if (!(Thickness is >= 0.001f and <= 0.05f) || !(Folds is >= 0 and <= 0.02f) || !(FoldSize is >= 0.005f and <= 1) || !(Bridging is >= 0 and <= 0.1f))
        {
            throw new ArgumentOutOfRangeException(
                nameof(Thickness), $"The {Name}'s Thickness is 0.001 to 0.05 m, its Folds 0 to 0.02 m, FoldSize 0.005 to 1 m and Bridging 0 to 0.1 m, not {Thickness}, {Folds}, {FoldSize} and {Bridging}.");
        }
    }

    internal void Write(ref RecipeWriter writer)
    {
        writer.Write(Name);
        writer.Write(Covers.Length);
        foreach (var cover in Covers)
        {
            writer.Write(cover.Bone);
            writer.Write(cover.From);
            writer.Write(cover.To);
            writer.Write(cover.Lean);
        }

        writer.Write(Colour.X);
        writer.Write(Colour.Y);
        writer.Write(Colour.Z);
        writer.Write(Thickness);
        writer.Write(Folds);
        writer.Write(FoldSize);
        writer.Write(Bridging);
        writer.Write(Mottle);
    }

    private static GarmentCover[] Both(string bone, float from = GarmentCover.All, float to = -GarmentCover.All) => [new("left" + bone, from, to), new("right" + bone, from, to)];

    private static GarmentCover[] Fingers(string finger, string[] parts) => [.. parts.SelectMany(part => Both(finger + part))];
}

/// <summary>A stretch of a bone that a <see cref="Garment"/> covers.</summary>
/// <param name="Bone">The bone's name (<see cref="HumanoidBones"/>).</param>
/// <param name="From">Where it begins, as a share of the bone's length from its joint: 0 at the joint, 1 where the next bone begins.</param>
/// <param name="To">Where it ends.</param>
/// <param name="Lean">
/// How far the way it is measured along leans from the bone's own towards what is ahead, in radians. A little of it makes an edge that is
/// lower in front than behind; half of π measures from back to front.
/// </param>
[VisualOutput]
public readonly record struct GarmentCover(string Bone, float From = GarmentCover.All, float To = -GarmentCover.All, float Lean = 0)
{
    internal const float All = -100;
}
