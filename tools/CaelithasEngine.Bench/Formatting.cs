using System.Globalization;
using System.Text;

namespace CaelithasEngine.Bench;

/// <summary>Plain-text tables for the console.</summary>
internal static class Formatting
{
    /// <summary>The table <c>bench</c> prints after a run.</summary>
    public static string RunTable(BenchReport report)
    {
        var rows = report.Benchmarks.Select(b => new[]
        {
            b.Name, Time(b.MedianNs), Percent(b.Noise), Bytes(b.AllocBytes), b.SamplesNs.Length.ToString(CultureInfo.InvariantCulture),
        });
        return Table(["benchmark", "median", "noise", "alloc/op", "samples"], rows);
    }

    /// <summary>The table <c>--compare</c> prints.</summary>
    public static string CompareTable(IEnumerable<ComparisonRow> rows) =>
        Table(
            ["benchmark", "baseline", "candidate", "change", "noise floor", "alloc/op (base -> cand)", "verdict"],
            rows.Select(r => new[]
            {
                r.Name,
                r.BaselineNs == 0 ? "-" : Time(r.BaselineNs),
                r.CandidateNs == 0 ? "-" : Time(r.CandidateNs),
                r.Verdict is Verdict.New or Verdict.Removed ? "-" : Signed(r.Change),
                r.Verdict is Verdict.New or Verdict.Removed ? "-" : Percent(r.NoiseFloor),
                $"{Bytes(r.BaselineAlloc)} -> {Bytes(r.CandidateAlloc)}",
                r.Verdict.ToString().ToUpperInvariant(),
            }));

    private static string Time(double ns) => ns switch
    {
        >= 1e6 => (ns / 1e6).ToString("0.00", CultureInfo.InvariantCulture) + " ms",
        >= 1e3 => (ns / 1e3).ToString("0.00", CultureInfo.InvariantCulture) + " us",
        _ => ns.ToString("0.0", CultureInfo.InvariantCulture) + " ns",
    };

    private static string Percent(double fraction) => (fraction * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static string Signed(double fraction) => (fraction * 100).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "%";

    private static string Bytes(double bytes) => bytes.ToString("0.##", CultureInfo.InvariantCulture) + " B";

    private static string Table(string[] header, IEnumerable<string[]> rows)
    {
        var all = rows.Prepend(header).ToArray();
        var widths = Enumerable.Range(0, header.Length).Select(c => all.Max(r => r[c].Length)).ToArray();
        var text = new StringBuilder();
        for (var r = 0; r < all.Length; r++)
        {
            text.AppendLine(string.Join("  ", all[r].Select((cell, c) => cell.PadRight(widths[c]))).TrimEnd());
            if (r == 0)
            {
                text.AppendLine(string.Join("  ", widths.Select(w => new string('-', w))));
            }
        }

        return text.ToString();
    }
}
