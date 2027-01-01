using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Logging;

/// <summary>This run's log file and, should it crash, its Crash Report. Game code and Features tell it facts and steps, which both name.</summary>
/// <remarks>
/// <para>
/// Made by the app host as <see cref="Hosting.GameContext.RunLog"/>, and always there: with files off
/// (<see cref="Hosting.EngineAppBuilder.RunLog"/>) its members do nothing. Everything logged through the app's logger
/// factory reaches the file, at the same levels as the console.
/// </para>
/// <para>
/// A thread of its own writes the file. A crash the engine sees, an exception out of a Frame, a Tick, <c>Build()</c> or any
/// thread, writes the report at once. One it can't see, such as a fault inside a GPU driver, is found by the next start:
/// that writes the report from what the dead run left in memory-mapped pages, and says so once in the log
/// (docs/design/run-logs.md).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// game.RunLog.SetFact("Quality", "High");
/// </code>
/// </example>
public sealed unsafe partial class RunLog
{
    // The longest log entry kept, in bytes; a longer one is cut.
    private const int MaxEntryBytes = 32 * 1024;
    private const int ReportLogBytes = 16 * 1024;

    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private readonly RunRecord? _record;
    private readonly RunLogWriter? _writer;
    private readonly RunLogFolder? _folder;
    private readonly string _stem = "";
    private readonly long _started;
    private readonly List<(string Name, string Value)> _facts = [];
    private readonly byte[] _entry = [];
    private readonly string _home = "";
    private readonly int _mainThread = Environment.CurrentManagedThreadId;
    private readonly List<PosixSignalRegistration> _signals = [];
    private readonly RunStep _app = new(null);
    private Thread? _lookUp;
    private ILogger? _logger;
    private Exception? _crash;

    // Under the gate: who reads the record outside it, and how far Close is. The writer and Close itself use the record too: the last of
    // them all to be done with it takes it away.
    private int _holds;
    private int _users = 2;
    private TaskCompletionSource? _released;
    private bool _closing;
    private bool _closed;

    // Files off.
    private RunLog(TimeProvider time)
    {
        _time = time;
        Frame = new RunStep(null);
        Tick = new RunStep(null);
    }

    private RunLog(TimeProvider time, RunRecord record, RunLogFolder folder, string stem, long maxBytes)
    {
        _time = time;
        _started = time.GetTimestamp();
        _record = record;
        _folder = folder;
        _stem = stem;
        _entry = new byte[MaxEntryBytes + 256];
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _home = home.Length > 3 ? home : "";
        _app = new RunStep(record.Track(0));
        Frame = new RunStep(record.Track(1));
        Tick = new RunStep(record.Track(2));
        Path = folder.LogFile(stem);
        _writer = new RunLogWriter(record, folder, stem, maxBytes, Leave);
    }

    /// <summary>This run's log file; <see langword="null"/> while files are off or could not be made.</summary>
    public string? Path { get; }

    /// <summary>What the main thread's Frame is at. The client enters each Frame System; one may add a <see cref="RunStep.Detail"/>.</summary>
    public RunStep Frame { get; }

    /// <summary>What the Authority's Tick is at. The Authority enters each Tick System; one may add a <see cref="RunStep.Detail"/>.</summary>
    public RunStep Tick { get; }

    /// <summary>Notes a fact about this run, such as its GPU or Graphics Quality, for the log and a Crash Report. A name set again gets the new value.</summary>
    /// <remarks>Safe from any thread; it allocates, so not in a Hot Path. Don't note anything about the player, or a secret.</remarks>
    public void SetFact(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        if (_record is null)
        {
            return;
        }

        value = Scrub(value.ReplaceLineEndings(" "));
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            var index = _facts.FindIndex(fact => fact.Name == name);
            if (index >= 0)
            {
                _facts[index] = (name, value);
            }
            else
            {
                _facts.Add((name, value));
            }

            // Kept outside the process too, for a report the next start writes.
            _record.Facts = Lines(_facts);
            Append($"{name}: {value}");
        }

