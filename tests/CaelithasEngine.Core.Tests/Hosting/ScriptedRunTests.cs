using System.Runtime.CompilerServices;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Core.Tests.Actions;
using Microsoft.Extensions.Time.Testing;

namespace CaelithasEngine.Core.Tests.Hosting;

// Scripted Runs with a fake renderer: --capture stands in for --screenshot, finishing one Frame after it starts, the
// way a readback finishes Frames after its request. Serial: a built app routes BRUTAL's process-wide LogSystem.
[Collection(SerialTests.Name)]
public sealed class ScriptedRunTests
{
    // Each Frame records "F<n>" after the steps ran, with "jump" when the scripted press reached the Actions and "held"
    // while it stays down after that; a
    // capture records "<name>@<Frame>" when it finishes, and --break makes the Frame it finishes in throw. After
    // --stop-on-jump, a jump stops the app, as a menu's Quit does: a last --press may end the run. Every Frame moves fake
    // time by one second, so a 5 s timeout ends the run at F5, the first Frame that starts at 5 s; --stream N waits on
    // work outside the Frames for N of them, during which fake time stands still, as a test's fixed-step clock does, so
    // a wait as long as a slow machine's streaming spends none of the timeout.
    [Theory]
    [InlineData("--press Key/Down --press Key/Space --capture a --wait 2 --capture b --quit --timeout 60", ExitCode.Passed, "F0, F1, F2 jump, F3, F4, a@5, F5, F6, F7, b@8, F8")]
    [InlineData("--capture a --capture fail --capture b --quit", ExitCode.StepFailed, "F0, a@1, F1, F2")]
    [InlineData("--capture a --capture throw --quit", ExitCode.Crashed, "F0, a@1, F1")]
    [InlineData("--capture a --break --quit", ExitCode.Crashed, "F0, a@1")]
    [InlineData("--wait 100 --quit --timeout 5", ExitCode.TimedOut, "F0, F1, F2, F3, F4, F5")]
    [InlineData("--stream 8 --quit --timeout 5", ExitCode.Passed, "F0, F1, F2, F3, F4, F5, F6, F7, F8")]
    [InlineData("--stream 3 --wait 100 --quit --timeout 5", ExitCode.TimedOut, "F0, F1, F2, F3, F4, F5, F6, F7, F8")]
    [InlineData("--frames 2 --wait 1 --capture a", ExitCode.StepFailed, "F0, F1")]
    [InlineData("--wait 1 --frames 3", ExitCode.Passed, "F0, F1, F2")]
    [InlineData("--frames 2", ExitCode.Passed, "F0, F1")]
    [InlineData("--stop-on-jump --press Key/Space", ExitCode.Passed, "F0 jump")]
    [InlineData("--stop-on-jump --press Key/Space --wait 3", ExitCode.StepFailed, "F0 jump")]
    [InlineData("--hold Key/Space --wait 2 --release Key/Space --quit", ExitCode.Passed, "F0 jump, F1 held, F2 held, F3, F4")]
    public void Run_ClientSteps_RunInOrderBeforeEachFrameAndEndWithTheirExitCode(string commandLine, ExitCode expected, string recorded)
    {
        var log = new List<string>();
        using var host = TestHost.Start(
            builder => builder.UseClient(OnFoot.Map).Use(new FakeRendererFeature(log, (FakeTimeProvider)builder.Time)),
            commandLine.Split(' '));

        var exitCode = host.App.Run();

        Assert.Equal((expected, recorded), ((ExitCode)exitCode, string.Join(", ", log)));
    }

    // A Dedicated Server has no Frames: its steps run before each Tick, on the Authority thread.
    [Theory]
    [InlineData("--wait 3 --quit", ExitCode.Passed, 4L)]
    [InlineData("--wait 1000 --quit --timeout 2", ExitCode.TimedOut, -1L)]
    public async Task Run_DedicatedServerSteps_RunBeforeEachTickAndEndWithTheirExitCode(string commandLine, ExitCode expected, long ticks)
    {
        using var host = TestHost.Start(args: commandLine.Split(' '));

        var run = Task.Run(host.App.Run, TestContext.Current.CancellationToken);
        Eventually.Until(
            () =>
            {
                if (!run.IsCompleted)
                {
                    host.Time.Advance(TimeSpan.FromMilliseconds(10));
                }

                return run.IsCompleted;
            },
            "Run returns");

        // This thread moves time while the Authority thread runs the Ticks due, so the Tick the timeout lands on varies and
        // that row checks no Tick count.
        Assert.Equal((expected, ticks), ((ExitCode)await run, ticks < 0 ? ticks : host.Authority.TicksRun));
    }

