using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CaelithasEngine.Core.Assets;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Cook;

/// <summary>
/// <c>Cook</c>'s command line: cooks a folder of source Assets into a Pack, or with <c>--check</c> fails when the
/// committed <c>cook.lock.json</c> is stale or a source has no Provenance (docs/design/asset-cook.md).
/// </summary>
/// <remarks>
/// <para>
/// A source is every file in the folder except files named <c>provenance*</c>, <c>cook.lock.json</c> or
/// <c>cook.settings.json</c> at any depth, as <c>NoticeTests</c> skips them, and the licence texts the root <c>provenance.json</c> lists (kind <c>licence</c>,
/// which ship as notices). The Pack must be outside the folder. Each source needs a Provenance entry and an importer
/// for its extension. The root <c>cook.settings.json</c> may give a source an importer option, such as a texture's kind.
/// Its import is keyed in the Asset Cache by the importer's id and version, its Asset name, the
/// importer's settings and the SHA-256 of its content, so an unchanged source is never imported twice.
/// </para>
/// <para>
/// Cooking writes the Pack, with entries in name order, and <c>cook.lock.json</c>, each only when its bytes change: the
/// same sources always give the same bytes. <c>--check</c> writes nothing. It recomputes every key from the sources,
/// taking a Git LFS pointer's oid as its content's SHA-256, so it needs no LFS content; with <c>--out</c> it also checks
/// that the Pack holds what the lock lists.
/// </para>
/// </remarks>
public static class CookCommand
{
    /// <summary>The usage text for <c>--help</c>.</summary>
    public const string Usage = """
        Usage: Cook <source folder> --out <pack.cpack> [--cache <folder>] [--no-cache] [--rebuild-cache]
               Cook <source folder> --check [--out <pack.cpack>]
               Cook --human-base <MakeHuman's data> --source <where it is from> --out <assets folder>

        Cooks every source in the folder into one Pack and writes cook.lock.json beside the sources; commit the lock.
          --out <file>      the Pack to write, or with --check, a Pack to compare with the lock
          --check           write nothing; fail if a source has no Provenance or the lock or Pack is stale
          --cache <folder>  the Asset Cache folder (default: the user's cache folder for CaelithasEngine.Cook)
          --no-cache        import every source and keep nothing
          --rebuild-cache   import every source and replace what the cache holds
          --human-base      pack the body all Humans are made from, with the Provenance of each file, for the engine's own Assets
        Exit codes: 0 done or up to date, 1 a problem with the sources, the lock or the Pack, 2 bad usage.
        """;

    private const int Done = 0;
    private const int Problems = 1;
    private const int BadUsage = 2;

    // The layout of an import's Asset Cache entry (WriteEntry); bump it when that layout changes, so old entries miss.
    private const int EntryFormatVersion = 2;

    /// <summary>Runs Cook with <paramref name="args"/>, writing what it does and every problem to <paramref name="output"/>.</summary>
    /// <param name="args">The source folder, then the options in <see cref="Usage"/>.</param>
    /// <param name="importers">The importers to cook with, usually <see cref="ImporterSet.CreateDefault"/>.</param>
    /// <param name="output">Receives progress, problems and the summary line.</param>
    /// <returns>0 when done or up to date, 1 on a problem with the sources, the lock or the Pack, 2 on bad usage.</returns>
    public static int Run(IReadOnlyList<string> args, ImporterSet importers, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(importers);
        ArgumentNullException.ThrowIfNull(output);
        if (args.Contains(Humans.HumanBaseCommand.Option))
        {
            return Humans.HumanBaseCommand.Run(args, output);
        }

        if (!TryParse(args, out var options, out var usageError))
        {
            output.WriteLine(usageError);
            output.WriteLine(Usage);
            return BadUsage;
        }

        if (options.Help)
        {
            output.WriteLine(Usage);
            return Done;
        }

        try
        {
            return options.Check ? Check(options, importers, output) : Cook(options, importers, output);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            output.WriteLine(exception.Message);
            return Problems;
        }
    }

