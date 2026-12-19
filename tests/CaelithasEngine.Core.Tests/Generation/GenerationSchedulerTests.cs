using System.Buffers;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Core.Tests.Generation;

/// <summary>
/// The Generation Scheduler runs the best requested Recipe first, runs a Recipe asked for twice once, never integrates
/// or caches a withdrawn one, ignores a requester whose run already integrated, serves an earlier run's output from the Asset Cache, builds a failing Recipe once, stops
/// integrating at its per-Frame budget, starts no Recipe while the Authority catches up, and allocates nothing per request once warm.
/// </summary>
// Serial: holds an allocation test (docs/design/testing-and-ci.md). The cache folder is a real temporary one.
[Collection(SerialTests.Name)]
public sealed class GenerationSchedulerTests : IDisposable
{
    private static readonly GenerationOptions OneThread = new() { Threads = 1, Priority = ThreadPriority.Normal, ScratchBytes = 4096 };

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Integrate_RequestsAtManyPriorities_GeneratesTheBestFirst()
    {
        var generator = new GatedGenerator();
        using var scheduler = new GenerationScheduler(OneThread);
        var sink = new RecordingSink();
        var queue = scheduler.Add(generator, sink);
        try
        {
            // The first holds the only thread, so the rest queue up and run by priority: nearer and larger first.
            queue.Request(Recipe(0), priority: 0.001f, out _);
            Eventually.Until(() => generator.Started == 1, "the first Recipe starts");
            queue.Request(Recipe(1), priority: 0.02f, out _);
            queue.Request(Recipe(2), priority: 0.2f, out _);
            queue.Request(Recipe(3), priority: 0.002f, out var raised);
            queue.Request(Recipe(4), priority: 0.05f, out _);
            queue.Request(Recipe(1), priority: 0.1f, out _); // a second requester, nearer: raises it
            Assert.True(queue.SetPriority(raised, 1f));
        }
        finally
        {
            generator.Gate.Set();
        }

        Eventually.Until(() => Drain(scheduler, sink) == 5, "all five integrate");

        Assert.Equal([0, 3, 2, 1, 4], sink.Seeds);
        Assert.Equal(0, queue.Requested);
    }

    // A Ladder (ADR 0031): its coarse rung runs ahead of every fine request, whatever their priorities, and integrates
    // before its own fine rung; a fine rung that lands first withdraws the coarse one, which never integrates.
    [Fact]
    public void RequestLadder_CoarseRungIntegratesBeforeEveryFineOne_AndAFineRungLandingFirstWithdrawsIt()
    {
        var generator = new GatedGenerator();
        using var scheduler = new GenerationScheduler(OneThread);
        var sink = new RecordingSink();
        var queue = scheduler.Add(generator, sink);
        queue.Request(Recipe(0), 1f, out _);
        Eventually.Until(() => generator.Started == 1, "the first Recipe holds the only thread");
        queue.Request(Recipe(1), priority: 10f, out _);
        Assert.True(queue.RequestLadder([Recipe(2), Recipe(3)], priority: 0.1f, out var ladder));
        Assert.True(queue.SetPriority(ladder, 0.2f));
        generator.Gate.Set();

        Eventually.Until(() => Drain(scheduler, sink) == 4, "all four integrate");
        Assert.Equal([0, 2, 1, 3], sink.Seeds);
        Assert.False(queue.Withdraw(ladder), "its last rung integrated");

        // The fine rung is already running when the Ladder asks for it, so it lands first.
        generator.Gate.Reset();
        queue.Request(Recipe(5), 1f, out _);
        Eventually.Until(() => generator.Started == 5, "the fine Recipe holds the only thread");
        Assert.True(queue.RequestLadder([Recipe(4), Recipe(5)], 1f, out _));
        generator.Gate.Set();

        Eventually.Until(() => Drain(scheduler, sink) == 5, "the fine rung integrates");
        Assert.Equal(0, queue.Requested);
        Assert.Equal([0, 2, 1, 3, 5], sink.Seeds);
    }

