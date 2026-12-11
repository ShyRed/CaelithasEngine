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
}
