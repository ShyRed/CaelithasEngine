using System.Text.Json.Serialization;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Output;
using CaelithasEngine.Rendering.Screenshots;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering;

/// <summary>The player's rendering settings. Read from the settings file's <c>RenderingSettings</c> section; change them at run time with <see cref="Renderer.Settings"/>.</summary>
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

    /// <summary>
    /// Why this app shows no BRUTAL splash although it renders, such as <c>"Engine test, not distributed"</c>; null
    /// (the default) to require a <see cref="BrutalSplashFeature"/>, which <c>UseImGui()</c> is.
    /// </summary>
    /// <remarks>
    /// The BRUTAL License v1.0 (2.2) asks every distributed product with graphics to show BRUTAL's logo before
    /// gameplay, unless Ahwoo Limited gave written permission. A game leaves the splash out with
    /// <c>UiOptions.BrutalSplashPermission</c> instead; this is for engine tests and tools that are not products.
    /// </remarks>
    public string? NoBrutalSplash { get; init; }
}

/// <summary>
/// A Feature that shows BRUTAL's logo before gameplay, as the BRUTAL License v1.0 (2.2) asks of every product with
/// graphics. <c>UseImGui()</c> adds one. <see cref="RenderingFeature"/> fails <c>Build()</c> without it.
/// </summary>
public abstract class BrutalSplashFeature : Feature;

/// <summary>Opens the main window, chooses the GPU and renders the render graph into the window's swapchain each Frame.</summary>
/// <remarks>
/// Requires <c>UsePlatform()</c>, which polls the window, and <c>UseAssets()</c>, whose Asset Cache keeps compiled shaders
/// and the pipeline cache, and a <see cref="BrutalSplashFeature"/> such as <c>UseImGui()</c> unless
/// <see cref="RenderingOptions.NoBrutalSplash"/> says why not. Start opens the main window through the Platform, creates the Vulkan device, the window's
/// swapchain and the render graph, and adds the Frame System that renders. It adds two Scripted Run steps:
/// <c>--screenshot path.png</c> (<see cref="Renderer.TakeScreenshot"/>, done when the file is written) and
/// <c>--gpu-timing path.json</c> (<see cref="Renderer.Timings"/> once a Frame was measured). Game code reaches the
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

        // Not Require: the splash Feature draws with the renderer, so it starts after it.
        if (!check.Has<BrutalSplashFeature>() && string.IsNullOrWhiteSpace(options?.NoBrutalSplash))
        {
            check.Report(
                "UseRendering() needs the BRUTAL splash (BRUTAL License v1.0, 2.2). Add builder.UseImGui(), which shows it, "
                + "and name Ahwoo Limited's written permission in UiOptions.BrutalSplashPermission to leave it out. "
                + "An engine test or tool that is not distributed sets RenderingOptions.NoBrutalSplash instead.");
        }
    }

    /// <inheritdoc/>
    protected override void Start(GameContext game)
    {
        var settings = game.Settings.Section(RenderingSettingsJson.Default.RenderingSettings);
        var chosen = options ?? new RenderingOptions();
        if (!chosen.Validation && game.Args.Contains("--validation"))
        {
            chosen = chosen with { Validation = true };
        }

        var renderer = new Renderer(game.Platform, game.Assets, chosen, settings, game.Logging.CreateLogger("CaelithasEngine.Rendering"));
        game.Services.Add(renderer);
        game.Client.Add(new RenderSystem(renderer));
        game.ScriptedRun.AddStep("--screenshot", path => new ScreenshotStep(renderer, path), example: "out/menu.png");
        game.ScriptedRun.AddStep("--gpu-timing", path => new GpuTimingStep(renderer, path), example: "out/timings.json");
    }

    private sealed class RenderSystem(Renderer renderer) : IFrameSystem
    {
        [Core.Analysis.HotPath]
        public void Frame(in FrameContext frame) => renderer.RenderFrame();
    }

    // --screenshot <path>: the next rendered Frame as a PNG; done when the file is written.
    private sealed class ScreenshotStep : IScriptedStep
    {
        private readonly Renderer _renderer;
        private readonly string _path;
        private ScreenshotHandle _saved;

        public ScreenshotStep(Renderer renderer, string path)
        {
            _renderer = renderer;
            _path = path;

            // At Build, so the plan and its timings don't change in the middle of the run.
            renderer.EnableScreenshots();
        }

        public StepStatus Advance()
        {
            if (_saved == default)
            {
                _saved = _renderer.TakeScreenshot(_path);
            }

            return !_saved.IsFinished ? StepStatus.Running
                : _saved.Failure is { } reason ? StepStatus.Failed(reason)
                : StepStatus.Done;
        }
    }

    // --gpu-timing <path>: the pass timings so far as JSON, once a Frame was measured (or at once without timestamps).
    private sealed class GpuTimingStep(Renderer renderer, string path) : IScriptedStep
    {
        public StepStatus Advance()
        {
            var timings = renderer.Timings;
            if (timings.IsSupported && timings.Frames == 0)
            {
                return StepStatus.Running;
            }

            try
            {
                var folder = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                File.WriteAllText(path, timings.Report().ToJson());
                return StepStatus.Done;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return StepStatus.Failed($"{path} can't be written: {exception.Message}");
            }
        }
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
    ///     .UseImGui()   // the BRUTAL splash; Build() fails without it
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
