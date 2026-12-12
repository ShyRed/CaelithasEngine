using System.Text.Json.Serialization;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Output;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering;

/// <summary>The player's rendering settings. Read from the settings file's <c>RenderingSettings</c> section.</summary>
public sealed record RenderingSettings
{
    /// <summary>Whether to show HDR, and which kind. Defaults to <see cref="HdrMode.Auto"/>: HDR whenever the display offers it.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<HdrMode>))]
    public HdrMode Hdr { get; init; } = HdrMode.Auto;

    /// <summary>Part of the name of the GPU to render with, such as "RTX"; empty for the best one.</summary>
    public string Device { get; init; } = "";

    /// <summary>The curve from scene light to the display. Defaults to <see cref="Tonemapper.AgX"/>, adapted to the display's peak.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<Tonemapper>))]
    public Tonemapper Tonemapper { get; init; } = Tonemapper.AgX;

    /// <summary>The brightness of SDR white and the UI in HDR, in nits; 0 to use the display's, or 203 where the OS has none.</summary>
    public float PaperWhiteNits { get; init; }

    /// <summary>The display's peak in HDR, in nits; 0 to use the display's, or 1000 where the OS has none.</summary>
    public float PeakNits { get; init; }
}

/// <summary>How the game sets up rendering in code.</summary>
public sealed record RenderingOptions
{
    /// <summary>The main window the renderer opens and draws into.</summary>
    public WindowOptions MainWindow { get; init; } = new() { Title = "CaelithasEngine" };

    /// <summary>Whether to run under the Vulkan validation layer, with synchronization validation. <c>--validation</c> on the command line turns it on too.</summary>
    public bool Validation { get; init; }
}

/// <summary>Opens the main window, chooses the GPU and renders the render graph into the window's swapchain each Frame.</summary>
/// <remarks>
/// Requires <c>UsePlatform()</c>, which polls the window, and <c>UseAssets()</c>, whose Asset Cache keeps compiled shaders
/// and the pipeline cache. Start opens the main window through the Platform, creates the Vulkan device, the window's
/// swapchain and the render graph, and adds the Frame System that renders. Game code reaches the
/// <see cref="Renderer"/> as <c>game.Rendering</c>. Fails at start, naming each device's gap, on a machine with no
/// acceptable GPU.
/// </remarks>
/// <param name="options">The main window and validation, or <see langword="null"/> for the defaults.</param>
public sealed class RenderingFeature(RenderingOptions? options) : Feature
{
    /// <inheritdoc/>
    public override string UseCall => "UseRendering()";

    /// <inheritdoc/>
    public override ProcessRoles Roles => ProcessRoles.Client;

    /// <inheritdoc/>
    protected override void Validate(FeatureCheck check)
    {
        check.Require<PlatformFeature>("UsePlatform()");
        check.Require<AssetsFeature>("UseAssets()");
    }

    /// <inheritdoc/>
    protected override void Start(GameContext game)
    {
        var settings = game.Settings.Section(RenderingSettingsJson.Default.RenderingSettings).Value;
        var chosen = options ?? new RenderingOptions();
        if (!chosen.Validation && game.Args.Contains("--validation"))
        {
            chosen = chosen with { Validation = true };
        }

        var renderer = new Renderer(game.Platform, game.Assets, chosen, settings, game.Logging.CreateLogger("CaelithasEngine.Rendering"));
        game.Services.Add(renderer);
        game.Client.Add(new RenderSystem(renderer));
    }

    private sealed class RenderSystem(Renderer renderer) : IFrameSystem
    {
        [Core.Analysis.HotPath]
        public void Frame(in FrameContext frame) => renderer.RenderFrame();
    }
}

/// <summary>The <c>Use…</c> call for the Rendering Feature.</summary>
public static class RenderingFeatures
{
    /// <summary>Opens the main window and renders into it with Vulkan.</summary>
    /// <example>
    /// <code>
    /// using var app = EngineApp.CreateBuilder(args)
    ///     .UseClient(Menu.Map)
    ///     .UsePlatform()
    ///     .UseAssets()
    ///     .UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = "Caelithas" } })
    ///     .Build();
    /// app.Run();
    /// </code>
    /// </example>
    public static EngineAppBuilder UseRendering(this EngineAppBuilder builder, RenderingOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Use(new RenderingFeature(options));
    }
}

/// <summary>The Rendering services on the <see cref="GameContext"/>.</summary>
public static class RenderingServices
{
    extension(GameContext game)
    {
        /// <summary>The renderer: the GPU, the main window and its swapchain. Get it in a Feature's <c>Start</c> and keep it.</summary>
        /// <exception cref="InvalidOperationException">The app doesn't use the Rendering Feature.</exception>
        public Renderer Rendering => game.Services.TryGet<Renderer>(out var renderer)
            ? renderer
            : throw new InvalidOperationException(
                "The app has no renderer. Call builder.UseRendering(), and require RenderingFeature in Validate.");
    }
}

[JsonSerializable(typeof(RenderingSettings))]
internal sealed partial class RenderingSettingsJson : JsonSerializerContext;
