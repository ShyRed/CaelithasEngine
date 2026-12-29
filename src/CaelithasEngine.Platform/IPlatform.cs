using Brutal.Numerics;
using CaelithasEngine.Core.Actions;

namespace CaelithasEngine.Platform;

/// <summary>Windows, displays and input devices: the one seam between the engine and the operating system.</summary>
/// <remarks>
/// <para>
/// Two adapters fill it: SDL3 in games (<c>UsePlatform()</c>, ADR 0020) and <see cref="FakePlatform"/> in tests. Both
/// pass one contract suite. Everything runs on the main thread: create it there, and let the Frame loop call
/// <see cref="IDeviceEventSource.Poll"/> once per Frame.
/// </para>
/// <para>
/// A poll pumps the operating system's events. Keys, mouse buttons, motion, the wheel and gamepads become
/// <see cref="DeviceEvent"/>s in the order they happened: keys by physical position, OS key repeats dropped, sticks
/// with y up in -1..1, triggers in 0..1, gamepads numbered from 0 by the lowest free number. A window losing focus adds
/// <see cref="DeviceEvent.FocusLost"/>, which releases every held input, mouse buttons and pads included. Window and
/// display changes show in <see cref="IWindow.Changes"/>, typed text in <see cref="IWindow.Text"/>. Polling and
/// translating allocate nothing.
/// </para>
/// <para>
/// During a Scripted Run the platform is deaf (<see cref="IsDeaf"/>): whoever works at the machine changes nothing in it.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var window = game.Platform.CreateWindow(new WindowOptions { Title = "Caelithas" });
/// // Each Frame, after the Frame loop polled:
/// if ((window.Changes &amp; WindowChanges.Resized) != 0) swapchain.Resize(window.PixelSize);
/// var label = game.Platform.KeyLabel(Key.Q);              // "A" on AZERTY
/// </code>
/// </example>
public interface IPlatform : IDeviceEventSource, IDisposable
{
    /// <summary>Whether the operating system asked the app to quit, or its last window was closed, by the last poll.</summary>
    bool IsQuitRequested { get; }

    /// <summary>What changed outside any window during the last poll: key labels or gamepads.</summary>
    PlatformChanges Changes { get; }

    /// <summary>The Vulkan instance extensions a surface on this platform's windows needs, such as <c>VK_KHR_win32_surface</c>.</summary>
    /// <remarks>Empty when the platform has no Vulkan surfaces, as with <see cref="FakePlatform"/>. Rendering reads it once, at start.</remarks>
    IReadOnlyList<string> VulkanInstanceExtensions { get; }

    /// <summary>Whether the machine's devices are left out. False unless set.</summary>
    /// <remarks>
    /// <para>
    /// A deaf platform reports no key, mouse, wheel, text or gamepad input and no pads, its windows have no mouse over them,
    /// count as focused whatever has the focus, and never hold the mouse. So neither the cursor nor a click elsewhere
    /// changes what the app does. Windows still open, though without taking the focus and, on Windows, below all others. They close,
    /// resize and minimise as ever, and quit is still reported.
    /// </para>
    /// <para>
    /// <c>UsePlatform()</c> sets it at its start and again before the first poll, to <see cref="Core.Hosting.ScriptedRun.IsDeaf"/>. Set it only before
    /// the first poll: an input held by then would stay held.
    /// </para>
    /// </remarks>
    bool IsDeaf { get; set; }

    /// <summary>Opens a window. Its first <see cref="IWindow.Changes"/> come with the next poll.</summary>
    /// <exception cref="InvalidOperationException">The operating system refused; the message says why.</exception>
    IWindow CreateWindow(WindowOptions options);

    /// <summary>The label of the physical <paramref name="key"/> in the player's keyboard layout, such as "A" for <see cref="Key.Q"/> on AZERTY.</summary>
    /// <remarks>Never empty. Cached: allocates only after a layout change (<see cref="PlatformChanges.KeyLabels"/>).</remarks>
    string KeyLabel(Key key);

    /// <summary>What is known about gamepad <paramref name="pad"/>, numbered as in its <see cref="DeviceEvent"/>s.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pad"/> is not below <see cref="PlayerInput.MaxPads"/>.</exception>
    PadInfo Pad(int pad);
}

/// <summary>A window of the app: its sizes, its display, focus, the mouse over it and the text typed into it.</summary>
/// <remarks>
/// <see cref="Size"/> and <see cref="MousePosition"/> are in window coordinates: pixels on Windows and X11, points on
/// Wayland. <see cref="PixelSize"/> is what a swapchain needs, and <see cref="DisplayScale"/> is what UI scales by.
/// Values change only when the Frame loop polls. Dispose closes the window.
/// </remarks>
public interface IWindow : IDisposable
{
    /// <summary>The size of the drawing area in window coordinates.</summary>
    int2 Size { get; }

    /// <summary>The size of the drawing area in pixels, for the swapchain.</summary>
    int2 PixelSize { get; }

