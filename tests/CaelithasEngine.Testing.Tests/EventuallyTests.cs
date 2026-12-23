using Microsoft.Extensions.Time.Testing;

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
        var failure = Assert.Throws<TimeoutException>(() => Eventually.Until(() => false, "the herd spawns", maxSpins: 10));

        Assert.Contains("the herd spawns", failure.Message, StringComparison.Ordinal);

        // Without a count it ends after minutes, not days (#325): here on fake time, 10 s a check.
        var time = new FakeTimeProvider();
        var start = time.GetTimestamp();
        failure = Assert.Throws<TimeoutException>(() => Eventually.Until(
            () =>
            {
                time.Advance(TimeSpan.FromSeconds(10));
                return time.GetElapsedTime(start) > TimeSpan.FromMinutes(5);
            },
            "the herd leaves",
            int.MaxValue,
            time));

        Assert.Contains("the herd leaves", failure.Message, StringComparison.Ordinal);
    }
}
