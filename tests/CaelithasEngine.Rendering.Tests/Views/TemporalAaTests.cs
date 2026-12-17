using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using Microsoft.Extensions.Logging;
using TargetReadback = CaelithasEngine.Rendering.Tests.Views.ViewTests.TargetReadback;

namespace CaelithasEngine.Rendering.Tests.Views;

// Gpu: TAA (TemporalAa, taa.slang) on the real device (lavapipe under Xvfb in CI), under synchronization validation,
// on the backlit tree of FoliageTests, whose cut-out leaves shimmer without it. The Scene Target after the resolve is
// read back as half floats.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class TemporalAaTests : IDisposable
{
    private static readonly int2 Size = new(192, 192);

    private readonly RecordingLoggerProvider _log = new();

    private string ValidationErrors => string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message));

    public void Dispose() => _log.Dispose();

    // The reference: each of the eight jitter phases rendered alone, each just after a cut, which the resolve must pass
    // through untouched, averaged per pixel with Karis's 1 / (1 + luma) weights, the supersampling TAA approximates.
    // Then from a cut, eight Frames of the still tree converge on it: their mean error is under a third of one Frame's
    // and under 1/100 of the [0, 1) range TAA blends in. A cut then restarts the history: the next Frame is exactly
    // its phase rendered alone. The converged tree matches its goldens, Photoreal and Anime, MSAA asked for but off, and
    // a Frame under TAA allocates nothing.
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
            .Use(renderer.SceneTarget, ResourceAccess.TransferSource)
            .KeepAlive();
        host.Client.RunFrame();
        Assert.Equal(1, views.Samples);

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

        (float3[][] Phases, float3[] Reference) Supersampled()
        {
            var phases = new float3[TemporalAa.Phases][];
            for (var k = 0; k < TemporalAa.Phases; k++)
            {
                views.HeldJitter = k;
                view.Cut();
                phases[k] = Read();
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

        var (phases, reference) = Supersampled();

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
        var (turnedPhases, turnedReference) = Supersampled();
        var (turnedSingle, turnedResolved) = (MeanError(turnedPhases[0], turnedReference), MeanError(turned, turnedReference));
        TestContext.Current.TestOutputHelper?.WriteLine($"Turning, mean error against the reference: one Frame {turnedSingle:F5}, TAA after {TemporalAa.Phases} {turnedResolved:F5}");
        Assert.True(turnedResolved < turnedSingle * 1.5, $"Turning, TAA's mean error {turnedResolved:F5} is not under 1.5 times one Frame's {turnedSingle:F5}.");
        camera.Orientation = facing;

        var photoreal = Converged(host, folder, view, "taa-foliage");
        view.ShadingPreset = ShadingPreset.Anime;
        var anime = Converged(host, folder, view, "taa-foliage-anime");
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
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // The screenshot of the eighth Frame after a cut, from jitter phase 0: every phase once.
    private static string Converged(TestHost host, TemporaryFolder folder, View view, string name)
    {
        view.Cut();
        for (var f = 1; f < TemporalAa.Phases; f++)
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
            .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.Combine("cache") })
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
