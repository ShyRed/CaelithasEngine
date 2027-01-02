using System.Text.Json.Serialization;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Output;
using CaelithasEngine.Rendering.Screenshots;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Views;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering;

/// <summary>The player's rendering settings. Read from the settings file's <c>RenderingSettings</c> section; change them at run time with <see cref="Renderer.Settings"/>.</summary>
public sealed record RenderingSettings
{
    /// <summary>Whether to show HDR, and which kind. Defaults to <see cref="HdrMode.Auto"/>: HDR whenever the display offers it.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<HdrMode>))]
    public HdrMode Hdr { get; init; } = HdrMode.Auto;

    /// <summary>
    /// Whether presents wait for the display's vertical blank, which caps the Frame rate at its refresh rate. True by
    /// default. False presents uncapped (immediate, else mailbox), as measuring runs do, so the GPU does not idle between
    /// Frames and change its clocks, unless a driver setting caps the Frame rate anyway; it may tear. Changing it
    /// recreates the swapchain before the next Frame.
    /// </summary>
    public bool VSync { get; init; } = true;

    /// <summary>Part of the name of the GPU to render with, such as "RTX"; empty for the best one.</summary>
    public string Device { get; init; } = "";

    /// <summary>The curve from scene light to the display, adapted to its peak; null (the default) for <see cref="PostEffects.Tonemapper"/>, which is <see cref="Tonemapper.AgX"/> unless a Shading Preset's look asks for its own.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<Tonemapper>))]
    public Tonemapper? Tonemapper { get; init; }

    /// <summary>The brightness of SDR white and the UI in HDR, in nits; 0 to use the display's, or 203 where the OS has none.</summary>
    public float PaperWhiteNits { get; init; }

    /// <summary>The display's peak in HDR, in nits; 0 to use the display's, or 1000 where the OS has none.</summary>
    public float PeakNits { get; init; }

    /// <summary>Whether bright light blooms, as <see cref="Renderer.PostEffects"/> asks. True by default.</summary>
    public bool Bloom { get; init; } = true;

    /// <summary>Whether the sun glares, as <see cref="Renderer.PostEffects"/> asks. True by default; turn it off when the player asks for reduced motion, since leaves passing the sun flicker it.</summary>
    public bool SunGlare { get; init; } = true;

    /// <summary>Whether local exposure applies, as <see cref="Renderer.PostEffects"/> asks. True by default.</summary>
    public bool LocalExposure { get; init; } = true;

    /// <summary>Whether colour fades into scotopic blue in the dark, as <see cref="Renderer.PostEffects"/> asks. True by default.</summary>
    public bool NightVision { get; init; } = true;

    /// <summary>How far grass and other GPU Scatter Layers draw, and how fast they thin out. Defaults to <see cref="ScatterQuality.High"/>.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<ScatterQuality>))]
    public ScatterQuality Scatter { get; init; } = ScatterQuality.High;

    /// <summary>Whether grass blades draw from the grass layers' Grass Fields (<see cref="Renderer.AddGrass"/>). True by default.</summary>
    public bool Grass { get; init; } = true;

    /// <summary>How sharp and how far the sun's shadows draw. Defaults to <see cref="ShadowQuality.High"/>; the software renderer draws <see cref="ShadowQuality.Minimal"/> at most.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<ShadowQuality>))]
    public ShadowQuality Shadows { get; init; } = ShadowQuality.High;

    /// <summary>How many <see cref="LocalLight"/>s cast shadows, and how finely. Defaults to <see cref="LocalShadowQuality.High"/>; none do on the software renderer or with <see cref="Shadows"/> off.</summary>
    public LocalShadowQuality LocalShadows { get; init; } = LocalShadowQuality.High;

    /// <summary>
    /// Whether TAA smooths edges, cut-out leaves and shading over Frames: each Frame jitters by a fraction of a pixel and
    /// blends into the last ones, reprojected by motion. False by default. While it is on, <see cref="Msaa"/> is off.
    /// </summary>
    public bool TemporalAa { get; init; }