    private static int Cook(Options options, ImporterSet importers, TextWriter output)
    {
        var problems = new List<string>();
        var sources = FindSources(options.Sources, importers, problems, out _);
        foreach (var source in sources)
        {
            if (source.Content is null)
            {
                problems.Add($"{source.Name}: is a Git LFS pointer. Run 'git lfs pull' first; only --check works on pointers.");
            }
        }

        if (problems.Count > 0)
        {
            return Fail(problems, output);
        }

        var cache = new AssetCache(
            new AssetCacheOptions { Directory = options.Cache ?? AssetCache.DefaultDirectory("CaelithasEngine.Cook"), Mode = options.CacheMode },
            new WriterLogger(output),
            TimeProvider.System);
        var cooked = new List<CookedAsset>();
        var locked = new List<CookLockSource>();
        int imported = 0, cached = 0;
        foreach (var source in sources)
        {
            IReadOnlyList<CookedAsset> assets;
            if (cache.TryRead(source.Key, out var entry) && TryReadEntry(entry, out var fromCache))
            {
                assets = fromCache;
                cached++;
            }
            else
            {
                var importOutput = new ImportOutput();
                try
                {
                    source.Importer.Import(source.ToImportSource(), importOutput);
                }
                catch (InvalidDataException exception)
                {
                    problems.Add($"{source.Name}: the {source.Importer.Id} importer refused it: {exception.Message}");
                    continue;
                }

                assets = importOutput.Assets;
                cache.Write(source.Key, WriteEntry(assets));
                imported++;
            }

            cooked.AddRange(assets);
            locked.Add(source.ToLock(assets.Select(OutputOf).OrderBy(o => o.Name, StringComparer.Ordinal).ToArray()));
        }

        problems.AddRange(cooked.GroupBy(asset => asset.Name.Value, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key}: more than one source cooks into this name"));
        if (problems.Count > 0)
        {
            return Fail(problems, output);
        }

        var packChanged = WritePack(options.Out!, cooked.OrderBy(asset => asset.Name.Value, StringComparer.Ordinal));
        var lockBytes = JsonSerializer.SerializeToUtf8Bytes(new CookLock { Sources = locked }, CookJson.Default.CookLock);
        var lockChanged = WriteIfChanged(Path.Combine(options.Sources, CookLock.FileName), [.. lockBytes, (byte)'\n']);
        cache.Sweep();
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Cooked {sources.Count} sources into {cooked.Count} Assets: {imported} imported, {cached} from the Asset Cache. " +
            $"{options.Out} {(packChanged ? "written" : "unchanged")}, {CookLock.FileName} {(lockChanged ? "written" : "unchanged")}."));
        return Done;
    }

    private static int Check(Options options, ImporterSet importers, TextWriter output)
    {
        var problems = new List<string>();
        var lockPath = Path.Combine(options.Sources, CookLock.FileName);
        var cookLock = File.Exists(lockPath) ? SourceFiles.ReadJson(lockPath, CookJson.Default.CookLock) : null;
        if (cookLock is null || cookLock.Version != CookLock.CurrentVersion)
        {
            problems.Add($"{CookLock.FileName}: missing or from another version of Cook");
            return Fail(problems, output);
        }

        var sources = FindSources(options.Sources, importers, problems, out var present, (path, sha256) =>
            cookLock.Sources.FirstOrDefault(s => s.Path == path && s.Sha256 == sha256));
        var byPath = new Dictionary<string, CookLockSource>(StringComparer.Ordinal);
        foreach (var entry in cookLock.Sources)
        {
            if (!byPath.TryAdd(entry.Path, entry))
            {
                problems.Add($"{CookLock.FileName}: lists {entry.Path} twice; cook the folder again");
            }
        }

        foreach (var source in sources)
        {
            if (!byPath.Remove(source.Name.Value, out var entry))
            {
                problems.Add($"{source.Name}: not cooked yet");
            }
            else if (entry.Key != source.Key.HashText)
            {
                problems.Add($"{source.Name}: stale, {Why(entry, source)}");
            }
        }

        // A source reported above (no importer, a bad name, a damaged pointer) is present, so it is not "gone" too.
        problems.AddRange(byPath.Keys.Where(path => !present.Contains(path)).Select(path => $"{path}: cooked, but the source is gone"));
        if (options.Out is { } packPath)
        {
            CheckPack(packPath, cookLock, problems);
        }

        if (problems.Count > 0)
        {
            return Fail(problems, output);
        }

        output.WriteLine($"Up to date: {sources.Count} sources match {CookLock.FileName}{(options.Out is null ? "" : $" and {options.Out}")}.");
        return Done;
    }

    private static string Why(CookLockSource entry, Source source)
    {
        if (entry.Sha256 != source.Sha256)
        {
            return "its content changed";
        }

        if (entry.Importer != source.Importer.Id || entry.ImporterVersion != source.Importer.Version)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"its importer changed from {entry.Importer} {entry.ImporterVersion} to {source.Importer.Id} {source.Importer.Version}");
        }

        if (entry.Settings != source.Settings)
        {
            return $"its settings changed from '{entry.Settings}' to '{source.Settings}'";
        }

        return source.Dependencies.Count > 0
            ? $"a source it reads changed: {string.Join(", ", source.Dependencies)}"
            : "its key changed";
    }

    private static void CheckPack(string packPath, CookLock cookLock, List<string> problems)
    {
        if (!File.Exists(packPath))
        {
            problems.Add($"{packPath}: missing");
            return;
        }

        using var pack = new PackSource(packPath);
        var outputs = cookLock.Sources.SelectMany(s => s.Outputs).ToArray();
        foreach (var expected in outputs)
        {
            if (!AssetName.TryParse(expected.Name, out var name) || !pack.TryFind(name, out var entry))
            {
                problems.Add($"{packPath}: stale, {expected.Name} is missing");
            }
            else if (HashText(entry.Hash) != expected.Hash || entry.Length != expected.Length || CompressionText(entry.Compression) != expected.Compression)
            {
                problems.Add($"{packPath}: stale, {expected.Name} differs from {CookLock.FileName} in its content, length or compression");
            }
        }

        if (pack.Count != outputs.Length)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture, $"{packPath}: stale, holds {pack.Count} Assets where {CookLock.FileName} lists {outputs.Length}"));
        }
    }

    // A source's key covers its dependencies' content and the options other sources give it; with only a Git LFS
    // pointer, a source's dependencies and the options it gives come from the lock.
    private static List<Source> FindSources(
        string folder,
        ImporterSet importers,
        List<string> problems,
        out HashSet<string> present,
        Func<string, string, CookLockSource?>? locked = null)
    {
        present = new HashSet<string>(StringComparer.Ordinal);
        if (!Directory.Exists(folder))
        {
            throw new IOException($"{folder}: no such source folder");
        }

        var provenancePath = Path.Combine(folder, "provenance.json");
        var provenance = File.Exists(provenancePath) ? SourceFiles.ReadJson(provenancePath, CookJson.Default.ProvenanceFile)?.Files ?? [] : [];
        var kinds = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var entry in provenance)
        {
            if (!kinds.TryAdd(entry.Path, entry.Kind))
            {
                problems.Add($"{entry.Path}: has two Provenance entries in provenance.json");
            }
            else if (string.IsNullOrWhiteSpace(entry.Licence))
            {
                problems.Add($"{entry.Path}: its Provenance entry in provenance.json names no licence");
            }
        }

        var optionsPath = Path.Combine(folder, CookSettingsFile.FileName);
        var options = (File.Exists(optionsPath) ? SourceFiles.ReadJson(optionsPath, CookJson.Default.CookSettingsFile)?.Options : null)
            ?? new Dictionary<string, string>();
        var sources = new List<Source>();
        var found = new List<(AssetName Name, IImporter Importer, string Sha256, byte[]? Content, string Settings)>();
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/'))
            .Where(path => !IsCookFile(path))
            .Order(StringComparer.Ordinal);
        foreach (var path in files)
        {
            if (!kinds.TryGetValue(path, out var kind))
            {
                problems.Add($"{path}: has no Provenance entry in provenance.json");
                continue;
            }

            if (kind == "licence")
            {
                continue;
            }

            present.Add(path);

            if (!AssetName.TryParse(path, out var name))
            {
                problems.Add($"{path}: is not an Asset name; use lower-case letters, digits, '.', '_', '-' and '/'");
                continue;
            }

            if (!importers.TryFind(name, out var importer))
            {
                problems.Add($"{path}: no importer takes this extension");
                continue;
            }

            var read = SourceFiles.Read(Path.Combine(folder, path));
            if (read.Sha256 is not { } sha256)
            {
                problems.Add($"{path}: {read.Problem}");
                continue;
            }

            string settings;
            try
            {
                settings = options.TryGetValue(path, out var option) ? importer.Settings(name, option) : importer.Settings(name);
            }
            catch (InvalidDataException exception)
            {
                problems.Add($"{path}: its option in {CookSettingsFile.FileName} is refused: {exception.Message}");
                continue;
            }

            found.Add((name, importer, sha256, read.Content, settings));
        }

        var byName = found.ToDictionary(f => f.Name, f => (f.Sha256, f.Content));
        var reads = new List<(AssetName Name, IImporter Importer, string Sha256, byte[]? Content, string Settings, IReadOnlyList<AssetName> Dependencies, IReadOnlyDictionary<AssetName, string> Gives)>();
        var given = new Dictionary<AssetName, (string Choice, AssetName By)>();
        foreach (var (name, importer, sha256, content, settings) in found)
        {
            IReadOnlyList<AssetName> dependencies;
            IReadOnlyDictionary<AssetName, string> gives;
            try
            {
                if (content is not null)
                {
                    var source = new ImportSource(name, content, settings);
                    dependencies = importer.FindDependencies(source);
                    gives = importer.FindOptions(source);
                    foreach (var reference in importer.FindReferences(source))
                    {
                        if (!byName.ContainsKey(reference))
                        {
                            problems.Add($"{name}: uses {reference}, which is not a source in the folder");
                        }
                    }
                }
                else
                {
                    var entry = locked?.Invoke(name.Value, sha256);
                    dependencies = [.. (entry?.Dependencies ?? []).Select(d => AssetName.TryParse(d, out var n) ? n : default).Where(n => n.Value.Length > 0)];
                    gives = (entry?.Options ?? new Dictionary<string, string>()) // a damaged entry's options make its targets stale
                        .Where(o => o.Value is not null && AssetName.TryParse(o.Key, out _)).ToDictionary(o => AssetName.Parse(o.Key), o => o.Value);
                }
            }
            catch (InvalidDataException exception)
            {
                problems.Add($"{name}: the {importer.Id} importer refused it: {exception.Message}");
                continue;
            }

            foreach (var (target, choice) in gives.OrderBy(g => g.Key.Value, StringComparer.Ordinal))
            {
                if (!given.TryAdd(target, (choice, name)) && given[target].Choice != choice)
                {
                    problems.Add($"{target}: {given[target].By} cooks it as '{given[target].Choice}' and {name} as '{choice}'; give each its own file");
                }
            }

            reads.Add((name, importer, sha256, content, settings, dependencies, gives));
        }

        var settingsOf = found.ToDictionary(f => f.Name, f => f.Settings);
        foreach (var (target, (choice, by)) in given)
        {
            var source = found.Find(f => f.Name == target);
            if (source.Importer is null)
            {
                var problem = $"{by}: uses {target}, which is not a source in the folder";
                if (!problems.Contains(problem)) // FindReferences reported it already
                {
                    problems.Add(problem);
                }
            }
            else if (options.TryGetValue(target.Value, out var option) && option != choice)
            {
                problems.Add($"{target}: {by} cooks it as '{choice}', but {CookSettingsFile.FileName} gives it '{option}'");
            }
            else
            {
                try
                {
                    settingsOf[target] = source.Importer.Settings(target, choice);
                }
                catch (InvalidDataException exception)
                {
                    problems.Add($"{target}: {by} gives it the option '{choice}', which is refused: {exception.Message}");
                }
            }
        }

        foreach (var (name, importer, sha256, content, _, dependencies, gives) in reads)
        {
            var settings = settingsOf[name];
            using var key = new AssetCacheKeyBuilder(AssetCacheSection.Imported, importer.Id, importer.Version);
            key.Add(EntryFormatVersion).Add(name.Value).Add(settings).AddBytes(Convert.FromHexString(sha256));
            var missing = false;
            foreach (var dependency in dependencies)
            {
                if (!byName.TryGetValue(dependency, out var input))
                {
                    problems.Add($"{name}: reads {dependency}, which is not a source in the folder");
                    missing = true;
                    continue;
                }

                key.Add(dependency.Value).AddBytes(Convert.FromHexString(input.Sha256));
            }

            if (!missing)
            {
                sources.Add(new Source(name, sha256, content, importer, settings, key.Build(), dependencies, gives, byName));
            }
        }

        foreach (var path in options.Keys.Order(StringComparer.Ordinal))
        {
            if (!present.Contains(path))
            {
                problems.Add($"{path}: {CookSettingsFile.FileName} gives it an option, but it is not a source");
            }
        }

        return sources;
    }

    // Provenance files, Cook Locks and Cook settings at any depth are Cook's own, as NoticeTests treats them; only the root's are read.
    private static bool IsCookFile(string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        return name.StartsWith("provenance", StringComparison.Ordinal) || name is CookLock.FileName or CookSettingsFile.FileName;
    }

    private static bool WritePack(string path, IEnumerable<CookedAsset> assets)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(folder);
        var temporary = Path.Combine(folder, $"{Path.GetFileName(path)}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite))
            {
                var writer = new PackWriter(file);
                foreach (var asset in assets)
                {
                    writer.Add(asset.Name, asset.Content, asset.Compression);
                }

                writer.Finish();
                file.Flush(flushToDisk: true);
            }

            if (File.Exists(path) && SameBytes(path, temporary))
            {
                return false;
            }

            // A Pack is replaced by a rename, never rewritten in place (ADR 0024).
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static bool WriteIfChanged(string path, byte[] content)
    {
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(content))
        {
            return false;
        }

        File.WriteAllBytes(path, content);
        return true;
    }

    private static bool SameBytes(string a, string b)
    {
        using var first = File.OpenRead(a);
        using var second = File.OpenRead(b);
        if (first.Length != second.Length)
        {
            return false;
        }

        var left = new byte[81920];
        var right = new byte[81920];
        int read;
        while ((read = first.ReadAtLeast(left, left.Length, throwOnEndOfStream: false)) > 0)
        {
            second.ReadExactly(right, 0, read);
            if (!left.AsSpan(0, read).SequenceEqual(right.AsSpan(0, read)))
            {
                return false;
            }
        }

        return true;
    }

    private static CookLockOutput OutputOf(CookedAsset asset) => new(
        asset.Name.Value,
        CompressionText(asset.Compression),
        asset.Content.Length,
        HashText(BinaryPrimitives.ReadUInt128LittleEndian(SHA256.HashData(asset.Content))),
        asset.Info);

    private static string CompressionText(PackCompression compression) => compression == PackCompression.Stored ? "stored" : "zstandard";

    private static string HashText(UInt128 hash) => hash.ToString("x32", CultureInfo.InvariantCulture);

    // An Asset Cache entry of an import: the count, then each Asset's name, compression, length, bytes and info (empty for none).
    private static byte[] WriteEntry(IReadOnlyList<CookedAsset> assets)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(assets.Count);
            foreach (var asset in assets)
            {
                writer.Write(asset.Name.Value);
                writer.Write((byte)asset.Compression);
                writer.Write(asset.Content.Length);
                writer.Write(asset.Content);
                writer.Write(asset.Info ?? string.Empty);
            }
        }

        return stream.ToArray();
    }

    // The cache checks its entries' hashes, so a bad entry here means a foreign writer: the source is imported again.
    private static bool TryReadEntry(byte[] entry, out IReadOnlyList<CookedAsset> assets)
    {
        var list = new List<CookedAsset>();
        assets = list;
        try
        {
            using var reader = new BinaryReader(new MemoryStream(entry), Encoding.UTF8);
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var name = reader.ReadString();
                var compression = (PackCompression)reader.ReadByte();
                var length = reader.ReadInt32();
                if (!AssetName.TryParse(name, out var assetName) || !Enum.IsDefined(compression) || length < 0 || length > entry.Length)
                {
                    return false;
                }

                var content = reader.ReadBytes(length);
                if (content.Length != length)
                {
                    return false;
                }

                var info = reader.ReadString();
                list.Add(new CookedAsset(assetName, content, compression, info.Length == 0 ? null : info));
            }

            return reader.BaseStream.Position == entry.Length;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
    }

    private static int Fail(List<string> problems, TextWriter output)
    {
        foreach (var problem in problems)
        {
            output.WriteLine(problem);
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{problems.Count} problem(s). Add Provenance for new sources, run Cook on the folder and commit {CookLock.FileName}."));
        return Problems;
    }

    private static bool TryParse(IReadOnlyList<string> args, out Options options, out string? error)
    {
        options = new Options();
        error = null;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--help" or "-h":
                    options = options with { Help = true };
                    return true;
                case "--check":
                    options = options with { Check = true };
                    break;
                case "--no-cache" or "--rebuild-cache":
                    break;
                case "--out" or "--cache" when i + 1 == args.Count || args[i + 1].StartsWith('-'):
                    error = $"{args[i]} needs a value.";
                    return false;
                case "--out":
                    options = options with { Out = args[++i] };
                    break;
                case "--cache":
                    options = options with { Cache = args[++i] };
                    break;
                case var arg when arg.StartsWith('-'):
                    error = $"Unknown option {arg}.";
                    return false;
                case var folder when options.Sources.Length == 0:
                    options = options with { Sources = folder };
                    break;
                default:
                    error = $"One source folder only: {args[i]} is a second.";
                    return false;
            }
        }

        options = options with { CacheMode = AssetCache.ModeFromArgs(args) };
        error = options.Sources.Length == 0 ? "Name the source folder."
            : !options.Check && options.Out is null ? "Name the Pack to write with --out."
            : options.Out is { } pack && IsInside(pack, options.Sources) ? "Write the Pack outside the source folder, or it becomes a source."
            : null;
        return error is null;
    }

    private static bool IsInside(string path, string folder)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return Path.GetFullPath(path).StartsWith(root, comparison);
    }

    private sealed record Options
    {
        public string Sources { get; init; } = "";

        public string? Out { get; init; }

        public string? Cache { get; init; }

        public bool Check { get; init; }

        public bool Help { get; init; }

        public AssetCacheMode CacheMode { get; init; }
    }

    private sealed record Source(
        AssetName Name,
        string Sha256,
        byte[]? Content,
        IImporter Importer,
        string Settings,
        AssetCacheKey Key,
        IReadOnlyList<AssetName> Dependencies,
        IReadOnlyDictionary<AssetName, string> Gives,
        IReadOnlyDictionary<AssetName, (string Sha256, byte[]? Content)> All)
    {
        public CookLockSource ToLock(IReadOnlyList<CookLockOutput> outputs) =>
            new(Name.Value, Sha256, Importer.Id, Importer.Version, Settings, Key.HashText, outputs)
            {
                Dependencies = Dependencies.Count == 0 ? null : Dependencies.Select(d => d.Value).ToArray(),
                Options = Gives.Count == 0 ? null : new SortedDictionary<string, string>(Gives.ToDictionary(g => g.Key.Value, g => g.Value), StringComparer.Ordinal),
            };

        // Cooking refuses Git LFS pointers before it imports, so every content here is real.
        public ImportSource ToImportSource() => new(Name, Content, Settings)
        {
            Dependencies = Dependencies.ToDictionary(d => d, d => (ReadOnlyMemory<byte>)All[d].Content),
        };
    }

    // The Asset Cache warns once when it can't be used; Cook shows that, and nothing below a warning.
    private sealed class WriterLogger(TextWriter output) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            if (IsEnabled(logLevel))
            {
                output.WriteLine(formatter(state, exception));
            }
        }
    }
}
