using CaelithasEngine.Core.Assets;
using CsCheck;

namespace CaelithasEngine.Core.Tests.Assets;

// Serial: holds an allocation test (docs/design/testing-and-ci.md).
[Collection(SerialTests.Name)]
public sealed class StreamingSchedulerTests
{
    private static readonly StreamingOptions OneThread = new() { Threads = 1, Priority = ThreadPriority.Normal };

    // What the owner does to one request while the thread is busy: queue it at a position in its pack (or none), maybe
    // change its priority, maybe cancel it. Few distinct priorities and positions, so ties are common: they run in pack
    // order, then first in first out.
    private static readonly Gen<float> Priorities = Gen.Int[-3, 3].Select(priority => (float)priority);

    private static readonly Gen<(float Priority, float? Changed, bool Cancel, long? Position)[]> Requests = Gen.Select(
        Priorities,
        Priorities.Nullable(),
        Gen.Int[0, 4],
        Gen.Long[0, 3].Nullable(),
        (priority, changed, cancel, position) => (priority, changed, cancel == 0, position)).Array[1, 40];

    // The one thread is held in a first request's read, which the owner cancels, while the rest queue up: then each
    // pick must be the best priority left, ties by pack position then first in first out, and no cancelled request may
    // ever finish.
    [Fact]
    public void Picks_AnyPrioritiesPositionsChangesAndCancels_BestFirstAndCancelledNeverFinish()
    {
        Requests.Sample(requests =>
        {
            var reads = new List<int>();
            using var gate = new ManualResetEventSlim(); // outlives the scheduler, whose Dispose runs what is still queued
            using var scheduler = new StreamingScheduler(OneThread);
            var blocker = new RecordingWork(-1, reads, gate);
            var held = scheduler.Enqueue(blocker, priority: 0f, bytes: 0);
            var works = new RecordingWork[requests.Length];
            try
            {
                Eventually.Until(() => scheduler.Stats.Running == 1, "the thread picks the first request");

                for (var i = 0; i < requests.Length; i++)
                {
                    works[i] = new RecordingWork(i, reads);
                    var request = requests[i].Position is { } position
                        ? scheduler.Enqueue(works[i], requests[i].Priority, bytes: 1, position)
                        : scheduler.Enqueue(works[i], requests[i].Priority, bytes: 1);
                    if (requests[i].Changed is { } changed)
                    {
                        Assert.True(scheduler.SetPriority(request, changed));
                    }

                    if (requests[i].Cancel)
                    {
                        Assert.True(scheduler.Cancel(request));
                    }
                }

                Assert.True(scheduler.Cancel(held));
            }
            finally
            {
                gate.Set(); // a failed test must not leave the thread here: disposing the scheduler joins it
            }

            var expected = Enumerable.Range(0, requests.Length)
                .Where(i => !requests[i].Cancel)
                .OrderByDescending(i => requests[i].Changed ?? requests[i].Priority)
                .ThenBy(i => requests[i].Position ?? 0)
                .ThenBy(i => i)
                .ToArray();
            var finished = new List<int>();
            Eventually.Until(() => TakeAll(scheduler, finished) == expected.Length && scheduler.Stats.Running == 0, "the queue drains");

            lock (reads)
            {
                Assert.Equal([-1, .. expected], reads);
            }

            Assert.Equal(expected.Order(), finished.Order());
            Assert.Equal(1, blocker.CancelCount);
            Assert.All(works, work => Assert.Equal(requests[work.Id].Cancel ? 1 : 0, work.CancelCount));
            Assert.Equal(new StreamingStats(), scheduler.Stats);
        }, iter: 100);
    }

