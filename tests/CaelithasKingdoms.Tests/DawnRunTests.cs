using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.UI;
using CaelithasKingdoms.Game;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasKingdoms.Tests;

// Gpu: M2's and M3's exit criteria (docs/plans/m2-a-world-to-stand-on.md, m3-procedural-core.md), the forest at the
// software renderer's Graphics Quality. The game as shipped plays the morning from the
// cooked Pack under validation: it starts before moonrise at the Rise Search's place and time, warps Universe Time
// through moonrise and sunrise, walks a few metres, and its screenshots at night, at moonrise and after sunrise match
// the renderer's goldens. Time is fake, a quarter of a second a Frame (the most the morning takes from one), so
// Universe Time, the eased warp and the exposure reach the same Frames on any machine; --settle waits for streaming
// before each screenshot, with fake time standing still, so the 600 s --timeout counts deterministic Frames only and
// a fast panel's Frame rate during a slow stream spends none of it. The window is as small as ExposureTests', because
// lavapipe draws this scene at well under a Frame a second at 640 x 360. Lfs: it reads the Pack cooked from the
// sample's LFS sources, which the nightly's gpu-tests job cooks first. LocalGpu: whole-game walks run on a real GPU
// only, never on CI's lavapipe, which takes most of the shard's hang limit to settle the morning.
[Trait("Category", "Gpu")]
[Trait("Category", "LocalGpu")]
[Trait("Category", "Lfs")]
[Collection(SerialTests.Name)]
public sealed class DawnRunTests(DawnRunTests.SharedCache cache) : IClassFixture<DawnRunTests.SharedCache>
{
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(0.25);

    // SDR, reduced motion, which stills the stars' twinkle, so the screenshots repeat, and the forest at the software
    // renderer's Graphics Quality.
    private const string Settings = """
        {
          "RenderingSettings": { "Hdr": "Sdr" },
          "UiSettings": { "ReducedMotion": true },
          "KingdomsGraphics": { "Quality": "Lavapipe" }
        }
        """;

