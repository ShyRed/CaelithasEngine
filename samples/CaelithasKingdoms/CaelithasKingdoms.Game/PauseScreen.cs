using CaelithasEngine.Core.Hosting;
using CaelithasEngine.UI;

namespace CaelithasKingdoms.Game;

// The pause Screen over the morning: Escape or Start opens it and Universe Time stops while it shows. Resume (or Escape
// and Start again) goes back to the ground; Settings are saved when the player comes back from them; Main menu ends the
// morning.
internal sealed class PauseScreen(GameContext game, DawnScene dawn) : IScreen
{
    private readonly SettingsScreen _settings = new(game, dawn);
    private bool _saveOnReturn;

    public void Draw(Ui ui)
    {
        if (_saveOnReturn)
        {
            _saveOnReturn = false;
            game.Settings.Save();
        }

        ui.Title("Paused");
        if (ui.Button("Resume"))
        {
            ui.Close();
        }

        if (ui.Button("Settings"))
        {
            ui.Show(_settings);
            _saveOnReturn = true;
        }

        if (ui.Button("Main menu"))
        {
            dawn.RequestMenu();
        }
    }
}
