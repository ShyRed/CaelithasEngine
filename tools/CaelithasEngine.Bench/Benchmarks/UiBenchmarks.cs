using Brutal.ImGuiApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Actions;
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
    private readonly UiBench.NullRecorder _recorder = new();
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

}

/// <summary>
/// One Frame of a main menu drawn with the UI kit, headless at 1280 x 800 with the Dark Skin: a title, tabs, two
/// buttons, a toggle with a tooltip, a slider, a dropdown and a three-row list, plus the hand-over of the draw lists.
/// The kit's CPU cost per menu Frame on the main thread; it must allocate nothing.
/// </summary>
internal sealed class UiMenuFrame : Benchmark
{
    private readonly UiBench.NullRecorder _recorder = new();
    private FakePlatform? _platform;
    private EngineApp? _app;
    private ImGuiHost? _imgui;

    public override string Name => "Ui.Menu";

    public override void Setup(BenchContext context)
    {
        (_platform, _app) = UiBench.App();
        var window = _platform.CreateWindow(new WindowOptions { Title = Name, Size = new int2(1280, 800) });
        _imgui = new ImGuiHost(_platform, window, _app.Context.Client, _app.Context.Time);
        new Ui(_imgui).Show(new UiBench.Menu());

        // The first Frames load the font, bake the Skin's sizes and lay the menu out.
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
}

/// <summary>
/// One Frame of a Screen with a title and four cached prompts of eleven Glyphs, keycaps and the mouse among them,
/// headless at 1280 x 800 with the Dark Skin. Compare with <c>Ui.Menu</c>; a cached prompt must allocate nothing.
/// </summary>
internal sealed class UiPromptsFrame : Benchmark
{
    private readonly UiBench.NullRecorder _recorder = new();
    private FakePlatform? _platform;
    private EngineApp? _app;
    private ImGuiHost? _imgui;

    public override string Name => "Ui.Prompts";

    public override void Setup(BenchContext context)
    {
        (_platform, _app) = UiBench.App(UiBench.Prompts.Map);
        var window = _platform.CreateWindow(new WindowOptions { Title = Name, Size = new int2(1280, 800) });
        _imgui = new ImGuiHost(_platform, window, _app.Context.Client, _app.Context.Time);
        new Ui(_imgui).Show(new UiBench.Prompts());

        // The first Frames load the font, bake the Skin's sizes and format the prompts.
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
}

/// <summary>
/// Loading the Dark Skin into a new ImGui context: adding the default font (Noto Sans, 431 KB), measuring its glyphs
/// and the first menu Frame, which bakes the body and title sizes for printable ASCII and Latin-1 (191 characters
/// each) with stb_truetype. Compare with <c>Ui.NewContext</c>, the same Frame without the kit, for the pre-warm cost.
/// </summary>
internal sealed class UiSkinLoad : Benchmark
{
    private readonly UiBench.NullRecorder _recorder = new();
    private FakePlatform? _platform;
    private EngineApp? _app;
    private IWindow? _window;

    public override string Name => "Ui.SkinLoad";

    public override void Setup(BenchContext context)
    {
        (_platform, _app) = UiBench.App();
        _window = _platform.CreateWindow(new WindowOptions { Title = Name, Size = new int2(1280, 800) });
    }

    // Each run adds one idle Frame System to the app's client, which never runs a Frame here.
    public override void Invoke()
    {
        using var imgui = new ImGuiHost(_platform!, _window!, _app!.Context.Client, _app.Context.Time);
        new Ui(imgui).Show(new UiBench.Menu());
        imgui.Build(_recorder);
    }

    public override void Dispose()
    {
        _app?.Dispose();
        _platform?.Dispose();
        base.Dispose();
    }
}

/// <summary>A new ImGui context and its first, empty Frame with ImGui's own default font: the baseline for <c>Ui.SkinLoad</c>.</summary>
internal sealed class UiNewContext : Benchmark
{
    private readonly UiBench.NullRecorder _recorder = new();
    private FakePlatform? _platform;
    private EngineApp? _app;
    private IWindow? _window;

    public override string Name => "Ui.NewContext";

    public override void Setup(BenchContext context)
    {
        (_platform, _app) = UiBench.App();
        _window = _platform.CreateWindow(new WindowOptions { Title = Name, Size = new int2(1280, 800) });
    }

    public override void Invoke()
    {
        using var imgui = new ImGuiHost(_platform!, _window!, _app!.Context.Client, _app.Context.Time);
        imgui.Add(new UiBench.OneLine());
        imgui.Build(_recorder);
    }

    public override void Dispose()
    {
        _app?.Dispose();
        _platform?.Dispose();
        base.Dispose();
    }
}

internal static class UiBench
{
    public static (FakePlatform Platform, EngineApp App) App(params ReadOnlySpan<ActionMap> maps)
    {
        var platform = new FakePlatform();
        var builder = EngineApp.CreateBuilder([]).UseAuthority().UseClient(maps).UsePlatform(platform);
        builder.Workers = new WorkerOptions { ProcessorCount = 2 };
        builder.ConfigureLogging(static logging => logging.ClearProviders());
        return (platform, builder.Build());
    }

    // One line of text, so ImGui bakes its default font's size.
    public sealed class OneLine : IImGuiDrawer
    {
        public void Draw()
        {
            ImGui.Begin("bench"u8);
            ImGui.Text("Main menu"u8);
            ImGui.End();
        }
    }

    public sealed class Menu : IScreen
    {
        private static readonly string[] Tabs = ["Game", "Audio"];
        private static readonly string[] Qualities = ["Low", "Medium", "High"];
        private static readonly string[] Saves = ["Autosave", "Before the gate", "Harbour"];
        private int _tab;
        private bool _subtitles = true;
        private float _volume = 0.5f;
        private int _quality = 1;
        private int _save;

        public void Draw(Ui ui)
        {
            ui.Tabs(ref _tab, Tabs);
            ui.Title("Main menu");
            ui.Button("Play");
            ui.Button("Settings");
            ui.Toggle("Subtitles", ref _subtitles);
            ui.Tooltip("Shows what characters say.");
            ui.Slider("Volume", ref _volume, 0f, 1f, 0.05f);
            ui.Dropdown("Quality", ref _quality, Qualities);
            ui.List("Saves", ref _save, Saves, rows: 3);
        }
    }

    public sealed class Prompts : IScreen
    {
        public static readonly ActionMap Map = new("Bench");
        private static readonly ButtonAction Interact = new(Map, "Interact", Key.E, PadButton.South);
        private static readonly ButtonAction Throw = new(Map, "Throw", MouseButton.Left, PadAxis.RightTrigger);
        private static readonly Axis2DAction Move = new(Map, "Move", Binding.Wasd, DeviceInput.LeftStick);

        public void Draw(Ui ui)
        {
            ui.Title("Prompts");
            ui.Prompt("{Interact} Open");
            ui.Prompt("{Throw} Throw   {Move} Move");
            ui.Prompt("{Confirm} Select   {Back} Back");
            ui.Prompt("{Interact} Talk   {Bench/Throw} Push   {Confirm} Skip");
        }
    }

    // Takes the draw data and keeps nothing, so only ImGui and the hand-over are timed.
    internal sealed class NullRecorder : IUiRecorder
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