    /// <summary>
    /// The share of the output's width and height the Views draw at while <see cref="TemporalAa"/> is on, which TAA then
    /// upscales to the output: 1 (100%) by default, clamped to 0.5 to 1. The Views draw at 100% while TAA is off.
    /// </summary>
    /// <remarks>
    /// Every target before TAA follows it (<see cref="Graph.TargetSize.Scaled"/>), and so does the texture mip bias.
    /// Changing it resizes those targets and restarts TAA's history; the GPU idles once.
    /// </remarks>
    public float RenderScale { get; init; } = 1f;

    /// <summary>
    /// How much the upscale is sharpened while <see cref="TemporalAa"/> is on, from 0 (not at all) to 1, clamped; null
    /// (the default) for the Render Scale's own: 0.25 at 100%, rising to 0.5 at 67% and below. TAA's resolve and an
    /// upscaler plug-in take it alike; changing it costs nothing.
    /// </summary>
    public float? Sharpness { get; init; }

    /// <summary>
    /// The upscaler plug-in that upscales in place of TAA's own resolve while <see cref="TemporalAa"/> is on, by the
    /// name it was added under (<see cref="Renderer.AddUpscaler"/>), such as <c>"fsr"</c>; empty, the default, for TAA's own.
    /// </summary>
    /// <remarks>
    /// Changing it idles the GPU. A plug-in that is not added, or cannot upscale on this device, logs one warning
    /// and TAA's own resolve upscales instead (docs/design/render-scale.md).
    /// </remarks>
    public string Upscaler { get; init; } = "";

    /// <summary>How many samples each pixel of the Views keeps, for smooth edges and cut-out leaves. Defaults to <see cref="Msaa.Off"/>, and off whatever it says while <see cref="TemporalAa"/> is on; changing it rebuilds the Views' pipelines once.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<Msaa>))]
    public Msaa Msaa { get; init; }

    /// <summary>How finely creases and contact shadows darken the sky's light (GTAO at half resolution). Defaults to <see cref="OcclusionQuality.Medium"/>.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<OcclusionQuality>))]
    public OcclusionQuality AmbientOcclusion { get; init; } = OcclusionQuality.Medium;

    /// <summary>
    /// Whether the sun darkens the creases where grass, leaves and rocks meet what they stand on, from this Frame's depth
    /// (contact shadows), while <see cref="Shadows"/> is not <see cref="ShadowQuality.Off"/>. True by default; changing
    /// it costs nothing. The Shadow Quality sets their steps.
    /// </summary>
    public bool ContactShadows { get; init; } = true;

    /// <summary>
    /// Whether one sees the bed of a terrain's liquid and what stands in it. Defaults to <see cref="ClearWater.Off"/>, which draws liquid opaque. Changing it
    /// makes the liquid's pipelines for it, once the GPU is idle; the first time it is not <see cref="ClearWater.Off"/> its shaders compile too, unless the run began so.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<ClearWater>))]
    public ClearWater ClearWater { get; init; }

    /// <summary>
    /// How much sooner meshes switch to their coarser Detail Levels and Impostors: each step of 1 halves the distance
    /// every switch happens at, and −1 doubles it. 0 by default; clamped to −2 to 3.
    /// </summary>
    public float DetailBias { get; init; }

    /// <summary>
    /// How much sooner than <see cref="DetailBias"/> alone every switch past Detail Level 0's happens, on the same scale:
    /// at 1 a mesh keeps Level 0 as far out as before and halves the distances of its other switches. A level left with no
    /// distance of its own never draws, and the one before it fades into the next that does. 0 by default; clamped to 0 to 3.
    /// Shadow casters pick their level by its number, so they change only where that very level is left out: they then cast
    /// the next one that shows.
    /// </summary>
    public float FarDetailBias { get; init; }

    /// <summary>
    /// Whether an Impostor shows the nearest of its three baked views alone instead of blending them, each moved to its
    /// stored depth: two texture reads a pixel, and one where its card is empty, instead of nine. For a GPU that far
    /// forests hold back. A far tree then changes at once from one baked view to the next as the camera passes it. False by
    /// default; changing it rebuilds the Views' pipelines once.
    /// </summary>
    public bool PlainImpostors { get; init; }

    /// <summary>
    /// Whether ground that asks for it (<see cref="Terrain.TerrainMaterial.HexTiled"/>) is read through a lattice of hexagons, each from
    /// another place of its textures, so that no repeat shows. It reads each texture 1.6 times on average instead of once. True by
    /// default. Its pipelines are made once, at the first ground that asks for it.
    /// </summary>
    public bool HexTiling { get; init; } = true;

