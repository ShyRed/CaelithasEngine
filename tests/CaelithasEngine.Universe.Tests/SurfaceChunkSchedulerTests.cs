using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// The Generation scheduler for Surface Chunks builds the nearest requested Node first, ahead of a Generator on the same
/// Generation pool and on a thread kept for the ground while Generators hold the rest, never integrates a cancelled
/// one (queued, building or built), gives every buffer back, even when a build or the sink throws, builds a failed Node
/// once until told otherwise, and stops integrating at its per-Frame budget.
/// </summary>
public sealed class SurfaceChunkSchedulerTests
{
    private static readonly SurfaceChunkOptions OneThread = new() { Threads = 1, Chunks = 8, Priority = ThreadPriority.Normal };

    // On one Generation pool with a Generator: the Surface Chunks' Ground band runs before its Assets band, however high
    // the Generator's priority.
    [Fact]
    public void Integrate_RequestsQueuedAtManyDistances_BuildsTheNearestFirst()
    {
        var surface = new GatedSurface();
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 1, Priority = ThreadPriority.Normal });
        using var generation = new GenerationScheduler(pool: pool);
        var generator = new ChunksSeenGenerator(surface);
        var meshes = generation.Add(generator, generator);
        using var chunks = new SurfaceChunkScheduler(surface, OneThread, pool: pool);
        var sink = new RecordingSink();
        try
        {
            // The first build holds the only thread, so the rest queue up and run by band, then distance.
            chunks.Request(Node(0), distance: 1_000);
            Eventually.Until(() => surface.Started == 1, "the first build starts");
            meshes.Request(new SeedRecipe(Seed.From(1)), priority: 1e6f, out _);
            chunks.Request(Node(1), distance: 50);
            chunks.Request(Node(2), distance: 5);
            chunks.Request(Node(3), distance: 500);
            chunks.Request(Node(4), distance: 20);
            chunks.Request(Node(3), distance: 1); // moved nearer while it waits
        }
        finally
        {
            surface.Gate.Set();
        }

        Eventually.Until(
            () =>
            {
                generation.Integrate();
                return Drain(chunks, sink) == 5 && generator.Integrated == 1;
            },
            "all five Surface Chunks and the Recipe integrate");

        Assert.Equal([Node(0), Node(3), Node(2), Node(4), Node(1)], sink.Nodes);
        Assert.Equal(0, chunks.Requested);
        Assert.Equal(5, generator.ChunksSeen);
    }

    // Nothing preempts a long Generator run, so a pool keeps a thread for the ground's own lanes: with Generators holding
    // every other thread, a further Recipe waits, even one a game runs in the Ground band, but a Surface Chunk builds at
    // once. Also when they started in a menu, on more threads than play has, and the boost ended while they run (#291).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Request_WhileGeneratorsHoldTheOtherThreads_BuildsOnTheThreadKeptForTheGround(bool startedInAMenu)
    {
        var held = startedInAMenu ? 3 : 1;
        var surface = new GatedSurface();
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 2, BoostedThreads = 5, GroundThreads = 1, Priority = ThreadPriority.Normal });
        using var generation = new GenerationScheduler(new GenerationOptions { CoarseBand = GenerationBand.Ground }, pool: pool);
        var generator = new ChunksSeenGenerator(surface);
        generator.Gate.Reset();
        var meshes = generation.Add(generator, generator);
        using var chunks = new SurfaceChunkScheduler(surface, OneThread, pool: pool);
        var sink = new RecordingSink();
        try
        {
            pool.Boosted = startedInAMenu;
            for (var i = 1; i <= held; i++)
            {
                meshes.Request(new SeedRecipe(Seed.From((ulong)i)), priority: 1, out _);
            }

            Eventually.Until(() => generator.Started == held, "the first Recipes run");
            pool.Boosted = false;
            meshes.RequestLadder([new SeedRecipe(Seed.From(100))], priority: 1, out _); // a one-rung Ladder: the Ground band
            Assert.Equal((held, 1), (generator.Started, pool.Stats.Queued)); // the other thread is the Surface Chunks' own

            // Behind the Ladder, which is first in the band but may not take the kept thread. One is kept, so one builds at
            // a time, though the boost made more threads.
            chunks.Request(Node(0), distance: 10);
            chunks.Request(Node(1), distance: 20);
            Eventually.Until(() => surface.Started == 1, "a Surface Chunk builds while the Recipes still run");
            Assert.Equal((1, 2), (surface.Started, pool.Stats.Queued));
            surface.Gate.Set();
            Eventually.Until(() => Drain(chunks, sink) == 2, "the next one follows on the same thread");
            Assert.Equal(held, generator.Started);
        }
        finally
        {
            surface.Gate.Set();
            generator.Gate.Set();
        }

        Eventually.Until(
            () =>
            {
                generation.Integrate();
                return generator.Integrated == held + 1;
            },
            "every Recipe integrates once the gate opens");
    }

    // The kept thread is the ground's on top of the others, not a reason to wait: with Surface Chunks on every thread, a
    // Recipe a game runs in the Ground band ahead of the queued ones takes the next thread a Surface Chunk frees, rather
    // than waiting until the ground has finished (#218, #219).
    [Fact]
    public void Request_WhileSurfaceChunksHoldEveryThread_RunsAGroundRecipeAheadOfTheQueuedOnesNext()
    {
        var surface = new GatedSurface { OwnGate = Node(0) };
        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 2, GroundThreads = 1, Priority = ThreadPriority.Normal });
        using var generation = new GenerationScheduler(new GenerationOptions { CoarseBand = GenerationBand.Ground }, pool: pool);
        var generator = new ChunksSeenGenerator(surface);
        generator.Gate.Reset();
        var meshes = generation.Add(generator, generator);
        using var chunks = new SurfaceChunkScheduler(surface, OneThread, pool: pool);
        var sink = new RecordingSink();
        try
        {
            chunks.Request(Node(0), distance: 1);
            chunks.Request(Node(1), distance: 2);
            Eventually.Until(() => surface.Started == 2, "two Surface Chunks hold both threads");
            meshes.RequestLadder([new SeedRecipe(Seed.From(1))], priority: 1, out _); // the Ground band, ahead of the three below
            chunks.Request(Node(2), distance: 3);
            chunks.Request(Node(3), distance: 4);
            chunks.Request(Node(4), distance: 5);
            Assert.Equal(4, pool.Stats.Queued);

            // Node 0 ends while node 1 still holds the other thread; the Recipe then holds the freed one at its gate.
            surface.Own.Set();
            Eventually.Until(() => generator.Started == 1 || surface.Started == 3, "the freed thread starts the next request");
            Assert.Equal((1, 2), (generator.Started, surface.Started));
        }
        finally
        {
            surface.Own.Set();
            surface.Gate.Set();
            generator.Gate.Set();
        }

        Eventually.Until(
            () =>
            {
                generation.Integrate();
                Drain(chunks, sink);
                return generator.Integrated == 1 && sink.Nodes.Count == 5;
            },
            "the Recipe and every Surface Chunk finish");
    }

    [Fact]
    public void Cancel_QueuedBuildingOrBuilt_NeverIntegratesAndGivesTheBufferBack()
    {
        var surface = new GatedSurface();
        using var chunks = new SurfaceChunkScheduler(surface, OneThread);
        var sink = new RecordingSink();
        try
        {
            chunks.Request(Node(0), distance: 1);
            Eventually.Until(() => surface.Started == 1, "the first build starts");
            chunks.Request(Node(1), distance: 2);
            chunks.Request(Node(2), distance: 3);
            chunks.Request(Node(3), distance: 4);

            Assert.True(chunks.Cancel(Node(0)), "building");
            Assert.True(chunks.Cancel(Node(1)), "queued");
            Assert.False(chunks.Cancel(Node(5)), "never requested");
        }
        finally
        {
            surface.Gate.Set();
        }

        // Node 3 finishes after node 2; cancel it once the scheduler holds it built, before it integrates.
        Eventually.Until(() => chunks.Stats.Finished == 2, "nodes 2 and 3 are built");
        Assert.True(chunks.Cancel(Node(3)), "built");
        Eventually.Until(() => Drain(chunks, sink) == 1, "the one live Surface Chunk integrates");

        Assert.Equal([Node(2)], sink.Nodes);
        Assert.False(chunks.IsRequested(Node(3)));

        // Every buffer comes back: with builds held at the gate again, a full set of new requests is accepted.
        surface.Gate.Reset();
        try
        {
            for (var i = 0; i < OneThread.Chunks; i++)
            {
                var node = Node(20 + i);
                Eventually.Until(() => chunks.Request(node, 1), $"buffer {i} comes back");
            }

            Assert.False(chunks.Request(Node(40), 1));
        }
        finally
        {
            surface.Gate.Set();
        }
    }

    [Theory]
    [InlineData("build throws")]
    [InlineData("sink throws")]
    public void Integrate_BuildOrSinkThrows_GivesTheBufferBackAndBuildsAFailedNodeOnce(string row)
    {
        var surface = new GatedSurface { Throws = row == "build throws" ? Node(9) : null };
        surface.Gate.Set();
        using var logs = new RecordingLoggerProvider();
        using var chunks = new SurfaceChunkScheduler(surface, OneThread with { Chunks = 1 }, logger: logs.CreateLogger("Surfaces"));
        var sink = new RecordingSink(throws: row == "sink throws");

        chunks.Request(Node(9), distance: 1);
        Eventually.Until(() => chunks.Stats.Finished == 1, "the build ends");
        if (row == "sink throws")
        {
            Assert.Throws<InvalidOperationException>(() => chunks.Integrate(sink));
            Assert.True(chunks.Request(Node(9), distance: 1), "the only buffer came back");
            Assert.Empty(logs.Entries);
            return;
        }

        Assert.Equal(0, chunks.Integrate(sink));
        Assert.Empty(sink.Nodes);
        Assert.Equal(LogLevel.Error, Assert.Single(logs.Entries).Level);

        // Asking again builds nothing until the failure is cancelled; the only buffer is free all along.
        Assert.False(chunks.Request(Node(9), distance: 1));
        Assert.True(chunks.HasFailed(Node(9)));
        Assert.True(chunks.Request(Node(8), distance: 1));
        Assert.True(chunks.Cancel(Node(8)));
        Assert.True(chunks.Cancel(Node(9)));
        Assert.False(chunks.HasFailed(Node(9)));
        Eventually.Until(() => chunks.Request(Node(9), distance: 1), "the buffer comes back and Node 9 is requested again");
        Eventually.Until(() => surface.Failed == 2, "Node 9 is built again");
    }

    [Theory]
    [InlineData(1.0, 0.4, 3, 2)] // at 0, 0.4 and 0.8 ms; 1.2 ms is over
    [InlineData(1.0, 1.5, 1, 1)] // one Surface Chunk over the budget still fits
    public void Integrate_SlowSink_StopsAtTheBudgetButTakesAtLeastOne(double budgetMs, double costMs, int first, int second)
    {
        var time = new FakeTimeProvider();
        var surface = new GatedSurface();
        surface.Gate.Set();
        using var chunks = new SurfaceChunkScheduler(surface, OneThread with { IntegrationBudget = TimeSpan.FromMilliseconds(budgetMs) }, time);
        for (var i = 0; i < 5; i++)
        {
            chunks.Request(Node(i), distance: i);
        }

        Eventually.Until(() => chunks.Stats.Finished == 5, "all five build");
        var sink = new RecordingSink(time, TimeSpan.FromMilliseconds(costMs));

        Assert.Equal(first, chunks.Integrate(sink));
        Assert.Equal(second, chunks.Integrate(sink));
    }

    private static NodeId Node(int x) => new(2, 10, x, 7);

    private static int Drain(SurfaceChunkScheduler chunks, RecordingSink sink)
    {
        chunks.Integrate(sink);
        return sink.Nodes.Count;
    }

    /// <summary>A flat Surface whose builds wait at a gate, counting builds started, finished and failed.</summary>
    private sealed class GatedSurface : ISurface
    {
        private int _started;
        private int _finished;
        private int _failed;

        public NodeId? Throws { get; init; }

        public int Failed => Volatile.Read(ref _failed);

        public ManualResetEventSlim Gate { get; } = new();

        // A Node whose build waits at Own instead of Gate, so a test can let it end alone.
        public NodeId? OwnGate { get; init; }

        public ManualResetEventSlim Own { get; } = new();

        public int Started => Volatile.Read(ref _started);

        public int Finished => Volatile.Read(ref _finished);

        public double Radius => 1e6;

        public bool IsForLookingOnly => false;

        public HeightRange Bounds(NodeId node) => new(0, 0);

        public SurfaceEstimate Estimate(NodeId node) => default;

        public void Build(NodeId node, SurfaceChunk chunk)
        {
            Interlocked.Increment(ref _started);
            (node == OwnGate ? Own : Gate).Wait();
            if (node == Throws)
            {
                Interlocked.Increment(ref _failed);
                throw new InvalidOperationException("A broken Node.");
            }
            chunk.Node = node;
            chunk.Heights.Clear();
            Interlocked.Increment(ref _finished);
        }

        public SurfaceSample Sample(double3 direction) => new(0, direction);
    }

    private readonly record struct SeedRecipe(Seed Seed) : IRecipe
    {
        public void Write(ref RecipeWriter writer) => writer.Write(Seed);
    }

    /// <summary>A Generator that gives how many Surface Chunks had started building when it ran, and its own sink.</summary>
    private sealed class ChunksSeenGenerator(GatedSurface surface) : Generator<SeedRecipe, int>, IGenerationSink<SeedRecipe, int>
    {
        private int _started;

        public override string Id => "chunks-seen";

        public override int Version => 1;

        public int ChunksSeen { get; private set; } = -1;

        public int Integrated { get; private set; }

        // Open unless a test closes it: each run waits here.
        public ManualResetEventSlim Gate { get; } = new(initialState: true);

        public int Started => Volatile.Read(ref _started);

        public override int Generate(in SeedRecipe recipe, in GenContext context)
        {
            Interlocked.Increment(ref _started);
            Gate.Wait();
            return surface.Started;
        }

        public void Integrate(UInt128 key, in SeedRecipe recipe, int output)
        {
            ChunksSeen = output;
            Integrated++;
        }
    }

    /// <summary>Records the Nodes it integrates, each taking a fixed time on a fake clock.</summary>
    private sealed class RecordingSink(FakeTimeProvider? time = null, TimeSpan cost = default, bool throws = false) : ISurfaceChunkSink
    {
        public List<NodeId> Nodes { get; } = [];

        public void Integrate(SurfaceChunk chunk)
        {
            if (throws)
            {
                throw new InvalidOperationException("The upload failed.");
            }

            Nodes.Add(chunk.Node);
            time?.Advance(cost);
        }
    }
}
