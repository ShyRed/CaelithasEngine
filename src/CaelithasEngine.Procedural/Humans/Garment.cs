using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Procedural.Humans;

/// <summary>One piece of clothing: what it is called and its colour. A <see cref="TightGarment"/> lies on the skin, a <see cref="LooseGarment"/> hangs round it.</summary>
/// <remarks>Take one of these and change it, or write one of your own.</remarks>
[VisualOutput]
public abstract record Garment
{
    /// <summary>What it is called, for messages.</summary>
    public required string Name { get; init; }

    /// <summary>Its colour, linear, from 0 to 1.</summary>
    public required Vector3 Colour { get; init; }

    /// <summary>How uneven its colour is, as a share of it.</summary>
    public float Mottle { get; init; } = 0.12f;

    /// <summary>What it is made of: the material slot its triangles are drawn with, <see cref="HumanMeshGenerator.Cloth"/> by default, <see cref="HumanMeshGenerator.Leather"/>,
    /// or a game's own from 3 on.</summary>
    /// <remarks>Its colour comes with the mesh, so the material's texture is grey, as <c>MaterialTemplate.Wool</c> and <c>MaterialTemplate.Leather</c> are.</remarks>
    public uint Material { get; init; } = HumanMeshGenerator.Cloth;

    /// <summary>A shirt of linen or wool to the wrists and over the hips. Put on before the hose it is tucked in.</summary>
    public static TightGarment Shirt { get; } = new()
    {
        Name = "shirt", Colour = new(0.10f, 0.13f, 0.17f), Thickness = 0.005f, Folds = 0.006f, FoldSize = 0.07f, Bridging = 0.05f,
        Covers =
        [
            new(HumanoidBones.Hips), new(HumanoidBones.Spine), new(HumanoidBones.Chest), new(HumanoidBones.UpperChest), new(HumanoidBones.Neck, To: 0.15f),
            .. Both("Shoulder"), .. Both("UpperArm"), .. Both("LowerArm", to: 0.96f),
        ],
    };

    /// <summary>Hose from the waist to the toes.</summary>
    public static TightGarment Hose { get; } = new()
    {
        Name = "hose", Colour = new(0.075f, 0.085f, 0.06f), Thickness = 0.003f, Folds = 0.002f, FoldSize = 0.05f, Bridging = 0.03f,
        Covers = [new(HumanoidBones.Hips), new(HumanoidBones.Spine, To: 0.5f), .. Both("UpperLeg"), .. Both("LowerLeg"), .. Both("Foot"), .. Both("Toes")],
    };

    /// <summary>Boots to below the calf.</summary>
    public static TightGarment Boots { get; } = new()
    {
        Name = "boots", Material = HumanMeshGenerator.Leather, Colour = new(0.05f, 0.028f, 0.016f), Thickness = 0.009f, Folds = 0.004f, FoldSize = 0.04f, Bridging = 0.05f,
        Covers = [.. Both("LowerLeg", from: 0.52f), .. Both("Foot"), .. Both("Toes")],
    };

    /// <summary>Gloves over the wrist.</summary>
    public static TightGarment Gloves { get; } = new()
    {
        Name = "gloves", Material = HumanMeshGenerator.Leather, Colour = new(0.05f, 0.028f, 0.017f), Thickness = 0.002f,
        Covers =
        [
            .. Both("LowerArm", from: 0.86f), .. Both("Hand"),
            .. Fingers("Thumb", ["Metacarpal", "Proximal", "Distal"]), .. Fingers("Index", ["Proximal", "Intermediate", "Distal"]), .. Fingers("Middle", ["Proximal", "Intermediate", "Distal"]),
        ],
    };

    /// <summary>A linen cap over hair and ears, as worn under a hood or a helm.</summary>
    public static TightGarment Cap { get; } = new()
    {
        Name = "cap", Colour = new(0.36f, 0.32f, 0.24f), Thickness = 0.005f, Filling = 0.012f, Folds = 0.002f, FoldSize = 0.05f, Bridging = 0.04f,
        Covers = [new(HumanoidBones.Head, From: 0.52f), new(HumanoidBones.Head, To: 0.12f, Lean: MathF.PI / 2), new(HumanoidBones.Neck, From: 0.55f)],
    };

