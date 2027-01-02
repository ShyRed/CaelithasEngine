using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Core.Tests.Generation;

// Runs that take several threads (GenerationOptions.Team): the same bits on any number of them, giving way to whoever
// ranks ahead within one chunk, holding, and ending cleanly by every path.
public sealed partial class GenerationSchedulerTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void For_AnyThreadsWhileOthersComeAndGo_GivesTheBitsOfOneThread(int threads)
    {
        var generator = new LoopGenerator();
        using var pool = Pool(threads, kept: 0, team: threads);
        using var scheduler = Team(pool);
        using var ground = pool.AddLane(GenerationBand.Ground);
        var sink = new RecordingSink();
        var queue = scheduler.Add(generator, sink);
        for (var seed = 0; seed < 4; seed++)
        {
            queue.Request(Recipe(seed), seed, out _);
        }

        Eventually.Until(
            () =>
            {
                if (pool.Stats.Queued + pool.Stats.Finished < 8)
                {
                    ground.Enqueue(new GatedWork(isOpen: true), 1f);
                }

                while (ground.TryTakeFinished(out var done, out _))
                {
                    ground.Release(done);
                }

                return Drain(scheduler, sink) == 4;
            },
            "all four integrate");

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(generator.Generate(Recipe(sink.Seeds[i]), new GenContext(new GenScratch(0))), sink.Outputs[i]);
        }
    }

    // A Bake's working arrays are megabytes: made anew for each run, their collection stops the game (#398).
    [Fact]
    public void Rent_RunAfterRun_ReusesTheMemoryAndTakesItFromTheRunBefore()
    {
        const int Count = 1 << 20;
        var generator = new RentingGenerator(Count);
        using var pool = Pool(1, kept: 0, team: 1);
        using var scheduler = Team(pool);
        var sink = new RecordingSink();
        var queue = scheduler.Add(generator, sink);
        for (var run = 1; run <= 3; run++)
        {
            queue.Request(Recipe(run), 1f, out _);
            Eventually.Until(() => Drain(scheduler, sink) == run, "the run integrates");
        }

        Assert.InRange(generator.Allocated[0], Count, 2 * Count);
        // Not 0: a collection meanwhile counts the rest of the thread's allocation buffer, up to 8 KB, as allocated.
        Assert.All(generator.Allocated.Skip(1), bytes => Assert.InRange(bytes, 0, 64 << 10));
        Assert.Throws<ObjectDisposedException>(() => generator.Rented.Span[0]);
    }

    // Waiting work that ranks ahead starts once every chunk that runs has ended; the thread comes back after it. In the
    // first row two threads stand idle, kept, while the waiting request may not take them. Without kept threads the run's
    // own thread gives way to the ground.
    [Theory]
    [InlineData(10, 2, 4, 4, GenerationBand.Placement)]
    [InlineData(4, 0, 2, 2, GenerationBand.Placement)]
    [InlineData(2, 0, 1, 1, GenerationBand.Ground)]
    [InlineData(1, 0, 1, 0, GenerationBand.Ground)]
    public void For_WorkThatRanksAheadWaits_GetsAThreadAtTheNextChunk(int threads, int kept, int team, int others, GenerationBand band)
    {
        var generator = new LoopGenerator { IsStepped = true };
        using var pool = Pool(threads, kept, team);
        using var scheduler = Team(pool);
        using var assets = pool.AddLane(GenerationBand.Assets);
        using var ahead = pool.AddLane(band);
        GatedWork[] running = [.. Enumerable.Range(0, others).Select(_ => new GatedWork())];
        var (urgent, behind) = (new GatedWork(), new GatedWork());
        var sink = new RecordingSink();
        try
        {
            Array.ForEach(running, work => assets.Enqueue(work, 1f));
            Eventually.Until(() => running.All(work => work.HasStarted), "the other work runs");
            scheduler.Add(generator, sink).Request(Recipe(1), 1f, out _);
            Eventually.Until(() => generator.Inside == team, "the run has all its threads");

            assets.Enqueue(behind, 1f);
            ahead.Enqueue(urgent, 1f);
            generator.Step();
            Eventually.Until(() => urgent.HasStarted, "the urgent work starts after one chunk");
            Eventually.Until(() => generator.Inside == team - 1, "the rest go on");
            Assert.False(behind.HasStarted, "work behind the run waits");

            urgent.Open();
            generator.Step();
            Eventually.Until(() => generator.Inside == team, "the thread comes back");
            Assert.False(behind.HasStarted, "work behind the run still waits");
        }
        finally
        {
            Array.ForEach([.. running, urgent, behind], work => work.Open());
            generator.Run();
        }

        Eventually.Until(() => Drain(scheduler, sink) == 1, "the run integrates");
        Assert.Equal(generator.Generate(Recipe(1), new GenContext(new GenScratch(0))), sink.Outputs[0]);
        Assert.Equal(team, generator.MostInside);
    }

    // The run's own thread leaves its place to waiting ground, and has it back before anything else. It once queued behind a
    // whole forest then, so a Bake of 9 s took 41 s.
    [Theory]
    [InlineData(3, 1)]
    [InlineData(1, 0)]
    public void For_GroundAndPlacementWait_TheRunGoesOnBeforeThePlacement(int threads, int kept)
    {
        var generator = new LoopGenerator { IsStepped = true };
        using var pool = Pool(threads, kept, team: 1);
        using var scheduler = Team(pool);
        using var assets = pool.AddLane(GenerationBand.Assets);
        using var ground = pool.AddLane(GenerationBand.Ground);
        using var placement = pool.AddLane(GenerationBand.Placement);
        var (running, chunk, nextChunk, tree) = (new GatedWork(), new GatedWork(), new GatedWork(), new GatedWork());
        var sink = new RecordingSink();
        try
        {
            if (kept > 0)
            {
                assets.Enqueue(running, 1f);
                ground.Enqueue(chunk, 1f);
                Eventually.Until(() => running.HasStarted && chunk.HasStarted, "the other places are taken");
            }

            var queue = scheduler.Add(generator, sink);
            queue.Request(Recipe(1), 1f, out _);
            Eventually.Until(() => generator.Inside == 1, "a chunk of the run goes");
            var chunks = generator.Chunks;

            // A game's own Ground work ranks ahead of the chunk, but its lane is no kept one.
            placement.Enqueue(new GatedWork(isOpen: true), 2f, GenerationBand.Ground);
            ground.Enqueue(nextChunk, 1f);
            placement.Enqueue(tree, 1f);

            // More urgent, so it goes on in the first one's place; not with a single thread, where that waits for the tree.
            queue.Request(Recipe(2), 2f, out _);
            generator.Step();
            Eventually.Until(() => nextChunk.HasStarted, "the run stands aside for the ground");
            Assert.Equal(0, generator.Inside);
            nextChunk.Open();
            Eventually.Until(() => generator.Chunks > chunks && generator.InsideOf(kept == 0 ? 1 : 2) == 1, "a run goes on");
            Assert.False(tree.HasStarted, "the placement waits");
        }
        finally
        {
            Array.ForEach([running, chunk, nextChunk, tree], work => work.Open());
            generator.Run();
        }

        Eventually.Until(() => Drain(scheduler, sink) == 2, "both runs integrate");
    }

    // However many placements wait, one run goes on: the more urgent one that took over, the one that stood aside for it, and
    // the next request of a chain, each with a place that the placements had asked for first.
    [Fact]
    public void For_PlacementsWait_OneRunAlwaysGoesOn()
    {
        var generator = new LoopGenerator { IsStepped = true };
        using var pool = Pool(3, kept: 1, team: 1);
        using var scheduler = Team(pool);
        using var placement = pool.AddLane(GenerationBand.Placement);
        GatedWork[] trees = [.. Enumerable.Range(0, 4).Select(_ => new GatedWork())];
        var sink = new RecordingSink();
        var queue = scheduler.Add(generator, sink);
        try
        {
            queue.Request(Recipe(1), 1f, out var first);
            Eventually.Until(() => generator.InsideOf(1) == 1, "the first run goes");
            Array.ForEach(trees, tree => placement.Enqueue(tree, 1f));
            Eventually.Until(() => trees[0].HasStarted, "the other place is taken");

            queue.Request(Recipe(2), 2f, out var urgent);
            generator.Step();
            Eventually.Until(() => generator.InsideOf(2) == 1, "the more urgent run takes over");
            queue.Withdraw(urgent);
            generator.Step();
            Eventually.Until(() => generator.InsideOf(1) == 1, "the first goes on");
            queue.Request(Recipe(3), 1f, out _);
            queue.Withdraw(first);
            generator.Step();
            Eventually.Until(() => generator.InsideOf(3) == 1, "the next one follows when it ends");
            Assert.Equal(1, trees.Count(tree => tree.HasStarted));
        }
        finally
        {
            Array.ForEach(trees, tree => tree.Open());
            generator.Run();
        }

        Eventually.Until(() => Drain(scheduler, sink) == 1, "the last one integrates");
        Assert.Equal([3], sink.Seeds);
    }

    // When a menu closes, a run falls back to play's share within a chunk (#291). A more urgent run takes over within a
    // chunk too, and the first goes on after it with the same bits.
    [Fact]
    public void For_BoostEndsThenAMoreUrgentRunComes_ShrinksAndStandsAsideWithinAChunk()
    {
        var generator = new LoopGenerator { IsStepped = true };
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 4, BoostedThreads = 8, GroundThreads = 1, TeamThreads = 2, Priority = ThreadPriority.Normal }) { Boosted = true };
        using var scheduler = Team(pool);
        var sink = new RecordingSink();
        var queue = scheduler.Add(generator, sink);
        try
        {
            queue.Request(Recipe(1), 1f, out _);
            Eventually.Until(() => generator.Inside == 7, "all but the kept thread");
            pool.Boosted = false;
            generator.Step();
            Eventually.Until(() => generator.Inside == 2, "play's share");

            queue.Request(Recipe(2), 2f, out _);
            queue.Request(Recipe(3), 1f, out _); // no more urgent than the first: waits for its end
            generator.Step();
            Eventually.Until(() => generator.InsideOf(2) == 2, "the urgent run has both threads");
            Assert.Equal(0, generator.InsideOf(1));
            Assert.Equal(0, generator.InsideOf(3));
        }
        finally
        {
            generator.Run();
        }

        Eventually.Until(() => Drain(scheduler, sink) == 3, "all integrate");
        Assert.Equal(2, sink.Seeds[0]);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(generator.Generate(Recipe(sink.Seeds[i]), new GenContext(new GenScratch(0))), sink.Outputs[i]);
        }
    }

    // After a menu closes, Surface Chunks may still run on more threads than play has. A more urgent run can't start then, so
    // the one that goes stays, and hands over once there is room.
    [Fact]
    public void For_MoreUrgentRunWhileAboveTheLimit_TakesOverOnceThereIsRoom()
    {
        var generator = new LoopGenerator { IsStepped = true };
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 3, BoostedThreads = 6, GroundThreads = 1, TeamThreads = 1, BoostedTeamThreads = 1, Priority = ThreadPriority.Normal }) { Boosted = true };
        using var scheduler = Team(pool);
        using var ground = pool.AddLane(GenerationBand.Ground);
        GatedWork[] chunks = [.. Enumerable.Range(0, 4).Select(_ => new GatedWork())];
        var sink = new RecordingSink();
        var queue = scheduler.Add(generator, sink);
        try
        {
            queue.Request(Recipe(1), 1f, out _);
            Array.ForEach(chunks, chunk => ground.Enqueue(chunk, 1f));
            Eventually.Until(() => generator.Inside == 1 && chunks.All(chunk => chunk.HasStarted), "the boosted pool is busy");
            pool.Boosted = false;
            queue.Request(Recipe(2), 2f, out _);
            var before = generator.Chunks;
            generator.Step();
            Eventually.Until(() => generator.Chunks > before && generator.InsideOf(1) == 1, "the first run goes on");

            Array.ForEach(chunks, chunk => chunk.Open());
            Eventually.Until(() => pool.Stats.Running == 1, "only the run is left");
            generator.Step();
            Eventually.Until(() => generator.InsideOf(2) == 1, "the more urgent one takes over");
        }
        finally
        {
            Array.ForEach(chunks, chunk => chunk.Open());
            generator.Run();
        }

        Eventually.Until(() => Drain(scheduler, sink) == 2, "both integrate");
        Assert.Equal([2, 1], sink.Seeds);
    }

    // Held, as while the Authority catches up, a run starts no chunk, and a cancel ends it at once, asleep or not. The
    // longest stretch without a pause point is reported from the pool's clock.
    [Fact]
    public void For_Held_StartsNoChunkAndCanBeCancelled()
    {
        var time = new FakeTimeProvider();
        var generator = new LoopGenerator { IsStepped = true };
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 1, Priority = ThreadPriority.Normal, Time = time });
        using var scheduler = Team(pool);
        using var ground = pool.AddLane(GenerationBand.Ground);
        var sink = new RecordingSink();
        var queue = scheduler.Add(generator, sink);
        queue.Request(Recipe(1), 1f, out var held);
        Eventually.Until(() => generator.Inside == 1, "a chunk runs");
        pool.Hold(true);
        generator.Run();
        Eventually.Until(() => generator.Inside == 0, "the chunk ends");
        var chunks = generator.Chunks;
        queue.Withdraw(held);
        Eventually.Until(() => generator.Left == 1, "the cancelled run ends while held");
        Assert.Equal(chunks, generator.Chunks);

        // Asleep behind a Surface Chunk that never ends: a cancel still ends it.
        pool.Hold(false);
        generator.Reset();
        queue.Request(Recipe(2), 1f, out var asleep);
        Eventually.Until(() => generator.Inside == 1, "a chunk runs");
        var chunk = new GatedWork();
        ground.Enqueue(chunk, 1f);
        generator.Run();
        Eventually.Until(() => chunk.HasStarted, "the ground has the only thread");
        queue.Withdraw(asleep);
        Eventually.Until(() => generator.Left == 2, "the sleeping run ends");
        chunk.Open();

        Eventually.Until(() => scheduler.Stats.Running == 0, "the pool is idle");
        generator.InChunk = () => time.Advance(TimeSpan.FromMilliseconds(300));
        queue.Request(Recipe(3), 1f, out _);
        Eventually.Until(() => Drain(scheduler, sink) == 1, "a later run integrates");
        Assert.Equal([3], sink.Seeds);
        Assert.Equal(TimeSpan.FromMilliseconds(300), Assert.Single(sink.Runs).LongestStretch);
    }

    // While a helper is still inside a chunk, the run's own thread fails, is cancelled or finds the pool ending: it leaves
    // only once the helper is out, since the helper may write to its memory.
    [Theory]
    [InlineData("throws")]
    [InlineData("cancelled")]
    [InlineData("disposed")]
    public void For_EndsWhileAHelperIsInsideAChunk_WaitsForIt(string how)
    {
        var generator = new LoopGenerator { IsStepped = true, HelpersWait = true };
        var pool = Pool(2, kept: 0, team: 2);
        var scheduler = Team(pool);
        var sink = new RecordingSink();
        var queue = scheduler.Add(generator, sink);
        Thread? disposing = null;
        try
        {
            queue.Request(Recipe(1), 1f, out var request);
            Eventually.Until(() => generator.Inside == 2, "both threads are inside a chunk");
            switch (how)
            {
                case "throws":
                    generator.OwnerThrows = true;
                    break;
                case "cancelled":
                    queue.Withdraw(request);
                    break;
                default:
                    disposing = new Thread(() =>
                    {
                        scheduler.Dispose();
                        pool.Dispose();
                    });
                    disposing.Start();
                    break;
            }

            generator.Run();
            Eventually.Until(() => generator.Inside == 1, "only the helper is inside");
        }
        finally
        {
            generator.Run();
            generator.LetHelpersGo();
        }

        Eventually.Until(() => generator.Left == 1, "the run ends");
        Assert.Equal(0, generator.InsideWhenLeft);
        if (how == "throws")
        {
            Eventually.Until(() => scheduler.Stats.Finished == 1, "the failure is reported");
            Assert.Equal(0, scheduler.Integrate());
            Assert.True(queue.HasFailed(generator.Key(Recipe(1))));
        }

        disposing?.Join();
        scheduler.Dispose();
        pool.Dispose();
        Assert.Empty(sink.Seeds);
    }

    // Whatever comes together, in any order: requests, withdrawals, new priorities, holds, boosts, other work, and in some
    // rounds the end of the pool. Nothing hangs, what integrates has the bits of one thread, and every place is given back.
    [Fact]
    public void Teams_RandomEventsAtOnce_NeverHangNorChangeBits()
    {
        var expected = new byte[8][];
        for (var seed = 0; seed < expected.Length; seed++)
        {
            expected[seed] = new LoopGenerator().Generate(Recipe(seed), new GenContext(new GenScratch(0)));
        }

        var rounds = int.TryParse(Environment.GetEnvironmentVariable("TEAM_ROUNDS"), out var asked) ? asked : 40;
        for (var round = 0; round < rounds; round++)
        {
            RandomRound(round, expected);
        }
    }

    private static void RandomRound(int round, byte[][] expected)
    {
        var random = new Random(round);
        var generator = new LoopGenerator();
        var threads = random.Next(1, 7);
        var kept = random.Next(0, threads);
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = threads, BoostedThreads = threads + random.Next(4), GroundThreads = kept, Priority = ThreadPriority.Normal });
        using var scheduler = Team(pool);
        using var ordinary = new GenerationScheduler(OneThread with { Band = random.Next(2) == 0 ? GenerationBand.Assets : GenerationBand.Placement }, pool: pool);
        GenerationLane[] lanes = [pool.AddLane(GenerationBand.Ground), pool.AddLane(GenerationBand.Placement), pool.AddLane(GenerationBand.Assets)];
        var sink = new RecordingSink();
        var queues = new[] { scheduler.Add(generator, sink), ordinary.Add(new LoopGenerator(), sink) };
        var held = new List<(int Queue, GenerationRequest Request)>();
        for (var step = 0; step < 150; step++)
        {
            switch (random.Next(8))
            {
                case 0 or 1:
                    var to = random.Next(2);
                    queues[to].Request(Recipe(random.Next(expected.Length)), random.Next(4), out var request);
                    held.Add((to, request));
                    break;
                case 2 when held.Count > 0:
                    var (from, withdrawn) = held[random.Next(held.Count)];
                    queues[from].Withdraw(withdrawn);
                    break;
                case 3 when held.Count > 0:
                    var (at, raised) = held[random.Next(held.Count)];
                    queues[at].SetPriority(raised, random.Next(4));
                    break;
                case 4:
                    pool.Hold(random.Next(2) == 0);
                    break;
                case 5:
                    pool.Boosted = !pool.Boosted;
                    break;
                case 6:
                    var lane = lanes[random.Next(lanes.Length)];
                    var other = random.Next(3) == 0
                        ? lane.Enqueue(new GatedWork(isOpen: true), random.Next(4), GenerationBand.Ground)
                        : lane.Enqueue(new GatedWork(isOpen: true), random.Next(4));
                    if (random.Next(3) == 0)
                    {
                        lane.Cancel(other);
                    }

                    break;
                default:
                    Thread.SpinWait(random.Next(20_000));
                    break;
            }

            DrainAll();
        }

        if (round % 4 != 0)
        {
            pool.Hold(false);
            Eventually.Until(
                () =>
                {
                    DrainAll();
                    return queues.All(queue => queue.Requested == 0) && pool.Stats is { Queued: 0, Running: 0, Finished: 0 };
                },
                $"round {round} ends: {threads} threads, {kept} kept");
        }

        for (var i = 0; i < sink.Seeds.Count; i++)
        {
            Assert.Equal(expected[sink.Seeds[i]], sink.Outputs[i]);
        }

        Assert.InRange(generator.MostInside, 0, pool.BoostedTeamThreads);

        void DrainAll()
        {
            scheduler.Integrate();
            ordinary.Integrate();
            foreach (var lane in lanes)
            {
                while (lane.TryTakeFinished(out var done, out _))
                {
                    lane.Release(done);
                }
            }
        }
    }

    private static GenerationPool Pool(int threads, int kept, int team) =>
        new(new GenerationPoolOptions { Threads = threads, GroundThreads = kept, TeamThreads = team, Priority = ThreadPriority.Normal });

    private static GenerationScheduler Team(GenerationPool pool) =>
        new(OneThread with { Team = true, Band = GenerationBand.Bodies }, pool: pool);

    /// <summary>Work that waits until the test lets it go.</summary>
    private sealed class GatedWork(bool isOpen = false) : IStreamingWork
    {
        private volatile bool _isOpen = isOpen;
        private int _started;

        public bool HasStarted => Volatile.Read(ref _started) != 0;

        public void Open() => _isOpen = true;

        public void Read()
        {
        }

        public void Decode()
        {
            Volatile.Write(ref _started, 1);

            // Without a limit: the test has one and then opens the gate, while an exception here would end the process.
            var spinner = default(SpinWait);
            while (!_isOpen)
            {
                spinner.SpinOnce();
            }
        }

        public void Cancelled()
        {
        }
    }

    /// <summary>Rents, notes what that allocated, and leaves the memory full.</summary>
    private sealed class RentingGenerator(int count) : Generator<BytesRecipe, byte[]>
    {
        public override string Id => "renting";

        public override int Version => 1;

        public List<long> Allocated { get; } = [];

        public Memory<byte> Rented { get; private set; }

        public override byte[] Generate(in BytesRecipe recipe, in GenContext context)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            Rented = context.Rent<byte>(count);
            Allocated.Add(GC.GetAllocatedBytesForCurrentThread() - before);
            Rented.Span.Fill(255);
            return [1];
        }
    }

    /// <summary>Several loops, each reading what the one before wrote. Stepped, a chunk ends only at the test's next
    /// step.</summary>
    private sealed class LoopGenerator : Generator<BytesRecipe, byte[]>
    {
        private const int Cells = 640;
        private const int Loops = 12;

        private readonly int[] _insideOf = new int[8];
        private int _inside;
        private int _most;
        private int _step;
        private int _left;
        private int _chunks;
        private int _insideWhenLeft;
        private volatile bool _throws;
        private volatile bool _helpersGo;

        public bool IsStepped { get; init; }

        public bool HelpersWait { get; init; }

        // Runs in every chunk.
        public Action? InChunk { get; set; }

        public bool OwnerThrows
        {
            set => _throws = value;
        }

        public int Inside => Volatile.Read(ref _inside);

        public int MostInside => Volatile.Read(ref _most);

        public int Left => Volatile.Read(ref _left);

        public int Chunks => Volatile.Read(ref _chunks);

        public int InsideWhenLeft => Volatile.Read(ref _insideWhenLeft);

        public override string Id => "loops";

        public override int Version => 1;

        public int InsideOf(int seed) => Volatile.Read(ref _insideOf[seed]);

        // Every chunk that runs now ends; those that start afterwards wait for the next step.
        public void Step() => Interlocked.Increment(ref _step);

        public void Run() => Volatile.Write(ref _step, int.MaxValue);

        public void Reset() => Volatile.Write(ref _step, 0);

        public void LetHelpersGo() => _helpersGo = true;

        public override byte[] Generate(in BytesRecipe recipe, in GenContext context)
        {
            var seed = (int)recipe.Seed.Value;
            var owner = Environment.CurrentManagedThreadId;

            // Rented, so every test here also sees that no run gets memory another one still writes, or left unclean.
            var (before, after) = (context.Rent<ulong>(Cells), context.Rent<ulong>(Cells));
            before.Span.Fill(recipe.Seed.Value);
            foreach (var value in after.Span)
            {
                before.Span[0] += value;
            }
            try
            {
                for (var loop = 0; loop < Loops; loop++)
                {
                    var (read, write, add) = (before, after, (ulong)loop);
                    var inside = context.With(new GenScratch(0));
                    inside.For(Cells, 16, (from, to) =>
                    {
                        Wait(seed, Environment.CurrentManagedThreadId == owner);

                        // No pause in here, or the others would wait for this thread at the loop's end.
                        inside.PausePoint();
                        var source = read.Span;
                        var target = write.Span;
                        for (var i = from; i < to; i++)
                        {
                            target[i] = ((source[i] * 31) ^ (source[(i + 97) % Cells] >> 3)) + (ulong)i + add;
                        }
                    });
                    (before, after) = (after, before);
                }
            }
            finally
            {
                Volatile.Write(ref _insideWhenLeft, Inside);
                Interlocked.Increment(ref _left);
            }

            return System.Runtime.InteropServices.MemoryMarshal.AsBytes(before.Span).ToArray();
        }

        private void Wait(int seed, bool isOwner)
        {
            var step = Volatile.Read(ref _step);
            Interlocked.Increment(ref _chunks);
            Interlocked.Increment(ref _insideOf[seed]);
            var inside = Interlocked.Increment(ref _inside);
            for (var most = MostInside; inside > most; most = MostInside)
            {
                Interlocked.CompareExchange(ref _most, inside, most);
            }

            try
            {
                InChunk?.Invoke();
                if (IsStepped && step != int.MaxValue)
                {
                    Eventually.Until(() => Volatile.Read(ref _step) > step, "the test steps on");
                }

                if (HelpersWait && !isOwner)
                {
                    Eventually.Until(() => _helpersGo, "the test lets the helper go");
                }

                if (_throws && isOwner)
                {
                    throw new InvalidOperationException("A broken chunk.");
                }
            }
            finally
            {
                Interlocked.Decrement(ref _inside);
                Interlocked.Decrement(ref _insideOf[seed]);
            }
        }
    }
}
