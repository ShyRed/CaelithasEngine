using Brutal.ImGuiApi;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering;

namespace CaelithasEngine.UI.Tests;

// Gpu: draws Dear ImGui's demo window through the renderer's UI pass on the real device (lavapipe under Xvfb in the
// nightly job), under the Khronos validation layer with synchronization validation.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class ImGuiFeatureTests
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(16);

    [Fact]
    public void UseImGui_DemoWindow_RendersInTheUiPassWithoutValidationErrorsOrAllocations()
    {
        using var cache = new TemporaryFolder();
        using var host = TestHost.Start(builder => builder
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions { AssetsDirectory = cache.Combine("assets"), CacheDirectory = cache.Combine("cache") })
            .UseRendering(new RenderingOptions
            {
                MainWindow = new WindowOptions { Title = nameof(ImGuiFeatureTests), Size = new(1280, 720) },
                Validation = true,
            })
            .UseImGui());
        var renderer = host.Game.Rendering;
        var imgui = host.Game.ImGui;
        imgui.Add(new DemoWindow());
        host.RunFrame(Step);

        Allocations.AssertNone(host.Client.RunFrame, runs: 50);

        Assert.True(renderer.Gpu.IsValidating, "The Khronos validation layer is not installed.");
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
        Assert.Equal((61, 61L), (renderer.FramesPresented, imgui.FramesBuilt));
        Assert.Contains("ui", renderer.Timings.Report().Passes.Select(pass => pass.Pass));
        Report(renderer);
    }

    // The GPU time of every pass; tools/CaelithasEngine.Bench measures the CPU side (Ui.ImGuiDemo).
    private static void Report(Renderer renderer) => TestContext.Current.TestOutputHelper?.WriteLine(
        $"{renderer.Gpu.Info.Name}, {renderer.MainSwapchain.Format.Format}:\n" + renderer.Timings.Report().ToJson());

    private sealed class DemoWindow : IImGuiDrawer
    {
        public void Draw() => ImGui.ShowDemoWindow();
    }
}
