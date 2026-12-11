using Brutal.Numerics;
using CaelithasEngine.Core.Actions;

namespace CaelithasEngine.Core.Tests.Actions;

public sealed class PlayerInputTests
{
    [Fact]
    public void Update_KeyDownHeldUpAndTappedWithinOneFrame_ReportsPressedHeldReleased()
    {
        var frames = Frames.Start(OnFoot.Map);
        var timeline = new List<string>
        {
            frames.Next(DeviceEvent.KeyDown(Key.Space)).Read(OnFoot.Jump),
            frames.Next().Read(OnFoot.Jump),
            frames.Next(DeviceEvent.KeyUp(Key.Space)).Read(OnFoot.Jump),
            frames.Next().Read(OnFoot.Jump),
            frames.Next(DeviceEvent.KeyDown(Key.Space), DeviceEvent.KeyUp(Key.Space)).Read(OnFoot.Jump),
            frames.Next(DeviceEvent.KeyUp(Key.Space)).Read(OnFoot.Jump),
        };

        Assert.Equal(["PH-", "-H-", "--R", "---", "P-R", "---"], timeline);
    }

    [Fact]
    public void Update_TriggerOnAButton_PressesAtHalfAfterTheChainAndReleasesBelowPointFourOnItsOwn()
    {
        var frames = Frames.Start(OnFoot.Map);

        // Raw pulls; after the trigger chain (0.1 to 0.95) they read 0.47, 0.59, 0.41, 0.35.
        float[] pulls = [0.5f, 0.6f, 0.45f, 0.4f];
        var timeline = pulls
            .Select(pull => frames.Next(DeviceEvent.PadTriggerMoved(0, PadAxis.LeftTrigger, pull)).Read(OnFoot.Sprint))
            .ToList();

        // A trigger resting at 0.41 never pressed, so it doesn't keep up the press Shift made.
        timeline.Add(frames.Next(DeviceEvent.PadTriggerMoved(0, PadAxis.LeftTrigger, 0.45f), DeviceEvent.KeyDown(Key.ShiftLeft)).Read(OnFoot.Sprint));
        timeline.Add(frames.Next(DeviceEvent.KeyUp(Key.ShiftLeft)).Read(OnFoot.Sprint));

        Assert.Equal(["---", "PH-", "-H-", "--R", "PH-", "--R"], timeline);
    }

    // The research question "one input bound in two live Action Maps": the top Map takes what it binds; its
    // blocking decides whether the rest reaches the Maps below.
    [Theory]
    [InlineData("OnFoot Vehicle", "Key/E", "Vehicle/Exit")]
    [InlineData("OnFoot Vehicle", "Key/Space", "OnFoot/Jump")]
    [InlineData("OnFoot Menu", "Key/Space", "Menu/Confirm")]
    [InlineData("OnFoot Menu", "Key/E", "")]
    [InlineData("Menu OnFoot", "Key/E", "OnFoot/Interact")]
    [InlineData("OnFoot TextEntry", "Key/Space", "")]
    [InlineData("OnFoot TextEntry", "Key/Enter", "TextEntry/Submit")]
    [InlineData("OnFoot TextEntry", "PadButton/South", "OnFoot/Jump")]
    public void Update_InputBoundInSeveralLiveMaps_TopMapTakesItAndItsBlockingDecidesTheRest(string stack, string pressed, string expected)
    {
        ActionMap[] maps = [OnFoot.Map, Vehicle.Map, Menu.Map, TextEntry.Map];
        var frames = Frames.Start([.. stack.Split(' ').Select(name => maps.Single(map => map.Name == name))]);
        Assert.True(DeviceInput.TryParse(pressed, out var input));

        frames.Next(input.Kind == DeviceInputKind.Key ? DeviceEvent.KeyDown((Key)input.Code) : DeviceEvent.PadButtonDown(0, (PadButton)input.Code));

        var fired = maps.SelectMany(map => map.Actions).OfType<ButtonAction>().Where(frames.Input.Pressed).Select(action => action.ToString());
        Assert.Equal(expected, string.Join(" ", fired));
    }

    [Fact]
    public void Push_WhileInputsAreHeld_InputsThatChangeMapWaitForReleaseAndOthersCarryOn()
    {
        var frames = Frames.Start(OnFoot.Map);
        frames.Next(DeviceEvent.KeyDown(Key.D), DeviceEvent.KeyDown(Key.W));

        frames.Input.Push(Vehicle.Map);
        frames.Next();
        var whileDriving = (frames.Input.Value(OnFoot.Move), frames.Input.Value(Vehicle.Throttle));

        frames.Next(DeviceEvent.KeyDown(Key.Escape));
        var pauseOpened = frames.Input.Pressed(OnFoot.Pause);
        frames.Input.Push(Menu.Map);
        var heldOpener = frames.Next().Read(Menu.Back) + frames.Read(OnFoot.Pause);
        var pressedAgain = frames.Next(DeviceEvent.KeyUp(Key.Escape)).Next(DeviceEvent.KeyDown(Key.Escape)).Read(Menu.Back);

        Assert.Equal((new float2(1, 0), 0f), whileDriving);
        Assert.True(pauseOpened);
        Assert.Equal("-----R", heldOpener);
        Assert.Equal("PH-", pressedAgain);
    }

