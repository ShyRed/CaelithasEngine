using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using static CaelithasEngine.Procedural.Tests.Bodies.BodyRegionsTests;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>
/// Which ground is made and when: what is wanted most comes first, and what nobody wants any more stops and leaves nothing behind.
/// A class beside <see cref="BodyRegionsTests"/>, so that both run at once.
/// </summary>
public sealed class RegionWantsTests
{
    // A landing goes ahead of another body's Bake, whatever priority the game gave that, and the Bake goes on afterwards.
    [Fact]
    public void Want_BesideAnotherBodysBake_IsMadeFirst()
    {
        using var launch = new Launch(threads: 2);
        using var mayEnd = new ManualResetEventSlim();
        var baking = new ManualResetEventSlim();
        using var bakes = new BodyBakes(launch.Pool, cache: null, NullLogger.Instance, time: null, [new EndlessStage(baking, mayEnd)], 16, 32);
        var bake = bakes.Request(Earth with { Seed = 9 }, priority: 1e9f);
        Eventually.Until(() => baking.IsSet, "the Bake runs");

        var ground = launch.Regions.Of(Earth, Map(Earth), 1);
        launch.UntilExact(ground, Middle(ground.Cut.NodeOf(0)));

        Assert.Equal(BodyBakeState.Baking, bake.State);
        mayEnd.Set();
        Eventually.Until(
            () =>
            {
                bakes.Integrate();
                return bake.State != BodyBakeState.Baking;
            },
            "the Bake ends");
        Assert.Equal(BodyBakeState.Done, bake.State);
        baking.Dispose();
    }

    // Somebody paces over a border: nothing is thrown away. Somebody leaves: what was being made stops, solves go as soon as
    // their regions have what is wanted, and of the regions only the last few stay.
    [Fact]
    public void Ground_NobodyWantsAnyMore_StopsBeingMade_AndTheOldestGoes()
    {
        var time = new FakeTimeProvider();
        using var gate = new ManualResetEventSlim();
        var stage = new FakeStage { Before = context => WaitFor(gate, context) };
        using var launch = new Launch(stages: [new RegionHeightStage(), stage], time: time, kept: 2);
        var ground = launch.Regions.Of(Earth, Map(Earth), 1);
        var here = Middle(ground.Cut.NodeOf(0));
        var there = Middle(ground.Cut.NodeOf(3));
        for (var n = 0; n < 6; n++)
        {
            time.Advance(TimeSpan.FromSeconds(2));
            var place = n % 2 == 0 ? here : there;
            launch.Until(() => !stage.Ran.IsEmpty, "a solve runs", ground, place);
        }

        gate.Set();
        launch.UntilExact(ground, here, there);
        Assert.Equal([0, 3], stage.Ran.Order());

        gate.Reset();
        var away = Middle(ground.Cut.NodeOf(12));
        launch.Until(() => stage.Ran.Count == 3, "another solve runs", ground, away);
        time.Advance(TimeSpan.FromSeconds(6));
        launch.Until(() => launch.Pool.Stats.Running == 0 && launch.Pool.Stats.Queued == 0, "that solve stops");
        Assert.Equal(GroundState.Missing, ground.StateOf(away));
        gate.Set();

        foreach (var region in (int[])[0, 3, 5, 9])
        {
            launch.UntilExact(ground, Middle(ground.Cut.NodeOf(region)));
            time.Advance(TimeSpan.FromSeconds(6));
            launch.Regions.Integrate();
        }

        Assert.Equal((2, 0), (ground.RegionsHeld, ground.SolvesHeld));
        Assert.Equal((GroundState.Missing, GroundState.Exact), (ground.StateOf(here), ground.StateOf(Middle(ground.Cut.NodeOf(9)))));

        // What went comes back.
        launch.UntilExact(ground, here);
        Assert.True(launch.Regions.Forget(ground));
        Assert.False(launch.Regions.Forget(ground));
    }

