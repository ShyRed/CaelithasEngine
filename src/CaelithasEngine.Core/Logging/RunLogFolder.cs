using System.Globalization;

namespace CaelithasEngine.Core.Logging;

/// <summary>The files of an app's runs in one folder: their names, and deleting the oldest runs' files.</summary>
/// <remarks>
/// Every file of a run starts with its stem, <c>2026-12-25_12-03-04_12345</c>: when it started, in local time, and its
/// process id. So a folder sorts by age, several instances of a game never share a file, and nothing but such files is
/// ever deleted. <c>.log</c>, then <c>.2.log</c> and on, hold the log; <c>.crash.txt</c> the Crash Report;
/// <c>.run</c> the <see cref="RunRecord"/>, only while the run lasts or after it died.
/// </remarks>
internal sealed class RunLogFolder(string path)
{
    private const string StampFormat = "yyyy-MM-dd_HH-mm-ss";

    public string Path { get; } = path;

    public static string Stem(DateTimeOffset started, int processId) =>
        string.Create(CultureInfo.InvariantCulture, $"{started.ToString(StampFormat, CultureInfo.InvariantCulture)}_{processId}");

    public string RecordFile(string stem) => System.IO.Path.Combine(Path, stem + RunRecord.Extension);

    public string LogFile(string stem, int part = 1) =>
        System.IO.Path.Combine(Path, part == 1 ? stem + ".log" : string.Create(CultureInfo.InvariantCulture, $"{stem}.{part}.log"));

    public string ReportFile(string stem) => System.IO.Path.Combine(Path, stem + ".crash.txt");

    /// <summary>The newest part of a run's log, or null when it has none.</summary>
    public string? NewestLogFile(string stem)
    {
        string? newest = null;
        var newestPart = 0;
        foreach (var file in Directory.GetFiles(Path, stem + "*.log"))
        {
            var rest = System.IO.Path.GetFileName(file.AsSpan())[stem.Length..^".log".Length];
            var part = rest.IsEmpty ? 1
                : rest[0] == '.' && int.TryParse(rest[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
            if (part > newestPart)
            {
                (newest, newestPart) = (file, part);
            }
        }

        return newest;
    }

    /// <summary>The stems of every run with a file here, oldest first.</summary>
    public List<string> Runs()
    {
        var stems = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path))
        {
            if (StemOf(System.IO.Path.GetFileName(file)) is { } stem)
            {
                stems.Add(stem);
            }
        }

        return [.. stems];
    }

    /// <summary>
    /// Deletes the files of all but the newest <paramref name="keep"/> runs and the newest <paramref name="keepCrashed"/>
    /// with a Crash Report, leaving every run that still goes on.
    /// </summary>
    public void Prune(int keep, int keepCrashed)
    {
        var runs = Runs();
        var crashed = 0;
        for (var i = runs.Count - 1; i >= 0; i--)
        {
            var keptAsCrashed = File.Exists(ReportFile(runs[i])) && crashed++ < keepCrashed;
            if (keptAsCrashed || runs.Count - i <= Math.Max(1, keep) || RunRecord.IsHeld(RecordFile(runs[i])))
            {
                continue;
            }

            foreach (var file in Directory.GetFiles(Path, runs[i] + ".*"))
            {
                TryDelete(file);
            }
        }
    }

    public static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Open in an editor, perhaps: the next start tries again.
        }
    }

    // The stem a file name starts with, or null for a file that is not a run's.
    private static string? StemOf(string name)
    {
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        if (dot <= StampFormat.Length + 1 || name[StampFormat.Length] != '_'
            || !DateTime.TryParseExact(name.AsSpan(0, StampFormat.Length), StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            || !long.TryParse(name.AsSpan(StampFormat.Length + 1, dot - StampFormat.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            return null;
        }

        var kind = name.AsSpan(dot);
        return kind.EndsWith(".log", StringComparison.Ordinal) || kind.SequenceEqual(".crash.txt") || kind.SequenceEqual(RunRecord.Extension)
            ? name[..dot]
            : null;
    }
}
