using System.Globalization;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Analysis;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Hosting;

/// <summary>How an app's run ended, as the process's exit code: what a Scripted Run's caller checks.</summary>
public enum ExitCode
{
    /// <summary>Every step finished, or the app stopped normally.</summary>
    Passed = 0,

    /// <summary>A step failed, or the run stopped before its steps finished.</summary>
    StepFailed = 1,

    /// <summary>The run did not end within <c>--timeout</c> seconds.</summary>
    TimedOut = 2,

    /// <summary>A Frame, Tick or step threw.</summary>
    Crashed = 3,
}

/// <summary>Where a Scripted Run step stands after one Frame or Tick: still running, done, or failed with a reason.</summary>
public readonly record struct StepStatus
{
    private StepStatus(bool isFinished, string? failure, bool isWaiting = false)
    {
        IsFinished = isFinished;
        Failure = failure;
        IsWaiting = isWaiting;
    }

    /// <summary>The step needs more Frames or Ticks.</summary>
    public static StepStatus Running => default;

    /// <summary>
    /// The step needs more Frames or Ticks, and waits on work outside them, such as streaming or a worker thread: how
    /// many Frames that takes depends on the machine. <see cref="ScriptedRun.IsWaiting"/> reports it, so a test's fake
    /// clock that moves a fixed step each Frame can stand still and leave the <c>--timeout</c> to deterministic Frames.
    /// </summary>
    public static StepStatus Waiting => new(false, null, isWaiting: true);

    /// <summary>The step finished; the next one starts in the same Frame or Tick.</summary>
    public static StepStatus Done => new(true, null);

    /// <summary>Whether the step is over, done or failed.</summary>
    public bool IsFinished { get; }

    /// <summary>Why the step failed; <see langword="null"/> unless it did.</summary>
    public string? Failure { get; }

    /// <summary>Whether the step is <see cref="Waiting"/>: running, and waiting on work outside the Frames or Ticks.</summary>
    public bool IsWaiting { get; }

    /// <summary>The step failed: the run stops and exits with <see cref="ExitCode.StepFailed"/>, logging <paramref name="reason"/>.</summary>
    public static StepStatus Failed(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new StepStatus(true, reason);
    }
}

/// <summary>How a Scripted Run step uses the game's clock, so steps that need different clocks never share a run.</summary>
public enum StepClock
{
    /// <summary>Either clock: the step does not depend on how the game's clock moves.</summary>
    Any,

    /// <summary>The step times real Frames on the real clock, as a measurement does.</summary>
    Timed,

    /// <summary>The step moves the game's clock a fixed step each Frame (<see cref="Client.FixedFrameStep"/>), as a recording does.</summary>
    Stepped,
}

/// <summary>One step of a Scripted Run, such as <c>--screenshot out/a.png</c>, created from the command line.</summary>
/// <remarks>Steps run one at a time on the thread that runs the Frame or Tick, so a step needs no locks.</remarks>
public interface IScriptedStep
{
    /// <summary>Runs the step for one Frame (or one Tick on a Dedicated Server), before device input is polled.</summary>
    /// <remarks>Called each Frame from the one the step starts in until it returns a finished status. Must not allocate per call.</remarks>
    StepStatus Advance();
}

