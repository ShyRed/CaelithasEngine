namespace CaelithasEngine.Rendering.Devices;

// A file that a run leaves when it loses the GPU, and that keeps the next run from starting: a GPU that is still recovering must
// not get new work, as a second hang can take the computer down (docs/design/gpu-tests.md, "After a lost GPU").
// For automated runs, whose script names the file in an environment variable. Without it, as on a player's computer, there is no
// file and nothing is refused.
internal static class GpuLostMark
{
    public const string Variable = "CAELITHAS_GPU_LOST_MARK";

    // Why this run may not start; null when it may.
    public static string? Refusal() => Name() is { } file && File.Exists(file)
        ? $"This run doesn't start: an earlier one lost the GPU and left the mark {file}, which {Variable} names. It says what happened. "
            + "A person deletes it once the cause is known."
        : null;

    public static void Leave(string loss)
    {
        if (Name() is not { } file)
        {
            return;
        }

        try
        {
            if (Path.GetDirectoryName(Path.GetFullPath(file)) is { } folder)
            {
                Directory.CreateDirectory(folder);
            }

            // Onto the disk at once: the computer may go down next.
            using var stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.Read);
            stream.Write(System.Text.Encoding.UTF8.GetBytes(
                $"{TimeProvider.System.GetLocalNow():yyyy-MM-dd HH:mm:ss}, {Path.GetFileName(Environment.ProcessPath)} (process {Environment.ProcessId}): {loss}{Environment.NewLine}"));
            stream.Flush(flushToDisk: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // The run ends with its Crash Report all the same.
        }
    }

    private static string? Name() => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } file ? file : null;
}
