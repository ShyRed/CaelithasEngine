using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Procedural.Humans;

// The bones of a Human, and which of the base body's 163 each one stands for. New ones are added at the end, so that what was made for
// these numbers still fits.
internal static class HumanBones
{
    // Hips and toes begin in the middle of several of the base body's bones. End: where the bone is heading for, its own tail or another's head.
    public readonly record struct Entry(string Name, string Parent, string[] Heads, string End, bool EndIsTail = false);

    public static readonly Entry[] All = [.. Middle(), .. Eyes("Left", "L"), .. Eyes("Right", "R"), .. Arm("Left", "L"), .. Arm("Right", "R"), .. Leg("Left", "L"), .. Leg("Right", "R")];

    public static int Index(string name) => Array.FindIndex(All, entry => entry.Name == name);

    // Which of ours carries what hangs on one of the base body's.
    public static int Of(string name)
    {
        var dot = name.LastIndexOf('.');
        var (kind, side) = dot < 0 ? (name, "") : (name[..dot], name[(dot + 1)..] == "L" ? "left" : "right");
        return Index(kind switch
        {
            "root" or "pelvis" => HumanoidBones.Hips,
            "spine05" or "spine04" => HumanoidBones.Spine,
            "spine03" or "spine02" or "breast" => HumanoidBones.Chest,
            "spine01" => HumanoidBones.UpperChest,
            "neck01" or "neck02" or "neck03" => HumanoidBones.Neck,
            "eye" => side + "Eye",
            "orbicularis03" => side + "UpperLid",
            "orbicularis04" => side + "LowerLid",
            "clavicle" or "shoulder01" => side + "Shoulder",
            "upperarm01" or "upperarm02" => side + "UpperArm",
            "lowerarm01" or "lowerarm02" => side + "LowerArm",
            "wrist" => side + "Hand",
            "finger1-1" => side + "ThumbMetacarpal",
            "finger1-2" => side + "ThumbProximal",
            "finger1-3" => side + "ThumbDistal",
            "finger2-1" => side + "IndexProximal",
            "finger2-2" => side + "IndexIntermediate",
            "finger2-3" => side + "IndexDistal",
            "finger3-1" or "finger4-1" or "finger5-1" => side + "MiddleProximal",
            "finger3-2" or "finger4-2" or "finger5-2" => side + "MiddleIntermediate",
            "finger3-3" or "finger4-3" or "finger5-3" => side + "MiddleDistal",
            "upperleg01" or "upperleg02" => side + "UpperLeg",
            "lowerleg01" or "lowerleg02" => side + "LowerLeg",
            "foot" => side + "Foot",
            _ when kind.StartsWith("metacarpal", StringComparison.Ordinal) => side + "Hand",
            _ when kind.StartsWith("toe", StringComparison.Ordinal) => side + "Toes",
            _ => HumanoidBones.Head,
        });
    }

    private static Entry[] Middle() =>
    [
        new(HumanoidBones.Hips, "", ["upperleg01.L", "upperleg01.R"], "spine05"),
        new(HumanoidBones.Spine, HumanoidBones.Hips, ["spine05"], "spine03"),
        new(HumanoidBones.Chest, HumanoidBones.Spine, ["spine03"], "spine01"),
        new(HumanoidBones.UpperChest, HumanoidBones.Chest, ["spine01"], "neck01"),
        new(HumanoidBones.Neck, HumanoidBones.UpperChest, ["neck01"], "head"),
        new(HumanoidBones.Head, HumanoidBones.Neck, ["head"], "head", EndIsTail: true),
    ];

    private static Entry[] Eyes(string side, string s) =>
    [
        new(Own(side, "Eye"), HumanoidBones.Head, [$"eye.{s}"], $"eye.{s}", EndIsTail: true),
        new(Own(side, "UpperLid"), HumanoidBones.Head, [$"orbicularis03.{s}"], $"orbicularis03.{s}", EndIsTail: true),
        new(Own(side, "LowerLid"), HumanoidBones.Head, [$"orbicularis04.{s}"], $"orbicularis04.{s}", EndIsTail: true),
    ];

    private static Entry[] Arm(string side, string s) =>
    [
        new(Own(side, "Shoulder"), HumanoidBones.UpperChest, [$"clavicle.{s}"], $"upperarm01.{s}"),
        new(Own(side, "UpperArm"), Own(side, "Shoulder"), [$"upperarm01.{s}"], $"lowerarm01.{s}"),
        new(Own(side, "LowerArm"), Own(side, "UpperArm"), [$"lowerarm01.{s}"], $"wrist.{s}"),
        new(Own(side, "Hand"), Own(side, "LowerArm"), [$"wrist.{s}"], $"finger3-1.{s}"),
        .. Finger(side, s, 1, ["ThumbMetacarpal", "ThumbProximal", "ThumbDistal"]),
        .. Finger(side, s, 2, ["IndexProximal", "IndexIntermediate", "IndexDistal"]),
        .. Finger(side, s, 3, ["MiddleProximal", "MiddleIntermediate", "MiddleDistal"]),
    ];

    private static Entry[] Finger(string side, string s, int finger, string[] names) =>
    [
        new(Own(side, names[0]), Own(side, "Hand"), [$"finger{finger}-1.{s}"], $"finger{finger}-2.{s}"),
        new(Own(side, names[1]), Own(side, names[0]), [$"finger{finger}-2.{s}"], $"finger{finger}-3.{s}"),
        new(Own(side, names[2]), Own(side, names[1]), [$"finger{finger}-3.{s}"], $"finger{finger}-3.{s}", EndIsTail: true),
    ];

    private static Entry[] Leg(string side, string s) =>
    [
        new(Own(side, "UpperLeg"), HumanoidBones.Hips, [$"upperleg01.{s}"], $"lowerleg01.{s}"),
        new(Own(side, "LowerLeg"), Own(side, "UpperLeg"), [$"lowerleg01.{s}"], $"foot.{s}"),
        new(Own(side, "Foot"), Own(side, "LowerLeg"), [$"foot.{s}"], $"toe2-1.{s}"),
        new(Own(side, "Toes"), Own(side, "Foot"), [$"toe1-1.{s}", $"toe3-1.{s}"], $"toe2-3.{s}", EndIsTail: true),
    ];

    private static string Own(string side, string name) => (side == "Left" ? "left" : "right") + name;
}
