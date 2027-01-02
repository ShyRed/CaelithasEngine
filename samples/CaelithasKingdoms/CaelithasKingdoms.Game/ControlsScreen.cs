using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.UI;

namespace CaelithasKingdoms.Game;

// One rebinding row per Action and device family, each showing its Glyphs, and a reset for all of them. A change is
// kept in the settings' ActionSettings section at once; the main menu saves the file.
internal sealed class ControlsScreen(GameContext game) : IScreen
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
        changed |= Row(ui, "Look from behind: keyboard", "Look from behind: pad", KingdomsActions.SwitchView);
        changed |= Row(ui, "Look around while riding: keyboard", "Look around while riding: pad", KingdomsActions.LookFreely);

        // On a pad the stick's tilt picks the gait.
        changed |= ui.Rebinding("Faster while riding: keyboard", new BindingSlot(KingdomsActions.Faster, DeviceFamily.KeyboardMouse, 0));
        changed |= ui.Rebinding("Slower while riding: keyboard", new BindingSlot(KingdomsActions.Slower, DeviceFamily.KeyboardMouse, 0));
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
