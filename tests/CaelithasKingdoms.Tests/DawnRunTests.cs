using System.Text.Json;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.UI;
using CaelithasKingdoms.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasKingdoms.Tests;

// Gpu: M2's and M3's exit criteria (docs/plans/m2-a-world-to-stand-on.md, m3-procedural-core.md), the forest at the
// software renderer's Graphics Quality. The game as shipped plays the morning from the cooked Pack under validation: it
// starts before moonrise at the Rise Search's place and time, warps Universe Time through moonrise and sunrise, walks a
// few metres, and keeps its screenshots at night, at moonrise and after sunrise for a person to look at. Time is fake, a quarter of a second a Frame (the most the morning takes from one), so
// Universe Time, the eased warp and the exposure reach the same Frames on any machine; --settle waits for streaming
// before each screenshot, with fake time standing still, so the 600 s --timeout counts deterministic Frames only and
// a fast panel's Frame rate during a slow stream spends none of it. The window is as small as ExposureTests', because
// lavapipe draws this scene at well under a Frame a second at 640 x 360. Lfs: it reads the Pack cooked from the
// sample's LFS sources. LocalGpu: whole-game walks run on a real GPU only, never on CI's lavapipe, where settling the
// morning takes most of a shard's hang limit; they are the local smoke run a rendering or sample PR reports
// (docs/design/testing-and-ci.md, "Which tier a test runs in"). They have no goldens since then: the maintainer retired
// the walks' goldens with them, a requirement change.
[Trait("Category", "Gpu")]
[Trait("Category", "LocalGpu")]
[Trait("Category", "Lfs")]
[Collection(SerialTests.Name)]
public sealed class DawnRunTests(DawnRunTests.SharedCache cache) : IClassFixture<DawnRunTests.SharedCache>
{
    // By keys: the pause Screen, Planets, the first one picked, as the list names it, and focus on the button to go there, past the end
    // of the list.
    private static string[] ToPlanet(string first) =>
    [
        "--press", "Key/Escape", "--expect-focus", "Resume", "--press", "Key/Down", "--expect-focus", "Planets", "--press", "Key/Enter",
        "--expect-focus", first, "--press", "Key/Enter", "--press", "Key/Up", "--expect-focus", "Back",
        "--press", "Key/Up", "--press", "Key/Up", "--press", "Key/Up", "--expect-focus", "Go there",
    ];

    // In the order they come.
    private static readonly string[] Waits = ["shapeSeconds", "coarseMapSeconds", "landingPlaceSeconds", "arrivedSeconds", "landedSeconds", "groundSeconds"];

    private static readonly string[] ByPauseHome =
    [
        "--press", "Key/Escape", "--expect-focus", "Resume", "--press", "Key/Down", "--press", "Key/Down", "--expect-focus", "Go home", "--press", "Key/Enter", "--home",
    ];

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
    public void The_morning_warps_through_moonrise_and_sunrise_and_walks_without_a_validation_error()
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
        var first = folder.Combine("out", "edge-1.png");
        var second = folder.Combine("out", "edge-2.png");

        // With TAA on, as the shipped Qualities above Lavapipe draw: each --settle still ends (#192).
        var store = new InMemorySettingsStore { Text = Settings.Replace("\"Lavapipe\"", "\"Lavapipe\", \"TemporalAa\": true", StringComparison.Ordinal) };
        string[] args =
        [
            // Play, pause, back to the main menu, and Play again: the morning stops and starts clean.
            "--expect-focus", "Play", "--press", "Key/Enter",
            "--press", "Key/Escape", "--expect-focus", "Resume", "--press", "Key/Up",
            "--expect-focus", "Main menu", "--press", "Key/Enter", "--expect-focus", "Play", "--press", "Key/Enter",

            // Night, half an hour before moonrise; the moon up; the sun up, then a walk towards the moonrise.
            "--settle", "--screenshot", night,
            "--press", "Key/T", "--until", "moonrise+40m", "--press", "Key/T", "--settle", "--screenshot", moonrise,
            "--press", "Key/T", "--until", "sunrise+8m", "--press", "Key/T",
            // With the player's body, which a run has only if it asks, seen from behind for a while.
            "--on-foot", "--hold", "Key/W", "--wait", "12", "--behind", "3.5", "--wait", "72", "--behind", "off", "--wait", "24",
            "--release", "Key/W", "--settle", "--screenshot", sunrise,

            // The same stop twice, a few Frames apart.
            "--stop", "edge", "--settle", "--screenshot", first,
            "--wait", "7", "--stop", "edge", "--settle", "--screenshot", second,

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

        // Every screenshot is kept for a person to look at.
        Keep(night, "morning-night");
        Keep(moonrise, "morning-moonrise");
        Keep(sunrise, "morning-sunrise");

        // A settled still is the same however many Frames came before it (#244): a fifth of the samples and more differed
        // while TAA's jitter stood at another phase. A few may, by one level (docs/design/sample-measuring.md, "The same
        // still twice").
        var (one, other) = (PngImage.Read(first).Samples, PngImage.Read(second).Samples);
        var differ = one.Zip(other).Count(pair => pair.First != pair.Second);
        Assert.True(one.Length == other.Length && differ < one.Length / 100, $"{differ} of {one.Length} samples differ between two stills of the edge stop.");

        // On the ground, Universe Time running: a Frame allocates nothing.
        app.Context.Client.RunFrame();
        Allocations.AssertNone(app.Context.Client.RunFrame, runs: 50);
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
    }

