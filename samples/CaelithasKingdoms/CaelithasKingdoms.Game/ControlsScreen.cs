using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.UI;

namespace CaelithasKingdoms.Game;

// One rebinding row per Action and device family, each showing its Glyphs, and a reset for all of them. A change is
// kept in the settings' ActionSettings section at once; the main menu saves the file.
internal sealed class ControlsScreen(GameContext game, DawnScene dawn) : IScreen
{
    private static readonly Dialog Reset = new("Reset all controls?", "Every Action goes back to its default keys and buttons.")
    {
        Confirm = "Reset",
        IsDestructive = true,
    };

    public void Draw(Ui ui)
    {
        ui.Title("Controls");
        var changed = Row(ui, "Jump: keyboard", "Jump: pad", KingdomsActions.Jump);
        changed |= Row(ui, "Interact: keyboard", "Interact: pad", KingdomsActions.Interact);
        changed |= Row(ui, "Sprint: keyboard", "Sprint: pad", KingdomsActions.Sprint);
        changed |= Row(ui, "Map: keyboard", "Map: pad", KingdomsActions.OpenMap);
        changed |= Row(ui, "Time warp: keyboard", "Time warp: pad", KingdomsActions.TimeWarp);
        var look = dawn.Controls;
        var (mouse, stick) = (look.Value.MouseSpeed, look.Value.StickSpeed);
        if (ui.Slider("Mouse speed", ref mouse, 0.25f, 3f, 0.25f) | ui.Slider("Stick speed", ref stick, 0.25f, 3f, 0.25f))
        {
            look.Value = look.Value with { MouseSpeed = mouse, StickSpeed = stick };
        }

        var (mouseInverted, stickInverted) = (look.Value.IsMouseInverted, look.Value.IsStickInverted);
        if (ui.Toggle("Invert the mouse up and down", ref mouseInverted) | ui.Toggle("Invert the stick up and down", ref stickInverted))
        {
            look.Value = look.Value with { IsMouseInverted = mouseInverted, IsStickInverted = stickInverted };
        }

        if (ui.Button("Reset all controls"))
        {
            ui.Open(Reset);
        }

        if (ui.Button("Back"))
        {
            ui.Back();
        }

        if (ui.Dialog(Reset) == DialogAnswer.Confirmed)
        {
            game.Client.Input.ResetBindings();
            changed = true;
        }

        if (changed)
        {
            game.Settings.Section(ActionsJson.Default.ActionSettings).Value = game.Client.Input.ToSettings();
        }
    }

    private static bool Row(Ui ui, string keys, string pad, ButtonAction action) =>
        ui.Rebinding(keys, new BindingSlot(action, DeviceFamily.KeyboardMouse, 0))
        | ui.Rebinding(pad, new BindingSlot(action, DeviceFamily.Gamepad, 0));
}
