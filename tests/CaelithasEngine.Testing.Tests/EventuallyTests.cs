namespace CaelithasEngine.Testing.Tests;

public sealed class EventuallyTests
{
    [Fact]
    public void Until_ConditionSetOnAnotherThread_ReturnsOnceItHolds()
    {
        var done = false;
        var worker = new Thread(() => Volatile.Write(ref done, true));

        worker.Start();
        Eventually.Until(() => Volatile.Read(ref done), "the worker sets done");
        worker.Join();

        Assert.True(Volatile.Read(ref done));
    }

    [Fact]
    public void Until_ConditionNeverHolds_FailsNamingWhatItWaitedFor()
    {
        var failure = Assert.Throws<TimeoutException>(() => Eventually.Until(() => false, "the herd spawns", maxSpins: 100));

        Assert.Contains("the herd spawns", failure.Message, StringComparison.Ordinal);
    }
}
