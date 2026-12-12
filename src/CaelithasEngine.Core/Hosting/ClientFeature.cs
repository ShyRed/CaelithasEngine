using CaelithasEngine.Core.Actions;

namespace CaelithasEngine.Core.Hosting;

/// <summary>Makes the app a client: it creates the <see cref="Hosting.Client"/>, which runs the Frame on the main thread.</summary>
/// <remarks>
/// Added by <see cref="CoreFeatures.UseClient"/>. The host creates the <see cref="GameContext.Frame"/> scheduler for it.
/// The Local Player's <see cref="PlayerInput"/> gets the game's Action Maps. A command line with <c>--frames N</c> stops
/// the app after N Frames, so a Scripted Run or a smoke test ends by itself. Headless: device input comes from sources
/// such as <c>UsePlatform()</c> or a <see cref="ScriptedInput"/>. Start applies the player's saved Bindings and Toggles,
/// the settings file's <c>ActionSettings</c> section; a rebinding screen saves them back with
/// <c>game.Settings.Section(ActionsJson.Default.ActionSettings).Value = input.ToSettings()</c> and <c>game.Settings.Save()</c>.
/// </remarks>
/// <param name="maps">Every Action Map the Local Player can use.</param>
public sealed class ClientFeature(ActionMap[] maps) : Feature
{
    /// <inheritdoc/>
    public override string UseCall => "UseClient()";

    /// <inheritdoc/>
    public override ProcessRoles Roles => ProcessRoles.Client;

    /// <inheritdoc/>
    protected internal override void Start(GameContext game)
    {
        var limit = CommandLine.Limit(game.Args, "--frames", "Frames");
        var input = new PlayerInput(maps);
        input.ApplySettings(game.Settings.Section(ActionsJson.Default.ActionSettings).Value);
        game.Services.Add(new Client(game, input, limit, game.Logging.CreateLogger("CaelithasEngine.Client")));
    }
}
