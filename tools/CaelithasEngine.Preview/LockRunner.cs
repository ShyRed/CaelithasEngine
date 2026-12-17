using System.Globalization;
using System.Text.Json;
using CaelithasEngine.Testing;

namespace CaelithasEngine.Preview;

/// <summary>
/// <c>--check</c> and <c>--update</c> over a <see cref="PreviewLock"/>: regenerate every recorded preview, hash its
/// content and compare with the lock and with the file beside it.
/// </summary>
/// <remarks>
/// <para>
/// <c>--check</c> writes nothing. A preview is stale when its Generator's Version or Look Revision moved, its Recipe key
/// changed, or the checked-in file's content is not the locked one. A regenerated picture whose content hash differs
/// from the lock's is compared with the checked-in file by FLIP (ADR 0029): it is fresh while it stays within
/// <see cref="DriftBound"/>, and stale past it, since its look changed without a Look Revision. A GLB has no such
/// bound: its bytes must match. <c>--update</c> rewrites every file and the lock.
/// </para>
/// <para>
/// The bound passes drift too small to see, such as an edge pixel that ordinary float maths moves on another machine,
/// and fails any look change a reviewer should see (docs/research/nature-flip-drift.md).
/// </para>
/// </remarks>
internal sealed class LockRunner(IReadOnlyList<PreviewGenerator> catalog, TextWriter output, TextWriter error)
{
    /// <summary>The perceptual drift a picture may show without a Look Revision change: FLIP's mean, and its 99th percentile.</summary>
    public static readonly (double Mean, double Percentile99) DriftBound = (0.003, 0.02);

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

            var (reason, note) = Compare(entry, entryNow, outPath, bytes);
            if (reason is null)
            {
                output.WriteLine($"{entry.Out}: fresh{note}");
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
                ? (null, ExitCode.Done, (entry with { GeneratorVersion = generator.Version, LookRevision = LookOf(generator), RecipeKey = ContentHash.Hex(recipe.Key(seed)), Hash = file.Hash }, file.Bytes))
                : ($"Seed {seed}: {failure!.Message}", failure.Code == "budget" ? ExitCode.Stale : ExitCode.Failed, null);
        }

        if (size is not { } cells || range is not { } seeds)
        {
            return ("the entry has neither a seed nor seeds and a sheet.", ExitCode.Failed, null);
        }

        var (report, _) = PreviewCommand.RunSeeds(generator, entry.Recipe, recipe, seeds, cells, Environment.ProcessorCount);
        var sheet = ContactSheet.Draw(recipe, report, cells);
        return (null, ExitCode.Done, (entry with { GeneratorVersion = generator.Version, LookRevision = LookOf(generator), RecipeKey = report.RecipeKey, Hash = ContentHash.Of(sheet) }, PngFiles.Encode(sheet)));
    }

    /// <summary>The Look Revision the lock records: none for 0, as the Generator key writes nothing for it.</summary>
    public static int? LookOf(PreviewGenerator generator) => generator.LookRevision == 0 ? null : generator.LookRevision;

    // Why the preview is stale, or null and a note on drift within the bound.
    private static (string? Reason, string Note) Compare(LockEntry locked, LockEntry now, string outPath, byte[] fresh)
    {
        if (now.GeneratorVersion != locked.GeneratorVersion)
        {
            return (string.Create(CultureInfo.InvariantCulture, $"Generator '{now.Generator}' is at Version {now.GeneratorVersion}, the lock has {locked.GeneratorVersion}."), "");
        }

        if (now.LookRevision != locked.LookRevision)
        {
            return (string.Create(CultureInfo.InvariantCulture, $"Generator '{now.Generator}' is at Look Revision {now.LookRevision ?? 0}, the lock has {locked.LookRevision ?? 0}."), "");
        }

        if (now.RecipeKey != locked.RecipeKey)
        {
            return ($"the Recipe, or the Look Revision of a Generator the picture draws with, changed: key {now.RecipeKey}, the lock has {locked.RecipeKey}.", "");
        }

        if (!File.Exists(outPath))
        {
            return ("the file is missing.", "");
        }

        var bytes = File.ReadAllBytes(outPath);
        var onDisk = FileHash(outPath, bytes);
        if (onDisk != locked.Hash)
        {
            return ($"the file's content hashes to {onDisk}, not the locked {locked.Hash}.", "");
        }

        if (now.Hash == locked.Hash)
        {
            return (null, "");
        }

        var changed = string.Create(CultureInfo.InvariantCulture, $"Generator '{now.Generator}' Version {now.GeneratorVersion}, Look Revision {now.LookRevision ?? 0}, with Recipe key {now.RecipeKey} now gives {now.Hash}, the lock has {locked.Hash}");
        if (OutputKinds.Of(outPath) == OutputKind.Glb)
        {
            return ($"{changed}: its output changed without a Version or Look Revision bump.", "");
        }

        var before = PngFiles.Decode(bytes);
        var after = PngFiles.Decode(fresh);
        if (before.Width != after.Width || before.Height != after.Height)
        {
            return (string.Create(CultureInfo.InvariantCulture, $"{changed}: the picture is {after.Width} × {after.Height}, the file {before.Width} × {before.Height}."), "");
        }

        var map = Flip.Compare(before.Pixels, after.Pixels, before.Width, before.Height);
        var drift = string.Create(CultureInfo.InvariantCulture, $"FLIP mean {map.Mean:0.00000}, 99th percentile {map.Percentile(0.99):0.0000}, max {map.Max:0.0000}");
        return map.Mean <= DriftBound.Mean && map.Percentile(0.99) <= DriftBound.Percentile99
            ? (null, $" (drifted within the bound: {drift})")
            : (string.Create(CultureInfo.InvariantCulture, $"{changed}, past the drift bound ({drift}; the bound is a mean of {DriftBound.Mean} and a 99th percentile of {DriftBound.Percentile99}): its look changed without a Look Revision bump, or its Gameplay Output without a Version bump."), "");
    }

    private static string FileHash(string path, byte[] bytes)
    {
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
