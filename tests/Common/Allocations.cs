namespace CaelithasEngine.Tests.Common;

/// <summary>Pins "zero bytes per frame, tick, entity and packet" for hot paths. Use from <see cref="SerialTests"/>.</summary>
public static class Allocations
{
    /// <summary>Fails if <paramref name="action"/> allocates on this thread after warm-up.</summary>
    /// <remarks>Warm-up runs let the JIT and lazy caches settle; the action then runs <paramref name="runs"/> times.</remarks>
    public static void AssertNone(Action action, int runs = 100)
    {
        ArgumentNullException.ThrowIfNull(action);
        for (var i = 0; i < 10; i++)
        {
            action();
        }

        GC.Collect(0);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < runs; i++)
        {
            action();
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated == 0, $"Allocated {allocated} bytes over {runs} runs; the hot path must allocate nothing.");
    }
}
