using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.UI;

namespace CaelithasKingdoms.Game;

// Settings apply as the player changes them (docs/research/settings-menus.md); the main menu saves them on return.
// The art style and the Graphics Quality apply to the morning at once, and a new Quality places the forest again.
internal sealed class SettingsScreen(GameContext game, DawnScene dawn) : IScreen
{
    // In Shading order.
    private static readonly string[] Styles = ["Photoreal", "Anime"];

    // In GraphicsQuality order.
    private static readonly string[] Qualities = ["Software renderer", "Low", "Medium", "High", "Ultra"];

    // In HdrMode order.
    private static readonly string[] HdrModes = ["Automatic", "Off (SDR)", "HDR10", "scRGB"];

    // "Follow the pad", then GlyphFamily's pad families in order.
    private static readonly string[] PadGlyphs = ["Follow the pad", "Xbox", "PlayStation", "Switch", "Generic"];

    private readonly ControlsScreen _controls = new(game);
    private string[]? _skins;

    public void Draw(Ui ui)
    {
        var renderer = game.Rendering;
        ui.Title("Settings");

        _skins ??= SkinNames(ui);
        var skin = SkinIndex(ui);
        if (ui.Dropdown("Skin", ref skin, _skins))
        {
            ui.Skin = ui.Skins[skin];
        }

        var scale = ui.Scale;
        if (ui.Slider("UI scale", ref scale, 0.75f, 2f, 0.25f))
        {
            ui.Scale = scale;
        }

        var swap = ui.SwapConfirmAndBack;
        if (ui.Toggle("Swap Confirm and Back on pads", ref swap))
        {
            ui.SwapConfirmAndBack = swap;
        }

        var glyphs = ui.PadGlyphs is { } family ? (int)family + 1 : 0;
        if (ui.Dropdown("Pad button glyphs", ref glyphs, PadGlyphs))
        {
            ui.PadGlyphs = glyphs == 0 ? null : (GlyphFamily)(glyphs - 1);
        }

        var reduced = ui.ReducedMotion;
        if (ui.Toggle("Reduced motion", ref reduced))
        {
            ui.ReducedMotion = reduced;
        }

        var hdr = (int)renderer.Settings.Hdr;
        if (ui.Dropdown("HDR mode", ref hdr, HdrModes))
        {
            renderer.Hdr = (HdrMode)hdr;
        }

        if (ui.Button("Calibrate HDR"))
        {
            ui.Show(new HdrCalibrationScreen(renderer));
        }

        ui.Tooltip("Sets peak brightness and the brightness of menus. Needs HDR on.");
        var graphics = dawn.Graphics;
        var style = (int)graphics.Value.Shading;
        if (ui.Dropdown("Art style", ref style, Styles))
        {
            graphics.Value = graphics.Value with { Shading = (Shading)style };
            dawn.ApplyGraphics();
        }

        var quality = (int)graphics.Value.Quality;
        if (ui.Dropdown("Graphics quality", ref quality, Qualities))
        {
            graphics.Value = graphics.Value with { Quality = (GraphicsQuality)quality };
            dawn.ApplyGraphics();
        }

        ui.Tooltip("How far and how densely the forest draws, and how fine its shadows and detail are.");
        if (ui.Button("Controls"))
        {
            ui.Show(_controls);
        }

        if (ui.Button("Back"))
        {
            ui.Back();
        }
    }

    private static string[] SkinNames(Ui ui)
    {
        var names = new string[ui.Skins.Count];
        for (var i = 0; i < names.Length; i++)
        {
            names[i] = ui.Skins[i].Name;
        }

        return names;
    }

    private static int SkinIndex(Ui ui)
    {
        for (var i = 0; i < ui.Skins.Count; i++)
        {
            if (ReferenceEquals(ui.Skins[i], ui.Skin))
            {
                return i;
            }
        }

        return 0;
    }
}
