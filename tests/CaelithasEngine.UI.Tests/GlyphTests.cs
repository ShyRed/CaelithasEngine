using CaelithasEngine.Core.Actions;
using CaelithasEngine.Platform;

namespace CaelithasEngine.UI.Tests;

// Glyphs and prompts (ui-and-input.md, Glyphs): the family from the pad in use or the override, the Glyph each
// family shows for a Binding, and prompts that follow layout changes and rebinds. A Glyph prints as its name in
// brackets, so "[Cross] Open" is a prompt whose Glyph draws the cross symbol.
[Collection(SerialTests.Name)]
public sealed class GlyphTests : IDisposable
{
    private readonly UiTestHost _host = new(maps: [Gameplay.Map]);

    public GlyphTests()
    {
        _host.Ui.Show(new Blank());
        _host.RunFrame();
    }

    // The family comes from SDL3's type of the pad used last (unknown pads look like Xbox ones), or the override;
    // keys or the mouse in use show keyboard and mouse Glyphs whatever the override says.
    [Theory]
    [InlineData(PadType.Unknown, null, false, GlyphFamily.Xbox)]
    [InlineData(PadType.Standard, null, false, GlyphFamily.Xbox)]
    [InlineData(PadType.Xbox360, null, false, GlyphFamily.Xbox)]
    [InlineData(PadType.XboxOne, null, false, GlyphFamily.Xbox)]
    [InlineData(PadType.PS3, null, false, GlyphFamily.PlayStation)]
    [InlineData(PadType.PS4, null, false, GlyphFamily.PlayStation)]
    [InlineData(PadType.PS5, null, false, GlyphFamily.PlayStation)]
    [InlineData(PadType.SwitchPro, null, false, GlyphFamily.Switch)]
    [InlineData(PadType.JoyConLeft, null, false, GlyphFamily.Switch)]
    [InlineData(PadType.JoyConRight, null, false, GlyphFamily.Switch)]
    [InlineData(PadType.JoyConPair, null, false, GlyphFamily.Switch)]
    [InlineData(PadType.GameCube, null, false, GlyphFamily.GenericPad)]
    [InlineData(PadType.XboxOne, GlyphFamily.PlayStation, false, GlyphFamily.PlayStation)]
    [InlineData(PadType.PS5, GlyphFamily.GenericPad, false, GlyphFamily.GenericPad)]
    [InlineData(PadType.PS5, null, true, GlyphFamily.KeyboardMouse)]
    [InlineData(PadType.PS5, GlyphFamily.Switch, true, GlyphFamily.KeyboardMouse)]
    public void Family_FollowsThePadUsedLastOrTheOverride(PadType pad, GlyphFamily? padGlyphs, bool keysLast, GlyphFamily expected)
    {
        Assert.Equal(GlyphFamily.KeyboardMouse, _host.Ui.GlyphFamily);
        _host.Platform.ConnectPad(pad);
        _host.Ui.PadGlyphs = padGlyphs;
        _host.Tap(PadButton.DPadDown);
        if (keysLast)
        {
            _host.Tap(Key.Down);
        }

        Assert.Equal(expected, _host.Ui.GlyphFamily);
    }

