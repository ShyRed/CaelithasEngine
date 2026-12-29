using Brutal.Numerics;
using Brutal.SdlApi;

namespace CaelithasEngine.Platform.Sdl3;

// One SDL3 window. Sizes come from SDL's resize events; the display is re-read once per poll when an event marked it stale.
internal sealed unsafe class SdlPlatformWindow : IWindow
{
    private readonly SdlPlatform _owner;
    private readonly SdlWindow _handle;
    private readonly PlatformSettings _settings;
    private byte[] _text = new byte[64];
    private int _textLength;
    private bool _displayStale = true;
    private bool _disposed;
    private bool _cursorVisible = true;
    private bool _mouseHeld;

    public SdlPlatformWindow(SdlPlatform owner, SdlWindow handle, PlatformSettings settings)
    {
        _owner = owner;
        _handle = handle;
        _settings = settings;
        Id = Sdl.Video.GetWindowID(handle);
        Sdl.Video.GetWindowSize(handle, out var width, out var height);
        Size = new int2(width, height);
        Sdl.Video.GetWindowSizeInPixels(handle, out width, out height);
        PixelSize = new int2(width, height);
        var flags = Sdl.Video.GetWindowFlags(handle);
        IsFocused = (flags & SdlWindowFlags.InputFocus) != 0;
        IsMinimized = (flags & SdlWindowFlags.Minimized) != 0;
        ReadDisplay();
    }

    public uint Id { get; }

    // The HWND; 0 on other systems.
    internal nint WindowsHandle => (nint)Sdl.PInvoke.GetPointerProperty(Sdl.Video.GetWindowProperties(_handle), Sdl.Constants.PropWindowWin32HwndPointer, null);

    public int2 Size { get; private set; }

    public int2 PixelSize { get; private set; }

    public float DisplayScale { get; private set; } = 1;

    public bool IsFocused { get => field || _owner.IsDeaf; private set; }

    public bool IsMinimized { get; private set; }

    public DisplayInfo Display { get; private set; }

    public WindowChanges Changes { get; private set; }

    public float2 MousePosition { get; private set; }

    public bool HasMouse { get; private set; }

