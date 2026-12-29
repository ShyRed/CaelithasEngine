using System.Text;
using Brutal.Numerics;
using CaelithasEngine.Core.Actions;

namespace CaelithasEngine.Platform.Tests;

/// <summary>Does to a platform what a player and the operating system do: the edge the contract suite drives.</summary>
public interface IPlatformDriver : IDisposable
{
    IPlatform Platform { get; }

    /// <summary>A hidden window, created by the driver.</summary>
    IWindow Window { get; }

    void KeyDown(Key key, bool repeat = false);

    void KeyUp(Key key);

    void MouseButton(MouseButton button, bool down);

    void MoveMouse(float2 position);

    void MoveHeldMouse(float2 delta);

    void Wheel(float2 notches);

    void ConnectPad(PadType type);

    void DisconnectPad(int pad);

    void PadButton(int pad, PadButton button, bool down);

    void MoveStick(int pad, PadStick stick, float2 position);

    void PullTrigger(int pad, PadAxis trigger, float value);

    void Type(string text);

    void Focus(bool focused);

    void Resize(int2 size);

    void Minimize(bool minimized);

    void RequestClose();

    void ChangeLayout();
}

/// <summary>What every <see cref="IPlatform"/> does, run against the fake (PR CI) and SDL3 (Gpu, nightly).</summary>
public abstract class PlatformContract
{
    private readonly DeviceEventBuffer _events = new();

    protected abstract IPlatformDriver Start();

    [Fact]
    public void Poll_KeysAndMouse_BecomeDeviceEventsInOrderWithoutKeyRepeats()
    {
        using var driver = Start();
        driver.Focus(true);
        driver.MoveMouse(new float2(10, 20));
        Poll(driver);

        driver.KeyDown(Key.W);
        driver.KeyDown(Key.W, repeat: true);
        driver.MouseButton(MouseButton.Right, down: true);
        driver.KeyDown(Key.ShiftLeft);
        driver.KeyUp(Key.W);
        driver.MouseButton(MouseButton.Right, down: false);
        driver.Wheel(new float2(0, 2));
        driver.KeyUp(Key.ShiftLeft);
        driver.MoveMouse(new float2(13, 16));

        Assert.Equal(
            [
                DeviceEvent.KeyDown(Key.W), DeviceEvent.MouseButtonDown(MouseButton.Right), DeviceEvent.KeyDown(Key.ShiftLeft),
                DeviceEvent.KeyUp(Key.W), DeviceEvent.MouseButtonUp(MouseButton.Right), DeviceEvent.WheelScrolled(new float2(0, 2)),
                DeviceEvent.KeyUp(Key.ShiftLeft), DeviceEvent.MouseMoved(new float2(3, -4)),
            ],
            Poll(driver));
        Assert.Equal((true, new float2(13, 16)), (driver.Window.HasMouse, driver.Window.MousePosition));
    }

    // Looking around: motion goes on while the place stays, and none comes from a window that has lost focus.
    [Fact]
    public void HeldMouse_ReportsMotionOnlyWithFocus()
    {
        using var driver = Start();
        driver.Focus(true);
        driver.MoveMouse(new float2(10, 20));
        Poll(driver);
        driver.Window.IsMouseHeld = true;

        driver.MoveHeldMouse(new float2(500, -3));
        driver.MoveHeldMouse(new float2(500, 0));
        var held = Poll(driver);
        driver.Focus(false);
        Poll(driver);
        driver.MoveHeldMouse(new float2(7, 7));
        var away = Poll(driver);
        driver.Window.IsMouseHeld = false;
        driver.MoveHeldMouse(new float2(1, 2));

        Assert.Equal([DeviceEvent.MouseMoved(new float2(500, -3)), DeviceEvent.MouseMoved(new float2(500, 0))], held);
        Assert.Equal(new float2(10, 20), driver.Window.MousePosition);
        Assert.Empty(away);
        Assert.Equal([DeviceEvent.MouseMoved(new float2(1, 2))], Poll(driver));
    }

