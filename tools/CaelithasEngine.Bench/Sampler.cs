using System.Diagnostics;

namespace CaelithasEngine.Bench;

/// <summary>Times a <see cref="Benchmark"/>: warm up, calibrate how many invokes make a sample, then take the samples.</summary>
internal static class Sampler
{
    // Long enough for tiered compilation and dynamic PGO to reach their final code.
    public static readonly TimeSpan DefaultWarmUp = TimeSpan.FromMilliseconds(300);

    // A sample must be long enough that the clock's resolution and a stray interrupt do not matter.
    private static readonly TimeSpan TargetSample = TimeSpan.FromMilliseconds(20);

    private const int MaxInvokesPerSample = 1 << 24;

    /// <summary>Measures one benchmark with <paramref name="samples"/> samples.</summary>
    /// <param name="benchmark">The benchmark; it is disposed afterwards.</param>
    /// <param name="context">The seed for its input.</param>
    /// <param name="samples">How many samples to take.</param>
    /// <param name="warmUp">How long to run it before measuring; <see cref="DefaultWarmUp"/> when null.</param>
    public static BenchmarkResult Measure(Benchmark benchmark, BenchContext context, int samples, TimeSpan? warmUp = null)
    {
        benchmark.Setup(context);
        try
        {
            var invokes = WarmUpAndCalibrate(benchmark, warmUp ?? DefaultWarmUp);
            var times = new double[samples];
            var allocs = new double[samples];
            var operations = (double)invokes * benchmark.OperationsPerInvoke;
            for (var i = 0; i < samples; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                for (var j = 0; j < invokes; j++)
                {
                    benchmark.Invoke();
                }

                var elapsed = Stopwatch.GetElapsedTime(start);
                allocs[i] = (GC.GetAllocatedBytesForCurrentThread() - allocatedBefore) / operations;
                times[i] = elapsed.TotalNanoseconds / operations;
            }

            return new BenchmarkResult(
                benchmark.Name, invokes, Statistics.Median(times), Statistics.RelativeNoise(times), Statistics.Median(allocs), times);
        }
        finally
        {
            benchmark.Dispose();
        }
    }

    private static int WarmUpAndCalibrate(Benchmark benchmark, TimeSpan warmUp)
    {
        var warmUpStart = Stopwatch.GetTimestamp();
        do
        {
            benchmark.Invoke();
        }
        while (Stopwatch.GetElapsedTime(warmUpStart) < warmUp);

        var invokes = 1;
        while (invokes < MaxInvokesPerSample)
        {
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < invokes; i++)
            {
                benchmark.Invoke();
            }

            if (Stopwatch.GetElapsedTime(start) >= TargetSample)
            {
                break;
            }

            invokes *= 2;
        }

        return invokes;
    }
}
