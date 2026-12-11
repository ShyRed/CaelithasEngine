namespace CaelithasEngine.Bench.Tests;

// Serial: counts allocations of the measuring thread (docs/design/testing-and-ci.md).
[Collection(SerialTests.Name)]
public sealed class SamplerTests
{
    [Fact]
    public void Measure_BenchmarkThatAllocates_ReportsBytesAndTimePerOperation()
    {
        using var benchmark = new Allocating();

        var result = Sampler.Measure(benchmark, new BenchContext(7), samples: 3, warmUp: TimeSpan.Zero);

        Assert.Equal(3, result.SamplesNs.Length);
        Assert.True(result.MedianNs > 0, "A benchmark that allocates takes time.");
        // 1 KiB of data plus the array header; nothing else on this thread allocates between the samples' two reads.
        Assert.InRange(result.AllocBytes, Allocating.Bytes, Allocating.Bytes + 64);
    }

    private sealed class Allocating : Benchmark
    {
        public const int Bytes = 1024;

        public byte[]? Sink { get; private set; }

        public override string Name => "Test.Allocating";

        public override void Setup(BenchContext context)
        {
        }

        public override void Invoke() => Sink = new byte[Bytes];
    }
}