    /// <summary>How much larger than normal UI should be drawn on this window's display, such as 1.5 at 150 % scaling.</summary>
    float DisplayScale { get; }

    /// <summary>Whether this window has keyboard focus; always true while the platform is deaf (<see cref="IPlatform.IsDeaf"/>).</summary>
    bool IsFocused { get; }

    /// <summary>Whether this window is minimised, so there is nothing to draw.</summary>
    bool IsMinimized { get; }

    /// <summary>The display that holds most of this window.</summary>
    DisplayInfo Display { get; }

    /// <summary>What changed for this window during the last poll.</summary>
    WindowChanges Changes { get; }

    /// <summary>Where the mouse is over this window, in window coordinates; meaningful while <see cref="HasMouse"/>.</summary>
    float2 MousePosition { get; }

    /// <summary>Whether the mouse is over this window.</summary>
    bool HasMouse { get; }

    /// <summary>Whether the mouse cursor shows while it is over this window. The UI kit hides it while a pad or keys are in use.</summary>
    bool IsCursorVisible { get; set; }

    /// <summary>Whether this window holds the mouse, for looking around: no cursor shows, it stays where it is, and
    /// <see cref="DeviceEvent.MouseMoved"/> goes on without an edge to stop at. False at first.</summary>
    /// <remarks>
    /// It holds only while the window has focus: Alt+Tab gives the mouse back at once, and coming back holds it again. Motion over the
    /// window without focus is then not reported, so nothing turns meanwhile. The UI kit lets go of it while a Screen shows and
    /// holds it again after the last one, also if it was asked for meanwhile. To let go for good, do so while no Screen shows. While the
    /// platform is deaf (<see cref="IPlatform.IsDeaf"/>), as in a Scripted Run, the mouse stays free whatever this says.
    /// </remarks>
    bool IsMouseHeld { get; set; }

    /// <summary>Whether text input is on, from <see cref="StartTextInput"/> until <see cref="StopTextInput"/>.</summary>
    bool IsTextInputActive { get; }

    /// <summary>The text typed into this window during the last poll, as UTF-8, while text input was on.</summary>
    /// <remarks>Complete characters only: an input method's composition arrives once committed. Valid until the next poll.</remarks>
    ReadOnlySpan<byte> Text { get; }

    /// <summary>Turns text input on, or moves its area: the caret, so an input method's candidate window sits beside it.</summary>
    /// <remarks>Call it again when the caret moves. A text field that gets focus calls it and pushes <see cref="TextEntry.Map"/>.</remarks>
    void StartTextInput(in TextInputArea area);

    /// <summary>Turns text input off.</summary>
    void StopTextInput();

    /// <summary>Creates a Vulkan surface for this window on <paramref name="instance"/>, for its swapchain.</summary>
    /// <remarks>
    /// The instance must enable <see cref="IPlatform.VulkanInstanceExtensions"/>. The caller owns the surface and destroys it
    /// with <c>vkDestroySurfaceKHR</c> before it disposes the window. Rendering does this for the windows it draws.
    /// </remarks>
    /// <param name="instance">The <c>VkInstance</c> handle.</param>
    /// <returns>The <c>VkSurfaceKHR</c> handle.</returns>
    /// <exception cref="NotSupportedException">The platform has no Vulkan surfaces, as with <see cref="FakePlatform"/>.</exception>
    /// <exception cref="InvalidOperationException">The operating system refused; the message says why.</exception>
    nint CreateVulkanSurface(nint instance);
}

/// <summary>How to open a window.</summary>
public sealed record WindowOptions
{
    /// <summary>The title bar's text.</summary>
    public string Title { get; init; } = "";

    /// <summary>The drawing area's size in window coordinates. Defaults to 1280 by 720.</summary>
    public int2 Size { get; init; } = new(1280, 720);

    /// <summary>
    /// Whether <see cref="Size"/> is meant at 100 % display scale, so the window keeps its apparent size on a scaled
    /// display. Defaults to false: exactly <see cref="Size"/>.
    /// </summary>
    /// <remarks>
    /// It matters on Windows, where window coordinates are pixels: 1280 by 720 opens at 1920 by 1080 on a display at
    /// 150 %. A window that would not fit the display, less its taskbar and the window's borders, opens at the largest
    /// size of the same shape that does. It applies once, as the window opens. At 100 %, and on Linux, nothing changes.
    /// </remarks>
    public bool IsScaledToDisplay { get; init; }

    /// <summary>Whether the player can resize the window. Defaults to true.</summary>
    public bool IsResizable { get; init; } = true;

    /// <summary>Whether the window starts hidden, as tests and tools want. Defaults to false.</summary>
    public bool IsHidden { get; init; }