    // The throttle: while the Authority runs catch-up Ticks the host's Generation pool is held. A run already generating
    // completes, but a Recipe requested meanwhile starts only once the Ticks have caught up.
    [Fact]
    public void Integrate_WhileTheAuthorityCatchesUp_FinishesTheRunningRecipeAndStartsNoneUntilCaughtUp()
    {
        var generator = new GatedGenerator();
        var sink = new RecordingSink();
        using var host = TestHost.Start(builder => builder.Workers = builder.Workers with { GenerationThreads = 1 });
        using var scheduler = new GenerationScheduler(OneThread, pool: host.Game.Generation);
        var queue = scheduler.Add(generator, sink);
        var seen = new List<string>();
        host.Authority.Add(new FirstTick(() =>
        {
            seen.Add($"held {host.Game.Generation.IsHeld}");
            generator.Gate.Set();
            Eventually.Until(() => Drain(scheduler, sink) == 1, "the running Recipe completes");
            queue.Request(Recipe(2), 1f, out _);
            seen.Add($"queued {scheduler.Stats.Queued}, started {generator.Started}");
        }));
        queue.Request(Recipe(1), 1f, out _);
        Eventually.Until(() => generator.Started == 1, "the first Recipe starts");

        Assert.Equal(3, host.Authority.RunTicks(3)); // three Ticks due at once: two catch-up Ticks

        Assert.Equal(["held True", "queued 1, started 1"], seen);
        Assert.Equal(2, host.Authority.CatchUpTicks);
        Assert.False(host.Game.Generation.IsHeld);
        Eventually.Until(() => Drain(scheduler, sink) == 2, "the second Recipe runs once caught up");
        Assert.Equal([1, 2], sink.Seeds);
    }

    // Requesters of one Recipe share one run, inline or on a worker; it ends only when the last one withdraws.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Request_SameRecipeTwice_GeneratesOnceUntilTheLastRequesterWithdraws(bool inline)
    {
        var generator = new GatedGenerator();
        generator.Gate.Set();
        using var scheduler = new GenerationScheduler(OneThread);
        var sink = new RecordingSink();
        var queue = scheduler.Add(generator, sink, inline: inline);

        Assert.True(queue.Request(Recipe(7), 1f, out var first));
        Assert.True(queue.Request(Recipe(7), 2f, out var second));
        Assert.Equal(first.Key, second.Key);
        Assert.Equal(generator.Key(Recipe(7)), first.Key);
        Assert.True(queue.Withdraw(first), "one requester is left");
        Assert.False(queue.Withdraw(first), "the same requester twice");
        Assert.True(queue.IsRequested(first.Key));

        Eventually.Until(() => Drain(scheduler, sink) == 1, "the Recipe integrates once");
        Assert.Equal(1, generator.Finished);
        Assert.Equal([7], sink.Seeds);
        Assert.Equal(Expected(7), sink.Outputs[0]);

        // Both requesters gone before it integrates: it never does.
        queue.Request(Recipe(8), 1f, out var dropped);
        queue.Request(Recipe(8), 1f, out var alsoDropped);
        Assert.True(queue.Withdraw(dropped));
        Assert.True(queue.Withdraw(alsoDropped));
        Assert.False(queue.Withdraw(alsoDropped));
        Assert.False(queue.IsRequested(dropped.Key));
        queue.Request(Recipe(9), 1f, out _);
        Eventually.Until(() => Drain(scheduler, sink) == 2, "the next Recipe integrates");
        Assert.Equal([7, 9], sink.Seeds);
    }

    // Regression: a requester whose run already integrated withdrew a later requester's new run of the same Recipe.
    [Fact]
    public void Withdraw_AfterItsRunIntegrated_LeavesALaterRequestersRunAlone()
    {
        var generator = new GatedGenerator();
        generator.Gate.Set();
        using var scheduler = new GenerationScheduler(OneThread);
        var sink = new RecordingSink();
        var queue = scheduler.Add(generator, sink);
        queue.Request(Recipe(4), 1f, out var earlier);
        Eventually.Until(() => Drain(scheduler, sink) == 1, "the earlier requester's run integrates");

        generator.Gate.Reset();
        try
        {
            queue.Request(Recipe(4), 1f, out var later);
            Assert.False(queue.Withdraw(earlier), "its run was integrated");
            Assert.True(queue.IsRequested(later.Key));
        }
        finally
        {
            generator.Gate.Set();
        }

        Eventually.Until(() => Drain(scheduler, sink) == 2, "the later requester's run integrates");
        Assert.Equal([4, 4], sink.Seeds);
    }

    [Fact]
    public void Withdraw_QueuedGeneratingOrGenerated_NeverIntegratesNorWritesTheCache()
    {
        var cache = Cache();
        var generator = new GatedGenerator();
        using var scheduler = new GenerationScheduler(OneThread, cache);
        var sink = new RecordingSink();
        var queue = scheduler.Add(generator, sink, BytesCodec.Instance);
        GenerationRequest generating, queued, generated;
        try
        {
            queue.Request(Recipe(0), 4f, out generating);
            Eventually.Until(() => generator.Started == 1, "the first Recipe starts");
            queue.Request(Recipe(1), 3f, out queued);
            queue.Request(Recipe(2), 2f, out _);
            queue.Request(Recipe(3), 1f, out generated);

            Assert.True(queue.Withdraw(generating), "generating");
            Assert.True(queue.Withdraw(queued), "queued");
        }
        finally
        {
            generator.Gate.Set();
        }

        // Recipe 3 ends after Recipe 2; withdraw it once it waits for Integration.
        Eventually.Until(() => scheduler.Stats.Finished == 2, "Recipes 2 and 3 are generated");
        Assert.True(queue.Withdraw(generated), "generated");
        Eventually.Until(() => Drain(scheduler, sink) == 1, "the one live Recipe integrates");

        Assert.Equal([2], sink.Seeds);
        Assert.Equal(1, generator.Cancelled);
        Assert.False(cache.TryRead(CacheKey(generator, 0), out _), "a Recipe cancelled while generating is not cached");
        Assert.False(cache.TryRead(CacheKey(generator, 1), out _), "a queued Recipe never generated");
        Assert.True(cache.TryRead(CacheKey(generator, 2), out _));
    }