    // Under a landing the ground comes first, though Nodes beside it that also need the neighbours are named with it. When
    // those are no longer named, the neighbours aren't made, though the region still is.
    [Fact]
    public void Want_OfSeveralNodesInARegion_MakesTheMostUrgentFirst_AndOnlyWhatIsStillNamed()
    {
        var time = new FakeTimeProvider();
        using var gate = new ManualResetEventSlim();
        var stage = new FakeStage { Before = context => WaitFor(gate, context) };
        using var launch = new Launch(threads: 1, stages: [new RegionHeightStage(), stage], time: time);
        var ground = launch.Regions.Of(Earth, Map(Earth), 1);
        var here = Middle(ground.Cut.NodeOf(3));
        GroundWant[] both = [new(Corner(ground.Cut.NodeOf(3), 0, 5), 1), new(here, 100)];
        launch.Until(() => launch.Pool.Stats is { Queued: 0, Running: 0, Finished: 0 }, "the coarse map is laid out");

        // The only worker is held until all solves are queued: a free one takes the first that is, whatever comes after.
        using var lane = launch.Pool.AddLane(GenerationBand.Ground);
        using var queued = new ManualResetEventSlim();
        var holding = lane.Enqueue(new Holding(queued), 0);
        try
        {
            Eventually.Until(() => launch.Pool.Stats.Running == 1, "the worker is held");
            launch.Until(() => launch.Pool.Stats.Queued > 1, "the solves are queued", ground, both);
        }
        finally
        {
            lane.Cancel(holding);
            queued.Set();
        }

        launch.Until(() => !stage.Ran.IsEmpty, "a solve runs", ground, both);
        time.Advance(TimeSpan.FromSeconds(6));
        ground.Want([new(here, 100)]);
        launch.Regions.Integrate();
        gate.Set();
        launch.UntilExact(ground, here);
        launch.Until(() => launch.Pool.Stats is { Queued: 0, Running: 0, Finished: 0 }, "nothing more is made", ground, here);
        Assert.Equal([3], stage.Ran);
    }

    // At whatever step a body is forgotten or all are, with that step done and not yet taken in: the coarse map laid out,
    // then its rivers piece by piece, the cache looked through, a solve made, a region mixed and the drawn ground's step beside it. Nothing of it stays in
    // the pool, and nothing goes on.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Stopping_WhileARegionIsMade_LeavesNothingInThePool(bool forgets)
    {
        var map = Map(Earth);
        var (rivers, pieces) = (CoarseWear.Of(Earth, map, new MapShape(Earth, map))!, 1);
        while (!rivers.Lay(400))
        {
            pieces++;
        }

        Assert.InRange(pieces, 2, 20);
        for (var steps = 0; steps < pieces + 4; steps++)
        {
            using var folder = new TemporaryFolder();
            using var mayRun = new ManualResetEventSlim();
            var stage = new FakeStage();
            using var launch = new Launch(folder.Path, stages: [new RegionHeightStage(), stage], isDrawn: true, waysAtOnce: 400);
            using var lane = launch.Pool.AddLane(GenerationBand.Ground);
            var holding = new StreamingRequest[launch.Pool.Threads];
            var ground = launch.Regions.Of(Earth, map, 1);
            WaitForStep();
            for (var step = 0; step < steps; step++)
            {
                TakeStep();
                WaitForStep();
            }

            Assert.Equal(steps < pieces + 2 ? 0 : 1, stage.Ran.Count);
            Assert.Equal(steps > 0, ground.Drawn is not null);
            if (forgets)
            {
                launch.Regions.Forget(ground);
                Assert.Equal(0, launch.Pool.Stats.Finished);
                launch.Regions.Integrate();
            }
            else
            {
                launch.Regions.Dispose();
            }

            Assert.True(launch.Pool.Stats is { Queued: 0, Running: 0, Finished: 0 }, $"{steps} steps: {launch.Pool.Stats}");
            Assert.Throws<ObjectDisposedException>(() => ground.Want([]));
            Assert.False(ground.TryStep(out _));

            // Every thread is held meanwhile: what one Integrate starts would else now and then be done and taken in by the same one, a step less.
            void TakeStep()
            {
                mayRun.Reset();
                try
                {
                    for (var thread = 0; thread < holding.Length; thread++)
                    {
                        holding[thread] = lane.Enqueue(new Holding(mayRun), 0);
                    }

                    Eventually.Until(() => launch.Pool.Stats.Running == holding.Length, "all threads are held");
                    ground.Want([new(Middle(ground.Cut.NodeOf(0)), 1)]);
                    launch.Regions.Integrate();
                }
                finally
                {
                    Array.ForEach(holding, request => lane.Cancel(request));
                    mayRun.Set();
                }
            }

            void WaitForStep()
            {
                Eventually.Until(() => launch.Pool.Stats is { Queued: 0, Running: 0, Finished: > 0 }, $"step {steps} is done");
            }
        }
    }

    // Keeps a worker busy until the gate opens.
    private sealed class Holding(ManualResetEventSlim gate) : IStreamingWork
    {
        public void Read()
        {
            while (!gate.IsSet)
            {
                Thread.Yield();
            }
        }

        public void Decode()
        {
        }

        public void Cancelled()
        {
        }
    }

    // A body's stage that goes on until it may end, letting other work in as a real one does.
    private sealed class EndlessStage(ManualResetEventSlim runs, ManualResetEventSlim mayEnd) : BodyStage<NoParameters>
    {
        public override string Id => "endless";

        public override int Version => 1;

        protected override NoParameters Read(BodyInput body) => default;

        protected override BodyMap Run(NoParameters parameters, BodyStageInput input, GenContext context)
        {
            runs.Set();
            WaitFor(mayEnd, context);
            return new BodyMap(input.Grid, [new BodyLayer<float>("height", new float[input.Grid.Count])]);
        }
    }
}
