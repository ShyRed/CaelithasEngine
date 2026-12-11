namespace CaelithasEngine.Bench;

/// <summary>What a benchmark may use to build its input. Everything random comes from <see cref="Random"/>.</summary>
/// <param name="Seed">The run's seed: the same seed gives the same input on every run and machine.</param>
internal sealed record BenchContext(int Seed)
{
    /// <summary>A new generator seeded from <see cref="Seed"/>.</summary>
    public Random Random() => new(Seed);
}

/// <summary>
/// One thing to measure. To add a benchmark: derive from this class in <c>Benchmarks/</c>, then list it in
/// <see cref="BenchmarkCatalog"/>. Names read <c>Area.Scenario</c>, such as <c>JobGraph.Chain64</c>.
/// </summary>
/// <remarks>
/// <see cref="Invoke"/> is called many times and must do the same work every time. Build input in
/// <see cref="Setup"/>, never in <see cref="Invoke"/>, and keep a result alive in a field so the JIT cannot drop the
/// work. The tool times <see cref="Invoke"/> from one thread and counts that thread's allocations, so work on other
/// threads is timed but its allocations are not counted.
/// </remarks>
internal abstract class Benchmark : IDisposable
{
    /// <summary>The unique name, <c>Area.Scenario</c>.</summary>
    public abstract string Name { get; }

    /// <summary>How many operations one <see cref="Invoke"/> performs, so the report is per operation.</summary>
    public virtual int OperationsPerInvoke => 1;

    /// <summary>Builds the input from the seed. Called once, before any <see cref="Invoke"/>.</summary>
    public abstract void Setup(BenchContext context);

    /// <summary>Does the measured work once.</summary>
    public abstract void Invoke();

    /// <summary>Releases what <see cref="Setup"/> created.</summary>
    public virtual void Dispose()
    {
    }
}
