using System.Reflection;
using System.Text.Json;

namespace CaelithasEngine.Architecture.Tests;

/// <summary>
/// The repository as the notice tests see it: engine packages, their lock files, Credits manifests (notices.json),
/// Provenance manifests (assets/provenance.json) and the NuGet package folders. Paths come from the build.
/// </summary>
internal static class Repository
{
    // Packages that run in the build or the compiler and never reach a game.
    private static readonly string[] BuildOnlyPackages =
    [
        "MinVer", "Microsoft.CodeAnalysis.BannedApiAnalyzers", "Microsoft.NET.ILLink.Tasks", "Microsoft.DotNet.ILCompiler",
    ];

    // Engine packages a game never ships: the analyzers run in the compiler, Testing in a game's tests.
    private static readonly string[] UnshippedEnginePackages = ["CaelithasEngine.Generators", "CaelithasEngine.Generators.CodeFixes", "CaelithasEngine.Testing"];

    public static string Root { get; } = Metadata("RepositoryRoot");

    public static string PackageRoot { get; } = Metadata("NuGetPackageRoot");

    /// <summary>Every engine package under src/ that a game can ship.</summary>
    public static IReadOnlyList<string> ShippedEnginePackages { get; } = Directory.GetDirectories(Path.Combine(Root, "src"))
        .Select(Path.GetFileName)
        .Where(name => File.Exists(Path.Combine(Root, "src", name!, name + ".csproj")) && !UnshippedEnginePackages.Contains(name))
        .Select(name => name!)
        .Order(StringComparer.Ordinal)
        .ToArray();

    public static string Source(string enginePackage, params string[] parts) => Path.Combine([Root, "src", enginePackage, .. parts]);

    /// <summary>
    /// The engine packages and the other NuGet packages (id to version) a project's lock file resolves. Engine packages
    /// count whether they come as project references or, for a game outside the repository, from NuGet.
    /// </summary>
    public static (IReadOnlyList<string> EnginePackages, IReadOnlyDictionary<string, string> Packages) ReadLockFile(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var projects = new SortedSet<string>(StringComparer.Ordinal);
        var packages = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var framework in document.RootElement.GetProperty("dependencies"u8).EnumerateObject())
        {
            foreach (var dependency in framework.Value.EnumerateObject())
            {
                var type = dependency.Value.GetProperty("type"u8).GetString();
                var engine = ShippedEnginePackages.FirstOrDefault(p => string.Equals(p, dependency.Name, StringComparison.OrdinalIgnoreCase));
                if (engine is not null)
                {
                    projects.Add(engine);
                }
                else if (type != "Project" && !IsBuildOnly(dependency.Name))
                {
                    packages[dependency.Name] = dependency.Value.GetProperty("resolved"u8).GetString()!;
                }
            }
        }

