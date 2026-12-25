namespace CaelithasEngine.Core.Logging;

/// <summary>Where an app keeps its Run Logs and Crash Reports, and how many. Set it on <see cref="Hosting.EngineAppBuilder.RunLog"/>.</summary>
/// <remarks>The files stay on this computer: the engine never sends them anywhere (docs/design/run-logs.md).</remarks>
/// <example>
/// <code>
/// builder.RunLog = new RunLogOptions { Folder = RunLogOptions.DefaultFolder("Caelithas Kingdoms"), Runs = 20 };
/// </code>
/// </example>
public sealed record RunLogOptions
{
    /// <summary>The folder for the files, made when missing; <see langword="null"/> (the default) for <see cref="DefaultFolder"/> with the program's name.</summary>
    public string? Folder { get; init; }

    /// <summary>How many of the newest runs' files are kept, this one's included; older ones are deleted at the next start. 10 by default.</summary>
    public int Runs { get; init; } = 10;

    /// <summary>
    /// How many of the newest runs with a Crash Report are kept, however many clean runs came after them, so a player who
    /// plays on does not lose the report. 5 by default. All files together stay within about
    /// (<see cref="Runs"/> + <see cref="CrashedRuns"/>) × <see cref="MaxBytes"/>.
    /// </summary>
    public int CrashedRuns { get; init; } = 5;

    /// <summary>The most bytes one run's log takes, 8 MiB by default. A longer log keeps its first quarter and its newest parts.</summary>
    public long MaxBytes { get; init; } = 8L << 20;

    // What the system noted about crashes; a test brings its own.
    internal SystemCrashes? SystemCrashes { get; init; } = SystemCrashes.Current;

    /// <summary>The usual log folder for a game: <c>%LOCALAPPDATA%\Game\logs</c> on Windows, <c>$XDG_STATE_HOME/game/logs</c> on Linux.</summary>
    /// <param name="gameName">The game's folder name, such as its product name.</param>
    /// <returns>The folder, or an empty string where the user has no home folder, as some system services.</returns>
    public static string DefaultFolder(string gameName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameName);
        if (OperatingSystem.IsWindows())
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return local.Length == 0 ? "" : Path.Combine(local, gameName, "logs");
        }

        // XDG Base Directory: logs are state, and a relative $XDG_STATE_HOME is invalid and must be ignored.
        var stateHome = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        if (string.IsNullOrEmpty(stateHome) || !Path.IsPathRooted(stateHome))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (home.Length == 0)
            {
                return "";
            }

            stateHome = Path.Combine(home, ".local", "state");
        }

        return Path.Combine(stateHome, gameName.ToLowerInvariant(), "logs");
    }
}
