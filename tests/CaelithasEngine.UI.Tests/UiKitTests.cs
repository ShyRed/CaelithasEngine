using Brutal.Numerics;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Platform;

namespace CaelithasEngine.UI.Tests;

// The UI kit's usability rules (ui-and-input.md), driven headless through FakePlatform input.
[Collection(SerialTests.Name)]
public sealed class UiKitTests : IDisposable
{
    private readonly UiTestHost _host = new();
    private readonly Menu _menu = new();

    public UiKitTests()
    {
        _host.Platform.ConnectPad(PadType.Xbox360);
        _host.Ui.Show(_menu);
        _host.RunFrames(2);
    }

    public enum Device
    {
        Gamepad,
        Keyboard,
        Mouse,
    }

    public enum SideInput
    {
        SliderRight,
        DropdownLeft,
        TabsBumper,
    }

    // Rule 1: every control is reachable with each device alone. Pad and keys walk the focus graph from the
    // default focus, one direction at a time; the mouse hovers every control.
    [Theory]
    [InlineData(Device.Gamepad)]
    [InlineData(Device.Keyboard)]
    [InlineData(Device.Mouse)]
    public void FocusGraph_FromTheDefaultFocus_ReachesEveryControl(Device device)
    {
        var controls = _host.Ui.Controls.ToArray().Where(control => !control.InPopup).ToArray();
        var start = _host.Ui.FocusedControl;
        var reached = new HashSet<uint> { start };
        if (device == Device.Mouse)
        {
            foreach (var control in controls)
            {
                _host.Platform.MoveMouse(_host.Window, (control.Min + control.Max) / 2f);
                _host.RunFrames(2);
                reached.Add(_host.Ui.HoveredControl);
            }
        }
        else
        {
            var queue = new Queue<uint>(reached);
            while (queue.TryDequeue(out var from))
            {
                foreach (var direction in Directions(device))
                {
                    _host.Ui.FocusForTest(from);
                    _host.RunFrame();
                    Press(direction);
                    if (reached.Add(_host.Ui.FocusedControl))
                    {
                        queue.Enqueue(_host.Ui.FocusedControl);
                    }
                }
            }
        }

        Assert.Equal(controls[0].Id, start);
        Assert.All(controls, control => Assert.Contains(control.Id, reached));
    }

    // Rule 2: Back closes the Screen and focus returns to the control that opened it, visibly, at once.
    [Theory]
    [InlineData(Device.Gamepad)]
    [InlineData(Device.Keyboard)]
    public void Back_FromAScreenAButtonShowed_ReturnsFocusToThatButton(Device device)
    {
        var settings = _host.Control(ControlKind.Button, 1);
        _host.Click((settings.Min + settings.Max) / 2f);
        var shown = _host.Ui.Current;
        var focusOnShown = (_host.Ui.FocusedControl, _host.Control(ControlKind.Button).Id);

        Press(device == Device.Gamepad ? PadButton.East : Key.Escape);
        _host.RunFrame();

        Assert.Same(_menu.Child, shown);
        Assert.Equal(focusOnShown.Item2, focusOnShown.Item1);
        Assert.Same(_menu, _host.Ui.Current);
        Assert.Equal(settings.Id, _host.Ui.FocusedControl);
        Assert.True(_host.Ui.FocusRingDrawn);
    }

    // Rule 4: a destructive dialog opens on Cancel, Back answers Cancel, and focus returns to the opener.
    [Fact]
    public void Dialog_Destructive_OpensOnCancelAnswersBackWithCancelAndRefocusesTheOpener()
    {
        var quit = _host.Control(ControlKind.Button, 2);
        _host.Ui.FocusForTest(quit.Id);
        _host.RunFrame();
        _host.Tap(PadButton.South);
        var focusInDialog = _host.Ui.FocusedControl;
        var cancel = _host.Control(ControlKind.DialogCancel);

        _host.Tap(PadButton.East);

        Assert.Equal(cancel.Id, focusInDialog);
        Assert.Equal([DialogAnswer.Cancelled], _menu.Answers);
        Assert.Same(_menu, _host.Ui.Current);
        Assert.Equal(quit.Id, _host.Ui.FocusedControl);
    }

    // Rule 3: pad input hides the cursor and stops hover; a nudge of the mouse does not take over, real movement does.
    [Fact]
    public void ActiveDevice_PadThenMouse_HidesTheCursorUntilTheMouseReallyMoves()
    {
        var play = _host.Control(ControlKind.Button, 0);
        _host.Platform.MoveMouse(_host.Window, (play.Min + play.Max) / 2f);
        _host.RunFrame();
        _host.Tap(PadButton.DPadDown);
        var afterPad = (_host.Ui.ActiveDevice, _host.Window.IsCursorVisible, _host.Ui.HoveredControl);

        _host.Platform.MoveMouse(_host.Window, ((play.Min + play.Max) / 2f) + new float2(3, 0));
        _host.RunFrame();
        var afterNudge = (_host.Ui.ActiveDevice, _host.Window.IsCursorVisible);
        _host.Platform.MoveMouse(_host.Window, ((play.Min + play.Max) / 2f) + new float2(12, 0));
        _host.RunFrames(2);

        Assert.Equal((ActiveDevice.Gamepad, false, 0u), afterPad);
        Assert.Equal((ActiveDevice.Gamepad, false), afterNudge);
        Assert.Equal((ActiveDevice.Mouse, true), (_host.Ui.ActiveDevice, _host.Window.IsCursorVisible));
        Assert.Equal(play.Id, _host.Ui.HoveredControl);
    }

