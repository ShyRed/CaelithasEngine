using Brutal.Numerics;
using Brutal.SdlApi;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Analysis;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Platform.Sdl3;

// The SDL3 adapter of IPlatform (ADR 0020). One per process, on the main thread; tests may start a second beside it. Facts behind the choices, with sources,
// are in docs/research/sdl3-platform.md; the decisions are in docs/design/platform.md.
internal sealed unsafe partial class SdlPlatform : IPlatform
{
    // SDL_GamepadButton order to PadButton; SDL's paddles, touchpad and misc buttons are not bound.
    private static readonly PadButton[] s_buttons =
    [
        PadButton.South, PadButton.East, PadButton.West, PadButton.North, PadButton.Back, PadButton.Guide, PadButton.Start,
        PadButton.LeftStick, PadButton.RightStick, PadButton.LeftShoulder, PadButton.RightShoulder,
        PadButton.DPadUp, PadButton.DPadDown, PadButton.DPadLeft, PadButton.DPadRight,
    ];

    // What the engine uses of SDL. SDL counts who has started each part of it.
    private const SdlInitFlags Parts = SdlInitFlags.Video | SdlInitFlags.Events | SdlInitFlags.Gamepad;

    private readonly PlatformSettings _settings;
    private readonly ILogger _logger;
    private readonly List<SdlPlatformWindow> _windows = [];
    private readonly uint[] _padIds = new uint[PlayerInput.MaxPads];
    private readonly SdlGamepad[] _pads = new SdlGamepad[PlayerInput.MaxPads];
    private readonly PadInfo[] _padInfo = new PadInfo[PlayerInput.MaxPads];
    private readonly float2[] _sticks = new float2[PlayerInput.MaxPads * 2];
    private readonly string[] _labels = new string[128];
    private bool _labelsStale = true;
    private bool _focusedOnce;
    private bool _padsWaiting;
    private bool _disposed;
    private string[]? _vulkanExtensions;

    public SdlPlatform(PlatformSettings settings, ILogger logger)
    {
        _settings = settings;
        _logger = logger;
        try
        {
            Sdl.Init.Initialize(Parts);
        }
        catch (SdlException exception)
        {
            throw new InvalidOperationException(
                $"SDL3 could not start ({exception.Message}). Platform needs a display: on Linux, a Wayland or X11 session (Xvfb in CI).",
                exception);
        }

        LogStarted(_logger, Sdl.Video.GetCurrentVideoDriver() ?? "?");
    }

    public bool IsQuitRequested { get; private set; }

    public PlatformChanges Changes { get; private set; }

    public bool IsDeaf
    {
        get;
        set
        {
            field = value;
            for (var i = 0; i < _windows.Count; i++)
            {
                _windows[i].HoldMouse();
            }
        }
    }

    // SDL loads the Vulkan loader on the first Vulkan window, so ask only once a window exists or is about to.
    public IReadOnlyList<string> VulkanInstanceExtensions => _vulkanExtensions ??= ReadVulkanExtensions();

    public IWindow CreateWindow(WindowOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var flags = SdlWindowFlags.Vulkan | SdlWindowFlags.HighPixelDensity;
        flags |= options.IsResizable ? SdlWindowFlags.Resizable : 0;

        // Only a window that is there has a display and borders, so a scaled one opens hidden and shows at its size.
        var isScaled = options.IsScaledToDisplay && OperatingSystem.IsWindows();
        flags |= options.IsHidden || isScaled ? SdlWindowFlags.Hidden : 0;
        SdlWindow handle;
        if (IsDeaf)
        {
            // SDL reads the hint as it shows a window. Reset below, as it counts for the whole process.
            Sdl.PInvoke.SetHint(Sdl.Constants.HintWindowActivateWhenShown, "0");
        }

        try
        {
            handle = Sdl.Video.CreateWindow(options.Title, options.Size.X, options.Size.Y, flags);
            if (isScaled)
            {
                ScaleToDisplay(handle, options);
                if (!options.IsHidden)
                {
                    Sdl.PInvoke.ShowWindow(handle);
                }
            }
        }
        catch (SdlException exception)
        {
            throw new InvalidOperationException(
                $"SDL3 could not open a window ({exception.Message}). The engine's windows need a Vulkan loader and driver.", exception);
        }
        finally
        {
            if (IsDeaf)
            {
                Sdl.PInvoke.ResetHint(Sdl.Constants.HintWindowActivateWhenShown);
            }
        }

        var window = new SdlPlatformWindow(this, handle, _settings);
        if (IsDeaf && !options.IsHidden && OperatingSystem.IsWindows() && window.WindowsHandle is not 0 and var hwnd)
        {
            // Out of the way of whoever works at the machine. Windows shows it on top, also when it doesn't activate it.
            WindowsStacking.PutLast(hwnd);
        }

        _windows.Add(window);
        return window;
    }