        _writer!.Wake();
    }

    /// <summary>Waits until the log file is on the disk with every line so far, for a second at most.</summary>
    /// <remarks>
    /// Lines outlive the process without this, but not the computer going down: the operating system still holds the newest.
    /// For work that may take the computer down, such as a shader's first draw. It takes milliseconds, so not in a Hot Path.
    /// </remarks>
    public void FlushToDisk()
    {
        if (_record is null || !TryHold())
        {
            return;
        }

        try
        {
            _writer!.FlushToDisk();
        }
        finally
        {
            Release();
        }
    }

    /// <summary>Starts this run's log. A folder that can't be used means no files and one warning, never a failed start.</summary>
    internal static RunLog Open(RunLogOptions? options, string program, IReadOnlyList<string> args, TimeProvider time, out Notice notice)
    {
        notice = default;
        if (options is null)
        {
            return new RunLog(time);
        }

        var path = options.Folder ?? RunLogOptions.DefaultFolder(program);
        if (path.Length == 0)
        {
            notice = new Notice("there is no home folder to put them in", []);
            return new RunLog(time);
        }

        RunLogFolder folder;
        RunLog log;
        List<CrashReport.DeadRun> deadRuns;
        RunRecord? record = null;
        try
        {
            folder = new RunLogFolder(System.IO.Path.GetFullPath(path));
            Directory.CreateDirectory(folder.Path);
            deadRuns = CrashReport.TakeDeadRuns(folder);

            var started = time.GetLocalNow();
            var stem = RunLogFolder.Stem(started, Environment.ProcessId);
            for (var again = 2; File.Exists(folder.LogFile(stem)) || File.Exists(folder.RecordFile(stem)); again++)
            {
                // Two apps of one process, started in the same second.
                stem = RunLogFolder.Stem(started, int.Parse($"{Environment.ProcessId}{again}", CultureInfo.InvariantCulture));
            }

            // The log comes last here: its writer reads the record from then on, so nothing after it may delete the record.
            (string Name, string Value)[] facts = [.. RunFacts.Read(program, args, started)];
            record = RunRecord.Create(folder.RecordFile(stem));
            record.SetProgram(System.IO.Path.GetFileName(Environment.ProcessPath) ?? "", RunTrace.BuiltNow(), Environment.ProcessId);
            log = new RunLog(time, record, folder, stem, options.MaxBytes);
            foreach (var (name, value) in facts)
            {
                log.SetFact(name, value);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            record?.Delete();
            notice = new Notice(exception.Message, []);
            return new RunLog(time);
        }

        string? unpruned = null;
        try
        {
            folder.Prune(options.Runs, options.CrashedRuns);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Only told: this run's log works, and the next start tries again.
            unpruned = exception.Message;
        }

        notice = new Notice(null, deadRuns, unpruned, options.SystemCrashes);
        return log;
    }

    // Once the app's logger factory exists: tells what Open found, and watches for exceptions nothing catches.
    internal void Start(ILogger logger, in Notice notice)
    {
        _logger = logger;
        if (notice.Problem is { } problem)
        {
            LogNoFiles(logger, problem);
        }

        if (_record is null)
        {
            return;
        }

        LogOpened(logger, Path!);
        if (notice.Unpruned is { } unpruned)
        {
            LogNotPruned(logger, unpruned);
        }

        foreach (var run in notice.DeadRuns ?? [])
        {
            if (run.Reported)
            {
                LogLastRunCrashed(logger, run.Stem, run.Report);
            }
            else
            {
                LogLastRunDied(logger, run.Stem, run.LastStep, run.Report);
            }
        }

        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        // Ctrl+C, a closed console and SIGTERM end the process with no ProcessExit since .NET 10, and are no crash.
        foreach (var signal in (ReadOnlySpan<PosixSignal>)[PosixSignal.SIGINT, PosixSignal.SIGTERM, PosixSignal.SIGHUP])
        {
            _signals.Add(PosixSignalRegistration.Create(signal, _ => OnEnding()));
        }

        if (notice.SystemCrashes is { } system && notice.DeadRuns is { } dead && dead.Exists(run => run.Trace is not null))
        {
            // Only after a run that ended without a word, and never in the way of the start.
            var now = _time.GetUtcNow();
            _lookUp = new Thread(() => LookUp(system, dead, now))
            {
                IsBackground = true,
                Name = "Run Log look-up",
                Priority = ThreadPriority.BelowNormal,
            };
            _lookUp.Start();
        }
    }

    // Adds what the system noted about the dead runs to their reports, which are written already and stay as they are when
    // it knows nothing, is too slow or fails.
    [SuppressMessage("Design", "CA1031", Justification = "Nothing about an earlier run's crash may end this one.")]
    private void LookUp(SystemCrashes system, List<CrashReport.DeadRun> dead, DateTimeOffset now)
    {
        List<SystemFault> faults = [];
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5), _time);
            faults = system.Read(limit.Token);
        }
        catch (Exception)
        {
            // It may still have kept a snapshot.
        }

        foreach (var run in dead)
        {
            if (run.Trace is not { } trace)
            {
                continue;
            }

            try
            {
                var others = dead.FindAll(other => other.Trace is not null && other.Stem != run.Stem).ConvertAll(other => other.Trace!.Value);
                var fault = run.Alone ? SystemCrashes.Match(trace, others, faults, now) : null;
                var dump = system.Dump(trace);
                if (fault is null && dump is null)
                {
                    continue;
                }

                CrashReport.Add(run.Report, Scrub(Describe(fault, dump)));
                LogSystemKnows(_logger!, fault is { } it ? "a fault in " + it.Module : "a memory snapshot", run.Stem, run.Report);
            }
            catch (Exception)
            {
                // The report is there without it.
            }
        }
    }

    private static string Describe(SystemFault? fault, FileInfo? dump)
    {
        var text = new StringBuilder();
        if (fault is { } it)
        {
            text.AppendLine();
            text.AppendLine(CultureInfo.InvariantCulture, $"Windows reported a fault in {it.Module} {it.Version}, code {it.Code}, offset {it.Offset}, at {it.At.ToLocalTime():yyyy-MM-dd HH:mm:ss}.");
            text.AppendLine("That is where the fault showed, which need not be its cause.");
            if (it.Module.Equals("coreclr.dll", StringComparison.OrdinalIgnoreCase))
            {
                text.AppendLine("coreclr.dll is .NET itself: it can stand for a fault in any library that C# code called.");
            }
        }

        if (dump is not null)
        {
            text.AppendLine();
            text.AppendLine(CultureInfo.InvariantCulture, $"Windows kept a memory snapshot of the run, {dump.Length / 1e6:F1} MB: {dump.FullName}");
            text.AppendLine("It can hold anything the game had in memory, personal data too, so be careful who gets it.");
        }

        return text.ToString();
    }

    // Writes this run's Crash Report, once: the exception that ends a run often passes several places on its way out.
    // Call it on the thread that failed, before anything else runs there. Never throws.
    [SuppressMessage("Design", "CA1031", Justification = "The process is ending with the exception it is told about; nothing here may replace it.")]
    internal void Crash(Exception exception)
    {
        if (_record is null || Interlocked.CompareExchange(ref _crash, exception, null) is not null || !TryHold())
        {
            return;
        }

        try
        {
            string facts;
            string lines;
            string steps;
            lock (_gate)
            {
                facts = Lines(_facts);
                lines = _record.Tail(ReportLogBytes);
                steps = CrashReport.Steps(_record);
            }

            var thread = Environment.CurrentManagedThreadId == _mainThread ? "main" : Thread.CurrentThread.Name ?? "unnamed";
            var report = _folder!.ReportFile(_stem);
            CrashReport.Write(
                report, _time.GetLocalNow(), _time.GetElapsedTime(_started), thread, Scrub(Describe(exception)), steps, facts, lines, System.IO.Path.GetFileName(Path!));
            lock (_gate)
            {
                _record.State = RunState.Reported;
            }

            if (_logger is { } logger)
            {
                LogCrashed(logger, report);
            }

            _writer!.Flush();
        }
        catch (Exception)
        {
            // The next start finds the record still running and writes a report from that.
        }
        finally
        {
            Release();
        }
    }

    // Ends the run's files: the last thing the host does. A clean end leaves only the log.
    internal void Close()
    {
        if (_record is null)
        {
            return;
        }

        AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        foreach (var signal in _signals)
        {
            signal.Dispose();
        }

        var released = Task.CompletedTask;
        lock (_gate)
        {
            if (_closing)
            {
                return;
            }

            _closing = true;
            if (_holds > 0)
            {
                _released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                released = _released.Task;
            }
        }

        // What the system knew of an earlier crash goes into that report now or never.
        var limit = TimeSpan.FromSeconds(2);
        _lookUp?.Join(limit);

        // A crash or a signal on another thread ends first: it still reads the record, and its lines belong in the log.
        WaitFor(released, limit);
        lock (_gate)
        {
            _closed = true;
        }

        // No Frame or Tick runs any more, so nothing writes their steps while the record goes.
        WaitFor(_writer!.Close(), limit);
        Frame.Close();
        Tick.Close();
        lock (_gate)
        {
            if (_record.State == RunState.Running)
            {
                _record.State = RunState.Ended;
            }
        }

        // Someone still stuck on the disk reads the record's memory, and then takes it away when done. If the process is gone before that,
        // the next start does, without a word.
        Leave();
    }

    // One user of the record less. The last takes it away: its file too, unless that has a crash to tell the next start of.
    private void Leave()
    {
        lock (_gate)
        {
            if (--_users > 0)
            {
                return;
            }
        }

        if (_record!.State == RunState.Ended)
        {
            _record.Delete();
        }
        else
        {
            _record.Dispose();
        }
    }

    // What the app's host is at: starting a Feature, running, or disposing a service. Any thread may dispose the app while
    // Run() returns on another, so unlike the Frame's and the Tick's this step takes the gate.
    internal void EnterApp(string step, string detail = "")
    {
        if (_record is null)
        {
            return;
        }

        lock (_gate)
        {
            if (!_closed)
            {
                _app.Enter(step);
                _app.Detail(detail);
            }
        }
    }

    // Keeps the record's memory for a thread that reads it outside the gate, until Release. False once Close has begun.
    private bool TryHold()
    {
        lock (_gate)
        {
            if (_closing)
            {
                return false;
            }

            _holds++;
            _users++;
            return true;
        }
    }

    private void Release()
    {
        lock (_gate)
        {
            if (--_holds == 0)
            {
                _released?.SetResult();
            }
        }

        Leave();
    }

    private void WaitFor(Task task, TimeSpan limit)
    {
        try
        {
            task.WaitAsync(limit, _time).GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
        }
    }

    // A log entry, from any thread.
    internal void Write(LogLevel level, string category, string message, Exception? exception)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            Append($"{Name(level)} {category}: {Scrub(message)}{(exception is null ? "" : Environment.NewLine + Scrub(Describe(exception)))}");
        }

        _writer!.Wake();
    }

    // Puts one entry into the ring, under the gate.
    private void Append(string text)
    {
        var head = 0;
        if (System.Text.Unicode.Utf8.TryWrite(_entry, CultureInfo.InvariantCulture, $"{_time.GetLocalNow():HH:mm:ss.fff} ", out var stamp))
        {
            head = stamp;
        }

        System.Text.Unicode.Utf8.FromUtf16(text, _entry.AsSpan(head, MaxEntryBytes - head), out var read, out var length);
        length += head;
        if (read < text.Length)
        {
            length += Encoding.UTF8.GetBytes(" [cut]", _entry.AsSpan(length));
        }

        length += Encoding.UTF8.GetBytes(Environment.NewLine, _entry.AsSpan(length));
        if (!_record!.TryAppend(_entry.AsSpan(0, length)))
        {
            _writer!.Drop();
        }
    }

    // The player's home folder holds their user name, so the files say ~ instead.
    private string Scrub(string text) => _home.Length == 0 ? text : ScrubHome(text, _home);

    internal static string ScrubHome(string text, string home)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (OperatingSystem.IsWindows())
        {
            text = text.Replace(home.Replace('\\', '/'), "~", comparison);
        }

        return text.Replace(home, "~", comparison);
    }

    [SuppressMessage("Design", "CA1031", Justification = "An exception whose own text throws must not hide the crash.")]
    private static string Describe(Exception exception)
    {
        try
        {
            return exception.ToString();
        }
        catch (Exception)
        {
            return $"{exception.GetType()} (its description failed){Environment.NewLine}{exception.StackTrace}";
        }
    }

    private static string Lines(List<(string Name, string Value)> facts)
    {
        var text = new StringBuilder();
        foreach (var (name, value) in facts)
        {
            text.Append(name).Append(": ").Append(value).Append(Environment.NewLine);
        }

        return text.ToString();
    }

    private static string Name(LogLevel level) => level switch
    {
        LogLevel.Trace => "trace",
        LogLevel.Debug => "debug",
        LogLevel.Information => "info ",
        LogLevel.Warning => "WARN ",
        LogLevel.Error => "ERROR",
        LogLevel.Critical => "CRASH",
        _ => "     ",
    };

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            Crash(exception);
        }
    }

    private void OnProcessExit(object? sender, EventArgs e) => OnEnding();

    // The process ends, or is asked to, without the app being disposed first: a normal end. Other threads may still run
    // Frames, so the record's memory stays; the next start deletes its file. The game may turn a signal into its own
    // stop request, and then a crash the engine sees while it stops still gets its report.
    private void OnEnding()
    {
        // The game's own stop may close the log on the main thread meanwhile.
        if (!TryHold())
        {
            return;
        }

        try
        {
            lock (_gate)
            {
                if (_record!.State != RunState.Running)
                {
                    return;
                }

                _record.State = RunState.Ended;
            }

            _writer!.Flush();
        }
        finally
        {
            Release();
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        if (_logger is { } logger)
        {
            LogUnobserved(logger, e.Exception);
        }
    }

    [LoggerMessage(1, LogLevel.Information, "Logging this run to {Path}; the file stays on this computer")]
    private static partial void LogOpened(ILogger logger, string path);

    [LoggerMessage(2, LogLevel.Warning, "No log file or Crash Report for this run: {Problem}")]
    private static partial void LogNoFiles(ILogger logger, string problem);

    [LoggerMessage(3, LogLevel.Critical, "The game crashed. What happened is in {Report}")]
    private static partial void LogCrashed(ILogger logger, string report);

    [LoggerMessage(4, LogLevel.Warning, "The run of {Run} crashed. What happened is in {Report}")]
    private static partial void LogLastRunCrashed(ILogger logger, string run, string report);

    [LoggerMessage(5, LogLevel.Warning, "The run of {Run} did not end normally. Something may have stopped it, such as a debugger or a task manager, the computer may have gone off, or it crashed outside the engine's code. Its last step was {Step}. What is known is in {Report}")]
    private static partial void LogLastRunDied(ILogger logger, string run, string step, string report);

    [LoggerMessage(6, LogLevel.Error, "A background task failed and nothing looked at its exception")]
    private static partial void LogUnobserved(ILogger logger, Exception exception);

    [LoggerMessage(7, LogLevel.Warning, "The files of older runs could not be deleted: {Problem}")]
    private static partial void LogNotPruned(ILogger logger, string problem);

    [LoggerMessage(8, LogLevel.Information, "Windows noted {What} for the run of {Run}. The details are in {Report}")]
    private static partial void LogSystemKnows(ILogger logger, string what, string run, string report);

    /// <summary>
    /// What <see cref="Open"/> has to tell once there is a logger: why there are no files, earlier runs that did not end
    /// normally, why old files are still there, and whom to ask about those runs.
    /// </summary>
    internal readonly record struct Notice(string? Problem, List<CrashReport.DeadRun>? DeadRuns, string? Unpruned = null, SystemCrashes? SystemCrashes = null);
}

/// <summary>Sends the app's log entries to its <see cref="RunLog"/>.</summary>
internal sealed class RunLogProvider(RunLog log) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new Logger(log, categoryName);

    // The host closes the log itself, after the factory.
    public void Dispose()
    {
    }

    private sealed class Logger(RunLog log, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            log.Write(logLevel, category, formatter(state, exception), exception);
    }
}
