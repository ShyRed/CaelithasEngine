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

    // A Scripted Run captures SDR whatever the player's settings say (#251): an 8-bit sRGB PNG, cICP 1/13/0/1, and the
    // settings keep their own mode for the file. --hdr hdr asks for PQ, whose files must say so: a name without -hdr
    // fails the run's Build.
    [Fact]
    public void A_Scripted_Run_screenshots_a_clear_colour_in_SDR_whatever_the_settings_say_as_the_CPU_reference_encodes_it_and_writes_the_timings()
    {
        using var folder = new TemporaryFolder();
        var screenshot = folder.Combine("out", "clear-colour.png");
        var timings = folder.Combine("out", "timings.json");
        var store = new InMemorySettingsStore { Text = """{ "RenderingSettings": { "Hdr": "Hdr10" } }""" };
        void Configure(EngineAppBuilder builder)
        {
            builder.SettingsStore = store;
            builder
                .UseClient()
                .UsePlatform()
                .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() })
                .UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = Title, Size = new(64, 48) }, Validation = true, NoBrutalSplash = "Engine test, not distributed" });
        }

        using var host = TestHost.Start(Configure, ["--wait", "2", "--screenshot", screenshot, "--gpu-timing", timings, "--quit", "--timeout", "60"]);
        var renderer = host.Game.Rendering;
        renderer.ClearColor = new float4(0.18f, 0.5f, 1.5f, 1f);

        var exitCode = host.App.Run();

        Assert.Equal(ExitCode.Passed, (ExitCode)exitCode);
        var png = PngImage.Read(screenshot);
        var expected = Expected(renderer.ClearColor, renderer.Output);
        Assert.Equal(HdrMode.Sdr, renderer.Hdr);
        Assert.Equal((renderer.MainSwapchain.Extent.X, renderer.MainSwapchain.Extent.Y, 8), (png.Width, png.Height, png.BitDepth));
        Assert.Equal([1, 13, 0, 1], png.Chunk("cICP"));
        host.Game.Settings.Save();
        Assert.Contains("\"Hdr\": \"Hdr10\"", store.Text, StringComparison.Ordinal);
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

        // A second host that fails leaves the first one's window and surface alone.
        var refused = Assert.Throws<ArgumentException>(() => TestHost.Start(Configure, ["--hdr", "hdr", "--screenshot", folder.Combine("out", "pq.png"), "--quit"]));
        Assert.Contains("-hdr", refused.Message, StringComparison.Ordinal);
        host.Client.RunFrame();
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);

        // Linux has no path that is rooted but not fully qualified (ScriptedRunTests).
        if (OperatingSystem.IsWindows())
        {
            const string NoDrive = "/caelithas-engine-refused";
            (string Flag, string Value)[] steps = [("--screenshot", $"{NoDrive}/a.png"), ("--record", $"3f:{NoDrive}/clip"), ("--gpu-timing", $"{NoDrive}/t.json")];
            foreach (var (flag, value) in steps)
            {
                refused = Assert.Throws<ArgumentException>(() => TestHost.Start(Configure, [flag, value, "--quit"]));
                Assert.StartsWith($"{flag} can't write to '{NoDrive}/", refused.Message, StringComparison.Ordinal);
            }

            Assert.False(Directory.Exists(NoDrive));
        }
    }

    // --output-size renders into a target of its own size whatever the window's, and the present pass scales it into the
    // window; --record writes consecutive Frames of that target as numbered PNGs with the clock stepped, then gives the
    // clock back. The clear colour's red follows the game's clock, which the fake time never moves: only the steps do, so
    // the recorded Frame k shows k steps of 1/30 s, which pins the order and the step at once. A recording's Frames
    // allocate nothing. With an ffmpeg on the PATH an .mp4 comes too, and of its folder only what was there before is left.
    [Fact]
    public void A_Scripted_Run_records_numbered_Frames_and_a_still_at_the_output_size_and_recording_allocates_nothing()
    {
        using var folder = new TemporaryFolder();
        var clip = folder.Combine("out", "clip");
        var still = folder.Combine("out", "still.png");
        var timings = folder.Combine("out", "timings.json");
        var encoded = folder.Combine("out", "encoded.mp4");
        var hasEncoder = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Any(static path => File.Exists(Path.Combine(path, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg")));
        var beside = folder.Combine("out", "encoded", "notes.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(beside)!);
        File.WriteAllText(beside, "not the recording's");
        using var host = TestHost.Start(
            builder => builder
                .UseClient()
                .UsePlatform()
                .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() })
                .UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = Title, Size = new(64, 48) }, Validation = true, NoBrutalSplash = "Engine test, not distributed" }),
            ["--output-size", "96x40", "--wait", "2", "--record", $"3f:{clip}", .. hasEncoder ? (string[])["--record", $"3f:{encoded}"] : [], "--screenshot", still, "--gpu-timing", timings, "--quit", "--timeout", "60"]);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        host.Client.Add(new ClearFromClock(renderer));

        var exitCode = host.App.Run();

        Assert.Equal(ExitCode.Passed, (ExitCode)exitCode);
        Assert.Equal(TimeSpan.Zero, host.Client.FixedFrameStep);
        var frames = Directory.GetFiles(clip).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["frame_00000.png", "frame_00001.png", "frame_00002.png"], frames.Select(Path.GetFileName));
        for (var k = 0; k < frames.Length; k++)
        {
            var png = PngImage.Read(frames[k]);
            var expected = Expected(ClearFromClock.At(k / 30.0), renderer.Output);
            Assert.Equal((96, 40, 8), (png.Width, png.Height, png.BitDepth));
            Assert.True(png.Samples.Select((s, i) => Math.Abs(s - expected[i % 3])).Max() <= 1, $"{frames[k]} is not the clear colour of {k} steps.");
        }

        Assert.Equal(hasEncoder, new FileInfo(encoded) is { Exists: true, Length: > 0 });
        Assert.Equal([beside], Directory.GetFileSystemEntries(Path.GetDirectoryName(beside)!));
        TestContext.Current.TestOutputHelper?.WriteLine(hasEncoder ? "The clip was encoded and its PNGs are gone." : "No ffmpeg on the PATH: the encoded clip wasn't tried.");

        var shot = PngImage.Read(still);
        Assert.Equal((96, 40), (shot.Width, shot.Height));

        using var report = JsonDocument.Parse(File.ReadAllText(timings));
        var passes = report.RootElement.GetProperty("passes"u8).EnumerateArray().Select(p => p.GetProperty("pass"u8).GetString());
        Assert.Equal(["scene clear", "scene copy", "output", "screenshot", "present"], passes);

        // Through the API: enough Frames for the allocation check's warm-up and runs, all of them recorded.
        var recording = renderer.Record(folder.Combine("out", "api"), 40);
        host.Client.RunFrame();
        Allocations.AssertNone(host.Client.RunFrame, runs: 20);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return recording.IsFinished;
            },
            "the recording is written");
        Assert.Equal((null, 40), (recording.Failure, recording.Written));
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
    }

    // Sets the clear colour from the game's clock each Frame, for the Frame after: its red is the clock's seconds.
    private sealed class ClearFromClock(Renderer renderer) : IFrameSystem
    {
        public static float4 At(double seconds) => new((float)seconds, 0.5f, 1.5f, 1f);

        public void Frame(in FrameContext frame) => renderer.ClearColor = At(frame.Time.TotalSeconds);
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
