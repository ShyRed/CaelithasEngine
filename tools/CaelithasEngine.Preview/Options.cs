using System.Globalization;

namespace CaelithasEngine.Preview;

/// <summary>The exit codes, which <c>--help</c> lists.</summary>
internal static class ExitCode
{
    /// <summary>Done.</summary>
    public const int Done = 0;

    /// <summary><c>--check</c> found a stale preview, or a Seed broke a budget.</summary>
    public const int Stale = 1;

    /// <summary>The command line is wrong.</summary>
    public const int BadUsage = 2;

    /// <summary>A Generator or a file operation failed.</summary>
    public const int Failed = 3;

    /// <summary>A Recipe file does not parse.</summary>
    public const int BadRecipe = 4;
}

/// <summary>The command line. <see cref="Parse"/> fails with a message that says what to type instead; flag order does not matter.</summary>
internal sealed record Options
{
    public const string DefaultLock = "preview.lock.json";

    public const string Usage = """
        CaelithasEngine.Preview: runs a Generator on a Recipe file, headless.

          preview <generator> --recipe <file> --seed <n> --out <file.png|file.glb>
          preview <generator> --recipe <file> --seeds <a>..<b> --stats
          preview <generator> --recipe <file> --seeds <a>..<b> --sheet <cols>x<rows> --out <file.png>
          preview --check [--lock <file>]    regenerate every locked preview and compare, writing nothing
          preview --update [--lock <file>]   regenerate every locked preview and rewrite what moved and the lock
          preview --list                     list the Generators and their Recipe files

        Options:
          --out <file>       .png: a mesh's turntable or an image Generator's maps; .glb: a mesh, every Detail Level
          --seeds <a>..<b>   every Seed from a to b, both included
          --stats            print a JSON report over the Seeds: min, median, p95, max and MAD a metric, outliers
          --report <file>    write that report to <file> as well
          --sheet <c>x<r>    a contact sheet of 256 px cells, at most 6x6; outliers first when the Seeds do not fit
          --threads <n>      Seeds run on n threads (default: one a core); the report is the same for any n
          --lock <file>      with --out: record the output's content hash in <file>; default for --check: preview.lock.json
          --redraw           with --update: also rewrite pictures that moved without a Version or Look Revision change,
                             after a change in Preview's own drawing; never a GLB or an all-Gameplay picture

        Hashes cover content: a PNG's pixels and a GLB's bytes, never a compressed file. A picture that moved is held to
        a FLIP Drift Bound unless its Version or Look Revision moved too.
        Exit codes: 0 done, 1 stale or over budget, 2 bad usage, 3 failure, 4 a Recipe that does not parse.
        """;

    public string? Generator { get; init; }

    public string? Recipe { get; init; }

    public ulong? Seed { get; init; }

    public SeedRange? Seeds { get; init; }

    public string? Out { get; init; }

    public bool Stats { get; init; }

    public string? Report { get; init; }

    public SheetSize? Sheet { get; init; }

    public int Threads { get; init; } = Environment.ProcessorCount;

    public string? Lock { get; init; }

    public bool Check { get; init; }

    public bool Update { get; init; }

    public bool Redraw { get; init; }

    public bool List { get; init; }

    public bool Help { get; init; }

