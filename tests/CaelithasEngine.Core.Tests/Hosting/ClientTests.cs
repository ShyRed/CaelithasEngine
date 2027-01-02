using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Core.Tests.Actions;

namespace CaelithasEngine.Core.Tests.Hosting;

// Serial: a built app routes BRUTAL's process-wide LogSystem, and the allocation test needs a quiet process.
[Collection(SerialTests.Name)]
public sealed class ClientTests
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(10);

    [Fact]
    public void RunFrame_ScriptedInputReachesActionsBeforeFrameSystemsRunInOrder()
    {
        var recorded = new List<string>();
        var script = new ScriptedInput();
        using var host = StartClient(recorded, script, "A", "B");
        script.Press(Key.Space, atFrame: 1, holdFrames: 2);

        for (var i = 0; i < 4; i++)
        {
            host.RunFrame(Step);
        }

        Assert.Equal(
            [
                "A0 0ms +0ms", "B0 0ms +0ms",
                "A1 10ms +10ms pressed held", "B1 10ms +10ms pressed held",
                "A2 20ms +10ms held", "B2 20ms +10ms held",
                "A3 30ms +10ms", "B3 30ms +10ms",
            ],
            recorded);
        Assert.Equal((4L, true), (host.Client.FramesRun, script.IsDone));
    }

    // A fixed Frame step moves the game's clock exactly one step a Frame, whatever the real clock does, so a recording that
    // slows the Frames still plays at real speed; back on the real clock, time goes on from where the steps left it.
    [Fact]
    public void RunFrame_FixedFrameStep_MovesTheGameClockOneStepAFrameAndThenResumesWithoutAJump()
    {
        var recorded = new List<string>();
        using var host = StartClient(recorded, new ScriptedInput(), "A");
        host.RunFrame(Step);
        host.RunFrame(Step);
        var start = host.Game.Time.GetTimestamp();

        host.Client.FixedFrameStep = TimeSpan.FromMilliseconds(25);
        host.RunFrame(TimeSpan.FromMilliseconds(300));
        host.RunFrame(TimeSpan.Zero);
        var stepped = host.Game.Time.GetElapsedTime(start);
        host.Client.FixedFrameStep = TimeSpan.Zero;
        host.RunFrame(Step);

        Assert.Equal(["A0 0ms +0ms", "A1 10ms +10ms", "A2 35ms +25ms", "A3 60ms +25ms", "A4 70ms +10ms"], recorded);
        Assert.Equal(TimeSpan.FromMilliseconds(50), stepped);
    }

    // With an Authority on its own thread and a clock that only the Frames move, 50 ms each: every Frame finds the Ticks run
    // that fell due by its time, each of them with the time it fell due and none dropped, however fast the Frames go (#238).
    // So too when the Authority thread looks at the clock between its first step and the Frame's wait: no Tick runs twice.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Run_FixedFrameStep_EachFrameFindsEveryTickRunThatIsDue(bool authorityLooksBeforeTheFrameWaits)
    {
        var ticks = new List<double>();
        var frames = new List<int>();
        var early = new EarlyLook(TimeSpan.FromMilliseconds(50));
        using var host = TestHost.Start(
            builder =>
            {
                builder.UseClient(OnFoot.Map);
                builder.Time = authorityLooksBeforeTheFrameWaits ? early : builder.Time;
            },
            ["--frames", authorityLooksBeforeTheFrameWaits ? "10" : "9"]);
        host.Authority.Add(new TickTimes(ticks));
        if (authorityLooksBeforeTheFrameWaits)
        {
            // One Frame more, which sets the step once the Authority thread sleeps.
            host.Authority.Add(early);
            host.Client.Add(early);
        }
        else
        {
            host.Client.FixedFrameStep = TimeSpan.FromMilliseconds(50);
        }

        host.Client.Add(new TicksSeen(ticks, frames));

        host.App.Run();

        // 30 Ticks a second, so three each two Frames. The clock starts with the Authority, a step before the first Frame.
        Assert.Equal([1, 3, 4, 6, 7, 9, 10, 12, 13], frames[^9..]);
        Assert.Equal(authorityLooksBeforeTheFrameWaits, early.Happened);
        Assert.All(ticks.Select((time, tick) => time - ((tick + 1) * 1000 / 30.0)), late => Assert.InRange(late, -0.001, 0.001));
    }

    // A Frame that waits for a Tick that fails doesn't wait forever: the run ends with that Tick's exception.
    [Fact]
    public void Run_FixedFrameStepAndATickFails_EndsTheRunAndRethrowsOnTheCaller()
    {
        var ticks = new List<double>();
        using var host = TestHost.Start(builder => builder.UseClient(OnFoot.Map), ["--frames", "9"]);
        host.Authority.Add(new TickTimes(ticks, failsAt: 4));
        host.Client.FixedFrameStep = TimeSpan.FromMilliseconds(50);

        var failure = Assert.Throws<InvalidOperationException>(() => host.App.Run());

        Assert.Equal(("Tick 4 failed", 4), (failure.Message, ticks.Count));
    }

    [Theory]
    [InlineData(new[] { "--frames", "3" }, 3)]
    [InlineData(new[] { "--frames", "0" }, -1)]
    [InlineData(new[] { "--frames" }, -1)]
    public void Run_FramesArgument_RunsFramesOnTheCallingThreadThenStopsTheAuthority_OrFailsBuildNamingIt(string[] args, int expected)
    {
        if (expected < 0)
        {
            var failure = Assert.Throws<ArgumentException>(() => TestHost.Start(builder => builder.UseClient(OnFoot.Map), args));
            Assert.StartsWith("--frames needs a whole number of Frames above zero", failure.Message, StringComparison.Ordinal);
            return;
        }

        var recorded = new List<string>();
        using var host = StartClient(recorded, new ScriptedInput(), args, "A");
        var caller = Environment.CurrentManagedThreadId;
        var threads = new List<int>();
        host.Client.Add(new ThreadSystem(threads));

        host.App.Run();

        Assert.Equal(expected, host.Client.FramesRun);
        Assert.Equal(Enumerable.Repeat(caller, expected), threads);
        Assert.True(host.Game.Stopping.IsCancellationRequested);
    }

    [Fact]
    public void Run_FrameSystemThrows_EndsTheRunAndRethrowsOnTheCaller()
    {
        using var host = StartClient([], new ScriptedInput(), [], "A");
        host.Client.Add(new ThrowingSystem(atFrame: 2));

        var failure = Assert.Throws<InvalidOperationException>(() => host.App.Run());

        Assert.Equal(("Frame 2 failed", 2L), (failure.Message, host.Client.FramesRun));
    }

    [Fact]
    public async Task Dispose_FromAnotherThreadDuringRun_WaitsForTheFrameBeforeDisposingServices()
    {
        var probe = new FrameProbe();
        var host = TestHost.Start(builder => builder.UseClient(OnFoot.Map).Use(new ProbeFeature(probe)));
        var run = Task.Run(host.App.Run, TestContext.Current.CancellationToken);
        Eventually.Until(() => probe.Entered.IsSet, "a Frame is running");

        var dispose = Task.Run(host.Dispose, TestContext.Current.CancellationToken);
        Eventually.Until(() => host.Game.Stopping.IsCancellationRequested, "Dispose requested a stop");
        probe.Release.Set();
        Eventually.Until(() => dispose.IsCompleted && run.IsCompleted, "Dispose and Run return");
        await dispose;
        await run;

        Assert.Equal((true, false), (probe.Disposed, probe.DisposedDuringFrame));
    }

    [Fact]
    public void Frame_SteadyStateWithScriptedInputAndFrameSystems_AllocatesNothing()
    {
        // With a Run Log, which notes each step of each Frame.
        using var folder = new TemporaryFolder();
        var script = new ScriptedInput();
        using var host = StartClient(recorded: null, script, ["--run-log", folder.Path], "A", "B");
        for (var frame = 0; frame < 200; frame++)
        {
            script.Press(Key.W, frame, 1).At(frame, DeviceEvent.PadStickMoved(0, PadStick.Left, new(0, frame % 2)));
        }

        host.RunFrame(Step);
        Allocations.AssertNone(host.Client.RunFrame);

        Assert.Equal(111L, host.Client.FramesRun);
    }

    private static TestHost StartClient(List<string>? recorded, ScriptedInput script, params string[] systems) =>
        StartClient(recorded, script, [], systems);

    private static TestHost StartClient(List<string>? recorded, ScriptedInput script, string[] args, params string[] systems) =>
        TestHost.Start(
            builder => builder.UseClient(OnFoot.Map, Menu.Map).Use(new RecordingFeature(recorded, script, systems)),
            args);

    private sealed class RecordingFeature(List<string>? recorded, ScriptedInput script, string[] names) : Feature
    {
        public override string UseCall => "UseRecording()";

        protected internal override void Validate(FeatureCheck check) => check.Require<ClientFeature>("UseClient()");

        protected internal override void Start(GameContext game)
        {
            game.Client.AddSource(script);
            game.Client.Input.Push(OnFoot.Map);
            foreach (var name in names)
            {
                game.Client.Add(new RecordingSystem(recorded, name));
            }
        }
    }

    private sealed class TickTimes(List<double> times, long failsAt = -1) : ITickSystem
    {
        public void Tick(in TickContext tick)
        {
            if (tick.Tick == failsAt)
            {
                throw new InvalidOperationException($"Tick {failsAt} failed");
            }

            times.Add(tick.Game.Time.GetElapsedTime(0, tick.Timestamp).TotalMilliseconds);
        }
    }

    // The app's time source, which stands still, and a Frame System that sets a fixed step in Frame 0 once the Authority
    // thread sleeps. At the next Frame's first question to the time source, which comes after the stepped clock has moved and
    // before the Frame waits for its Ticks, it wakes that thread and holds the Frame until a Tick has run.
    private sealed class EarlyLook(TimeSpan step) : TimeProvider, ITimer, IFrameSystem, ITickSystem
    {
        private Action? _wake;
        private bool _asleep;
        private bool _ticked;
        private int _heldThread;

        // False if the Tick ran before the Frame was held: then the question came too late to test anything.
        public bool Happened { get; private set; }

        public override long TimestampFrequency
        {
            get
            {
                if (_heldThread == Environment.CurrentManagedThreadId)
                {
                    _heldThread = 0;
                    Happened = !Volatile.Read(ref _ticked);
                    _wake!();
                    Eventually.Until(() => Volatile.Read(ref _ticked), "the Authority thread runs the Tick that the step made due");
                }

                return TimeSpan.TicksPerSecond;
            }
        }

        public override long GetTimestamp() => 0;

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch;

        // The Generation pool makes a timer before; the Authority thread's loop sets this one last before it sleeps.
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _wake = () => callback(state);
            return this;
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            Volatile.Write(ref _asleep, true);
            return true;
        }

        public void Frame(in FrameContext frame)
        {
            if (frame.Frame == 0)
            {
                Eventually.Until(() => Volatile.Read(ref _asleep), "the Authority thread sleeps");
                frame.Game.Client.FixedFrameStep = step;
                _heldThread = Environment.CurrentManagedThreadId;
            }
        }

        public void Tick(in TickContext tick) => Volatile.Write(ref _ticked, true);

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class TicksSeen(List<double> ticks, List<int> seen) : IFrameSystem
    {
        public void Frame(in FrameContext frame) => seen.Add(ticks.Count);
    }

    private sealed class RecordingSystem(List<string>? recorded, string name) : IFrameSystem
    {
        public void Frame(in FrameContext frame)
        {
            if (recorded is null)
            {
                return;
            }

            var jump = (frame.Input.Pressed(OnFoot.Jump) ? " pressed" : "") + (frame.Input.Held(OnFoot.Jump) ? " held" : "");
            recorded.Add($"{name}{frame.Frame} {frame.Time.TotalMilliseconds}ms +{frame.Delta.TotalMilliseconds}ms{jump}");
        }
    }

    // A service added after the client, as Platform is, so the app disposes it first; and a Frame System that holds its
    // Frame open until released.
    private sealed class FrameProbe : IFrameSystem, IDisposable
    {
        private volatile bool _inFrame;

        public ManualResetEventSlim Entered { get; } = new();

        public ManualResetEventSlim Release { get; } = new();

        public bool Disposed { get; private set; }

        public bool DisposedDuringFrame { get; private set; }

        public void Frame(in FrameContext frame)
        {
            _inFrame = true;
            Entered.Set();
            Release.Wait();
            _inFrame = false;
        }

        // Disposed twice: as a service, then as a Frame System. The first one counts.
        public void Dispose()
        {
            if (Disposed)
            {
                return;
            }

            (Disposed, DisposedDuringFrame) = (true, _inFrame);
            Release.Set();
        }
    }

    private sealed class ProbeFeature(FrameProbe probe) : Feature
    {
        public override string UseCall => "UseProbe()";

        protected internal override void Validate(FeatureCheck check) => check.Require<ClientFeature>("UseClient()");

        protected internal override void Start(GameContext game)
        {
            game.Services.Add(probe);
            game.Client.Add(probe);
        }
    }

    private sealed class ThreadSystem(List<int> threads) : IFrameSystem
    {
        public void Frame(in FrameContext frame) => threads.Add(Environment.CurrentManagedThreadId);
    }

    private sealed class ThrowingSystem(long atFrame) : IFrameSystem
    {
        public void Frame(in FrameContext frame)
        {
            if (frame.Frame == atFrame)
            {
                throw new InvalidOperationException($"Frame {frame.Frame} failed");
            }
        }
    }
}
