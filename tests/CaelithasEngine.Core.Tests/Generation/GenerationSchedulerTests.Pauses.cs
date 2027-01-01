using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Core.Tests.Generation;

// An ordinary run gives its thread back at a pause point while something of a higher band waits for it, and goes on
// afterwards with the same bits.
public sealed partial class GenerationSchedulerTests
{
    // With one thread, with all but the kept one busy, and with more runs than play has threads, as after a menu closed.
    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(4, 4, 1)]
    [InlineData(3, 6, 1)]
    public void PausePoint_WorkOfAHigherBandWaits_RunsItAndThenGoesOn(int threads, int boosted, int kept)
    {
        var generator = new LoopGenerator { IsStepped = true };
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = threads, BoostedThreads = boosted, GroundThreads = kept, Priority = ThreadPriority.Normal }) { Boosted = true };
        using var scheduler = new GenerationScheduler(OneThread, pool: pool);
        using var assets = pool.AddLane(GenerationBand.Assets);
        using var placement = pool.AddLane(GenerationBand.Placement);
        var (rival, behind, urgent) = (new GatedWork(), new GatedWork(), new GatedWork());
        var sink = new RecordingSink();
        var queue = scheduler.Add(generator, sink);
        var runs = boosted - kept;
        try
        {
            for (var seed = 1; seed <= runs; seed++)
            {
                queue.Request(Recipe(seed), 1f, out _);
            }

            Eventually.Until(() => generator.Inside == runs, "every place is taken");
            pool.Boosted = false;

            // A better priority in its own band is no reason to pause: the two would take turns.
            var better = assets.Enqueue(rival, 2f);
            assets.Enqueue(behind, 0f);
            var chunks = generator.Chunks;
            generator.Step();
            Eventually.Until(() => generator.Chunks == chunks + runs, "all go on");
            Assert.False(rival.HasStarted, "a better priority waits");
            assets.Cancel(better);

            placement.Enqueue(urgent, 0f);
            generator.Step();
            Eventually.Until(() => urgent.HasStarted, "the urgent work starts after one chunk");
            Eventually.Until(() => generator.Inside == threads - kept - 1, "as many as there are places left go on");

            urgent.Open();
            for (var left = generator.Left; left == generator.Left;)
            {
                generator.Step();
                Assert.False(behind.HasStarted, "a run that paused goes on before what ranks behind it");
            }
        }
        finally
        {
            Array.ForEach([rival, behind, urgent], work => work.Open());
            generator.Run();
        }

        Eventually.Until(() => Drain(scheduler, sink) == runs, "every run integrates");
        for (var i = 0; i < runs; i++)
        {
            Assert.Equal(generator.Generate(Recipe(sink.Seeds[i]), new GenContext(new GenScratch(0))), sink.Outputs[i]);
        }
    }

    // A Bake's next stage once waited for a whole material, 2 s, whenever those had every thread.
    [Fact]
    public void PausePoint_ARunOfSeveralThreadsWaits_LetsItStart()
    {
        var (maps, bake) = (new LoopGenerator { IsStepped = true }, new LoopGenerator { IsStepped = true });
        using var pool = Pool(2, kept: 0, team: 1);
        using var ordinary = new GenerationScheduler(OneThread with { Band = GenerationBand.Placement }, pool: pool);
        using var team = Team(pool);
        var (sink, bakes) = (new RecordingSink(), new RecordingSink());
        var queue = ordinary.Add(maps, sink);
        try
        {
            queue.Request(Recipe(1), 1f, out _);
            queue.Request(Recipe(2), 1f, out _);
            Eventually.Until(() => maps.Inside == 2, "both threads are taken");
            team.Add(bake, bakes).Request(Recipe(3), 1f, out _);
            maps.Step();
            Eventually.Until(() => bake.Inside == 1, "the Bake's stage starts after one chunk");
            Eventually.Until(() => maps.Inside == 1, "one of the others goes on");
        }
        finally
        {
            maps.Run();
            bake.Run();
        }

        Eventually.Until(() => Drain(ordinary, sink) + Drain(team, bakes) == 3, "all integrate");
    }

    // While it sleeps at a pause point a run can be cancelled, and ends at once though its place is taken. When the pool
    // ends it goes on to its end, as everything queued does.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PausePoint_CancelledOrDisposedWhileItSleeps_Ends(bool isCancelled)
    {
        var generator = new LoopGenerator { IsStepped = true };
        var pool = Pool(1, kept: 0, team: 1);
        using var scheduler = new GenerationScheduler(OneThread, pool: pool);
        var placement = pool.AddLane(GenerationBand.Placement);
        var urgent = new GatedWork();
        var queue = scheduler.Add(generator, new RecordingSink());
        try
        {
            queue.Request(Recipe(1), 1f, out var request);
            Eventually.Until(() => generator.Inside == 1, "a chunk runs");
            placement.Enqueue(urgent, 1f);
            generator.Run();
            Eventually.Until(() => urgent.HasStarted, "the only thread has the urgent work");
            Assert.Equal(0, generator.Left);
            if (isCancelled)
            {
                queue.Withdraw(request);
                Eventually.Until(() => generator.Left == 1, "the run ends while the urgent work goes on");
            }
        }
        finally
        {
            urgent.Open();
            generator.Run();
        }

        pool.Dispose();
        Assert.Equal(1, generator.Left);
        Assert.Equal(0, pool.Stats.Queued + pool.Stats.Running);
    }
}
