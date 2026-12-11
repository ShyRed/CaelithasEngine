using Brutal.Concurrency.Jobs;
using CaelithasEngine.Core.Jobs;

namespace CaelithasEngine.Core.Tests.Jobs;

// Serial: holds an allocation test (docs/design/testing-and-ci.md).
[Collection(SerialTests.Name)]
public sealed class JobGraphTests
{
    private readonly JobScheduler _scheduler = new(2, nameof(JobGraphTests), ThreadPriority.Normal);
    private readonly Stamps _stamps = new();

    [Fact]
    public void Run_RunsEveryJobOnceAfterItsDependencies()
    {
        var graph = new JobGraph(_scheduler);
        var (a, b, c, d, independent) = (Job(), Job(), Job(), Job(), Job());
        var ha = graph.Add(a);
        var hb = graph.Add(b, ha);
        var hc = graph.Add(c, ha);
        graph.Add(d, [hb, hc]);
        graph.Add(independent);

        graph.Run();

        Assert.All([a, b, c, d, independent], job => Assert.Equal(1, job.Runs));
        Assert.True(
            a.Finished < b.Started && a.Finished < c.Started && b.Finished < d.Started && c.Finished < d.Started,
            "A job started before one of its dependencies finished.");
    }

    [Fact]
    public void Run_JobThrows_RethrowsOnTheOwnerAndSkipsLaterWaves()
    {
        var graph = new JobGraph(_scheduler);
        var after = Job();
        var failing = graph.Add(new ThrowingJob());
        graph.Add(after, failing);

        var failure = Assert.Throws<InvalidOperationException>(graph.Run);

        Assert.Equal((ThrowingJob.Message, 0), (failure.Message, after.Runs));
    }

    [Fact]
    public void Add_DependencyFromBeforeClear_FailsNamingTheFix()
    {
        var graph = new JobGraph(_scheduler);
        var stale = graph.Add(Job());
        graph.Clear();

        var failure = Assert.Throws<ArgumentException>(() => graph.Add(Job(), stale));

        Assert.Contains("Clear", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_RebuiltEveryTick_AllocatesNothing()
    {
        var graph = new JobGraph(_scheduler);
        var jobs = Enumerable.Range(0, 8).Select(_ => Job()).ToArray();

        Allocations.AssertNone(() =>
        {
            graph.Clear();
            var root = graph.Add(jobs[0]);
            for (var i = 1; i < jobs.Length; i++)
            {
                graph.Add(jobs[i], root);
            }

            graph.Run();
        });
    }

    private RecordingJob Job() => new(_stamps);

    private sealed class Stamps
    {
        private long _next;

        public long Take() => Interlocked.Increment(ref _next);
    }

    private sealed class RecordingJob(Stamps stamps) : IJob
    {
        public int Runs { get; private set; }

        public long Started { get; private set; }

        public long Finished { get; private set; }

        public void Run()
        {
            Started = stamps.Take();
            Runs++;
            Finished = stamps.Take();
        }
    }

    private sealed class ThrowingJob : IJob
    {
        public const string Message = "the job failed";

        public void Run() => throw new InvalidOperationException(Message);
    }
}
