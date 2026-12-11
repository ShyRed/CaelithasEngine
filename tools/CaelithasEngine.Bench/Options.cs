using System.Globalization;

namespace CaelithasEngine.Bench;

/// <summary>The command line. <see cref="Parse"/> fails with a message that says what to type instead.</summary>
internal sealed record Options
{
    public const string Usage = """
        CaelithasEngine.Bench: Release builds only.

          bench                       run every benchmark, print a table
          bench --list                list the benchmark names
          bench --compare <baseline>  compare this build with a baseline, alternating runs

        Options:
          --filter <text>        only benchmarks whose name contains <text> (case-insensitive)
          --samples <n>          samples per benchmark (default 30)
          --seed <n>             seed for every benchmark's input (default 1)
          --out <file>           write the JSON report (run) or comparison (--compare) to <file>
          --json                 print the JSON to standard output instead of the table
          --label <text>         a name stored in the report
          --rounds <n>           with --compare: runs per side, alternating (default 5)
          --fail-on-regression   with --compare: exit with code 1 when a benchmark got slower or allocates more
          --keep-worktree        with --compare: keep the baseline's git worktree afterwards

        <baseline> is a git ref (built in a worktree of that commit, which must contain this tool)
        or a JSON report from an earlier run (not alternated, so machine drift counts as change).
        Exit codes: 0 done, 1 regression found, 2 bad usage or Debug build, 3 failure.
        """;

    public bool List { get; init; }

    public string? Compare { get; init; }

    public string? Filter { get; init; }

    public int Samples { get; init; } = 30;

    public int Seed { get; init; } = 1;

    public string? Out { get; init; }

    public bool Json { get; init; }

    public string Label { get; init; } = string.Empty;

    public int Rounds { get; init; } = 5;

    public bool FailOnRegression { get; init; }

    public bool KeepWorktree { get; init; }

    public bool Help { get; init; }

    /// <summary>Parses <paramref name="args"/>.</summary>
    /// <exception cref="ArgumentException">An argument is unknown or lacks its value.</exception>
    public static Options Parse(string[] args)
    {
        var options = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            string Value() => ++i < args.Length ? args[i] : throw new ArgumentException($"{args[i - 1]} needs a value.");
            int Number() => int.TryParse(Value(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0
                ? n
                : throw new ArgumentException($"{args[i - 1]} needs a positive whole number.");

            options = args[i] switch
            {
                "--list" => options with { List = true },
                "--compare" => options with { Compare = Value() },
                "--filter" => options with { Filter = Value() },
                "--samples" => options with { Samples = Number() },
                "--seed" => options with { Seed = Number() },
                "--out" => options with { Out = Value() },
                "--json" => options with { Json = true },
                "--label" => options with { Label = Value() },
                "--rounds" => options with { Rounds = Number() },
                "--fail-on-regression" => options with { FailOnRegression = true },
                "--keep-worktree" => options with { KeepWorktree = true },
                "-h" or "--help" => options with { Help = true },
                _ => throw new ArgumentException($"Unknown argument '{args[i]}'."),
            };
        }

        return options;
    }
}
