using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Core.Logging;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Core.Tests.Logging;

// Serial: a built app routes BRUTAL's process-wide LogSystem. The filesystem is this module's edge, so each test gets its
// own real temporary folder.
[Collection(SerialTests.Name)]
public sealed partial class RunLogTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly RecordingLoggerProvider _console = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Run_EndsNormally_LeavesOneLogWithItsFactsAndNothingPersonal()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        using (var app = Build(["--ticks", "2", "--password", "hunter2", "--token=abc123"]))
        {
            app.Context.RunLog.SetFact("Graphics Quality", "High");
            Say(app, "Loaded " + Path.Combine(home, "saves", "one.save"));

            // Said right before something that may take the computer down, a line is in the file at once.
            app.Context.RunLog.FlushToDisk();
            using (var file = new StreamReader(new FileStream(app.Context.RunLog.Path!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
            {
                Assert.Contains("one.save", file.ReadToEnd(), StringComparison.Ordinal);
            }

            Assert.Equal(0, app.Run());
        }

        var path = Assert.Single(Directory.GetFiles(_folder.Path));
        var log = File.ReadAllText(path);
        Assert.EndsWith(".log", path, StringComparison.Ordinal);
        Assert.Contains("Engine: CaelithasEngine ", log, StringComparison.Ordinal);
        Assert.Contains("Flags: --ticks --password --token" + Environment.NewLine, log, StringComparison.Ordinal);
        Assert.Contains("Graphics Quality: High", log, StringComparison.Ordinal);
        Assert.Contains($"Game: Loaded {Path.Combine("~", "saves", "one.save")}", log, StringComparison.Ordinal);
        Assert.Contains("CaelithasEngine.Host: Stopped", log, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", log, StringComparison.Ordinal);
        Assert.DoesNotContain("abc123", log, StringComparison.Ordinal);
        Assert.DoesNotContain(home, log, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(_console.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    [Theory]
    [InlineData("Start", "App: starting, UseFault()", "main")]
    [InlineData("Frame", "Frame: 1, RunLogTests+FaultFeature+Fault, on purpose", "main")]
    [InlineData("Tick", "Tick: 1, RunLogTests+FaultFeature+Fault, on purpose", "Authority")]
    public void Run_Crashes_WritesOneReportSayingWhereAndTheNextStartNamesItOnce(string where, string step, string thread)
    {
        var failure = Record.Exception(() =>
        {
            using var app = Build([], where);
            app.Run();
        });

        Assert.Equal("It broke.", failure?.Message);
        var report = Assert.Single(Directory.GetFiles(_folder.Path, "*.crash.txt"));
        var text = File.ReadAllText(report);
        Assert.Contains("System.InvalidOperationException: It broke.", text, StringComparison.Ordinal);
        Assert.Contains(step, text, StringComparison.Ordinal);
        Assert.Contains("Thread: " + thread, text, StringComparison.Ordinal);
        Assert.Contains("Engine: CaelithasEngine ", text, StringComparison.Ordinal);
        Assert.Contains("CaelithasEngine.RunLog: Logging this run", text, StringComparison.Ordinal);
        Assert.Contains(_console.Entries, entry => entry.Level == LogLevel.Critical && entry.Message.Contains(report, StringComparison.Ordinal));

        Build([]).Dispose();
        Build([]).Dispose();
        var told = Assert.Single(_console.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains(report, told.Message, StringComparison.Ordinal);
    }

    // A crash on a thread of the game's own, or Ctrl+C, reads the run's memory while the main thread may be closing it. When that one has
    // waited long enough and goes on, the crash still ends its report, and the last to be done with the record lets go of it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Dispose_WhileAnotherThreadWritesTheCrashReport_WaitsForItOrLeavesItTheRecord(bool isTooSlow)
    {
        using var met = new ManualResetEventSlim();
        var time = new MeetingTime { FirstLimitIsOver = isTooSlow };
        var app = Build([], time: time);
        var closer = new Thread(() =>
        {
            app.Dispose();
            met.Set();
        });
        time.CrashReads = () =>
        {
            // The report is half done. On until the closing thread waits for it, or, if it does not wait any longer, has closed the log.
            time.CloserWaits = (closer, isTooSlow ? () => { } : met.Set);
            closer.Start();
            met.Wait(TestContext.Current.CancellationToken);
        };

        app.Context.RunLog.Crash(new InvalidOperationException("It broke."));
        closer.Join();

        var report = Assert.Single(Directory.GetFiles(_folder.Path, "*.crash.txt"));
        Assert.Equal(!isTooSlow, File.ReadAllText(Assert.Single(Directory.GetFiles(_folder.Path, "*.log"))).Contains("The game crashed", StringComparison.Ordinal));
        Build([]).Dispose();
        Assert.Contains(report, Assert.Single(_console.Entries, entry => entry.Level == LogLevel.Warning).Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(_folder.Path, "*.run"));
    }

    // What a process that dies in native code leaves is what its files hold at that moment, so a copy of a live run's is it.
    [Fact]
    public void Start_AfterARunDiedWithoutAWord_ReportsItOnceAndLeavesALiveRunAlone()
    {
        using var after = new TemporaryFolder();
        FileStream reader;
        using (var app = Build([]))
        {
            app.Context.RunLog.SetFact("GPU", "A test GPU");
            app.Context.Authority.RunTicks(3);
            Say(app, "The last words");
            CopyAsDead(after);
            Build([]).Dispose();
            Assert.DoesNotContain(_console.Entries, entry => entry.Level >= LogLevel.Warning);
            reader = new FileStream(LiveRecord(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }

        // Something that reads a record as its run ends, as a virus scanner may, keeps Windows from deleting it: the next start does, without a word.
        reader.Dispose();
        Build([]).Dispose();
        Assert.Empty(Directory.GetFiles(_folder.Path, "*.run"));

        // Another start that takes the dead run over at the same moment holds its record: this one leaves it alone.
        using (new FileStream(Assert.Single(Directory.GetFiles(after.Path, "*.run")), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Build([], folder: after.Path).Dispose();
            Assert.Empty(Directory.GetFiles(after.Path, "*.crash.txt"));
            Assert.DoesNotContain(_console.Entries, entry => entry.Level >= LogLevel.Warning);
        }

        Build([], folder: after.Path).Dispose();
        Build([], folder: after.Path).Dispose();

        var told = Assert.Single(_console.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("did not end normally", told.Message, StringComparison.Ordinal);
        Assert.Contains("Tick 2, RunLogTests+FaultFeature+Fault", told.Message, StringComparison.Ordinal);
        var report = Assert.Single(Directory.GetFiles(after.Path, "*.crash.txt"));
        var text = File.ReadAllText(report);
        Assert.Contains("GPU: A test GPU", text, StringComparison.Ordinal);
        Assert.Contains("The last words", text, StringComparison.Ordinal);
        Assert.Contains("The last words", File.ReadAllText(report.Replace(".crash.txt", ".log", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(after.Path, "*.run"));
    }

    // Windows' own reports name the module of a fault no code of ours sees. A wrong name is worse than none.
    [Theory]
    [InlineData("its crash", "driver.dll 1.2.3.4, code c0000005, offset 16ca6f")]
    [InlineData("its crash, raised by the runtime", "coreclr.dll is .NET itself")]
    [InlineData("a crash of another build", null)]
    [InlineData("a crash of another program", null)]
    [InlineData("a crash from before it was last seen", null)]
    [InlineData("two crashes since", null)]
    [InlineData("a second dead run, one crash", null)]
    [InlineData("another run reported a crash since", null)]
    [InlineData("a Windows without such reports", null)]
    public void Start_AfterARunDiedWithoutAWord_AddsWhatWindowsReportedOnlyWhenItCanBeNoOtherRuns(string windowsHas, string? expected)
    {
        using var after = new TemporaryFolder();
        using (var app = Build([]))
        {
            CopyAsDead(after);
        }

        var log = Assert.Single(Directory.GetFiles(after.Path, "*.log"));
        var stem = Path.GetFileNameWithoutExtension(log);
        var program = Path.GetFileName(Environment.ProcessPath)!;
        var crash = new SystemFault(Guid.NewGuid(), File.GetLastWriteTimeUtc(log), program, RunTrace.BuiltNow(), "driver.dll", "1.2.3.4", "c0000005", "16ca6f");
        List<SystemFault> faults = windowsHas switch
        {
            "its crash, raised by the runtime" => [crash with { Module = "coreclr.dll" }],
            "a crash of another build" => [crash with { Built = crash.Built + 1 }],
            "a crash of another program" => [crash with { Program = "Other.exe" }],
            "a crash from before it was last seen" => [crash with { At = crash.At.AddSeconds(-1) }],
            "two crashes since" => [crash, crash with { Id = Guid.NewGuid() }],
            _ => [crash, crash], // one report, seen in Windows' queue and in its archive
        };
        if (windowsHas == "a second dead run, one crash")
        {
            foreach (var file in Directory.GetFiles(after.Path))
            {
                File.Copy(file, after.Combine("2026-01-01_10-00-00_1" + Path.GetExtension(file)));
            }
        }
        else if (windowsHas == "another run reported a crash since")
        {
            File.WriteAllText(after.Combine("2026-01-01_10-00-00_1.crash.txt"), "earlier");
        }

        using var dumps = new TemporaryFolder();
        File.WriteAllText(dumps.Combine($"{program}.{Environment.ProcessId}.dmp"), "memory");
        var system = new SystemCrashes(_ => windowsHas == "a Windows without such reports" ? throw new DllNotFoundException() : faults, dumps.Path);
        using (Build([], options: new RunLogOptions { Folder = after.Path, SystemCrashes = system }))
        {
            // The look-up has its own thread, and an app that closes waits for it for two seconds only. It says so when it is done.
            Eventually.Until(
                () => _console.Entries.Any(entry => entry.Message.StartsWith("Windows noted ", StringComparison.Ordinal) && entry.Message.Contains(stem, StringComparison.Ordinal)),
                "what Windows knew to be in the report");
        }

        var text = File.ReadAllText(after.Combine(stem + ".crash.txt"));
        Assert.Contains("did not end normally", text, StringComparison.Ordinal);
        Assert.Equal(expected is not null, text.Contains("Windows reported a fault", StringComparison.Ordinal));
        Assert.Contains(expected ?? "", text, StringComparison.Ordinal);

        // The snapshot's name says whose it is, so it needs no other proof.
        Assert.Contains($"{program}.{Environment.ProcessId}.dmp", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Start_KeepsTheNewestRunsAndCrashesWithinTheirBytesAndNoOtherFileIsTouched()
    {
        var notes = _folder.Combine("2020-01-01 my notes.log");
        File.WriteAllText(notes, "mine");
        string[] old = ["2020-01-01_10-00-00_1.log", "2020-01-01_10-00-00_1.crash.txt", "2020-01-03_10-00-00_1.log"];
        string[] kept = ["2020-01-02_10-00-00_1.log", "2020-01-02_10-00-00_1.crash.txt", "2020-01-04_10-00-00_1.log"];
        foreach (var name in (string[])[.. old, .. kept])
        {
            File.WriteAllText(_folder.Combine(name), "earlier");
        }

        using (var app = Build([], options: new RunLogOptions { Folder = _folder.Path, Runs = 2, CrashedRuns = 1, MaxBytes = 40_000 }))
        {
            for (var i = 0; i < 40; i++)
            {
                Say(app, $"Entry {i} {new string('x', 4000)}");
            }
        }

        Assert.Equal("mine", File.ReadAllText(notes));
        Assert.All(old, name => Assert.False(File.Exists(_folder.Combine(name)), name));
        Assert.All(kept, name => Assert.True(File.Exists(_folder.Combine(name)), name));
        var logs = Directory.GetFiles(_folder.Path, "*.log").Where(file => !Path.GetFileName(file).StartsWith("2020-01-0", StringComparison.Ordinal)).ToArray();
        var all = string.Concat(logs.Select(File.ReadAllText));
        Assert.Equal(4, logs.Length);
        Assert.Contains("Engine: CaelithasEngine ", all, StringComparison.Ordinal);
        Assert.Contains("Entry 39 ", all, StringComparison.Ordinal);
        Assert.DoesNotContain("Entry 15 ", all, StringComparison.Ordinal);
        Assert.All(logs, file => Assert.InRange(new FileInfo(file).Length, 1, 10_000));
    }

    [Theory]
    [InlineData("--run-log", 1)]
    [InlineData("--no-run-log", 0)]
    public void Start_FolderCannotBeUsedOrFilesAreOff_RunsWithoutFiles(string flag, int warnings)
    {
        var file = _folder.Combine("a-file");
        File.WriteAllText(file, "");

        using (var app = Build([flag, file, "--ticks", "1"]))
        {
            Assert.Null(app.Context.RunLog.Path);
            app.Context.RunLog.SetFact("Graphics Quality", "High");
            Assert.Equal(0, app.Run());
        }

        Assert.Equal([file], Directory.GetFiles(_folder.Path));
        Assert.Equal(warnings, _console.Entries.Count(entry => entry.Level == LogLevel.Warning));
    }

    // The test's own folder without its drive: Windows would make it on whatever drive the run is on, so Build() refuses
    // it first. On Linux it is the whole path, and the files go there.
    [Fact]
    public void Build_RunLogFolderWithoutItsDrive_IsRefusedOnWindowsBeforeItIsMade()
    {
        var folder = _folder.Combine("logs");
        folder = "/" + Path.GetRelativePath(Path.GetPathRoot(folder)!, folder);

        var failure = Record.Exception(() => Build(["--run-log", folder]).Dispose());

        if (OperatingSystem.IsWindows())
        {
            Assert.StartsWith($"--run-log can't write to '{folder}': ", Assert.IsType<ArgumentException>(failure).Message, StringComparison.Ordinal);
            Assert.False(Directory.Exists(folder));
            return;
        }

        Assert.Null(failure);
        Assert.Single(Directory.GetFiles(folder, "*.log"));
    }

    // A process that dies leaves both files as they are at one moment. The log's writer may run between two copies, so they
    // count only if the record is the same before and after.
    private void CopyAsDead(TemporaryFolder to) => Eventually.Until(
        () =>
        {
            var before = Read(LiveRecord());
            foreach (var file in Directory.GetFiles(_folder.Path))
            {
                File.WriteAllBytes(to.Combine(Path.GetFileName(file)), Read(file));
            }

            return Read(LiveRecord()).AsSpan().SequenceEqual(before);
        },
        "the log's writer to be still for a moment");

    private string LiveRecord() => Assert.Single(Directory.GetFiles(_folder.Path, "*.run"));

    private static byte[] Read(string file)
    {
        using var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var copy = new MemoryStream();
        from.CopyTo(copy);
        return copy.ToArray();
    }

    private static void Say(EngineApp app, string text) => LogText(app.Context.Logging.CreateLogger("Game"), text);

    [LoggerMessage(1, LogLevel.Information, "{Text}")]
    private static partial void LogText(ILogger logger, string text);

    private EngineApp Build(string[] args, string fault = "", string? folder = null, RunLogOptions? options = null, TimeProvider? time = null)
    {
        var builder = EngineApp.CreateBuilder(args).UseAuthority();
        builder.Workers = new WorkerOptions { ProcessorCount = 2, Priority = ThreadPriority.Normal, GenerationThreads = 1 };
        builder.ConfigureLogging(logging => logging.ClearProviders().AddProvider(_console));
        builder.Time = time ?? new MeetingTime();
        builder.RunLog = options ?? new RunLogOptions { Folder = folder ?? _folder.Path, SystemCrashes = null };
        if (fault is "Start" or "Frame")
        {
            builder.UseClient();
        }

        return builder.Use(new FaultFeature(fault)).Build();
    }

    // No limit on this clock ever comes, so a slow machine can't end a wait and with it what a run leaves behind (#673). It also tells a
    // test where two threads are: the crashing one asks for the time, the closing one for a timer.
    private sealed class MeetingTime : TimeProvider
    {
        private readonly Thread _crashing = Thread.CurrentThread;

        public Action? CrashReads { get; set; }

        public (Thread Thread, Action Met)? CloserWaits { get; set; }

        /// <summary>Whether the first wait of the closing thread is over at once.</summary>
        public bool FirstLimitIsOver { get; set; }

        public override DateTimeOffset GetUtcNow()
        {
            if (Thread.CurrentThread == _crashing && CrashReads is { } reads)
            {
                CrashReads = null;
                reads();
            }

            return base.GetUtcNow();
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            dueTime = period == Timeout.InfiniteTimeSpan ? Timeout.InfiniteTimeSpan : dueTime;
            if (CloserWaits is { } closer && closer.Thread == Thread.CurrentThread)
            {
                if (FirstLimitIsOver)
                {
                    (FirstLimitIsOver, dueTime) = (false, TimeSpan.Zero);
                }

                closer.Met();
            }

            return base.CreateTimer(callback, state, dueTime, period);
        }
    }

    // Ticks and Frames that do nothing until their second, where the asked one fails.
    private sealed class FaultFeature(string fault) : Feature
    {
        public override string UseCall => "UseFault()";

        protected internal override void Start(GameContext game)
        {
            game.Authority.Add(new Fault(fault == "Tick"));
            if (fault == "Frame")
            {
                game.Client.Add(new Fault(true));
            }

            if (fault == "Start")
            {
                throw new InvalidOperationException("It broke.");
            }
        }

        private sealed class Fault(bool fails) : ITickSystem, IFrameSystem
        {
            public void Tick(in TickContext tick) => Fail(tick.Game.RunLog.Tick, tick.Tick);

            public void Frame(in FrameContext frame) => Fail(frame.Game.RunLog.Frame, frame.Frame);

            private void Fail(RunStep step, long number)
            {
                if (fails && number == 1)
                {
                    step.Detail("on purpose");
                    throw new InvalidOperationException("It broke.");
                }
            }
        }
    }
}
