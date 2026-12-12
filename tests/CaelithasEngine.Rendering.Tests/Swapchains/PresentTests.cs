using Brutal.SdlApi;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.Rendering.Tests.Swapchains;

// Gpu: opens a real window on the real Vulkan device (lavapipe under Xvfb in the nightly job) and runs under the
// Khronos validation layer with synchronization validation, so a missing barrier or semaphore fails the test.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class PresentTests
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(16);

    [Fact]
    public void Frames_present_without_validation_errors_or_allocations()
    {
        using var host = Start(nameof(Frames_present_without_validation_errors_or_allocations));
        var renderer = host.Game.Rendering;
        host.RunFrame(Step);

        Allocations.AssertNone(host.Client.RunFrame, runs: 50);

        Assert.True(renderer.Gpu.IsValidating, "The Khronos validation layer is not installed.");
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
        Assert.Equal(61, renderer.FramesPresented);
        Report(renderer);
    }

    [Fact]
    public void The_swapchain_is_recreated_on_resize_and_on_an_HDR_mode_change()
    {
        const string title = nameof(The_swapchain_is_recreated_on_resize_and_on_an_HDR_mode_change);
        using var host = Start(title);
        var renderer = host.Game.Rendering;
        var swapchain = renderer.MainSwapchain;
        host.RunFrame(Step);
        var generation = swapchain.Generation;

        Assert.True(Sdl.Video.SetWindowSize(FindWindow(title), 400, 300));
        Eventually.Until(
            () =>
            {
                host.RunFrame(Step);
                return swapchain.Extent == renderer.MainWindow.PixelSize && swapchain.Generation > generation;
            },
            "the swapchain follows the new window size");

        // Forcing a mode the display lacks falls back to the next one down instead of failing.
        generation = swapchain.Generation;
        renderer.Hdr = HdrMode.Hdr10;
        host.RunFrame(Step);
        Assert.Equal(generation + 1, swapchain.Generation);

        var presented = renderer.FramesPresented;
        host.RunFrame(Step);
        Assert.Equal(presented + 1, renderer.FramesPresented);
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
    }

    private static TestHost Start(string title) => TestHost.Start(builder => builder
        .UseClient()
        .UsePlatform()
        .UseRendering(new RenderingOptions
        {
            MainWindow = new WindowOptions { Title = title, Size = new(640, 360) },
            Validation = true,
        }));

    // The platform keeps SDL handles to itself; the test finds its window by its unique title.
    private static SdlWindow FindWindow(string title)
    {
        for (uint id = 1; id < 1024; id++)
        {
            try
            {
                var window = Sdl.Video.GetWindowFromID(id);
                if (Sdl.Video.GetWindowTitle(window) == title)
                {
                    return window;
                }
            }
            catch (SdlException)
            {
                // No window has this id.
            }
        }

        throw new InvalidOperationException($"No SDL window is titled {title}.");
    }

    private static void Report(Renderer renderer) => TestContext.Current.TestOutputHelper?.WriteLine(
        $"{renderer.Gpu.Info.Name}: first present after {renderer.FirstPresentTime.TotalMilliseconds:F0} ms, " +
        $"{renderer.MainSwapchain.Format.Format} {renderer.MainSwapchain.Format.ColorSpace}, " +
        $"{renderer.MainSwapchain.ImageCount} images, present fences {renderer.MainSwapchain.HasPresentFences}");
}
