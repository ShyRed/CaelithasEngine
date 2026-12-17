using System.Globalization;
using System.Text.Json;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Preview;

/// <summary>The tool's entry point: parses the command line, runs it and returns an <see cref="ExitCode"/>.</summary>
internal static class PreviewCommand
{
    public static int Run(string[] args, IReadOnlyList<PreviewGenerator> catalog, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        Options options;
        try
        {
            options = Options.Parse(args);
        }
        catch (ArgumentException exception)
        {
            error.WriteLine(exception.Message);
            error.WriteLine("Run with --help for the options.");
            return ExitCode.BadUsage;
        }

        if (options.Help)
        {
            output.WriteLine(Options.Usage);
            return ExitCode.Done;
        }

        if (options.List)
        {
            foreach (var generator in catalog)
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{generator.Id} (version {generator.Version}): {generator.Summary}"));
            }

            return ExitCode.Done;
        }

        try
        {
            return options.Check || options.Update
                ? new LockRunner(catalog, output, error).Run(options.Lock ?? Options.DefaultLock, options.Update, options.Redraw)
                : Generate(options, catalog, output, error);
        }
        catch (UsageException exception)
        {
            error.WriteLine(exception.Message);
            return ExitCode.BadUsage;
        }
        catch (RecipeException exception)
        {
            error.WriteLine(exception.Message);
            return ExitCode.BadRecipe;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            error.WriteLine(exception.Message);
            return ExitCode.Failed;
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or InsufficientExecutionStackException))
        {
            // Anything else is a bug in the tool: still exit with the documented failure code, never a crash.
            error.WriteLine($"{exception.GetType().Name}: {exception.Message}");
            return ExitCode.Failed;
        }
    }

    private static int Generate(Options options, IReadOnlyList<PreviewGenerator> catalog, TextWriter output, TextWriter error)
    {
        var generator = Find(catalog, options.Generator!);
        var recipe = ReadRecipe(generator, options.Recipe!);
        if (options.Seed is { } seed)
        {
            var kind = OutputKinds.Of(options.Out!);
            var produced = Single(recipe, seed, kind, out var failure);
            if (failure is not null)
            {
                error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Seed {seed}: {failure.Message}"));
                return failure.Code == "budget" ? ExitCode.Stale : ExitCode.Failed;
            }

            WriteFile(options.Out!, produced!.Value.Bytes);
            if (options.Lock is { } lockFile)
            {
                LockRunner.Record(lockFile, new LockEntry(
                    options.Out!, generator.Id, generator.Version, options.Recipe!, ContentHash.Hex(recipe.Key(seed)), produced.Value.Hash, Seed: seed, LookRevision: LockRunner.LookOf(generator)));
            }

            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Wrote {options.Out} ({produced.Value.Hash})."));
            return ExitCode.Done;
        }

        var range = options.Seeds!.Value;
        var (report, results) = RunSeeds(generator, options.Recipe!, recipe, range, options.Sheet, options.Threads);
        if (options.Stats)
        {
            var json = JsonSerializer.Serialize(report, PreviewJson.Default.PreviewReport);
            output.WriteLine(json);
            if (options.Report is { } reportFile)
            {
                WriteFile(reportFile, System.Text.Encoding.UTF8.GetBytes(json));
            }
        }

        if (options.Sheet is { } size)
        {
            var sheet = ContactSheet.Draw(recipe, report, size);
            WriteFile(options.Out!, PngFiles.Encode(sheet));
            var hash = ContentHash.Of(sheet);
            if (options.Lock is { } lockFile)
            {
                LockRunner.Record(lockFile, new LockEntry(
                    options.Out!, generator.Id, generator.Version, options.Recipe!, report.RecipeKey, hash, Seeds: range.ToString(), Sheet: size.ToString(), LookRevision: LockRunner.LookOf(generator)));
            }

            error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Wrote {options.Out} ({hash})."));
        }

        foreach (var failure in report.Failures)
        {
            error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Seed {failure.Seed} ({failure.Code}): {failure.Message}"));
        }

        return SeedRunner.ExitCodeOf(results);
    }

    /// <summary>Runs every Seed of <paramref name="range"/> and sums them up, with the sheet's cells when there is a sheet.</summary>
    public static (PreviewReport Report, SeedResult[] Results) RunSeeds(
        PreviewGenerator generator, string recipeFile, PreviewRecipe recipe, SeedRange range, SheetSize? sheet, int threads)
    {
        var seeds = new ulong[range.Count];
        for (var i = 0; i < seeds.Length; i++)
        {
            seeds[i] = range.From + (ulong)i;
        }

        var results = SeedRunner.Run(recipe, seeds, threads);
        var report = SeedRunner.Report(generator, recipeFile, recipe, range, results, null);
        return (sheet is { } size ? report with { Sheet = ContactSheet.Cells(report, size) } : report, results);
    }

    /// <summary>One Seed's file and its content hash, or null with the failure.</summary>
    public static (byte[] Bytes, string Hash)? Single(PreviewRecipe recipe, ulong seed, OutputKind kind, out Failure? failure)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        var result = SeedRunner.RunOne(recipe, seed, new GenScratch(SeedRunner.ScratchBytes), out var produced);
        failure = result.Failure;
        if (produced is null)
        {
            return null;
        }

        if (kind == OutputKind.Glb)
        {
            var mesh = produced.Mesh ?? throw new UsageException("This Generator makes no mesh, so it has no GLB: use --out <file.png>.");
            var glb = GlbWriter.Write(mesh, produced.Material);
            return (glb, ContentHash.Of(glb));
        }

        var image = produced.Image ?? Turntable.Sheet(produced.Mesh!, produced.Cutout);
        return (PngFiles.Encode(image), ContentHash.Of(image));
    }

    public static PreviewGenerator Find(IReadOnlyList<PreviewGenerator> catalog, string id) =>
        catalog.FirstOrDefault(g => g.Id == id)
            ?? throw new UsageException($"No Generator '{id}'. These exist: {string.Join(", ", catalog.Select(g => g.Id))}.");

    public static PreviewRecipe ReadRecipe(PreviewGenerator generator, string path)
    {
        ArgumentNullException.ThrowIfNull(generator);
        if (!File.Exists(path))
        {
            throw new UsageException($"The Recipe file '{path}' does not exist.");
        }

        try
        {
            return generator.Parse(File.ReadAllBytes(path));
        }
        catch (RecipeException exception)
        {
            throw new RecipeException($"{path}: {exception.Message}", exception);
        }
    }

    public static void WriteFile(string path, byte[] bytes)
    {
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { } folder)
        {
            Directory.CreateDirectory(folder);
        }

        File.WriteAllBytes(path, bytes);
    }
}

/// <summary>A command that names something that does not exist or does not fit: exit code 2.</summary>
internal sealed class UsageException(string message) : Exception(message);