/// <summary>The steps of a Scripted Run, read from the command line, and the exit code they end with.</summary>
/// <remarks>
/// <para>
/// Lives in the host, so every app has one: a game runs its steps before each Frame, on the main thread, and a
/// Dedicated Server before each Tick, on the Authority thread. Steps run in command-line order, one at a time; a step
/// that finishes lets the next start in the same Frame. Core gives <c>--wait N</c> (Frames, or Ticks without a client),
/// <c>--press Key/Enter</c> (down for one Frame through a <see cref="ScriptedInput"/>; as the last step it may stop the
/// app itself, as a menu's Quit does, and passes), <c>--hold Key/W</c> and <c>--release Key/W</c> (down from the Frame
/// the step runs before until the release, to walk or steer for a number of Frames), <c>--quit</c> (the last step:
/// stop with exit code 0) and <c>--timeout S</c> (not a step: exit code 2 when the run has not ended after S seconds on
/// the app's time source, even while a recording steps the game's clock, checked before each Frame or Tick on the steps' thread: the first one that starts at or after the
/// limit ends the run, and still runs, as the Frame of <c>--quit</c> does). A step that waits on work outside the Frames,
/// such as streaming, returns <see cref="StepStatus.Waiting"/>: on the real clock its Frames spend the timeout like any
/// other, so a stuck wait still ends the run, but a test's fake clock that moves a fixed step each Frame stands still
/// while <see cref="IsWaiting"/>, so the timeout covers deterministic Frames only. Features add their own in
/// <c>Start</c>, such as Rendering's <c>--screenshot</c>, <c>--record</c> and <c>--gpu-timing</c>; one that writes a file passes its path through <see cref="OutputPath"/>.
/// Other arguments are left for the game.
/// </para>
/// <para>
/// A run is deaf (<see cref="IsDeaf"/>): only its own steps press, hold and point. The machine's keyboard, mouse and
/// gamepads reach nothing in it, its window opens without taking the focus, and losing the focus lets go of nothing, so
/// somebody can work at the machine meanwhile. Closing the window still ends the run. <c>--input live</c> (not a step)
/// gives the devices back, for a run somebody steers after its steps; <c>--input scripted</c> makes an app deaf that has
/// no steps, such as one with <c>--frames</c> alone.
/// </para>
/// <para>
/// <see cref="EngineApp.Run"/> returns the <see cref="ExitCode"/>. With steps or a timeout on the command line, an
/// exception that ends the run is logged and becomes <see cref="ExitCode.Crashed"/> instead of being rethrown, so a script
/// always gets a code.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// // game --press Key/Down --press Key/Enter --wait 30 --screenshot out/settings.png --quit --timeout 60
/// // In a Feature's Start, a step of its own:
/// game.ScriptedRun.AddStep("--skin", name => new SkinStep(game.Ui, name), example: "Dark");
/// </code>
/// </example>
public sealed partial class ScriptedRun
{
    private readonly GameContext _game;
    private readonly ILogger _logger;
    private readonly Dictionary<string, StepKind> _kinds = new(StringComparer.Ordinal);
    private IScriptedStep[] _steps = [];
    private string[] _texts = [];
    private bool? _isLive;
    private bool _parsed;
    private bool _started;
    private int _current;
    private bool _waiting;
    private int _exitCode = -1;
    private long _startTimestamp;

    internal ScriptedRun(GameContext game, ILogger logger)
    {
        _game = game;
        _logger = logger;
        AddStep("--quit", () => new QuitStep(this));
        AddStep("--wait", static value => new WaitStep(Count(value)), example: "30");
        AddStep("--press", value => new PressStep(ScriptInput("--press", value), Parse("--press", value)), example: "Key/Enter");
        AddStep("--hold", value => new HoldStep(ScriptInput("--hold", value), Parse("--hold", value), down: true), example: "Key/W");
        AddStep("--release", value => new HoldStep(ScriptInput("--release", value), Parse("--release", value), down: false), example: "Key/W");
    }

    /// <summary>Whether the command line holds steps or a timeout, so the run reports through its exit code.</summary>
    public bool IsActive => _steps.Length > 0 || Timeout > TimeSpan.Zero;

    /// <summary>
    /// Whether the machine's own devices stay out of this app: true during a Scripted Run, unless the command line says
    /// <c>--input live</c>. The Platform then reports no key, mouse, text or gamepad input, and its windows open without taking the focus.
    /// </summary>
    /// <remarks>
    /// Final once every Feature started, as <see cref="IsActive"/> is. A Feature that starts earlier and opens a window may
    /// ask too: the steps added so far answer, and with Core's own, such as <c>--quit</c>, <c>--timeout</c> and
    /// <c>--wait</c>, they know every run that ends by itself. A true answer never turns false later.
    /// </remarks>
    public bool IsDeaf => !_parsed ? IsDeafSoFar() : _isLive is { } live ? !live : IsActive;

