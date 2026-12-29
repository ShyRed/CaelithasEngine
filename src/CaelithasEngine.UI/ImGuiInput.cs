using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Platform;

namespace CaelithasEngine.UI;

// The Dear ImGui platform backend: a thin adapter from the Platform and the Frame's device events to ImGui's input
// queue, not a port of imgui_impl_sdl3. Keys are physical positions, except letters, which follow the keyboard
// layout's labels so Ctrl+Z is Ctrl+Z on AZERTY too. Pads merge by the largest value, like imgui_impl_sdl3's
// "all pads" mode, after the same dead zones Actions use (AxisChain.Stick and Trigger). Text input follows ImGui's
// request and places the input method's window at its caret. Main viewport only; allocates nothing per Frame.
// It also tracks the Active Device. While the kit shows a Screen and a pad or the keyboard is in use, ImGui gets no
// mouse position and the cursor hides, so a cursor resting over the layout never hovers; the mouse takes over again
// once it moves more than 4 px. With no Screen shown, the cursor is the game's and the mouse always reaches ImGui.
internal sealed unsafe class ImGuiInput : IDisposable
{
    private const float PressThreshold = 0.1f;

    // Below this, mouse movement is a nudge and leaves a pad or the keyboard in charge (ui-accessibility.md, section 4).
    private const float MouseDeadZone = 4f;

    // A stick or trigger counts as gamepad use past half way, the Actions' press point.
    private const float PadUse = 0.5f;

    private readonly IPlatform _platform;
    private readonly IWindow _window;
    private readonly int2 _outputSize;
    private readonly PadState[] _pads = new PadState[PlayerInput.MaxPads];

    // The ImGui key each physical key's press sent, so its release clears that key even if the layout changed since.
    private readonly ImGuiKey[] _pressed = new ImGuiKey[byte.MaxValue + 1];
    private GCHandle _self;
    private ImGuiPlatformImeData _ime;
    private bool _imeChanged;
    private bool _textInputOn;
    private bool _ctrlLeft;
    private bool _ctrlRight;
    private bool _shiftLeft;
    private bool _shiftRight;
    private bool _altLeft;
    private bool _altRight;
    private bool _metaLeft;
    private bool _metaRight;
    private float _mouseTravel;
    private bool _ownsPointer;
    private float2? _scriptedPointer;
    private bool _gameCursorVisible = true;
    private bool _gameHoldsMouse;

    // The kind of device used last, from this Frame's events.
    public ActiveDevice ActiveDevice { get; private set; } = ActiveDevice.Mouse;

    // Whether a pad was ever used: the kit then keeps text at couch size, so the layout doesn't jump with the device.
    public bool PadUsed { get; private set; }

    // The type of the pad used last, for its Glyphs; Unknown before any pad is used.
    public PadType LastPadType { get; private set; }

    // Counts keyboard layout changes, so keycap Glyphs are named again after one.
    public int KeyLabelsVersion { get; private set; }

    public IPlatform Platform => _platform;

    // Whether the kit shows a Screen and so owns the cursor. Taking it remembers the game's choice; giving it back
    // restores that choice, so a mouse held for looking around, or a hidden cursor, is so again after a menu.
    public bool OwnsPointer
    {
        get => _ownsPointer;
        set
        {
            if (value == _ownsPointer)
            {
                return;
            }

            _ownsPointer = value;
            if (value)
            {
                (_gameCursorVisible, _gameHoldsMouse) = (_window.IsCursorVisible, _window.IsMouseHeld);
                _window.IsMouseHeld = false;
            }
            else
            {
                _window.IsCursorVisible = _gameCursorVisible;
                _window.IsMouseHeld = _gameHoldsMouse;
            }
        }
    }

