using CaelithasEngine.Core.Hosting;
using CaelithasEngine.UI;

namespace CaelithasKingdoms.Game;

// The main menu: Play (focused first, a placeholder until M2), Settings, Credits and Quit. Settings are saved to the
// settings file when the player comes back from Settings, however they leave it.
internal sealed class MainMenuScreen(GameContext game) : IScreen
{
    private static readonly Dialog Play = new("Not built yet", "Play arrives with the first Realm to explore, in the next milestone.")
    {
        Confirm = "OK",
        Cancel = null,
    };

    private static readonly Dialog Quit = new("Quit Caelithas Kingdoms?")
    {
        Confirm = "Quit to desktop",
        IsDestructive = true,
    };

    private readonly SettingsScreen _settings = new(game);
    private readonly CreditsScreen _credits = new(Credits.Load());
    private bool _saveOnReturn;

    public void Draw(Ui ui)
    {
        if (_saveOnReturn)
        {
            _saveOnReturn = false;
            game.Settings.Save();
        }

        ui.Title(KingdomsInfo.Title);
        if (ui.Button("Play"))
        {
            ui.Open(Play);
        }

        if (ui.Button("Settings"))
        {
            ui.Show(_settings);
            _saveOnReturn = true;
        }

        if (ui.Button("Credits"))
        {
            ui.Show(_credits);
        }

        if (ui.Button("Quit"))
        {
            ui.Open(Quit);
        }

        ui.Dialog(Play);
        if (ui.Dialog(Quit) == DialogAnswer.Confirmed)
        {
            game.RequestStop();
        }
    }
}
