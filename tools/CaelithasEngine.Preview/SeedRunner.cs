using System.Diagnostics;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Preview;

/// <summary>One Seed's result: its hash and metrics, or why it failed.</summary>
internal sealed record SeedResult(ulong Seed, string? Hash, IReadOnlyList<Metric> Metrics, double Milliseconds, Failure? Failure);

/// <summary>Runs a Recipe over many Seeds on worker threads and sums the results up in a <see cref="PreviewReport"/>.</summary>
/// <remarks>
/// Each worker has its own <see cref="GenScratch"/>; results go into a slot per Seed, so the report is the same for any
/// thread count and any order the Seeds run in. Only <see cref="PreviewReport.Timings"/> differs between runs.
/// </remarks>
internal static class SeedRunner
{
    /// <summary>Scratch memory a worker: enough for a mesh draft of about 300,000 indices.</summary>
    public const int ScratchBytes = 48 << 20;

    /// <summary>The factor of the median absolute deviation above the median from which a value is an outlier.</summary>
    public const double OutlierMads = 5;

    /// <summary>
    /// The least spread, as a share of the median, that the outlier limit assumes: when most Seeds agree exactly, a
    /// few triangles more is not an outlier, so a value must be more than 5% over the median.
    /// </summary>
    public const double LeastSpread = 0.01;

    public static SeedResult[] Run(PreviewRecipe recipe, IReadOnlyList<ulong> seeds, int threads)
    {
        ArgumentNullException.ThrowIfNull(seeds);
        var results = new SeedResult[seeds.Count];
        Parallel.For(
            0,
            seeds.Count,
            new ParallelOptions { MaxDegreeOfParallelism = threads },
            () => new GenScratch(ScratchBytes),
            (i, state, scratch) =>
            {
                results[i] = RunOne(recipe, seeds[i], scratch, out _);
                return scratch;
            },
            _ => { });
        return results;
    }

    public static SeedResult RunOne(PreviewRecipe recipe, ulong seed, GenScratch scratch, out PreviewOutput? output)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(scratch);
        scratch.Reset();
        var start = Stopwatch.GetTimestamp();
        try
        {
            output = recipe.Generate(seed, scratch);
            return new SeedResult(seed, output.Hash, output.Metrics, Stopwatch.GetElapsedTime(start).TotalMilliseconds, null);
        }
        // Any exception from a Generator is that Seed's failure, so one bad Seed is reported, not a crash.
        catch (Exception exception) when (exception is not (OutOfMemoryException or InsufficientExecutionStackException))
        {
            output = null;
            return new SeedResult(seed, null, [], Stopwatch.GetElapsedTime(start).TotalMilliseconds, Classify(seed, exception));
        }
    }

    /// <summary>A Detail Level over its budget is a <c>budget</c> failure (exit code 1); anything else is <c>failed</c> (3).</summary>
    public static Failure Classify(ulong seed, Exception exception) =>
        exception is ArgumentException { ParamName: "levels" }
            ? new Failure(seed, "budget", exception.Message)
            : new Failure(seed, "failed", $"{exception.GetType().Name}: {exception.Message}");

    /// <summary>The exit code a set of results earns: 3 for any failure, else 1 for a broken budget, else 0.</summary>
    public static int ExitCodeOf(IEnumerable<SeedResult> results)
    {
        var code = ExitCode.Done;
        foreach (var result in results)
        {
            if (result.Failure is { Code: "failed" })
            {
                return ExitCode.Failed;
            }

            if (result.Failure is not null)
            {
                code = ExitCode.Stale;
            }
        }

        return code;
    }

    public static PreviewReport Report(PreviewGenerator generator, string recipeFile, PreviewRecipe recipe, SeedRange range, IEnumerable<SeedResult> results, IReadOnlyList<ulong>? sheet)
    {
        ArgumentNullException.ThrowIfNull(generator);
        ArgumentNullException.ThrowIfNull(recipe);
        var ordered = results.OrderBy(r => r.Seed).ToArray();
        var succeeded = ordered.Where(r => r.Failure is null).ToArray();
        var names = succeeded.SelectMany(r => r.Metrics.Select(m => m.Name)).Distinct().Order(StringComparer.Ordinal).ToArray();
        var metrics = new Dictionary<string, MetricSummary>(StringComparer.Ordinal);
        var outliers = new List<Outlier>();
        foreach (var name in names)
        {
            var values = succeeded.Select(r => (r.Seed, Value: r.Metrics.FirstOrDefault(m => m.Name == name).Value)).ToArray();
            var summary = Summarise(values.Select(v => v.Value));
            metrics.Add(name, summary);
            var limit = summary.Median + (OutlierMads * Math.Max(summary.Mad, LeastSpread * Math.Abs(summary.Median)));
            outliers.AddRange(values.Where(v => v.Value > limit).Select(v => new Outlier(v.Seed, name, v.Value, limit)));
        }

        return new PreviewReport(
            PreviewReport.CurrentSchema,
            "CaelithasEngine.Preview",
            generator.Id,
            generator.Version,
            recipeFile,
            ContentHash.Hex(recipe.Key(range.From)),
            new SeedSpan(range.From, range.To),
            metrics,
            [.. outliers.OrderBy(o => o.Seed).ThenBy(o => o.Metric, StringComparer.Ordinal)],
            [.. ordered.Where(r => r.Failure is not null).Select(r => r.Failure!)],
            [.. succeeded.Select(r => new SeedOutput(r.Seed, r.Hash!))],
            sheet,
            ordered.Length == 0 ? null : Summarise(ordered.Select(r => Math.Round(r.Milliseconds, 3))));
    }

    /// <summary>Minimum, median, 95th percentile (nearest rank), maximum and median absolute deviation.</summary>
    public static MetricSummary Summarise(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0)
        {
            return new MetricSummary(0, 0, 0, 0, 0);
        }

        var median = Median(sorted);
        var deviations = sorted.Select(v => Math.Abs(v - median)).Order().ToArray();
        var p95 = sorted[Math.Max(0, (int)Math.Ceiling(0.95 * sorted.Length) - 1)];
        return new MetricSummary(sorted[0], median, p95, sorted[^1], Median(deviations));
    }

    private static double Median(double[] sorted) =>
        sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
}