    [Fact]
    public void Update_FocusLost_ReleasesEverythingAndIgnoresReleasesThatArriveLater()
    {
        var frames = Frames.Start(OnFoot.Map);
        frames.Input.SetToggle(OnFoot.Sprint, true);
        frames.Next(DeviceEvent.KeyDown(Key.Space), DeviceEvent.KeyDown(Key.ShiftLeft), DeviceEvent.PadStickMoved(0, PadStick.Left, new float2(0, 1)), default);
        var before = (frames.Read(OnFoot.Jump), frames.Input.Held(OnFoot.Sprint), frames.Input.Value(OnFoot.Move));

        frames.Next(DeviceEvent.FocusLost());
        var lost = (frames.Read(OnFoot.Jump), frames.Read(OnFoot.Sprint), frames.Input.Value(OnFoot.Move));
        var lateRelease = frames.Next(DeviceEvent.KeyUp(Key.Space)).Read(OnFoot.Jump);
        var pressedAgain = frames.Next(DeviceEvent.KeyDown(Key.Space)).Read(OnFoot.Jump);

        Assert.Equal(("PH-", true, new float2(0, 1)), before);
        Assert.Equal(("--R", "--R", default(float2)), lost);
        Assert.Equal(("---", "PH-"), (lateRelease, pressedAgain));
    }

    [Fact]
    public void SetToggle_On_APressLatchesTheActionAndTheNextPressLetsGo()
    {
        var frames = Frames.Start(OnFoot.Map);
        frames.Input.SetToggle(OnFoot.Sprint, true);

        var timeline = new[]
        {
            frames.Next(DeviceEvent.KeyDown(Key.ShiftLeft)).Read(OnFoot.Sprint),
            frames.Next(DeviceEvent.KeyUp(Key.ShiftLeft)).Read(OnFoot.Sprint),
            frames.Next(DeviceEvent.PadTriggerMoved(0, PadAxis.LeftTrigger, 1)).Read(OnFoot.Sprint),
            frames.Next(DeviceEvent.PadTriggerMoved(0, PadAxis.LeftTrigger, 0)).Read(OnFoot.Sprint),
            frames.Next(DeviceEvent.KeyDown(Key.ShiftLeft), DeviceEvent.KeyUp(Key.ShiftLeft)).Read(OnFoot.Sprint),
            Untoggle(frames).Next().Read(OnFoot.Sprint),
        };

        Assert.Equal(["PH-", "-H-", "--R", "---", "PH-", "--R"], timeline);

        static Frames Untoggle(Frames frames)
        {
            frames.Input.SetToggle(OnFoot.Sprint, false);
            return frames;
        }
    }

    [Theory]
    [InlineData("Key/Down")]
    [InlineData("PadButton/DPadDown")]
    [InlineData("PadStick/Left")]
    public void Update_RepeatingActionHeld_PressesAgainAfterTheDelayThenEveryInterval(string held)
    {
        var frames = Frames.Start(Menu.Map);
        Assert.True(DeviceInput.TryParse(held, out var input));
        var down = input.Kind switch
        {
            DeviceInputKind.Key => DeviceEvent.KeyDown((Key)input.Code),
            DeviceInputKind.PadButton => DeviceEvent.PadButtonDown(0, (PadButton)input.Code),
            _ => DeviceEvent.PadStickMoved(0, PadStick.Left, new float2(0.1f, -0.9f)),
        };

        var presses = new List<int>();
        frames.Next(down);
        while (frames.Now <= TimeSpan.FromMilliseconds(700))
        {
            if (frames.Input.Pressed(Menu.Down))
            {
                presses.Add((int)frames.Now.TotalMilliseconds);
            }

            frames.Next();
        }

        Assert.Equal([10, 410, 510, 610], presses);
    }

    [Fact]
    public void Value_SeveralBindingsCompositesAndMouse_LargestWinsDiagonalsHaveLengthOneMouseIsRawPerFrame()
    {
        var frames = Frames.Start(OnFoot.Map, Vehicle.Map);

        frames.Next(
            DeviceEvent.KeyDown(Key.Up),
            DeviceEvent.KeyDown(Key.Left),
            DeviceEvent.PadStickMoved(1, PadStick.Left, new float2(0.5f, 0)),
            DeviceEvent.PadTriggerMoved(0, PadAxis.RightTrigger, 0.95f),
            DeviceEvent.MouseMoved(new float2(3, -2)),
            DeviceEvent.MouseMoved(new float2(4, 1)),
            DeviceEvent.KeyDown((Key)133),
            DeviceEvent.KeyDown((Key)200));
        var first = (frames.Input.Value(OnFoot.Move), frames.Input.Value(Vehicle.Throttle), frames.Input.Value(OnFoot.Look));
        frames.Next();
        var still = frames.Input.Value(OnFoot.Look);

        var diagonal = MathF.Sqrt(0.5f);
        Assert.Equal(-diagonal, first.Item1.X, 1e-6f);
        Assert.Equal(diagonal, first.Item1.Y, 1e-6f);
        Assert.Equal((1f, new float2(7, -1)), (first.Item2, first.Item3));
        Assert.Equal(default, still);
    }
}