    // Bytes count from the pick to the owner's release, so a request that does not fit waits for an upload, even
    // with a thread free; one larger than the whole budget still runs once nothing else is in flight.
    [Fact]
    public void Enqueue_MoreBytesThanTheBudget_WaitsForReleaseAndAnOversizedRequestRunsAlone()
    {
        var reads = new List<int>();
        using var scheduler = new StreamingScheduler(new StreamingOptions { Threads = 2, BudgetBytes = 100, Priority = ThreadPriority.Normal });

        scheduler.Enqueue(new RecordingWork(0, reads), priority: 2f, bytes: 60);
        scheduler.Enqueue(new RecordingWork(1, reads), priority: 1f, bytes: 60);
        scheduler.Enqueue(new RecordingWork(2, reads), priority: 0f, bytes: 500);
        Eventually.Until(() => scheduler.Stats is { Finished: 1, IsThrottled: true }, "the first request finishes and the second waits");
        var throttled = scheduler.Stats;
        Assert.True(scheduler.TryTakeFinished(out var first, out _));
        scheduler.Release(first);
        Eventually.Until(() => scheduler.Stats is { Finished: 1, Queued: 1, IsThrottled: true }, "the second finishes and the oversized one waits");
        var oversizedWaits = scheduler.Stats;
        Assert.True(scheduler.TryTakeFinished(out var second, out _));
        scheduler.Release(second);
        Eventually.Until(() => scheduler.Stats.Finished == 1, "the oversized request runs alone");

        Assert.Equal(new StreamingStats { Queued = 2, Finished = 1, BytesInFlight = 60, IsThrottled = true }, throttled);
        Assert.Equal(new StreamingStats { Queued = 1, Finished = 1, BytesInFlight = 60, IsThrottled = true }, oversizedWaits);
        Assert.Equal(new StreamingStats { Finished = 1, BytesInFlight = 500 }, scheduler.Stats);
        lock (reads)
        {
            Assert.Equal([0, 1, 2], reads);
        }
    }

    // Regression: a cancel that landed between the last stage edge and the publish let the request finish anyway.
    [Fact]
    public void Cancel_RightAfterDecodeReturns_NeverFinishesAndRunsCancelledOnce()
    {
        using var scheduler = new StreamingScheduler(OneThread);
        for (var i = 0; i < 2_000; i++)
        {
            var work = new RecordingWork(i, []);
            var request = scheduler.Enqueue(work, priority: 0f, bytes: 1);
            Eventually.Until(() => work.Decoded, "the decode returns");

            Assert.True(scheduler.Cancel(request));
            Eventually.Until(() => work.CancelCount == 1 && scheduler.Stats.Running == 0, "the cancel runs");
            Assert.False(scheduler.TryTakeFinished(out _, out _));
            Assert.Equal(new StreamingStats(), scheduler.Stats);
        }
    }

    // Regression: the head of the queue waited for the budget, and cancelling or lowering it left a request that fits
    // with no thread woken to run it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThrottledHead_CancelledOrLowered_TheNextRequestThatFitsRuns(bool cancel)
    {
        using var scheduler = new StreamingScheduler(OneThread with { BudgetBytes = 100 });
        scheduler.Enqueue(new RecordingWork(0, []), priority: 3f, bytes: 60);
        var head = scheduler.Enqueue(new RecordingWork(1, []), priority: 2f, bytes: 50);
        scheduler.Enqueue(new RecordingWork(2, []), priority: 1f, bytes: 10);
        Eventually.Until(() => scheduler.Stats is { Finished: 1, IsThrottled: true }, "the head waits for the budget");

        Assert.True(cancel ? scheduler.Cancel(head) : scheduler.SetPriority(head, 0f));
        Eventually.Until(() => scheduler.Stats.Finished == 2, "the request that fits runs");
    }

    // Queuing, re-prioritising, cancelling, taking and releasing run every Frame on the owner thread.
    [Fact]
    public void OwnerCalls_AfterWarmUp_AllocateNothing()
    {
        using var scheduler = new StreamingScheduler(OneThread);
        var kept = new RecordingWork(0, []);
        var dropped = new RecordingWork(1, []);
        StreamingRequest finished = default;
        Func<bool> taken = () => scheduler.TryTakeFinished(out finished, out _);

        Allocations.AssertNone(() =>
        {
            var request = scheduler.Enqueue(kept, priority: 1f, bytes: 1024);
            scheduler.SetPriority(request, 2f);
            Assert.True(scheduler.Cancel(scheduler.Enqueue(dropped, priority: 0f, bytes: 1024)));
            Eventually.Until(taken, "the kept request finishes");
            scheduler.Release(finished);
        });
    }

    private static int TakeAll(StreamingScheduler scheduler, List<int> finished)
    {
        while (scheduler.TryTakeFinished(out var request, out var work))
        {
            finished.Add(((RecordingWork)work).Id);
            scheduler.Release(request);
        }

        return finished.Count;
    }

    private sealed class RecordingWork(int id, List<int> reads, ManualResetEventSlim? gate = null) : IStreamingWork
    {
        private int _cancelCount;
        private bool _decoded;

        public int Id => id;

        public int CancelCount => Volatile.Read(ref _cancelCount);

        public void Read()
        {
            lock (reads)
            {
                reads.Add(id);
            }

            gate?.Wait();
        }

        public bool Decoded => Volatile.Read(ref _decoded);

        public void Decode() => Volatile.Write(ref _decoded, true);

        public void Cancelled() => Interlocked.Increment(ref _cancelCount);
    }
}
