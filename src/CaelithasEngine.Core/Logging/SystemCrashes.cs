using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace CaelithasEngine.Core.Logging;

/// <summary>What the operating system itself noted about programs that crashed: its reports, and where it keeps memory snapshots.</summary>
/// <param name="Read">Reads the reports this user may see. It may throw anything, and is asked off the main thread.</param>
/// <param name="DumpFolder">Where snapshots named <c>Game.exe.1234.dmp</c> are, if the computer keeps any.</param>
internal sealed record SystemCrashes(Func<CancellationToken, List<SystemFault>> Read, string DumpFolder)
{
    // Linux has no such place on every distribution (docs/design/run-logs.md).
    public static SystemCrashes? Current { get; } = OperatingSystem.IsWindows()
        ? new SystemCrashes(WindowsFaults.Read, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrashDumps"))
        : null;

    /// <summary>
    /// The one fault that can only be this run's: of the same program and build, after the run was last seen, and before
    /// <paramref name="now"/>. Null when none or several fit, or when it could be that of one of the <paramref name="others"/>.
    /// </summary>
    public static SystemFault? Match(in RunTrace run, List<RunTrace> others, List<SystemFault> faults, DateTimeOffset now)
    {
        SystemFault? found = null;
        foreach (var fault in faults)
        {
            if (!Fits(run, fault, now) || found?.Id == fault.Id)
            {
                continue;
            }

            if (found is not null)
            {
                return null;
            }

            found = fault;
        }

        if (found is { } one)
        {
            foreach (var other in others)
            {
                if (Fits(other, one, now))
                {
                    return null;
                }
            }
        }

        return found;
    }

    /// <summary>The snapshot the system kept of this run, or null. The process id in its name says whose it is.</summary>
    public FileInfo? Dump(in RunTrace run)
    {
        var file = new FileInfo(Path.Combine(DumpFolder, string.Create(CultureInfo.InvariantCulture, $"{run.Program}.{run.ProcessId}.dmp")));
        return file.Exists && file.LastWriteTimeUtc >= run.LastSeen ? file : null;
    }

    private static bool Fits(in RunTrace run, in SystemFault fault, DateTimeOffset now) =>
        fault.At >= run.LastSeen && fault.At <= now && fault.Built == run.Built
        && string.Equals(fault.Program, run.Program, StringComparison.OrdinalIgnoreCase);
}

/// <summary>One crash as the operating system reported it.</summary>
/// <param name="Id">The report's own id.</param>
/// <param name="At">When it was made.</param>
/// <param name="Program">The program's file name.</param>
/// <param name="Built">The link time stamp in the program's header.</param>
/// <param name="Module">The file name of the library or program the fault was in.</param>
/// <param name="Version">That module's version.</param>
/// <param name="Code">The exception code, in hexadecimal.</param>
/// <param name="Offset">Where in the module, in hexadecimal.</param>
internal readonly record struct SystemFault(
    Guid Id, DateTimeOffset At, string Program, uint Built, string Module, string Version, string Code, string Offset);

/// <summary>What tells a dead run's crash from others: its program's file name and link time stamp, its process id, and when it last wrote its log.</summary>
internal readonly record struct RunTrace(string Program, uint Built, int ProcessId, DateTimeOffset LastSeen)
{
    /// <summary>The link time stamp of the running program, as Windows' reports give it; 0 on other systems.</summary>
    public static unsafe uint BuiltNow()
    {
        if (!OperatingSystem.IsWindows())
        {
            return 0;
        }

        // The loaded program starts with its own header: at 60 where the PE header is, and 8 bytes into that the stamp.
        var image = (byte*)NativeLibrary.GetMainProgramHandle();
        return *(uint*)(image + *(int*)(image + 60) + 8);
    }
}

/// <summary>Reads the crash reports Windows Error Reporting keeps, through its own functions. Windows 10 1703 and later; no rights needed.</summary>
/// <remarks>
/// <c>wer.dll</c> is bound at the first call, under NativeAOT too, so a Windows without these functions throws here and
/// nowhere else.
/// </remarks>
[SupportedOSPlatform("windows")]
internal static unsafe partial class WindowsFaults
{
    private const int MachineArchive = 2;
    private const int MachineQueue = 3;
    private const int NameChars = 129;
    private const int ParameterChars = NameChars + 260;
    private const uint NoFaultReports = 2;

