using Brutal.Numerics;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Core.Settings;
using CaelithasEngine.Platform;

namespace CaelithasEngine.UI.Tests;

// Runs the UI kit headless: FakePlatform input, ImGui on its own context, and the fake recorder standing in for the
// UI pass. Each Frame advances 16 ms of fake time.
internal sealed class UiTestHost : IDisposable
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(16);

    private readonly TestHost _host;
    private readonly UiPassStandIn _uiPass;

    public UiTestHost(int2? size = null, ActionMap[]? maps = null, bool splash = false, ISettingsStore? settings = null, string[]? args = null)
    {
        _host = TestHost.Start(
            builder =>
            {
                builder.SettingsStore = settings;
                builder.UseClient(maps ?? []).UsePlatform(Platform).Use(new UiStepsFeature(this));
            },
            args);
        Window = _host.Game.Platform.CreateWindow(new WindowOptions { Title = "ui", Size = size ?? new int2(1280, 800) });
        _uiPass = new UiPassStandIn(Recorder);
        _host.Client.Add(_uiPass);
        ImGui = new ImGuiHost(_host.Game.Platform, Window, _host.Client, _host.Time);
        _uiPass.ImGui = ImGui;
        Ui = new Ui(ImGui, splash, settings: _host.Game.Settings);
    }

    public FakePlatform Platform { get; } = new();

    public IWindow Window { get; }

    public FakeUiRecorder Recorder { get; } = new();

    public ImGuiHost ImGui { get; }

    public Ui Ui { get; }

    public PlayerInput Input => _host.Client.Input;

    public AppSettings Settings => _host.Game.Settings;

    // Runs at the end of every Frame, after the UI was built: input queued here arrives in the next Frame.
    public Action? AfterEachFrame
    {
        get => _uiPass.After;
        set => _uiPass.After = value;
    }

    // Seconds of fake time each Frame advances.
    public static float FrameSeconds => (float)Step.TotalSeconds;

    public void RunFrame() => _host.RunFrame(Step);

    // Runs the app's Frames until its Scripted Run ends, and returns the exit code.
    public int Run() => _host.App.Run();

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

    // The kit's Scripted Run steps, as UseImGui() adds them; the kit is built after the app, so they find it late.
    private sealed class UiStepsFeature(UiTestHost owner) : Feature
    {
        public override string UseCall => "UseUiStepsForTests()";

        protected override void Start(GameContext game) => UiSteps.Add(game.ScriptedRun, () => owner.Ui);
    }

    // Builds the UI inside the Frame, as the renderer's UI pass does.
    private sealed class UiPassStandIn(FakeUiRecorder recorder) : IFrameSystem
    {
        public ImGuiHost? ImGui { get; set; }

        public Action? After { get; set; }

        public void Frame(in FrameContext frame)
        {
            if (ImGui is not null)
            {
                ImGui.Build(recorder);
                recorder.EndFrame();
            }

            After?.Invoke();
        }
    }
}
