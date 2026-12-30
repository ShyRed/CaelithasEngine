using System.Globalization;
using System.Runtime.InteropServices;

namespace CaelithasEngine.Bench;

internal static class Program
{
    private const int Done = 0;
    private const int Regression = 1;
    private const int BadUsage = 2;
    private const int Failed = 3;

    public static int Main(string[] args)
    {
        Options options;
        try
        {
            options = Options.Parse(args);
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            Console.Error.WriteLine("Run with --help for the options.");
            return BadUsage;
        }

        if (options.Help)
        {
            Console.WriteLine(Options.Usage);
            return Done;
        }

#if DEBUG
        // Numbers from an unoptimised build mean nothing, so there is no way to ask for them.
        Console.Error.WriteLine("Refusing to run a Debug build: its numbers are meaningless. Use: dotnet run -c Release --project tools/CaelithasEngine.Bench");
        return BadUsage;
#else
        if (System.Diagnostics.Debugger.IsAttached)
        {
            Console.Error.WriteLine("WARNING: a debugger is attached; numbers will be wrong.");
        }

        try
        {
            return options.List ? List(options) : options.Compare is null ? RunBenchmarks(options) : Compare(options);
        }
        catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or IOException)
        {
            Console.Error.WriteLine(exception.Message);
            return Failed;
        }
#endif
    }

#pragma warning disable CA1812 // Reached only from Release builds.
    private static int List(Options options)
    {
        // None is set up, so none has anything to release.
        foreach (var benchmark in Select(options))
        {
            Console.WriteLine(benchmark.Name);
        }

        return Done;
    }

    private static int RunBenchmarks(Options options)
    {
        var context = new BenchContext(options.Seed);
        var results = new List<BenchmarkResult>();
        foreach (var benchmark in Select(options))
        {
            Console.Error.WriteLine($"Measuring {benchmark.Name}...");
            results.Add(Sampler.Measure(benchmark, context, options.Samples));
        }

        var report = new BenchReport(
            BenchReport.CurrentSchema, options.Label, RuntimeInformation.FrameworkDescription,
            RuntimeInformation.OSDescription, Environment.ProcessorCount, options.Seed, [.. results]);
        var json = ReportFiles.ToJson(report);
        if (options.Out is not null)
        {
            File.WriteAllText(options.Out, json);
        }

        Console.Write(options.Json ? json : Formatting.RunTable(report));
        return Done;
    }

    private static int Compare(Options options)
    {
        var (rows, baseline) = new BaselineRunner(options).Run(Console.Error.WriteLine);
        var report = new CompareReport(
            BenchReport.CurrentSchema, baseline, options.Label.Length > 0 ? options.Label : "working tree", options.Rounds, rows);
        var json = ReportFiles.ToJson(report);
        if (options.Out is not null)
        {
            File.WriteAllText(options.Out, json);
        }

        Console.Write(options.Json ? json : Formatting.CompareTable(rows));
        Console.Error.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Baseline {baseline}; {options.Rounds} alternating runs a side; a change counts above {Comparison.NoiseMultiplier}x the noise floor and {Comparison.MinimumChange * 100:0}%."));

        var worse = rows.Any(r => r.Verdict == Verdict.Slower || r.CandidateAlloc > r.BaselineAlloc + Comparison.AllocTolerance && r.BaselineNs > 0);
        return options.FailOnRegression && worse ? Regression : Done;
    }

    private static IEnumerable<Benchmark> Select(Options options) =>
        BenchmarkCatalog.Create().Where(b =>
            options.Filter is null || b.Name.Contains(options.Filter, StringComparison.OrdinalIgnoreCase));
#pragma warning restore CA1812
}