    public ImGuiInput(IPlatform platform, IWindow window, ImGuiIOPtr io, ImGuiPlatformIOPtr platformIo, int2 outputSize = default)
    {
        _platform = platform;
        _window = window;
        _outputSize = outputSize;
        io.BackendFlags |= ImGuiBackendFlags.HasGamepad;
        io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard | ImGuiConfigFlags.NavEnableGamepad;

        // Game-menu nav (research/imgui-navigation.md): focus is never lost to Back, pad and keys activate even after a
        // click, and the pad's West button and Ctrl+Tab never cycle windows.
        io.ConfigNavEscapeClearFocusItem = false;
        io.ConfigNavCursorVisibleAlways = true;
        var context = ImGui.GetCurrentContext();
        context.ConfigNavWindowingWithGamepad = false;
        context.ConfigNavWindowingKeyNext = default;
        context.ConfigNavWindowingKeyPrev = default;

        // Actions' repeat timing, so held arrows and D-pad step menus at one pace everywhere (ui-and-input.md).
        io.KeyRepeatDelay = 0.4f;
        io.KeyRepeatRate = 0.1f;
        _self = GCHandle.Alloc(this);
        platformIo.Platform_ImeUserData = GCHandle.ToIntPtr(_self);
        platformIo.Platform_SetImeDataFn = (nint)(delegate* unmanaged[Cdecl]<nint, nint, ImGuiPlatformImeData*, void>)&SetImeData;
    }

    // Sets the display and the time step for the Frame about to be built, before NewFrame.
    [HotPath]
    public void FeedDisplay(ImGuiIOPtr io, float deltaSeconds)
    {
        var size = _window.Size;
        var pixels = _window.PixelSize;
        var density = size.X > 0 && size.Y > 0 ? new float2((float)pixels.X / size.X, (float)pixels.Y / size.Y) : new float2(1f, 1f);
        if (_outputSize != default)
        {
            // Under an output size the UI target has the output's pixels: the UI lays out over the whole output at the
            // window's pixel density, one scale on both axes, as it would in a window of that size.
            io.DisplaySize = new float2(_outputSize.X / density.X, _outputSize.Y / density.X);
            io.DisplayFramebufferScale = new float2(density.X, density.X);
        }
        else
        {
            io.DisplaySize = new float2(size.X, size.Y);
            io.DisplayFramebufferScale = density;
        }

        io.DeltaTime = deltaSeconds;
    }

    // A window point in the UI's units: itself, or under an output size, the point of the output that the present pass
    // shows there, fitted inside the window at the output's aspect (Rendering's PresentPass.Fit).
    private float2 OnOutput(float2 point)
    {
        var size = _window.Size;
        var pixels = _window.PixelSize;
        if (_outputSize == default || size.X <= 0 || size.Y <= 0 || pixels.X <= 0 || pixels.Y <= 0)
        {
            return point;
        }

        var density = (float)pixels.X / size.X;
        var scale = MathF.Min((float)pixels.X / _outputSize.X, (float)pixels.Y / _outputSize.Y);
        var offset = new float2((pixels.X - (_outputSize.X * scale)) / 2f, (pixels.Y - (_outputSize.Y * scale)) / 2f);
        return new float2(((point.X * density) - offset.X) / scale / density, ((point.Y * density) - offset.Y) / scale / density);
    }

    // Queues one Frame's input: focus, mouse, device events, text and pads. ImGui keeps the queue until the next
    // NewFrame, so a Frame that builds no UI still hands its input to the next one that does.
    [HotPath]
    public void FeedEvents(ImGuiIOPtr io, ReadOnlySpan<DeviceEvent> events)
    {
        if ((_platform.Changes & PlatformChanges.KeyLabels) != 0)
        {
            KeyLabelsVersion++;
        }

        var changes = _window.Changes;
        if ((changes & WindowChanges.FocusGained) != 0)
        {
            io.AddFocusEvent(true);
        }

        if ((changes & WindowChanges.FocusLost) != 0)
        {
            io.AddFocusEvent(false);
        }

        foreach (ref readonly var deviceEvent in events)
        {
            Track(deviceEvent);
        }

        var pointing = !_ownsPointer || ActiveDevice == ActiveDevice.Mouse;
        if (_ownsPointer)
        {
            _window.IsCursorVisible = pointing;
            if (_window.IsMouseHeld)
            {
                // The game asked for it while a Screen shows: it gets it once that is closed.
                _gameHoldsMouse = true;
                _window.IsMouseHeld = false;
            }
        }

        if (pointing && (_scriptedPointer is not null || _window.HasMouse))
        {
            var mouse = _scriptedPointer ?? OnOutput(_window.MousePosition);
            io.AddMousePosEvent(mouse.X, mouse.Y);
        }
        else
        {
            io.AddMousePosEvent(-float.MaxValue, -float.MaxValue);
        }

        foreach (ref readonly var deviceEvent in events)
        {
            Apply(io, deviceEvent);
        }

        var text = _window.Text;
        if (!text.IsEmpty)
        {
            AddText(io, text);
        }

        FeedPads(io);
    }

