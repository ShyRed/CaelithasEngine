using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CaelithasEngine.Platform.Sdl3;

// Where a window lies among the others. SDL3 raises windows but has no call that lowers one.
[SupportedOSPlatform("windows")]
internal static partial class WindowsStacking
{
    // Puts the window below every other, just above the desktop, without moving, sizing or activating it.
    public static void PutLast(nint hwnd)
    {
        const nint Bottom = 1;             // HWND_BOTTOM
        const uint InPlaceInactive = 0x13; // SWP_NOSIZE, SWP_NOMOVE, SWP_NOACTIVATE
        _ = SetWindowPos(hwnd, Bottom, 0, 0, 0, 0, InPlaceInactive);
    }

    [LibraryImport("user32.dll")]
    private static partial int SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);
}