        return (projects.ToArray(), packages);
    }

    /// <summary>The engine packages <paramref name="enginePackage"/> ships with, itself included.</summary>
    public static IReadOnlyList<string> Closure(string enginePackage) =>
        [enginePackage, .. ReadLockFile(Source(enginePackage, "packages.lock.json")).EnginePackages];

    /// <summary>The Credits entries in an engine package's notices/notices.json, or none.</summary>
    public static IReadOnlyList<NoticeEntry> ReadNotices(string enginePackage)
    {
        var path = Source(enginePackage, "notices", "notices.json");
        if (!File.Exists(path))
        {
            return [];
        }

        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        return document.RootElement.GetProperty("notices"u8).EnumerateArray().Select(entry => new NoticeEntry(
            enginePackage,
            entry.GetProperty("title"u8).GetString()!,
            entry.GetProperty("licence"u8).GetString()!,
            entry.TryGetProperty("copyright"u8, out var copyright) ? copyright.GetString() ?? string.Empty : string.Empty,
            entry.TryGetProperty("source"u8, out var source) ? source.GetString() ?? string.Empty : string.Empty,
            entry.TryGetProperty("dynamicLibrary"u8, out var dynamic) && dynamic.GetBoolean(),
            entry.GetProperty("packages"u8).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!, StringComparer.OrdinalIgnoreCase),
            entry.GetProperty("files"u8).EnumerateArray().Select(f => f.GetString()!).ToArray())).ToArray();
    }

    /// <summary>
    /// An engine package's assets/ folder, or null. Matched by exact case: Core's Assets/ holds code, and Windows would
    /// otherwise take it for the other.
    /// </summary>
    public static string? AssetFolder(string enginePackage) => Directory.GetDirectories(Source(enginePackage))
        .FirstOrDefault(d => Path.GetFileName(d) == "assets");

    /// <summary>
    /// Every folder of shipped Assets, relative to the root with '/' separators: the engine packages' assets/ folders and
    /// each sample's source Assets in samples/&lt;sample&gt;/assets/, which its Cook packs.
    /// </summary>
    public static IReadOnlyList<string> ShippedAssetFolders { get; } = ShippedEnginePackages
        .Select(AssetFolder)
        .Concat(Directory.GetDirectories(Path.Combine(Root, "samples")).Select(s => Path.Combine(s, "assets")).Where(Directory.Exists))
        .OfType<string>()
        .Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/'))
        .Order(StringComparer.Ordinal)
        .ToArray();

    /// <summary>
    /// Every folder of third-party test Assets, relative to the root with '/' separators: those under tests/ with a
    /// provenance.json, such as the glTF importer's Khronos samples. They never ship, but their licences are recorded too.
    /// </summary>
    public static IReadOnlyList<string> TestAssetFolders { get; } = Directory
        .GetFiles(Path.Combine(Root, "tests"), "provenance.json", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(Root, Path.GetDirectoryName(f)!).Replace('\\', '/'))
        .Order(StringComparer.Ordinal)
        .ToArray();

    /// <summary>The Provenance entries in an engine package's assets/provenance.json, or none.</summary>
    public static IReadOnlyList<ProvenanceEntry> ReadProvenance(string enginePackage) =>
        AssetFolder(enginePackage) is { } folder ? ReadProvenanceIn(folder) : [];

    /// <summary>
    /// The SHA-256 a Git LFS pointer file names (its <c>oid sha256:</c> line), or null when the file holds real content.
    /// </summary>
    public static string? LfsPointerOid(string path)
    {
        const string Header = "version https://git-lfs.github.com/spec/v1";
        const string Oid = "oid sha256:";
        if (new FileInfo(path).Length > 1024 || !File.ReadAllText(path).StartsWith(Header, StringComparison.Ordinal))
        {
            return null;
        }

        return File.ReadLines(path).FirstOrDefault(l => l.StartsWith(Oid, StringComparison.Ordinal))?[Oid.Length..];
    }

    /// <summary>The Provenance entries in a folder's provenance.json, or none.</summary>
    public static IReadOnlyList<ProvenanceEntry> ReadProvenanceIn(string folder)
    {
        var path = Path.Combine(folder, "provenance.json");
        if (!File.Exists(path))
        {
            return [];
        }

        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        return document.RootElement.GetProperty("files"u8).EnumerateArray().Select(entry => new ProvenanceEntry(
            entry.GetProperty("path"u8).GetString()!,
            entry.GetProperty("kind"u8).GetString()!,
            entry.GetProperty("licence"u8).GetString()!,
            Optional(entry, "author"u8),
            Optional(entry, "copyright"u8),
            Optional(entry, "licenceFile"u8),
            Optional(entry, "source"u8),
            Optional(entry, "sha256"u8))).ToArray();
    }

    /// <summary>The files a package folder holds that the build copies to notices/&lt;id&gt;/ (Core's Notices targets).</summary>
    public static IReadOnlyList<string> PackageNoticeFiles(string id, string version)
    {
        var folder = PackageFolder(id, version);
        string[] prefixes = ["LICENSE", "NOTICE", "THIRD-PARTY-NOTICES", "ThirdPartyNotices"];
        var root = Directory.GetFiles(folder)
            .Where(f => prefixes.Any(p => Path.GetFileName(f).StartsWith(p, StringComparison.OrdinalIgnoreCase)));
        var licences = Path.Combine(folder, "LICENSES");
        var nested = Directory.Exists(licences) ? Directory.GetFiles(licences, "*", SearchOption.AllDirectories) : [];
        return [.. root, .. nested];
    }

    /// <summary>
    /// Whether a package may put files into a game's output: it has run-time or native assets, or MSBuild files that
    /// carry files of their own or copy files to the output. Analyzers and meta-packages ship nothing.
    /// </summary>
    public static bool Ships(string id, string version)
    {
        var folder = PackageFolder(id, version);
        if (Directory.Exists(Path.Combine(folder, "lib")) || Directory.Exists(Path.Combine(folder, "runtimes")))
        {
            return true;
        }

        string[] buildFolders = ["build", "buildTransitive", "buildMultiTargeting"];
        return buildFolders.Select(name => Path.Combine(folder, name)).Where(Directory.Exists)
            .SelectMany(path => Directory.GetFiles(path, "*", SearchOption.AllDirectories))
            .Any(file => !IsMsBuildFile(file) || CopiesToOutput(file));
    }

    public static string PackageFolder(string id, string version) =>
        Path.Combine(PackageRoot, id.ToLowerInvariant(), version.ToLowerInvariant());

    /// <summary>
    /// Where a file named in a Credits entry, as a path under the app's notices/ folder, comes from: an engine package's
    /// notices/ or assets/ folder, or a NuGet package folder.
    /// </summary>
    public static string? SourceOfNoticeFile(string noticePath, IReadOnlyDictionary<string, string> packages)
    {
        var slash = noticePath.IndexOf('/', StringComparison.Ordinal);
        var owner = noticePath[..slash];
        var rest = noticePath[(slash + 1)..];
        if (ShippedEnginePackages.Contains(owner))
        {
            var vendored = Source(owner, "notices", rest);
            return File.Exists(vendored) ? vendored : Source(owner, "assets", rest);
        }

        return packages.TryGetValue(owner, out var version) ? Path.Combine(PackageFolder(owner, version), rest) : null;
    }

    private static bool IsBuildOnly(string id) =>
        BuildOnlyPackages.Contains(id) || id.StartsWith("runtime.", StringComparison.Ordinal) || id.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal);

    private static bool IsMsBuildFile(string file) =>
        Path.GetExtension(file).ToLowerInvariant() is ".props" or ".targets";

    private static bool CopiesToOutput(string msBuildFile)
    {
        var text = File.ReadAllText(msBuildFile);
        string[] copies = ["CopyToOutputDirectory", "CopyToPublishDirectory", "<Copy ", "ReferenceCopyLocalPaths", "NativeCopyLocalItems", "RuntimeCopyLocalItems"];
        return copies.Any(copy => text.Contains(copy, StringComparison.OrdinalIgnoreCase));
    }

    private static string? Optional(JsonElement element, ReadOnlySpan<byte> name) =>
        element.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static string Metadata(string key) =>
        typeof(Repository).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == key).Value!;
}

internal sealed record NoticeEntry(
    string Owner,
    string Title,
    string Licence,
    string Copyright,
    string Source,
    bool DynamicLibrary,
    IReadOnlyDictionary<string, string> Packages,
    IReadOnlyList<string> Files)
{
    /// <summary>Whether this entry credits package <paramref name="id"/> at <paramref name="version"/>.</summary>
    public bool Covers(string id, string version) => Packages.Any(p =>
        (p.Key.EndsWith('*') ? id.StartsWith(p.Key[..^1], StringComparison.OrdinalIgnoreCase) : string.Equals(p.Key, id, StringComparison.OrdinalIgnoreCase))
        && (p.Value == "*" || string.Equals(p.Value, version, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Whether this entry names package <paramref name="id"/> at <paramref name="version"/>, with no wildcard.</summary>
    public bool NamesExactly(string id, string version) => Packages.Any(p =>
        string.Equals(p.Key, id, StringComparison.OrdinalIgnoreCase) && string.Equals(p.Value, version, StringComparison.OrdinalIgnoreCase));
}

internal sealed record ProvenanceEntry(
    string Path,
    string Kind,
    string Licence,
    string? Author,
    string? Copyright,
    string? LicenceFile,
    string? Source,
    string? Sha256);