    /// <summary>The steps as written on the command line, such as <c>--screenshot out/a.png</c>, in order.</summary>
    public IReadOnlyList<string> Steps => _texts;

    /// <summary>The index of the step running now; <see cref="Steps"/>' count once all finished.</summary>
    public int CurrentStep => Volatile.Read(ref _current);

    /// <summary>
    /// Whether the step running now returned <see cref="StepStatus.Waiting"/> before this Frame or Tick: it waits on
    /// work outside them, so a fake clock that moves a fixed step each Frame should stand still for this one.
    /// </summary>
    /// <remarks>Read on the steps' thread, as a Frame System does.</remarks>
    public bool IsWaiting => _waiting;

    /// <summary>The <c>--timeout</c>; zero for none.</summary>
    public TimeSpan Timeout { get; private set; }

    /// <summary>The source the <c>--press</c> steps feed; <see langword="null"/> when the command line has none.</summary>
    public ScriptedInput? Input { get; private set; }

    /// <summary>Adds a step that takes no value, such as <c>--quit</c>.</summary>
    /// <param name="flag">The command-line flag, starting with <c>--</c>.</param>
    /// <param name="create">Creates the step when the command line names it; throws <see cref="ArgumentException"/> to fail <c>Build()</c>.</param>
    /// <param name="clock">How the step uses the game's clock: a run with a <see cref="StepClock.Timed"/> and a <see cref="StepClock.Stepped"/> step fails <c>Build()</c>.</param>
    /// <exception cref="ArgumentException">The flag is taken or doesn't start with <c>--</c>.</exception>
    /// <exception cref="InvalidOperationException">The app is built: add steps in a Feature's <c>Start</c>.</exception>
    public void AddStep(string flag, Func<IScriptedStep> create, StepClock clock = StepClock.Any)
    {
        ArgumentNullException.ThrowIfNull(create);
        Add(flag, new StepKind(false, _ => create(), "", clock));
    }

    /// <summary>Adds a step that takes one value, such as <c>--screenshot out/a.png</c>.</summary>
    /// <param name="flag">The command-line flag, starting with <c>--</c>.</param>
    /// <param name="create">Creates the step from its value; throws <see cref="ArgumentException"/> to fail <c>Build()</c>, naming the flag.</param>
    /// <param name="example">A value for the message when the value is missing.</param>
    /// <param name="clock">How the step uses the game's clock: a run with a <see cref="StepClock.Timed"/> and a <see cref="StepClock.Stepped"/> step fails <c>Build()</c>.</param>
    /// <exception cref="ArgumentException">The flag is taken or doesn't start with <c>--</c>.</exception>
    /// <exception cref="InvalidOperationException">The app is built: add steps in a Feature's <c>Start</c>.</exception>
    public void AddStep(string flag, Func<string, IScriptedStep> create, string example = "<value>", StepClock clock = StepClock.Any)
    {
        ArgumentNullException.ThrowIfNull(create);
        Add(flag, new StepKind(true, create, example, clock));
    }

    /// <summary>The path a step writes to, as given; refuses one that Windows would complete with a drive or folder the script does not name.</summary>
    /// <remarks>
    /// Call it while the step is created, for every path it writes to, so <c>Build()</c> fails before anything is written.
    /// On Windows it refuses <c>/x/run.json</c>, <c>\x\run.json</c> and <c>C:run.json</c>, which are rooted but not fully
    /// qualified: they land wherever the process's current drive or that drive's current folder is. Relative paths, paths
    /// with their drive and UNC paths pass, and so does every path on Linux.
    /// </remarks>
    /// <param name="flag">The step's flag, for the message.</param>
    /// <param name="path">The path alone, without a length or other prefix the step's value holds.</param>
    /// <returns><paramref name="path"/>, unchanged.</returns>
    /// <exception cref="ArgumentException">The path is rooted but not fully qualified.</exception>
    /// <example>
    /// <code>
    /// game.ScriptedRun.AddStep("--save-map", path => new SaveMapStep(ScriptedRun.OutputPath("--save-map", path)), example: "out/map.png");
    /// </code>
    /// </example>
    public static string OutputPath(string flag, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(flag);
        ArgumentNullException.ThrowIfNull(path);

        // Never both on Linux, where every rooted path is fully qualified.
        return !Path.IsPathRooted(path) || Path.IsPathFullyQualified(path)
            ? path
            : throw new ArgumentException(
                $"{flag} can't write to '{path}': the path is rooted but not complete, so it would become '{Path.GetFullPath(path)}'. Write it with its drive, such as D:/out/{Path.GetFileName(path)}, or relative, such as out/{Path.GetFileName(path)}.",
                nameof(path));
    }