    // Starts, moves or stops text input as ImGui asked during the last Frame.
    [HotPath]
    public void AfterFrame(ImGuiIOPtr io)
    {
        var want = io.WantTextInput || _ime.WantVisible;
        if (want && (_imeChanged || !_textInputOn))
        {
            var position = new int2((int)_ime.InputPos.X, (int)_ime.InputPos.Y);
            _window.StartTextInput(new TextInputArea(position, new int2(1, Math.Max(1, (int)_ime.InputLineHeight)), 0));
            _textInputOn = true;
        }
        else if (!want && _textInputOn)
        {
            _window.StopTextInput();
            _textInputOn = false;
        }

        _imeChanged = false;
    }

    public void Dispose()
    {
        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }

    // A Scripted Run's pointer: the mouse is in use and at this position, in window coordinates, until the real mouse
    // moves. Injected input has no pointer of its own, and under Xvfb there is no mouse to move.
    public void PointAt(float2 position)
    {
        _scriptedPointer = position;
        _mouseTravel = 0f;
        ActiveDevice = ActiveDevice.Mouse;
    }

    // Moves the Active Device to the kind of device this event shows in use.
    private void Track(in DeviceEvent deviceEvent)
    {
        if (deviceEvent.Kind != DeviceEventKind.InputChanged)
        {
            return;
        }

        var value = deviceEvent.Value;
        var used = deviceEvent.Input.Kind switch
        {
            DeviceInputKind.Key when value.X >= 0.5f => ActiveDevice.Keyboard,
            DeviceInputKind.MouseButton when value.X >= 0.5f => ActiveDevice.Mouse,
            DeviceInputKind.MouseWheel => ActiveDevice.Mouse,
            DeviceInputKind.MouseMotion => MovedForReal(value),
            DeviceInputKind.PadButton when value.X >= 0.5f => ActiveDevice.Gamepad,
            DeviceInputKind.PadStick when (value.X * value.X) + (value.Y * value.Y) >= PadUse * PadUse => ActiveDevice.Gamepad,
            DeviceInputKind.PadAxis when value.X >= PadUse => ActiveDevice.Gamepad,
            _ => (ActiveDevice?)null,
        };

        if (used is not { } device)
        {
            return;
        }

        // Every use of a pad or the keyboard starts the mouse's count again, so desk bumps never add up.
        if (device != ActiveDevice.Mouse || device != ActiveDevice)
        {
            _mouseTravel = 0f;
        }

        ActiveDevice = device;

        if (device == ActiveDevice.Gamepad)
        {
            PadUsed = true;
            LastPadType = _platform.Pad(deviceEvent.Pad).Type;
        }
    }

    // Real mouse movement ends a Scripted Run's pointer. A motion event without movement does not: the window system
    // sends one when the pointer crosses into the window, such as when another window over it closes.
    private ActiveDevice? MovedForReal(float2 delta)
    {
        if (delta.X != 0f || delta.Y != 0f)
        {
            _scriptedPointer = null;
        }

        return Moved(delta);
    }

    // Mouse movement takes over once it adds up to more than the dead zone, so a bumped desk changes nothing.
    private ActiveDevice? Moved(float2 delta)
    {
        if (ActiveDevice == ActiveDevice.Mouse)
        {
            return ActiveDevice.Mouse;
        }

        _mouseTravel += MathF.Sqrt((delta.X * delta.X) + (delta.Y * delta.Y));
        return _mouseTravel > MouseDeadZone ? ActiveDevice.Mouse : null;
    }

