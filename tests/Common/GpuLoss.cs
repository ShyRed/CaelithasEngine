using System.Runtime.InteropServices;

namespace CaelithasEngine.Tests.Common;

/// <summary>Ends the test process at its first lost GPU, and leaves a mark that keeps every later GPU test on this machine from starting.</summary>
/// <remarks>
/// A GPU that has just been lost may still be recovering, and a second hang can take the whole computer down. So no test of
/// this process, of another test project or of another worktree draws again until a person has looked at the cause and
/// deleted the mark (docs/design/gpu-tests.md, "After a lost GPU"). The engine reports a loss by a name in
/// <see cref="AppContext"/>'s data, so test projects that don't reference Rendering compile this too.
/// </remarks>
/// <param name="markFile">The mark's path.</param>
/// <param name="end">Ends the process with an exit code; it does not come back, but in a test of this class.</param>
public sealed partial class GpuLoss(string markFile, Action<int> end)
{
    /// <summary>The exit code of a test process that lost the GPU.</summary>
    public const int ExitCode = 91;

    /// <summary>Where the engine finds what to call at a loss, in <see cref="AppContext"/>'s data.</summary>
    public const string Hook = "CaelithasEngine.GpuLost";

    private const string CarefulSwitch = "CaelithasEngine.CarefulSubmits";

    // Set to 1, every renderer of the tests sends one pass at a time (RenderingOptions.CarefulSubmits), for the first draws of new shaders.
    private const string CarefulVariable = "CAELITHAS_CAREFUL_GPU";

    /// <summary>Names the mark's file to the engine, which writes a loss there before all else (<c>GpuLostMark</c>). A script sets it for its runs of the game and the tests alike.</summary>
    public const string MarkVariable = "CAELITHAS_GPU_LOST_MARK";

    /// <summary>This process's own, with the mark every worktree of the repository shares, unless <see cref="MarkVariable"/> names another.</summary>
    public static GpuLoss Process { get; } = new(
        Environment.GetEnvironmentVariable(MarkVariable) is { Length: > 0 } named ? Path.GetFullPath(named) : MarkFile(AppContext.BaseDirectory), EndProcess);

    /// <summary>Why no GPU test may start, or <see langword="null"/> without a mark.</summary>
    public string? Refusal => File.Exists(markFile)
        ? $"No work for the GPU starts here: an earlier run lost it and left the mark {markFile}. It says what happened. "
            + "A person deletes it once the cause is known; a script or an agent never does (docs/design/gpu-tests.md)."
        : null;

    /// <summary>From now on a loss the engine sees ends this process. A test that fakes one puts its own action in the hook's place meanwhile.</summary>
    public void Watch()
    {
        Environment.SetEnvironmentVariable(MarkVariable, markFile);
        AppContext.SetData(Hook, (Action<string>)Report);
        if (Environment.GetEnvironmentVariable(CarefulVariable) == "1")
        {
            AppContext.SetSwitch(CarefulSwitch, true);
        }
    }

    /// <summary>Adds the running test to the mark and ends the process.</summary>
    /// <param name="loss">What the engine knows of the loss; it has written that to the mark itself.</param>
    public void Report(string loss)
    {
        var test = TestContext.Current.Test?.TestDisplayName ?? "a test";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(markFile)!);
            using var file = new FileStream(markFile, FileMode.Append, FileAccess.Write, FileShare.Read);
            file.Write(System.Text.Encoding.UTF8.GetBytes($"It was lost in {test} (process {Environment.ProcessId}).{Environment.NewLine}"));
            file.Flush(flushToDisk: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Without the mark this process still ends.
            Console.Error.WriteLine($"The mark {markFile} could not be written: {exception.Message}");
        }

        Console.Error.WriteLine($"The GPU was lost, so this test process ends with exit code {ExitCode}, and no GPU test starts on this machine while {markFile} is there. {test}: {loss}");
        Console.Error.Flush();
        end(ExitCode);
    }

    /// <summary>The mark's path for tests that run in <paramref name="folder"/>: in <c>artifacts/</c> of the repository's own checkout, not of a worktree.</summary>
    public static string MarkFile(string folder)
    {
        for (var at = new DirectoryInfo(folder); at is not null; at = at.Parent)
        {
            var git = Path.Combine(at.FullName, ".git");
            if (Directory.Exists(git))
            {
                return Path.Combine(at.FullName, "artifacts", "gpu-lost.txt");
            }

            if (File.Exists(git))
            {
                return Path.Combine(MainCheckout(at.FullName, git), "artifacts", "gpu-lost.txt");
            }
        }

        return Path.Combine(folder, "gpu-lost.txt");
    }

    // A worktree's .git is a file that names its folder in the repository's .git, whose "commondir" leads to that .git.
    private static string MainCheckout(string worktree, string gitFile)
    {
        const string Key = "gitdir:";
        var line = File.ReadLines(gitFile).FirstOrDefault(l => l.StartsWith(Key, StringComparison.Ordinal));
        if (line is null)
        {
            return worktree;
        }

        var own = Path.GetFullPath(line[Key.Length..].Trim(), worktree);
        var common = Path.Combine(own, "commondir");
        return File.Exists(common) ? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(File.ReadAllText(common).Trim(), own))) ?? worktree : worktree;
    }

    /// <summary>Ends this process at once: <see cref="Environment.Exit"/> would run every exit handler and unload the driver, which may never return from a hung GPU.</summary>
    public static void EndProcess(int code)
    {
        if (OperatingSystem.IsWindows())
        {
            _ = TerminateProcess(GetCurrentProcess(), (uint)code);
        }
        else
        {
            ExitNow(code);
        }
    }

    [LibraryImport("kernel32")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int TerminateProcess(nint process, uint code);

    [LibraryImport("libc", EntryPoint = "_exit")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial void ExitNow(int code);
}