    /// <summary>A scarf round the neck and over mouth and nose.</summary>
    /// <remarks>It spans from the nose to the cheeks, so nothing of the mouth shows.</remarks>
    public static LooseGarment Scarf { get; } = new()
    {
        Name = "scarf", Colour = new(0.20f, 0.055f, 0.035f),
        Wraps =
        [
            new()
            {
                Axis = [[HumanoidBones.Head], [HumanoidBones.Neck], [HumanoidBones.UpperChest]], Over = [HumanoidBones.Head, HumanoidBones.Neck],
                From = -0.22f, To = 1.35f, Level = 0.75f, Spanning = 0.12f, FoldCount = 5, Grid = (14, 32),
                Stops = [new(-0.22f, 0.006f), new(0.05f, 0.007f, 0.002f, 0.002f), new(0.45f, 0.008f, 0.003f, 0.007f), new(0.9f, 0.009f, 0.003f, 0.009f), new(1.2f, 0.007f, 0.002f, 0.004f), new(1.35f, -0.003f)],
            },
        ],
    };

    // What the Generator puts on everybody first, so that no Recipe makes a person without clothes. Under anything else it isn't built.
    internal static TightGarment Underwear { get; } = new()
    {
        Name = "underwear", Colour = new(0.34f, 0.31f, 0.25f), Thickness = 0.0015f, Bridging = 0.02f,
        Covers = [new(HumanoidBones.Hips), new(HumanoidBones.Spine), new(HumanoidBones.Chest), new(HumanoidBones.UpperChest, To: 0.62f), .. Both("UpperLeg", to: 0.15f)],
    };

    /// <summary>A tunic to above the knee with long sleeves, slit in front, and a belt.</summary>
    public static LooseGarment Tunic { get; } = new()
    {
        Name = "tunic", Colour = new(0.17f, 0.115f, 0.065f),
        Wraps =
        [
            new()
            {
                Axis = [[HumanoidBones.Neck], [HumanoidBones.UpperChest], [HumanoidBones.Chest], [HumanoidBones.Hips], [HumanoidBones.LeftLowerLeg, HumanoidBones.RightLowerLeg]],
                Over =
                [
                    HumanoidBones.Neck, HumanoidBones.UpperChest, HumanoidBones.Chest, HumanoidBones.Spine, HumanoidBones.Hips, HumanoidBones.LeftUpperLeg, HumanoidBones.RightUpperLeg,
                    HumanoidBones.LeftShoulder, HumanoidBones.RightShoulder,
                ],
                From = 0.05f, To = 3.82f, Neckline = 0.24f, HangsFrom = 2.74f, Swings = (HumanoidBones.LeftUpperLeg, HumanoidBones.RightUpperLeg), Uneven = 0.012f, Slit = (3.25f, 0.06f), LinedFrom = 2.9f, Grid = (40, 80),
                Stops =
                [
                    new(0.05f, 0.005f), new(0.4f, 0.007f), new(1, 0.009f, 0.002f), new(1.6f, 0.009f, 0.003f, 0, 0.003f), new(2.05f, 0.012f, 0.003f, 0.002f, 0.010f), new(2.26f, 0.014f, 0.002f, 0.002f, 0.013f),
                    new(2.42f, 0.005f, 0, 0, 0.003f), new(2.7f, 0.005f, 0, 0, 0.003f), new(2.8f, 0.014f, 0.003f, 0, 0.013f), new(3.1f, 0.022f, 0.012f, 0, 0.005f), new(3.82f, 0.034f, 0.022f),
                ],
                Pulls = [new(0.95f, 1.2f, 0.24f, 0.006f), new(0.95f, -1.2f, 0.24f, 0.006f), new(0.95f, 2, 0.24f, 0.006f), new(0.95f, -2, 0.24f, 0.006f)],
            },
            Sleeve("left"), Sleeve("right"),
            new()
            {
                Axis = [[HumanoidBones.Neck], [HumanoidBones.UpperChest], [HumanoidBones.Chest], [HumanoidBones.Hips], [HumanoidBones.LeftLowerLeg, HumanoidBones.RightLowerLeg]],
                Over = [HumanoidBones.Chest, HumanoidBones.Spine, HumanoidBones.Hips, HumanoidBones.LeftUpperLeg, HumanoidBones.RightUpperLeg], Colour = new(0.035f, 0.018f, 0.010f), Material = HumanMeshGenerator.Leather,
                IsOnTop = true,
                From = 2.42f, To = 2.72f, Stops = [new(2.42f, 0.001f), new(2.44f, 0.005f), new(2.7f, 0.005f), new(2.72f, 0.001f)], Grid = (4, 48),
            },
        ],
    };