    /// <summary>Whether what started this process switched Windows' crash reports off for it (<c>SEM_NOGPFAULTERRORBOX</c>, which a process inherits).</summary>
    public static bool AreOff => (GetErrorMode() & NoFaultReports) != 0;

    /// <summary>Every fault of a program in the store, in no order.</summary>
    /// <exception cref="IOException">The store could not be read to its end, so it can't be said what is not in it.</exception>
    public static List<SystemFault> Read(CancellationToken limit)
    {
        var faults = new List<SystemFault>();

        // The queue first: a report that moves to the archive meanwhile is then seen twice, not missed.
        Read(MachineQueue, faults, limit);
        Read(MachineArchive, faults, limit);
        return faults;
    }

    private static void Read(int kind, List<SystemFault> faults, CancellationToken limit)
    {
        Check(WerStoreOpen(kind, out var store));
        var data = (Metadata*)NativeMemory.Alloc((nuint)sizeof(Metadata));
        try
        {
            char* key;
            for (Check(WerStoreGetFirstReportKey(store, &key)); key != null; Check(WerStoreGetNextReportKey(store, &key)))
            {
                limit.ThrowIfCancellationRequested();
                new Span<byte>(data, sizeof(Metadata)).Clear();

                // Reports of other users say no; they are not ours.
                if (WerStoreQueryReportMetadataV2(store, key, data) == 0 && Fault(data) is { } fault)
                {
                    faults.Add(fault);
                }
            }
        }
        finally
        {
            NativeMemory.Free(data);
            WerStoreClose(store);
        }
    }

    // By place, since the names are words of the system's language.
    private static SystemFault? Fault(Metadata* data)
    {
        // BEX is a fault that data execution prevention or a stack check found; it swaps the last two.
        var (code, offset) = new string(data->EventName) switch
        {
            "APPCRASH" => (6, 7),
            "BEX64" or "BEX" => (7, 6),
            _ => (-1, -1),
        };
        return code < 0 || !uint.TryParse(Value(data, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var built)
            ? null
            : new SystemFault(
                data->ReportId, DateTimeOffset.FromFileTime(data->CreationTime), Value(data, 0), built, Value(data, 3), Value(data, 4),
                Value(data, code), Value(data, offset).TrimStart('0').PadLeft(1, '0'));
    }

    private static string Value(Metadata* data, int parameter) => new(data->Parameters + (parameter * ParameterChars) + NameChars);

    private static void Check(int result)
    {
        if (result < 0)
        {
            throw new IOException($"Windows' crash reports can't be read: 0x{result:x8}.");
        }
    }

    [LibraryImport("wer.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int WerStoreOpen(int kind, out nint store);

    [LibraryImport("wer.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int WerStoreGetFirstReportKey(nint store, char** key);

    [LibraryImport("wer.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int WerStoreGetNextReportKey(nint store, char** key);

    [LibraryImport("wer.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int WerStoreQueryReportMetadataV2(nint store, char* key, Metadata* data);

    [LibraryImport("wer.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void WerStoreClose(nint store);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetErrorMode();

    // WER_REPORT_METADATA_V2, with its WER_REPORT_SIGNATURE: ten pairs of a name and a value.
    [StructLayout(LayoutKind.Sequential)]
    private struct Metadata
    {
        public fixed char EventName[65];
        public fixed char Parameters[10 * ParameterChars];
        public Guid BucketId;
        public Guid ReportId;
        public long CreationTime;
        public ulong SizeInBytes;
        public fixed char CabId[260];
        public uint ReportStatus;
        public Guid IntegratorId;
        public uint NumberOfFiles;
        public uint SizeOfFileNames;
        public char* FileNames;
    }
}
