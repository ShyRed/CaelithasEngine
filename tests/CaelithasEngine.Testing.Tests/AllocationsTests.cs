namespace CaelithasEngine.Testing.Tests;

// Serial: measures allocations (docs/design/testing-and-ci.md).
[Collection(SerialTests.Name)]
public sealed class AllocationsTests
{
    [Fact]
    public void AssertNone_ActionAllocatesNothing_Passes()
    {
        var sum = 0;

        Allocations.AssertNone(() => sum++);

        Assert.True(sum > 0);
    }

    [Fact]
    public void AssertNone_ActionAllocates_FailsWithTheByteCount()
    {
        object? kept = null;

        var failure = Assert.Throws<InvalidOperationException>(() => Allocations.AssertNone(() => kept = new byte[64], runs: 10));

        Assert.Matches(@"Allocated \d+ bytes over 10 runs", failure.Message);
        GC.KeepAlive(kept);
    }

    // A one-time allocation the warm-up missed, as the runtime makes a lock's wait event the first time a thread blocks
    // on it, is no hot-path cost; a cache rebuilt after every full collection is.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AssertNone_ActionAllocatesOnceAfterWarmUp_PassesUnlessACollectionMakesItAllocateAgain(bool weakCache, bool passes)
    {
        var calls = 0;
        object? kept = null;
        var cache = new WeakReference<object?>(null);

        void Action()
        {
            if (weakCache)
            {
                if (!cache.TryGetTarget(out var cached) || cached is null)
                {
                    cache.SetTarget(new byte[64]);
                }
            }
            else if (++calls == 50)
            {
                kept = new byte[64];
            }
        }

        var failure = Record.Exception(() => Allocations.AssertNone(Action));

        Assert.Equal(passes, failure is null);
        GC.KeepAlive(kept);
    }
}