    /// <summary>A short cape over the shoulders, to the middle of the upper arms.</summary>
    public static LooseGarment Cape { get; } = new()
    {
        Name = "cape", IsOuter = true, Colour = new(0.055f, 0.075f, 0.05f),
        Wraps =
        [
            new()
            {
                Axis = [[HumanoidBones.Neck], [HumanoidBones.UpperChest], [HumanoidBones.Chest]],
                Over =
                [
                    HumanoidBones.Neck, HumanoidBones.UpperChest, HumanoidBones.Chest, HumanoidBones.LeftShoulder, HumanoidBones.RightShoulder,
                    HumanoidBones.LeftUpperArm, HumanoidBones.RightUpperArm,
                ],
                Bared = [HumanoidBones.Neck, HumanoidBones.LeftShoulder, HumanoidBones.RightShoulder, HumanoidBones.LeftUpperArm, HumanoidBones.RightUpperArm],
                From = -0.12f, To = 1.08f, HangsFrom = 0.5f, FoldCount = 4, Uneven = 0.01f, LinedFrom = 0.65f, Grid = (14, 56),
                Stops = [new(-0.12f, 0.004f), new(0.1f, 0.010f, 0, 0.004f), new(0.5f, 0.018f, 0.002f), new(0.75f, 0.022f, 0.008f), new(1.08f, 0.030f, 0.020f)],
            },
        ],
    };

    /// <summary>A hood with its cape: the peak behind the crown, open in front from the forehead to the chin.</summary>
    public static LooseGarment Hood { get; } = Cape with
    {
        Name = "hood",
        Wraps =
        [
            .. Cape.Wraps,
            new()
            {
                Axis = [[HumanoidBones.Head], [HumanoidBones.Neck], [HumanoidBones.UpperChest]], Over = [HumanoidBones.Head, HumanoidBones.Neck],
                Bared = [HumanoidBones.Neck],
                From = -1.12f, To = 1.05f, Level = 0.75f, Spanning = 0.12f, Peak = 0.15f, Opening = (-0.55f, 0.8f, 1), Slack = (MathF.PI, 0.45f), LinedFrom = -0.7f, FoldCount = 3, Grid = (18, 36),
                Stops = [new(-1.12f, 0.002f), new(-0.8f, 0.018f), new(-0.3f, 0.022f, 0.004f), new(0.3f, 0.024f, 0.006f, 0.008f), new(0.75f, 0.018f, 0.004f, 0.014f), new(1.05f, 0.002f)],
            },
        ],
    };

    internal abstract void Check();

    internal virtual void Write(ref RecipeWriter writer)
    {
        writer.Write(Name);
        writer.Write(Colour.X);
        writer.Write(Colour.Y);
        writer.Write(Colour.Z);
        writer.Write(Mottle);
        writer.Write((long)Material);
    }

    // The eyes' slot is only theirs: a coarse Detail Level takes all of it from a finer one.
    private protected static void CheckMaterial(string name, uint? material)
    {
        if (material == HumanMeshGenerator.Eyes)
        {
            throw new ArgumentException($"The {name} can't have the material of the eyes ({nameof(HumanMeshGenerator)}.{nameof(HumanMeshGenerator.Eyes)}): take {nameof(HumanMeshGenerator.Cloth)}, {nameof(HumanMeshGenerator.Leather)} or a slot of the game's own from 3 on ({nameof(Material)}).", nameof(name));
        }
    }

