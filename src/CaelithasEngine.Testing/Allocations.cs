namespace CaelithasEngine.Testing;

/// <summary>Pins "zero bytes per frame, Tick, entity and packet" for hot paths.</summary>
/// <remarks>
/// Measures managed bytes allocated on the calling thread, after warm-up runs let the JIT and lazy caches settle and a
/// full garbage collection. A one-time allocation the warm-up missed shows in one block of runs only, so a block that
/// allocates is measured once more after another full collection, and only that second block decides: the runtime
/// makes a lock's wait event the first time a thread blocks on that lock, which a warm-up can't force, while anything
/// the action allocates per run, or rebuilds after a collection, allocates in both.
/// Run allocation tests one at a time, apart from parallel tests, so their warm-up isn't disturbed.
/// </remarks>
/// <example>
/// <code>
/// Allocations.AssertNone(() => clock.TakeDueTicks());
/// </code>
/// </example>
public static class Allocations
{
    /// <summary>Fails if <paramref name="action"/> allocates on this thread after warm-up.</summary>
    /// <param name="action">The hot path; build what it needs outside it.</param>
    /// <param name="runs">Measured runs after ten warm-up runs.</param>
    /// <exception cref="InvalidOperationException">The action allocated; the message gives the byte count.</exception>
    public static void AssertNone(Action action, int runs = 100)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(runs);

        for (var i = 0; i < 10; i++)
        {
            action();
        }

        var allocated = Measure(action, runs);
        if (allocated != 0)
        {
            allocated = Measure(action, runs);
        }

        if (allocated != 0)
        {
            throw new InvalidOperationException(
                $"Allocated {allocated} bytes over {runs} runs; a hot path must allocate nothing. Look for LINQ, capturing lambdas, boxing, params arrays and string building.");
        }
    }

    private static long Measure(Action action, int runs)
    {
        // A full collection, as a game meets now and then: caches the runtime holds weakly, such as a type's enum
        // names, are dropped and must not be rebuilt by the hot path.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < runs; i++)
        {
            action();
        }

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