    [Fact]
    public void Poll_Pads_GetTheLowestFreeNumberAndReportSticksYUpAndTriggersFromZero()
    {
        using var driver = Start();
        Poll(driver);
        var first = FreePad(driver.Platform, 0);
        var second = FreePad(driver.Platform, first + 1);

        driver.ConnectPad(PadType.XboxOne);
        driver.ConnectPad(PadType.PS5);
        Poll(driver);
        var connected = driver.Platform.Changes;
        driver.DisconnectPad(first);
        var removed = Poll(driver).Where(e => e.Kind == DeviceEventKind.PadDisconnected);
        driver.ConnectPad(PadType.SwitchPro);
        Poll(driver);
        driver.PadButton(second, PadButton.South, down: true);
        driver.MoveStick(second, PadStick.Left, new float2(1, 1));
        driver.PullTrigger(second, PadAxis.RightTrigger, 1);
        var pressed = Poll(driver).Where(e => e.Pad == second).ToList();
        driver.PadButton(second, PadButton.South, down: false);
        driver.PullTrigger(second, PadAxis.RightTrigger, 0);
        var released = Poll(driver).Where(e => e.Pad == second).ToList();

        // Within one poll, SDL3 reports a pad's axes before its buttons, so only each input's own order is part of the contract.
        Assert.Equal(PlatformChanges.Pads, connected & PlatformChanges.Pads);
        Assert.Equal([DeviceEvent.PadDisconnected(first)], removed);
        Assert.Equal((PadType.SwitchPro, PadType.PS5), (driver.Platform.Pad(first).Type, driver.Platform.Pad(second).Type));
        Assert.Contains(DeviceEvent.PadButtonDown(second, PadButton.South), pressed);
        Assert.Equal(DeviceEvent.PadStickMoved(second, PadStick.Left, new float2(1, 1)), pressed.Last(e => e.Input == DeviceInput.LeftStick));
        Assert.Equal(DeviceEvent.PadTriggerMoved(second, PadAxis.RightTrigger, 1), pressed.Last(e => e.Input == PadAxis.RightTrigger));
        Assert.Contains(DeviceEvent.PadButtonUp(second, PadButton.South), released);
        Assert.Equal(DeviceEvent.PadTriggerMoved(second, PadAxis.RightTrigger, 0), released.Last(e => e.Input == PadAxis.RightTrigger));
    }

    [Fact]
    public void Poll_APadBeyondTheLastNumber_WaitsAndTakesTheFirstNumberThatFrees()
    {
        using var driver = Start();
        Poll(driver);
        var first = FreePad(driver.Platform, 0);
        var free = Enumerable.Range(0, PlayerInput.MaxPads).Count(pad => !driver.Platform.Pad(pad).IsConnected);

        for (var i = 0; i < free; i++)
        {
            driver.ConnectPad(PadType.XboxOne);
        }

        driver.ConnectPad(PadType.PS5);
        Poll(driver);
        var waiting = Enumerable.Range(0, PlayerInput.MaxPads).Any(pad => driver.Platform.Pad(pad).Type == PadType.PS5);
        driver.DisconnectPad(first);
        Poll(driver);

        Assert.False(waiting);
        Assert.Equal((true, PadType.PS5), (driver.Platform.Pad(first).IsConnected, driver.Platform.Pad(first).Type));
    }

    [Fact]
    public void Poll_FocusLostAndRegained_ReleasesHeldInputsOnceAndMarksTheWindow()
    {
        using var driver = Start();
        driver.Focus(true);
        Poll(driver);

        driver.Focus(false);
        var lost = Poll(driver).Where(e => e.Kind == DeviceEventKind.FocusLost).ToList();
        var (lostChanges, focusedAfterLoss) = (driver.Window.Changes, driver.Window.IsFocused);
        driver.Focus(true);
        Poll(driver);

        Assert.Equal([DeviceEvent.FocusLost()], lost);
        Assert.Equal((WindowChanges.FocusLost, false), (lostChanges & WindowChanges.FocusLost, focusedAfterLoss));
        Assert.Equal((WindowChanges.FocusGained, true), (driver.Window.Changes & WindowChanges.FocusGained, driver.Window.IsFocused));
    }