    private static GarmentWrap Sleeve(string side) => new()
    {
        Axis = [[side + "Shoulder"], [side + "UpperArm"], [side + "LowerArm"], [side + "Hand"]],
        Over = [side + "Shoulder", side + "UpperArm", side + "LowerArm"],
        From = 0.5f, To = 2.95f, FoldCount = 5, Uneven = 0.004f, Slack = (side == "left" ? MathF.PI / 2 : -MathF.PI / 2, 0.75f), Creased = (0, 1.9f), Grid = (36, 18),
        Stops =
        [
            new(0.5f, 0.003f), new(0.8f, 0.011f), new(1.15f, 0.015f, 0.003f), new(1.45f, 0.013f, 0.003f, 0.007f), new(1.75f, 0.011f, 0.002f, 0.005f), new(2, 0.009f, 0, 0.011f), new(2.3f, 0.008f, 0.002f, 0.005f), new(2.7f, 0.005f, 0, 0.004f),
            new(2.9f, 0.005f), new(2.95f, -0.003f),
        ],
    };

    private static GarmentCover[] Both(string bone, float from = GarmentCover.All, float to = -GarmentCover.All) => [new("left" + bone, from, to), new("right" + bone, from, to)];

    private static GarmentCover[] Fingers(string finger, string[] parts) => [.. parts.SelectMany(part => Both(finger + part))];
}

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
public sealed record TightGarment : Garment
{
    /// <summary>What it covers, bone by bone. Two stretches of one bone add up.</summary>
    public required ImmutableArray<GarmentCover> Covers { get; init; }

    /// <summary>How thick it is, in metres, from 0.001 to 0.05.</summary>
    public float Thickness { get; init; } = 0.003f;

    /// <summary>How much further off it lies at the sides and behind than on top and in front, in metres, from 0 to 0.05: a cap over hair.</summary>
    public float Filling { get; init; }

    /// <summary>How high its creases are, in metres, from 0 to 0.02.</summary>
    public float Folds { get; init; }

    /// <summary>How far one crease is from the next, in metres.</summary>
    public float FoldSize { get; init; } = 0.06f;

    /// <summary>How wide a hollow it spans instead of following the skin into it, in metres, from 0 to 0.1: 0 for a stocking that shows every toe, 0.05 for a boot.</summary>
    public float Bridging { get; init; }

    internal override void Check()
    {
        CheckMaterial(Name, Material);
        if (Covers.IsDefaultOrEmpty)
        {
            throw new ArgumentException($"The {Name} covers nothing: name at least one bone.", nameof(Covers));
        }

        if (!(Thickness is >= 0.001f and <= 0.05f) || !(Filling is >= 0 and <= 0.05f) || !(Folds is >= 0 and <= 0.02f) || !(FoldSize is >= 0.005f and <= 1) || !(Bridging is >= 0 and <= 0.1f))
        {
            throw new ArgumentOutOfRangeException(
                nameof(Thickness), $"The {Name}'s Thickness is 0.001 to 0.05 m, its Filling 0 to 0.05 m, Folds 0 to 0.02 m, FoldSize 0.005 to 1 m and Bridging 0 to 0.1 m, not {Thickness}, {Filling}, {Folds}, {FoldSize} and {Bridging}.");
        }
    }

    internal override void Write(ref RecipeWriter writer)
    {
        Check();
        writer.Write("tight");
        base.Write(ref writer);
        writer.Write(Covers.Length);
        foreach (var cover in Covers)
        {
            writer.Write(cover.Bone);
            writer.Write(cover.From);
            writer.Write(cover.To);
            writer.Write(cover.Lean);
        }

        writer.Write(Thickness);
        writer.Write(Filling);
        writer.Write(Folds);
        writer.Write(FoldSize);
        writer.Write(Bridging);
    }
}

/// <summary>A stretch of a bone that a <see cref="TightGarment"/> covers.</summary>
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
