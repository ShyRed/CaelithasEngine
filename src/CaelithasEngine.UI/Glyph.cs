using CaelithasEngine.Core.Actions;
using CaelithasEngine.Platform;

namespace CaelithasEngine.UI;

/// <summary>A set of Glyph shapes: one per style of gamepad, and keycaps with a mouse for the keyboard and mouse.</summary>
/// <remarks>
/// The kit draws every Glyph itself, in the Skin's colours, from shapes that name buttons the way the pad does: never
/// a console logo, wordmark or official colour (research/glyphs.md). Face buttons are positional, as SDL3 labels them,
/// so the bottom button is A in <see cref="Xbox"/>, the cross in <see cref="PlayStation"/> and B in <see cref="Switch"/>.
/// Xbox is a trademark of Microsoft, PlayStation of Sony Interactive Entertainment and Nintendo Switch of Nintendo.
/// CaelithasEngine is not affiliated with them; the names only say which pads a family's shapes match.
/// </remarks>
public enum GlyphFamily : byte
{
    /// <summary>Lettered face buttons A, B, X and Y, bottom, right, left and top; LB, RB, LT and RT. Pads of unknown type use it.</summary>
    Xbox,

    /// <summary>Cross, circle, square and triangle; L1, R1, L2 and R2.</summary>
    PlayStation,

    /// <summary>Lettered face buttons B, A, Y and X, bottom, right, left and top; L, R, ZL and ZR.</summary>
    Switch,

    /// <summary>Face buttons shown by position as a dot in a diamond; L1, R1, L2 and R2. A GameCube pad uses it.</summary>
    GenericPad,

    /// <summary>Keycaps named by the player's keyboard layout, and a mouse.</summary>
    KeyboardMouse,
}

// What a Glyph's outline is.
internal enum GlyphShape : byte
{
    Face,
    Bumper,
    Trigger,
    Stick,
    DPad,
    Centre,
    Keycap,
    Mouse,
    Unbound,
}

// What a Glyph draws on its shape, besides its text.
internal enum GlyphMark : byte
{
    None,
    Text,
    Cross,
    Ring,
    Square,
    Triangle,
    Dot,
    Press,
    Lines,
    Windows,
    Plus,
    Minus,
    Arrow,
}

// One Glyph: its shape, its mark and the text on it, and its name, which a prompt prints as "[Name]".
// Direction is 0 up, 1 right, 2 down, 3 left, or Glyph.Whole; for a face mark it is the button's position, and for
// the mouse the button lit.
internal readonly record struct Glyph(GlyphShape Shape, GlyphMark Mark, byte Direction, string Text, string Name)
{
    public const byte Whole = 255;

    public static Glyph Unbound { get; } = new(GlyphShape.Unbound, GlyphMark.Text, Whole, "-", "Unbound");
}

// The pure rules: which family a pad gets, and which Glyph a Device Input shows in a family.
internal static class Glyphs
{
    private static readonly string[] XboxFaces = ["A", "B", "X", "Y"];
    private static readonly string[] SwitchFaces = ["B", "A", "Y", "X"];
    private static readonly string[] PlayStationFaces = ["Cross", "Circle", "Square", "Triangle"];
    private static readonly string[] GenericFaces = ["South", "East", "West", "North"];
    private static readonly GlyphMark[] PlayStationMarks = [GlyphMark.Cross, GlyphMark.Ring, GlyphMark.Square, GlyphMark.Triangle];
    private static readonly string[] Directions = ["Up", "Right", "Down", "Left"];

    // The family a pad's type shows: SDL3's face style for it (SDL_GetGamepadFaceStyleForGamepadType). GameCube's
    // A, X, B, Y has no family of its own, so it shows positions.
    public static GlyphFamily FamilyOf(PadType type) => type switch
    {
        PadType.PS3 or PadType.PS4 or PadType.PS5 => GlyphFamily.PlayStation,
        PadType.SwitchPro or PadType.JoyConLeft or PadType.JoyConRight or PadType.JoyConPair => GlyphFamily.Switch,
        PadType.GameCube => GlyphFamily.GenericPad,
        _ => GlyphFamily.Xbox,
    };

    // Keys or the mouse in use show keycaps whatever the override says (Steam Deck: Glyphs match the inputs used).
    public static GlyphFamily Family(ActiveDevice device, PadType lastPad, GlyphFamily? padGlyphs) =>
        device == ActiveDevice.Gamepad ? padGlyphs ?? FamilyOf(lastPad) : GlyphFamily.KeyboardMouse;

    // The kit's Confirm and Back on a pad: South and East, exchanged by the swap setting. SDL3 swaps nothing by
    // region, and its buttons are positional, so a Switch pad confirms with its bottom button, B, unless swapped.
    public static PadButton Confirm(bool swap) => swap ? PadButton.East : PadButton.South;

    public static PadButton Back(bool swap) => swap ? PadButton.South : PadButton.East;