    [Theory]
    [InlineData(true, "--wait", "--wait needs a value, such as --wait 30")]
    [InlineData(true, "--wait 0", "--wait needs a whole number of Frames or Ticks above zero, such as --wait 30")]
    [InlineData(true, "--timeout soon", "--timeout needs a whole number of seconds above zero, such as --timeout 60")]
    [InlineData(true, "--press Space", "--press needs a key, mouse button or pad button, such as --press Key/Enter")]
    [InlineData(true, "--press PadAxis/LeftTrigger", "--press needs a key, mouse button or pad button, such as --press Key/Enter")]
    [InlineData(true, "--quit --wait 1", "--quit ends the run, so it must be the last step")]
    [InlineData(true, "--input off --quit", "--input needs scripted or live, such as --input live, not 'off'")]
    [InlineData(true, "--quit --input", "--input needs scripted or live, such as --input live, not ''")]
    [InlineData(true, "--input live --quit --input live", "--input is given twice: name one")]
    [InlineData(true, "--capture", "--capture needs a value, such as --capture <value>")]
    [InlineData(true, "--hold Space", "--hold needs a key, mouse button or pad button, such as --hold Key/Enter")]
    [InlineData(false, "--press Key/Enter", "--press needs a client: call builder.UseClient(...)")]
    [InlineData(true, "--clip 3 --time 2", "--clip steps the game's clock a fixed step each Frame, so it can't share a run with --time, which times real Frames")]
    [InlineData(true, "--time 2 --wait 1 --clip 3", "--clip steps the game's clock a fixed step each Frame, so it can't share a run with --time, which times real Frames")]
    public void Build_BadStep_FailsNamingTheStepAndTheFix(bool client, string commandLine, string message)
    {
        var failure = Assert.Throws<ArgumentException>(() => TestHost.Start(
            builder =>
            {
                if (client)
                {
                    builder.UseClient(OnFoot.Map).Use(new FakeRendererFeature([], (FakeTimeProvider)builder.Time));
                }
            },
            commandLine.Split(' ')));

        Assert.StartsWith(message, failure.Message, StringComparison.Ordinal);
    }

    // Windows completes a rooted path that is not fully qualified with a drive or folder nobody wrote; Linux has no such
    // path, so there every row builds. Build() refuses it, so no step has run.
    [Theory]
    [InlineData("/x/results/run.json", true)]
    [InlineData(@"\x\run.json", true)]
    [InlineData("C:run.json", true)]
    [InlineData("out/run.json", false)]
    [InlineData("D:/out/run.json", false)]
    [InlineData(@"D:\out\run.json", false)]
    [InlineData(@"\\server\share\run.json", false)]
    public void Build_StepOutputPath_IsRefusedOnlyWhereWindowsWouldCompleteIt(string path, bool refusedOnWindows)
    {
        var failure = Record.Exception(() => TestHost.Start(
            builder => builder.UseClient(OnFoot.Map).Use(new FakeRendererFeature([], (FakeTimeProvider)builder.Time)),
            ["--capture", path]).Dispose());

        if (!refusedOnWindows || !OperatingSystem.IsWindows())
        {
            Assert.Null(failure);
            return;
        }

        Assert.StartsWith(
            $"--capture can't write to '{path}': the path is rooted but not complete, so it would become '{Path.GetFullPath(path)}'. Write it with its drive, such as D:/out/run.json, or relative, such as out/run.json.",
            Assert.IsType<ArgumentException>(failure).Message,
            StringComparison.Ordinal);
    }

    private sealed class FakeRendererFeature(List<string> log, FakeTimeProvider time) : Feature
    {
        public override string UseCall => "UseFakeRenderer()";

        protected internal override void Validate(FeatureCheck check) => check.Require<ClientFeature>("UseClient()");

        protected internal override void Start(GameContext game)
        {
            game.Client.Input.Push(OnFoot.Map);
            var broken = new StrongBox<bool>();
            var stopOnJump = new StrongBox<bool>();
            game.Client.Add(new RecordingSystem(log, time, broken, stopOnJump));
            game.ScriptedRun.AddStep("--capture", name => new CaptureStep(game.Client, log, ScriptedRun.OutputPath("--capture", name)));
            game.ScriptedRun.AddStep("--break", () => new BreakStep(broken));
            game.ScriptedRun.AddStep("--stop-on-jump", () => new BreakStep(stopOnJump));
            game.ScriptedRun.AddStep("--stream", frames => new StreamStep(int.Parse(frames, System.Globalization.CultureInfo.InvariantCulture)));

            // As Rendering's --record steps the clock and the sample's --measure times real Frames.
            game.ScriptedRun.AddStep("--clip", _ => new StreamStep(0), clock: StepClock.Stepped);
            game.ScriptedRun.AddStep("--time", _ => new StreamStep(0), clock: StepClock.Timed);
        }
    }

    private sealed class RecordingSystem(List<string> log, FakeTimeProvider time, StrongBox<bool> broken, StrongBox<bool> stopOnJump) : IFrameSystem
    {
        public void Frame(in FrameContext frame)
        {
            if (broken.Value)
            {
                throw new InvalidOperationException("The fake renderer lost its device.");
            }

            log.Add($"F{frame.Frame}{(frame.Input.Pressed(OnFoot.Jump) ? " jump" : frame.Input.Held(OnFoot.Jump) ? " held" : "")}");
            if (stopOnJump.Value && frame.Input.Pressed(OnFoot.Jump))
            {
                frame.Game.RequestStop();
            }

            if (!frame.Game.ScriptedRun.IsWaiting)
            {
                time.Advance(TimeSpan.FromSeconds(1));
            }
        }
    }

    // Waits on work outside the Frames, as streaming does, for a number of them.
    private sealed class StreamStep(int frames) : IScriptedStep
    {
        private int _waited;

        public StepStatus Advance() => _waited++ < frames ? StepStatus.Waiting : StepStatus.Done;
    }

    // Sets a flag and is done.
    private sealed class BreakStep(StrongBox<bool> flag) : IScriptedStep
    {
        public StepStatus Advance()
        {
            flag.Value = true;
            return StepStatus.Done;
        }
    }

    private sealed class CaptureStep(Client client, List<string> log, string name) : IScriptedStep
    {
        private bool _requested;

        public StepStatus Advance()
        {
            if (!_requested)
            {
                _requested = true;
                return StepStatus.Running;
            }

            switch (name)
            {
                case "fail":
                    return StepStatus.Failed("the disk is full");
                case "throw":
                    throw new InvalidOperationException("The fake renderer broke.");
                default:
                    log.Add($"{name}@{client.FramesRun}");
                    return StepStatus.Done;
            }
        }
    }
}
