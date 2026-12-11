namespace CaelithasEngine.Bench;

/// <summary>
/// Runs <c>--compare</c>: builds the baseline commit in a git worktree, then alternates whole runs of the baseline's
/// Bench and this one, so slow drift (thermal throttling, a background job) lands on both sides alike.
/// </summary>
internal sealed class BaselineRunner(Options options)
{
    private const string BenchProject = "tools/CaelithasEngine.Bench";

    /// <summary>Compares this build with the baseline named by <see cref="Options.Compare"/>.</summary>
    /// <param name="progress">Receives one line per step.</param>
    /// <returns>One row per benchmark, and a description of the baseline.</returns>
    public (ComparisonRow[] Rows, string Baseline) Run(Action<string> progress)
    {
        var baselinePath = options.Compare!;
        var temp = Path.Combine(Path.GetTempPath(), "caelithas-bench-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            if (File.Exists(baselinePath))
            {
                progress($"Baseline {baselinePath} is a saved report: the runs are not alternated.");
                var saved = new[] { ReportFiles.Read(baselinePath) };
                var candidate = Enumerable.Range(0, options.Rounds)
                    .Select(round => RunChild(CandidateDll, temp, $"candidate-{round}", progress, round, "candidate"))
                    .ToArray();
                return (Comparison.Compare(saved, candidate), baselinePath);
            }

            return RunAlternating(baselinePath, temp, progress);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private static string CandidateDll => typeof(BaselineRunner).Assembly.Location;

    private (ComparisonRow[] Rows, string Baseline) RunAlternating(string gitRef, string temp, Action<string> progress)
    {
        var root = Processes.Run("git", Environment.CurrentDirectory, "rev-parse", "--show-toplevel").Trim();
        var sha = Processes.Run("git", root, "rev-parse", "--verify", gitRef + "^{commit}").Trim();
        var worktree = Path.Combine(root, "artifacts", "bench", "baseline-" + sha[..8]);
        if (Directory.Exists(worktree))
        {
            Processes.Run("git", root, "worktree", "remove", "--force", worktree);
        }

        progress($"Creating a worktree of {gitRef} ({sha[..8]}) in {worktree}.");
        Processes.Run("git", root, "worktree", "add", "--detach", worktree, sha);
        try
        {
            if (!Directory.Exists(Path.Combine(worktree, BenchProject)))
            {
                throw new InvalidOperationException(
                    $"{gitRef} has no {BenchProject}, so it cannot be built as a baseline. Pick a later commit, or compare with a saved JSON report.");
            }

            progress("Building the baseline in Release.");
            Processes.Run(Processes.Dotnet, worktree, "build", BenchProject, "-c", "Release", "--nologo", "-v", "q");
            var baselineDll = Path.Combine(worktree, "artifacts", "bin", "CaelithasEngine.Bench", "release", "CaelithasEngine.Bench.dll");

            var baseline = new List<BenchReport>();
            var candidate = new List<BenchReport>();
            for (var round = 0; round < options.Rounds; round++)
            {
                // Alternate who goes first, so neither side always runs on a cold or a warm machine.
                var baselineFirst = round % 2 == 0;
                for (var turn = 0; turn < 2; turn++)
                {
                    if (baselineFirst == (turn == 0))
                    {
                        baseline.Add(RunChild(baselineDll, temp, $"baseline-{round}", progress, round, "baseline"));
                    }
                    else
                    {
                        candidate.Add(RunChild(CandidateDll, temp, $"candidate-{round}", progress, round, "candidate"));
                    }
                }
            }

            return (Comparison.Compare(baseline, candidate), $"{gitRef} ({sha[..8]})");
        }
        finally
        {
            if (!options.KeepWorktree)
            {
                Processes.Run("git", root, "worktree", "remove", "--force", worktree);
            }
        }
    }

    // One benchmark run in its own process: the JIT, the GC heap and the scheduler start fresh every time.
    private BenchReport RunChild(string dll, string temp, string name, Action<string> progress, int round, string side)
    {
        progress($"Round {round + 1}/{options.Rounds}: {side}.");
        var output = Path.Combine(temp, name + ".json");
        var arguments = new List<string>
        {
            dll, "--out", output, "--label", name,
            "--samples", options.Samples.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--seed", options.Seed.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        if (options.Filter is not null)
        {
            arguments.AddRange(["--filter", options.Filter]);
        }

        Processes.Run(Processes.Dotnet, temp, [.. arguments]);
        return ReportFiles.Read(output);
    }
}
