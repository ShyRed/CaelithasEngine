namespace CaelithasEngine.Bench.Tests;

public sealed class ComparisonTests
{
    // Baseline and candidate: (run medians in ns, within-run noise). Noise of 0.05 means 5%.
    [Theory]
    [InlineData(new[] { 100.0, 100.0, 100.0 }, 0.01, new[] { 120.0, 120.0, 120.0 }, 0.01, "Slower")]
    [InlineData(new[] { 100.0, 100.0, 100.0 }, 0.01, new[] { 80.0, 80.0, 80.0 }, 0.01, "Faster")]
    [InlineData(new[] { 100.0, 100.0, 100.0 }, 0.10, new[] { 120.0, 120.0, 120.0 }, 0.10, "Same")] // 20% is inside 3 x 10%
    [InlineData(new[] { 100.0, 100.0, 100.0 }, 0.001, new[] { 101.0, 101.0, 101.0 }, 0.001, "Same")] // quiet machine, 1% is not news
    [InlineData(new[] { 100.0, 130.0, 70.0 }, 0.01, new[] { 120.0, 120.0, 120.0 }, 0.01, "Same")] // runs of the baseline disagree
    public void Compare_ChangeAgainstNoiseFloor_GivesVerdict(
        double[] baselineRuns, double baselineNoise, double[] candidateRuns, double candidateNoise, string expected)
    {
        var rows = Comparison.Compare(Runs(baselineRuns, baselineNoise), Runs(candidateRuns, candidateNoise));

        Assert.Equal(Enum.Parse<Verdict>(expected), Assert.Single(rows).Verdict);
    }

    [Fact]
    public void Compare_BenchmarkOnOneSideOnly_IsNewOrRemoved()
    {
        var baseline = new[] { Report(Result("Old.Thing", 10), Result("Both.Thing", 10)) };
        var candidate = new[] { Report(Result("Both.Thing", 10), Result("New.Thing", 10)) };

        var rows = Comparison.Compare(baseline, candidate);

        Assert.Equal(
            [("Both.Thing", Verdict.Same), ("New.Thing", Verdict.New), ("Old.Thing", Verdict.Removed)],
            rows.Select(r => (r.Name, r.Verdict)).OrderBy(r => r.Name, StringComparer.Ordinal));
    }

    [Fact]
    public void RelativeNoise_OneOutlier_BarelyMovesMedianOrNoise()
    {
        double[] steady = [100, 101, 99, 100, 102, 98, 100];
        double[] withOutlier = [.. steady, 5000];

        Assert.Equal(100, Statistics.Median(steady));
        Assert.InRange(Statistics.Median(withOutlier), 100, 101);
        Assert.InRange(Statistics.RelativeNoise(withOutlier), 0, 0.03);
    }

    private static BenchReport[] Runs(double[] medians, double noise) =>
        [.. medians.Select(median => Report(Result("A.B", median, noise)))];

    private static BenchReport Report(params BenchmarkResult[] results) =>
        new(BenchReport.CurrentSchema, "test", "runtime", "os", 1, 1, results);

    private static BenchmarkResult Result(string name, double medianNs, double noise = 0.001) =>
        new(name, 1, medianNs, noise, 0, [medianNs]);
}
