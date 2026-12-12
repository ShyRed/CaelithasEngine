using Brutal.Numerics;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Platform;

namespace CaelithasEngine.UI.Tests;

// Rules 7 and 8 for the Skins the engine ships: contrast of every pair the kit draws, and body text height.
[Collection(SerialTests.Name)]
public sealed class SkinTests(ITestOutputHelper output)
{
    public static TheoryData<string> Skins => ["Light", "Dark"];

    // Body text 7:1 on every surface it sits on (WCAG 1.4.6, the Xbox high-contrast tier); marks 3:1 (WCAG 1.4.11).
    // APCA's Lc is reported beside, as a second opinion that fails nothing.
    [Theory]
    [MemberData(nameof(Skins))]
    public void Contrast_EveryPairTheKitDraws_Reaches7To1ForTextAnd3To1ForMarks(string name)
    {
        var palette = SkinNamed(name).Palette;
        (string Pair, Srgb Front, Srgb Back, double Minimum)[] pairs =
        [
            ("text on background", palette.Text, palette.Background, 7),
            ("text on panel", palette.Text, palette.Panel, 7),
            ("text on control", palette.Text, palette.Control, 7),
            ("text on focused control", palette.Text, palette.ControlFocused, 7),
            ("text on accent", palette.OnAccent, palette.Accent, 7),
            ("accent mark on control", palette.Accent, palette.Control, 3),
            ("accent mark on focused control", palette.Accent, palette.ControlFocused, 3),
            ("accent mark on its track", palette.Accent, palette.Background, 3),
            ("focus ring on background", palette.Focus, palette.Background, 3),
            ("focus ring on panel", palette.Focus, palette.Panel, 3),
        ];

        foreach (var (pair, front, back, minimum) in pairs)
        {
            output.WriteLine($"{name} {pair}: {Contrast.Ratio(front, back):0.0}:1, APCA Lc {Contrast.Apca(front, back):0}");
        }

        Assert.All(pairs, pair => Assert.True(
            Contrast.Ratio(pair.Front, pair.Back) >= pair.Minimum,
            $"{name} {pair.Pair}: {Contrast.Ratio(pair.Front, pair.Back):0.00}:1 is below {pair.Minimum}:1."));
    }

    // Body text height, measured from the baked glyphs (top of 'd' to the bottom of 'p'): at least 18 px, and at least
    // 1.7% of the window height at a desk or 2.4% once a pad is in use (ui-accessibility.md, section 2).
    [Theory]
    [InlineData("Light", 1280, 800, false)]
    [InlineData("Light", 1920, 1080, true)]
    [InlineData("Dark", 1280, 800, true)]
    [InlineData("Dark", 1920, 1080, false)]
    [InlineData("Dark", 3840, 2160, true)]
    public void BodyText_AtEachWindowSize_IsTallEnough(string name, int width, int height, bool pad)
    {
        using var host = new UiTestHost(new int2(width, height));
        host.Ui.Skin = SkinNamed(name);
        host.Ui.Show(new Words());
        host.RunFrames(2);
        if (pad)
        {
            host.Platform.ConnectPad(PadType.Xbox360);
            host.Tap(PadButton.DPadDown);
        }

        var measured = host.Ui.MeasuredBodyHeight;
        output.WriteLine($"{name} {width}x{height} {(pad ? "pad" : "desk")}: body text {measured:0.0} px");

        Assert.InRange(measured, Math.Max(18f, height * (pad ? 0.024f : 0.017f)), float.MaxValue);
    }

    private static Skin SkinNamed(string name) => name == "Light" ? Skin.Light : Skin.Dark;

    private sealed class Words : IScreen
    {
        public void Draw(Ui ui)
        {
            ui.Title("Settings");
            ui.Text("The quick brown fox jumps over the lazy dog.");
            ui.Button("Done");
        }
    }
}