    // As in a Scripted Run: whoever works at the machine reaches nothing, but the window still resizes and closes.
    [Fact]
    public void Poll_Deaf_ReportsNoDeviceAndNoFocusChange_ButTheWindowStillResizesAndCloses()
    {
        using var driver = Start();
        driver.Platform.IsDeaf = true;
        driver.Window.StartTextInput(new TextInputArea(default, new int2(100, 20), 0));
        driver.Focus(true);
        driver.ConnectPad(PadType.PS5);
        driver.KeyDown(Key.W);
        driver.MoveMouse(new float2(10, 20));
        driver.MouseButton(MouseButton.Left, down: true);
        driver.MoveMouse(new float2(30, 20));
        driver.Wheel(new float2(0, 1));
        driver.Type("w");
        driver.Focus(false);
        driver.Resize(new int2(800, 600));
        driver.RequestClose();

        var events = Poll(driver);

        Assert.Empty(events);
        Assert.Equal((false, true, ""), (driver.Window.HasMouse, driver.Window.IsFocused, Encoding.UTF8.GetString(driver.Window.Text)));
        Assert.DoesNotContain(Enumerable.Range(0, PlayerInput.MaxPads), pad => driver.Platform.Pad(pad).IsConnected);
        Assert.Equal(WindowChanges.Resized | WindowChanges.CloseRequested, driver.Window.Changes);
        Assert.True(driver.Platform.IsQuitRequested);
    }

    [Fact]
    public void Text_ArrivesAsUtf8OnlyWhileTextInputIsOn()
    {
        using var driver = Start();
        driver.Type("ignored");
        Poll(driver);
        var before = Encoding.UTF8.GetString(driver.Window.Text);

        driver.Window.StartTextInput(new TextInputArea(new int2(100, 200), new int2(300, 18), 12));
        driver.Type("héllo あ");
        Poll(driver);
        var typed = Encoding.UTF8.GetString(driver.Window.Text);
        driver.Window.StopTextInput();
        driver.Type("late");
        Poll(driver);

        Assert.Equal(("", "héllo あ", ""), (before, typed, Encoding.UTF8.GetString(driver.Window.Text)));
        Assert.False(driver.Window.IsTextInputActive);
    }

    [Fact]
    public void WindowEvents_UpdateTheWindowAndItsChanges_AndClosingTheLastWindowRequestsQuit()
    {
        using var driver = Start();
        Poll(driver);

        driver.Resize(new int2(800, 600));
        Poll(driver);
        var resized = (driver.Window.Changes & WindowChanges.Resized, driver.Window.Size, driver.Window.PixelSize);
        driver.Minimize(true);
        Poll(driver);
        var minimized = (driver.Window.Changes, driver.Window.IsMinimized);
        driver.Minimize(false);
        driver.RequestClose();
        Poll(driver);

        Assert.Equal((WindowChanges.Resized, new int2(800, 600), new int2(800, 600)), resized);
        Assert.Equal((WindowChanges.MinimizedChanged, true), minimized);
        Assert.Equal(WindowChanges.MinimizedChanged | WindowChanges.CloseRequested, driver.Window.Changes);
        Assert.Equal((false, true), (driver.Window.IsMinimized, driver.Platform.IsQuitRequested));
    }

