using System.Globalization;
using System.Text;

namespace CaelithasEngine.Core.Logging;

/// <summary>Writes Crash Reports: from a run that is crashing, or from what a dead one left behind.</summary>
internal static unsafe class CrashReport
{
    /// <summary>An earlier run that did not end normally.</summary>
    /// <param name="Stem">When it started and its process id, as its files are named.</param>
    /// <param name="Report">Its Crash Report's path.</param>
    /// <param name="LastStep">The last thing it was known to do.</param>
    /// <param name="Reported">Whether the run wrote the report itself.</param>
    /// <param name="Trace">What finds the system's own word on its crash; null when there is no use in asking.</param>
    /// <param name="Alone">Whether no other run has crashed since this one was last seen, as far as the folder says.</param>
    internal readonly record struct DeadRun(string Stem, string Report, string LastStep, bool Reported, RunTrace? Trace = null, bool Alone = false);

    public static void Write(
        string path, DateTimeOffset now, TimeSpan ran, string thread, string error, string steps, string facts, string lines, string log)
    {
        var text = Start("What happened");
        Indent(text, error);
        Heading(text, "Where");
        Indent(text, string.Create(CultureInfo.InvariantCulture, $"Time: {now:yyyy-MM-dd HH:mm:ss zzz}, {ran.TotalSeconds:F1} s after the start"));
        Indent(text, $"Thread: {thread}");
        Indent(text, steps);
        Heading(text, "The run");
        Indent(text, facts);
        Indent(text, string.Create(
            CultureInfo.InvariantCulture, $"Memory in use: {Environment.WorkingSet >> 20} MiB, {GC.GetTotalMemory(forceFullCollection: false) >> 20} MiB of it managed"));
        End(text, lines, log);
        File.WriteAllText(path, text.ToString());
    }

    /// <summary>Finds the runs whose process is gone without a clean end, finishes their logs and reports, and clears their records.</summary>
    public static List<DeadRun> TakeDeadRuns(RunLogFolder folder)
    {
        var dead = new List<DeadRun>();
        var runs = folder.Runs();

        // Before any report is written here: when each earlier crash was reported.
        var reports = runs.ConvertAll(stem => (Stem: stem, At: File.GetLastWriteTimeUtc(folder.ReportFile(stem))));
        foreach (var stem in runs)
        {
            if (!File.Exists(folder.RecordFile(stem)) || RunRecord.TryTake(folder.RecordFile(stem)) is not { } record)
            {
                continue;
            }

            try
            {
                if (record.State != RunState.Ended)
                {
                    // Before its last lines are added to it.
                    DateTimeOffset? lastSeen = folder.NewestLogFile(stem) is { } log ? File.GetLastWriteTimeUtc(log) : null;
                    var run = Finish(folder, stem, record);
                    dead.Add(run.Reported || lastSeen is not { } seen ? run : run with
                    {
                        Trace = record.Trace(seen),
                        Alone = !reports.Exists(report => report.Stem != stem && report.At >= seen),
                    });
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The disk refused the report: tell of the run all the same.
                dead.Add(new DeadRun(stem, folder.LogFile(stem), LastStep(record), Reported: false));
            }
            finally
            {
                record.Delete();
            }
        }

        return dead;
    }

    /// <summary>Adds lines to the first part of a report that is already written. It is whole at every moment.</summary>
    public static void Add(string report, string lines)
    {
        var text = File.ReadAllText(report);
        var added = new StringBuilder();
        Indent(added, lines);
        var end = text.IndexOf($"{Environment.NewLine}Where{Environment.NewLine}", StringComparison.Ordinal);
        var next = report + ".new";
        File.WriteAllText(next, text.Insert(end < 0 ? text.Length : end, added.ToString()));
        File.Move(next, report, overwrite: true);
    }

    /// <summary>The steps the app, its Frame and its Tick were at, one a line; those that never began are left out.</summary>
    public static string Steps(RunRecord record)
    {
        var text = new StringBuilder();
        foreach (var (name, track) in Tracks)
        {
            if (Step(record, track) is { } step)
            {
                text.Append(name).Append(": ").Append(step).Append(Environment.NewLine);
            }
        }

        return text.ToString();
    }

    private static readonly (string Name, int Track)[] Tracks = [("App", 0), ("Frame", 1), ("Tick", 2)];

    private static string? Step(RunRecord record, int track)
    {
        var step = RunStep.Describe(record.Track(track));
        return step.Length == 0 ? null
            : track == 0 ? step
            : string.Create(CultureInfo.InvariantCulture, $"{RunStep.Number(record.Track(track))}, {step}");
    }

    // The most telling of the steps: the Frame while the app runs, else what the host was at.
    private static string LastStep(RunRecord record)
    {
        var app = Step(record, 0) ?? "unknown";
        return app is not (Hosting.EngineApp.BuiltStep or Hosting.EngineApp.RunningStep) ? app
            : Step(record, 1) is { } frame ? $"Frame {frame}"
            : Step(record, 2) is { } tick ? $"Tick {tick}"
            : app;
    }

    private static DeadRun Finish(RunLogFolder folder, string stem, RunRecord record)
    {
        var log = folder.NewestLogFile(stem);
        if (log is not null && record.Written < record.Head)
        {
            // The lines the dead run logged and its writer had not got to.
            using var file = new FileStream(log, FileMode.Append, FileAccess.Write, FileShare.Read, bufferSize: 0);
            while (record.Written < record.Head)
            {
                var text = record.Slice(record.Written, record.Head);
                file.Write(text);
                record.Written += text.Length;
            }
        }

        var report = folder.ReportFile(stem);
        var last = LastStep(record);
        if (record.State == RunState.Reported && File.Exists(report))
        {
            return new DeadRun(stem, report, last, Reported: true);
        }

        var written = Start("What happened");
        Indent(written, "The run did not end normally, and left no word why, so this report was written by the next start. Something may have");
        Indent(written, "stopped it, such as a debugger or a task manager, the computer may have gone off, or it crashed outside the engine's own");
        Indent(written, "code, such as in a graphics driver.");
        Heading(written, "Where");
        Indent(written, Steps(record));
        Heading(written, "The run");
        Indent(written, record.Facts);
        End(written, record.Tail(16 * 1024), Path.GetFileName(log ?? folder.LogFile(stem)));
        File.WriteAllText(report, written.ToString());
        return new DeadRun(stem, report, last, Reported: false);
    }

    private static StringBuilder Start(string heading)
    {
        var text = new StringBuilder();
        text.AppendLine("Crash Report").AppendLine();
        text.AppendLine("This file is only on this computer; the game sent it nowhere. It helps the game's makers find the cause.");
        text.AppendLine("Read it before you share it: it holds the last lines of the game's log.");
        Heading(text, heading);
        return text;
    }

    private static void Heading(StringBuilder text, string heading) => text.AppendLine().AppendLine(heading);

    private static void Indent(StringBuilder text, string lines)
    {
        foreach (var line in lines.AsSpan().TrimEnd().EnumerateLines())
        {
            text.Append("  ").Append(line).AppendLine();
        }
    }

    private static void End(StringBuilder text, string lines, string log)
    {
        Heading(text, $"The last log lines (the whole log is in {log})");
        Indent(text, lines);
    }
}
