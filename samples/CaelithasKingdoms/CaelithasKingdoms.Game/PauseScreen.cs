using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.UI;
using CaelithasEngine.UI.Bodies;

namespace CaelithasKingdoms.Game;

// The pause Screen over the morning: Escape or Start opens it and Universe Time stops while it shows. Resume (or Escape
// and Start again) goes back to the ground; Planets is the way to other worlds and home; Settings are saved when the player comes
// back from them; Main menu ends the morning.
internal sealed class PauseScreen(GameContext game, DawnScene dawn) : IScreen
{
    private readonly SettingsScreen _settings = new(game, dawn);
    private readonly PlanetTrips _trips = new(dawn);
    private BodyScreen? _planets;
    private bool _saveOnReturn;

    // Where the player is, or which planet is ready: made again when that changes.
    private (OtherWorld? Away, OtherWorld? Last, BodyTripState State) _said;
    private string _where = "You are at home.";

    public void Draw(Ui ui)
    {
        if (_saveOnReturn)
        {
            _saveOnReturn = false;
            game.Settings.Save();
        }

        ui.Title("Paused");
        if (!dawn.IsOnBody)
        {
            ui.Text(Where());
        }

        if (ui.Button("Resume"))
        {
            ui.Close();
        }

        if (!dawn.IsOnBody && ui.Button("Planets"))
        {
            // Kept, as it knows what the player made.
            ui.Show(_planets ??= new BodyScreen(_trips, new BodyScreenOptions { Examples = Planets.Examples, Orbit = BodyOrbit.Of(dawn.World!.System, Planets.OrbitOf) }));
        }

        if (dawn.Away is not null && ui.Button("Go home"))
        {
            dawn.GoHome();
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

    private string Where()
    {
        var last = dawn.LastPlanet;
        var now = (dawn.Away, last, last is null ? BodyTripState.None : dawn.TripTo(last.Planet!).State);
        if (now != _said)
        {
            _said = now;
            _where = now switch
            {
                (_, { } next, BodyTripState.Leaving) => $"You leave for {next.Name} as soon as it is ready.",
                (_, { } next, BodyTripState.Ready) => $"{next.Name} is ready: you can go there.",
                (_, { } next, BodyTripState.Making) => $"{next.Name} is being made.",
                (_, { } next, BodyTripState.Failed) => $"{next.Name} could not be made.",
                ({ } away, _, _) => $"You are on {away.Name}.",
                _ => "You are at home.",
            };
        }

        return _where;
    }
}
