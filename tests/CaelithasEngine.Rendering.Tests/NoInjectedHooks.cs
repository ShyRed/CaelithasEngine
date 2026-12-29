using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CaelithasEngine.Rendering.Tests;

// Keeps libraries that other programs inject through window hooks out of this process, before a test opens a window
// (docs/design/gpu-workarounds.md, #429). RTSS, the overlay that comes with MSI Afterburner, crashes a process whose second
// renderer has ended while its windows have no focus, and these tests start such renderers. It concerns this process alone
// and can't be taken back. The other test projects and the sample run as beside a player's overlay.
internal static partial class NoInjectedHooks
{
    private const int ExtensionPointDisablePolicy = 6;

    [ModuleInitializer]
    internal static void Refuse()
    {
        if (OperatingSystem.IsWindows())
        {
            // PROCESS_MITIGATION_EXTENSION_POINT_DISABLE_POLICY: its first bit is DisableExtensionPoints. Refused, the tests run as before.
            uint policy = 1;
            _ = SetProcessMitigationPolicy(ExtensionPointDisablePolicy, in policy, sizeof(uint));
        }
    }

    [LibraryImport("kernel32", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessMitigationPolicy(int policy, in uint buffer, nuint length);
}
