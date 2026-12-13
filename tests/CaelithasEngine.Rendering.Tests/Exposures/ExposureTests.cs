using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Tests.Views;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Exposures;

// Gpu: auto exposure end to end on the real device (lavapipe under Xvfb in the nightly job), under synchronization
// validation: the histogram pass, its readback two Frames late and the adaptation, on fake time.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class ExposureTests : IDisposable
{
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(0.1);

    private readonly RecordingLoggerProvider _log = new();

    // Noon over slice 12's test scene, then the sun 256 times dimmer and back. Everything in view is lit by the sun, so
    // the metered exposure moves by 8 EV each way. At 10 Frames a second of fake time, darker takes 9.2 s to come within
    // 0.25 EV and lighter 3.1 s (ExposureMeter.Adapt with the default speeds), plus the readback's Frames.
    [Fact]
    public void Auto_exposure_follows_an_eight_stop_light_step_within_a_set_number_of_Frames_and_a_Frame_allocates_nothing()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ExposureTests) + " light step", folder, new int2(96, 48));
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        var earth = AtmosphereDesc.Earth;
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var zone = frames.Add(FrameKind.Zone, system, FramePlacement.At(new double3(0, earth.GroundRadius, 0)));
        renderer.Frames = frames;
        var sun = renderer.AddAtmosphere(earth, new UniversePosition(system, default));
        renderer.Light = new DirectionalLight(zone, new double3(-0.5, 0.8, -0.3), new float3(1), 0.1f);
        renderer.AddView(new Camera { Orientation = Rotation.About(double3.UnitX, 0.05), Position = new UniversePosition(zone, new double3(0, 2.5, 9)) });
        ViewTests.AddTestScene(renderer, zone);
        renderer.AutoExposure = new AutoExposure();

        var day = Settle(host);
        Assert.Equal(["scene clear", "atmosphere", "views", "sky", "sky objects", "exposure", "output"], renderer.Plan.Passes.Select(p => p.Pass.Name));
        sun.SunIlluminance /= 256;
        var darker = FramesUntilWithin(host, day - 8);
        var night = Settle(host);
        sun.SunIlluminance *= 256;
        var lighter = FramesUntilWithin(host, day);

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"day EV100 {day:F2}, dimmed {night:F2}: darker in {darker} Frames, lighter in {lighter}, at {1 / Step.TotalSeconds} Frames a second");
        Assert.Equal(day - 8, night, 0.25);
        Assert.InRange(darker, 90, 100);
        Assert.InRange(lighter, 30, 36);

        Allocations.AssertNone(
            () =>
            {
                host.Advance(Step);
                host.Client.RunFrame();
            },
            runs: 20);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    public void Dispose() => _log.Dispose();

    // Frames on fake time until the exposure moves less than 0.005 EV a Frame for five Frames; returns where it settled.
    private static double Settle(TestHost host)
    {
        var renderer = host.Game.Rendering;
        var still = 0;
        var last = double.NaN;
        Eventually.Until(
            () =>
            {
                host.Advance(Step);
                host.Client.RunFrame();
                var ev = renderer.Exposure.Ev100;
                still = Math.Abs(ev - last) < 0.005 ? still + 1 : 0;
                last = ev;
                return still >= 5;
            },
            "the exposure to settle",
            maxSpins: 2_000);
        return last;
    }

    private static int FramesUntilWithin(TestHost host, double target)
    {
        var frames = 0;
        Eventually.Until(
            () =>
            {
                host.Advance(Step);
                host.Client.RunFrame();
                frames++;
                return Math.Abs(host.Game.Rendering.Exposure.Ev100 - target) <= 0.25;
            },
            $"the exposure to reach EV100 {target:F2}",
            maxSpins: 1_000);
        return frames;
    }

    private string ValidationErrors => string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message));

    private TestHost Start(string title, TemporaryFolder folder, int2 size) => TestHost.Start(builder => builder
        .ConfigureLogging(logging => logging.AddProvider(_log))
        .UseClient()
        .UsePlatform()
        .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.Combine("cache") })
        .UseRendering(new RenderingOptions
        {
            NoBrutalSplash = "Engine test, not distributed",
            MainWindow = new WindowOptions { Title = title, Size = size },
            Validation = true,
        }));
}
