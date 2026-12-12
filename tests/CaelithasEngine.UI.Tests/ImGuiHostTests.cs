using System.Text;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;

namespace CaelithasEngine.UI.Tests;

// Serial: Dear ImGui keeps one current context per process, and a built app routes BRUTAL's process-wide LogSystem.
[Collection(SerialTests.Name)]
public sealed class ImGuiHostTests : IDisposable
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(16);

    private readonly FakePlatform _platform = new();
    private readonly TestHost _host;
    private readonly IWindow _window;
    private readonly ImGuiHost _imgui;
    private readonly FakeUiRecorder _recorder = new();
    private readonly UiPassStandIn _uiPass;

    public ImGuiHostTests()
    {
        _host = TestHost.Start(builder => builder.UseClient().UsePlatform(_platform));
        _window = _host.Game.Platform.CreateWindow(new WindowOptions { Title = "test", Size = new int2(1280, 720) });

        // Added first, as the renderer's Frame System is: the UI is built before ImGuiHost's own Frame System runs.
        _uiPass = new UiPassStandIn(_recorder);
        _host.Client.Add(_uiPass);
        _imgui = new ImGuiHost(_host.Game.Platform, _window, _host.Client, _host.Time);
        _uiPass.ImGui = _imgui;
    }

    [Fact]
    public void Build_DemoWindow_HandsOverWellFormedFramesOnLiveTextures()
    {
        _imgui.Add(new DemoWindow());

        RunFrames(3);

        Assert.Empty(_recorder.Problems);
        var atlas = Assert.Single(_recorder.Created);
        Assert.Equal(0, atlas.Frame);
        Assert.Contains((0, atlas.Texture), _recorder.Uploads);
        Assert.True(_recorder.DrawsThisFrame > 0);
        Assert.Equal([atlas.Texture], _recorder.TexturesDrawnThisFrame);
    }

    [Fact]
    public void Build_FontSizeUsedForTheFirstTime_UploadsItsGlyphsInTheSameFrame()
    {
        var text = new SizedText();
        _imgui.Add(text);
        RunFrames(2);
        var uploadsBefore = _recorder.Uploads.Count;

        text.Sizes = [61f];
        RunFrames(1);

        Assert.Empty(_recorder.Problems);
        Assert.Contains(_recorder.Uploads.Skip(uploadsBefore), upload => upload.Frame == 2);
    }

    [Fact]
    public void Build_AtlasOutgrown_MovesToANewTextureAndDestroysTheOldOnceNoFrameInFlightUsesIt()
    {
        var text = new SizedText();
        _imgui.Add(text);
        RunFrames(1);

        text.Sizes = [24f, 40f, 56f, 72f, 96f, 128f];
        RunFrames(8);

        Assert.Empty(_recorder.Problems);
        Assert.True(_recorder.Created.Count >= 2, $"Created {_recorder.Created.Count} textures; the atlas never grew.");
        Assert.Contains(_recorder.Destroyed, destroyed => destroyed.Texture == _recorder.Created[0].Texture);
        Assert.Equal([_recorder.Created[^1].Texture], _recorder.TexturesDrawnThisFrame);
    }

    [Theory]
    [InlineData(Input.MouseClick)]
    [InlineData(Input.LetterOnTheLayout)]
    [InlineData(Input.PadSouth)]
    [InlineData(Input.Wheel)]
    [InlineData(Input.Typing)]
    public void Build_PlatformInput_ReachesImGui(Input input)
    {
        var probe = new Probe(input);
        _imgui.Add(probe);
        _platform.MoveMouse(_window, new float2(-100, -100));
        RunFrames(2);

        switch (input)
        {
            case Input.MouseClick:
                _platform.MoveMouse(_window, probe.ButtonCentre);
                _platform.MouseButton(MouseButton.Left, down: true);
                RunFrames(2);
                _platform.MouseButton(MouseButton.Left, down: false);
                break;
            case Input.LetterOnTheLayout:
                // AZERTY: the key in QWERTY's A position prints Q, and ImGui shortcuts follow the label.
                _platform.ChangeLayout((Key.A, "Q"));
                _platform.KeyDown(Key.A);
                break;
            case Input.PadSouth:
                _platform.ConnectPad(PadType.PS5);
                _platform.PadButton(0, PadButton.South, down: true);
                break;
            case Input.Wheel:
                _platform.MoveMouse(_window, probe.ButtonCentre);
                _platform.Wheel(new float2(0, 1));
                break;
            case Input.Typing:
                _platform.Type(_window, "zé");
                break;
        }

        RunFrames(3);

        Assert.True(probe.Seen, $"{input} never reached ImGui.");
    }

    // Regression: a Frame that skips rendering (minimised, swapchain out of date) never runs the UI pass, and its
    // input used to be lost, leaving keys held and focus kept. Also: a layout change while a letter is held.
    [Fact]
    public void Build_AfterFramesThatSkipTheUiPass_SeesTheirKeyReleasesAndFocusLoss()
    {
        var keys = new KeyWatch();
        _imgui.Add(keys);
        _platform.ChangeLayout((Key.A, "Q"));
        _platform.KeyDown(Key.A);
        _platform.KeyDown(Key.AltLeft);
        RunFrames(2);
        var held = (keys.Q, keys.Alt);

        _platform.ChangeLayout((Key.A, "A"));
        _platform.KeyUp(Key.A);
        _platform.KeyUp(Key.AltLeft);
        RunFrameWithoutUi();
        RunFrames(1);
        var released = (keys.Q, keys.A, keys.Alt);
        _platform.Focus(_window, focused: false);
        RunFrameWithoutUi();
        RunFrames(1);

        Assert.Equal((true, true), held);
        Assert.Equal((false, false, false), released);
        Assert.True(keys.FocusLost);
    }

    // Regression: text passed as char spans goes through BRUTAL's ImString arena (about 8 MB), which only a reset
    // empties. The host never reset it, so a menu ran out after some minutes of Frames.
    [Fact]
    public void Build_TextFromCharSpansOverManyFrames_KeepsWorking()
    {
        _imgui.Add(new LongText());

        RunFrames(200);

        Assert.Equal(200, _imgui.FramesBuilt);
    }

    [Fact]
    public void Build_DemoWindowFrame_AllocatesNothing()
    {
        _imgui.Add(new DemoWindow());

        Allocations.AssertNone(() => _host.RunFrame(Step));

        Assert.Empty(_recorder.Problems);
    }

    public void Dispose()
    {
        _imgui.Dispose();
        _host.Dispose();
        _platform.Dispose();
    }

    private void RunFrames(int count)
    {
        for (var i = 0; i < count; i++)
        {
            _host.RunFrame(Step);
        }
    }

    private void RunFrameWithoutUi()
    {
        _uiPass.Runs = false;
        _host.RunFrame(Step);
        _uiPass.Runs = true;
    }

    public enum Input
    {
        MouseClick,
        LetterOnTheLayout,
        PadSouth,
        Wheel,
        Typing,
    }

    // Builds the UI inside the Frame, as the renderer's UI pass does, unless the Frame skips rendering.
    private sealed class UiPassStandIn(FakeUiRecorder recorder) : IFrameSystem
    {
        public ImGuiHost? ImGui { get; set; }

        public bool Runs { get; set; } = true;

        public void Frame(in FrameContext frame)
        {
            if (Runs && ImGui is not null)
            {
                ImGui.Build(recorder);
                recorder.EndFrame();
            }
        }
    }

    // What ImGui saw of the keyboard and focus in the last Frame it built.
    private sealed class KeyWatch : IImGuiDrawer
    {
        public bool Q { get; private set; }

        public bool A { get; private set; }

        public bool Alt { get; private set; }

        public bool FocusLost { get; private set; }

        public void Draw()
        {
            Q = ImGui.IsKeyDown(ImGuiKey.Q);
            A = ImGui.IsKeyDown(ImGuiKey.A);
            Alt = ImGui.IsKeyDown(ImGuiKey.LeftAlt);
            FocusLost = ImGui.GetIO().AppFocusLost;
        }
    }

    // 64 K characters of text a Frame, as a char span: 200 Frames pass more through the arena than it holds.
    private sealed class LongText : IImGuiDrawer
    {
        private static readonly string Text = new('x', 64 * 1024);

        public void Draw()
        {
            ImGui.Begin("long"u8);
            ImGui.Text(Text.AsSpan());
            ImGui.End();
        }
    }

    private sealed class DemoWindow : IImGuiDrawer
    {
        public void Draw() => ImGui.ShowDemoWindow();
    }

    // Draws a line of text at each of Sizes, which makes ImGui bake those font sizes into its atlas.
    private sealed class SizedText : IImGuiDrawer
    {
        public float[] Sizes { get; set; } = [];

        public void Draw()
        {
            ImGui.Begin("text"u8);
            ImGui.Text("Always"u8);
            foreach (var size in Sizes)
            {
                ImGui.PushFont(default, size);
                ImGui.Text("The quick brown fox jumps over the lazy dog 0123456789"u8);
                ImGui.PopFont();
            }

            ImGui.End();
        }
    }

    // A window at the top left with one widget that shows whether an input arrived.
    private sealed class Probe(Input input) : IImGuiDrawer
    {
        private readonly byte[] _text = new byte[32];
        private bool _focused;

        public bool Seen { get; private set; }

        public float2 ButtonCentre { get; private set; }

        public void Draw()
        {
            ImGui.SetNextWindowPos(new float2(0, 0));
            ImGui.SetNextWindowSize(new float2(300, 200));
            ImGui.Begin("probe"u8, ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove);
            if (input == Input.Typing)
            {
                if (!_focused)
                {
                    ImGui.SetKeyboardFocusHere();
                    _focused = true;
                }

                ImGui.InputText("##text"u8, _text);
                Seen |= Encoding.UTF8.GetString(_text.AsSpan(0, _text.AsSpan().IndexOf((byte)0))) == "zé";
            }
            else
            {
                var clicked = ImGui.Button("ok"u8, new float2(100, 40));
                var min = ImGui.GetItemRectMin();
                var max = ImGui.GetItemRectMax();
                ButtonCentre = new float2((min.X + max.X) / 2, (min.Y + max.Y) / 2);
                var io = ImGui.GetIO();
                Seen |= input switch
                {
                    Input.MouseClick => clicked,
                    Input.LetterOnTheLayout => ImGui.IsKeyDown(ImGuiKey.Q) && !ImGui.IsKeyDown(ImGuiKey.A),
                    Input.PadSouth => ImGui.IsKeyDown(ImGuiKey.GamepadFaceDown),
                    Input.Wheel => io.MouseWheel > 0,
                    _ => false,
                };
            }

            ImGui.End();
        }
    }
}
