using CaelithasEngine.Core.Entities;
using CaelithasEngine.Core.Hosting;

namespace CaelithasEngine.Core.Tests.Hosting;

// Serial: a built app routes BRUTAL's process-wide LogSystem, and the allocation test needs a quiet process.
[Collection(SerialTests.Name)]
public sealed class AuthorityTests
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(5);

    [Theory]
    [InlineData(new[] { "--ticks", "3" }, 3)]
    [InlineData(new[] { "--ticks", "1", "--verbose" }, 1)]
    [InlineData(new[] { "--ticks", "0" }, -1)]
    [InlineData(new[] { "--ticks", "many" }, -1)]
    [InlineData(new[] { "--ticks" }, -1)]
    public async Task Run_TicksArgument_RunsThatManyTicksThenReturns_OrFailsBuildNamingIt(string[] args, int expected)
    {
        if (expected < 0)
        {
            var failure = Assert.Throws<ArgumentException>(() => TestHost.Start(args: args));
            Assert.StartsWith("--ticks needs a whole number of Ticks above zero", failure.Message, StringComparison.Ordinal);
            return;
        }

        var recorded = new List<string>();
        using var host = TestHost.Start(builder => builder.Use(new RecordingFeature(recorded, "A")), args);

        await RunUntilItReturns(host);

        Assert.Equal(expected, host.Authority.TicksRun);
        Assert.Equal(Enumerable.Range(0, expected).Select(tick => $"A{tick}"), recorded);
    }

    [Fact]
    public async Task Run_StopRequestedInATick_FinishesThatTickRunsNoMoreAndDisposesInReverse()
    {
        var recorded = new List<string>();
        var host = TestHost.Start(builder => builder
            .Use(new RecordingFeature(recorded, "A", "B", "C"))
            .Use(new StopFeature(recorded, atTick: 1)));

        await RunUntilItReturns(host);
        host.Dispose();

        Assert.Equal(["A0", "B0", "C0", "Stop0", "A1", "B1", "C1", "Stop1", "disposed Stop", "disposed C", "disposed B", "disposed A"], recorded);
    }

    [Fact]
    public async Task Run_StopRequestedFromAnotherThreadWhileWaiting_ReturnsWithoutATick()
    {
        var recorded = new List<string>();
        using var host = TestHost.Start(builder => builder.Use(new RecordingFeature(recorded, "A")));
        var run = Task.Run(host.App.Run, TestContext.Current.CancellationToken);

        host.Game.RequestStop();
        Eventually.Until(() => run.IsCompleted, "Run returns without time moving");
        await run;

        Assert.Equal((0, 0L), (recorded.Count, host.Authority.TicksRun));
    }

    [Fact]
    public async Task Run_TickSystemThrows_EndsTheRunAndRethrowsOnTheCaller()
    {
        using var host = TestHost.Start(builder => builder.Use(new StopFeature([], atTick: 2, fail: true)));

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => RunUntilItReturns(host));

        Assert.Equal(("Tick 2 failed", 2L), (failure.Message, host.Authority.TicksRun));
    }

    [Fact]
    public void Tick_SteadyStateWithTickSystemsOver10kEntities_AllocatesNothing()
    {
        using var host = TestHost.Start(builder => builder.Use(new MovementFeature()));
        var world = host.Authority.World;
        for (var i = 0; i < 10_000; i++)
        {
            world.Create(new Position(i % 100), new Velocity(30f));
        }

        var first = world.Create(new Position(99.5f), new Velocity(30f));
        host.Advance(TimeSpan.FromSeconds(1));
        Allocations.AssertNone(() => host.Authority.RunTicks(1));

        // 30 + 110 Ticks of about 1 unit each, wrapping at 100: 99.5 + 140 - 200.
        Assert.Equal(140L, host.Authority.TicksRun);
        Assert.Equal(39.5f, world.Get<Position>(first).X, 0.01f);
        Assert.NotEqual(ComponentId.Of<Position>(), ComponentId.Of<Velocity>());
    }

    // Runs the app on another thread, moving fake time until Run returns, then rethrows what it threw.
    private static async Task RunUntilItReturns(TestHost host)
    {
        var run = Task.Run(host.App.Run, TestContext.Current.CancellationToken);
        Eventually.Until(
            () =>
            {
                if (!run.IsCompleted)
                {
                    host.Time.Advance(Step);
                }

                return run.IsCompleted;
            },
            "Run returns");
        await run;
    }

    private sealed class RecordingFeature(List<string> recorded, params string[] names) : Feature
    {
        public override string UseCall => "UseRecording()";

        protected internal override void Start(GameContext game)
        {
            foreach (var name in names)
            {
                game.Authority.Add(new RecordingSystem(recorded, name));
            }
        }
    }

    // Requests a stop, or throws, during one Tick.
    private sealed class StopFeature(List<string> recorded, long atTick, bool fail = false) : Feature
    {
        public override string UseCall => "UseStop()";

        protected internal override void Validate(FeatureCheck check) => check.Require<AuthorityFeature>("UseAuthority()");

        protected internal override void Start(GameContext game) => game.Authority.Add(new StopSystem(recorded, atTick, fail));

        private sealed class StopSystem(List<string> recorded, long atTick, bool fail) : ITickSystem, IDisposable
        {
            public void Tick(in TickContext tick)
            {
                recorded.Add($"Stop{tick.Tick}");
                if (tick.Tick == atTick)
                {
                    if (fail)
                    {
                        throw new InvalidOperationException($"Tick {tick.Tick} failed");
                    }

                    tick.Game.RequestStop();
                }
            }

            public void Dispose() => recorded.Add("disposed Stop");
        }
    }

    private sealed class RecordingSystem(List<string> recorded, string name) : ITickSystem, IDisposable
    {
        public void Tick(in TickContext tick)
        {
            Assert.Equal(TimeSpan.FromTicks(333_333), tick.Duration);
            recorded.Add(name + tick.Tick);
        }

        public void Dispose() => recorded.Add("disposed " + name);
    }
}
