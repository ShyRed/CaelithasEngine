using System.Globalization;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Rendering.Devices;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Noise;

// Gpu: the noise parity probe on the real device (lavapipe under Xvfb in the nightly job), under validation. The start-up
// probe has graded the device; the full 4,096-point set then matches the float twin and the double path. Lavapipe
// never fuses a multiply and an add, so there it must be Exact; on another device the grade is logged, and only Failed
// fails. The cost per million samples is logged, not asserted: budgets belong in Bench.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class NoiseProbeTests : IDisposable
{
    private const int TimedSamples = 1 << 20;
    private const int TimedRuns = 7;

    // Lavapipe takes up to about 3 s for 2^20 samples.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private readonly RecordingLoggerProvider _log = new();

    public void Dispose() => _log.Dispose();

    [Fact]
    public void The_GPU_noise_matches_the_float_twin_and_the_double_path_over_the_full_probe_set()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(folder);
        var renderer = host.Game.Rendering;
        var probe = renderer.Noise;
        Assert.NotNull(probe);
        var output = TestContext.Current.TestOutputHelper;
        output?.WriteLine($"{renderer.Gpu.Info.Name}, {probe.Floats}; start-up probe: {renderer.NoiseParity}");

        // First: a start-up probe that timed out leaves the probe unusable. Run this class alone to see it in the first
        // Renderer of a process, where lavapipe still has to compile the shader (#358).
        Assert.True(renderer.NoiseParity != NoiseParity.Failed, renderer.NoiseReport.ToString());

        var report = probe.Probe(NoiseProbe.MaxPoints, Timeout);
        output?.WriteLine(report.ToString());

        string[] kinds = ["gradient", "fbm (4 octaves)", "ridged (4 octaves)", "warp", "worley"];
        for (var kind = 0; kind < kinds.Length; kind++)
        {
            var runs = new double[TimedRuns];
            for (var run = 0; run < TimedRuns; run++)
            {
                runs[run] = probe.Time(kind, TimedSamples, Timeout);
            }

            Array.Sort(runs);
            output?.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{kinds[kind]}: median {runs[TimedRuns / 2] / 1e6:F3} ms per 2^20 samples (min {runs[0] / 1e6:F3}, max {runs[^1] / 1e6:F3})"));
        }

        Assert.True(report.Parity != NoiseParity.Failed, report.ToString());
        Assert.True(renderer.Gpu.Info.Kind != DeviceKind.Cpu || report.Parity == NoiseParity.Exact, report.ToString());
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message)));
    }

    private TestHost Start(TemporaryFolder folder) => TestHost.Start(builder => builder
        .ConfigureLogging(logging => logging.AddProvider(_log))
        .UseClient()
        .UsePlatform()
        .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() })
        .UseRendering(new RenderingOptions
        {
            NoBrutalSplash = "Engine test, not distributed",
            MainWindow = new WindowOptions { Title = nameof(NoiseProbeTests), Size = new int2(64, 64) },
            Validation = true,
        }));
}