    // Maps a physical key to ImGui's key: letters by the layout's label, the rest by position.
    internal ImGuiKey ToImGuiKey(Key key)
    {
        if (key is >= Key.A and <= Key.Z)
        {
            var label = _platform.KeyLabel(key);
            if (label.Length == 1 && char.IsAsciiLetter(label[0]))
            {
                return ImGuiKey.A + (char.ToUpperInvariant(label[0]) - 'A');
            }

            return ImGuiKey.A + (key - Key.A);
        }

        return key switch
        {
            >= Key.Digit0 and <= Key.Digit9 => ImGuiKey._0 + (key - Key.Digit0),
            >= Key.F1 and <= Key.F24 => ImGuiKey.F1 + (key - Key.F1),
            >= Key.Numpad0 and <= Key.Numpad9 => ImGuiKey.Keypad0 + (key - Key.Numpad0),
            Key.Escape => ImGuiKey.Escape,
            Key.Enter => ImGuiKey.Enter,
            Key.Tab => ImGuiKey.Tab,
            Key.Backspace => ImGuiKey.Backspace,
            Key.Space => ImGuiKey.Space,
            Key.Insert => ImGuiKey.Insert,
            Key.Delete => ImGuiKey.Delete,
            Key.Home => ImGuiKey.Home,
            Key.End => ImGuiKey.End,
            Key.PageUp => ImGuiKey.PageUp,
            Key.PageDown => ImGuiKey.PageDown,
            Key.Up => ImGuiKey.UpArrow,
            Key.Down => ImGuiKey.DownArrow,
            Key.Left => ImGuiKey.LeftArrow,
            Key.Right => ImGuiKey.RightArrow,
            Key.CapsLock => ImGuiKey.CapsLock,
            Key.ScrollLock => ImGuiKey.ScrollLock,
            Key.NumLock => ImGuiKey.NumLock,
            Key.PrintScreen => ImGuiKey.PrintScreen,
            Key.Pause => ImGuiKey.Pause,
            Key.ContextMenu => ImGuiKey.Menu,
            Key.Backquote => ImGuiKey.GraveAccent,
            Key.Minus => ImGuiKey.Minus,
            Key.Equal => ImGuiKey.Equal,
            Key.BracketLeft => ImGuiKey.LeftBracket,
            Key.BracketRight => ImGuiKey.RightBracket,
            Key.Backslash => ImGuiKey.Backslash,
            Key.Semicolon => ImGuiKey.Semicolon,
            Key.Quote => ImGuiKey.Apostrophe,
            Key.Comma => ImGuiKey.Comma,
            Key.Period => ImGuiKey.Period,
            Key.Slash => ImGuiKey.Slash,
            Key.IntlBackslash => ImGuiKey.Oem102,
            Key.NumpadDecimal => ImGuiKey.KeypadDecimal,
            Key.NumpadDivide => ImGuiKey.KeypadDivide,
            Key.NumpadMultiply => ImGuiKey.KeypadMultiply,
            Key.NumpadSubtract => ImGuiKey.KeypadSubtract,
            Key.NumpadAdd => ImGuiKey.KeypadAdd,
            Key.NumpadEnter => ImGuiKey.KeypadEnter,
            Key.NumpadEqual => ImGuiKey.KeypadEqual,
            Key.ShiftLeft => ImGuiKey.LeftShift,
            Key.ControlLeft => ImGuiKey.LeftCtrl,
            Key.AltLeft => ImGuiKey.LeftAlt,
            Key.MetaLeft => ImGuiKey.LeftSuper,
            Key.ShiftRight => ImGuiKey.RightShift,
            Key.ControlRight => ImGuiKey.RightCtrl,
            Key.AltRight => ImGuiKey.RightAlt,
            Key.MetaRight => ImGuiKey.RightSuper,
            _ => ImGuiKey.None,
        };
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SetImeData(nint context, nint viewport, ImGuiPlatformImeData* data)
    {
        var handle = GCHandle.FromIntPtr(ImGui.GetPlatformIO().Platform_ImeUserData);
        if (handle.Target is ImGuiInput input)
        {
            input._ime = *data;
            input._imeChanged = true;
        }
    }

    // ImGui reads text as a NUL-terminated string; the window's text has no terminator.
    private static void AddText(ImGuiIOPtr io, ReadOnlySpan<byte> text)
    {
        const int Chunk = 255;
        Span<byte> buffer = stackalloc byte[Chunk + 1];
        while (!text.IsEmpty)
        {
            var length = Math.Min(text.Length, Chunk);

            // Never split a UTF-8 sequence: step back over continuation bytes.
            while (length < text.Length && length > 0 && (text[length] & 0xC0) == 0x80)
            {
                length--;
            }

            text[..length].CopyTo(buffer);
            buffer[length] = 0;
            fixed (byte* pointer = buffer)
            {
                ImGui.PInvoke.ImGuiIO_AddInputCharactersUTF8(io, pointer);
            }

            text = text[length..];
        }
    }

    private void Apply(ImGuiIOPtr io, in DeviceEvent deviceEvent)
    {
        if (deviceEvent.Kind == DeviceEventKind.FocusLost)
        {
            // ImGui clears its own keys on focus loss; forget what would otherwise be released later.
            ReleaseModifiers();
            Array.Clear(_pads);
            Array.Clear(_pressed);
            return;
        }

        if (deviceEvent.Kind == DeviceEventKind.PadDisconnected)
        {
            _pads[deviceEvent.Pad] = default;
            return;
        }

        if (deviceEvent.Kind != DeviceEventKind.InputChanged)
        {
            return;
        }

        var input = deviceEvent.Input;
        var down = deviceEvent.Value.X >= 0.5f;
        switch (input.Kind)
        {
            case DeviceInputKind.Key:
                var key = (Key)input.Code;
                if (SetModifier(key, down))
                {
                    io.AddKeyEvent(ImGuiKey.Mod_Ctrl, _ctrlLeft || _ctrlRight);
                    io.AddKeyEvent(ImGuiKey.Mod_Shift, _shiftLeft || _shiftRight);
                    io.AddKeyEvent(ImGuiKey.Mod_Alt, _altLeft || _altRight);
                    io.AddKeyEvent(ImGuiKey.Mod_Super, _metaLeft || _metaRight);
                }

                var imGuiKey = Remember(key, down);
                if (imGuiKey != ImGuiKey.None)
                {
                    io.AddKeyEvent(imGuiKey, down);
                }

                break;
            case DeviceInputKind.MouseButton:
                // ImGui numbers left, right, middle, then the two side buttons.
                var button = (MouseButton)input.Code switch
                {
                    MouseButton.Left => 0,
                    MouseButton.Right => 1,
                    MouseButton.Middle => 2,
                    MouseButton.Back => 3,
                    _ => 4,
                };
                io.AddMouseButtonEvent(button, down);
                break;
            case DeviceInputKind.MouseWheel:
                // Ours: x right, y away. ImGui's: positive x scrolls left, positive y scrolls up.
                io.AddMouseWheelEvent(-deviceEvent.Value.X, deviceEvent.Value.Y);
                break;
            case DeviceInputKind.PadButton:
                ref var pad = ref _pads[deviceEvent.Pad];
                var bit = (ushort)(1 << input.Code);
                pad.Buttons = down ? (ushort)(pad.Buttons | bit) : (ushort)(pad.Buttons & ~bit);
                pad.Seen = true;
                break;
            case DeviceInputKind.PadStick:
                if ((PadStick)input.Code == PadStick.Left)
                {
                    _pads[deviceEvent.Pad].LeftStick = deviceEvent.Value;
                }

                _pads[deviceEvent.Pad].Seen = true;
                break;
            case DeviceInputKind.PadAxis:
                _pads[deviceEvent.Pad].Seen = true;
                if ((PadAxis)input.Code == PadAxis.LeftTrigger)
                {
                    _pads[deviceEvent.Pad].LeftTrigger = deviceEvent.Value.X;
                }
                else if ((PadAxis)input.Code == PadAxis.RightTrigger)
                {
                    _pads[deviceEvent.Pad].RightTrigger = deviceEvent.Value.X;
                }

                break;
        }
    }

    // A press maps by the current layout and is remembered; a release sends what its press sent.
    private ImGuiKey Remember(Key key, bool down)
    {
        ref var pressed = ref _pressed[(int)key];
        if (down)
        {
            pressed = ToImGuiKey(key);
            return pressed;
        }

        var released = pressed != ImGuiKey.None ? pressed : ToImGuiKey(key);
        pressed = ImGuiKey.None;
        return released;
    }

    private void FeedPads(ImGuiIOPtr io)
    {
        var connected = false;
        var buttons = 0;
        var stick = default(float2);
        var stickLength = 0f;
        var leftTrigger = 0f;
        var rightTrigger = 0f;
        for (var i = 0; i < _pads.Length; i++)
        {
            // A pad that sent input is there even if the platform has none, as a Scripted Run's pad on a CI machine.
            if (!_platform.Pad(i).IsConnected && !_pads[i].Seen)
            {
                continue;
            }

            connected = true;
            ref readonly var pad = ref _pads[i];
            buttons |= pad.Buttons;
            var shaped = AxisChain.Stick.Apply(pad.LeftStick);
            var length = (shaped.X * shaped.X) + (shaped.Y * shaped.Y);
            if (length > stickLength)
            {
                stick = shaped;
                stickLength = length;
            }

            leftTrigger = MathF.Max(leftTrigger, AxisChain.Trigger.Apply(pad.LeftTrigger));
            rightTrigger = MathF.Max(rightTrigger, AxisChain.Trigger.Apply(pad.RightTrigger));
        }

        if (connected)
        {
            io.BackendFlags |= ImGuiBackendFlags.HasGamepad;
        }
        else
        {
            io.BackendFlags &= ~ImGuiBackendFlags.HasGamepad;
        }

        Button(io, buttons, PadButton.Start, ImGuiKey.GamepadStart);
        Button(io, buttons, PadButton.Back, ImGuiKey.GamepadBack);
        Button(io, buttons, PadButton.West, ImGuiKey.GamepadFaceLeft);
        Button(io, buttons, PadButton.East, ImGuiKey.GamepadFaceRight);
        Button(io, buttons, PadButton.North, ImGuiKey.GamepadFaceUp);
        Button(io, buttons, PadButton.South, ImGuiKey.GamepadFaceDown);
        Button(io, buttons, PadButton.DPadLeft, ImGuiKey.GamepadDpadLeft);
        Button(io, buttons, PadButton.DPadRight, ImGuiKey.GamepadDpadRight);
        Button(io, buttons, PadButton.DPadUp, ImGuiKey.GamepadDpadUp);
        Button(io, buttons, PadButton.DPadDown, ImGuiKey.GamepadDpadDown);
        Button(io, buttons, PadButton.LeftShoulder, ImGuiKey.GamepadL1);
        Button(io, buttons, PadButton.RightShoulder, ImGuiKey.GamepadR1);
        Button(io, buttons, PadButton.LeftStick, ImGuiKey.GamepadL3);
        Button(io, buttons, PadButton.RightStick, ImGuiKey.GamepadR3);
        Analog(io, ImGuiKey.GamepadL2, leftTrigger);
        Analog(io, ImGuiKey.GamepadR2, rightTrigger);

        // Sticks are y up; ImGui's directions are screen directions.
        Analog(io, ImGuiKey.GamepadLStickLeft, -stick.X);
        Analog(io, ImGuiKey.GamepadLStickRight, stick.X);
        Analog(io, ImGuiKey.GamepadLStickUp, stick.Y);
        Analog(io, ImGuiKey.GamepadLStickDown, -stick.Y);
    }

    private static void Button(ImGuiIOPtr io, int buttons, PadButton button, ImGuiKey key) =>
        io.AddKeyEvent(key, (buttons & (1 << (int)button)) != 0);

    private static void Analog(ImGuiIOPtr io, ImGuiKey key, float value)
    {
        var clamped = Math.Clamp(value, 0f, 1f);
        io.AddKeyAnalogEvent(key, clamped > PressThreshold, clamped);
    }

    // Tracks both sides of each modifier; returns whether the key is one.
    private bool SetModifier(Key key, bool down)
    {
        switch (key)
        {
            case Key.ControlLeft: _ctrlLeft = down; return true;
            case Key.ControlRight: _ctrlRight = down; return true;
            case Key.ShiftLeft: _shiftLeft = down; return true;
            case Key.ShiftRight: _shiftRight = down; return true;
            case Key.AltLeft: _altLeft = down; return true;
            case Key.AltRight: _altRight = down; return true;
            case Key.MetaLeft: _metaLeft = down; return true;
            case Key.MetaRight: _metaRight = down; return true;
            default: return false;
        }
    }

    private void ReleaseModifiers()
    {
        _ctrlLeft = _ctrlRight = _shiftLeft = _shiftRight = false;
        _altLeft = _altRight = _metaLeft = _metaRight = false;
    }

    private struct PadState
    {
        public ushort Buttons;
        public float2 LeftStick;
        public float LeftTrigger;
        public float RightTrigger;

        // Whether this pad sent input since it was last disconnected or focus was lost.
        public bool Seen;
    }
}