    // SDL3 shows or hides the cursor for the whole app; the engine has one main window.
    public bool IsCursorVisible
    {
        get => _cursorVisible;
        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (value == _cursorVisible)
            {
                return;
            }

            _cursorVisible = value;
            if (value)
            {
                Sdl.Mouse.ShowCursor();
            }
            else
            {
                Sdl.Mouse.HideCursor();
            }
        }
    }

    // SDL3's relative mode: it hides the cursor by itself, and rests while the window has no focus.
    public bool IsMouseHeld
    {
        get => _mouseHeld;
        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (value != _mouseHeld)
            {
                _mouseHeld = value;
                HoldMouse();
            }
        }
    }

    public bool IsTextInputActive { get; private set; }

    public ReadOnlySpan<byte> Text => _text.AsSpan(0, _textLength);

    public void StartTextInput(in TextInputArea area)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var rect = new SdlRect { x = area.Position.X, y = area.Position.Y, w = area.Size.X, h = area.Size.Y };
        Sdl.PInvoke.SetTextInputArea(_handle, &rect, area.Cursor);
        if (!IsTextInputActive)
        {
            IsTextInputActive = true;
            Sdl.PInvoke.StartTextInput(_handle);
        }
    }

    public void StopTextInput()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsTextInputActive)
        {
            IsTextInputActive = false;
            Sdl.PInvoke.StopTextInput(_handle);
        }
    }

    public nint CreateVulkanSurface(nint instance)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        try
        {
            return Sdl.Vulkan.CreateSurface(_handle, instance);
        }
        catch (SdlException exception)
        {
            throw new InvalidOperationException($"SDL3 could not create a Vulkan surface for the window ({exception.Message}).", exception);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _owner.Remove(this);
        Sdl.Video.DestroyWindow(_handle);
    }

    // Never while the platform is deaf: it would take the mouse of whoever works at the machine.
    internal void HoldMouse() => Sdl.Mouse.SetWindowRelativeMouseMode(_handle, _mouseHeld && !_owner.IsDeaf);

    internal void BeginPoll()
    {
        Changes = WindowChanges.None;
        _textLength = 0;
    }

    internal void EndPoll()
    {
        if (_displayStale)
        {
            var before = (Display, DisplayScale);
            ReadDisplay();
            if ((Display, DisplayScale) != before)
            {
                Changes |= WindowChanges.DisplayChanged;
            }
        }
    }

    internal void DisplayStale() => _displayStale = true;

    internal void MouseMoved(float2 position)
    {
        MousePosition = position;
        HasMouse = true;
    }

    // Copies the UTF-8 text of one SDL text event, while text input is on. SDL may still send text just after a stop.
    internal void AppendText(byte* text)
    {
        if (!IsTextInputActive || text == null)
        {
            return;
        }

        var bytes = new ReadOnlySpan<byte>(text, int.MaxValue);
        bytes = bytes[..bytes.IndexOf((byte)0)];
        if (_textLength + bytes.Length > _text.Length)
        {
            Array.Resize(ref _text, Math.Max(_text.Length * 2, _textLength + bytes.Length));
        }

        bytes.CopyTo(_text.AsSpan(_textLength));
        _textLength += bytes.Length;
    }

    // Applies one window event; returns whether it changed the window's state.
    internal bool Apply(in SdlWindowEvent e)
    {
        switch (e.type)
        {
            case SdlEventType.WindowResized:
                Size = new int2(e.data1, e.data2);
                Changes |= WindowChanges.Resized;
                return true;
            case SdlEventType.WindowPixelSizeChanged:
                PixelSize = new int2(e.data1, e.data2);
                Changes |= WindowChanges.Resized;
                return true;
            case SdlEventType.WindowFocusGained when !IsFocused:
                IsFocused = true;
                Changes |= WindowChanges.FocusGained;

                // Windows sends no event when the SDR brightness slider moves; SDL re-reads on focus gain too.
                _displayStale = true;
                return true;
            case SdlEventType.WindowFocusLost when IsFocused:
                IsFocused = false;
                Changes |= WindowChanges.FocusLost;
                return true;
            case SdlEventType.WindowCloseRequested:
                Changes |= WindowChanges.CloseRequested;
                return true;
            case SdlEventType.WindowMinimized when !IsMinimized:
            case SdlEventType.WindowRestored or SdlEventType.WindowMaximized when IsMinimized:
                IsMinimized = e.type == SdlEventType.WindowMinimized;
                Changes |= WindowChanges.MinimizedChanged;
                return true;
            case SdlEventType.WindowMouseLeave:
                HasMouse = false;
                return true;
            case SdlEventType.WindowDisplayChanged or SdlEventType.WindowDisplayScaleChanged or SdlEventType.WindowHdrStateChanged:
                _displayStale = true;
                return true;
            default:
                return false;
        }
    }

    // Reads the display holding the window after a display, scale, HDR or focus change. Allocates nothing: focus comes
    // and goes while a game runs, and the Frame that regains it is a hot path like any other.
    private void ReadDisplay()
    {
        _displayStale = false;
        DisplayScale = Sdl.Video.GetWindowDisplayScale(_handle) is > 0 and var scale ? scale : 1;
        var id = Sdl.Video.GetDisplayForWindow(_handle);
        var mode = id == 0 ? null : Sdl.PInvoke.GetCurrentDisplayMode(id);
        var isHdr = Sdl.PInvoke.GetBooleanProperty(Sdl.Video.GetWindowProperties(_handle), Sdl.Constants.PropWindowHdrEnabledBoolean, 0) != 0;
        var paperWhite = _settings.DefaultPaperWhiteNits;
        var peak = _settings.DefaultPeakNits;
        if (OperatingSystem.IsWindows())
        {
            var hwnd = WindowsHandle;
            if (hwnd != 0 && WindowsDisplay.TryRead(hwnd, out var facts))
            {
                isHdr = facts.IsHdr;
                paperWhite = facts.PaperWhiteNits > 0 ? facts.PaperWhiteNits : paperWhite;
                peak = facts.PeakNits > 0 ? facts.PeakNits : peak;
            }
        }

        Display = new DisplayInfo
        {
            Id = id,
            Size = mode == null ? default : new int2(mode->w, mode->h),
            RefreshRate = mode == null ? 0 : mode->refresh_rate,
            ContentScale = id == 0 ? 1 : Sdl.Video.GetDisplayContentScale(id),
            IsHdr = isHdr,
            PaperWhiteNits = paperWhite,
            PeakNits = Math.Max(peak, paperWhite),
        };
    }
}
