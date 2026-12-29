using System.Text;
using Brutal.Numerics;
using CaelithasEngine.Core.Actions;

namespace CaelithasEngine.Platform;

/// <summary>A headless <see cref="IPlatform"/> for tests and tools: windows that never open, and devices driven from code.</summary>
/// <remarks>
/// <para>
/// It behaves as the SDL3 adapter does, and the same contract suite checks both. What a test does to it waits in a queue
/// until the next poll, as an operating system's events do: <c>fake.KeyDown(Key.W)</c> reaches <see cref="DeviceEvent"/>s,
/// windows and labels when the Frame loop polls. Owned by the main thread, like any platform.
/// </para>
/// <para>
/// Windows start focused, 1280 by 720 at scale 1, on a 60 Hz SDR display of 1920 by 1080 with paper white 203 and peak
/// 1000 nits. Key labels start as a US layout: the names of <see cref="Key"/>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var platform = new FakePlatform();
/// using var host = TestHost.Start(builder => builder.UseClient(Menu.Map).UsePlatform(platform));
/// platform.KeyDown(Key.Enter);
/// host.RunFrame(TimeSpan.FromMilliseconds(16));
/// Assert.True(host.Client.Input.Pressed(Menu.Confirm));
/// </code>
/// </example>
public sealed class FakePlatform : IPlatform
{
    /// <summary>The display a new window is on, unless <see cref="NewWindowDisplay"/> names another.</summary>
    public static readonly DisplayInfo DefaultDisplay = new()
    {
        Id = 1, Size = new int2(1920, 1080), RefreshRate = 60, ContentScale = 1, PaperWhiteNits = 203, PeakNits = 1000,
    };

    private readonly List<Pending> _queue = [];
    private readonly List<FakeWindow> _windows = [];
    private readonly PadInfo[] _pads = new PadInfo[PlayerInput.MaxPads];
    private readonly string[] _labels = new string[128];
    private readonly Queue<PadInfo> _waitingPads = new();
    private bool _focusedOnce;
    private bool _disposed;

    /// <summary>Creates a fake with no windows and no gamepads.</summary>
    public FakePlatform()
    {
        for (var i = 0; i < _labels.Length; i++)
        {
            _labels[i] = ((Key)i).ToString();
        }
    }

    /// <inheritdoc/>
    public bool IsQuitRequested { get; private set; }

    /// <inheritdoc/>
    public PlatformChanges Changes { get; private set; }

    /// <inheritdoc/>
    public bool IsDeaf { get; set; }

    /// <inheritdoc/>
    /// <remarks>Always empty: a fake window has no Vulkan surface.</remarks>
    public IReadOnlyList<string> VulkanInstanceExtensions => [];

    /// <summary>The display the next windows open on: <see cref="DefaultDisplay"/> until a test sets another, such as one at 150 %.</summary>
    /// <remarks>
    /// Its scale sizes a <see cref="WindowOptions.IsScaledToDisplay"/> window as on Windows; the whole display is free, as
    /// a fake has no taskbar and no window borders. <see cref="ChangeDisplay"/> moves a window that is open.
    /// </remarks>
    public DisplayInfo NewWindowDisplay { get; set; } = DefaultDisplay;

    /// <summary>The windows open now, oldest first.</summary>
    public IReadOnlyList<IWindow> Windows => _windows;

    /// <inheritdoc/>
    public IWindow CreateWindow(WindowOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var window = new FakeWindow(this, options.SizeOn(NewWindowDisplay.ContentScale, NewWindowDisplay.Size), NewWindowDisplay);
        _windows.Add(window);
        return window;
    }

    /// <inheritdoc/>
    public string KeyLabel(Key key) => (uint)key < (uint)_labels.Length && key != Key.None
        ? _labels[(int)key]
        : throw new ArgumentOutOfRangeException(nameof(key), key, "Key.None and values outside Key have no label.");