    // M3's exit criterion (docs/plans/m3-procedural-core.md): Play, then the Edge camera stop, facing the forest's hill
    // to the west-south-west at sunrise+150m, then the Interior stop and 50 m on, 150 m from the start, where M3 set the
    // draw counts' bars, each reached at once (the walk itself is measured with --measure,
    // docs/plans/m3-results-sample.md). Its screenshots at the forest's edge
    // and inside it are kept for a person, with zero validation errors and an allocation-free steady Frame. The
    // forest is at full density, so three
    // Frames there also count at most 8 million triangles and 2,000 indirect commands, shadows included. The counts
    // do not depend on the window's size: Detail Levels and the grass's thinning go by angle, and a smaller Hi-Z
    // pyramid only hides less. It first jumps out of the forest before anything settled, 2,700 m east of the Meadow stop,
    // where no placed Node holds most of the forest's variants: --settle still ends there (#314). Before that it stands at
    // the Coast stop, whose sea is kept for a person too, and before that 400 km above it, at the Orbit stop.
    [Fact]
    public void Play_reaches_the_forest_and_keeps_to_the_draw_counts()
    {
        var pack = Path.Combine(Artifacts(), "packs", "caelithaskingdoms.cpack");
        Assert.True(File.Exists(pack), $"The forest needs the sample's cooked Pack at {pack}, as the morning does.");

        using var folder = new TemporaryFolder();
        var orbit = folder.Combine("out", "orbit.png");
        var coast = folder.Combine("out", "coast.png");
        var edge = folder.Combine("out", "edge.png");
        var inside = folder.Combine("out", "inside.png");
        var store = new InMemorySettingsStore { Text = Settings };
        string[] args =
        [
            // The full density for this run alone (#403): the settings file keeps the Quality's.
            "--settings", "Density=1",
            "--expect-focus", "Play", "--press", "Key/Enter",
            "--stop", "orbit", "--settle", "--screenshot", orbit,
            "--stop", "coast", "--settle", "--screenshot", coast,
            "--stop", "meadow", "--face", "90", "--advance", "2700", "--settle",
            "--stop", "edge", "--settle", "--screenshot", edge,
            "--stop", "interior", "--advance", "50", "--settle", "--screenshot", inside,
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
        Assert.Equal(Settings, store.Text);
        Keep(orbit, "orbit");
        Keep(coast, "coast");
        Keep(edge, "forest-edge");
        Keep(inside, "forest-inside");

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

                // The grass blades on the forest floor, thinned under the crowns but there, its fallen leaves and flower
                // heads, and none dropped.
                Assert.InRange(counts.GrassBlades, 1, 208_000);
                Assert.InRange(counts.GrassCards, 1, 112_000); // High's GrassLists, Stemmed and Quads
                Assert.False(counts.GrassOverflowed, "The grass blades or cards overflowed their lists.");
            }
        }

