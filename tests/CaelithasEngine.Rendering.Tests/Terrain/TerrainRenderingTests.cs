using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Terrain;

// Gpu: terrain on the real device (lavapipe under Xvfb in the nightly job), under synchronization validation. Three
// tests: a Scripted Run that flies from orbit to the ground and walks, with its ground golden and a steady Frame; the
// wireframe Debug View over a magenta sky, where any hole between Nodes would show the sky; and the ground casting
// into the sun's nearest cascade while the View looks away from it. The Views pass's GPU time,
// which here is the terrain's, is logged, not asserted: budgets belong in Bench (docs/design/testing-and-ci.md).
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class TerrainRenderingTests : IDisposable
{
    private static readonly double3 Place = new(0.4, 0.7, 0.6);
    private static readonly double3 North = new(0, 0, 1);

    // The sun low over the place, so slopes shade.
    private static readonly DirectionalLight Sun = new(default, new double3(-0.7, 0.6, 0.4), new float3(1), 0.15f);

    private readonly RecordingLoggerProvider _log = new();

    [Fact]
    public void A_Scripted_Run_flies_from_orbit_to_the_ground_and_walks_then_matches_its_golden_and_a_Frame_allocates_nothing()
    {
        using var folder = new TemporaryFolder();
        var screenshot = folder.Combine("out", "terrain-ground.png");
        var timings = folder.Combine("out", "timings.json");
        using var host = Start(
            nameof(TerrainRenderingTests) + " run",
            folder,
            new int2(192, 108),
            builder => builder.Use(new FlightFeature()),
            ["--fly", "90", "--settle", "--walk", "60", "--settle", "--screenshot", screenshot, "--gpu-timing", timings, "--quit", "--timeout", "600"]);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;

        var exitCode = host.App.Run();

        Assert.True(ExitCode.Passed == (ExitCode)exitCode, $"The run ended with {(ExitCode)exitCode}.\n{Errors}");
        Goldens.AssertMatches(screenshot, Goldens.RendererOf(renderer.Timings.Report().Driver), "terrain-ground");
        host.Client.RunFrame();
        Allocations.AssertNone(host.Client.RunFrame, runs: 20);
        Report(host);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);
    }

    [Fact]
    public void The_wireframe_Debug_View_shows_no_sky_between_Nodes_and_matches_its_golden()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(TerrainRenderingTests) + " wireframe", folder, new int2(512, 288), null, []);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.Light = Sun;
        var surface = Surface();
        var terrain = renderer.AddTerrain(surface, new UniversePosition(new ReferenceFrames().Root, default), new TerrainOptions { PixelError = 12 });
        terrain.Wireframe = true;

        // 300 km up, pitched down so the whole view is ground, the top corners 26 degrees down and the horizon 17: from
        // 300 km below to 650 km out, across a level or two. Triangles of up to 12 px keep the lines apart.
        var walker = new GroundCamera(surface, terrain.Centre, Place, North) { EyeHeight = 300_000, Pitch = -1.15 };
        var view = renderer.AddView(walker.Camera);
        view.SkyColor = new float3(1, 0, 1);
        Settle(host, terrain);

        var path = folder.Combine("out", "terrain-wireframe.png");
        var shot = renderer.TakeScreenshot(path);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return shot.IsFinished;
            },
            "the wireframe screenshot");
        Assert.True(shot.IsWritten, shot.Failure);

        // The sky is the only magenta: ground and lines have as much green as red or blue, give or take.
        var png = PngImage.Read(path);
        var margin = 40 * png.Max / 255;
        var sky = 0;
        for (var y = 0; y < png.Height; y++)
        {
            for (var x = 0; x < png.Width; x++)
            {
                var green = png.Sample(x, y, 1);
                sky += png.Sample(x, y, 0) > green + margin && png.Sample(x, y, 2) > green + margin ? 1 : 0;
            }
        }

        Assert.True(sky == 0, $"{sky} sky pixels show through the ground.");
        Goldens.AssertMatches(path, Goldens.RendererOf(renderer.Timings.Report().Driver), "terrain-wireframe");
        // From 300 km the relief hides some farther Nodes behind nearer ones: the GPU's Hi-Z cull leaves them out.
        TestContext.Current.TestOutputHelper?.WriteLine($"{terrain.Stats}");
        Assert.True(terrain.Stats.Occluded > 0, $"The Hi-Z cull hid no Node: {terrain.Stats}.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);
    }

    // The sun's shadows come from all the ground the View selected, not only what it sees: looking up at the sky under
    // a sun overhead, the flat ground around the camera fills the nearest cascade's map. Casting only the Nodes in view
    // left 98% of it empty. The selection is the Scripted Run's, fine enough under the eye that the ground lies inside
    // the cascade's box.
    [Fact]
    public void Ground_out_of_view_still_fills_the_nearest_shadow_cascade()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(TerrainRenderingTests) + " casters", folder, new int2(128, 72), null, []);
        var renderer = host.Game.Rendering;
        var surface = new TerrainGenerator().Generate(
            new TerrainRecipe { Seed = new Seed(15), Radius = 6_371_000, ContinentOctaves = 3, DetailOctaves = 4, DetailHeight = 2 },
            new GenContext(new GenScratch(0)));
        var terrain = renderer.AddTerrain(
            surface, new UniversePosition(new ReferenceFrames().Root, default), new TerrainOptions { PixelError = 1, PoolSlots = 2048, Threads = 4, Priority = ThreadPriority.Normal });
        var walker = new GroundCamera(surface, terrain.Centre, Place, North) { Pitch = 1.3 };
        renderer.Light = new DirectionalLight(default, walker.Direction, new float3(1), 0.15f);
        renderer.AddView(walker.Camera);
        Settle(host, terrain);

        using var readback = new Views.ViewTests.ShadowReadback(renderer.Gpu, renderer.ViewPass!.ShadowMaps);
        renderer.Graph.AddPass("shadow readback", RenderPhase.Capture, Views.ViewTests.ShadowReadback.Record, readback).KeepAlive();
        host.Client.RunFrame();
        renderer.Gpu.Device.WaitIdle();
        var depth = readback.Read();

        var empty = depth.Count(d => d == 0);
        Assert.True(empty < depth.Length / 100, $"{empty} of {depth.Length} texels of the nearest cascade have no ground: {terrain.Stats}.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);
    }

    // Slice 5's soil, grass, moss and rock as ground layers, triplanar in body-fixed axes, seen from 8 m above the point
    // where three cube faces meet: the face edges, where the grid's directions turn, show no seam, in either Shading
    // Preset, and a steady Frame with the textured ground allocates nothing.
    [Theory]
    [InlineData("Photoreal", "terrain-corner")]
    [InlineData("Anime", "terrain-corner-anime")]
    public void Generated_ground_layers_meet_without_a_seam_where_three_cube_faces_meet_in_each_shading_preset(string presetName, string golden)
    {
        var preset = presetName == "Anime" ? ShadingPreset.Anime : ShadingPreset.Photoreal;
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(TerrainRenderingTests) + " corner", folder, new int2(256, 160), null, []);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        var corner = new double3(1, 1, 1) / Math.Sqrt(3);
        renderer.Light = new DirectionalLight(default, new double3(0.9, 0.4, 0.8), new float3(1.3f), 0.15f);
        renderer.PostEffects = preset.PostEffects;
        var surface = Surface();
        var terrain = renderer.AddTerrain(surface, new UniversePosition(new ReferenceFrames().Root, default), new TerrainOptions { PixelError = 4 });
        var context = new GenContext(new GenScratch(0));
        var generator = new MaterialTextureGenerator();
        TerrainLayer Layer(MaterialTemplate template) => new(renderer.CreateMaterial(generator.Generate(MaterialRecipe.From(template, Seed.From(16), 256), context)));
        terrain.Material = new TerrainMaterial
        {
            Shore = Layer(MaterialTemplate.Soil),
            Flat = Layer(MaterialTemplate.Grass),
            Slope = Layer(MaterialTemplate.Moss),
            Steep = Layer(MaterialTemplate.Rock),
        };

        var walker = new GroundCamera(surface, terrain.Centre, corner, North) { EyeHeight = 8, Pitch = -1.2 };
        var view = renderer.AddView(walker.Camera);
        view.ShadingPreset = preset;
        Settle(host, terrain);
        var maps = terrain.Material.ToMaterials()
            .SelectMany(m => (MaterialTexture[])[m.BaseColorTexture, m.NormalTexture, m.MetallicRoughnessTexture, m.HeightTexture])
            .Select(slot => slot.Current!)
            .ToArray();
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return maps.All(map => map.ResidentLevel == 0);
            },
            "every layer's maps at full detail");

        var path = folder.Combine("out", golden + ".png");
        var shot = renderer.TakeScreenshot(path);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return shot.IsFinished;
            },
            "the corner screenshot");
        Assert.True(shot.IsWritten, shot.Failure);
        TestContext.Current.TestOutputHelper?.WriteLine($"Ground {surface.Sample(corner).Height:F1} m above the radius; {terrain.Stats}");
        Goldens.AssertMatches(path, Goldens.RendererOf(renderer.Timings.Report().Driver), golden);
        Allocations.AssertNone(host.Client.RunFrame, runs: 10);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);
    }

    public void Dispose() => _log.Dispose();

    private string Errors => string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message));

    // Runs Frames until streaming has nothing left to request or integrate for three Frames in a row.
    private static void Settle(TestHost host, TerrainInstance terrain)
    {
        var quiet = 0;
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                quiet = Settled(terrain) ? quiet + 1 : 0;
                return quiet >= 3;
            },
            "terrain streaming to settle");
    }

    // Nothing left to request or integrate, at the pixel error asked for: what is drawn no longer depends on timing.
    private static bool Settled(TerrainInstance terrain) =>
        terrain.Stats is { Requested: 0, Integrated: 0 } && terrain.Stats.PixelError == terrain.Options.PixelError && terrain.Pool.PendingCount == 0;

    // The terrain's GPU time: the Views pass over 20 Frames with it, less 20 without it.
    private static void Report(TestHost host)
    {
        var renderer = host.Game.Rendering;
        var terrain = renderer.Terrains[0];
        var stats = terrain.Stats;
        var with = ViewsPass(host);
        terrain.Visible = false;
        var without = ViewsPass(host);
        terrain.Visible = true;
        var report = renderer.Timings.Report();
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{report.Gpu} ({report.Driver}), {host.Client.FramesRun} Frames in all, {stats}, Tile Pool {terrain.Pool.Bytes >> 20} MiB: " +
            $"terrain {with - without:F3} ms (views pass {with:F3} ms with it, {without:F3} ms without)");
    }

    private static double ViewsPass(TestHost host)
    {
        var timings = host.Game.Rendering.Timings;
        var pass = timings.Passes.ToList().IndexOf("views");
        var sum = 0.0;
        for (var i = 0; i < 20; i++)
        {
            host.Client.RunFrame();
            sum += timings.LastPassMilliseconds(pass);
        }

        return sum / 20;
    }

    // Steeper and rougher than the streaming tests' Surface, so the ground shades and the golden shows it.
    private static TerrainSurface Surface() => new TerrainGenerator().Generate(
        new TerrainRecipe { Seed = new Seed(15), Radius = 6_371_000, ContinentOctaves = 3, DetailOctaves = 10, DetailHeight = 5_000 },
        new GenContext(new GenScratch(0)));

    private TestHost Start(string title, TemporaryFolder folder, int2 size, Func<EngineAppBuilder, EngineAppBuilder>? more, string[] args) => TestHost.Start(
        builder =>
        {
            builder
                .ConfigureLogging(logging => logging.AddProvider(_log))
                .UseClient()
                .UsePlatform()
                .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.Combine("cache") })
                .UseRendering(new RenderingOptions
                {
                    NoBrutalSplash = "Engine test, not distributed",
                    MainWindow = new WindowOptions { Title = title, Size = size },
                    Validation = true,
                });
            more?.Invoke(builder);
        },
        args);

    // The run's scene and its steps: --fly N (from 2,000 km above the ground down to eye height over N Frames, from
    // looking straight down to looking ahead), --walk N (1.5 m a Frame, turning slowly) and --settle (until streaming
    // has settled; fails after 5,000 Frames).
    private sealed class FlightFeature : Feature
    {
        public override string UseCall => "Use(new FlightFeature())";

        public override ProcessRoles Roles => ProcessRoles.Client;

        protected override void Validate(FeatureCheck check) => check.Require<RenderingFeature>("UseRendering()");

        protected override void Start(GameContext game)
        {
            // 1 px at 108 px high asks as much as 4 px at 430 px: deep enough to reach the finest level under the eye
            // (TerrainOptions.PixelError). The pool is large enough that selection never coarsens, which would make
            // what is drawn depend on how fast the Generation threads ran. Lavapipe takes the CPU too, so the Generation
            // threads run at normal priority, four of them.
            var renderer = game.Rendering;
            renderer.Light = Sun;
            var surface = Surface();
            var terrain = renderer.AddTerrain(
                surface, new UniversePosition(new ReferenceFrames().Root, default), new TerrainOptions { PixelError = 1, PoolSlots = 2048, Threads = 4, Priority = ThreadPriority.Normal });
            var walker = new GroundCamera(surface, terrain.Centre, Place, North);
            renderer.AddView(walker.Camera);
            game.ScriptedRun.AddStep("--fly", frames => new FlyStep(walker, int.Parse(frames, System.Globalization.CultureInfo.InvariantCulture)), example: "90");
            game.ScriptedRun.AddStep("--walk", frames => new WalkStep(walker, int.Parse(frames, System.Globalization.CultureInfo.InvariantCulture)), example: "60");
            game.ScriptedRun.AddStep("--settle", () => new SettleStep(terrain));
        }
    }

    private sealed class FlyStep(GroundCamera walker, int frames) : IScriptedStep
    {
        private const double Orbit = 2_000_000;
        private const double Eye = 1.7;
        private int _frame;

        public StepStatus Advance()
        {
            var t = Math.Min(1, (double)_frame / frames);
            walker.EyeHeight = Math.Exp(Math.Log(Orbit) + ((Math.Log(Eye) - Math.Log(Orbit)) * t));
            walker.Pitch = (-Math.PI / 2) + (((Math.PI / 2) - 0.12) * t);
            return _frame++ < frames ? StepStatus.Running : StepStatus.Done;
        }
    }

    private sealed class WalkStep(GroundCamera walker, int frames) : IScriptedStep
    {
        private int _frame;

        public StepStatus Advance()
        {
            walker.Walk(1.5, 0);
            walker.Turn(0.004);
            return ++_frame < frames ? StepStatus.Running : StepStatus.Done;
        }
    }

    private sealed class SettleStep(TerrainInstance terrain) : IScriptedStep
    {
        private int _quiet;
        private int _frames;

        public StepStatus Advance()
        {
            _quiet = Settled(terrain) ? _quiet + 1 : 0;
            if (_quiet >= 3)
            {
                return StepStatus.Done;
            }

            return ++_frames < 5_000 ? StepStatus.Running : StepStatus.Failed($"Terrain streaming did not settle in 5,000 Frames: {terrain.Stats}.");
        }
    }
}