    [Fact]
    public void The_morning_warps_through_moonrise_and_sunrise_walks_and_matches_its_goldens()
    {
        var pack = Path.Combine(Artifacts(), "packs", "caelithaskingdoms.cpack");
        Assert.True(
            File.Exists(pack),
            $"The morning needs the sample's cooked Pack at {pack}. Pull the LFS content and cook it: " +
            "dotnet run -c Release --project tools/CaelithasEngine.Cook -- samples/CaelithasKingdoms/assets --out artifacts/packs/caelithaskingdoms.cpack");

        using var folder = new TemporaryFolder();
        var night = folder.Combine("out", "night.png");
        var moonrise = folder.Combine("out", "moonrise.png");
        var sunrise = folder.Combine("out", "sunrise.png");
        var store = new InMemorySettingsStore { Text = Settings };
        string[] args =
        [
            // Play, pause, back to the main menu, and Play again: the morning stops and starts clean.
            "--expect-focus", "Play", "--press", "Key/Enter",
            "--press", "Key/Escape", "--expect-focus", "Resume", "--press", "Key/Down", "--press", "Key/Down",
            "--expect-focus", "Main menu", "--press", "Key/Enter", "--expect-focus", "Play", "--press", "Key/Enter",

            // Night, half an hour before moonrise; the moon up; the sun up, then a walk towards the moonrise.
            "--settle", "--screenshot", night,
            "--press", "Key/T", "--until", "moonrise+40m", "--press", "Key/T", "--settle", "--screenshot", moonrise,
            "--press", "Key/T", "--until", "sunrise+8m", "--press", "Key/T",
            "--hold", "Key/W", "--wait", "12", "--release", "Key/W", "--settle", "--screenshot", sunrise,

            // Pause and resume, then quit on the ground.
            "--press", "Key/Escape", "--expect-focus", "Resume", "--press", "Key/Enter",
            "--quit",
            "--validation", "--timeout", "840",
        ];
        var time = new FakeTimeProvider();
        var started = TimeProvider.System.GetTimestamp();
        using var app = KingdomsGame.Build(args, builder =>
        {
            builder.Time = time;
            builder.SettingsStore = store;
            builder.UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = "Dawn", Size = new int2(192, 108) } });
            builder.UseAssets(new AssetOptions
            {
                AssetsDirectory = folder.Combine("assets"),
                PacksDirectory = Path.GetDirectoryName(pack)!,
                CacheDirectory = cache.Directory,
            });
            builder.Use(new FixedStep(time));
        });
        var renderer = app.Context.Rendering;

        var exitCode = (ExitCode)KingdomsGame.Run(app);
        var took = TimeProvider.System.GetElapsedTime(started);

        Assert.Equal(ExitCode.Passed, exitCode);
        Assert.True(renderer.Gpu.IsValidating, "The Khronos validation layer is not installed.");
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
        Assert.Null(app.Context.Ui.Current);

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{renderer.Gpu.Info.Name}: the dawn Scripted Run took {took.TotalSeconds:F1} s, {app.Context.Client.FramesRun} Frames.");

        // Every screenshot is kept for a person to look at before any is compared, so one missing golden still shows all three.
        (string Path, string Name)[] shots = [(night, "morning-night"), (moonrise, "morning-moonrise"), (sunrise, "morning-sunrise")];
        foreach (var (path, name) in shots)
        {
            Keep(path, name);
        }

        var gpu = Goldens.RendererOf(renderer.Timings.Report().Driver);
        foreach (var (path, name) in shots)
        {
            Goldens.AssertMatches(path, gpu, name);
        }

        // On the ground, Universe Time running: a Frame allocates nothing.
        app.Context.Client.RunFrame();
        Allocations.AssertNone(app.Context.Client.RunFrame, runs: 50);
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
    }

    // M3's exit criterion on lavapipe (docs/plans/m3-procedural-core.md): Play, warp on past sunrise, face the forest's
    // hill to the west-south-west and go 150 m into it at once, as lavapipe draws the forest at about 4 s a Frame
    // under validation (the walk itself is measured on a hardware GPU, docs/plans/m3-results-sample.md). Slow: it can
    // take most of an hour there, so only the nightly's full Gpu run has it (docs/design/ci-pipeline.md). The screenshots at the forest's edge and inside it match the
    // goldens, with zero validation errors and an allocation-free steady Frame. The forest is at full density, so three
    // Frames there also count at most 8 million triangles and 2,000 indirect commands, shadows included. The counts
    // do not depend on the window's size: Detail Levels and the grass's thinning go by angle, and a smaller Hi-Z
    // pyramid only hides less.
    [Fact]
    [Trait("Category", "Slow")]
    public void Play_reaches_the_forest_matches_its_goldens_and_keeps_to_the_draw_counts()
    {
        var pack = Path.Combine(Artifacts(), "packs", "caelithaskingdoms.cpack");
        Assert.True(File.Exists(pack), $"The forest needs the sample's cooked Pack at {pack}, as the morning does.");

        using var folder = new TemporaryFolder();
        var edge = folder.Combine("out", "edge.png");
        var inside = folder.Combine("out", "inside.png");
        var store = new InMemorySettingsStore { Text = Settings.Replace("\"Lavapipe\"", "\"Lavapipe\", \"Density\": 1", StringComparison.Ordinal) };
        string[] args =
        [
            "--expect-focus", "Play", "--press", "Key/Enter",
            "--press", "Key/T", "--until", "sunrise+30m", "--press", "Key/T",
            "--face", "255", "--settle", "--screenshot", edge,
            "--advance", "150", "--settle", "--screenshot", inside,
            "--quit",
            "--validation", "--timeout", "3300",
        ];
        var time = new FakeTimeProvider();
        var started = TimeProvider.System.GetTimestamp();
        using var app = KingdomsGame.Build(args, builder =>
        {
            builder.Time = time;
            builder.SettingsStore = store;
            builder.UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = "Forest", Size = new int2(192, 108) } });
            builder.UseAssets(new AssetOptions
            {
                AssetsDirectory = folder.Combine("assets"),
                PacksDirectory = Path.GetDirectoryName(pack)!,
                CacheDirectory = cache.Directory,
            });
            builder.Use(new FixedStep(time));
        });
        var renderer = app.Context.Rendering;

        var exitCode = (ExitCode)KingdomsGame.Run(app);
        var took = TimeProvider.System.GetElapsedTime(started);

        Assert.Equal(ExitCode.Passed, exitCode);
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
        (string Path, string Name)[] shots = [(edge, "forest-edge"), (inside, "forest-inside")];
        foreach (var (path, name) in shots)
        {
            Keep(path, name);
        }

        var gpu = Goldens.RendererOf(renderer.Timings.Report().Driver);
        foreach (var (path, name) in shots)
        {
            Goldens.AssertMatches(path, gpu, name);
        }

        // Inside the forest, settled: three Frames' counts, read back from the cull, and a Frame allocates nothing.
        var output = TestContext.Current.TestOutputHelper;
        output?.WriteLine($"{renderer.Gpu.Info.Name}: the forest Scripted Run took {took.TotalSeconds:F1} s, {app.Context.Client.FramesRun} Frames.");
        for (var frame = 0; frame < 3 + 2; frame++)
        {
            app.Context.Client.RunFrame();
            var counts = renderer.DrawCounts;
            if (frame >= 2)
            {
                output?.WriteLine($"Frame {frame - 2}: {counts}");
                Assert.InRange(counts.Triangles, 1, 8_000_000);
                Assert.InRange(counts.Commands, 1, 2_000);
                Assert.True(counts.ViewInstances > 0);
            }
        }

        Allocations.AssertNone(app.Context.Client.RunFrame, runs: 10);
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
    }

    /// <summary>One Asset Cache for both runs: the forest's Generators and Impostor bakes take minutes on lavapipe, and
    /// their output depends only on the Recipes (ADR 0006), so a later run reads what an earlier one made. Within a
    /// process the class's runs share a temporary folder; across processes, as gpu-tests.yml runs the Slow forest run
    /// after the others, CAELITHAS_TEST_ASSET_CACHE names a folder they all use.</summary>
    public sealed class SharedCache : IDisposable
    {
        private readonly TemporaryFolder _folder = new();

        public string Directory => Environment.GetEnvironmentVariable("CAELITHAS_TEST_ASSET_CACHE") is { Length: > 0 } shared
            ? Path.GetFullPath(shared)
            : _folder.Combine("cache");

        public void Dispose() => _folder.Dispose();
    }

    // The repository's artifacts folder, above the test's output.
    private static string Artifacts()
    {
        var folder = AppContext.BaseDirectory;
        while (folder is not null && Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)) != "artifacts")
        {
            folder = Path.GetDirectoryName(folder.TrimEnd(Path.DirectorySeparatorChar));
        }

        return folder ?? throw new InvalidOperationException($"No artifacts folder above {AppContext.BaseDirectory}.");
    }

    // Copies a screenshot to artifacts/screenshots/kingdoms/, which the nightly uploads for a person to look at.
    private static void Keep(string path, string name)
    {
        var target = Path.Combine(Artifacts(), "screenshots", "kingdoms", name + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(path, target, overwrite: true);
    }

    // Moves the fake clock one step at the end of every Frame, after the morning and the renderer have used it, except
    // while a step waits on streaming: those Frames depend on the machine, so they spend none of the --timeout.
    private sealed class FixedStep(FakeTimeProvider time) : Feature, IFrameSystem
    {
        public override string UseCall => "Use(new FixedStep(time))";

        public override ProcessRoles Roles => ProcessRoles.Client;

        public void Frame(in FrameContext frame)
        {
            if (!frame.Game.ScriptedRun.IsWaiting)
            {
                time.Advance(Step);
            }
        }

        protected override void Start(GameContext game) => game.Client.Add(this);
    }
}