    /// <summary>
    /// Whether steep, rough ground is lit by normals twice as fine as the points it is drawn with, so that far walls show their ribs
    /// and gullies (docs/design/terrain-light.md). It costs work on the Generation threads, <see cref="Terrain.TerrainOptions.LightTiles"/>'
    /// memory and four small reads a pixel there; other ground pays nothing. True by default; the
    /// pipelines for it are made beside the Frames once such ground is there.
    /// </summary>
    public bool FineLight { get; init; } = true;

    /// <summary>
    /// The most steps parallax occlusion mapping takes along a grazing eye ray, a quarter of them looking straight down:
    /// 32 by default, 0 for none. Clamped to 0 to 32.
    /// </summary>
    public int ParallaxSteps { get; init; } = 32;

    /// <summary>
    /// How finely every terrain's Nodes are drawn. Defaults to <see cref="Rendering.TerrainGrid.Full"/>;
    /// <see cref="Rendering.TerrainGrid.Half"/> draws a quarter of the triangles a Node,
    /// and swaps the textures of ground that fades out of focus instead of dissolving them. Changing it costs a few Frames of
    /// streaming and one redraw of the sun's shadows.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<TerrainGrid>))]
    public TerrainGrid TerrainGrid { get; init; } = TerrainGrid.Full;

    /// <summary>
    /// How much farther every terrain's Detail Levels reach for an eye in space, in Node sides, 1 to 16: 1 by default, which leaves it to
    /// <see cref="Terrain.TerrainOptions.HighReach"/>. At 4 small craters and rivers show from 60 km up and higher that 2 leaves out, for 2.5
    /// times the triangles of 2 and some 1,700 slots of the Tile Pool.
    /// </summary>
    /// <remarks>It grows with the eye's height over the ground up to <see cref="Terrain.TerrainOptions.OrbitReachFrom"/>, so no level gets coarser
    /// on the way down.</remarks>
    public double OrbitReach { get; init; } = 1;

    /// <summary>How an Atmosphere's clouds draw where its <see cref="Atmospheres.AtmosphereInstance.Clouds"/> names a layer. Defaults to <see cref="CloudQuality.High"/>.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<CloudQuality>))]
    public CloudQuality Clouds { get; init; } = CloudQuality.High;

    /// <summary>
    /// How finely mist with light shafts draws where an Atmosphere's <see cref="Atmospheres.AtmosphereInstance.Mist"/> names a
    /// layer. Defaults to <see cref="MistQuality.Off"/>; changing it rebuilds the render plan once.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<MistQuality>))]
    public MistQuality Mist { get; init; }

    /// <summary>How many particles of an <see cref="Effect"/> draw and how finely. Defaults to <see cref="EffectQuality.High"/>, which draws what its Recipe says.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<EffectQuality>))]
    public EffectQuality Effects { get; init; } = EffectQuality.High;
}

/// <summary>How the game sets up rendering in code.</summary>
public sealed record RenderingOptions
{
    /// <summary>The main window the renderer opens and draws into.</summary>
    public WindowOptions MainWindow { get; init; } = new() { Title = "CaelithasEngine" };

    /// <summary>
    /// The size the main window's Frames render at, whatever the window's size; zero, the default, for the window's size.
    /// <c>--output-size 1920x1080</c> on the command line sets it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// For Scripted Runs that must render a size the window can't be, such as measuring or recording at 1920 × 1080 on a
    /// smaller or scaled screen. The Frame renders into an offscreen output target of this size, in the swapchain's
    /// format, instead of the swapchain image: every target that follows the output follows it, the Render Scale's
    /// included, and screenshots and recordings read it at this size (<see cref="Renderer.OutputImage"/>). A present pass
    /// (<see cref="Graph.RenderPhase.Present"/>, timed as <c>present</c>) then blits it into the window with a linear
    /// filter, fitted at its aspect, and clears any letterbox bars: its cost is the one difference from a window of this
    /// size. The UI lays out over the whole output at the window's pixel density, as in a window of that size, and the
    /// mouse maps through the fit to the point of the output under it.
    /// </para>
    /// </remarks>
    public Brutal.Numerics.int2 OutputSize { get; init; }