    [Fact]
    public void Request_GeneratedInAnEarlierRun_HitsTheCacheWithTheSameBytes()
    {
        var generator = new GatedGenerator();
        generator.Gate.Set();
        var generated = new RecordingSink();
        using (var first = new GenerationScheduler(OneThread, Cache()))
        {
            first.Add(generator, generated, BytesCodec.Instance).Request(Recipe(5), 1f, out _);
            Eventually.Until(() => Drain(first, generated) == 1, "the first run generates");
        }

        var cache = Cache();
        var read = new RecordingSink();
        using var later = new GenerationScheduler(OneThread, cache);
        later.Add(generator, read, BytesCodec.Instance).Request(Recipe(5), 1f, out _);
        Eventually.Until(() => Drain(later, read) == 1, "the later run integrates");

        Assert.Equal(1, generator.Finished);
        Assert.Equal(1, cache.Stats.Hits);
        Assert.Equal(Expected(5), read.Outputs[0]);
        Assert.Equal(generated.Outputs[0], read.Outputs[0]);
    }

    [Fact]
    public void Integrate_GeneratorThrows_LogsOnceAndRefusesTheRecipeUntilWithdrawn()
    {
        var generator = new GatedGenerator { Throws = 9 };
        generator.Gate.Set();
        using var logs = new RecordingLoggerProvider();
        using var scheduler = new GenerationScheduler(OneThread, logger: logs.CreateLogger("Generation"));
        var sink = new RecordingSink();
        var queue = scheduler.Add(generator, sink);

        queue.Request(Recipe(9), 1f, out var broken);
        queue.Request(Recipe(9), 1f, out var alsoBroken);
        Eventually.Until(() => scheduler.Stats.Finished == 1, "the Recipe ends");

        Assert.Equal(0, scheduler.Integrate());
        Assert.Empty(sink.Seeds);
        Assert.Equal(LogLevel.Error, Assert.Single(logs.Entries).Level);
        Assert.True(queue.HasFailed(broken.Key));
        Assert.False(queue.Request(Recipe(9), 1f, out _));

        // The failure lasts until both requesters of the failed run withdraw.
        Assert.True(queue.Withdraw(broken));
        Assert.False(queue.Withdraw(broken), "the same requester twice");
        Assert.True(queue.HasFailed(broken.Key));
        Assert.True(queue.Withdraw(alsoBroken), "forgets the failure");
        Assert.False(queue.HasFailed(broken.Key));
        Assert.True(queue.Request(Recipe(9), 1f, out _));
        Eventually.Until(() => generator.Failed == 2, "the Recipe runs again");
    }

    [Theory]
    [InlineData(1.0, 0.4, 3, 2)] // at 0, 0.4 and 0.8 ms; 1.2 ms is over
    [InlineData(1.0, 1.5, 1, 1)] // one integration over the budget still fits
    public void Integrate_SlowSink_StopsAtTheBudgetButTakesAtLeastOne(double budgetMs, double costMs, int first, int second)
    {
        var time = new FakeTimeProvider();
        var generator = new GatedGenerator();
        generator.Gate.Set();
        using var scheduler = new GenerationScheduler(OneThread with { IntegrationBudget = TimeSpan.FromMilliseconds(budgetMs) }, time: time);
        var queue = scheduler.Add(generator, new RecordingSink(time, TimeSpan.FromMilliseconds(costMs)));
        for (var i = 0; i < 5; i++)
        {
            queue.Request(Recipe(i), -i, out _);
        }

        Eventually.Until(() => scheduler.Stats.Finished == 5, "all five generate");

        Assert.Equal(first, scheduler.Integrate());
        Assert.Equal(second, scheduler.Integrate());
    }

