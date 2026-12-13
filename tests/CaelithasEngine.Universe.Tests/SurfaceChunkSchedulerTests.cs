using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// The Generation scheduler for Surface Chunks builds the nearest requested Node first, never integrates a cancelled
/// one (queued, building or built), gives every buffer back, and stops integrating at its per-Frame budget.
/// </summary>
public sealed class SurfaceChunkSchedulerTests
{
    private static readonly SurfaceChunkOptions OneThread = new() { Threads = 1, Chunks = 8, Priority = ThreadPriority.Normal };

    [Fact]
    public void Integrate_RequestsQueuedAtManyDistances_BuildsTheNearestFirst()
    {
        var surface = new GatedSurface();
        using var chunks = new SurfaceChunkScheduler(surface, OneThread);
        var sink = new RecordingSink();
        try
        {
            // The first build holds the only thread, so the rest queue up and run by distance.
            chunks.Request(Node(0), distance: 1_000);
            Eventually.Until(() => surface.Started == 1, "the first build starts");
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

        Eventually.Until(() => Drain(chunks, sink) == 5, "all five Surface Chunks integrate");

        Assert.Equal([Node(0), Node(3), Node(2), Node(4), Node(1)], sink.Nodes);
        Assert.Equal(0, chunks.Requested);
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

        // Node 3 finishes after node 2; cancel it once built, before it integrates.
        Eventually.Until(() => surface.Finished == 3, "the running, second and third builds end");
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

    [Fact]
    public void Integrate_SlowSink_StopsAtTheBudget()
    {
        var time = new FakeTimeProvider();
        var surface = new GatedSurface();
        surface.Gate.Set();
        using var chunks = new SurfaceChunkScheduler(surface, OneThread with { IntegrationBudget = TimeSpan.FromMilliseconds(1) }, time);
        for (var i = 0; i < 5; i++)
        {
            chunks.Request(Node(i), distance: i);
        }

        Eventually.Until(() => surface.Finished == 5, "all five build");
        var sink = new RecordingSink(time, TimeSpan.FromMilliseconds(0.4));

        Assert.Equal(3, chunks.Integrate(sink)); // at 0, 0.4 and 0.8 ms; 1.2 ms is over
        Assert.Equal(2, chunks.Integrate(sink));
    }

    private static NodeId Node(int x) => new(2, 10, x, 7);

    private static int Drain(SurfaceChunkScheduler chunks, RecordingSink sink)
    {
        chunks.Integrate(sink);
        return sink.Nodes.Count;
    }

    /// <summary>A flat Surface whose builds wait at a gate, counting builds started and finished.</summary>
    private sealed class GatedSurface : ISurface
    {
        private int _started;
        private int _finished;

        public ManualResetEventSlim Gate { get; } = new();

        public int Started => Volatile.Read(ref _started);

        public int Finished => Volatile.Read(ref _finished);

        public double Radius => 1e6;

        public HeightRange Bounds(NodeId node) => new(0, 0);

        public SurfaceEstimate Estimate(NodeId node) => default;

        public void Build(NodeId node, SurfaceChunk chunk)
        {
            Interlocked.Increment(ref _started);
            Gate.Wait();
            chunk.Node = node;
            chunk.Origin = CubeSphere.LatticeDirection(node, 1, 1, 2) * Radius;
            chunk.Heights.Clear();
            Interlocked.Increment(ref _finished);
        }

        public SurfaceSample Sample(double3 direction) => new(0, direction);
    }

    /// <summary>Records the Nodes it integrates, each taking a fixed time on a fake clock.</summary>
    private sealed class RecordingSink(FakeTimeProvider? time = null, TimeSpan cost = default) : ISurfaceChunkSink
    {
        public List<NodeId> Nodes { get; } = [];

        public void Integrate(SurfaceChunk chunk)
        {
            Nodes.Add(chunk.Node);
            time?.Advance(cost);
        }
    }
}