    /// <summary>Whether to run under the Vulkan validation layer, with synchronization validation. <c>--validation</c> on the command line turns it on too.</summary>
    public bool Validation { get; init; }

    /// <summary>Part of the name of the GPU this run must render with, ignoring case, such as <c>"Radeon"</c>; empty (the default) for <see cref="RenderingSettings.Device"/>'s choice.</summary>
    /// <remarks>
    /// Unlike that setting, which falls back to the best GPU, start fails, naming every device, when no acceptable device
    /// matches, so a measuring run never lands on another GPU unnoticed. <c>--device Radeon</c> on the command line sets
    /// it and wins over a value set in code.
    /// </remarks>
    public string RequiredDevice { get; init; } = "";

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

    /// <summary>
    /// The most device-local memory, in bytes, that streamed textures, meshes and targets may hold together, split 60/15/25
    /// (<see cref="Streaming.ResidencyBudget"/>); 0 (the default) for <see cref="Devices.GpuMemoryBudget.Share"/> of what
    /// <c>VK_EXT_memory_budget</c> reports. Tests and Scripted Runs set it so eviction does not depend on the GPU.
    /// </summary>
    public long StreamingBudgetBytes { get; init; }

    /// <summary>
    /// Whether the game will have Posed Meshes: animals, people, cloth. What bends them is then made with the first View. Without it (the
    /// default) a game that has none pays nothing, and the first mesh with bones makes it, which takes tens of milliseconds of the Frame it is
    /// created in and idles the GPU: a hitch, if that comes in play. It draws the same either way.
    /// </summary>
    /// <example>
    /// <code>
    /// builder.UseRendering(new RenderingOptions { PosedMeshes = true });
    /// </code>
    /// </example>
    public bool PosedMeshes { get; init; }

    /// <summary>
    /// Whether uploads may use a transfer-only queue when the GPU has one (the default). False puts them on the graphics
    /// queue, the path GPUs with a single queue family, such as lavapipe, take: tests run both.
    /// </summary>
    public bool TransferQueue { get; init; } = true;

    /// <summary>
    /// Whether a Crash Report after a device loss says what the GPU was at (the default): the GPU then notes each pass as it
    /// reaches and finishes it, and the driver is asked what went wrong. False, or <c>--no-loss-trace</c> on the command
    /// line, leaves both out, for a driver that misbehaves with them. A GPU without the extensions does neither
    /// (<see cref="DeviceFeatures.BufferMarkers"/>, <see cref="DeviceFeatures.DeviceFault"/>).
    /// </summary>
    public bool TraceDeviceLoss { get; init; } = true;

    /// <summary>
    /// How long the renderer waits for the GPU, such as for a Frame, before the device counts as lost and the run ends with a
    /// Crash Report; null (the default) for <see cref="GpuOptions.DefaultWaitLimit"/>: 10 s, or 60 s on a software renderer.
    /// </summary>
    public TimeSpan? WaitLimit { get; init; }

    /// <summary>
    /// Whether each Frame goes to the GPU one pass at a time, for the first draws of new shaders: one Frame on its way, a submit
    /// for each pass, a wait after each, and each pass's name in the log, and on the disk, before it is sent. False by default;
    /// <c>--careful-submits</c> on the command line turns it on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Once a pass hangs, nothing more is sent to a GPU that may be recovering, and the Crash Report names the pass. It can't
    /// stop the hang: a shader that reads a wrong address does so in a submit of its own too.
    /// </para>
    /// <para>
    /// It is slow, as the CPU and the GPU wait for each other and for the disk at every pass, and <see cref="Renderer.Timings"/>
    /// then counts those waits, so never measure with it. A project turns it on by default with a
    /// <c>RuntimeHostConfigurationOption</c> named <c>CaelithasEngine.CarefulSubmits</c>.
    /// </para>
    /// </remarks>
    public bool CarefulSubmits { get; init; } = AppContext.TryGetSwitch("CaelithasEngine.CarefulSubmits", out var on) && on;

