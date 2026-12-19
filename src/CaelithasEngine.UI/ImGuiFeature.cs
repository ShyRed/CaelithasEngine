using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.UI;

/// <summary>Draws Dear ImGui in the main window with the engine's own renderer, fed by the Platform's input, and the UI kit.</summary>
/// <remarks>
/// Requires <c>UseRendering()</c>. Start creates the <see cref="ImGuiHost"/> and adds it to the renderer as its UI
/// source, so the UI pass builds and draws ImGui each Frame into the UI target, which the final pass shows at paper
/// white. Game code shows its Screens through the UI kit, <c>game.Ui</c>, which draws before any other part. Debug
/// windows reach the host as <c>game.ImGui</c> and add their <see cref="IImGuiDrawer"/>s there. The kit shows the
/// BRUTAL splash first, unless <see cref="UiOptions.BrutalSplashPermission"/> names the written permission to leave it out. Start applies the player's <see cref="UiSettings"/>.
/// </remarks>
public sealed partial class ImGuiFeature : BrutalSplashFeature
{
    private readonly UiOptions _options;

    /// <summary>Creates the Feature; <c>UseImGui()</c> is the usual way.</summary>
    /// <param name="options">The UI kit's options, or <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentException"><see cref="UiOptions.BrutalSplashPermission"/> is empty or white space, or <see cref="UiOptions.Skins"/> is empty.</exception>
    public ImGuiFeature(UiOptions? options = null)
    {
        _options = options ?? new UiOptions();
        if (_options.BrutalSplashPermission is { } permission && string.IsNullOrWhiteSpace(permission))
        {
            throw new ArgumentException("BrutalSplashPermission names the written permission from Ahwoo Limited, or is null to show the splash.", nameof(options));
        }

        if (_options.Skins is null || _options.Skins.Count == 0 || _options.Skins.Any(skin => skin is null))
        {
            throw new ArgumentException("UiOptions.Skins lists the Skins the player can pick, the default first. Give at least one.", nameof(options));
        }
    }

    /// <inheritdoc/>
    public override string UseCall => "UseImGui()";

    /// <inheritdoc/>
    public override ProcessRoles Roles => ProcessRoles.Client;

    /// <inheritdoc/>
    protected override void Validate(FeatureCheck check) => check.Require<RenderingFeature>("UseRendering()");

    /// <inheritdoc/>
    protected override void Start(GameContext game)
    {
        var renderer = game.Rendering;
        var host = new ImGuiHost(game.Platform, renderer.MainWindow, game.Client, game.Time, renderer.OutputSize);
        game.Services.Add(host);
        var permission = _options.BrutalSplashPermission;
        if (permission is not null)
        {
            LogSplashLeftOut(game.Logging.CreateLogger("CaelithasEngine.UI"), permission);
        }

        var ui = new Ui(host, brutalSplash: permission is null, _options, game.Settings);
        game.Services.Add(ui);
        UiSteps.Add(game.ScriptedRun, () => ui);
        renderer.AddUi(host);
    }

    [LoggerMessage(1, LogLevel.Information, "BRUTAL splash left out under written permission: {Permission}")]
    private static partial void LogSplashLeftOut(ILogger logger, string permission);
}

/// <summary>The <c>Use…</c> call for Dear ImGui.</summary>
public static class ImGuiFeatures
{
    /// <summary>Draws Dear ImGui in the main window, starting with the BRUTAL splash.</summary>
    /// <param name="builder">The app being built.</param>
    /// <param name="options">The UI kit's options, or <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentException"><see cref="UiOptions.BrutalSplashPermission"/> is empty or white space.</exception>
    /// <example>
    /// <code>
    /// using var app = EngineApp.CreateBuilder(args)
    ///     .UseClient()
    ///     .UsePlatform()
    ///     .UseAssets()
    ///     .UseRendering()
    ///     .UseImGui()
    ///     .Build();
    /// app.Context.Ui.Show(new MainMenu());
    /// app.Run();
    /// </code>
    /// </example>
    public static EngineAppBuilder UseImGui(this EngineAppBuilder builder, UiOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Use(new ImGuiFeature(options));
    }
}

/// <summary>The Dear ImGui services on the <see cref="GameContext"/>.</summary>
public static class ImGuiServices
{
    extension(GameContext game)
    {
        /// <summary>Dear ImGui for the main window. Get it in a Feature's <c>Start</c> and add drawers to it.</summary>
        /// <exception cref="InvalidOperationException">The app doesn't use Dear ImGui.</exception>
        public ImGuiHost ImGui => game.Services.TryGet<ImGuiHost>(out var host)
            ? host
            : throw new InvalidOperationException("The app has no Dear ImGui. Call builder.UseImGui(), and require ImGuiFeature in Validate.");

        /// <summary>The UI kit: show the game's Screens here. Get it in a Feature's <c>Start</c>.</summary>
        /// <exception cref="InvalidOperationException">The app doesn't use Dear ImGui.</exception>
        public Ui Ui => game.Services.TryGet<Ui>(out var ui)
            ? ui
            : throw new InvalidOperationException("The app has no UI kit. Call builder.UseImGui(), and require ImGuiFeature in Validate.");
    }
}
