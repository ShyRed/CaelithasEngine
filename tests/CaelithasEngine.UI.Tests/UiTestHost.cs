using Brutal.Numerics;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;

namespace CaelithasEngine.UI.Tests;

// Runs the UI kit headless: FakePlatform input, ImGui on its own context, and the fake recorder standing in for the
// UI pass. Each Frame advances 16 ms of fake time.
internal sealed class UiTestHost : IDisposable
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(16);

    private readonly TestHost _host;
    private readonly UiPassStandIn _uiPass;

    public UiTestHost(int2? size = null, ActionMap[]? maps = null, bool splash = false)
    {
        _host = TestHost.Start(builder => builder.UseClient(maps ?? []).UsePlatform(Platform));
        Window = _host.Game.Platform.CreateWindow(new WindowOptions { Title = "ui", Size = size ?? new int2(1280, 800) });
        _uiPass = new UiPassStandIn(Recorder);
        _host.Client.Add(_uiPass);
        ImGui = new ImGuiHost(_host.Game.Platform, Window, _host.Client, _host.Time);
        _uiPass.ImGui = ImGui;
        Ui = new Ui(ImGui, splash);
    }

    public FakePlatform Platform { get; } = new();

    public IWindow Window { get; }

    public FakeUiRecorder Recorder { get; } = new();

    public ImGuiHost ImGui { get; }

    public Ui Ui { get; }

    public PlayerInput Input => _host.Client.Input;

    // Seconds of fake time each Frame advances.
    public static float FrameSeconds => (float)Step.TotalSeconds;

    public void RunFrame() => _host.RunFrame(Step);

    public void RunFrames(int count)
    {
        for (var i = 0; i < count; i++)
        {
            RunFrame();
        }
    }

    // A press and release, then the Frames ImGui's nav needs to apply a move (it lands one Frame after the press).
    public void Tap(PadButton button)
    {
        Platform.PadButton(0, button, down: true);
        RunFrame();
        Platform.PadButton(0, button, down: false);
        RunFrames(2);
    }

    public void Tap(Key key)
    {
        Platform.KeyDown(key);
        RunFrame();
        Platform.KeyUp(key);
        RunFrames(2);
    }

    public void Click(float2 position)
    {
        Platform.MoveMouse(Window, position);
        RunFrame();
        Platform.MouseButton(MouseButton.Left, down: true);
        RunFrame();
        Platform.MouseButton(MouseButton.Left, down: false);
        RunFrames(2);
    }

    public UiControl Control(ControlKind kind, int nth = 0)
    {
        var seen = 0;
        foreach (var control in Ui.Controls)
        {
            if (control.Kind == kind && seen++ == nth)
            {
                return control;
            }
        }

        throw new InvalidOperationException($"The last Frame drew no {kind} number {nth}.");
    }

    public void Dispose()
    {
        ImGui.Dispose();
        _host.Dispose();
        Platform.Dispose();
    }

    // Builds the UI inside the Frame, as the renderer's UI pass does.
    private sealed class UiPassStandIn(FakeUiRecorder recorder) : IFrameSystem
    {
        public ImGuiHost? ImGui { get; set; }

        public void Frame(in FrameContext frame)
        {
            if (ImGui is not null)
            {
                ImGui.Build(recorder);
                recorder.EndFrame();
            }
        }
    }
}
