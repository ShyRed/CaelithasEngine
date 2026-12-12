using Brutal.ImGuiApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Ui;
using CaelithasEngine.UI;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One Frame of Dear ImGui's demo window, as it first opens (one window, about 760 vertices), built headless at 1280 x 720: input, <c>NewFrame</c>, the demo window,
/// <c>Render</c> and the hand-over of its draw lists to a UI recorder that keeps nothing. This is the CPU cost of the
/// UI on the main thread; the Gpu test <c>ImGuiFeatureTests</c> reports the UI pass's GPU time.
/// </summary>
internal sealed class ImGuiDemoFrame : Benchmark
{
    private readonly NullRecorder _recorder = new();
    private FakePlatform? _platform;
    private EngineApp? _app;
    private ImGuiHost? _imgui;

    public override string Name => "Ui.ImGuiDemo";

    public override void Setup(BenchContext context)
    {
        _platform = new FakePlatform();
        var builder = EngineApp.CreateBuilder([]).UseAuthority().UseClient().UsePlatform(_platform);
        builder.Workers = new WorkerOptions { ProcessorCount = 2 };
        builder.ConfigureLogging(static logging => logging.ClearProviders());
        _app = builder.Build();
        var window = _platform.CreateWindow(new WindowOptions { Title = Name, Size = new int2(1280, 720) });
        _imgui = new ImGuiHost(_platform, window, _app.Context.Client, _app.Context.Time);
        _imgui.Add(new DemoWindow());

        // The first Frames create the font atlas and lay the demo window out.
        for (var i = 0; i < 3; i++)
        {
            _imgui.Build(_recorder);
        }
    }

    public override void Invoke() => _imgui!.Build(_recorder);

    public override void Dispose()
    {
        _imgui?.Dispose();
        _app?.Dispose();
        _platform?.Dispose();
        base.Dispose();
    }

    private sealed class DemoWindow : IImGuiDrawer
    {
        public void Draw() => ImGui.ShowDemoWindow();
    }

    // Takes the draw data and keeps nothing, so only ImGui and the hand-over are timed.
    private sealed class NullRecorder : IUiRecorder
    {
        private int _next;

        public int CreateTexture(int width, int height) => ++_next;

        public void UpdateTexture(int texture, int x, int y, int width, int height, ReadOnlySpan<byte> pixels, int pitch)
        {
        }

        public void DestroyTexture(int texture)
        {
        }

        public void Begin(float2 displayPosition, float2 displaySize, int vertexCount, int indexCount)
        {
        }

        public void AddList(ReadOnlySpan<UiVertex> vertices, ReadOnlySpan<ushort> indices)
        {
        }

        public void Draw(in UiDrawCommand command)
        {
        }
    }
}
