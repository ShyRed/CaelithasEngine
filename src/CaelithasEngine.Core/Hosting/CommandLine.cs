using System.Globalization;

namespace CaelithasEngine.Core.Hosting;

// Reads the host's own command-line flags.
internal static class CommandLine
{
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
