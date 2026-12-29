using Brutal.Numerics;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Rocks;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Rendering.Bodies;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using CaelithasEngine.Universe.Rails;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Bodies;

// Gpu: generated bodies drawn by themselves while they are made, replaced and removed, on the real device under validation.
// Small bodies and a small window, as a software renderer in CI draws every Frame of it.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class BodyDrawingTests : IDisposable
{
    private const double Radius = 100_000;

    private static readonly double3 Up = new double3(0.4, 0.7, 0.6) / new double3(0.4, 0.7, 0.6).Length();

    private readonly RecordingLoggerProvider _log = new();

    // From the first shape to exact ground in one terrain, then to the body that replaces it, and away: the ground at the end is
    // what a terrain made from it shows, a Frame at rest allocates nothing, and the GPU has its memory back.
    [Fact]
    public void A_body_appears_with_its_first_shape_gets_better_is_replaced_and_leaves_nothing_behind()
    {
        using var folder = new TemporaryFolder();
        using var host = Start("body", folder);
        var (renderer, bodies, drawing) = (host.Game.Rendering, host.Game.Bodies, host.Game.BodyDrawing);
        var frames = renderer.Frames = new ReferenceFrames();
        var system = System(frames);
        drawing.Look = body => BodyLook.Of(body) with { SunIlluminance = 90_000, Air = body.Pressure > 0 ? BodyLook.Of(body).Air : null, Terrain = new TerrainOptions { PixelError = 24, ContactLevel = 0, PoolSlots = 512, MaxIntegrations = 32, ChangeSeconds = 0.2 } };
        renderer.Settings = renderer.Settings with { Shadows = ShadowQuality.Off, AmbientOcclusion = OcclusionQuality.Off, ContactShadows = false };
        renderer.PostEffects = PostEffects.None;

        // A sea and no air, whose sky would take a software renderer longer than all the rest.
        var recipe = new BodyRecipe { Seed = 5, Radius = Radius, OceanShare = 0.5, Pressure = 0 };
        var body = bodies.Add(recipe, Place(frames, system, 0));
        frames.Update(default);
        var view = renderer.AddView(Above(frames, system, body));
        renderer.Light = new DirectionalLight(system, new double3(0.9, 0.3, 0.3), new float3(1), 0.05f);
        Made(() => body.Bake!.Shape is not null, "the first shape");

        // Its pipelines come from a thread of their own. No Frame until then, or the coarse map would come first.
        host.Client.RunFrame();
        Assert.Null(drawing.Body);
        Ready(renderer);
        Until(() => drawing.Body is not null, "the body");
        var terrain = drawing.Terrain!;
        Assert.Equal((body, null, false, 1), (drawing.Body, drawing.Atmosphere, drawing.IsSettled, renderer.Terrains.Count));
        var first = Assert.IsType<CoarseSurface>(terrain.Surface);
        Until(() => terrain.Stats.Drawn > 6, "the first shape to be drawn");
        Made(() => body.Ground?.Drawn is not null, "the coarse map");
        host.Client.RunFrame();
        Assert.Equal((true, first), (terrain.IsChanging, terrain.Surface));
        Until(() => drawing.IsSettled && IsStill(terrain), "its exact ground");
        Assert.Same(terrain, drawing.Terrain);
        Assert.Same(body.Ground!.Drawn, terrain.Surface);
        Assert.True(first.Sample(Up).Height != terrain.Surface.Sample(Up).Height);
        Allocations.AssertNone(host.Client.RunFrame, runs: 10);

        // Stones on it, by the list its look or the game gives: placed once all exact ground they read is there, at rest without
        // allocating, again for another list, and gone with it.
        Assert.True(drawing.IsScatterSettled);
        var stones = StoneRecipe.StonyDesert(3) with { Smallest = 0.6, Largest = 4, Details = new DetailBudgets(400, 150, 50, 20) };
        // None from 20 km up, where nobody sees them, and nobody waits for them; as many as before after a look from up there.
        drawing.Scatter = StoneScatter.Of(stones, end: 0.01f, reach: 150);
        Assert.False(drawing.IsScatterSettled);
        Until(() => drawing.IsScatterSettled, "no stones from high up");
        Assert.Equal(0, drawing.ScatterInstances);
        var (high, low) = (view.Camera, Above(frames, system, body, terrain.Surface, 60));
        view.Camera = low;
        view.Cut();
        host.Client.RunFrame();
        Until(() => drawing.IsScatterSettled, "its stones");
        var many = drawing.ScatterInstances;
        view.Camera = high;
        host.Client.RunFrame();
        Assert.Equal((0, true), (drawing.ScatterInstances, drawing.IsScatterSettled));
        view.Camera = low;
        host.Client.RunFrame();
        Until(() => drawing.IsScatterSettled, "its stones again");
        Assert.Equal(many, drawing.ScatterInstances);
        Until(() => drawing.IsSettled && IsStill(terrain), "the ground around");
        Allocations.AssertNone(host.Client.RunFrame, runs: 10);
        drawing.Scatter = StoneScatter.Of(stones with { Cover = 0.03, Below = new ScatterBelow(60, 200) }, end: 0.01f, reach: 150);
        Until(() => drawing.IsScatterSettled, "fewer stones");
        Assert.InRange(drawing.ScatterInstances, 0, many / 3);
        Assert.True(many > 50, $"Only {many} stones.");
        drawing.Scatter = [];
        view.Camera = high;
        view.Cut();
        host.Client.RunFrame();
        Assert.Equal(0, drawing.ScatterInstances);
        Until(() => drawing.IsSettled && IsStill(terrain), "the ground from high up");

        // It looks as a terrain made from its ground does.
        var seen = Picture("seen");
        terrain.Visible = false;
        var fresh = renderer.AddTerrain(terrain.Surface, terrain.Centre, terrain.Options with { CanChange = false });
        Until(() => IsStill(fresh), "a terrain of its own");
        Assert.InRange(Off(seen, Picture("expected")), 0, 0.15);
        renderer.RemoveTerrain(fresh);
        terrain.Visible = true;

        // Another one in its place, which never gets farther than its first shape.
        var next = bodies.Replace(body, recipe with { Seed = 6 });
        Made(() => next.Bake!.Shape is not null, "the next body's first shape");
        next.Bake!.Cancel();
        Until(() => drawing.Body == next && drawing.IsSettled && IsStill(terrain), "the next body");
        Assert.Equal((terrain, true), (drawing.Terrain, body.IsRemoved));
        Assert.NotEqual(first.Sample(Up).Height, Assert.IsType<CoarseSurface>(terrain.Surface).Sample(Up).Height);

        // Back to the first, all of which the Asset Cache has: its map comes with its shape. There is ground all the time, also
        // when another replaces it while it still fades in.
        next = bodies.Replace(next, recipe);
        Until(() => drawing.Body == next && terrain.IsChanging, "the first body to fade in");
        next = bodies.Replace(next, recipe);
        Until(
            () =>
            {
                Assert.Same(terrain, drawing.Terrain);
                return drawing.Body == next && drawing.IsSettled;
            },
            "the first body again");
        Assert.Same(next.Ground!.Drawn, terrain.Surface);

        // A second body, 500 km off and with air: one of the two is drawn, the one that looks larger.
        var airy = bodies.Add(recipe with { Seed = 7, Pressure = 1 }, Place(frames, system, 500_000));
        frames.Update(default);
        Made(() => airy.Bake!.Shape is not null, "the second body's first shape");
        host.Client.RunFrame();
        Assert.Equal((next, 1), (drawing.Body, renderer.Terrains.Count));
        view.Camera = Above(frames, system, airy);
        view.Cut();
        host.Client.RunFrame();
        Assert.Equal((airy, 1, 1), (drawing.Body, renderer.Terrains.Count, renderer.Atmospheres.Count));
        Assert.Equal((Radius, 90_000), (drawing.Atmosphere!.Description.GroundRadius, drawing.Atmosphere.SunIlluminance));

        // The usual look: air, or an empty Atmosphere, never none.
        Assert.Equal((AtmosphereDesc.Empty(Radius), AtmosphereDesc.Earth.Thickness), (BodyLook.Of(next).Air, BodyLook.Of(airy).Air!.Thickness));
        Assert.NotEqual(AtmosphereDesc.Empty(Radius), BodyLook.Of(airy).Air);
        terrain = drawing.Terrain!;

        // Removed, with the rest of the renderer still drawing; and off.
        var used = Used(renderer);
        bodies.Remove(airy);
        host.Client.RunFrame();
        Assert.Equal((next, 1, 0), (drawing.Body, renderer.Terrains.Count, renderer.Atmospheres.Count));

        // A View that has nothing to do with the frames, and one at the very centre.
        var light = renderer.Light;
        (view.Camera, renderer.Light) = (new Camera(), light with { Frame = default });
        host.Client.RunFrame();
        Assert.Null(drawing.Body);
        renderer.Light = light;
        view.Camera = new Camera { Position = new UniversePosition(next.Frame, default) };
        host.Client.RunFrame();
        Assert.Equal((next, 1), (drawing.Body, renderer.Terrains.Count));
        drawing.IsOn = false;
        host.Client.RunFrame();
        Assert.Equal((null, null, null, 0, 0), (drawing.Body, drawing.Terrain, drawing.Atmosphere, renderer.Terrains.Count, renderer.Atmospheres.Count));
        var freed = used - Used(renderer);
        TestContext.Current.TestOutputHelper?.WriteLine($"{host.Client.FramesRun} Frames; freed {freed >> 20} MiB of {used >> 20}");
        Assert.InRange(freed, terrain.Pool.Bytes, used);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);

        // Stages take seconds, in which a software renderer would draw for nothing.
        void Made(Func<bool> condition, string what) => Eventually.Until(
            () =>
            {
                bodies.Integrate();
                return condition();
            },
            what);

        // A Frame waits until what it asked for is built.
        void Until(Func<bool> condition, string what) => Eventually.Until(
            () =>
            {
                if (host.Game.Generation.Stats.Finished < Math.Min(renderer.Terrains.Sum(ground => ground.Visible ? ground.Stats.Requested : 0), 24))
                {
                    return false;
                }

                host.Time.Advance(TimeSpan.FromSeconds(0.1));
                host.Client.RunFrame();
                return condition();
            },
            what);

        PngImage Picture(string name)
        {
            var file = folder.Combine("out", name + ".png");
            var shot = renderer.TakeScreenshot(file);
            Until(() => shot.IsFinished, "a screenshot");
            Assert.True(shot.IsWritten, shot.Failure);
            return PngImage.Read(file);
        }
    }

    // The pipelines for ground that changes are made on a thread, which has to end when the samples per pixel change, as those it
    // is making fit no more, and when the renderer closes. Off, as in a game that shows its bodies later.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pipelines_being_made_make_way_for_new_samples_and_for_the_end(bool isClosed)
    {
        using var folder = new TemporaryFolder();
        using (var host = Start(isClosed ? "closed" : "samples", folder))
        {
            var (renderer, bodies, drawing) = (host.Game.Rendering, host.Game.Bodies, host.Game.BodyDrawing);
            var frames = renderer.Frames = new ReferenceFrames();
            (renderer.PostEffects, drawing.IsOn) = (PostEffects.None, false);
            var view = renderer.AddView(new Camera());
            host.Client.RunFrame();
            Assert.False(drawing.IsReady);
            var system = System(frames);
            var body = bodies.Add(new BodyRecipe { Seed = 5, Radius = Radius, Pressure = 0 }, Place(frames, system, 0));
            frames.Update(default);
            host.Client.RunFrame();
            if (!isClosed)
            {
                renderer.Settings = renderer.Settings with { Msaa = Msaa.X4, Shadows = ShadowQuality.Off, AmbientOcclusion = OcclusionQuality.Off, ContactShadows = false };
                host.Client.RunFrame();
                host.Client.RunFrame();
                Ready(renderer);

                // Drawn with them: validation would name any made for the samples there were.
                (view.Camera, drawing.IsOn) = (Above(frames, system, body), true);
                Eventually.Until(
                    () =>
                    {
                        host.Time.Advance(TimeSpan.FromSeconds(0.1));
                        host.Client.RunFrame();
                        return drawing.Terrain is { IsChanging: true, Stats.Drawn: > 0 };
                    },
                    "ground that changes");
                host.Client.RunFrame();

                // The other preset's come after those in use. A View that asks for them before waits, and draws.
                view.ShadingPreset = ShadingPreset.Anime;
                host.Client.RunFrame();
                host.Client.RunFrame();
            }

            Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);
        }

        Assert.Equal("", Errors);
    }

    public void Dispose() => _log.Dispose();

    private static void Ready(Renderer renderer) => Eventually.Until(renderer.PrepareChangingTerrain, "the pipelines for ground that changes");

    private string Errors => string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message));

    private static bool IsStill(TerrainInstance terrain) =>
        terrain.Stats is { Requested: 0, Integrated: 0 } && terrain.Pool.PendingCount == 0;

    private static FrameId System(ReferenceFrames frames) =>
        frames.Add(FrameKind.StarSystem, frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default)), FramePlacement.InSector(default, default));

    private static BodyPlace Place(ReferenceFrames frames, FrameId system, double away) => new()
    {
        Frames = frames,
        Around = system,
        Orbit = Orbit.Physical(1e30, 1e20, 1.5e9 + away, default),
        Spin = new Spin(doubleQuat.Identity, 86_400_000_000, default, 0),
    };

    // From 20 km up in the Star System's frame, with the horizon in view.
    private static Camera Above(ReferenceFrames frames, FrameId system, Body body, ISurface? ground = null, double height = 20_000)
    {
        var ball = ground ?? new TerrainGenerator().Generate(new TerrainRecipe { Radius = body.Recipe.Radius }, new GenContext(new GenScratch(0)));
        var centre = frames.Convert(new UniversePosition(body.Frame, default), system);
        return new GroundCamera(ball, centre, Up, new double3(0, 0, 1)) { EyeHeight = height, Pitch = -0.7 }.Camera;
    }

    // Bytes of all that the renderer holds on the GPU.
    private static long Used(Renderer renderer)
    {
        Span<VmaBudget> budgets = stackalloc VmaBudget[16];
        budgets.Clear();
        renderer.Gpu.Allocator.GetHeapBudgets(budgets);
        var used = 0L;
        foreach (var heap in budgets)
        {
            used += (long)heap.Statistics.AllocationBytes;
        }

        return used;
    }

    // How far two pictures are apart on average, of 255.
    private static double Off(PngImage a, PngImage b)
    {
        var sum = 0.0;
        for (var n = 0; n < a.Samples.Length; n++)
        {
            sum += Math.Abs(a.Samples[n] - b.Samples[n]);
        }

        return sum / a.Samples.Length * 255 / a.Max;
    }

    private TestHost Start(string title, TemporaryFolder folder) => TestHost.Start(
        builder => builder
            .ConfigureLogging(logging => logging.AddProvider(_log))
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() })
            .UseBodies()
            .UseRendering(new RenderingOptions
            {
                NoBrutalSplash = "Engine test, not distributed",
                MainWindow = new WindowOptions { Title = nameof(BodyDrawingTests) + " " + title, Size = new int2(128, 72) },
                Validation = true,
            })
            .UseBodyDrawing(),
        []);
}
