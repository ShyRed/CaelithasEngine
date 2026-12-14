using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CaelithasEngine.Platform.Sdl3;

// Paper white, peak and HDR state of the display holding a window, read from Windows itself (docs/design/hdr-output.md):
// DisplayConfig gives the SDR white level and the advanced colour mode, DXGI gives the peak luminance. SDL3 reads the
// same sources, but reports a headroom rather than nits. Called on display changes and focus gain, never per Frame.
[SupportedOSPlatform("windows")]
internal static unsafe partial class WindowsDisplay
{
    private const uint QdcOnlyActivePaths = 2;
    private const int GetSourceName = 1;
    private const int GetSdrWhiteLevel = 11;
    private const int GetAdvancedColorInfo2 = 15;
    private const int ActiveColorModeHdr = 2;
    private const int ColorSpaceG2084P2020 = 12;

    // Paths and modes that fit on the stack: 16 paths (72 bytes each) and 32 modes (64 bytes each), 3.2 KB in all.
    private const int MaxStackPaths = 16;
    private const int MaxStackModes = 32;

    public readonly record struct Facts(bool IsHdr, float PaperWhiteNits, float PeakNits);

    // False when the window has no monitor or Windows reports neither value.
    public static bool TryRead(nint hwnd, out Facts facts)
    {
        facts = default;
        var monitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST: the largest overlap */);
        var info = new MonitorInfoEx { Size = (uint)sizeof(MonitorInfoEx) };
        if (monitor == 0 || GetMonitorInfoW(monitor, &info) == 0)
        {
            return false;
        }

