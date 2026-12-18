using System.Text.Json;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Output;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Tests.Screenshots;

// Gpu: a Scripted Run on the real device (lavapipe under Xvfb in the nightly job) under synchronization validation. It
// screenshots a known clear colour, which must decode to what the CPU reference computes, and match the renderer's golden.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class ScreenshotRunTests
{
    private const string Title = nameof(ScreenshotRunTests);

    [Fact]
    public void A_Scripted_Run_screenshots_a_clear_colour_as_the_CPU_reference_encodes_it_and_writes_the_timings()
    {
        using var folder = new TemporaryFolder();
        var screenshot = folder.Combine("out", "clear-colour.png");
        var timings = folder.Combine("out", "timings.json");
        using var host = TestHost.Start(
            builder => builder
                .UseClient()
                .UsePlatform()
                .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.Combine("cache") })
                .UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = Title, Size = new(64, 48) }, Validation = true, NoBrutalSplash = "Engine test, not distributed" }),
            ["--wait", "2", "--screenshot", screenshot, "--gpu-timing", timings, "--quit", "--timeout", "60"]);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.ClearColor = new float4(0.18f, 0.5f, 1.5f, 1f);

        var exitCode = host.App.Run();

        Assert.Equal(ExitCode.Passed, (ExitCode)exitCode);
        var png = PngImage.Read(screenshot);
        var expected = Expected(renderer.ClearColor, renderer.Output);
        Assert.Equal((renderer.MainSwapchain.Extent.X, renderer.MainSwapchain.Extent.Y, 8), (png.Width, png.Height, png.BitDepth));
        for (var i = 0; i < png.Samples.Length; i++)
        {
            Assert.True(Math.Abs(png.Samples[i] - expected[i % 3]) <= 1, $"Sample {i} is {png.Samples[i]}, the CPU reference {expected[i % 3]}.");
        }

        using var report = JsonDocument.Parse(File.ReadAllText(timings));
        var passes = report.RootElement.GetProperty("passes"u8).EnumerateArray().Select(p => p.GetProperty("pass"u8).GetString());
        Assert.Equal(["scene clear", "scene copy", "output", "screenshot"], passes);
        Assert.True(report.RootElement.GetProperty("frames"u8).GetInt64() > 0 || !renderer.Timings.IsSupported);
        Goldens.AssertMatches(screenshot, Goldens.RendererOf(renderer.Timings.Report().Driver), "clear-colour");

        // The screenshot pass stays in the plan once added; between requests it costs a barrier and no allocation.
        host.Client.RunFrame();
        Allocations.AssertNone(host.Client.RunFrame, runs: 20);
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{renderer.Gpu.Info.Name}, {renderer.MainSwapchain.Format.Format}: the run took {host.Client.FramesRun - 21} Frames; " +
            $"screenshot pixel {png.Sample(0, 0, 0)} {png.Sample(0, 0, 1)} {png.Sample(0, 0, 2)}\n{report.RootElement}");
    }

    // The 8-bit sRGB samples the PNG must hold: the clear colour rounded to FP16, encoded as the final pass does.
    private static int[] Expected(float4 clear, OutputSettings output)
    {
        var scene = new float3((float)(Half)clear.X, (float)(Half)clear.Y, (float)(Half)clear.Z);
        var encoded = OutputColor.Encode(scene, default, output);
        float[] channels = [encoded.X, encoded.Y, encoded.Z];
        if (output.Encoding == OutputEncoding.SrgbByFormat)
        {
            // The format applies the curve to what the shader wrote.
            channels = [.. channels.Select(OutputColor.SrgbEncode)];
        }

        return [.. channels.Select(c => (int)MathF.Round(c * 255f))];
    }
}