    // GpuOptions.ShaderCode, for tests.
    internal ShaderCode? ShaderCode { get; init; }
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
/// swapchain and the render graph, and adds the Frame System that renders. It adds Scripted Run steps:
/// <c>--screenshot path.png</c> (<see cref="Renderer.TakeScreenshot(string)"/>, done when the file is written),
/// <c>--record 20:out/walk.mp4</c> (<see cref="Renderer.Record(string, int)"/>: a length in seconds or Frames such as
/// <c>600f</c>, a PNG sequence at a fixed clock step of 1/30 s, then an external ffmpeg for a <c>.mp4</c> or <c>.webm</c>
/// path, which deletes the PNGs once the clip is made; it can't share a run with a timed measurement) and
/// <c>--gpu-timing path.json</c> (<see cref="Renderer.Timings"/> once a Frame was measured), and
/// <c>--expect-resident name</c> (loads a <c>.mesh</c> or <c>.ktx2</c> Asset, wants it at full detail, and is done once
/// it is resident on the GPU; fails if it fails to stream). Game code reaches the
/// <see cref="Renderer"/> as <c>game.Rendering</c>. Fails at start, naming each device's gap, on a machine with no
/// acceptable GPU, or with no acceptable GPU that <c>--device name</c> names (<see cref="RenderingOptions.RequiredDevice"/>). <c>--output-size 1920x1080</c>
/// sets <see cref="RenderingOptions.OutputSize"/>, and <c>--careful-submits</c> sends each Frame one pass at a time, for a new
/// shader's first draws (<see cref="RenderingOptions.CarefulSubmits"/>).
/// <para>
/// A Scripted Run renders in SDR whatever <see cref="RenderingSettings.Hdr"/> says, so its captures are 8-bit sRGB PNGs
/// (<c>cICP</c> 1/13/0/1) on an HDR display too, unless code sets <see cref="Renderer.Hdr"/> itself. <c>--hdr sdr|hdr|auto</c>
/// pins the mode for the whole run instead: <c>hdr</c> is HDR (PQ PNGs), and its screenshots fail on a display without HDR;
/// <c>auto</c> is HDR wherever the display offers it. The settings keep their own mode, which the file saves. Each
/// screenshot logs its PNG's depth, transfer and primaries, and an HDR one must be named <c>…-hdr.png</c>, an SDR one
/// must not: a name that says otherwise fails <c>Build()</c> when <c>--hdr</c> fixes the mode, else the step.
/// </para>
/// </remarks>
/// <param name="options">The main window and validation, or <see langword="null"/> for the defaults.</param>
public sealed partial class RenderingFeature(RenderingOptions? options) : Feature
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

        // The device asks again. Here it is before the window opens and the shaders compile.
        if (GpuLostMark.Refusal() is { } refusal)
        {
            check.Report(refusal);
        }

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

        if (game.Args.Contains("--no-loss-trace"))
        {
            chosen = chosen with { TraceDeviceLoss = false };
        }

        if (game.Args.Contains("--careful-submits"))
        {
            chosen = chosen with { CarefulSubmits = true };
        }

        var device = -1;
        for (var i = 0; i < game.Args.Count; i++)
        {
            if (game.Args[i] != "--device")
            {
                continue;
            }

            var value = i + 1 < game.Args.Count ? game.Args[i + 1] : "";
            if (device >= 0 || string.IsNullOrWhiteSpace(value) || value.StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    device >= 0 ? "--device is given twice: name one GPU." : $"--device needs part of a GPU's name, such as --device Radeon, not '{value}'.",
                    nameof(game));
            }