    // Each family names the bound input its own way; Confirm and Back are the kit's own buttons, which the swap
    // setting exchanges. Face Glyphs are positional, as SDL3 labels them, so South is B on a Switch pad.
    [Theory]
    [InlineData(GlyphFamily.Xbox, false, "{Interact} Open", "[A] Open")]
    [InlineData(GlyphFamily.PlayStation, false, "{Interact} Open", "[Cross] Open")]
    [InlineData(GlyphFamily.Switch, false, "{Interact} Open", "[B] Open")]
    [InlineData(GlyphFamily.GenericPad, false, "{Interact} Open", "[South] Open")]
    [InlineData(GlyphFamily.KeyboardMouse, false, "{Interact} Open", "[E] Open")]
    [InlineData(GlyphFamily.Xbox, false, "{Confirm} Select {Back} Back", "[A] Select [B] Back")]
    [InlineData(GlyphFamily.Xbox, true, "{Confirm} Select {Back} Back", "[B] Select [A] Back")]
    [InlineData(GlyphFamily.Switch, false, "{Confirm} Select {Back} Back", "[B] Select [A] Back")]
    [InlineData(GlyphFamily.Switch, true, "{Confirm} Select {Back} Back", "[A] Select [B] Back")]
    [InlineData(GlyphFamily.PlayStation, true, "{Confirm} Select {Back} Back", "[Circle] Select [Cross] Back")]
    [InlineData(GlyphFamily.KeyboardMouse, true, "{Confirm} Select {Back} Back", "[Enter] Select [Escape] Back")]
    [InlineData(GlyphFamily.Xbox, false, "{Throw}, {Aim} and {Gameplay/Map}", "[RT], [LB] and [View]")]
    [InlineData(GlyphFamily.PlayStation, false, "{Throw}, {Aim} and {Gameplay/Map}", "[R2], [L1] and [Create]")]
    [InlineData(GlyphFamily.Switch, false, "{Throw}, {Aim} and {Gameplay/Map}", "[ZR], [L] and [-]")]
    [InlineData(GlyphFamily.GenericPad, false, "{Throw}, {Aim} and {Gameplay/Map}", "[R2], [L1] and [Back]")]
    [InlineData(GlyphFamily.KeyboardMouse, false, "{Throw}, {Aim} and {Gameplay/Map}", "[Mouse Left], [Mouse Right] and [M]")]
    [InlineData(GlyphFamily.Xbox, false, "{Move} Walk, {Look} look, {Step}", "[L Stick] Walk, [R Stick Up] look, [D-pad Left]")]
    [InlineData(GlyphFamily.KeyboardMouse, false, "{Move} Walk, {Look} look, {Step}", "[W][S][A][D] Walk, [Mouse Middle] look, [Unbound]")]
    [InlineData(GlyphFamily.Xbox, false, "{Missing} stays, {{braces}} too", "{Missing} stays, {braces} too")]
    [InlineData(GlyphFamily.Xbox, false, "{ {Interact} Open}", "{ [A] Open}")]
    public void Prompt_ShowsTheFamilysGlyphForEachMarker(GlyphFamily family, bool swap, string text, string expected)
    {
        UseFamily(family);
        _host.Ui.SwapConfirmAndBack = swap;

        Assert.Equal(expected, _host.Ui.Format(text).ToString());
    }

    // Keycaps name keys by the player's layout and change with it, and a rebind shows at once.
    [Fact]
    public void Prompt_AfterALayoutChangeOrARebind_ShowsTheNewKey()
    {
        UseFamily(GlyphFamily.KeyboardMouse);
        Assert.Equal("[E] Open", _host.Ui.Format("{Interact} Open").ToString());

        _host.Platform.ChangeLayout((Key.E, "É"));
        _host.RunFrame();
        Assert.Equal("[É] Open", _host.Ui.Format("{Interact} Open").ToString());

        _host.Input.Rebind(new BindingSlot(Gameplay.Interact, DeviceFamily.KeyboardMouse, 0), Key.F);
        Assert.Equal("[F] Open", _host.Ui.Format("{Interact} Open").ToString());
    }

    public void Dispose() => _host.Dispose();

    private void UseFamily(GlyphFamily family)
    {
        if (family == GlyphFamily.KeyboardMouse)
        {
            _host.Tap(Key.Down);
            return;
        }

        _host.Platform.ConnectPad(PadType.XboxOne);
        _host.Ui.PadGlyphs = family;
        _host.Tap(PadButton.DPadDown);
    }

    private static class Gameplay
    {
        public static readonly ActionMap Map = new("Gameplay");
        public static readonly ButtonAction Interact = new(Map, "Interact", Key.E, PadButton.South);
        public static readonly ButtonAction Throw = new(Map, "Throw", MouseButton.Left, PadAxis.RightTrigger);
        public static readonly ButtonAction Aim = new(Map, "Aim", MouseButton.Right, PadButton.LeftShoulder);
        public static readonly ButtonAction Open = new(Map, "Map", Key.M, PadButton.Back);
        public static readonly Axis2DAction Move = new(Map, "Move", Binding.Wasd, DeviceInput.LeftStick);
        public static readonly ButtonAction Look = new(Map, "Look", MouseButton.Middle, PadAxis.RightStickUp);
        public static readonly ButtonAction Step = new(Map, "Step", PadButton.DPadLeft);
    }

    private sealed class Blank : IScreen
    {
        public void Draw(Ui ui) => ui.Button("Nothing");
    }
}