    // Sizes a hidden window by its display's scale and centres it in the display's free area. A window at 100 % stays
    // where and as it is, and so does one whose display SDL can't describe.
    private static void ScaleToDisplay(SdlWindow handle, WindowOptions options)
    {
        var display = Sdl.Video.GetDisplayForWindow(handle);
        SdlRect free;
        int top, left, bottom, right;
        if (display == 0 || Sdl.PInvoke.GetDisplayUsableBounds(display, &free) == 0
            || Sdl.PInvoke.GetWindowBordersSize(handle, &top, &left, &bottom, &right) == 0)
        {
            return;
        }

        var room = new int2(free.w - left - right, free.h - top - bottom);
        var size = options.SizeOn(Sdl.Video.GetDisplayContentScale(display), room);
        if (size != options.Size)
        {
            // SDL places the drawing area, not the borders.
            Sdl.PInvoke.SetWindowSize(handle, size.X, size.Y);
            Sdl.PInvoke.SetWindowPosition(handle, free.x + left + ((room.X - size.X) / 2), free.y + top + ((room.Y - size.Y) / 2));
        }
    }

    private static string[] ReadVulkanExtensions()
    {
        try
        {
            return Sdl.Vulkan.GetInstanceExtensions();
        }
        catch (SdlException exception)
        {
            throw new InvalidOperationException(
                $"SDL3 found no Vulkan loader ({exception.Message}). Install a Vulkan driver; on Linux CI, Mesa's lavapipe.", exception);
        }
    }

    public string KeyLabel(Key key)
    {
        if (key == Key.None || (uint)key >= (uint)_labels.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(key), key, "Key.None and values outside Key have no label.");
        }

        if (_labelsStale)
        {
            ReadLabels();
        }

