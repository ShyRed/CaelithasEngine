using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering;

namespace CaelithasEngine.UI;

/// <summary>Draws Dear ImGui in the main window with the engine's own renderer, fed by the Platform's input, and the UI kit.</summary>
/// <remarks>
/// Requires <c>UseRendering()</c>. Start creates the <see cref="ImGuiHost"/> and adds it to the renderer as its UI
/// source, so the UI pass builds and draws ImGui each Frame into the UI target, which the final pass shows at paper
/// white. Game code shows its Screens through the UI kit, <c>game.Ui</c>, which draws before any other part. Debug
/// windows reach the host as <c>game.ImGui</c> and add their <see cref="IImGuiDrawer"/>s there.
/// </remarks>
public sealed class ImGuiFeature : Feature
{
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
        var host = new ImGuiHost(game.Platform, renderer.MainWindow, game.Client, game.Time);
        game.Services.Add(host);
        game.Services.Add(new Ui(host));
        renderer.AddUi(host);
    }
}

/// <summary>The <c>Use…</c> call for Dear ImGui.</summary>
public static class ImGuiFeatures
{
    /// <summary>Draws Dear ImGui in the main window.</summary>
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
    public static EngineAppBuilder UseImGui(this EngineAppBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Use(new ImGuiFeature());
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