    // The size to open at on a display of this scale with this much room for the drawing area.
    internal int2 SizeOn(float scale, int2 room)
    {
        if (!IsScaledToDisplay || scale is <= 0 or 1)
        {
            return Size;
        }

        var factor = Math.Min(scale, Math.Min(room.X / (double)Size.X, room.Y / (double)Size.Y));
        return new int2(Pixels(Size.X * factor), Pixels(Size.Y * factor));

        static int Pixels(double length) => Math.Max(1, (int)Math.Round(length, MidpointRounding.AwayFromZero));
    }
}

/// <summary>What changed for a window during the last poll.</summary>
[Flags]
public enum WindowChanges
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary><see cref="IWindow.Size"/> or <see cref="IWindow.PixelSize"/> changed: resize the swapchain.</summary>
    Resized = 1,

    /// <summary><see cref="IWindow.Display"/> or <see cref="IWindow.DisplayScale"/> changed: the window moved to another display, or its scale, HDR state, paper white or peak changed.</summary>
    DisplayChanged = 2,

    /// <summary>The window got keyboard focus.</summary>
    FocusGained = 4,

    /// <summary>The window lost keyboard focus; held inputs were released.</summary>
    FocusLost = 8,

    /// <summary>The player asked to close the window.</summary>
    CloseRequested = 16,

    /// <summary>The window was minimised or restored: see <see cref="IWindow.IsMinimized"/>.</summary>
    MinimizedChanged = 32,
}

/// <summary>What changed outside any window during the last poll.</summary>
[Flags]
public enum PlatformChanges
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>The keyboard layout changed: <see cref="IPlatform.KeyLabel"/> gives new labels, so redraw keycap Glyphs.</summary>
    KeyLabels = 1,

    /// <summary>A gamepad connected or disconnected: see <see cref="IPlatform.Pad"/>.</summary>
    Pads = 2,
}

/// <summary>Where text is being typed: the caret's line, in window coordinates.</summary>
/// <param name="Position">The top-left corner of the text field's line.</param>
/// <param name="Size">The line's width and height.</param>
/// <param name="Cursor">The caret's offset from <paramref name="Position"/>'s x.</param>
public readonly record struct TextInputArea(int2 Position, int2 Size, int Cursor);

/// <summary>What a window's display is like: size, refresh rate, scale, and HDR state with paper white and peak.</summary>
/// <remarks>
/// On Windows, paper white is the SDR content brightness the player set (DisplayConfig), and peak the display's maximum
/// luminance (DXGI). Linux has no portable source, so both come from <see cref="PlatformSettings"/>, 203 and 1000 nits by
/// default. Re-read on display changes and on focus gain, because Windows sends no event when SDR brightness changes.
/// </remarks>
public readonly record struct DisplayInfo
{
    /// <summary>The operating system's number for the display; 0 when unknown.</summary>
    public uint Id { get; init; }

    /// <summary>The display mode's size in pixels.</summary>
    public int2 Size { get; init; }

    /// <summary>The refresh rate in hertz; 0 when unknown.</summary>
    public float RefreshRate { get; init; }

    /// <summary>The scale the player set for the display, such as 1.5 at 150 %.</summary>
    public float ContentScale { get; init; }

    /// <summary>Whether the display is in HDR mode. Rendering still decides from the swapchain's colour spaces.</summary>
    public bool IsHdr { get; init; }

    /// <summary>The brightness of SDR white and UI, in nits.</summary>
    public float PaperWhiteNits { get; init; }

    /// <summary>The brightest the display shows, in nits.</summary>
    public float PeakNits { get; init; }
}

/// <summary>What is known about a gamepad: whether it is connected, its type and its USB ids.</summary>
/// <param name="IsConnected">Whether a gamepad has this number now.</param>
/// <param name="Type">What kind of gamepad it is, for Glyphs; the real type even behind Steam Input.</param>
/// <param name="VendorId">The USB vendor id, or 0.</param>
/// <param name="ProductId">The USB product id, or 0.</param>
public readonly record struct PadInfo(bool IsConnected, PadType Type, ushort VendorId, ushort ProductId);

/// <summary>A kind of gamepad, as SDL3 identifies it from vendor and product ids.</summary>
public enum PadType : byte
{
    /// <summary>Not known; Glyphs use Xbox shapes.</summary>
    Unknown,

    /// <summary>A gamepad with a standard layout and no known type.</summary>
    Standard,

    /// <summary>An Xbox 360 pad.</summary>
    Xbox360,

    /// <summary>An Xbox One or Series pad.</summary>
    XboxOne,

    /// <summary>A DualShock 3.</summary>
    PS3,

    /// <summary>A DualShock 4.</summary>
    PS4,

    /// <summary>A DualSense.</summary>
    PS5,

    /// <summary>A Switch Pro Controller.</summary>
    SwitchPro,

    /// <summary>A left Joy-Con on its own.</summary>
    JoyConLeft,

    /// <summary>A right Joy-Con on its own.</summary>
    JoyConRight,

    /// <summary>Two Joy-Cons used as one pad.</summary>
    JoyConPair,

    /// <summary>A GameCube controller.</summary>
    GameCube,
}
