using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Fsr;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using Microsoft.Extensions.Logging;
using TargetReadback = CaelithasEngine.Rendering.Tests.Views.ViewTests.TargetReadback;

namespace CaelithasEngine.Rendering.Tests.Views;

// Gpu: TAA (TemporalAa, taa.slang) on the real device (lavapipe under Xvfb in CI), under synchronization validation,
// on the backlit tree of FoliageTests, whose cut-out leaves shimmer without it. The Post Target after the resolve is
// read back as half floats.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class TemporalAaTests : IDisposable
{
    private static readonly int2 Size = new(192, 192);

    private readonly RecordingLoggerProvider _log = new();

    // The validation layer's errors and its warnings: a sampled image whose view's format differs from the shader's
    // declared one is a warning, not an error, though its loads are undefined (the spec's "Image Format Validation").
    private string ValidationMessages => Validation(_ => true);

    // The same, less one warning in AMD's pinned FidelityFX SDK v1.1.4 (docs/design/fsr-upscaler.md, "Known limits"): its
    // shaders declare the luma history rgba8 over the R16G16B16A16_SFLOAT image it creates. The layer's notice that it
    // stops repeating a message goes too; it follows ten of them, so it hides nothing the rest would not show.
    private string ValidationMessagesBesideFidelityFx => Validation(message =>
        !message.Contains("\"rw_luma_history\"", StringComparison.Ordinal) && !message.Contains("duplicate_message_limit", StringComparison.Ordinal));

    private string Validation(Func<string, bool> kept) => string.Join('\n', _log.Entries
        .Where(e => e.Level == LogLevel.Error || (e.Level == LogLevel.Warning && e.Message.StartsWith("Vulkan validation:", StringComparison.Ordinal)))
        .Select(e => e.Message)
        .Where(kept));

    public void Dispose() => _log.Dispose();

    // The reference: each of the eight jitter phases rendered alone, each just after a cut, which the resolve must pass
    // through untouched, averaged per pixel with Karis's 1 / (1 + luma) weights, the supersampling TAA approximates.
    // Then from a cut, eight Frames of the still tree converge on it: their mean error is under a third of one Frame's
    // and under 1/100 of the [0, 1) range TAA blends in. A cut then restarts the history: the next Frame is exactly
    // its phase rendered alone. Sharpening is off until then. The converged tree, sharpened, matches its goldens,
    // Photoreal and Anime, MSAA asked for but off, and a Frame under TAA allocates nothing.
    [Fact]
    public void A_still_tree_converges_to_its_supersampled_reference_a_cut_restarts_its_history_and_it_matches_its_goldens()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(folder);
        var renderer = host.Game.Rendering;
        renderer.Settings = renderer.Settings with { TemporalAa = true, Msaa = Msaa.X4 };
        var (mesh, view, _) = FoliageTests.Tree(renderer);
        var views = renderer.ViewPass!;
        views.WindSeconds = 10;
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return mesh.MaterialSlots.All(material => FoliageTests.Whole(material.BaseColorTexture) && FoliageTests.Whole(material.NormalTexture));
            },
            "every map at full detail");

        using var readback = new TargetReadback(renderer.Gpu, Size, 4 * sizeof(ushort), VkImageAspectFlags.ColorBit, onArm: true);
        renderer.Graph.AddPass("scene readback", RenderPhase.Capture, TargetReadback.Record, readback)
            .Use(renderer.PostTarget, ResourceAccess.TransferSource)
            .KeepAlive();
        host.Client.RunFrame();
        Assert.Equal(1, views.Samples);
        renderer.Settings = renderer.Settings with { Sharpness = 0 };

        float3[] Read()
        {
            readback.Arm();
            host.Client.RunFrame();
            renderer.Gpu.Device.WaitIdle();
            var halves = readback.Read<ushort>();
            var pixels = new float3[Size.X * Size.Y];
            for (var i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new float3(Half(halves[4 * i]), Half(halves[(4 * i) + 1]), Half(halves[(4 * i) + 2]));
            }

            return pixels;
        }

        var (phases, reference) = Supersampled(view, views, Read);

        var jittered = phases[0].Zip(phases[1]).Count(pair => Distance(pair.First, pair.Second) > 1e-3f);
        Assert.True(jittered > 200, $"Only {jittered} pixels changed between two jitter phases: the projection did not jitter.");

        view.Cut();
        for (var f = 1; f < TemporalAa.Phases; f++)
        {
            host.Client.RunFrame();
        }

        var converged = Read();
        var (single, resolved) = (MeanError(phases[0], reference), MeanError(converged, reference));
        TestContext.Current.TestOutputHelper?.WriteLine($"Mean error against the reference: one Frame {single:F5}, TAA after {TemporalAa.Phases} {resolved:F5}");
        Assert.True(resolved < single / 3, $"TAA's mean error {resolved:F5} is not under a third of one Frame's {single:F5}.");
        Assert.True(resolved < 0.01, $"TAA's mean error {resolved:F5} is not under 0.01.");

        views.HeldJitter = 3;
        view.Cut();
        var restarted = Read();
        var unlike = restarted.Zip(phases[3]).Count(pair => pair.First.X != pair.Second.X || pair.First.Y != pair.Second.Y || pair.First.Z != pair.Second.Z);
        Assert.True(unlike == 0, $"The Frame after a cut differs from its phase rendered alone in {unlike} pixels.");
        views.HeldJitter = null;

        // Turning: from a cut, the camera yaws 0.4 px a Frame for eight Frames. Reprojected by the tree's motion and the
        // sky's turn, the history lands where the reference at the last pose has its leaves. Each Frame's Catmull-Rom
        // resampling softens it, so it is no closer than one sharp Frame (1.1 times its error on the RTX 5090), but a
        // reprojection the wrong way drags leaves across the sky: 2.3 times. The bar sits between, at 1.5.
        var camera = view.Camera;
        var facing = camera.Orientation;
        const double Yaw = 0.002;
        view.Cut();
        for (var f = 1; f < TemporalAa.Phases; f++)
        {
            camera.Orientation = Rotation.Compose(Rotation.About(double3.UnitY, f * Yaw), facing);
            host.Client.RunFrame();
        }

        camera.Orientation = Rotation.Compose(Rotation.About(double3.UnitY, TemporalAa.Phases * Yaw), facing);
        var turned = Read();
        var (turnedPhases, turnedReference) = Supersampled(view, views, Read);
        var (turnedSingle, turnedResolved) = (MeanError(turnedPhases[0], turnedReference), MeanError(turned, turnedReference));
        TestContext.Current.TestOutputHelper?.WriteLine($"Turning, mean error against the reference: one Frame {turnedSingle:F5}, TAA after {TemporalAa.Phases} {turnedResolved:F5}");
        Assert.True(turnedResolved < turnedSingle * 1.5, $"Turning, TAA's mean error {turnedResolved:F5} is not under 1.5 times one Frame's {turnedSingle:F5}.");
        camera.Orientation = facing;

        renderer.Settings = renderer.Settings with { Sharpness = null };
        var photoreal = Converged(host, folder, view, "taa-foliage", TemporalAa.Phases);
        view.ShadingPreset = ShadingPreset.Anime;
        var anime = Converged(host, folder, view, "taa-foliage-anime", TemporalAa.Phases);
        var driver = Goldens.RendererOf(renderer.Timings.Report().Driver);
        Assert.Multiple(
            () => Goldens.AssertMatches(photoreal, driver, "taa-foliage"),
            () => Goldens.AssertMatches(anime, driver, "taa-foliage-anime"));

        // The Impostor's bake allocates on its workers; it waits for this mesh's first use.
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                Assert.NotEqual(ImpostorState.Failed, mesh.Impostor!.State);
                return mesh.Impostor.State == ImpostorState.Ready;
            },
            "the Impostor");
        Allocations.AssertNone(host.Client.RunFrame, runs: 10);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0 && ValidationMessages.Length == 0, ValidationMessages);
    }

    // At a Render Scale of 50%, every target before the resolve is half the output's size and the Post Target the output's.
    // The upscaler seam hands a plug-in picked by name each View's dispatch in FSR's terms, and one that cannot bind leaves
    // TAA's resolve upscaling with one warning. From a cut, the still tree upscaled over
    // its 32 jitter phases converges on the supersampled reference drawn at 100%: under two thirds of one 50% Frame's
    // mean error and under 0.025 (0.018 on the RTX 5090; a jitter the wrong way round measured 0.036), and over the next
    // Frames no leaf or twig blinks. Sharpening is off for those comparisons. Then at 67%, sharpened, the converged tree matches its golden, and a Frame allocates nothing.
    // A View that leaves part of the output uncovered leaves it the scene's clear colour, not what the last Frames drew
    // there. With TAA off, every target is the output's size again.
    [Fact]
    public void At_half_the_Render_Scale_the_Views_draw_at_half_size_and_TAA_upscales_the_tree_to_its_supersampled_reference()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(folder);
        var renderer = host.Game.Rendering;
        renderer.Settings = renderer.Settings with { TemporalAa = true };
        var (mesh, view, _) = FoliageTests.Tree(renderer);
        var views = renderer.ViewPass!;
        views.WindSeconds = 10;
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return mesh.MaterialSlots.All(material => FoliageTests.Whole(material.BaseColorTexture) && FoliageTests.Whole(material.NormalTexture));
            },
            "every map at full detail");

        using var readback = new TargetReadback(renderer.Gpu, Size, 4 * sizeof(ushort), VkImageAspectFlags.ColorBit, onArm: true);
        renderer.Graph.AddPass("post readback", RenderPhase.Capture, TargetReadback.Record, readback)
            .Use(renderer.PostTarget, ResourceAccess.TransferSource)
            .KeepAlive();
        var gbuffer = renderer.GBuffer;
        var sizes = new TargetSizes([renderer.SceneTarget, renderer.DepthTarget, gbuffer.Normals, gbuffer.Materials, gbuffer.Motion, renderer.PostTarget]);
        renderer.Graph.AddPass("target sizes", RenderPhase.Capture, TargetSizes.Record, sizes).KeepAlive();
        var upscaling = renderer.Upscaling!;
        renderer.Settings = renderer.Settings with { Sharpness = 0 };
        host.Client.RunFrame();

        float3[] Read()
        {
            readback.Arm();
            host.Client.RunFrame();
            renderer.Gpu.Device.WaitIdle();
            var halves = readback.Read<ushort>();
            var pixels = new float3[Size.X * Size.Y];
            for (var i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new float3(Half(halves[4 * i]), Half(halves[(4 * i) + 1]), Half(halves[(4 * i) + 2]));
            }

            return pixels;
        }

        var (_, reference) = Supersampled(view, views, Read);
        renderer.Settings = renderer.Settings with { RenderScale = 0.5f };
        host.Client.RunFrame();
        var half = Size / 2;
        Assert.Equal([half, half, half, half, half, Size], sizes.Sizes);

        var seam = new RecordingUpscaler();
        renderer.AddUpscaler("recording", _ => seam);
        renderer.Settings = renderer.Settings with { Upscaler = "recording" };
        host.Client.RunFrame();
        renderer.Settings = renderer.Settings with { Upscaler = "" };
        var dispatch = Assert.Single(seam.Views);

        // A plug-in that cannot bind, as FSR on lavapipe: one warning, and TAA's resolve upscales that Frame and on.
        renderer.AddUpscaler("unbindable", _ => new RecordingUpscaler { BindFails = true });
        renderer.Settings = renderer.Settings with { Upscaler = "unbindable" };
        host.Client.RunFrame();
        host.Client.RunFrame();
        Assert.Same(renderer.TemporalAaResolve, upscaling.Upscaler);
        Assert.Single(_log.Entries, e => e.Level == LogLevel.Warning && e.Message.StartsWith("Upscaler 'unbindable' is unavailable", StringComparison.Ordinal));
        renderer.Settings = renderer.Settings with { Upscaler = "" };
        Assert.Equal((half, Size, new float2(half.X, half.Y), 0f), (dispatch.RenderSize, dispatch.OutputSize, dispatch.MotionScale, dispatch.Sharpness));

        views.HeldJitter = 0;
        view.Cut();
        var single = MeanError(Read(), reference);
        views.HeldJitter = null;
        view.Cut();
        for (var f = 1; f < TemporalAa.MostPhases; f++)
        {
            host.Client.RunFrame();
        }

        var resolved = MeanError(Read(), reference);
        TestContext.Current.TestOutputHelper?.WriteLine($"At 50%, mean error against the 100% reference: one Frame {single:F5}, TAA after {TemporalAa.MostPhases} {resolved:F5}");
        Assert.True(resolved < single * 2 / 3, $"At 50%, TAA's mean error {resolved:F5} is not under two thirds of one Frame's {single:F5}.");
        Assert.True(resolved < 0.025, $"At 50%, TAA's mean error {resolved:F5} is not under 0.025.");

        // Still converged, the tree must hold still: the jitter's misses of a leaf or a twig are no disocclusion (#320:
        // 21 pixels on a laptop RTX 3070, 705 when they were).
        var shown = Enumerable.Range(0, 4).Select(_ => Read()).ToArray();
        var blinking = Enumerable.Range(0, shown[0].Length).Count(i => shown.Max(image => Distance(image[i], shown[0][i])) > 0.1f);
        TestContext.Current.TestOutputHelper?.WriteLine($"At 50%, pixels of the still tree that vary by more than 0.1 over 4 Frames: {blinking}");
        Assert.True(blinking < 100, $"At 50%, {blinking} pixels of the still tree vary by more than 0.1 over 4 Frames.");

        // At exactly 50% a thread resolves a block of 2 x 2 pixels, which must be the resolve every other Render Scale takes,
        // a thread a pixel: from a cut, with the camera yawing 0.7 px a Frame, the two give the same picture. Not in phases 1
        // and 2, whose jitter of a quarter texel leaves two texels equally near: there the pixels' resolve takes either,
        // by how the GPU rounds. Phases 3 to 11 shift the blocks by every step there is, -1, 0 and 1 pixel along each axis.
        float3[] Turning(bool perPixel)
        {
            renderer.TemporalAaResolve!.PerPixel = perPixel;
            var facing = view.Camera.Orientation;
            view.Cut();
            for (var f = 3; f < 12; f++)
            {
                views.HeldJitter = f;
                view.Camera.Orientation = Rotation.Compose(Rotation.About(double3.UnitY, f * 0.0035), facing);
                host.Client.RunFrame();
            }

            var image = Read();
            Assert.Equal(!perPixel, renderer.TemporalAaResolve.ByBlocks);
            view.Camera.Orientation = facing;
            views.HeldJitter = null;
            renderer.TemporalAaResolve.PerPixel = false;
            return image;
        }

        var (byPixel, byBlock) = (Turning(perPixel: true), Turning(perPixel: false));
        var (apart, unlike) = (MeanError(byBlock, byPixel), byBlock.Zip(byPixel).Count(pair => Distance(pair.First, pair.Second) > 0.01f));
        TestContext.Current.TestOutputHelper?.WriteLine($"At 50%, turning, a block's resolve against a pixel's: mean {apart:F6}, {unlike} pixels past 0.01");

        // A pixel on the edge of the disocclusion test may fall to its other side: one did on the RTX 5090.
        Assert.True(apart < 1e-4 && unlike < 10, $"At 50%, resolving by blocks differs from resolving by pixels: mean {apart:F6}, {unlike} pixels past 0.01.");

        renderer.Settings = renderer.Settings with { Sharpness = null };
        renderer.Settings = renderer.Settings with { RenderScale = 0.67f };
        host.Client.RunFrame();
        var golden = Converged(host, folder, view, "taa-foliage-67", TemporalAa.PhasesAt(TemporalAa.RenderSizeOf(Size, 0.67f), Size));
        Goldens.AssertMatches(golden, Goldens.RendererOf(renderer.Timings.Report().Driver), "taa-foliage-67");
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                Assert.NotEqual(ImpostorState.Failed, mesh.Impostor!.State);
                return mesh.Impostor.State == ImpostorState.Ready;
            },
            "the Impostor");
        Allocations.AssertNone(host.Client.RunFrame, runs: 10);

        var corner = Read()[0];
        Assert.True(corner.X > 0 || corner.Y > 0 || corner.Z > 0, $"The corner {corner} drew nothing before the inset.");
        view.Area = new ViewArea(0.25f, 0.25f, 0.5f, 0.5f);
        host.Client.RunFrame();
        var inset = Read();
        var clear = renderer.Upscaling!.ClearColor;
        foreach (var i in (ReadOnlySpan<int>)[0, Size.X - 1, (Size.Y - 1) * Size.X, inset.Length - 1])
        {
            Assert.Equal(new float3(clear.X, clear.Y, clear.Z), inset[i]);
        }

        view.Area = ViewArea.Full;
        renderer.Settings = renderer.Settings with { TemporalAa = false };
        host.Client.RunFrame();
        host.Client.RunFrame();
        Assert.Equal([Size, Size, Size, Size, Size, Size], sizes.Sizes);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0 && ValidationMessages.Length == 0, ValidationMessages);
    }

    // What a pixel no longer shows leaves its history (#320 keeps it only where nothing moved). Before a still checkered
    // wall, whose contrast is so high that the clipping lets a grey ghost through, a grey box moves 4 px a Frame: where it
    // was in the last eight Frames, the wall is as near its converged self as Frames that restarted there can be (0.022
    // on a laptop RTX 3070; 0.064 when nothing restarts). An inset View close to the wall, at rest as the View under it,
    // then goes: the next Frame, the View under it is exactly its phase rendered alone there.
    [Fact]
    public void A_moving_box_and_an_inset_View_that_goes_leave_no_ghost_on_a_checkered_wall()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(folder);
        var renderer = host.Game.Rendering;

        // No shadow of the box on the wall, and no occlusion, whose noise takes another pattern just after a cut.
        renderer.Settings = renderer.Settings with
        {
            TemporalAa = true,
            Sharpness = 0,
            Shadows = ShadowQuality.Off,
            ContactShadows = false,
            AmbientOcclusion = OcclusionQuality.Off,
        };
        var frame = new ReferenceFrames().Root;
        renderer.Light = new DirectionalLight(frame, new double3(0, 0, 1), new float3(1, 1, 1), 0.2f);
        var wall = new UniversePosition(frame, new double3(0, 0, -10));
        renderer.AddMesh(renderer.CreateMesh(Checkers(0), CheckerIndices()), wall).Albedo = new float3(0.05f, 0.05f, 0.05f);
        renderer.AddMesh(renderer.CreateMesh(Checkers(1), CheckerIndices()), wall).Albedo = new float3(0.9f, 0.9f, 0.9f);
        var view = renderer.AddView(new Camera { Position = new UniversePosition(frame, default), VerticalFieldOfView = 1.0 });
        var views = renderer.ViewPass!;

        using var readback = new TargetReadback(renderer.Gpu, Size, 4 * sizeof(ushort), VkImageAspectFlags.ColorBit, onArm: true);
        renderer.Graph.AddPass("post readback", RenderPhase.Capture, TargetReadback.Record, readback)
            .Use(renderer.PostTarget, ResourceAccess.TransferSource)
            .KeepAlive();
        host.Client.RunFrame();
        host.Client.RunFrame();

        float3[] Read()
        {
            readback.Arm();
            host.Client.RunFrame();
            renderer.Gpu.Device.WaitIdle();
            var halves = readback.Read<ushort>();
            var pixels = new float3[Size.X * Size.Y];
            for (var i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new float3(Half(halves[4 * i]), Half(halves[(4 * i) + 1]), Half(halves[(4 * i) + 2]));
            }

            return pixels;
        }

        view.Cut();
        for (var f = 1; f < TemporalAa.Phases; f++)
        {
            host.Client.RunFrame();
        }

        var bare = Read();

        // The box's front, 4.7 m away, spans 22 px and moves 4 px a Frame, for 24 Frames. Its left edge ends near column
        // 121, so the columns 94 to 117 are those it left one to eight Frames ago.
        var (vertices, indices) = ViewTests.Cube();
        var box = renderer.AddMesh(renderer.CreateMesh(vertices, indices), new UniversePosition(frame, default));
        box.Scale = 0.6;
        box.Albedo = new float3(0.4f, 0.4f, 0.4f);
        const double Step = 0.107;
        for (var f = 0; f < 24; f++)
        {
            box.Position = new UniversePosition(frame, new double3(-1.5 + (f * Step), 0, -5));
            host.Client.RunFrame();
        }

        box.Position = new UniversePosition(frame, new double3(-1.5 + (24 * Step), 0, -5));
        var passed = Read();
        var (vacated, count) = (0.0, 0);
        for (var y = 88; y < 104; y++)
        {
            for (var x = 94; x < 118; x++, count++)
            {
                vacated += Distance(passed[(y * Size.X) + x], bare[(y * Size.X) + x]);
            }
        }

        vacated /= count;
        TestContext.Current.TestOutputHelper?.WriteLine($"Mean error where the box was: {vacated:F5}");
        Assert.True(vacated < 0.04, $"Where the box was, the wall is {vacated:F5} from its converged self on average.");
        renderer.RemoveMesh(box);

        views.HeldJitter = 3;
        view.Cut();
        var alone = Read();
        var inset = renderer.AddView(new Camera { Position = new UniversePosition(frame, new double3(0, 0, -7)), VerticalFieldOfView = 1.0 }, new ViewArea(0.25f, 0.25f, 0.5f, 0.5f));
        for (var f = 0; f < 4; f++)
        {
            host.Client.RunFrame();
        }

        renderer.RemoveView(inset);
        var uncovered = Read();
        var ghosts = 0;
        for (var y = (Size.Y / 4) + 2; y < (Size.Y * 3 / 4) - 2; y++)
        {
            for (var x = (Size.X / 4) + 2; x < (Size.X * 3 / 4) - 2; x++)
            {
                ghosts += Distance(uncovered[(y * Size.X) + x], alone[(y * Size.X) + x]) > 0 ? 1 : 0;
            }
        }

        Assert.True(ghosts == 0, $"{ghosts} pixels under the inset that went differ from their phase rendered alone.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0 && ValidationMessages.Length == 0, ValidationMessages);
    }

    // FSR 3.1 (CaelithasEngine.Rendering.Fsr) at the seam, picked by name at a Render Scale of 67%: from a cut, the still
    // tree upscaled over its 24 jitter phases converges on the supersampled reference drawn at 100%, closer than one
    // 67% Frame and within 0.025 (TAA's bar at 50%), sharpening off. Sharpened, a Frame under FSR allocates nothing, and
    // nor does one after switching to TAA's own upscale and back at run time. Half a split screen at the corner FSR upscales
    // into its own area. An inset View, which FSR's dispatch cannot place, goes to TAA's resolve, bound for it then: the
    // output around it is the clear colour.
    [Fact]
    [Trait("Category", "LocalGpu")]
    public void FSR_upscales_the_tree_to_its_supersampled_reference_and_switching_upscalers_at_run_time_allocates_nothing()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(folder);
        var renderer = host.Game.Rendering;
        renderer.AddUpscaler(FsrUpscaler.Name, device => new FsrUpscaler(device));
        renderer.Settings = renderer.Settings with { TemporalAa = true };
        var (mesh, view, _) = FoliageTests.Tree(renderer);
        var views = renderer.ViewPass!;
        views.WindSeconds = 10;
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return mesh.MaterialSlots.All(material => FoliageTests.Whole(material.BaseColorTexture) && FoliageTests.Whole(material.NormalTexture));
            },
            "every map at full detail");

        using var readback = new TargetReadback(renderer.Gpu, Size, 4 * sizeof(ushort), VkImageAspectFlags.ColorBit, onArm: true);
        renderer.Graph.AddPass("post readback", RenderPhase.Capture, TargetReadback.Record, readback)
            .Use(renderer.PostTarget, ResourceAccess.TransferSource)
            .KeepAlive();
        var upscaling = renderer.Upscaling!;
        renderer.Settings = renderer.Settings with { Sharpness = 0 };
        host.Client.RunFrame();

        float3[] Read()
        {
            readback.Arm();
            host.Client.RunFrame();
            renderer.Gpu.Device.WaitIdle();
            var halves = readback.Read<ushort>();
            var pixels = new float3[Size.X * Size.Y];
            for (var i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new float3(Half(halves[4 * i]), Half(halves[(4 * i) + 1]), Half(halves[(4 * i) + 2]));
            }

            return pixels;
        }

        var (_, reference) = Supersampled(view, views, Read);
        renderer.Settings = renderer.Settings with { RenderScale = 0.67f, Upscaler = FsrUpscaler.Name };
        host.Client.RunFrame();
        Assert.True(
            upscaling.Upscaler is FsrUpscaler,
            "FSR is not upscaling: " + string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message)));
        var phases = TemporalAa.PhasesAt(TemporalAa.RenderSizeOf(Size, 0.67f), Size);
        views.HeldJitter = 0;
        view.Cut();
        var single = MeanError(Read(), reference);
        views.HeldJitter = null;
        view.Cut();
        for (var f = 1; f < phases; f++)
        {
            host.Client.RunFrame();
        }

        var resolved = MeanError(Read(), reference);
        TestContext.Current.TestOutputHelper?.WriteLine($"FSR at 67%, mean error against the 100% reference: one Frame {single:F5}, after {phases} {resolved:F5}");
        Assert.True(resolved < single, $"FSR's mean error {resolved:F5} at 67% is not under one Frame's {single:F5}.");
        Assert.True(resolved < 0.025, $"FSR's mean error {resolved:F5} at 67% is not under 0.025.");
        Assert.Equal(0, ((FsrUpscaler)upscaling.Upscaler).LastError);

        renderer.Settings = renderer.Settings with { Sharpness = null };
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                Assert.NotEqual(ImpostorState.Failed, mesh.Impostor!.State);
                return mesh.Impostor.State == ImpostorState.Ready;
            },
            "the Impostor");
        Allocations.AssertNone(host.Client.RunFrame, runs: 10);
        renderer.Settings = renderer.Settings with { Upscaler = "" };
        host.Client.RunFrame();
        Allocations.AssertNone(host.Client.RunFrame, runs: 10);
        renderer.Settings = renderer.Settings with { Upscaler = FsrUpscaler.Name };
        host.Client.RunFrame();
        Allocations.AssertNone(host.Client.RunFrame, runs: 10);

        // A View at the corner that covers part of the output, as one half of a split screen: FSR upscales it into its own
        // area, and the rest keeps the clear colour.
        view.Area = ViewArea.LeftHalf;
        host.Client.RunFrame();
        var half = Read();
        Assert.IsType<FsrUpscaler>(upscaling.Upscaler);
        var right = half[((Size.Y / 2) * Size.X) + (Size.X * 3 / 4)];
        Assert.Equal(new float3(upscaling.ClearColor.X, upscaling.ClearColor.Y, upscaling.ClearColor.Z), right);

        view.Area = new ViewArea(0.25f, 0.25f, 0.5f, 0.5f);
        host.Client.RunFrame();
        var inset = Read();
        Assert.True(upscaling.FallbackBound, "TAA's resolve is not bound for the inset.");
        var clear = upscaling.ClearColor;
        Assert.Equal(new float3(clear.X, clear.Y, clear.Z), inset[0]);
        var middle = inset[((Size.Y / 2) * Size.X) + (Size.X / 2)];
        Assert.True(middle.X > 0 || middle.Y > 0 || middle.Z > 0, "The inset drew nothing.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0 && ValidationMessagesBesideFidelityFx.Length == 0, ValidationMessagesBesideFidelityFx);
    }

    private const int CheckerCells = 64;

    // Every second cell of a checkered wall facing +Z, 12 m wide: at 10 m a cell spans 3.3 px. The two halves are odd 0 and 1.
    private static MeshVertex[] Checkers(int odd)
    {
        const float Cell = 12f / CheckerCells;
        var vertices = new List<MeshVertex>();
        for (var y = 0; y < CheckerCells; y++)
        {
            for (var x = (y + odd) % 2; x < CheckerCells; x += 2)
            {
                foreach (var (a, b) in ((int, int)[])[(0, 0), (1, 0), (1, 1), (0, 1)])
                {
                    vertices.Add(new MeshVertex(new float3(((x + a) * Cell) - 6, ((y + b) * Cell) - 6, 0), float3.UnitZ));
                }
            }
        }

        return [.. vertices];
    }

    private static uint[] CheckerIndices() =>
        [.. Enumerable.Range(0, CheckerCells * CheckerCells / 2).SelectMany(q => (uint[])[0, 1, 2, 0, 2, 3], (q, corner) => (uint)(4 * q) + corner)];

    // The reference: each of the eight jitter phases rendered alone, each just after a cut, which the resolve must pass
    // through untouched, averaged per pixel with Karis's 1 / (1 + luma) weights, the supersampling TAA approximates.
    private static (float3[][] Phases, float3[] Reference) Supersampled(View view, ViewPass views, Func<float3[]> read)
    {
        var phases = new float3[TemporalAa.Phases][];
        for (var k = 0; k < TemporalAa.Phases; k++)
        {
            views.HeldJitter = k;
            view.Cut();
            phases[k] = read();
        }

        views.HeldJitter = null;
        var reference = new float3[phases[0].Length];
        for (var i = 0; i < reference.Length; i++)
        {
            var (sum, weights) = (default(float3), 0f);
            foreach (var phase in phases)
            {
                var weight = 1f / (1f + Luma(phase[i]));
                (sum, weights) = (sum + (phase[i] * weight), weights + weight);
            }

            reference[i] = sum * (1f / weights);
        }

        return (phases, reference);
    }

    // The screenshot of the last of a cycle of jitter phases after a cut, from phase 0: every phase once.
    private static string Converged(TestHost host, TemporaryFolder folder, View view, string name, int phases)
    {
        view.Cut();
        for (var f = 1; f < phases; f++)
        {
            host.Client.RunFrame();
        }

        var path = folder.Combine("out", name + ".png");
        var shot = host.Game.Rendering.TakeScreenshot(path);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return shot.IsFinished;
            },
            name);
        Assert.True(shot.IsWritten, shot.Failure);
        return path;
    }

    // A fake upscaler at the seam: keeps the dispatches of the Frame it recorded and draws nothing, or fails to bind.
    private sealed class RecordingUpscaler : IUpscaler
    {
        public UpscalerView[] Views { get; private set; } = [];

        // Whether Bind throws, as a plug-in on a device it cannot run on.
        public bool BindFails { get; init; }

        public float MipBiasOffset => -1f;

        public void Bind(GraphImages images, in UpscalerTargets targets)
        {
            if (BindFails)
            {
                throw new InvalidOperationException("this device cannot run it");
            }
        }

        public void Release()
        {
        }

        public void Record(in PassContext pass, in UpscalerTargets targets, ReadOnlySpan<UpscalerView> views) => Views = views.ToArray();

        public void Dispose()
        {
        }
    }

    // The size each of some targets is bound at, read as the plan records.
    private sealed class TargetSizes(GraphResource[] targets)
    {
        private readonly GraphResource[] _targets = targets;

        public int2[] Sizes { get; } = new int2[targets.Length];

        public static void Record(in PassContext pass)
        {
            var state = (TargetSizes)pass.State!;
            for (var t = 0; t < state._targets.Length; t++)
            {
                state.Sizes[t] = pass.Images.Size(state._targets[t]);
            }
        }
    }

    private static float Half(ushort bits) => (float)BitConverter.UInt16BitsToHalf(bits);

    private static float Luma(float3 c) => (0.2126f * c.X) + (0.7152f * c.Y) + (0.0722f * c.Z);

    // The difference in the space TAA blends in, c / (1 + luma), where every channel lies in [0, 1).
    private static float Distance(float3 a, float3 b)
    {
        var d = (a * (1f / (1f + Luma(a)))) - (b * (1f / (1f + Luma(b))));
        return MathF.Max(MathF.Abs(d.X), MathF.Max(MathF.Abs(d.Y), MathF.Abs(d.Z)));
    }

    private static double MeanError(float3[] image, float3[] reference)
    {
        var sum = 0.0;
        for (var i = 0; i < image.Length; i++)
        {
            sum += Distance(image[i], reference[i]);
        }

        return sum / image.Length;
    }

    private TestHost Start(TemporaryFolder folder)
    {
        var host = TestHost.Start(builder => builder
            .ConfigureLogging(logging => logging.AddProvider(_log))
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() })
            .UseRendering(new RenderingOptions
            {
                NoBrutalSplash = "Engine test, not distributed",
                MainWindow = new WindowOptions { Title = nameof(TemporalAaTests), Size = Size },
                Validation = true,
            }));
        host.Game.Rendering.Hdr = HdrMode.Sdr;
        return host;
    }
}
