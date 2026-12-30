using System.Globalization;
using System.Text.RegularExpressions;

namespace CaelithasEngine.Rendering.Tests.Devices;

/// <summary>Finds in AMD's machine code (RDNA) what its shader compiler is known to do wrong with a device address (docs/design/gpu-workarounds.md).</summary>
/// <remarks>
/// It knows two faults, both seen in the read of a row whose address is a pointer, a number and an offset:
/// <list type="bullet">
/// <item>The pointer is left out: the address has a plain 0 for its high half, so the GPU reads near address 0 and the device is lost.</item>
/// <item>Another pointer's low half is added to it, without that pointer's high half: it reads somewhere else.</item>
/// </list>
/// Nothing found is no proof that a shader is right: a fault of another kind stays unseen.
/// </remarks>
internal static partial class AmdMachineCode
{
    /// <summary>The faults in one stage's machine code, each with the line it is on.</summary>
    public static List<string> Faults(string text)
    {
        var found = new List<string>();
        var lines = text.Split('\n').Select(line => line.Split(';')[0].Trim()).ToArray();

        // Vector registers that hold 0, and scalar ones that hold the low half of a pointer read from memory.
        var zeros = new HashSet<int>();
        var pointers = new HashSet<int>();
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.EndsWith(':'))
            {
                // Reached from elsewhere too, where they may hold something else.
                zeros.Clear();
                continue;
            }

            if (Access().Match(line) is { Success: true } access && zeros.Contains(Number(access, "high")))
            {
                found.Add($"{i + 1}: {line} reads near address 0, as the pointer was left out");
            }

            if (Sum().Match(line) is { Success: true } sum && pointers.Contains(Number(sum, "low")) && !CarriesHighHalf(lines, i, Number(sum, "low") + 1))
            {
                found.Add($"{i + 1}: {line} adds half of another pointer");
            }

            // Such a half with an offset added, and no carry into its high half, is still only a half.
            var moved = Moved().Match(line);
            var isHalf = moved.Success && pointers.Contains(Number(moved, "low")) && !lines.Skip(i + 1).Take(2).Any(next => next.StartsWith("s_addc_u32", StringComparison.Ordinal));
            foreach (Match written in Written().Matches(line))
            {
                var (first, last) = (Number(written, "first"), written.Groups["last"].Success ? Number(written, "last") : Number(written, "first"));
                var held = written.Groups["kind"].Value == "v" ? zeros : pointers;
                for (var register = first; register <= last; register++)
                {
                    held.Remove(register);
                    if (held == pointers)
                    {
                        held.Remove(register - 1);
                    }
                }
            }

            if (Zero().Match(line) is { Success: true } zero)
            {
                zeros.Add(Number(zero, "to"));
            }
            else if (Pointer().Match(line) is { Success: true } pointer)
            {
                pointers.Add(Number(pointer, "low"));
            }
            else if (isHalf)
            {
                pointers.Add(Number(moved, "to"));
            }
        }

        return found;
    }

    // A 64-bit sum is two: the high halves are added with the carry of the low ones within the next lines.
    private static bool CarriesHighHalf(string[] lines, int at, int high) =>
        lines.Skip(at + 1).Take(3).Any(line => line.StartsWith("v_add_co_ci_u32", StringComparison.Ordinal) && Regex.IsMatch(line, $@"\bs{high}\b"));

    private static int Number(Match match, string group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^global_\w+ (?:v\[\d+:\d+\], |v\d+, )?v\[\d+:(?<high>\d+)\](?:, v\[\d+:\d+\]|, v\d+)?, off\b")]
    private static partial Regex Access();

    [GeneratedRegex(@"^v_add_co_u32 v\d+, vcc(?:_lo)?, (?:v\d+, s(?<low>\d+)|s(?<low>\d+), v\d+)$")]
    private static partial Regex Sum();

    [GeneratedRegex(@"^v_mov_b32_e32 v(?<to>\d+), 0$")]
    private static partial Regex Zero();

    [GeneratedRegex(@"^s_load_dwordx2 s\[(?<low>\d+):\d+\]")]
    private static partial Regex Pointer();

    [GeneratedRegex(@"^s_add_u32 s(?<to>\d+), (?:s(?<low>\d+), [^s]\S*|[^s]\S*, s(?<low>\d+))$")]
    private static partial Regex Moved();

    // What an instruction writes: its first operand.
    [GeneratedRegex(@"^(?!global_store|image_store|buffer_store)\w+ (?<kind>[vs])(?:\[(?<first>\d+):(?<last>\d+)\]|(?<first>\d+)),")]
    private static partial Regex Written();
}