    [Fact]
    public void DisplayAndKeyLabels_AreAlwaysUsable_AndTheFirstFocusAndALayoutChangeAreReported()
    {
        using var driver = Start();
        Poll(driver);
        var display = driver.Window.Display;

        // Some systems install the keymap only with the first keyboard focus, so labels read before it may be stale.
        driver.Focus(true);
        Poll(driver);
        var firstFocus = driver.Platform.Changes & PlatformChanges.KeyLabels;
        driver.Focus(false);
        driver.Focus(true);
        Poll(driver);
        var laterFocus = driver.Platform.Changes & PlatformChanges.KeyLabels;
        driver.ChangeLayout();
        Poll(driver);

        Assert.Equal((PlatformChanges.KeyLabels, PlatformChanges.None), (firstFocus, laterFocus));

        Assert.True(display.Size.X > 0 && display.Size.Y > 0 && display.RefreshRate >= 0 && display.ContentScale > 0, $"{display}");
        Assert.True(display.PaperWhiteNits > 0 && display.PeakNits >= display.PaperWhiteNits, $"{display}");
        Assert.True(driver.Window.DisplayScale > 0);
        Assert.Equal(PlatformChanges.KeyLabels, driver.Platform.Changes & PlatformChanges.KeyLabels);
        Assert.All(Enum.GetValues<Key>().Where(key => key != Key.None), key => Assert.False(string.IsNullOrEmpty(driver.Platform.KeyLabel(key)), $"{key}"));
    }

    // On whatever display the test runs on: exact at 100 %, as in CI, and larger but inside the display above it. Linux
    // keeps the size at any scale.
    [Fact]
    public void CreateWindow_ScaledToTheDisplay_OpensLargerOnlyOnAScaledOneAndInsideIt()
    {
        using var driver = Start();
        using var window = driver.Platform.CreateWindow(new WindowOptions { Size = new int2(640, 360), IsScaledToDisplay = true, IsHidden = true });

        var (size, display) = (window.Size, window.Display);
        if (display.ContentScale == 1 || OperatingSystem.IsLinux())
        {
            Assert.Equal(new int2(640, 360), size);
            return;
        }

        Assert.True(size.X > 640 && size.Y > 360 && size.X <= display.Size.X && size.Y <= display.Size.Y, $"{size} on {display}");
    }

    // As when a second host in the process fails to start: the first one's window and input go on.
    [Fact]
    public void Dispose_OfASecondPlatform_LeavesTheFirstOnesWindowAlone()
    {
        using var driver = Start();
        driver.Focus(true);
        Poll(driver);
        var display = driver.Window.Display;

        Start().Dispose();
        Poll(driver);
        driver.KeyDown(Key.W);

        Assert.Equal([DeviceEvent.KeyDown(Key.W)], Poll(driver));
        Assert.Equal(display, driver.Window.Display);
    }

    [Fact]
    public void Poll_AFrameOfInput_AllocatesNothing()
    {
        using var driver = Start();
        driver.Focus(true);
        Poll(driver);
        var pad = FreePad(driver.Platform, 0);
        driver.ConnectPad(PadType.XboxOne);
        driver.Window.StartTextInput(new TextInputArea(default, new int2(100, 20), 0));
        Poll(driver);
        var frame = 0;

        Allocations.AssertNone(() =>
        {
            var down = frame++ % 2 == 0;
            driver.KeyDown(Key.Space);
            driver.KeyUp(Key.Space);
            driver.MouseButton(MouseButton.Left, down);
            driver.MoveMouse(new float2(frame % 50, 7));
            driver.Wheel(new float2(0, 1));
            driver.PadButton(pad, PadButton.South, down);
            driver.MoveStick(pad, PadStick.Left, new float2(down ? 0.5f : 0, 0.25f));
            driver.PullTrigger(pad, PadAxis.LeftTrigger, down ? 1 : 0);
            driver.Type("w");
            driver.Focus(!down);
            _events.Clear();
            driver.Platform.Poll(_events);
        });

        Assert.Equal("w", Encoding.UTF8.GetString(driver.Window.Text));
    }

    // The events of one poll. Real devices may add their own, so assertions filter what they look at.
    private List<DeviceEvent> Poll(IPlatformDriver driver)
    {
        _events.Clear();
        driver.Platform.Poll(_events);
        return [.. _events.Events];
    }

    private static int FreePad(IPlatform platform, int from)
    {
        for (var pad = from; pad < PlayerInput.MaxPads; pad++)
        {
            if (!platform.Pad(pad).IsConnected)
            {
                return pad;
            }
        }

        throw new InvalidOperationException("Every pad number is taken; disconnect a gamepad to run this test.");
    }
}