    // After every Feature started: reads the steps from the command line, creating each.
    internal void Parse(IReadOnlyList<string> args)
    {
        var steps = new List<IScriptedStep>();
        var texts = new List<string>();
        var quit = -1;
        string? timed = null;
        string? stepped = null;
        for (var i = 0; i < args.Count; i++)
        {
            var flag = args[i];
            if (flag == "--timeout")
            {
                var seconds = i + 1 < args.Count ? args[++i] : "";
                Timeout = long.TryParse(seconds, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
                    ? TimeSpan.FromSeconds(value)
                    : throw new ArgumentException(
                        $"--timeout needs a whole number of seconds above zero, such as --timeout 60, not '{seconds}'.", nameof(args));
                continue;
            }

            if (flag == "--input")
            {
                var input = i + 1 < args.Count ? args[++i] : "";
                if (_isLive is not null || input is not ("scripted" or "live"))
                {
                    throw new ArgumentException(
                        _isLive is not null ? "--input is given twice: name one." : $"--input needs scripted or live, such as --input live, not '{input}'.",
                        nameof(args));
                }

                _isLive = input == "live";
                continue;
            }

            if (!_kinds.TryGetValue(flag, out var kind))
            {
                continue;
            }

            var text = flag;
            var argument = "";
            if (kind.TakesValue)
            {
                if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new ArgumentException($"{flag} needs a value, such as {flag} {kind.Example}.", nameof(args));
                }

                argument = args[++i];
                text = $"{flag} {argument}";
            }

            if (quit >= 0)
            {
                throw new ArgumentException($"--quit ends the run, so it must be the last step, not before {text}.", nameof(args));
            }

            if (flag == "--quit")
            {
                quit = steps.Count;
            }

            timed ??= kind.Clock == StepClock.Timed ? flag : null;
            stepped ??= kind.Clock == StepClock.Stepped ? flag : null;
            steps.Add(kind.Create(argument));
            texts.Add(text);
        }

        if (timed is not null && stepped is not null)
        {
            throw new ArgumentException(
                $"{stepped} steps the game's clock a fixed step each Frame, so it can't share a run with {timed}, which times real Frames. Run them in separate launches.",
                nameof(args));
        }

        _steps = [.. steps];
        _texts = [.. texts];
        _parsed = true;
        if (IsActive)
        {
            LogSteps(_logger, string.Join(", ", _texts), Timeout.TotalSeconds);
        }
    }

    // Runs the current step, and the ones after it that finish at once, before a Frame (or a Tick without a client).
    [HotPath]
    internal void Advance()
    {
        if (!_started)
        {
            _started = true;
            _startTimestamp = _game.Clock.Inner.GetTimestamp();
        }

        // On this thread, not a timer's: a timer fires on whichever thread its clock wakes it, so the Frame or Tick the
        // run ended at would depend on thread timing.
        // On the app's time source, not the game's clock, which a recording steps: a stuck recording still times out.
        if (Timeout > TimeSpan.Zero && _game.Clock.Inner.GetElapsedTime(_startTimestamp) >= Timeout)
        {
            TimedOut();
        }

        _waiting = false;
        while (_current < _steps.Length && Volatile.Read(ref _exitCode) < 0)
        {
            var status = _steps[_current].Advance();
            if (!status.IsFinished)
            {
                _waiting = status.IsWaiting;
                return;
            }

            if (status.Failure is { } reason)
            {
                Fail(reason);
                return;
            }

            Finished();
        }
    }

