using CaelithasEngine.UI;

namespace CaelithasKingdoms.Game;

// How the player looks around. It applies at once; the main menu saves the file.
internal sealed class CameraScreen(DawnScene dawn) : IScreen
{
    public void Draw(Ui ui)
    {
        ui.Title("Camera");
        var controls = dawn.Controls;
        var view = controls.Value.FieldOfViewDegrees;
        if (ui.Slider("Field of view", ref view, KingdomsControls.LeastFieldOfView, KingdomsControls.MostFieldOfView, 5))
        {
            controls.Value = controls.Value with { FieldOfViewDegrees = view };
            dawn.ApplyControls();
        }

        ui.Tooltip("How much you see from bottom to top, in degrees.");
        var (mouse, stick) = (controls.Value.MouseSpeed, controls.Value.StickSpeed);
        if (ui.Slider("Mouse speed", ref mouse, 0.25f, 3f, 0.25f) | ui.Slider("Stick speed", ref stick, 0.25f, 3f, 0.25f))
        {
            controls.Value = controls.Value with { MouseSpeed = mouse, StickSpeed = stick };
        }

        var (mouseInverted, stickInverted) = (controls.Value.IsMouseInverted, controls.Value.IsStickInverted);
        if (ui.Toggle("Invert the mouse up and down", ref mouseInverted) | ui.Toggle("Invert the stick up and down", ref stickInverted))
        {
            controls.Value = controls.Value with { IsMouseInverted = mouseInverted, IsStickInverted = stickInverted };
        }

        var isBehind = controls.Value.IsCameraBehind;
        if (ui.Toggle("Look from behind", ref isBehind))
        {
            controls.Value = controls.Value with { IsCameraBehind = isBehind };
        }

        ui.Tooltip("Stands behind you instead of at your eyes. The wheel goes nearer and farther.");
        if (ui.Button("Back"))
        {
            ui.Back();
        }
    }
}
