using System.Diagnostics;

namespace CaelithasEngine.Bench;

/// <summary>Runs child processes and waits for them: git, dotnet, and this tool itself.</summary>
internal static class Processes
{
    /// <summary>Runs <paramref name="file"/> and returns its standard output.</summary>
    /// <param name="file">The executable.</param>
    /// <param name="workingDirectory">Where it runs.</param>
    /// <param name="arguments">Each argument, passed without a shell.</param>
    /// <exception cref="InvalidOperationException">The process exits with a non-zero code. Its error output is in the message.</exception>
    public static string Run(string file, string workingDirectory, params string[] arguments)
    {
        var start = new ProcessStartInfo(file)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {file}.");

        // Read both streams at once: a full pipe blocks the child.
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0
            ? output
            : throw new InvalidOperationException($"{file} {string.Join(' ', arguments)} failed with code {process.ExitCode}:{Environment.NewLine}{error.GetAwaiter().GetResult()}{output}");
    }

    /// <summary>The <c>dotnet</c> executable that runs this tool.</summary>
    public static string Dotnet => Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet";
}