    // After the run ended without an exception: its exit code, failing it if steps were left.
    internal int Finish()
    {
        if (!IsActive)
        {
            return (int)ExitCode.Passed;
        }

        // A last --press may stop the app itself, as a menu's Quit does: it passes once the press reached the Actions.
        var stoppedByLastPress = _current == _steps.Length - 1 && _steps[_current] is PressStep { Delivered: true };
        if (Volatile.Read(ref _exitCode) < 0 && _current < _steps.Length && !stoppedByLastPress)
        {
            TrySetExit(ExitCode.StepFailed);
            LogStoppedEarly(_logger, _current + 1, _steps.Length, _texts[_current]);
        }

        TrySetExit(ExitCode.Passed);
        var code = (ExitCode)_exitCode;
        LogEnded(_logger, (int)code, code);
        return (int)code;
    }

    // After an exception ended the run of an active Scripted Run: the client or Authority logged it already. A crash
    // outranks every other code: --quit or a timeout set theirs before the Frame or Tick that threw had finished.
    internal int Crash()
    {
        Interlocked.Exchange(ref _exitCode, (int)ExitCode.Crashed);
        var code = (ExitCode)_exitCode;
        LogEnded(_logger, (int)code, code);
        return (int)code;
    }

    // Before the steps are read, and so without judging them: Parse reports what is wrong.
    private bool IsDeafSoFar()
    {
        var args = _game.Args;
        var isRun = false;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "--input")
            {
                return i + 1 < args.Count && args[i + 1] == "scripted";
            }