        Allocations.AssertNone(app.Context.Client.RunFrame, runs: 10);
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
    }

    // Three stone walkers beside the field wall, and a horse that grazes: an Authority on its own thread moves them while Frames draw them, without a
    // validation error, and a Frame with all their stones in it allocates nothing. Its screenshot is kept for a person. Then the
    // main menu and a second morning: they begin it anew, and don't fly there from where the first one ended. It ends before the
    // guard at the ruined tower, who breathes and looks at the player, for a screenshot and in the Frames that allocate nothing.
    [Fact]
    public void Stone_walkers_roam_the_meadow_and_a_Frame_with_them_allocates_nothing()
    {
        var pack = Path.Combine(Artifacts(), "packs", "caelithaskingdoms.cpack");
        Assert.True(File.Exists(pack), $"The walkers need the sample's cooked Pack at {pack}, as the morning does.");

        using var folder = new TemporaryFolder();
        var walkers = folder.Combine("out", "walkers.png");
        var guard = folder.Combine("out", "guard.png");
        string[] args =
        [
            "--walkers", "3", "--horses", "1", "--structures", "--guard",
            "--expect-focus", "Play", "--press", "Key/Enter",
            "--stop", "meadow", "--face", "265", "--settle", "--wait", "60", "--screenshot", walkers,
            "--press", "Key/Escape", "--expect-focus", "Resume", "--press", "Key/Up",
            "--expect-focus", "Main menu", "--press", "Key/Enter", "--expect-focus", "Play", "--press", "Key/Enter",
            "--stop", "meadow", "--settle", "--wait", "60",
            "--stop", "way:50.5,69.5,69,1.7,-22", "--settle", "--wait", "10", "--screenshot", guard,
            "--quit",
            "--validation", "--timeout", "600",
        ];
        var time = new FakeTimeProvider();
        var watch = new WalkerWatch();
        using var app = KingdomsGame.Build(args, builder =>
        {
            builder.Time = time;
            builder.SettingsStore = new InMemorySettingsStore { Text = Settings };
            builder.UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = "Walkers", Size = new int2(640, 360) } });
            builder.UseAssets(new AssetOptions
            {
                AssetsDirectory = folder.Combine("assets"),
                PacksDirectory = Path.GetDirectoryName(pack)!,
                CacheDirectory = cache.Directory,
            });
            builder.Use(new FixedStep(time));
            builder.Use(watch);
        });

        var exitCode = (ExitCode)KingdomsGame.Run(app);

        Assert.Equal(ExitCode.Passed, exitCode);
        Keep(walkers, "stone-walkers");
        Keep(guard, "guard");
        Assert.Equal(2, watch.Mornings);
        TestContext.Current.TestOutputHelper?.WriteLine($"A walker got {watch.Furthest:F1} m far, and its longest step from Frame to Frame was {watch.LongestStep:F2} m.");
        Assert.InRange(watch.Furthest, 2, 60);

        // A Frame is a quarter of a second here, of which the Authority catches up with a sixth: at 1 m/s a body goes 0.2 m, and
        // a leg on its way some twice that.
        Assert.InRange(watch.LongestStep, 0.01, 1);
        Assert.True(app.Context.Authority.TicksRun > 100, $"The Authority ran {app.Context.Authority.TicksRun} Ticks.");
        Assert.True(app.Context.Services.TryGet<WalkerDraw>(out var draw) && draw.IsMade, "A walker's stone has no mesh yet.");
        for (var i = 0; i < draw.CountShown; i++)
        {
            Assert.NotEmpty(draw.StonesOf(i).ToArray());
            Assert.DoesNotContain(null, draw.StonesOf(i).ToArray());
        }

        app.Context.Client.RunFrame();
        Allocations.AssertNone(app.Context.Client.RunFrame, runs: 50);
        Assert.Equal(0, app.Context.Rendering.Gpu.ValidationErrorCount);
    }

    // The traveller walks up to the saddled horse by the tower and gets on, rides by the keys and then to a few places at a walk, a trot and a canter, gets off, sits down on the bench by the fire, and goes back to the horse. Each step waits
    // until it has happened, so one that never does fails the run. Nothing of it is a validation error, and a Frame on the horse allocates nothing. Its screenshots are kept for a person.
    [Fact]
    public void The_traveller_rides_the_horse_and_sits_down_by_the_fire()
    {
        var pack = Path.Combine(Artifacts(), "packs", "caelithaskingdoms.cpack");
        Assert.True(File.Exists(pack), $"The ride needs the sample's cooked Pack at {pack}, as the morning does.");

        using var folder = new TemporaryFolder();
        var (ride, bench) = (folder.Combine("out", "ride.png"), folder.Combine("out", "ride-bench.png"));
        string[] args =
        [
            "--structures", "--guard", "--expect-focus", "Play", "--press", "Key/Enter",
            "--stop", "way:56.25,65.4,77,1.7,-10,240", "--on-foot", "--behind", "3.5",
            "--ride", "tower,49.04:65.46:1.5,36.08:61.45:3.3,30.04:40.57:4.5,60.68:37.84:4.5,65.51:55.53:3.3,54.07:67.27:1.5", "--use", "saddle",
            "--hold", "Key/W", "--wait", "8", "--press", "Key/ShiftLeft", "--wait", "8", "--press", "Key/S", "--wait", "4", "--release", "Key/W", "--wait", "8",
            "--ride", "go", "--wait", "40", "--screenshot", ride, "--ride", "over", "--use", "feet",
            "--walk", "51.36:68.23", "--walk", "52.36:72.14", "--walk", "53.01:74.92", "--walk", "53.57:76.26", "--use", "bench", "--wait", "4", "--screenshot", bench,
            "--use", "feet", "--walk", "53.01:74.92", "--walk", "52.36:72.14", "--walk", "51.36:68.23", "--walk", "horse", "--use", "saddle", "--hold", "Key/W", "--wait", "8",
            "--quit",
            "--validation", "--timeout", "400",
        ];
        var time = new FakeTimeProvider();
        using var app = KingdomsGame.Build(args, builder =>
        {
            builder.Time = time;
            builder.SettingsStore = new InMemorySettingsStore { Text = Settings };
            builder.UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = "Ride", Size = new int2(640, 360) } });
            builder.UseAssets(new AssetOptions
            {
                AssetsDirectory = folder.Combine("assets"),
                PacksDirectory = Path.GetDirectoryName(pack)!,
                CacheDirectory = cache.Directory,
            });
            // At home and without a planet to make: what isn't there by then never comes, and its window shouldn't stand there white for longer.
            builder.Use(new FixedStep(time, mostWaitingMinutes: 2.5));
        });

        var exitCode = (ExitCode)KingdomsGame.Run(app);

        Assert.Equal(ExitCode.Passed, exitCode);
        Keep(ride, "ride");
        Keep(bench, "ride-bench");
        Assert.True(app.Context.Services.TryGet<DawnScene>(out var scene));
        Assert.Equal("saddle", scene.SitsOn);
        Assert.InRange(scene.Saddled!.Speed, 1, 5);
        Allocations.AssertNone(app.Context.Client.RunFrame, runs: 50);
        Assert.Equal(0, app.Context.Rendering.Gpu.ValidationErrorCount);
    }

    // The home's sky over a generated body (docs/plans/worlds-sessions-runtime.md, W2c): Play waits until its map is made,
    // and its orbit and coast stops draw without a validation error, the way down between them too, while its ground changes
    // step by step as it is made (W2e). In between the main menu ends the morning, and the next Play goes on with the ground as
    // it had become. A launch of its own, as --body holds for a whole run. It needs no forest, so it takes
    // seconds.
    [Fact]
    public void A_generated_body_is_drawn_from_orbit_and_from_its_coast()
    {
        var pack = Path.Combine(Artifacts(), "packs", "caelithaskingdoms.cpack");
        Assert.True(File.Exists(pack), $"The ground needs the sample's cooked Pack at {pack}, as the morning does.");

        using var folder = new TemporaryFolder();
        var orbit = folder.Combine("out", "orbit.png");
        var coast = folder.Combine("out", "coast.png");
        string[] args =
        [
            "--body", "47:fresh",
            "--expect-focus", "Play", "--press", "Key/Enter",
            "--stop", "orbit", "--settle", "--screenshot", orbit,
            "--press", "Key/Escape", "--expect-focus", "Resume", "--press", "Key/Up",
            "--expect-focus", "Main menu", "--press", "Key/Enter", "--expect-focus", "Play", "--press", "Key/Enter",
            "--stop", "inland", "--settle",
            "--descend", "3", "--wait", "190", "--settle", "--screenshot", coast,
            "--quit",
            "--validation", "--timeout", "840",
        ];
        var time = new FakeTimeProvider();
        using var app = KingdomsGame.Build(args, builder =>
        {
            builder.Time = time;
            builder.SettingsStore = new InMemorySettingsStore { Text = Settings };
            builder.UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = "Body", Size = new int2(192, 108) } });
            builder.UseAssets(new AssetOptions
            {
                AssetsDirectory = folder.Combine("assets"),
                PacksDirectory = Path.GetDirectoryName(pack)!,
                CacheDirectory = cache.Directory,
            });
            builder.Use(new FixedStep(time));
        });

        Assert.Equal(ExitCode.Passed, (ExitCode)KingdomsGame.Run(app));

        Assert.Equal(0, app.Context.Rendering.Gpu.ValidationErrorCount);
        Keep(orbit, "body-orbit");
        Keep(coast, "body-coast");
    }

    // Another world while the home goes on (docs/design/sample-worlds.md): asked for from the forest's edge, landed on, left for a
    // second one, and the home looks as it did, to the still. A second visit makes nothing. The main menu ends it from another
    // world; the next Play is at home, and from a way down there the player comes back to the place they stood at.
    [Fact]
    public void The_player_goes_to_another_world_and_back_and_there_again()
    {
        var pack = Path.Combine(Artifacts(), "packs", "caelithaskingdoms.cpack");
        Assert.True(File.Exists(pack), $"The ground needs the sample's cooked Pack at {pack}, as the morning does.");

        using var folder = new TemporaryFolder();
        var land = folder.Combine("out", "land.png");
        var (before, after) = (folder.Combine("out", "before.png"), folder.Combine("out", "after.png"));
        var (waits, again) = (folder.Combine("out", "waits.json"), folder.Combine("out", "again.json"));
        string[] args =
        [
            "--expect-focus", "Play", "--press", "Key/Enter",
            "--stop", "edge", "--settle", "--screenshot", before,
            "--world", "12", "--world", "5", "--go", "--descend", "2", "--wait", "130", "--settle", "--screenshot", land, "--measure", "8f:" + waits,
            "--world", "12", "--go", "--stop", "land", "--wait", "3",
            "--home", "--stop", "edge", "--settle", "--screenshot", after,

            // The same as a player does it: pick a planet, go, call that off, go all the same, come home, and once more. --go and
            // --home only wait there until the player has arrived.
            .. ToPlanet("Thousand Islands"), "--press", "Key/Enter", "--expect-focus", "Stay here", "--press", "Key/Enter", "--expect-focus", "Go there", "--press", "Key/Enter", "--go", .. ByPauseHome,
            .. ToPlanet("Thousand Islands (ready)"), "--press", "Key/Enter", "--go", .. ByPauseHome,
            "--world", "5", "--go", "--stop", "globe", "--home", "--world", "5", "--go", "--stop", "globe", "--settle", "--measure", "8f:" + again,
            "--press", "Key/Escape", "--expect-focus", "Resume", "--press", "Key/Up",
            "--expect-focus", "Main menu", "--press", "Key/Enter", "--expect-focus", "Play", "--press", "Key/Enter",
            "--world", "5", "--go", "--descend", "10", "--wait", "20", "--home", "--wait", "3", "--quit",
            "--validation", "--timeout", "840",
        ];
        var time = new FakeTimeProvider();
        using var log = new RecordingLoggerProvider();
        using var app = KingdomsGame.Build(args, builder =>
        {
            builder.Time = time;
            builder.ConfigureLogging(logging => logging.AddProvider(log));
            builder.SettingsStore = new InMemorySettingsStore { Text = Settings };
            builder.UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = "World", Size = new int2(640, 720) } });
            builder.UseAssets(new AssetOptions
            {
                AssetsDirectory = folder.Combine("assets"),
                PacksDirectory = Path.GetDirectoryName(pack)!,
                CacheDirectory = cache.Directory,
            });
            builder.Use(new FixedStep(time));
        });

        Assert.Equal(ExitCode.Passed, (ExitCode)KingdomsGame.Run(app));

        Assert.Equal(0, app.Context.Rendering.Gpu.ValidationErrorCount);
        var asked = log.Entries.Where(entry => entry.Message.StartsWith("Asked for world 5", StringComparison.Ordinal)).Select(entry => entry.Message).ToArray();
        Assert.Equal(["Asked for world 5: Baking", "Asked for world 5: Done", "Asked for world 5: Done", "Asked for world 5: Baking"], asked);

        // --measure says how long each world took, step by step; nobody went to the first one yet.
        using (var measured = JsonDocument.Parse(File.ReadAllText(waits)))
        {
            var worlds = measured.RootElement.GetProperty("worlds"u8).EnumerateArray().ToArray();
            Assert.Equal(["12", "5"], worlds.Select(world => world.GetProperty("name"u8).GetString()));
            double[] steps = [.. Waits.Select(wait => worlds[1].GetProperty(wait).GetDouble())];
            Assert.True(steps[0] >= 0 && steps.SequenceEqual(steps.Order()), $"The waits for world 5 are {string.Join(", ", steps)} s.");
            Assert.Equal(-1.0, worlds[0].GetProperty("arrivedSeconds"u8).GetDouble());

            // Every stage of the body's own Bake ran once, for the first look and for the full map.
            var ran = worlds[1].GetProperty("stages"u8).EnumerateArray().Select(stage => (stage.GetProperty("stage"u8).GetString(), stage.GetProperty("size"u8).GetInt32())).ToArray();
            Assert.Equal(worlds[1].GetProperty("bakeStages"u8).GetInt32(), ran.Length);
            Assert.Equal(ran.Length, ran.Distinct().Count());
        }

        // Each later visit is a wait of its own, though the one before ended up there, without exact ground. It ran no stage, over
        // half a second of it was the picture closing and opening, and nobody has landed.
        using (var measured = JsonDocument.Parse(File.ReadAllText(again)))
        {
            foreach (var world in measured.RootElement.GetProperty("worlds"u8).EnumerateArray().TakeLast(2))
            {
                Assert.Equal(("5", true, 0), (world.GetProperty("name"u8).GetString(), world.GetProperty("again"u8).GetBoolean(), world.GetProperty("stages"u8).GetArrayLength()));
                Assert.InRange(world.GetProperty("curtainSeconds"u8).GetDouble(), 0.6, Math.Min(0.8, world.GetProperty("arrivedSeconds"u8).GetDouble()));
                Assert.True(world.GetProperty("landedSeconds"u8).GetDouble() < 0);
            }
        }

        // The second visit by the menu made nothing.
        var planet = log.Entries.Where(entry => entry.Message.StartsWith("Asked for world Thousand Islands", StringComparison.Ordinal)).Select(entry => entry.Message[^4..]).ToArray();
        Assert.Equal(("king", "Done", "Done"), (planet[0], planet[^2], planet[^1]));
        Keep(land, "world-land");
        Keep(after, "world-home");
        var (one, other) = (PngImage.Read(before).Samples, PngImage.Read(after).Samples);
        var differ = one.Zip(other).Count(pair => pair.First != pair.Second);
        Assert.True(differ < one.Length / 100, $"{differ} of {one.Length} samples differ between the home before and after.");

        Assert.True(app.Context.Services.TryGet<DawnScene>(out var scene));
        var (place, start) = (scene.MarkWalk(), scene.World!.Point);
        Assert.True(scene.IsAtHome && !scene.IsHeld);
        Assert.Equal((CameraStop.EyeHeight, 1.0), (place.EyeHeight, Math.Round(double3.Dot(place.Direction, start / start.Length()), 12)));
    }

    // One launch measures two segments in alternating rounds after a warm-up (docs/design/sample-measuring.md):
    // Photoreal, then Anime with fewer parallax steps, each round walking from the same mark after a settle the measurement
    // leaves out.
    // Each measured run writes its own --measure JSON with the settings it switched to, the index lists the runs in
    // order, and the player's settings come back at the end, the renderer's too, vsync included, though every window
    // presented uncapped. --measure-frames adds a line a measured Frame beside each run's JSON. At an output size, the passes list the present pass that blits it into the window (#240).
    // With the walk replayed on the fake clock,
    // both rounds of a segment draw the same triangles, give or take a Node or chunk a worker integrates a Frame apart.
    [Fact]
    public void One_launch_measures_segments_in_alternating_rounds_from_the_same_walk_after_a_settle()
    {
        var pack = Path.Combine(Artifacts(), "packs", "caelithaskingdoms.cpack");
        Assert.True(File.Exists(pack), $"The measurement needs the sample's cooked Pack at {pack}, as the morning does.");

        using var folder = new TemporaryFolder();
        var index = folder.Combine("out", "ab.json");
        var store = new InMemorySettingsStore { Text = Settings };
        string[] args =
        [
            "--expect-focus", "Play", "--press", "Key/Enter", "--hold", "Key/W",
            "--measure-segment", "photo:Shading=Photoreal",
            "--measure-segment", "anime:Shading=Anime,ParallaxSteps=4,Length=6f",
            "--measure-repeat", "2", "--measure-warm-up", "4f", "--measure-frames",
            "--measure", "8f:" + index,
            "--release", "Key/W", "--quit",
            "--validation", "--timeout", "1800",
        ];
        var time = new FakeTimeProvider();
        using var app = KingdomsGame.Build(args, builder =>
        {
            builder.Time = time;
            builder.SettingsStore = store;
            builder.UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = "Segments", Size = new int2(320, 180) }, OutputSize = new int2(384, 216) });
            builder.UseAssets(new AssetOptions
            {
                AssetsDirectory = folder.Combine("assets"),
                PacksDirectory = Path.GetDirectoryName(pack)!,
                CacheDirectory = cache.Directory,
            });
            builder.Use(new FixedStep(time));
        });

        var exitCode = (ExitCode)KingdomsGame.Run(app);

        Assert.Equal(ExitCode.Passed, exitCode);
        Assert.Equal(0, app.Context.Rendering.Gpu.ValidationErrorCount);
        using var runs = JsonDocument.Parse(File.ReadAllText(index));
        var order = runs.RootElement.GetProperty("runs"u8).EnumerateArray()
            .Select(run => (run.GetProperty("name"u8).GetString(), run.GetProperty("round"u8).GetInt32(), run.GetProperty("file"u8).GetString()))
            .ToArray();
        Assert.Equal<(string?, int, string?)>(
            [("photo", 0, null), ("photo", 1, "ab.photo.1.json"), ("anime", 1, "ab.anime.1.json"), ("photo", 2, "ab.photo.2.json"), ("anime", 2, "ab.anime.2.json")],
            order);
        var triangles = new Dictionary<string, double>();
        foreach (var (name, round, file) in order.Skip(1))
        {
            using var run = JsonDocument.Parse(File.ReadAllText(folder.Combine("out", file!)));
            var root = run.RootElement;
            var segment = root.GetProperty("segment"u8);

            // The segment's measured Frames and the four the percentiles skip: the settle's Frames are its own.
            Assert.Equal((name == "anime" ? 6 : 8) + 4, root.GetProperty("frames"u8).GetInt32());
            Assert.InRange(segment.GetProperty("settleFrames"u8).GetInt32(), 30, int.MaxValue);
            Assert.InRange(segment.GetProperty("settleSeconds"u8).GetDouble(), 1, double.MaxValue);
            Assert.Equal(name == "anime" ? "Anime" : "Photoreal", root.GetProperty("shading"u8).GetString());
            Assert.NotEqual("FifoKHR", root.GetProperty("presentMode"u8).GetString());
            Assert.True(root.GetProperty("launchSeconds"u8).GetDouble() > 0);
            var lines = File.ReadAllLines(folder.Combine("out", Path.ChangeExtension(file!, ".frames.csv")));
            var columns = lines[0].Split(',');
            Assert.Equal(1 + (name == "anime" ? 6 : 8), lines.Length);
            Assert.Contains("views/GrassDraw", columns);
            Assert.All(lines, line => Assert.Equal(columns.Length, line.Split(',').Length));
            var passes = root.GetProperty("passesMs"u8);
            Assert.True(passes.TryGetProperty("present"u8, out _), "An output size blits into the window in a present pass, which the run lists.");
            Assert.False(passes.TryGetProperty("screenshot"u8, out _), "No Frame captured, so no screenshot pass is listed.");
            var drawn = root.GetProperty("triangles"u8).GetProperty("p50"u8).GetDouble();
            if (round == 1)
            {
                triangles[name!] = drawn;
            }
            else
            {
                Assert.InRange(drawn, triangles[name!] * 0.98, triangles[name!] * 1.02);
            }
        }

        // The run itself saves nothing (#271). Saving now, as the player's Settings screen would, writes what it left in
        // memory: the player's settings, not the last segment's.
        app.Context.Settings.Save();
        using var saved = JsonDocument.Parse(store.Text!);
        var graphics = saved.RootElement.GetProperty("KingdomsGraphics"u8).Deserialize(KingdomsGraphicsJson.Default.KingdomsGraphics);
        Assert.Equal(new KingdomsGraphics { Quality = GraphicsQuality.Lavapipe }, graphics);
        var rendering = saved.RootElement.GetProperty("RenderingSettings"u8);
        Assert.Equal(0, rendering.GetProperty("ParallaxSteps"u8).GetInt32());
        Assert.True(!rendering.TryGetProperty("VSync"u8, out var vsync) || vsync.GetBoolean(), "The run saved the windows' VSync off.");
    }

    /// <summary>One Asset Cache for both runs: the forest's Generators and Impostor bakes take minutes on lavapipe, and
    /// their output depends only on the Recipes (ADR 0006), so a later run reads what an earlier one made. Within a
    /// process the class's runs share a temporary folder; across processes, CAELITHAS_TEST_ASSET_CACHE names a folder
    /// they all use.</summary>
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

    // Copies a screenshot to artifacts/screenshots/kingdoms/, for a person to look at.
    private static void Keep(string path, string name)
    {
        var target = Path.Combine(Artifacts(), "screenshots", "kingdoms", name + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(path, target, overwrite: true);
    }

    // Follows the first stone of each walker in the renderer: in how many mornings the first walker's was there, how far any got from
    // where it was first seen in one, and the longest way of any from one Frame to the next, in metres.
    private sealed class WalkerWatch : Feature, IFrameSystem
    {
        private readonly double3?[] _first = new double3?[WalkerRules.Most + WalkerRules.MostHinds + WalkerRules.MostHorses];
        private readonly double3?[] _last = new double3?[WalkerRules.Most + WalkerRules.MostHinds + WalkerRules.MostHorses];

        public int Mornings { get; private set; }

        public double Furthest { get; private set; }

        public double LongestStep { get; private set; }

        public override string UseCall => "Use(new WalkerWatch())";

        public override ProcessRoles Roles => ProcessRoles.Client;

        public void Frame(in FrameContext frame)
        {
            if (!frame.Game.Services.TryGet<WalkerDraw>(out var draw))
            {
                return;
            }

            for (var i = 0; i < draw.CountShown; i++)
            {
                var place = draw.StonesOf(i) is [var first, ..] ? first?.Position.Offset : null;
                if (place is { } at)
                {
                    Mornings += i == 0 && _last[i] is null ? 1 : 0;
                    _first[i] = _last[i] is null ? at : _first[i];
                    Furthest = Math.Max(Furthest, (at - _first[i]!.Value).Length());
                    LongestStep = Math.Max(LongestStep, (at - (_last[i] ?? at)).Length());
                }

                _last[i] = place;
            }
        }

        protected override void Start(GameContext game) => game.Client.Add(this);
    }

    // Moves the fake clock one step at the end of every Frame, after the morning and the renderer have used it, except
    // while a step waits on streaming: those Frames depend on the machine, so they spend none of the --timeout. A wait
    // longer than mostWaitingMinutes of real time is taken as one that never ends: time then moves, so --timeout fails the run
    // instead of the test hanging. A guard only: no result depends on it.
    private sealed class FixedStep(FakeTimeProvider time, double mostWaitingMinutes = 5) : Feature, IFrameSystem
    {
        private readonly TimeSpan _mostWaiting = TimeSpan.FromMinutes(mostWaitingMinutes);

        private long? _waitingSince;

        public override string UseCall => "Use(new FixedStep(time))";

        public override ProcessRoles Roles => ProcessRoles.Client;

        public void Frame(in FrameContext frame)
        {
            _waitingSince = frame.Game.ScriptedRun.IsWaiting ? _waitingSince ?? TimeProvider.System.GetTimestamp() : null;
            if (_waitingSince is not { } since || TimeProvider.System.GetElapsedTime(since) > _mostWaiting)
            {
                time.Advance(Step);
            }
        }

        protected override void Start(GameContext game) => game.Client.Add(this);
    }
}
