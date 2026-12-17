using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;

namespace CaelithasEngine.Rendering.Tests.Devices;

// Gpu: --device on the command line picks the GPU a run must render with. A measuring run on a machine with two GPUs
// must never fall back to the other one, so a name that matches no device fails at start, naming every device.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class DeviceArgumentTests
{
    [Fact]
    public void A_device_named_on_the_command_line_that_no_GPU_matches_fails_the_start_naming_the_devices()
    {
        using var folder = new TemporaryFolder();
        const string Missing = "no-such-gpu-n0b";

        var thrown = Record.Exception(() =>
        {
            using var host = TestHost.Start(
                builder => builder
                    .UseClient()
                    .UsePlatform()
                    .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.Combine("cache") })
                    .UseRendering(new RenderingOptions
                    {
                        MainWindow = new WindowOptions { Title = nameof(DeviceArgumentTests), Size = new(64, 48) },
                        NoBrutalSplash = "Engine test, not distributed",
                    }),
                ["--device", Missing, "--quit"]);
        });

        var failure = thrown;
        while (failure is not null and not NotSupportedException)
        {
            failure = failure.InnerException;
        }

        Assert.NotNull(failure);
        Assert.Contains($"'{Missing}', which RenderingOptions.RequiredDevice (--device) asked for", failure.Message, StringComparison.Ordinal);
        Assert.Contains(": acceptable.", failure.Message, StringComparison.Ordinal);
    }
}