            isRun |= args[i] == "--timeout" || _kinds.ContainsKey(args[i]);
        }

        return isRun;
    }

    private static long Count(string value) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > 0
            ? count
            : throw new ArgumentException($"--wait needs a whole number of Frames or Ticks above zero, such as --wait 30, not '{value}'.", nameof(value));

    private void Add(string flag, StepKind kind)
    {
        if (_parsed)
        {
            throw new InvalidOperationException($"Can't add the step {flag} after Build(). Add steps in a Feature's Start.");
        }

        if (!flag.StartsWith("--", StringComparison.Ordinal) || flag.Length < 3 || flag is "--timeout" or "--input" || !_kinds.TryAdd(flag, kind))
        {
            throw new ArgumentException($"A step's flag starts with -- and is unique; '{flag}' isn't, or is taken.", nameof(flag));
        }
    }

    // The run's ScriptedInput, created by the first step that presses something; throws without a client.
    private ScriptedInput ScriptInput(string flag, string value)
    {
        if ((_game.Roles & ProcessRoles.Client) == 0)
        {
            throw new ArgumentException($"{flag} needs a client: call builder.UseClient(...). A Dedicated Server has no device input.", nameof(value));
        }

        return Input ??= new ScriptedInput();
    }

    private static DeviceInput Parse(string flag, string value) =>
        DeviceInput.TryParse(value, out var input) && input.Kind is DeviceInputKind.Key or DeviceInputKind.MouseButton or DeviceInputKind.PadButton
            ? input
            : throw new ArgumentException(
                $"{flag} needs a key, mouse button or pad button, such as {flag} Key/Enter, MouseButton/Left or PadButton/South, not '{value}'.",
                nameof(value));

    private void TimedOut()
    {
        if (TrySetExit(ExitCode.TimedOut))
        {
            var step = CurrentStep;
            LogTimedOut(_logger, Timeout.TotalSeconds, step < _texts.Length ? _texts[step] : "(none: every step finished)");
            _game.RequestStop();
        }
    }

    private void Fail(string reason)
    {
        if (TrySetExit(ExitCode.StepFailed))
        {
            LogFailed(_logger, _current + 1, _steps.Length, _texts[_current], reason);
            _game.RequestStop();
        }
    }

    private void Finished()
    {
        LogFinished(_logger, _current + 1, _steps.Length, _texts[_current]);
        Volatile.Write(ref _current, _current + 1);
    }

    private void Quit()
    {
        TrySetExit(ExitCode.Passed);
        _game.RequestStop();
    }

    private bool TrySetExit(ExitCode code) => Interlocked.CompareExchange(ref _exitCode, (int)code, -1) < 0;

    [LoggerMessage(1, LogLevel.Information, "Scripted Run: {Steps}; timeout {Timeout} s (0: none)")]
    private static partial void LogSteps(ILogger logger, string steps, double timeout);

    [LoggerMessage(2, LogLevel.Information, "Step {Step} of {Count} done: {Text}")]
    private static partial void LogFinished(ILogger logger, int step, int count, string text);

    [LoggerMessage(3, LogLevel.Error, "Step {Step} of {Count} failed: {Text}: {Reason}")]
    private static partial void LogFailed(ILogger logger, int step, int count, string text, string reason);

    [LoggerMessage(4, LogLevel.Error, "Timed out after {Timeout} s during {Text}")]
    private static partial void LogTimedOut(ILogger logger, double timeout, string text);

    [LoggerMessage(5, LogLevel.Error, "The run stopped before step {Step} of {Count} finished: {Text}")]
    private static partial void LogStoppedEarly(ILogger logger, int step, int count, string text);

    [LoggerMessage(6, LogLevel.Information, "Scripted Run ended with exit code {Code} ({Name})")]
    private static partial void LogEnded(ILogger logger, int code, ExitCode name);

    private readonly record struct StepKind(bool TakesValue, Func<string, IScriptedStep> Create, string Example, StepClock Clock);

    // --quit: the run passed; stop after this Frame.
    private sealed class QuitStep(ScriptedRun run) : IScriptedStep
    {
        public StepStatus Advance()
        {
            run.Quit();
            return StepStatus.Done;
        }
    }

    // --wait N: running for N Frames (or Ticks), done in the next.
    private sealed class WaitStep(long count) : IScriptedStep
    {
        private long _left = count;

        public StepStatus Advance() => _left-- > 0 ? StepStatus.Running : StepStatus.Done;
    }

    // --press: down in this Frame, up in the next, done once both reached the Actions.
    private sealed class PressStep(ScriptedInput script, DeviceInput input) : IScriptedStep
    {
        private long _releasedBy = -1;

        // Whether the press, not yet the release, reached the Actions.
        public bool Delivered => _releasedBy >= 0 && script.Polls >= _releasedBy - 1;

        public StepStatus Advance()
        {
            if (_releasedBy >= 0)
            {
                return script.Polls >= _releasedBy ? StepStatus.Done : StepStatus.Running;
            }

            _ = input.Kind switch
            {
                DeviceInputKind.Key => script.Press((Key)input.Code),
                DeviceInputKind.MouseButton => script.Press((MouseButton)input.Code),
                _ => script.Press(0, (PadButton)input.Code),
            };
            _releasedBy = script.Polls + 2;
            return StepStatus.Running;
        }
    }

    // --hold and --release: the input goes down (or up) in the Frame the step runs before and stays so; done once that
    // reached the Actions.
    private sealed class HoldStep(ScriptedInput script, DeviceInput input, bool down) : IScriptedStep
    {
        private long _deliveredBy = -1;

        public StepStatus Advance()
        {
            if (_deliveredBy >= 0)
            {
                return script.Polls >= _deliveredBy ? StepStatus.Done : StepStatus.Running;
            }

            var deviceEvent = (input.Kind, down) switch
            {
                (DeviceInputKind.Key, true) => DeviceEvent.KeyDown((Key)input.Code),
                (DeviceInputKind.Key, false) => DeviceEvent.KeyUp((Key)input.Code),
                (DeviceInputKind.MouseButton, true) => DeviceEvent.MouseButtonDown((MouseButton)input.Code),
                (DeviceInputKind.MouseButton, false) => DeviceEvent.MouseButtonUp((MouseButton)input.Code),
                (_, true) => DeviceEvent.PadButtonDown(0, (PadButton)input.Code),
                _ => DeviceEvent.PadButtonUp(0, (PadButton)input.Code),
            };
            script.At(0, deviceEvent);
            _deliveredBy = script.Polls + 1;
            return StepStatus.Running;
        }
    }
}