            device = i;
            chosen = chosen with { RequiredDevice = value };
        }

        if (OutputSizeArgument(game.Args) is { } outputSize)
        {
            chosen = chosen with { OutputSize = outputSize };
        }

        var hdr = HdrArgument(game.Args);
        var logger = game.Logging.CreateLogger("CaelithasEngine.Rendering");
        var renderer = new Renderer(game.Platform, game.Assets, chosen, settings, logger, game.Time, game.Generation, game.RunLog);
        if (hdr is { } pinned)
        {
            renderer.PinHdr(pinned == CaptureMode.Sdr ? HdrMode.Sdr : HdrMode.Auto, fromCommandLine: true);
        }

        game.Services.Add(renderer);
        game.Client.Add(new RenderSystem(renderer, game.ScriptedRun));
        game.ScriptedRun.AddStep("--screenshot", path => new ScreenshotStep(renderer, path, hdr, logger), example: "out/menu.png");
        game.ScriptedRun.AddStep("--record", value => new RecordStep(game, renderer, value), example: "20:out/walk.mp4", clock: StepClock.Stepped);
        game.ScriptedRun.AddStep("--gpu-timing", path => new GpuTimingStep(renderer, ScriptedRun.OutputPath("--gpu-timing", path)), example: "out/timings.json");
        game.ScriptedRun.AddStep("--expect-resident", name => new ExpectResidentStep(game.Assets, renderer.Streaming, name), example: "props/avocado/avocado.mesh");
    }

    // --hdr sdr|hdr|auto: the HDR mode a Scripted Run pins, read before the renderer is made; null when not given.
    private static CaptureMode? HdrArgument(IReadOnlyList<string> args)
    {
        CaptureMode? mode = null;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] != "--hdr")
            {
                continue;
            }

            var value = i + 1 < args.Count ? args[i + 1] : "";
            CaptureMode? parsed = value switch
            {
                "sdr" => CaptureMode.Sdr,
                "hdr" => CaptureMode.Hdr,
                "auto" => CaptureMode.Auto,
                _ => null,
            };
            if (mode is not null || parsed is null)
            {
                throw new ArgumentException(
                    mode is not null ? "--hdr is given twice: name one mode." : $"--hdr needs sdr, hdr or auto, such as --hdr sdr, not '{value}'.",
                    nameof(args));
            }

            mode = parsed;
        }

        return mode;
    }

    // --output-size 1920x1080: RenderingOptions.OutputSize, read before the renderer is made, as --device is.
    private static Brutal.Numerics.int2? OutputSizeArgument(IReadOnlyList<string> args)
    {
        Brutal.Numerics.int2? size = null;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] != "--output-size")
            {
                continue;
            }

            var value = i + 1 < args.Count ? args[i + 1] : "";
            var x = value.IndexOf('x', StringComparison.Ordinal);
            if (size is not null || x <= 0
                || !int.TryParse(value.AsSpan(0, x), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var width)
                || !int.TryParse(value.AsSpan(x + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var height)
                || width < 1 || height < 1)
            {
                throw new ArgumentException(
                    size is not null ? "--output-size is given twice: name one size." : $"--output-size needs <width>x<height> in pixels, such as --output-size 1920x1080, not '{value}'.",
                    nameof(args));
            }

            size = new Brutal.Numerics.int2(width, height);
        }

        return size;
    }

    // What --hdr asks a Scripted Run's captures to be.
    private enum CaptureMode
    {
        Sdr,
        Hdr,
        Auto,
    }

    private sealed class RenderSystem(Renderer renderer, ScriptedRun scriptedRun) : IFrameSystem
    {
        private bool _started;

        [Core.Analysis.HotPath]
        public void Frame(in FrameContext frame)
        {
            if (!_started)
            {
                // The steps are read after every Feature started, so the first Frame is the first to know of them.
                _started = true;
                if (scriptedRun.IsActive)
                {
                    renderer.PinHdr(HdrMode.Sdr, fromCommandLine: false);
                }
            }

            renderer.RenderFrame(frame.Frame);
        }
    }

    // --screenshot <path>: the next rendered Frame as a PNG; done when the file is written. HDR files end in -hdr.
    private sealed partial class ScreenshotStep : IScriptedStep
    {
        private readonly Renderer _renderer;
        private readonly string _path;
        private readonly CaptureMode? _mode;
        private readonly ILogger _logger;
        private readonly bool _namedHdr;
        private SurfaceFormatChoice _format;
        private ScreenshotHandle _saved;

        public ScreenshotStep(Renderer renderer, string path, CaptureMode? mode, ILogger logger)
        {
            _renderer = renderer;
            _path = ScriptedRun.OutputPath("--screenshot", path);
            _mode = mode;
            _logger = logger;
            _namedHdr = Path.GetFileNameWithoutExtension(path).EndsWith("-hdr", StringComparison.OrdinalIgnoreCase);
            if (mode == CaptureMode.Hdr && !_namedHdr)
            {
                throw new ArgumentException($"--hdr hdr writes 16-bit PQ PNGs, so --screenshot's name must end in -hdr, such as out/meadow-hdr.png, not '{path}'.", nameof(path));
            }

            if (mode == CaptureMode.Sdr && _namedHdr)
            {
                throw new ArgumentException($"--hdr sdr writes 8-bit sRGB PNGs, so --screenshot's name can't end in -hdr: '{path}'.", nameof(path));
            }

            // At Build, so the plan and its timings don't change in the middle of the run.
            renderer.EnableScreenshots();
        }

        public StepStatus Advance()
        {
            if (_saved == default)
            {
                var swapchain = _renderer.MainSwapchain;
                if (swapchain.Generation == 0)
                {
                    // Not created yet: its format, and so the capture's, is not known.
                    return StepStatus.Running;
                }

                _format = swapchain.Format;
                if (_mode == CaptureMode.Hdr && !_format.IsHdr)
                {
                    return StepStatus.Failed($"--hdr hdr asks for PQ, but the window is SDR ({_format.Encoding}): the display offers no HDR, so {_path} can't be taken.");
                }

                if (_format.IsHdr != _namedHdr)
                {
                    return StepStatus.Failed(_format.IsHdr
                        ? $"The window is HDR ({_format.Encoding}), so {_path} would be a 16-bit PQ PNG: name it …-hdr.png, or capture SDR with --hdr sdr."
                        : $"The window is SDR ({_format.Encoding}), so {_path} would be an 8-bit sRGB PNG: drop -hdr from its name, or capture PQ with --hdr hdr.");
                }

                _saved = _renderer.TakeScreenshot(_path);
            }

            if (!_saved.IsFinished)
            {
                return StepStatus.Running;
            }

            if (_saved.Failure is { } reason)
            {
                return StepStatus.Failed(reason);
            }

            var deep = _format.IsHdr || _format.Format is Brutal.VulkanApi.VkFormat.A2B10G10R10UNormPack32 or Brutal.VulkanApi.VkFormat.A2R10G10B10UNormPack32;
            LogCaptured(_logger, _path, deep ? 16 : 8, _format.IsHdr ? "PQ" : "sRGB", _format.IsHdr ? "Rec. 2020" : "Rec. 709", _format.IsHdr ? "9/16/0/1" : "1/13/0/1", _format.Format, _format.Encoding);
            return StepStatus.Done;
        }

        [LoggerMessage(Level = LogLevel.Information, Message = "Screenshot {Path}: {Bits}-bit PNG, {Transfer} transfer, {Primaries} primaries, cICP {Cicp}, from {Format} holding {Encoding}")]
        private static partial void LogCaptured(ILogger logger, string path, int bits, string transfer, string primaries, string cicp, Brutal.VulkanApi.VkFormat format, OutputEncoding encoding);
    }

    // --expect-resident <name>: loads the mesh or texture, wants all of it each Frame, done once it is resident.
    private sealed class ExpectResidentStep(AssetLibrary assets, GpuStreaming streaming, string name) : IScriptedStep
    {
        private Handle<Mesh> _mesh;
        private Handle<Texture> _texture;

        public StepStatus Advance()
        {
            if (_mesh == default && _texture == default)
            {
                if (name.EndsWith(".mesh", StringComparison.Ordinal))
                {
                    _mesh = assets.Load<Mesh>(name);
                }
                else if (name.EndsWith(".ktx2", StringComparison.Ordinal))
                {
                    _texture = assets.Load<Texture>(name);
                }
                else
                {
                    return StepStatus.Failed($"--expect-resident takes a .mesh or .ktx2 Asset, not '{name}'.");
                }
            }

            var (ready, failed) = _mesh != default ? (_mesh.IsReady, _mesh.HasFailed) : (_texture.IsReady, _texture.HasFailed);
            if (failed)
            {
                return StepStatus.Failed($"{name} did not load: it is missing or its bytes are bad; the log names the reason.");
            }

            if (!ready)
            {
                return StepStatus.Running;
            }

            if (_mesh != default)
            {
                streaming.Want(_mesh.Value);
                return _mesh.Value.IsResident ? StepStatus.Done
                    : _mesh.Value.Failed ? StepStatus.Failed($"{name} failed to stream; the log says why.")
                    : StepStatus.Running;
            }

            streaming.Want(_texture.Value, float.PositiveInfinity);
            return _texture.Value.ResidentLevel == 0 ? StepStatus.Done
                : _texture.Value.Failed ? StepStatus.Failed($"{name} failed to stream; the log says why.")
                : StepStatus.Running;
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
