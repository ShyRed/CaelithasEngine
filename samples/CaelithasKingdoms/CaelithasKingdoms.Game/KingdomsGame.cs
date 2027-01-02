using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Core.Settings;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Bodies;
using CaelithasEngine.Rendering.Fsr;
using CaelithasEngine.UI;

namespace CaelithasKingdoms.Game;

/// <summary>The sample game's composition, shared by <c>Program.cs</c> and the tests that run it.</summary>
public static class KingdomsGame
{
    /// <summary>Builds the game: its window, the engine's game defaults, the morning Play starts and the main menu, which shows after the splash.</summary>
    /// <param name="args">The command line, which may hold a Scripted Run and, as <c>--settings Quality=Low</c>, settings for this run alone: they win over the settings file's, which is then never written. <c>--body 47</c> shows a generated body of that Seed, for looking only.</param>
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
        var run = RunSettings.Parse(args);
        var body = BodyOption.Parse(args);
        // The field wall and the ruined tower stand in a game started plainly. A command line asks for them, so every
        // measuring run and still from before them compares with later ones.
        var hasStructures = !Array.Exists(args, static a => a.StartsWith("--", StringComparison.Ordinal)) || args.Contains("--structures");

        // The guard before the tower, in the same way: a run that names them has them.
        var hasGuard = args.Contains("--guard");
        if (hasGuard && !hasStructures)
        {
            throw new ArgumentException("--guard needs the tower they stand at: add --structures.", nameof(args));
        }

        var dawn = new DawnFeature(run, body, hasStructures, hasGuard || !Array.Exists(args, static a => a.StartsWith("--", StringComparison.Ordinal)));
        var walkers = WalkerFeature.Read(args);
        var builder = EngineApp.CreateBuilder(args)
            .SettingsFile(FileSettingsStore.DefaultPath(KingdomsInfo.Title))
            .UseClient(KingdomsActions.OnFoot)
            .UseBodies(new BodiesOptions { IsGroundCached = body is not { IsFresh: true } })
            .Use(dawn)
            .UseWalkers(walkers, hasStructures, WalkerFeature.ReadHinds(args), WalkerFeature.ReadHorses(args))
            // The banner, the animals and the people arrive while the player walks.
            .UseRendering(new RenderingOptions { MainWindow = MainWindow(args), PosedMeshes = true })
            .UseBodyDrawing()
            .UseGameDefaults()
            // FSR 3.1, which RenderingSettings.Upscaler "fsr" picks in place of TAA's own upscale.
            .UseFsr();
        configure?.Invoke(builder);
        if (run.IsSet && builder.SettingsStore is { } store)
        {
            builder.SettingsStore = new ReadOnlySettingsStore(store);
        }

        var app = builder.Build();
        var scene = dawn.Scene!;
        var gpu = app.Context.Rendering.Gpu.Info;
        scene.AutomaticQuality = AutomaticQuality.For(gpu, app.Context.ScriptedRun.IsActive);
        if (scene.Graphics.Value.Quality is null)
        {
            DawnFeature.LogAutomaticQuality(app.Context.Logging.CreateLogger("CaelithasKingdoms.Dawn"), scene.AutomaticQuality, gpu.Name, gpu.Kind, gpu.DeviceLocalBytes >> 20);
        }

        scene.Menu = new MainMenuScreen(app.Context, scene);
        app.Context.Ui.Show(scene.Menu);
        return app;
    }

    // The player's window keeps its apparent size on a scaled display (#237). A run that measures, captures or ends by
    // itself keeps 1280 x 720 pixels on every machine, so its numbers and pictures compare.
    internal static WindowOptions MainWindow(string[] args) => new()
    {
        Title = KingdomsInfo.Title,
        IsScaledToDisplay = !Array.Exists(
            args, static arg => arg is "--output-size" or "--measure" or "--screenshot" or "--record" or "--gpu-timing" or "--quit" or "--timeout"),
    };

    /// <summary>Runs the game until it stops, then saves the settings, so closing the window inside Settings keeps them. A Scripted Run saves nothing here (#271): its steps, a measuring run's segments included, are not the player, and the settings file stays as the player left it. The Settings screen saves when the player returns from it, a Scripted Run's visit included.</summary>
    /// <returns>The exit code for <c>Main</c>.</returns>
    public static int Run(EngineApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var code = app.Run();

        // A run that ended inside a segmented --measure keeps the player's settings, not its segment's.
        if (app.Context.Services.TryGet<MeasuredSettings>(out var measured))
        {
            measured.Restore();
        }

        // A Scripted Run's steps change settings the player never chose; they must not reach the player's file (#271).
        if (!app.Context.ScriptedRun.IsActive)
        {
            app.Context.Settings.Save();
        }

        return code;
    }
}