    /// <summary>Parses and checks <paramref name="args"/>.</summary>
    /// <exception cref="ArgumentException">An argument is unknown, lacks its value or does not fit with the others.</exception>
    public static Options Parse(string[] args)
    {
        var options = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            string Value() => ++i < args.Length ? args[i] : throw new ArgumentException($"{args[i - 1]} needs a value.");

            options = args[i] switch
            {
                "--recipe" => options with { Recipe = Value() },
                "--seed" => options with { Seed = SeedRange.ParseSeed(Value(), "--seed") },
                "--seeds" => options with { Seeds = SeedRange.Parse(Value()) },
                "--out" => options with { Out = Value() },
                "--stats" => options with { Stats = true },
                "--report" => options with { Report = Value() },
                "--sheet" => options with { Sheet = SheetSize.Parse(Value()) },
                "--threads" => options with { Threads = int.TryParse(Value(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : throw new ArgumentException("--threads needs a positive whole number.") },
                "--lock" => options with { Lock = Value() },
                "--check" => options with { Check = true },
                "--update" => options with { Update = true },
                "--redraw" => options with { Redraw = true },
                "--list" => options with { List = true },
                "-h" or "--help" => options with { Help = true },
                var flag when flag.StartsWith('-') => throw new ArgumentException($"Unknown argument '{flag}'."),
                var name when options.Generator is null => options with { Generator = name },
                var extra => throw new ArgumentException($"Unexpected argument '{extra}': the Generator is already '{options.Generator}'."),
            };
        }

        options.Validate();
        return options;
    }

    private void Validate()
    {
        if (Help || List)
        {
            return;
        }

        if (Check || Update)
        {
            if (Check && Update)
            {
                throw new ArgumentException("--check and --update exclude each other: --check writes nothing, --update rewrites.");
            }

            if (Redraw && !Update)
            {
                throw new ArgumentException("--redraw goes with --update only.");
            }

            if (Generator is not null || Recipe is not null || Out is not null || Seed is not null || Seeds is not null || Stats || Sheet is not null)
            {
                throw new ArgumentException("--check and --update take only --lock: they rerun what the lock file records.");
            }

            return;
        }

        if (Redraw)
        {
            throw new ArgumentException("--redraw goes with --update only.");
        }

        if (Generator is null || Recipe is null)
        {
            throw new ArgumentException("Name a Generator and its Recipe: preview <generator> --recipe <file> ... (--list shows the Generators).");
        }

        if ((Seed is null) == (Seeds is null))
        {
            throw new ArgumentException("Give either --seed <n> for one output or --seeds <a>..<b> for statistics and sheets.");
        }

        if (Seed is not null && (Out is null || Stats || Sheet is not null))
        {
            throw new ArgumentException("--seed writes one output: add --out <file.png|file.glb>; --stats and --sheet take --seeds.");
        }

        if (Seeds is not null && !Stats && Sheet is null)
        {
            throw new ArgumentException("--seeds needs --stats, --sheet <cols>x<rows> or both.");
        }

        if (Sheet is not null && Out is null)
        {
            throw new ArgumentException("--sheet needs --out <file.png>.");
        }

        if (Sheet is null && Seeds is not null && Out is not null)
        {
            throw new ArgumentException("--out with --seeds writes a contact sheet: add --sheet <cols>x<rows>.");
        }

        if (Report is not null && !Stats)
        {
            throw new ArgumentException("--report needs --stats.");
        }

        if (Lock is not null && Out is null)
        {
            throw new ArgumentException("--lock records an output: add --out.");
        }

        if (Out is not null)
        {
            var kind = OutputKinds.Of(Out);
            if (Sheet is not null && kind != OutputKind.Png)
            {
                throw new ArgumentException($"A contact sheet is a PNG, not '{Path.GetExtension(Out)}'.");
            }
        }
    }
}

/// <summary>An inclusive range of Seeds, written <c>a..b</c>.</summary>
internal readonly record struct SeedRange(ulong From, ulong To)
{
    /// <summary>The most Seeds one run takes.</summary>
    public const ulong MaxCount = 1_000_000;

    public int Count => (int)(To - From + 1);

    public static SeedRange Parse(string text)
    {
        var dots = text.IndexOf("..", StringComparison.Ordinal);
        if (dots < 0)
        {
            var single = ParseSeed(text, "--seeds");
            return new SeedRange(single, single);
        }

        var from = ParseSeed(text[..dots], "--seeds");
        var to = ParseSeed(text[(dots + 2)..], "--seeds");
        if (to < from || to - from >= MaxCount)
        {
            throw new ArgumentException($"--seeds {text} must run upwards and hold at most {MaxCount} Seeds, such as 0..999.");
        }

        return new SeedRange(from, to);
    }

    public static ulong ParseSeed(string text, string flag) =>
        ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seed)
            ? seed
            : throw new ArgumentException($"{flag} needs whole numbers from 0, not '{text}'.");

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{From}..{To}");
}

/// <summary>A contact sheet's cells across and down, written <c>colsxrows</c>.</summary>
internal readonly record struct SheetSize(int Columns, int Rows)
{
    /// <summary>The most cells along a side: 6 cells of 256 px stay under the 1,568 px a vision model reads unscaled.</summary>
    public const int MaxCells = 6;

    public int Cells => Columns * Rows;

    public static SheetSize Parse(string text)
    {
        var x = text.IndexOf('x', StringComparison.Ordinal);
        if (x > 0
            && int.TryParse(text.AsSpan(0, x), NumberStyles.None, CultureInfo.InvariantCulture, out var columns)
            && int.TryParse(text.AsSpan(x + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var rows)
            && columns is >= 1 and <= MaxCells && rows is >= 1 and <= MaxCells)
        {
            return new SheetSize(columns, rows);
        }

        throw new ArgumentException($"--sheet takes columns x rows from 1x1 to {MaxCells}x{MaxCells}, such as 4x4, not '{text}'.");
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Columns}x{Rows}");
}

/// <summary>What an output file holds, from its extension.</summary>
internal enum OutputKind
{
    Png,
    Glb,
}

internal static class OutputKinds
{
    public static OutputKind Of(string path) => Path.GetExtension(path).ToUpperInvariant() switch
    {
        ".PNG" => OutputKind.Png,
        ".GLB" => OutputKind.Glb,
        ".WAV" => throw new ArgumentException("WAV output comes with the sound Generators (M6); none exists yet."),
        var other => throw new ArgumentException($"--out takes a .png or .glb file, not '{other}'."),
    };
}