        return _labels[(int)key];
    }

    public PadInfo Pad(int pad)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)pad, (uint)PlayerInput.MaxPads, nameof(pad));
        return _padInfo[pad];
    }

    [HotPath]
    public void Poll(DeviceEventBuffer events)
    {
        ArgumentNullException.ThrowIfNull(events);
        ObjectDisposedException.ThrowIf(_disposed, this);
        Changes = PlatformChanges.None;
        for (var i = 0; i < _windows.Count; i++)
        {
            _windows[i].BeginPoll();
        }

        SdlEvent e;
        while (Sdl.PInvoke.PollEvent(&e) != 0)
        {
            Translate(in e, events);
        }

        for (var i = 0; i < _windows.Count; i++)
        {
            _windows[i].EndPoll();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        for (var i = _windows.Count - 1; i >= 0; i--)
        {
            _windows[i].Dispose();
        }

        for (var pad = 0; pad < _pads.Length; pad++)
        {
            if (!_pads[pad].IsNull())
            {
                Sdl.Gamepad.CloseGamepad(_pads[pad]);
            }
        }

        // Not SDL_Quit, which ends SDL for everybody: a second host in the process that ends, or fails to start, would close the display's
        // connection under the first one's windows, whose surfaces the Vulkan driver then frees out of memory that is gone.
        Sdl.PInvoke.QuitSubSystem(Parts);
    }

    internal void Remove(SdlPlatformWindow window) => _windows.Remove(window);

    // SDL's joystick id behind a pad number, or 0; the contract suite drives virtual pads by it.
    internal uint JoystickId(int pad) => _padIds[pad];

    [HotPath]
    private void Translate(in SdlEvent e, DeviceEventBuffer events)
    {
        if (IsDeaf && IsFromDevice(e.type))
        {
            return;
        }

        switch (e.type)
        {
            case SdlEventType.KeyDown or SdlEventType.KeyUp:
                var key = SdlKeys.ToKey(e.key.scancode);
                if (key != Key.None && e.key.repeat == 0)
                {
                    events.Add(e.key.down != 0 ? DeviceEvent.KeyDown(key) : DeviceEvent.KeyUp(key));
                }

                break;
            case SdlEventType.MouseMotion:
                var under = WindowOf(e.motion.windowID);
                under?.MouseMoved(new float2(e.motion.x, e.motion.y));
                if (under is { IsMouseHeld: true, IsFocused: false })
                {
                    break;
                }

                events.Add(DeviceEvent.MouseMoved(new float2(e.motion.xrel, e.motion.yrel)));
                break;
            case SdlEventType.MouseButtonDown or SdlEventType.MouseButtonUp:
                // SDL numbers left 1, middle 2, right 3, then the side buttons X1 (back) and X2 (forward).
                if (e.button.button is >= 1 and <= 5)
                {
                    var button = e.button.button switch
                    {
                        1 => MouseButton.Left,
                        2 => MouseButton.Middle,
                        3 => MouseButton.Right,
                        4 => MouseButton.Back,
                        _ => MouseButton.Forward,
                    };
                    events.Add(e.button.down != 0 ? DeviceEvent.MouseButtonDown(button) : DeviceEvent.MouseButtonUp(button));
                }

                break;
            case SdlEventType.MouseWheel:
                var sign = e.wheel.direction == SdlMouseWheelDirection.Flipped ? -1f : 1f;
                events.Add(DeviceEvent.WheelScrolled(new float2(e.wheel.x, e.wheel.y) * sign));
                break;
            case SdlEventType.TextInput:
                WindowOf(e.text.windowID)?.AppendText(e.text.text);
                break;
            case SdlEventType.KeymapChanged:
                _labelsStale = true;
                Changes |= PlatformChanges.KeyLabels;
                break;
            case SdlEventType.Quit:
                IsQuitRequested = true;
                break;
            case >= SdlEventType.DisplayFirst and <= SdlEventType.DisplayLast:
                for (var i = 0; i < _windows.Count; i++)
                {
                    _windows[i].DisplayStale();
                }

                break;
            case >= SdlEventType.WindowFirst and <= SdlEventType.WindowLast:
                TranslateWindow(e.window, events);
                break;
            case SdlEventType.GamepadAdded:
                AddPad(e.gdevice.which);
                break;
            case SdlEventType.GamepadRemoved:
                RemovePad(e.gdevice.which, events);
                break;
            case SdlEventType.GamepadButtonDown or SdlEventType.GamepadButtonUp:
                var buttonPad = PadOf(e.gbutton.which);
                if (buttonPad >= 0 && e.gbutton.button < s_buttons.Length)
                {
                    var padButton = s_buttons[e.gbutton.button];
                    events.Add(e.gbutton.down != 0 ? DeviceEvent.PadButtonDown(buttonPad, padButton) : DeviceEvent.PadButtonUp(buttonPad, padButton));
                }

                break;
            case SdlEventType.GamepadAxisMotion:
                var axisPad = PadOf(e.gaxis.which);
                if (axisPad >= 0)
                {
                    TranslateAxis(axisPad, (SdlGamepadAxis)e.gaxis.axis, e.gaxis.value, events);
                }

                break;
        }
    }

    // What a deaf platform leaves out. A keymap change is not among them: it names keys and presses none.
    private static bool IsFromDevice(SdlEventType type) => type is SdlEventType.KeyDown or SdlEventType.KeyUp or SdlEventType.TextInput
        or SdlEventType.MouseMotion or SdlEventType.MouseButtonDown or SdlEventType.MouseButtonUp or SdlEventType.MouseWheel
        or SdlEventType.GamepadAdded or SdlEventType.GamepadRemoved or SdlEventType.GamepadButtonDown or SdlEventType.GamepadButtonUp
        or SdlEventType.GamepadAxisMotion or SdlEventType.WindowFocusLost;

    private void TranslateWindow(in SdlWindowEvent e, DeviceEventBuffer events)
    {
        var window = WindowOf(e.windowID);
        if (window is null)
        {
            return;
        }

        if (e.type == SdlEventType.WindowFocusGained && !_focusedOnce)
        {
            // Some systems install the keymap only once the app has keyboard focus, and send no KEYMAP_CHANGED for it.
            _focusedOnce = true;
            _labelsStale = true;
            Changes |= PlatformChanges.KeyLabels;
        }

        if (window.Apply(e) && e.type == SdlEventType.WindowFocusLost)
        {
            // SDL3 releases held keys before this, but not mouse buttons or pads: Actions release everything.
            events.Add(DeviceEvent.FocusLost());
        }
    }

    // Sticks are reported y down in -32768..32767, triggers in 0..32767.
    private void TranslateAxis(int pad, SdlGamepadAxis axis, short value, DeviceEventBuffer events)
    {
        var scaled = Math.Clamp(value / 32767f, -1f, 1f);
        switch (axis)
        {
            case SdlGamepadAxis.Leftx or SdlGamepadAxis.Rightx or SdlGamepadAxis.Lefty or SdlGamepadAxis.Righty:
                var stick = axis is SdlGamepadAxis.Leftx or SdlGamepadAxis.Lefty ? PadStick.Left : PadStick.Right;
                ref var position = ref _sticks[(pad * 2) + (int)stick];
                position = axis is SdlGamepadAxis.Leftx or SdlGamepadAxis.Rightx
                    ? new float2(scaled, position.Y)
                    : new float2(position.X, scaled == 0 ? 0 : -scaled);
                events.Add(DeviceEvent.PadStickMoved(pad, stick, position));
                break;
            case SdlGamepadAxis.LeftTrigger or SdlGamepadAxis.RightTrigger:
                var trigger = axis == SdlGamepadAxis.LeftTrigger ? PadAxis.LeftTrigger : PadAxis.RightTrigger;
                events.Add(DeviceEvent.PadTriggerMoved(pad, trigger, Math.Max(scaled, 0f)));
                break;
        }
    }

    private void AddPad(uint id)
    {
        if (PadOf(id) >= 0)
        {
            return;
        }

        var pad = Array.IndexOf(_padIds, 0u);
        if (pad < 0)
        {
            _padsWaiting = true;
            LogTooManyPads(_logger, PlayerInput.MaxPads);
            return;
        }

        var gamepad = Sdl.PInvoke.OpenGamepad(id);
        if (gamepad.IsNull())
        {
            return;
        }

        _padIds[pad] = id;
        _pads[pad] = gamepad;
        _padInfo[pad] = new PadInfo(true, ToPadType(Sdl.Gamepad.GetGamepadType(gamepad)), Sdl.Gamepad.GetGamepadVendor(gamepad), Sdl.Gamepad.GetGamepadProduct(gamepad));
        _sticks[pad * 2] = _sticks[(pad * 2) + 1] = default;
        Changes |= PlatformChanges.Pads;
    }

    private void RemovePad(uint id, DeviceEventBuffer events)
    {
        var pad = PadOf(id);
        if (pad < 0)
        {
            return;
        }

        Sdl.Gamepad.CloseGamepad(_pads[pad]);
        _padIds[pad] = 0;
        _pads[pad] = default;
        _padInfo[pad] = default;
        events.Add(DeviceEvent.PadDisconnected(pad));
        Changes |= PlatformChanges.Pads;
        if (_padsWaiting)
        {
            AdoptWaitingPads();
        }
    }

    // A pad that connected while every number was taken gets the number just freed. SDL sends no new event for it,
    // so ask for the connected pads again; AddPad skips those that have a number.
    private void AdoptWaitingPads()
    {
        _padsWaiting = false;
        int count;
        var ids = Sdl.PInvoke.GetGamepads(&count);
        if (ids == null)
        {
            return;
        }

        try
        {
            for (var i = 0; i < count; i++)
            {
                AddPad(ids[i]);
            }
        }
        finally
        {
            Sdl.PInvoke.Free(ids);
        }
    }

    private int PadOf(uint id) => id == 0 ? -1 : Array.IndexOf(_padIds, id);

    private SdlPlatformWindow? WindowOf(uint id)
    {
        for (var i = 0; i < _windows.Count; i++)
        {
            if (_windows[i].Id == id)
            {
                return _windows[i];
            }
        }

        return null;
    }

    // Labels for the current layout: the key a scancode types without modifiers, else SDL's scancode name.
    private void ReadLabels()
    {
        _labelsStale = false;
        for (var i = 1; i < _labels.Length; i++)
        {
            var scancode = SdlKeys.ToScancode((Key)i);
            var label = scancode == SdlScancode.Unknown ? null : Sdl.Keyboard.GetKeyName(Sdl.Keyboard.GetKeyFromScancode(scancode, 0, false));
            if (string.IsNullOrEmpty(label) && scancode != SdlScancode.Unknown)
            {
                label = Sdl.Keyboard.GetScancodeName(scancode);
            }

            _labels[i] = string.IsNullOrEmpty(label) ? ((Key)i).ToString() : label;
        }
    }

    private static PadType ToPadType(SdlGamepadType type) => type switch
    {
        SdlGamepadType.Standard => PadType.Standard,
        SdlGamepadType.Xbox360 => PadType.Xbox360,
        SdlGamepadType.Xboxone => PadType.XboxOne,
        SdlGamepadType.Ps3 => PadType.PS3,
        SdlGamepadType.Ps4 => PadType.PS4,
        SdlGamepadType.Ps5 => PadType.PS5,
        SdlGamepadType.NintendoSwitchPro => PadType.SwitchPro,
        SdlGamepadType.NintendoSwitchJoyconLeft => PadType.JoyConLeft,
        SdlGamepadType.NintendoSwitchJoyconRight => PadType.JoyConRight,
        SdlGamepadType.NintendoSwitchJoyconPair => PadType.JoyConPair,
        SdlGamepadType.Gamecube => PadType.GameCube,
        _ => PadType.Unknown,
    };

    [LoggerMessage(1, LogLevel.Information, "SDL3 started with video driver {Driver}")]
    private static partial void LogStarted(ILogger logger, string driver);

    [LoggerMessage(2, LogLevel.Warning, "A gamepad connected, but {MaxPads} are already in use; it waits for one to disconnect")]
    private static partial void LogTooManyPads(ILogger logger, int maxPads);
}
