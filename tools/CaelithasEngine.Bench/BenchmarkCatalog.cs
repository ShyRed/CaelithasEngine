using CaelithasEngine.Bench.Benchmarks;

namespace CaelithasEngine.Bench;

/// <summary>Every benchmark the tool knows, in the order the report lists them.</summary>
internal static class BenchmarkCatalog
{
    /// <summary>Creates the benchmarks. Each call returns new instances.</summary>
    public static Benchmark[] Create() =>
    [
        new JobGraphChain(),
        new JobGraphWaves(),

        // Slice 7 adds the ECS query and the empty Tick here (M0 plan, section 9):
        //   new EcsQuery(),
        //   new EmptyTick(),
    ];
}
