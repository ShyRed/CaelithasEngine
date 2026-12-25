using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;

namespace CaelithasEngine.Core.Logging;

/// <summary>What a run is, for the top of its log and its Crash Report: versions, the computer and which flags it was started with.</summary>
/// <remarks>Nothing about the person: no user name, computer name or path, and no value of an argument, which may be a password.</remarks>
internal static class RunFacts
{
    public static IEnumerable<(string Name, string Value)> Read(string program, IReadOnlyList<string> args, DateTimeOffset started)
    {
        // The build puts the game's version in its runtime configuration (CaelithasEngine.Core.targets).
        var version = AppContext.GetData("CaelithasEngine.GameVersion") as string;
        yield return ("Game", string.IsNullOrEmpty(version) ? program : $"{program} {ShortCommit(version)}");
        yield return ("Engine", $"CaelithasEngine {ShortCommit(EngineVersion.Text)}");
        yield return ("Started", started.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
        yield return ("Runtime", $"{RuntimeInformation.FrameworkDescription}, {(JitInfo.GetCompiledMethodCount() > 0 ? "JIT" : "NativeAOT")}, {RuntimeInformation.RuntimeIdentifier}");
        yield return ("System", RuntimeInformation.OSDescription);
        yield return ("CPU", string.Create(CultureInfo.InvariantCulture, $"{CpuName()}, {Environment.ProcessorCount} logical cores"));
        yield return ("Memory", string.Create(CultureInfo.InvariantCulture, $"{GC.GetGCMemoryInfo().TotalAvailableMemoryBytes >> 20} MiB"));
        yield return ("Flags", Flags(args));
        if (OperatingSystem.IsWindows() && WindowsFaults.AreOff)
        {
            // Says why a Crash Report then has no word from Windows.
            yield return ("Windows' crash reports", "off for this process, by what started it");
        }
    }

    // A version such as 1.2.0+45e576f2bb62: twelve digits of the commit are enough to find it.
    private static string ShortCommit(string version)
    {
        var end = version.IndexOf('+', StringComparison.Ordinal) + 13;
        return end < 13 || end >= version.Length ? version : version[..end];
    }

    // The names of the flags alone.
    private static string Flags(IReadOnlyList<string> args)
    {
        var text = new StringBuilder();
        foreach (var arg in args)
        {
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            var end = arg.IndexOf('=', StringComparison.Ordinal);
            text.Append(text.Length == 0 ? "" : " ").Append(end < 0 ? arg : arg[..end]);
        }

        return text.Length == 0 ? "none" : text.ToString();
    }

    // The brand string the CPU itself gives, on every OS alike.
    private static string CpuName()
    {
        const int First = unchecked((int)0x8000_0002);
        if (!X86Base.IsSupported || (uint)X86Base.CpuId(unchecked((int)0x8000_0000), 0).Eax < 0x8000_0004)
        {
            return RuntimeInformation.ProcessArchitecture.ToString();
        }

        Span<int> brand = stackalloc int[12];
        for (var i = 0; i < 3; i++)
        {
            (brand[i * 4], brand[(i * 4) + 1], brand[(i * 4) + 2], brand[(i * 4) + 3]) = X86Base.CpuId(First + i, 0);
        }

        return Encoding.ASCII.GetString(MemoryMarshal.AsBytes(brand)).TrimEnd('\0').Trim();
    }
}
