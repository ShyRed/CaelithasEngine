namespace CaelithasEngine.Bench;

/// <summary>What <c>--compare</c> concludes about one benchmark.</summary>
internal enum Verdict
{
    /// <summary>The difference is inside the noise floor.</summary>
    Same,

    /// <summary>The candidate is faster by more than the noise floor.</summary>
    Faster,

    /// <summary>The candidate is slower by more than the noise floor.</summary>
    Slower,

    /// <summary>Only the candidate has this benchmark.</summary>
    New,

    /// <summary>Only the baseline has this benchmark.</summary>
    Removed,
}

/// <summary>One benchmark compared across the baseline and the candidate.</summary>
/// <param name="Name">The benchmark's name.</param>
/// <param name="BaselineNs">Median of the baseline's per-run medians; zero when missing.</param>
/// <param name="CandidateNs">Median of the candidate's per-run medians; zero when missing.</param>
/// <param name="Change">Candidate over baseline minus one: 0.05 is 5% slower, -0.05 is 5% faster.</param>
/// <param name="NoiseFloor">The larger noise of the two sides, as a fraction of the median.</param>
/// <param name="BaselineAlloc">Bytes per operation on the baseline.</param>
/// <param name="CandidateAlloc">Bytes per operation on the candidate.</param>
/// <param name="Verdict">The conclusion.</param>
internal sealed record ComparisonRow(
    string Name, double BaselineNs, double CandidateNs, double Change, double NoiseFloor,
    double BaselineAlloc, double CandidateAlloc, Verdict Verdict);

/// <summary>
/// Compares runs of the same benchmarks on two builds. Each side is several runs, ideally alternated with the other
/// side's, and its time is the median of the runs' medians.
/// </summary>
/// <remarks>
/// A side's noise is the larger of two numbers: the typical within-run noise, and (with three or more runs) the
/// spread of the run medians. Both are conservative: they are noise of single samples and of whole runs, not of the
/// median, so a real difference of a few percent can pass as <see cref="Verdict.Same"/>. A change counts only when it
/// is more than <see cref="NoiseMultiplier"/> times the larger side's noise <i>and</i> more than
/// <see cref="MinimumChange"/>, so a very quiet machine does not report 0.5% as news.
/// </remarks>
internal static class Comparison
{
    /// <summary>How many times the noise floor a change must exceed.</summary>
    public const double NoiseMultiplier = 3;

    /// <summary>The smallest change ever reported, as a fraction.</summary>
    public const double MinimumChange = 0.02;

    /// <summary>The smallest change in allocation, in bytes per operation, that counts as a change.</summary>
    public const double AllocTolerance = 0.5;

    /// <summary>Compares every benchmark found in <paramref name="baseline"/> or <paramref name="candidate"/>.</summary>
    /// <param name="baseline">The baseline's runs.</param>
    /// <param name="candidate">The candidate's runs.</param>
    /// <returns>One row per name: the candidate's benchmarks in report order, then those only the baseline has.</returns>
    public static ComparisonRow[] Compare(IReadOnlyList<BenchReport> baseline, IReadOnlyList<BenchReport> candidate)
    {
        var names = candidate.SelectMany(r => r.Benchmarks).Select(b => b.Name)
            .Concat(baseline.SelectMany(r => r.Benchmarks).Select(b => b.Name))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return [.. names.Select(name => Row(name, Runs(baseline, name), Runs(candidate, name)))];
    }

    private static BenchmarkResult[] Runs(IReadOnlyList<BenchReport> reports, string name) =>
        [.. reports.SelectMany(r => r.Benchmarks).Where(b => b.Name == name)];

    private static ComparisonRow Row(string name, BenchmarkResult[] baseline, BenchmarkResult[] candidate)
    {
        var baselineNs = Statistics.Median(baseline.Select(r => r.MedianNs).ToArray());
        var candidateNs = Statistics.Median(candidate.Select(r => r.MedianNs).ToArray());
        var baselineAlloc = Statistics.Median(baseline.Select(r => r.AllocBytes).ToArray());
        var candidateAlloc = Statistics.Median(candidate.Select(r => r.AllocBytes).ToArray());

        if (baseline.Length == 0 || candidate.Length == 0)
        {
            return new ComparisonRow(
                name, baselineNs, candidateNs, 0, 0, baselineAlloc, candidateAlloc,
                baseline.Length == 0 ? Verdict.New : Verdict.Removed);
        }

        var noise = Math.Max(Noise(baseline), Noise(candidate));
        var change = baselineNs == 0 ? 0 : (candidateNs / baselineNs) - 1;
        var verdict = Math.Abs(change) <= Math.Max(NoiseMultiplier * noise, MinimumChange)
            ? Verdict.Same
            : change < 0 ? Verdict.Faster : Verdict.Slower;
        return new ComparisonRow(name, baselineNs, candidateNs, change, noise, baselineAlloc, candidateAlloc, verdict);
    }

    private static double Noise(BenchmarkResult[] runs)
    {
        var withinRun = Statistics.Median(runs.Select(r => r.Noise).ToArray());
        var betweenRuns = runs.Length >= 3 ? Statistics.RelativeNoise(runs.Select(r => r.MedianNs).ToArray()) : 0;
        return Math.Max(withinRun, betweenRuns);
    }
}
