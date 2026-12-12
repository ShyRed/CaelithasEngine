using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Core.Settings;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering;
using CaelithasEngine.UI;

namespace CaelithasKingdoms.Game;

/// <summary>The sample game's composition, shared by <c>Program.cs</c> and the tests that run it.</summary>
public static class KingdomsGame
{
    /// <summary>Builds the game: its window, the engine's game defaults and the main menu, which shows after the splash.</summary>
    /// <param name="args">The command line, which may hold a Scripted Run.</param>
    /// <param name="configure">
    /// Runs last before <c>Build()</c>, so it can replace a Feature or the settings file; tests use it for an in-memory
    /// settings store and their own asset folders.
    /// </param>
    /// <example>
    /// <code>
    /// using var app = KingdomsGame.Build(args);
    /// return KingdomsGame.Run(app);
    /// </code>
    /// </example>
    public static EngineApp Build(string[] args, Action<EngineAppBuilder>? configure = null)
    {
        var builder = EngineApp.CreateBuilder(args)
            .SettingsFile(FileSettingsStore.DefaultPath(KingdomsInfo.Title))
            .UseClient(KingdomsActions.OnFoot)
            .UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = KingdomsInfo.Title } })
            .UseGameDefaults();
        configure?.Invoke(builder);
        var app = builder.Build();
        app.Context.Ui.Show(new MainMenuScreen(app.Context));
        return app;
    }

    /// <summary>Runs the game until it stops, then saves the settings, so closing the window inside Settings keeps them.</summary>
    /// <returns>The exit code for <c>Main</c>.</returns>
    public static int Run(EngineApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var code = app.Run();
        app.Context.Settings.Save();
        return code;
    }
}