    // Sliders, dropdowns and tabs take left, right and the bumpers while focused, without moving focus.
    [Theory]
    [InlineData(SideInput.SliderRight)]
    [InlineData(SideInput.DropdownLeft)]
    [InlineData(SideInput.TabsBumper)]
    public void SideInput_OnTheFocusedControl_ChangesItsValueAndKeepsFocus(SideInput input)
    {
        var (kind, button) = input switch
        {
            SideInput.SliderRight => (ControlKind.Slider, PadButton.DPadRight),
            SideInput.DropdownLeft => (ControlKind.Dropdown, PadButton.DPadLeft),
            _ => (ControlKind.Tab, PadButton.RightShoulder),
        };
        var control = _host.Control(kind);
        _host.Ui.FocusForTest(control.Id);
        _host.RunFrame();

        _host.Tap(button);

        Assert.Equal(control.Id, _host.Ui.FocusedControl);
        Assert.Equal(
            input switch
            {
                SideInput.SliderRight => (0.55f, 1, 0),
                SideInput.DropdownLeft => (0.5f, 0, 0),
                _ => (0.5f, 1, 1),
            },
            (MathF.Round(_menu.Volume, 3), _menu.Quality, _menu.Tab));
    }

    // Rule 10: a menu Frame with every control, a tooltip and an open dropdown allocates nothing.
    [Fact]
    public void MenuFrame_AllocatesNothing()
    {
        var dropdown = _host.Control(ControlKind.Dropdown);
        _host.Ui.FocusForTest(dropdown.Id);
        _host.RunFrame();
        _host.Tap(PadButton.South);

        Allocations.AssertNone(_host.RunFrame);

        Assert.Contains(_host.Ui.Controls.ToArray(), control => control.InPopup);
        Assert.Empty(_host.Recorder.Problems);
    }

    // Fonts: setting a Skin bakes its sizes in the next Frame; after it, the menu rasterises nothing.
    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Skin_Set_BakesItsTextInTheNextFrameOnly(string skin)
    {
        _host.Ui.Skin = skin == "Light" ? Skin.Light : Skin.Dark;
        _host.Ui.Scale = 1.25f;
        var before = _host.Recorder.Uploads.Count;
        _host.RunFrame();
        var firstFrameUploads = _host.Recorder.Uploads.Count - before;

        before = _host.Recorder.Uploads.Count;
        _host.RunFrames(3);

        Assert.True(firstFrameUploads > 0, "The Frame after the Skin changed uploaded no glyphs.");
        Assert.Equal(0, _host.Recorder.Uploads.Count - before);
        Assert.Empty(_host.Recorder.Problems);
    }

    public void Dispose() => _host.Dispose();

    private static object[] Directions(Device device) => device == Device.Gamepad
        ? [PadButton.DPadUp, PadButton.DPadDown, PadButton.DPadLeft, PadButton.DPadRight]
        : [Key.Up, Key.Down, Key.Left, Key.Right];

    private void Press(object input)
    {
        if (input is PadButton button)
        {
            _host.Tap(button);
        }
        else
        {
            _host.Tap((Key)input);
        }
    }

    // A main menu with one of every control. Strings are constants, so drawing it allocates nothing.
    private sealed class Menu : IScreen
    {
        private static readonly string[] Tabs = ["Game", "Audio"];
        private static readonly string[] Qualities = ["Low", "Medium", "High"];
        private static readonly string[] Saves = ["Autosave", "Before the gate", "Harbour"];
        private static readonly Dialog Quit = new("Quit the game?", "Progress since the last save is lost.")
        {
            Confirm = "Quit",
            IsDestructive = true,
        };

        private int _tab;
        private bool _subtitles = true;
        private float _volume = 0.5f;
        private int _quality = 1;
        private int _save;

        public Child Child { get; } = new();

        public List<DialogAnswer> Answers { get; } = [];

        public int Tab => _tab;

        public float Volume => _volume;

        public int Quality => _quality;

        public void Draw(Ui ui)
        {
            ui.Tabs(ref _tab, Tabs);
            ui.Title("Main menu");
            ui.Button("Play");
            if (ui.Button("Settings"))
            {
                ui.Show(Child);
            }

            ui.Toggle("Subtitles", ref _subtitles);
            ui.Tooltip("Shows what characters say.");
            ui.Slider("Volume", ref _volume, 0f, 1f, 0.05f);
            ui.Dropdown("Quality", ref _quality, Qualities);
            ui.List("Saves", ref _save, Saves, rows: 3);
            if (ui.Button("Quit"))
            {
                ui.Open(Quit);
            }

            var answer = ui.Dialog(Quit);
            if (answer != DialogAnswer.None)
            {
                Answers.Add(answer);
            }
        }
    }

    private sealed class Child : IScreen
    {
        public void Draw(Ui ui)
        {
            ui.Title("Settings");
            ui.Text("Nothing here yet.");
            ui.Button("Done");
        }
    }
}