    // The Glyph of one input in a family. Allocates only for names built from a keyboard label.
    public static Glyph For(DeviceInput input, GlyphFamily family, IPlatform platform) => input.Kind switch
    {
        DeviceInputKind.Key => Keycap(platform.KeyLabel((Key)input.Code)),
        DeviceInputKind.MouseButton => Mouse((MouseButton)input.Code),
        DeviceInputKind.MouseMotion => new Glyph(GlyphShape.Mouse, GlyphMark.None, Glyph.Whole, "", "Mouse"),
        DeviceInputKind.MouseWheel => new Glyph(GlyphShape.Mouse, GlyphMark.Dot, 2, "", "Mouse Wheel"),
        DeviceInputKind.PadButton => Button((PadButton)input.Code, family),
        DeviceInputKind.PadAxis => Axis((PadAxis)input.Code, family),
        DeviceInputKind.PadStick => (PadStick)input.Code == PadStick.Left
            ? new Glyph(GlyphShape.Stick, GlyphMark.Text, Glyph.Whole, "L", "L Stick")
            : new Glyph(GlyphShape.Stick, GlyphMark.Text, Glyph.Whole, "R", "R Stick"),
        _ => Glyph.Unbound,
    };

    private static Glyph Keycap(string label) => new(GlyphShape.Keycap, GlyphMark.Text, Glyph.Whole, label, label);

    private static Glyph Mouse(MouseButton button) => button switch
    {
        MouseButton.Left => new Glyph(GlyphShape.Mouse, GlyphMark.None, 3, "", "Mouse Left"),
        MouseButton.Right => new Glyph(GlyphShape.Mouse, GlyphMark.None, 1, "", "Mouse Right"),
        MouseButton.Middle => new Glyph(GlyphShape.Mouse, GlyphMark.None, 0, "", "Mouse Middle"),
        MouseButton.Back => new Glyph(GlyphShape.Mouse, GlyphMark.Text, Glyph.Whole, "4", "Mouse 4"),
        _ => new Glyph(GlyphShape.Mouse, GlyphMark.Text, Glyph.Whole, "5", "Mouse 5"),
    };

    private static Glyph Button(PadButton button, GlyphFamily family)
    {
        var generic = family == GlyphFamily.GenericPad;
        var sony = family == GlyphFamily.PlayStation;
        var nintendo = family == GlyphFamily.Switch;
        switch (button)
        {
            case <= PadButton.North:
                var position = (int)button;
                var direction = (byte)(button switch { PadButton.South => 2, PadButton.East => 1, PadButton.West => 3, _ => 0 });
                return family switch
                {
                    GlyphFamily.PlayStation => new Glyph(GlyphShape.Face, PlayStationMarks[position], direction, "", PlayStationFaces[position]),
                    GlyphFamily.GenericPad => new Glyph(GlyphShape.Face, GlyphMark.Dot, direction, "", GenericFaces[position]),
                    GlyphFamily.Switch => new Glyph(GlyphShape.Face, GlyphMark.Text, direction, SwitchFaces[position], SwitchFaces[position]),
                    _ => new Glyph(GlyphShape.Face, GlyphMark.Text, direction, XboxFaces[position], XboxFaces[position]),
                };
            case PadButton.LeftShoulder or PadButton.RightShoulder:
                var left = button == PadButton.LeftShoulder;
                var shoulder = sony || generic ? (left ? "L1" : "R1") : nintendo ? (left ? "L" : "R") : (left ? "LB" : "RB");
                return new Glyph(GlyphShape.Bumper, GlyphMark.Text, Glyph.Whole, shoulder, shoulder);
            case PadButton.Back:
                return nintendo
                    ? new Glyph(GlyphShape.Centre, GlyphMark.Minus, Glyph.Whole, "", "-")
                    : new Glyph(GlyphShape.Centre, GlyphMark.Windows, Glyph.Whole, "", sony ? "Create" : generic ? "Back" : "View");
            case PadButton.Start:
                return nintendo
                    ? new Glyph(GlyphShape.Centre, GlyphMark.Plus, Glyph.Whole, "", "+")
                    : new Glyph(GlyphShape.Centre, GlyphMark.Lines, Glyph.Whole, "", sony ? "Options" : generic ? "Start" : "Menu");
            case PadButton.Guide:
                return new Glyph(GlyphShape.Face, GlyphMark.Press, Glyph.Whole, "", "Home");
            case PadButton.LeftStick or PadButton.RightStick:
                var stick = button == PadButton.LeftStick ? "L" : "R";
                var press = sony || generic ? stick + "3" : stick + "S";
                return new Glyph(GlyphShape.Stick, GlyphMark.Press, Glyph.Whole, stick, press);
            default:
                var way = (byte)(button - PadButton.DPadUp);
                return new Glyph(GlyphShape.DPad, GlyphMark.Arrow, way, "", "D-pad " + Directions[way]);
        }
    }

    private static Glyph Axis(PadAxis axis, GlyphFamily family)
    {
        if (axis is PadAxis.LeftTrigger or PadAxis.RightTrigger)
        {
            var left = axis == PadAxis.LeftTrigger;
            var trigger = family switch
            {
                GlyphFamily.PlayStation or GlyphFamily.GenericPad => left ? "L2" : "R2",
                GlyphFamily.Switch => left ? "ZL" : "ZR",
                _ => left ? "LT" : "RT",
            };
            return new Glyph(GlyphShape.Trigger, GlyphMark.Text, Glyph.Whole, trigger, trigger);
        }

        // PadAxis runs up, down, left, right per stick.
        var index = (int)axis % 4;
        var direction = (byte)(index switch { 0 => 0, 1 => 2, 2 => 3, _ => 1 });
        var stick = axis < PadAxis.RightStickUp ? "L" : "R";
        return new Glyph(GlyphShape.Stick, GlyphMark.Arrow, direction, stick, stick + " Stick " + Directions[direction]);
    }
}