    /// <inheritdoc/>
    public PadInfo Pad(int pad)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)pad, (uint)PlayerInput.MaxPads, nameof(pad));
        return _pads[pad];
    }

    /// <summary>Presses a key, or repeats it when <paramref name="repeat"/> is set, as the operating system's key repeat does.</summary>
    public void KeyDown(Key key, bool repeat = false) => Enqueue(PendingKind.Device, repeat ? default : DeviceEvent.KeyDown(key), skip: repeat);

    /// <summary>Releases a key.</summary>
    public void KeyUp(Key key) => Enqueue(PendingKind.Device, DeviceEvent.KeyUp(key));

    /// <summary>Presses or releases a mouse button.</summary>
    public void MouseButton(MouseButton button, bool down) =>
        Enqueue(PendingKind.Device, down ? DeviceEvent.MouseButtonDown(button) : DeviceEvent.MouseButtonUp(button));

    /// <summary>Moves the mouse to <paramref name="position"/> over <paramref name="window"/>, in window coordinates.</summary>
    public void MoveMouse(IWindow window, float2 position) =>
        _queue.Add(new Pending(PendingKind.MouseMove, default, Window(window), Vector: position));

    /// <summary>Moves the mouse by <paramref name="delta"/> while <paramref name="window"/> holds it
    /// (<see cref="IWindow.IsMouseHeld"/>): its position stays.</summary>
    public void MoveHeldMouse(IWindow window, float2 delta) =>
        _queue.Add(new Pending(PendingKind.HeldMouseMove, default, Window(window), Vector: delta));

    /// <summary>Turns the wheel by <paramref name="notches"/>: y away from the player, x to the right.</summary>
    public void Wheel(float2 notches) => Enqueue(PendingKind.Device, DeviceEvent.WheelScrolled(notches));

    /// <summary>Connects a gamepad; the next poll gives it the lowest free number, or once one frees if all are taken.</summary>
    public void ConnectPad(PadType type, ushort vendorId = 0, ushort productId = 0) =>
        _queue.Add(new Pending(PendingKind.PadAdded, default, null, Info: new PadInfo(true, type, vendorId, productId)));

    /// <summary>Disconnects gamepad <paramref name="pad"/>.</summary>
    public void DisconnectPad(int pad) => _queue.Add(new Pending(PendingKind.PadRemoved, default, null, Pad: pad));

    /// <summary>Presses or releases a button of gamepad <paramref name="pad"/>.</summary>
    public void PadButton(int pad, PadButton button, bool down) =>
        Enqueue(PendingKind.Device, down ? DeviceEvent.PadButtonDown(pad, button) : DeviceEvent.PadButtonUp(pad, button));

    /// <summary>Moves a stick of gamepad <paramref name="pad"/> to <paramref name="position"/>: x right, y up, each in -1..1.</summary>
    public void MoveStick(int pad, PadStick stick, float2 position) =>
        Enqueue(PendingKind.Device, DeviceEvent.PadStickMoved(pad, stick, position));

    /// <summary>Pulls a trigger of gamepad <paramref name="pad"/> to <paramref name="value"/>, from 0 at rest to 1.</summary>
    public void PullTrigger(int pad, PadAxis trigger, float value) =>
        Enqueue(PendingKind.Device, DeviceEvent.PadTriggerMoved(pad, trigger, value));

    /// <summary>Types <paramref name="text"/> into <paramref name="window"/>; it arrives only while the window's text input is on.</summary>
    public void Type(IWindow window, string text) =>
        _queue.Add(new Pending(PendingKind.Text, default, Window(window), Text: text));

    /// <summary>Gives <paramref name="window"/> keyboard focus, or takes it away. The first focus gain also reports <see cref="PlatformChanges.KeyLabels"/>, as SDL3 does.</summary>
    public void Focus(IWindow window, bool focused) =>
        _queue.Add(new Pending(focused ? PendingKind.FocusGained : PendingKind.FocusLost, default, Window(window)));

    /// <summary>Resizes <paramref name="window"/>; <paramref name="pixelSize"/> defaults to <paramref name="size"/>.</summary>
    public void Resize(IWindow window, int2 size, int2? pixelSize = null) =>
        _queue.Add(new Pending(PendingKind.Resize, default, Window(window), Size: size, PixelSize: pixelSize ?? size));

    /// <summary>Moves <paramref name="window"/> to <paramref name="display"/>, or changes its display's scale or HDR state. A display equal to the current one changes nothing.</summary>
    public void ChangeDisplay(IWindow window, DisplayInfo display) =>
        _queue.Add(new Pending(PendingKind.Display, default, Window(window), Display: display));

    /// <summary>Minimises or restores <paramref name="window"/>.</summary>
    public void Minimize(IWindow window, bool minimized) =>
        _queue.Add(new Pending(PendingKind.Minimize, default, Window(window), Flag: minimized));

    /// <summary>Asks to close <paramref name="window"/>, as its close button does. Closing the last window also requests quit.</summary>
    public void RequestClose(IWindow window) => _queue.Add(new Pending(PendingKind.Close, default, Window(window)));

    /// <summary>Switches the keyboard layout: each listed key gets its new label, the others keep theirs.</summary>
    /// <example>
    /// <code>
    /// platform.ChangeLayout([(Key.Q, "A"), (Key.W, "Z"), (Key.A, "Q"), (Key.Z, "W")]);   // AZERTY
    /// </code>
    /// </example>
    public void ChangeLayout(params ReadOnlySpan<(Key Key, string Label)> labels)
    {
        var copy = labels.ToArray();
        _queue.Add(new Pending(PendingKind.Layout, default, null, Labels: copy));
    }

    /// <inheritdoc/>
    public void Poll(DeviceEventBuffer events)
    {
        ArgumentNullException.ThrowIfNull(events);
        ObjectDisposedException.ThrowIf(_disposed, this);
        Changes = PlatformChanges.None;
        foreach (var window in _windows)
        {
            window.BeginPoll();
        }

        foreach (var pending in _queue)
        {
            Apply(pending, events);
        }

        _queue.Clear();
    }

    /// <summary>Closes every window.</summary>
    public void Dispose()
    {
        _disposed = true;
        _windows.Clear();
    }

    // Not over a window that would hold the mouse but has no focus.
    private static void Report(FakeWindow window, float2 delta, DeviceEventBuffer events)
    {
        if (!window.IsMouseHeld || window.IsFocused)
        {
            events.Add(DeviceEvent.MouseMoved(delta));
        }
    }

    private void Apply(in Pending pending, DeviceEventBuffer events)
    {
        var window = pending.Window;
        switch (pending.Kind)
        {
            case PendingKind.Device or PendingKind.MouseMove or PendingKind.HeldMouseMove or PendingKind.PadAdded
                or PendingKind.PadRemoved or PendingKind.Text or PendingKind.FocusLost when IsDeaf:
                break;
            case PendingKind.Device when !pending.Skip:
                events.Add(pending.Event);
                break;
            case PendingKind.MouseMove:
                var delta = window!.HasMouse ? pending.Vector - window.MousePosition : default;
                window.MousePosition = pending.Vector;
                window.HasMouse = true;
                Report(window, delta, events);
                break;
            case PendingKind.HeldMouseMove:
                window!.HasMouse = true;
                Report(window, pending.Vector, events);
                break;
            case PendingKind.PadAdded:
                _waitingPads.Enqueue(pending.Info);
                AdoptWaitingPads();
                break;
            case PendingKind.PadRemoved when _pads[pending.Pad].IsConnected:
                _pads[pending.Pad] = default;
                events.Add(DeviceEvent.PadDisconnected(pending.Pad));
                Changes |= PlatformChanges.Pads;
                AdoptWaitingPads();
                break;
            case PendingKind.Text when window!.IsTextInputActive:
                window.AppendText(pending.Text!);
                break;
            case PendingKind.FocusGained:
                if (!_focusedOnce)
                {
                    // As on systems that install the keymap only with the first keyboard focus.
                    _focusedOnce = true;
                    Changes |= PlatformChanges.KeyLabels;
                }

                if (!window!.IsFocused)
                {
                    window.IsFocused = true;
                    window.Changes |= WindowChanges.FocusGained;
                }

                break;
            case PendingKind.FocusLost when window!.IsFocused:
                window.IsFocused = false;
                window.Changes |= WindowChanges.FocusLost;
                events.Add(DeviceEvent.FocusLost());
                break;
            case PendingKind.Resize:
                window!.Size = pending.Size;
                window.PixelSize = pending.PixelSize;
                window.Changes |= WindowChanges.Resized;
                break;
            case PendingKind.Display when window!.Display != pending.Display:
                window.Display = pending.Display;
                window.Changes |= WindowChanges.DisplayChanged;
                break;
            case PendingKind.Minimize when window!.IsMinimized != pending.Flag:
                window.IsMinimized = pending.Flag;
                window.Changes |= WindowChanges.MinimizedChanged;
                break;
            case PendingKind.Close:
                window!.Changes |= WindowChanges.CloseRequested;
                IsQuitRequested |= _windows.Count == 1;
                break;
            case PendingKind.Layout:
                foreach (var (key, label) in pending.Labels!)
                {
                    _labels[(int)key] = label;
                }

                Changes |= PlatformChanges.KeyLabels;
                break;
        }
    }

    private void AdoptWaitingPads()
    {
        for (var pad = 0; pad < _pads.Length && _waitingPads.Count > 0; pad++)
        {
            if (!_pads[pad].IsConnected)
            {
                _pads[pad] = _waitingPads.Dequeue();
                Changes |= PlatformChanges.Pads;
            }
        }
    }

    private void Enqueue(PendingKind kind, in DeviceEvent deviceEvent, bool skip = false) =>
        _queue.Add(new Pending(kind, deviceEvent, null, Skip: skip));

    private FakeWindow Window(IWindow window) => window is FakeWindow fake && fake.Owner == this && _windows.Contains(fake)
        ? fake
        : throw new ArgumentException("The window is not open on this FakePlatform. Use one from its CreateWindow.", nameof(window));

    private void Remove(FakeWindow window) => _windows.Remove(window);

    private enum PendingKind : byte
    {
        Device,
        MouseMove,
        HeldMouseMove,
        PadAdded,
        PadRemoved,
        Text,
        FocusGained,
        FocusLost,
        Resize,
        Display,
        Minimize,
        Close,
        Layout,
    }

    private readonly record struct Pending(
        PendingKind Kind,
        DeviceEvent Event,
        FakeWindow? Window,
        bool Skip = false,
        float2 Vector = default,
        PadInfo Info = default,
        int Pad = 0,
        string? Text = null,
        int2 Size = default,
        int2 PixelSize = default,
        DisplayInfo Display = default,
        bool Flag = false,
        (Key Key, string Label)[]? Labels = null);

    private sealed class FakeWindow(FakePlatform owner, int2 size, DisplayInfo display) : IWindow
    {
        private byte[] _text = new byte[64];
        private int _textLength;

        public FakePlatform Owner => owner;

        public int2 Size { get; set; } = size;

        public int2 PixelSize { get; set; } = size;

        public float DisplayScale => Display.ContentScale;

        public bool IsFocused { get => field || owner.IsDeaf; set; } = true;

        public bool IsMinimized { get; set; }

        public DisplayInfo Display { get; set; } = display;

        public WindowChanges Changes { get; set; }

        public float2 MousePosition { get; set; }

        public bool HasMouse { get; set; }

        public bool IsCursorVisible { get; set; } = true;

        public bool IsMouseHeld { get; set; }

        public bool IsTextInputActive { get; private set; }

        public TextInputArea TextInputArea { get; private set; }

        public ReadOnlySpan<byte> Text => _text.AsSpan(0, _textLength);

        public void StartTextInput(in TextInputArea area)
        {
            IsTextInputActive = true;
            TextInputArea = area;
        }

        public void StopTextInput() => IsTextInputActive = false;

        public nint CreateVulkanSurface(nint instance) => throw new NotSupportedException(
            "A FakePlatform window has no Vulkan surface. Tests that render use the SDL3 platform and carry the Gpu trait.");

        public void BeginPoll()
        {
            Changes = WindowChanges.None;
            _textLength = 0;
        }

        public void AppendText(string text)
        {
            var count = Encoding.UTF8.GetByteCount(text);
            if (_textLength + count > _text.Length)
            {
                Array.Resize(ref _text, Math.Max(_text.Length * 2, _textLength + count));
            }

            _textLength += Encoding.UTF8.GetBytes(text, _text.AsSpan(_textLength));
        }

        public void Dispose() => owner.Remove(this);
    }
}
