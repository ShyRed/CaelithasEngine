using System.Globalization;

using CaelithasEngine.Core.Logging;

namespace CaelithasEngine.Core.Hosting;

// Reads the host's own command-line flags.
internal static class CommandLine
{
    // --run-log <folder> and --no-run-log, over what the game chose.
    public static RunLogOptions? RunLog(IReadOnlyList<string> args, RunLogOptions? options)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "--no-run-log")
            {
                return null;
            }

            if (args[i] == "--run-log")
            {
                var folder = i + 1 < args.Count ? args[i + 1] : "";
                return !string.IsNullOrWhiteSpace(folder) && !folder.StartsWith("--", StringComparison.Ordinal)
                    ? (options ?? new RunLogOptions()) with { Folder = ScriptedRun.OutputPath("--run-log", folder) }
                    : throw new ArgumentException($"--run-log needs a folder, such as --run-log out/logs, not '{folder}'.", nameof(args));
            }
        }

        return options;
    }

    // The N of "<flag> N", or 0 when the flag is absent.
    public static long Limit(IReadOnlyList<string> args, string flag, string unit)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] != flag)
            {
                continue;
            }

            var value = i + 1 < args.Count ? args[i + 1] : "";
            return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var limit) && limit > 0
                ? limit
                : throw new ArgumentException($"{flag} needs a whole number of {unit} above zero, such as {flag} 300, not '{value}'.", nameof(args));
        }

        return 0;
    }
}
