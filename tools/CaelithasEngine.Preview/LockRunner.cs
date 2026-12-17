using System.Globalization;
using System.Text.Json;

namespace CaelithasEngine.Preview;

/// <summary>
/// <c>--check</c> and <c>--update</c> over a <see cref="PreviewLock"/>: regenerate every recorded preview, hash its
/// content and compare with the lock and with the file beside it.
/// </summary>
/// <remarks>
/// <c>--check</c> writes nothing. A preview is stale when its Generator's Version moved, its content hash differs from
/// the lock's, or the checked-in file's content differs from both. <c>--update</c> rewrites every file and the lock.
/// </remarks>
internal sealed class LockRunner(IReadOnlyList<PreviewGenerator> catalog, TextWriter output, TextWriter error)
{
    public static PreviewLock Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var file = JsonSerializer.Deserialize(bytes, PreviewJson.Default.PreviewLock) ?? throw new InvalidDataException($"{path} is empty.");
        return file.Schema == PreviewLock.CurrentSchema
            ? file
            : throw new InvalidDataException($"{path} has schema {file.Schema}; this tool reads schema {PreviewLock.CurrentSchema}.");
    }

    /// <summary>Adds or replaces the entry for <paramref name="entry"/>'s output, its paths made relative to the lock file.</summary>
    public static void Record(string lockPath, LockEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var folder = Folder(lockPath);
        var relative = entry with { Out = Relative(folder, entry.Out), Recipe = Relative(folder, entry.Recipe) };
        var existing = File.Exists(lockPath) ? Read(lockPath).Previews : [];
        var previews = existing.Where(e => e.Out != relative.Out).Append(relative).OrderBy(e => e.Out, StringComparer.Ordinal).ToArray();
        Write(lockPath, new PreviewLock(PreviewLock.CurrentSchema, previews));
    }

    public int Run(string lockPath, bool update)
    {
        if (!File.Exists(lockPath))
        {
            throw new UsageException($"No lock file '{lockPath}': record previews with --out <file> --lock {lockPath} first.");
        }

        var folder = Folder(lockPath);
        var entries = Read(lockPath).Previews;
        var updated = new List<LockEntry>(entries.Count);
        int stale = 0, failed = 0, broken = 0;
        foreach (var entry in entries)
        {
            var outPath = Path.Combine(folder, entry.Out);
            var (problem, code, fresh) = Regenerate(folder, entry);
            if (fresh is null)
            {
                error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{entry.Out}: {problem}"));
                failed += code == ExitCode.Failed ? 1 : 0;
                broken += code == ExitCode.BadRecipe ? 1 : 0;
                stale += code == ExitCode.Stale ? 1 : 0;
                updated.Add(entry);
                continue;
            }

            var (entryNow, bytes) = fresh.Value;
            if (update)
            {
                PreviewCommand.WriteFile(outPath, bytes);
                updated.Add(entryNow);
                output.WriteLine(entryNow == entry ? $"{entry.Out}: unchanged" : $"{entry.Out}: rewritten ({entryNow.Hash})");
                continue;
            }

            var reason = Compare(entry, entryNow, outPath);
            if (reason is null)
            {
                output.WriteLine($"{entry.Out}: fresh");
            }
            else
            {
                stale++;
                error.WriteLine($"{entry.Out}: stale: {reason} Regenerate with: preview --update --lock {lockPath}, then review the new file.");
            }
        }

        if (update)
        {
            Write(lockPath, new PreviewLock(PreviewLock.CurrentSchema, updated));
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{entries.Count} previews, {stale} stale, {failed} failed, {broken} with bad Recipes."));
        return broken > 0 ? ExitCode.BadRecipe : failed > 0 ? ExitCode.Failed : stale > 0 ? ExitCode.Stale : ExitCode.Done;
    }

    private (string? Problem, int Code, (LockEntry Entry, byte[] Bytes)? Fresh) Regenerate(string folder, LockEntry entry)
    {
        var generator = catalog.FirstOrDefault(g => g.Id == entry.Generator);
        if (generator is null)
        {
            return ($"no Generator '{entry.Generator}' any more.", ExitCode.Stale, null);
        }

        PreviewRecipe recipe;
        try
        {
            recipe = PreviewCommand.ReadRecipe(generator, Path.Combine(folder, entry.Recipe));
        }
        catch (RecipeException exception)
        {
            return (exception.Message, ExitCode.BadRecipe, null);
        }
        catch (UsageException exception)
        {
            return (exception.Message, ExitCode.Failed, null);
        }

        // A hand-edited entry, such as "sheet": "8x8" or an out ending .wav, fails this entry rather than the run.
        OutputKind kind;
        SheetSize? size = null;
        SeedRange? range = null;
        try
        {
            kind = OutputKinds.Of(entry.Out);
            if (entry.Seed is null && entry.Seeds is not null && entry.Sheet is not null)
            {
                size = SheetSize.Parse(entry.Sheet);
                range = SeedRange.Parse(entry.Seeds);
            }
        }
        catch (ArgumentException exception)
        {
            return ($"the entry does not parse: {exception.Message}", ExitCode.Failed, null);
        }

        if (entry.Seed is { } seed)
        {
            var produced = PreviewCommand.Single(recipe, seed, kind, out var failure);
            return produced is { } file
                ? (null, ExitCode.Done, (entry with { GeneratorVersion = generator.Version, RecipeKey = ContentHash.Hex(recipe.Key(seed)), Hash = file.Hash }, file.Bytes))
                : ($"Seed {seed}: {failure!.Message}", failure.Code == "budget" ? ExitCode.Stale : ExitCode.Failed, null);
        }

        if (size is not { } cells || range is not { } seeds)
        {
            return ("the entry has neither a seed nor seeds and a sheet.", ExitCode.Failed, null);
        }

        var (report, _) = PreviewCommand.RunSeeds(generator, entry.Recipe, recipe, seeds, cells, Environment.ProcessorCount);
        var sheet = ContactSheet.Draw(recipe, report, cells);
        return (null, ExitCode.Done, (entry with { GeneratorVersion = generator.Version, RecipeKey = report.RecipeKey, Hash = ContentHash.Of(sheet) }, PngFiles.Encode(sheet)));
    }

    private static string? Compare(LockEntry locked, LockEntry now, string outPath)
    {
        if (now.GeneratorVersion != locked.GeneratorVersion)
        {
            return string.Create(CultureInfo.InvariantCulture, $"Generator '{now.Generator}' is at Version {now.GeneratorVersion}, the lock has {locked.GeneratorVersion}.");
        }

        if (now.RecipeKey != locked.RecipeKey)
        {
            return $"the Recipe or the Generator's Look Revision changed: key {now.RecipeKey}, the lock has {locked.RecipeKey}.";
        }

        if (now.Hash != locked.Hash)
        {
            return string.Create(CultureInfo.InvariantCulture, $"Generator '{now.Generator}' Version {now.GeneratorVersion} with Recipe key {now.RecipeKey} now gives {now.Hash}, the lock has {locked.Hash}: its output changed without a Version bump, or the drawing did.");
        }

        if (!File.Exists(outPath))
        {
            return "the file is missing.";
        }

        var onDisk = FileHash(outPath);
        return onDisk == locked.Hash ? null : $"the file's content hashes to {onDisk}, not the locked {locked.Hash}.";
    }

    private static string FileHash(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (OutputKinds.Of(path) == OutputKind.Glb)
        {
            return ContentHash.Of(bytes);
        }

        try
        {
            return ContentHash.Of(PngFiles.Decode(bytes));
        }
        catch (InvalidDataException exception)
        {
            return $"(unreadable: {exception.Message})";
        }
    }

    private static void Write(string path, PreviewLock file)
    {
        var json = JsonSerializer.Serialize(file, PreviewJson.Default.PreviewLock).ReplaceLineEndings("\n") + "\n";
        PreviewCommand.WriteFile(path, System.Text.Encoding.UTF8.GetBytes(json));
    }

    private static string Folder(string lockPath) => Path.GetDirectoryName(Path.GetFullPath(lockPath)) ?? ".";

    private static string Relative(string folder, string path) => Path.GetRelativePath(folder, Path.GetFullPath(path)).Replace('\\', '/');
}
