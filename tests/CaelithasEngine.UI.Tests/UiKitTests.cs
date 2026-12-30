using Brutal.ImGuiApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Output;
using CaelithasEngine.Rendering.Swapchains;

namespace CaelithasEngine.UI.Tests;

// The UI kit's usability rules (ui-and-input.md), driven headless through FakePlatform input.
[Collection(SerialTests.Name)]
public sealed class UiKitTests : IDisposable
{
    public enum RealPointer
    {
        None,
        CrossesIn,
        Moves,
    }

    private readonly UiTestHost _host = new(maps: [Menu.Map]);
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

    public enum Capture
    {
        PadButton,
        PadButtonOfAnotherAction,
        Key,
        Click,
        EscapeCancels,
        StartCancels,
    }

    public enum SideInput
    {
        SliderRight,
        SliderOffStepPastTheEnd,
        DropdownLeft,
        TabsBumper,
        TabsRight,
    }

    // The curtain of a cut covers the scene, with and without a Screen, which is drawn over it: it adds one quad behind the rest.
    [Fact]
    public void The_curtain_is_drawn_behind_every_Screen_and_not_at_all_while_open()
    {
        var menu = Vertices();
        _host.Ui.Curtain = 0.5f;
        Assert.Equal(menu + 4, Vertices());
        _host.Ui.Close();
        Assert.Equal(4, Vertices());
        _host.Ui.Curtain = 0;
        Assert.Equal(0, Vertices());
        Assert.Throws<ArgumentOutOfRangeException>(() => _host.Ui.Curtain = 1.1f);
        Assert.Empty(_host.Recorder.Problems);

        int Vertices()
        {
            _host.RunFrames(2);
            return _host.Recorder.VerticesThisFrame;
        }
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

    // Regression: the kit owns the cursor only while a Screen is shown. Without one, keys leave the cursor and the mouse
    // to the game and to debug windows, and a cursor the game hid (mouse-look) stays hidden.
    [Fact]
    public void ActiveDevice_WithNoScreenShown_LeavesTheCursorToTheGame()
    {
        _host.Tap(PadButton.DPadDown);
        var hiddenByTheMenu = !_host.Window.IsCursorVisible;
        _host.Ui.Close();
        _host.RunFrame();
        var givenBack = _host.Window.IsCursorVisible;

        _host.Platform.MoveMouse(_host.Window, new float2(400, 300));
        _host.RunFrame();
        _host.Tap(Key.W);
        _host.Platform.MoveMouse(_host.Window, new float2(402, 300));
        _host.RunFrames(2);
        var afterKeys = (_host.Window.IsCursorVisible, ImGui.GetIO().MousePos.X);
        _host.Window.IsCursorVisible = false;
        _host.Tap(Key.W);
        _host.Platform.MoveMouse(_host.Window, new float2(450, 300));
        _host.RunFrames(2);

        Assert.True(hiddenByTheMenu);
        Assert.True(givenBack);
        Assert.Equal((true, 402f), afterKeys);
        Assert.False(_host.Window.IsCursorVisible);
        Assert.Null(_host.Ui.Current);

        // A mouse held for looking around is free in a menu, also if the game asks for it there, and held again after it.
        _host.Window.IsMouseHeld = true;
        _host.Ui.Show(_menu);
        _host.RunFrame();
        var inTheMenu = _host.Window.IsMouseHeld;
        _host.Ui.Close();
        _host.RunFrame();
        Assert.Equal((false, true), (inTheMenu, _host.Window.IsMouseHeld));

        _host.Window.IsMouseHeld = false;
        _host.Ui.Show(_menu);
        _host.RunFrame();
        _host.Window.IsMouseHeld = true;
        _host.RunFrame();
        inTheMenu = _host.Window.IsMouseHeld;
        _host.Ui.Close();
        _host.RunFrame();
        Assert.Equal((false, true), (inTheMenu, _host.Window.IsMouseHeld));
    }

    // Sliders and dropdowns take left and right while focused and keep focus; a slider changes only on input and reaches
    // its max even when the range is not a whole number of steps. Tabs page with the bumpers from anywhere, while left
    // and right move between them like any row of controls.
    [Theory]
    [InlineData(SideInput.SliderRight)]
    [InlineData(SideInput.SliderOffStepPastTheEnd)]
    [InlineData(SideInput.DropdownLeft)]
    [InlineData(SideInput.TabsBumper)]
    [InlineData(SideInput.TabsRight)]
    public void SideInput_OnTheFocusedControl_ChangesWhatItsKindSays(SideInput input)
    {
        var (control, button, focusAfter) = input switch
        {
            SideInput.SliderRight => (_host.Control(ControlKind.Slider), PadButton.DPadRight, _host.Control(ControlKind.Slider)),
            SideInput.SliderOffStepPastTheEnd => (_host.Control(ControlKind.Slider, 1), PadButton.DPadRight, _host.Control(ControlKind.Slider, 1)),
            SideInput.DropdownLeft => (_host.Control(ControlKind.Dropdown), PadButton.DPadLeft, _host.Control(ControlKind.Dropdown)),
            SideInput.TabsBumper => (_host.Control(ControlKind.Tab), PadButton.RightShoulder, _host.Control(ControlKind.Tab)),
            _ => (_host.Control(ControlKind.Tab), PadButton.DPadRight, _host.Control(ControlKind.Tab, 1)),
        };
        _host.Ui.FocusForTest(control.Id);
        _host.RunFrames(2);
        var gammaBefore = _menu.Gamma;

        _host.Tap(button);

        Assert.Equal(0.95f, gammaBefore);
        Assert.Equal(focusAfter.Id, _host.Ui.FocusedControl);
        Assert.Equal(
            input switch
            {
                SideInput.SliderRight => (0.55f, 1, 0, 0.95f),
                SideInput.SliderOffStepPastTheEnd => (0.5f, 1, 0, 1f),
                SideInput.DropdownLeft => (0.5f, 0, 0, 0.95f),
                SideInput.TabsBumper => (0.5f, 1, 1, 0.95f),
                _ => (0.5f, 1, 0, 0.95f),
            },
            (MathF.Round(_menu.Volume, 3), _menu.Quality, _menu.Tab, MathF.Round(_menu.Gamma, 3)));
    }

    // An area at the top of a Screen shows two of its four rows. Up from the first wraps to the Screen's last control, never to
    // a row out of sight, and Down from there comes back; every row is in view once it has focus, by a move or because its
    // Screen comes back, and the wheel brings up the rest for the mouse.
    [Fact]
    public void Rows_that_do_not_fit_scroll_to_the_focus_and_wrap_with_the_Screen()
    {
        // The pad first: its couch text size makes the rows taller.
        _host.Tap(PadButton.DPadDown);
        _host.Ui.Show(new Planet());
        _host.RunFrames(2);
        var rows = Rows();
        var (top, bottom) = (rows[0].Min.Y, rows[1].Max.Y);
        Assert.Equal(rows[0].Id, _host.Ui.FocusedControl);
        Assert.True(rows[3].Min.Y > bottom);

        _host.Tap(PadButton.DPadUp);
        _host.RunFrame();
        Assert.Equal(_host.Control(ControlKind.Button).Id, _host.Ui.FocusedControl);
        _host.Tap(PadButton.DPadDown);
        _host.RunFrame();
        Assert.Equal(rows[0].Id, _host.Ui.FocusedControl);
        foreach (var row in rows)
        {
            Assert.Equal(row.Id, _host.Ui.FocusedControl);
            AssertInView(row.Id);
            _host.Tap(PadButton.DPadDown);
        }

        Assert.Equal(_host.Control(ControlKind.Button).Id, _host.Ui.FocusedControl);
        // The area shows its end now, and its first row takes the focus all the same.
        _host.Tap(PadButton.DPadDown);
        _host.RunFrame();
        Assert.Equal(rows[0].Id, _host.Ui.FocusedControl);
        AssertInView(rows[0].Id);

        _host.Platform.MoveMouse(_host.Window, new float2((rows[0].Min.X + rows[0].Max.X) / 2f, (top + bottom) / 2f));
        _host.Platform.Wheel(new float2(0, -20));
        _host.RunFrames(3);
        AssertInView(rows[3].Id);

        // The focus is still on the first row, out of sight: another Screen comes and goes.
        _host.Ui.Show(new Text());
        _host.Tap(PadButton.DPadUp);
        _host.Ui.Back();
        _host.RunFrames(3);
        Assert.Equal(rows[0].Id, _host.Ui.FocusedControl);
        AssertInView(rows[0].Id);
        Assert.Equal(_host.Control(ControlKind.Button).Min, Assert.Single(_host.Ui.Controls.ToArray(), control => control.Kind == ControlKind.Button).Min);
        Assert.Empty(_host.Recorder.Problems);

        UiControl[] Rows() => _host.Ui.Controls.ToArray().Where(control => control.Kind == ControlKind.Slider).ToArray();

        void AssertInView(uint id)
        {
            var row = Assert.Single(Rows(), control => control.Id == id);
            // Within the area's margin, which holds the focus ring.
            Assert.True(row.Min.Y >= top - 3 && row.Max.Y <= bottom + 3, $"The row spans {row.Min.Y} to {row.Max.Y}, the area {top} to {bottom}.");
        }
    }

    // Two Screens taller than the window: the lower one's end is farther down than the upper one goes. Back from there, the upper Screen
    // is as it was in its first Frame already, so a press in the next one starts from the row that showed the lower.
    [Fact]
    public void A_Screen_taller_than_the_window_comes_back_as_it_was_left()
    {
        _host.Ui.Show(new Tall(17, new Tall(21, null)));
        _host.RunFrames(2);
        for (var i = 0; i < 15; i++)
        {
            _host.Tap(PadButton.DPadDown);
        }

        var opener = _host.Control(ControlKind.Button, 15);
        Assert.Equal(opener.Id, _host.Ui.FocusedControl);
        Assert.InRange(opener.Min.Y, 0, _host.Window.Size.Y);
        _host.Tap(PadButton.South);
        for (var i = 0; i < 20; i++)
        {
            _host.Tap(PadButton.DPadDown);
        }

        Assert.Equal(_host.Control(ControlKind.Button, 20).Id, _host.Ui.FocusedControl);
        _host.Ui.Back();
        _host.RunFrame();
        Assert.Equal((opener.Id, opener.Min.Y), (_host.Ui.FocusedControl, _host.Control(ControlKind.Button, 15).Min.Y));
        _host.Tap(PadButton.DPadDown);
        Assert.Equal(_host.Control(ControlKind.Button, 16).Id, _host.Ui.FocusedControl);
        Assert.Empty(_host.Recorder.Problems);
    }

    // A slider that can be left open: a side input sets it from its own value; Confirm lets go and brings back, by pad, keys and a
    // click on its name; and only the track is dragged.
    [Theory]
    [InlineData(Device.Gamepad)]
    [InlineData(Device.Keyboard)]
    [InlineData(Device.Mouse)]
    public void Slider_that_can_be_open_is_set_let_go_and_brought_back(Device device)
    {
        var planet = new Planet();
        _host.Ui.Show(planet);
        _host.RunFrames(2);
        var row = _host.Control(ControlKind.Slider);
        Assert.Equal(new OpenValue(63), planet.Sea);
        if (device == Device.Mouse)
        {
            _host.Click(new float2(row.Max.X - 20, (row.Min.Y + row.Max.Y) / 2f));
        }
        else
        {
            Press(device == Device.Gamepad ? PadButton.DPadRight : Key.Right);
        }

        var set = device == Device.Mouse ? 100f : 65f;
        Assert.Equal(new OpenValue(63) { Set = set }, planet.Sea);
        Confirm();
        Assert.Equal((63f, false, set), (planet.Sea.Value, planet.Sea.IsSet, planet.Sea.Last));
        Confirm();
        Assert.Equal(set, planet.Sea.Set);

        void Confirm()
        {
            if (device == Device.Mouse)
            {
                _host.Click(new float2(row.Min.X + 30, (row.Min.Y + row.Max.Y) / 2f));
            }
            else
            {
                Press(device == Device.Gamepad ? PadButton.South : Key.Enter);
            }
        }
    }

    // A dropdown low on the screen opens its options over its row, or as low as they fit, so the mouse reaches them all (#400).
    [Theory]
    [InlineData(800)]
    [InlineData(560)]
    [InlineData(300)]
    public void Dropdown_opens_with_every_option_on_the_screen(int height)
    {
        _host.Platform.Resize(_host.Window, new int2(1280, height));
        _host.RunFrames(2);
        _host.Ui.FocusForTest(_host.Control(ControlKind.Dropdown).Id);
        _host.RunFrames(2);
        _host.Tap(PadButton.South);

        var options = _host.Ui.Controls.ToArray().Where(control => control.InPopup).ToArray();

        Assert.NotEmpty(options);
        Assert.All(options, option => Assert.True(option.Min.Y >= 0 && option.Max.Y <= height, $"An option spans {option.Min.Y} to {option.Max.Y} of {height}."));
    }

    // Rule 10: a menu Frame with every control, a tooltip, a cached prompt, a rebinding row and an open dropdown allocates nothing,
    // nor does one with an area that scrolls and sliders left open.
    [Fact]
    public void MenuFrame_AllocatesNothing()
    {
        var dropdown = _host.Control(ControlKind.Dropdown);
        _host.Ui.FocusForTest(dropdown.Id);
        _host.RunFrame();
        _host.Tap(PadButton.South);

        Allocations.AssertNone(_host.RunFrame);

        Assert.Contains(_host.Ui.Controls.ToArray(), control => control.InPopup);
        _host.Ui.Show(new Planet());
        _host.RunFrames(2);
        Allocations.AssertNone(_host.RunFrame);
        Assert.Empty(_host.Recorder.Problems);
    }

    // Fonts: setting a Skin bakes its sizes in the next Frame; after it, the menu rasterises nothing, not even for text
    // it shows later (the dialog). The 4K row has a title over 128 px, where ImGui measuring text loads no glyph images.
    [Theory]
    [InlineData("Light", 1.25f, false)]
    [InlineData("Dark", 2f, true)]
    public void Skin_Set_BakesItsTextInTheNextFrameOnly(string skin, float scale, bool fourK)
    {
        // The pad first: its couch text size is a size change of its own.
        if (fourK)
        {
            _host.Platform.Resize(_host.Window, new int2(3840, 2160));
        }

        _host.Tap(PadButton.DPadDown);

        _host.Ui.Skin = skin == "Light" ? Skin.Light : Skin.Dark;
        _host.Ui.Scale = scale;
        var before = _host.Recorder.Uploads.Count;
        _host.RunFrame();
        var firstFrameUploads = _host.Recorder.Uploads.Count - before;

        before = _host.Recorder.Uploads.Count;
        _host.RunFrames(3);
        var quit = _host.Control(ControlKind.Button, 2);
        _host.Ui.FocusForTest(quit.Id);
        _host.RunFrame();
        _host.Tap(PadButton.South);

        Assert.True(firstFrameUploads > 0, "The Frame after the Skin changed uploaded no glyphs.");
        Assert.Equal(0, _host.Recorder.Uploads.Count - before);
        Assert.Empty(_host.Recorder.Problems);
    }

    // A rebinding row listens for the next input of its slot's family once activated, and binds it. An input another
    // Action of the Map uses swaps the two. Escape and Start cancel without the Screen seeing a Back, and focus returns
    // to the row either way.
    [Theory]
    [InlineData(Capture.PadButton, "Key/F1", "PadButton/LeftShoulder", "PadButton/West")]
    [InlineData(Capture.PadButtonOfAnotherAction, "Key/F1", "PadButton/West", "PadButton/North")]
    [InlineData(Capture.Key, "Key/J", "PadButton/North", "PadButton/West")]
    [InlineData(Capture.Click, "MouseButton/Left", "PadButton/North", "PadButton/West")]
    [InlineData(Capture.EscapeCancels, "Key/F1", "PadButton/North", "PadButton/West")]
    [InlineData(Capture.StartCancels, "Key/F1", "PadButton/North", "PadButton/West")]
    public void Rebinding_ActivatedThenAnInput_BindsItSwapsAConflictOrCancels(Capture capture, string helpKeys, string helpPad, string hintPad)
    {
        var settings = _host.Control(ControlKind.Button, 1);
        _host.Click((settings.Min + settings.Max) / 2f);
        var pad = capture is Capture.PadButton or Capture.PadButtonOfAnotherAction or Capture.StartCancels;
        var row = _host.Control(ControlKind.Rebinding, pad ? 1 : 0);
        var changes = _menu.Child.Changes;

        if (capture == Capture.Click)
        {
            _host.Click((row.Min + row.Max) / 2f);
            _host.Click((row.Min + row.Max) / 2f);
        }
        else
        {
            _host.Ui.FocusForTest(row.Id);
            _host.RunFrame();
            Press(pad ? PadButton.South : Key.Enter);
            var listening = _host.Input.ListenState;
            Press(capture switch
            {
                Capture.PadButton => PadButton.LeftShoulder,
                Capture.PadButtonOfAnotherAction => PadButton.West,
                Capture.Key => Key.J,
                Capture.EscapeCancels => Key.Escape,
                _ => PadButton.Start,
            });
            Assert.Equal(ListenState.Listening, listening);
        }

        _host.RunFrame();

        Assert.Same(_menu.Child, _host.Ui.Current);
        Assert.Equal(ListenState.Idle, _host.Input.ListenState);
        Assert.Equal(row.Id, _host.Ui.FocusedControl);
        Assert.Equal(
            (helpKeys, helpPad, hintPad, capture is Capture.EscapeCancels or Capture.StartCancels ? 0 : 1),
            (Bound(Menu.Help, DeviceFamily.KeyboardMouse), Bound(Menu.Help, DeviceFamily.Gamepad), Bound(Menu.Hint, DeviceFamily.Gamepad), _menu.Child.Changes - changes));
    }

    // Scripted Runs name controls by what they show: --point puts the pointer on one, for runs by mouse alone, and
    // --expect-focus fails the run unless focus is on the named control. No pad is connected: a scripted pad's input
    // counts as a pad, as on a CI machine. A run is deaf: somebody who moves the mouse over its window, types and clicks
    // elsewhere changes nothing. With --input live the machine's mouse counts: the window system's motion events that carry
    // no movement, as when another window over this one closes and the pointer crosses back in, leave the scripted pointer
    // in place; a real move takes the mouse back, so the click misses. In a low window the Screen scrolls to what is pointed at.
    [Theory]
    [InlineData("--point Settings --press MouseButton/Left --point Done --quit", ExitCode.Passed, true, RealPointer.None)]
    [InlineData("--point Settings --press MouseButton/Left --point Done --quit", ExitCode.Passed, true, RealPointer.Moves)]
    [InlineData("--input live --point Settings --press MouseButton/Left --point Done --quit", ExitCode.Passed, true, RealPointer.CrossesIn)]
    [InlineData("--input live --point Settings --press MouseButton/Left --point Done --quit", ExitCode.StepFailed, false, RealPointer.Moves)]
    [InlineData("--expect-focus Game --press Key/Down --expect-focus Play --quit", ExitCode.Passed, false, RealPointer.None)]
    [InlineData("--expect-focus Game --press Key/Down --expect-focus Play --quit", ExitCode.Passed, false, RealPointer.Moves)]
    [InlineData("--expect-focus Game --press PadButton/DPadDown --expect-focus Play --quit", ExitCode.Passed, false, RealPointer.None)]
    [InlineData("--press Key/Down --expect-focus Quit --quit", ExitCode.StepFailed, false, RealPointer.None)]
    [InlineData("--point Credits --quit", ExitCode.StepFailed, false, RealPointer.None)]
    [InlineData("--point Quit --point Settings --press MouseButton/Left --point Done --quit", ExitCode.Passed, true, RealPointer.None, 240)]
    public void ScriptedRun_UiSteps_FindControlsByTheirText(string commandLine, ExitCode expected, bool childShown, RealPointer realPointer, int height = 800)
    {
        var menu = new Menu();
        using var host = new UiTestHost(new int2(1280, height), [Menu.Map], args: commandLine.Split(' '));
        host.Ui.Show(menu);
        var corner = new float2(2f, 2f);
        host.AfterEachFrame = realPointer switch
        {
            // The window system reports the pointer where it rests, every Frame, with no movement.
            RealPointer.CrossesIn => () => host.Platform.MoveMouse(host.Window, corner),
            RealPointer.Moves => () => host.Platform.MoveMouse(host.Window, corner += new float2(8f, 0f)),
            _ => null,
        };

        var exitCode = host.Run();

        Assert.Equal((expected, childShown), ((ExitCode)exitCode, ReferenceEquals(host.Ui.Current, menu.Child)));
    }

    // The player's UI settings are saved through AppSettings and are back in the next run, so the Settings Screen
    // only sets them. A Skin the game no longer offers falls back to its first, and the first is saved as none.
    [Fact]
    public void Settings_SetOnTheKit_AreBackInTheNextRun()
    {
        var store = new InMemorySettingsStore();
        using (var first = new UiTestHost(settings: store))
        {
            first.Ui.Skin = Skin.Light;
            first.Ui.Scale = 1.5f;
            first.Ui.SwapConfirmAndBack = true;
            first.Ui.ReducedMotion = true;
            first.Ui.PadGlyphs = GlyphFamily.PlayStation;
            first.Settings.Save();
        }

        (string, float, bool, bool, GlyphFamily?) restored;
        using (var second = new UiTestHost(settings: store))
        {
            restored = (second.Ui.Skin.Name, second.Ui.Scale, second.Ui.SwapConfirmAndBack, second.Ui.ReducedMotion, second.Ui.PadGlyphs);
        }

        store.Text = store.Text!.Replace("\"Light\"", "\"Sepia\"", StringComparison.Ordinal);
        using var third = new UiTestHost(settings: store);
        var fallback = (third.Ui.Skin, third.Ui.Scale);

        // Back on the default Skin, the file no longer names one.
        third.Ui.Skin = Skin.Dark;
        third.Settings.Save();

        Assert.Equal(("Light", 1.5f, true, true, (GlyphFamily?)GlyphFamily.PlayStation), restored);
        Assert.Equal((Skin.Dark, 1.5f), fallback);
        Assert.DoesNotContain("\"Skin\"", store.Text, StringComparison.Ordinal);
    }

    // The calibration Screen sets peak against a pattern at absolute nits, then paper white, each applied at once and
    // kept at most half the peak. Without HDR it explains, draws no pattern, and its Back button leaves.
    [Fact]
    public void HdrCalibration_SetsPeakAgainstAPatternThenPaperWhite_AndExplainsWithoutHdr()
    {
        var hdr = new FakeHdrDisplay(OutputEncoding.Pq);
        var screen = new HdrCalibrationScreen(hdr);
        _host.Ui.Show(screen);
        _host.RunFrames(2);
        _host.Tap(Key.Right);
        var peak = (hdr.Settings.PeakNits, hdr.Settings.PaperWhiteNits, hdr.Pattern);

        _host.Tap(Key.Down);
        _host.Tap(Key.Enter);
        hdr.Pattern = null;
        _host.Tap(Key.Left);
        var paperWhite = (hdr.Settings.PeakNits, hdr.Settings.PaperWhiteNits, hdr.Pattern);
        var systemValues = _host.Control(ControlKind.Button, 1);
        _host.Click((systemValues.Min + systemValues.Max) / 2f);
        var cleared = (hdr.Settings.PeakNits, hdr.Settings.PaperWhiteNits);

        var sdr = new FakeHdrDisplay(OutputEncoding.Srgb);
        _host.Ui.Show(new HdrCalibrationScreen(sdr));
        _host.RunFrames(2);
        var sdrControls = _host.Ui.Controls.Length;
        _host.Tap(Key.Enter);

        Assert.Equal((1050f, 203f), (peak.PeakNits, peak.PaperWhiteNits));
        var pattern = Assert.NotNull(peak.Pattern);
        Assert.Equal((10000f, 1050f), (pattern.OuterNits, pattern.InnerNits));
        Assert.True(pattern.Outer.X >= 0f && pattern.Outer.Z <= 1f && pattern.Outer.X < pattern.Inner.X && pattern.Inner.Z < pattern.Outer.Z
            && pattern.Outer.Y < pattern.Inner.Y && pattern.Inner.W < pattern.Outer.W, $"The inner block {pattern.Inner} is not inside {pattern.Outer}.");
        Assert.Equal((1050f, 200f, (CalibrationPattern?)null), paperWhite);
        Assert.Equal((0f, 0f), cleared);
        Assert.Equal((1, (CalibrationPattern?)null), (sdrControls, sdr.Pattern));
        Assert.Same(screen, _host.Ui.Current);
    }

    public void Dispose() => _host.Dispose();

    private static object[] Directions(Device device) => device == Device.Gamepad
        ? [PadButton.DPadUp, PadButton.DPadDown, PadButton.DPadLeft, PadButton.DPadRight]
        : [Key.Up, Key.Down, Key.Left, Key.Right];

    private string Bound(ButtonAction action, DeviceFamily family) =>
        _host.Input.BindingAt(new BindingSlot(action, family, 0)).ToString();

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
        public static readonly ActionMap Map = new("Menu");
        public static readonly ButtonAction Help = new(Map, "Help", Key.F1, PadButton.North);
        public static readonly ButtonAction Hint = new(Map, "Hint", Key.H, PadButton.West);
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
        private float _gamma = 0.95f;

        public Child Child { get; } = new();

        public List<DialogAnswer> Answers { get; } = [];

        public int Tab => _tab;

        public float Volume => _volume;

        public int Quality => _quality;

        public float Gamma => _gamma;

        public void Draw(Ui ui)
        {
            ui.Tabs(ref _tab, Tabs);
            ui.Title("Main menu");
            ui.Prompt("{Confirm} Select   {Back} Back   {Help} Help");
            ui.Button("Play");
            if (ui.Button("Settings"))
            {
                ui.Show(Child);
            }

            ui.Toggle("Subtitles", ref _subtitles);
            ui.Tooltip("Shows what characters say.");
            ui.Slider("Volume", ref _volume, 0f, 1f, 0.05f);
            ui.Slider("Gamma", ref _gamma, 0f, 1f, 0.3f);
            ui.Dropdown("Quality", ref _quality, Qualities);
            ui.List("Saves", ref _save, Saves, rows: 3);
            ui.Rebinding("Help", new BindingSlot(Help, DeviceFamily.KeyboardMouse, 0));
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

    // Buttons, each of which shows the next Screen or, on the last, goes back.
    private sealed class Tall(int rows, IScreen? next) : IScreen
    {
        public void Draw(Ui ui)
        {
            for (var i = 0; i < rows; i++)
            {
                if (ui.Button($"Row {i}"))
                {
                    if (next is null)
                    {
                        ui.Back();
                    }
                    else
                    {
                        ui.Show(next);
                    }
                }
            }
        }
    }

    // An area with more rows than it shows, first on the Screen.
    private sealed class Planet : IScreen
    {
        private static readonly string[] Names = ["Sea", "Air", "Rain", "Heights"];
        private readonly OpenValue[] _values = [new(63), new(1), new(1), new(1)];

        public OpenValue Sea => _values[0];

        public void Draw(Ui ui)
        {
            using (ui.Rows("water", 2))
            {
                for (var i = 0; i < Names.Length; i++)
                {
                    ui.Slider(Names[i], ref _values[i], new SliderRange(0, 100, 5), "63 %");
                }
            }

            ui.Button("Back");
        }
    }

    // An area with nothing to focus: up and down have nowhere to go.
    private sealed class Text : IScreen
    {
        public void Draw(Ui ui)
        {
            using (ui.Rows("text", 1))
            {
                ui.Text("Nothing here yet.");
            }
        }
    }

    private sealed class Child : IScreen
    {
        public int Changes { get; private set; }

        public void Draw(Ui ui)
        {
            ui.Title("Settings");
            ui.Text("Nothing here yet.");
            ui.Button("Done");
            if (ui.Rebinding("Help##keys", new BindingSlot(Menu.Help, DeviceFamily.KeyboardMouse, 0))
                | ui.Rebinding("Help##pad", new BindingSlot(Menu.Help, DeviceFamily.Gamepad, 0)))
            {
                Changes++;
            }
        }
    }
    private sealed class FakeHdrDisplay(OutputEncoding encoding) : IHdrDisplay
    {
        public RenderingSettings Settings { get; set; } = new();

        // As the renderer does: the settings when set, else the display's own values.
        public OutputSettings Output => new(
            encoding,
            Settings.PaperWhiteNits > 0f ? Settings.PaperWhiteNits : 203f,
            Settings.PeakNits > 0f ? Settings.PeakNits : 1000f,
            Settings.Tonemapper ?? Tonemapper.AgX);

        public CalibrationPattern? Pattern { get; set; }
    }

}
