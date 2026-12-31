namespace CaelithasEngine.Procedural.Tests;

/// <summary>What work allocates, for tests that run beside others; <see cref="Allocations"/> is for those that run alone.</summary>
internal static class ParallelAllocations
{
    /// <summary>The bytes that work allocates on this thread each time it is done; 0 as soon as it once allocates nothing.</summary>
    /// <remarks>Once isn't enough: the first time may fill caches, and a collection that another test brings counts what is left of this thread's
    /// block as allocated, even round no work at all.</remarks>
    /// <param name="work">Can be done again and again.</param>
    public static long EachTime(Action work)
    {
        var least = long.MaxValue;
        for (var round = 0; round < 8 && least > 0; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            work();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return least;
    }
}