        var device = new ReadOnlySpan<char>(info.Device, 32);
        device = device[..Math.Max(0, device.IndexOf('\0'))];
        var (white, hdrMode) = ReadDisplayConfig(device);
        var (peak, colorSpace) = ReadDxgi(monitor);
        var isHdr = hdrMode ?? colorSpace == ColorSpaceG2084P2020;
        facts = new Facts(isHdr, white, peak);
        return white > 0 || peak > 0;
    }

    // The SDR white level in nits (0 if unknown), and whether the advanced colour mode is HDR (null if unknown).
    private static (float White, bool? Hdr) ReadDisplayConfig(ReadOnlySpan<char> device)
    {
        if (GetDisplayConfigBufferSizes(QdcOnlyActivePaths, out var pathCount, out var modeCount) != 0)
        {
            return (0, null);
        }

        // On the stack for any usual desktop: focus gain reads the display, and a Frame that regains focus must not
        // allocate. Only a topology too big for the stack falls back to the heap.
        var paths = pathCount <= MaxStackPaths ? stackalloc PathInfo[MaxStackPaths] : new PathInfo[pathCount];
        var modes = modeCount <= MaxStackModes ? stackalloc ModeInfo[MaxStackModes] : new ModeInfo[modeCount];
        paths.Clear();
        modes.Clear();
        fixed (PathInfo* p = paths)
        fixed (ModeInfo* m = modes)
        {
            if (QueryDisplayConfig(QdcOnlyActivePaths, ref pathCount, p, ref modeCount, m, 0) != 0)
            {
                return (0, null);
            }
        }

        for (var i = 0; i < pathCount; i++)
        {
            ref readonly var path = ref paths[i];
            var source = new SourceDeviceName { Header = Header(GetSourceName, sizeof(SourceDeviceName), path.SourceAdapterLow, path.SourceAdapterHigh, path.SourceId) };
            if (DisplayConfigGetDeviceInfo(&source.Header) != 0)
            {
                continue;
            }

            var name = new ReadOnlySpan<char>(source.GdiDeviceName, 32);
            name = name[..Math.Max(0, name.IndexOf('\0'))];
            if (!name.SequenceEqual(device))
            {
                continue;
            }

            // "SDRWhiteLevel: a multiplier of 80 nits, multiplied by 1000" (DISPLAYCONFIG_SDR_WHITE_LEVEL).
            var level = new SdrWhiteLevel { Header = Header(GetSdrWhiteLevel, sizeof(SdrWhiteLevel), path.TargetAdapterLow, path.TargetAdapterHigh, path.TargetId) };
            var white = DisplayConfigGetDeviceInfo(&level.Header) == 0 ? level.Value / 1000f * 80f : 0f;

            // Windows 11 24H2 reports the active colour mode. Before it, DXGI's colour space decides.
            var colour = new AdvancedColorInfo2 { Header = Header(GetAdvancedColorInfo2, sizeof(AdvancedColorInfo2), path.TargetAdapterLow, path.TargetAdapterHigh, path.TargetId) };
            return (white, DisplayConfigGetDeviceInfo(&colour.Header) == 0 ? colour.ActiveColorMode == ActiveColorModeHdr : null);
        }

        return (0, null);
    }

    // The peak luminance in nits (0 if unknown) and the DXGI colour space of the output showing the monitor.
    private static (float Peak, int ColorSpace) ReadDxgi(nint monitor)
    {
        var factoryId = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
        var output6Id = new Guid("068346e8-aaec-4b84-add7-137f513f77a1"); // IDXGIOutput6
        if (CreateDXGIFactory1(&factoryId, out var factory) != 0)
        {
            return (0, -1);
        }

        try
        {
            for (uint a = 0; ; a++)
            {
                nint adapter;
                if (Enumerate(factory, 12 /* IDXGIFactory1::EnumAdapters1 */, a, &adapter) != 0)
                {
                    return (0, -1);
                }

                try
                {
                    for (uint o = 0; ; o++)
                    {
                        nint output;
                        if (Enumerate(adapter, 7 /* IDXGIAdapter::EnumOutputs */, o, &output) != 0)
                        {
                            break;
                        }

                        try
                        {
                            nint output6;
                            if (((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(output, 0))(output, &output6Id, &output6) != 0)
                            {
                                continue;
                            }

                            OutputDesc1 desc;
                            var result = ((delegate* unmanaged[Stdcall]<nint, OutputDesc1*, int>)Slot(output6, 27 /* IDXGIOutput6::GetDesc1 */))(output6, &desc);
                            Release(output6);
                            if (result == 0 && desc.Monitor == monitor)
                            {
                                return (desc.MaxLuminance, desc.ColorSpace);
                            }
                        }
                        finally
                        {
                            Release(output);
                        }
                    }
                }
                finally
                {
                    Release(adapter);
                }
            }
        }
        finally
        {
            Release(factory);
        }
    }

    private static int Enumerate(nint com, int slot, uint index, nint* result) =>
        ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(com, slot))(com, index, result);

    private static nint Slot(nint com, int slot) => (*(nint**)com)[slot];

    private static void Release(nint com) => ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(com, 2))(com);

    private static DeviceInfoHeader Header(int type, int size, uint adapterLow, int adapterHigh, uint id) =>
        new() { Type = type, Size = size, AdapterLow = adapterLow, AdapterHigh = adapterHigh, Id = id };

    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(Guid* riid, out nint factory);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint hwnd, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int GetMonitorInfoW(nint monitor, MonitorInfoEx* info);

    [LibraryImport("user32.dll")]
    private static partial int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [LibraryImport("user32.dll")]
    private static partial int QueryDisplayConfig(uint flags, ref uint pathCount, PathInfo* paths, ref uint modeCount, ModeInfo* modes, nint topology);

    [LibraryImport("user32.dll")]
    private static partial int DisplayConfigGetDeviceInfo(DeviceInfoHeader* packet);

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfoEx
    {
        public uint Size;
        public int MonitorLeft, MonitorTop, MonitorRight, MonitorBottom;
        public int WorkLeft, WorkTop, WorkRight, WorkBottom;
        public uint Flags;
        public fixed char Device[32];
    }

    // DISPLAYCONFIG_PATH_INFO: source info (20 bytes), target info (48 bytes), flags.
    [StructLayout(LayoutKind.Sequential)]
    private struct PathInfo
    {
        public uint SourceAdapterLow;
        public int SourceAdapterHigh;
        public uint SourceId, SourceModeIndex, SourceStatus;
        public uint TargetAdapterLow;
        public int TargetAdapterHigh;
        public uint TargetId, TargetModeIndex, OutputTechnology, Rotation, Scaling, RefreshNumerator, RefreshDenominator, ScanLineOrdering, TargetAvailable, TargetStatus;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct ModeInfo
    {
        public uint InfoType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoHeader
    {
        public int Type;
        public int Size;
        public uint AdapterLow;
        public int AdapterHigh;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SourceDeviceName
    {
        public DeviceInfoHeader Header;
        public fixed char GdiDeviceName[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SdrWhiteLevel
    {
        public DeviceInfoHeader Header;
        public uint Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdvancedColorInfo2
    {
        public DeviceInfoHeader Header;
        public uint Value, ColorEncoding, BitsPerColorChannel, ActiveColorMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OutputDesc1
    {
        public fixed char DeviceName[32];
        public int Left, Top, Right, Bottom;
        public int AttachedToDesktop;
        public int Rotation;
        public nint Monitor;
        public uint BitsPerColor;
        public int ColorSpace;
        public float RedX, RedY, GreenX, GreenY, BlueX, BlueY, WhiteX, WhiteY;
        public float MinLuminance, MaxLuminance, MaxFullFrameLuminance;
    }
}