    [Fact]
    public void RequestWithdrawAndIntegrate_SteadyState_AllocateNothing()
    {
        var generator = new GatedGenerator();
        generator.Gate.Set();
        using var scheduler = new GenerationScheduler(OneThread, Cache());
        var sink = new CountingSink();
        var queue = scheduler.Add(generator, sink, BytesCodec.Instance);
        var round = 0;

        // Each Frame: one Recipe asked for twice and raised, one withdrawn; integrate until the kept one arrives.
        Allocations.AssertNone(() =>
        {
            var kept = Recipe(1_000 + round);
            var dropped = Recipe(-1_000 - round);
            round++;
            queue.Request(kept, 0.1f, out var request);
            queue.Request(dropped, 0.2f, out var droppedRequest);
            queue.Request(kept, 0.3f, out _);
            queue.SetPriority(request, 0.4f);
            queue.Withdraw(droppedRequest);
            var spinner = default(SpinWait);
            for (var spins = 0; sink.Count < round; spins++)
            {
                if (spins == 1_000_000)
                {
                    throw new TimeoutException("The kept Recipe never integrated.");
                }

                scheduler.Integrate();
                spinner.SpinOnce();
            }
        }, runs: 20);

        Assert.Equal(round, sink.Count);
    }

    private static BytesRecipe Recipe(int seed) => new(Seed.From((ulong)(uint)seed), Length: 16);

    // What the generator below gives for a Recipe, worked out independently of it.
    private static byte[] Expected(int seed)
    {
        var bytes = new byte[16];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)(seed + (i * 3));
        }

        return bytes;
    }

    private static AssetCacheKey CacheKey(GatedGenerator generator, int seed) =>
        GenerationScheduler.CacheKey(generator, generator.Key(Recipe(seed)));

    private static int Drain(GenerationScheduler scheduler, RecordingSink sink)
    {
        scheduler.Integrate();
        return sink.Seeds.Count;
    }

    private AssetCache Cache() =>
        new(new AssetCacheOptions { Directory = _folder.Path }, NullLogger.Instance, TimeProvider.System);

    private readonly record struct BytesRecipe(Seed Seed, int Length) : IRecipe
    {
        public void Write(ref RecipeWriter writer)
        {
            writer.Write(Seed);
            writer.Write(Length);
        }
    }

    /// <summary>Fills a Recipe's bytes after waiting at a gate; counts runs started, finished, failed and cancelled.</summary>
    private sealed class GatedGenerator : Generator<BytesRecipe, byte[]>
    {
        private int _started;
        private int _finished;
        private int _failed;
        private int _cancelled;

        public int? Throws { get; init; }

        public ManualResetEventSlim Gate { get; } = new();

        public int Started => Volatile.Read(ref _started);

        public int Finished => Volatile.Read(ref _finished);

        public int Failed => Volatile.Read(ref _failed);

        public int Cancelled => Volatile.Read(ref _cancelled);

        public override string Id => "gated-bytes";

        public override int Version => 1;

        public override byte[] Generate(in BytesRecipe recipe, in GenContext context)
        {
            Interlocked.Increment(ref _started);
            Eventually.Until(() => Gate.IsSet, "the test opens the gate");
            if (context.Cancellation.IsCancellationRequested)
            {
                Interlocked.Increment(ref _cancelled);
                context.ThrowIfCancelled();
            }

            var seed = (int)recipe.Seed.Value;
            if (seed == Throws)
            {
                Interlocked.Increment(ref _failed);
                throw new InvalidOperationException("A broken Recipe.");
            }

            var bytes = new byte[recipe.Length];
            for (var i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)(seed + (i * 3));
            }

            Interlocked.Increment(ref _finished);
            return bytes;
        }
    }

    /// <summary>A Tick System that runs an action in its first Tick only.</summary>
    private sealed class FirstTick(Action action) : ITickSystem
    {
        private bool _ran;

        public void Tick(in TickContext tick)
        {
            if (!_ran)
            {
                _ran = true;
                action();
            }
        }
    }

    private sealed class BytesCodec : IOutputCodec<byte[]>
    {
        public static readonly BytesCodec Instance = new();

        public void Write(byte[] output, IBufferWriter<byte> writer) => writer.Write(output);

        public byte[] Read(ReadOnlySpan<byte> bytes) => bytes.ToArray();
    }

    /// <summary>Records what it integrates, each taking a fixed time on a fake clock.</summary>
    private sealed class RecordingSink(FakeTimeProvider? time = null, TimeSpan cost = default) : IGenerationSink<BytesRecipe, byte[]>
    {
        public List<int> Seeds { get; } = [];

        public List<byte[]> Outputs { get; } = [];

        public void Integrate(UInt128 key, in BytesRecipe recipe, byte[] output)
        {
            Seeds.Add((int)recipe.Seed.Value);
            Outputs.Add(output);
            time?.Advance(cost);
        }
    }

    private sealed class CountingSink : IGenerationSink<BytesRecipe, byte[]>
    {
        public int Count { get; private set; }

        public void Integrate(UInt128 key, in BytesRecipe recipe, byte[] output) => Count++;
    }
}
