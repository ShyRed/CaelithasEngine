using System.Security.Cryptography;
using System.Text.Json;

namespace CaelithasEngine.Architecture.Tests;

/// <summary>
/// Keeps the Credits and the notices a game ships complete (ADR 0022, docs/design/assets.md "Notices and Credits"):
/// every shipped package has a Credits entry with an allowed licence and all its licence files, every shipped Asset (an
/// engine package's or a sample's) has Provenance, and an app's output holds all of it.
/// </summary>
public sealed class NoticeTests
{
    public static TheoryData<string> EnginePackages() => new(Repository.ShippedEnginePackages);

    [Theory]
    [MemberData(nameof(EnginePackages))]
    public void ShippedPackage_Has_CreditsEntryListingItsLicenceFiles(string enginePackage)
    {
        var closure = Repository.Closure(enginePackage);
        var packages = Repository.ReadLockFile(Repository.Source(enginePackage, "packages.lock.json")).Packages;
        var entries = closure.SelectMany(Repository.ReadNotices).ToArray();
        var listed = entries.SelectMany(e => e.Files)
            .Select(f => Repository.SourceOfNoticeFile(f, packages))
            .Where(File.Exists)
            .Select(f => Hash(f!))
            .ToHashSet(StringComparer.Ordinal);
        var problems = new List<string>();

        foreach (var (id, version) in packages.Where(p => Repository.Ships(p.Key, p.Value)))
        {
            if (!entries.Any(e => e.Covers(id, version)))
            {
                problems.Add($"{id} {version} has no Credits entry in the notices.json of {string.Join(", ", closure)}");
            }

            problems.AddRange(Repository.PackageNoticeFiles(id, version)
                .Where(file => !listed.Contains(Hash(file)))
                .Select(file => $"{id} {version} ships {Path.GetRelativePath(Repository.PackageFolder(id, version), file)}, which no Credits entry lists"));

            // Notices a package bundles for third-party code (LICENSES/, THIRD-PARTY-NOTICES) need an entry naming the
            // package, with its own licence check: an entry that covers packages by wildcard (BRUTAL's) credits only
            // their own LICENSE and NOTICE.
            var own = entries.Where(e => e.NamesExactly(id, version))
                .SelectMany(e => e.Files)
                .Select(f => Repository.SourceOfNoticeFile(f, packages))
                .Where(File.Exists)
                .Select(f => Hash(f!))
                .ToHashSet(StringComparer.Ordinal);
            problems.AddRange(Repository.PackageNoticeFiles(id, version)
                .Where(file => IsBundled(Path.GetRelativePath(Repository.PackageFolder(id, version), file)) && !own.Contains(Hash(file)))
                .Select(file => $"{id} {version} bundles {Path.GetRelativePath(Repository.PackageFolder(id, version), file)}, which needs a Credits entry naming {id} {version}"));
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [MemberData(nameof(EnginePackages))]
    public void CreditsEntry_Has_AllowedLicenceAndExistingTexts(string enginePackage)
    {
        var packages = Repository.ReadLockFile(Repository.Source(enginePackage, "packages.lock.json")).Packages;
        var entries = Repository.ReadNotices(enginePackage);
        var problems = new List<string>();

        foreach (var entry in entries)
        {
            if (LicencePolicy.CheckCode(entry.Licence, entry.DynamicLibrary) is { } licence)
            {
                problems.Add($"{entry.Title}: {licence}");
            }

            if (string.IsNullOrWhiteSpace(entry.Copyright) || string.IsNullOrWhiteSpace(entry.Source) || entry.Files.Count == 0)
            {
                problems.Add($"{entry.Title}: needs a copyright, a source and at least one licence file");
            }

            problems.AddRange(entry.Files
                .Where(f => Repository.SourceOfNoticeFile(f, packages) is not { } source || !File.Exists(source))
                .Select(f => $"{entry.Title}: {f} names no file in {enginePackage}/notices or a package it ships"));
        }

        var folder = Repository.Source(enginePackage, "notices");
        var vendored = Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories) : [];
        foreach (var file in vendored.Where(f => Path.GetFileName(f) != "notices.json"))
        {
            var path = $"{enginePackage}/{Path.GetRelativePath(folder, file).Replace('\\', '/')}";
            if (!entries.Any(e => e.Files.Contains(path)))
            {
                problems.Add($"{path} is in notices/ but no Credits entry lists it");
            }
        }

        // The engine's own licence text is a copy of the repository's LICENSE and must not drift from it. Line endings
        // may differ: git converts LICENSE on a Windows checkout and leaves notices/ alone.
        var engineLicence = Repository.Source(enginePackage, "notices", "CaelithasEngine-LICENSE.txt");
        if (File.Exists(engineLicence) && Text(engineLicence) != Text(Path.Combine(Repository.Root, "LICENSE")))
        {
            problems.Add("notices/CaelithasEngine-LICENSE.txt differs from the repository's LICENSE");
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    public static TheoryData<string> AssetFolders() => new(Repository.ShippedAssetFolders.Concat(Repository.TestAssetFolders));

    // Shipped Assets, and third-party test Assets held to the same rules.
    [Theory]
    [MemberData(nameof(AssetFolders))]
    public void ShippedAsset_Has_ProvenanceWithAllowedLicence(string assetFolder)
    {
        var folder = Path.Combine(Repository.Root, assetFolder);
        var assets = Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => !Path.GetFileName(f).StartsWith("provenance", StringComparison.Ordinal))
            // Cook's record of what it cooked from the folder and its per-source options (docs/design/asset-cook.md), not Assets.
            .Where(f => Path.GetFileName(f) is not ("cook.lock.json" or "cook.settings.json"))
            .Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/'))
            .ToArray();
        var provenance = Repository.ReadProvenanceIn(folder);
        var byPath = provenance.ToDictionary(p => p.Path, StringComparer.Ordinal);
        var problems = new List<string>();

        problems.AddRange(assets.Where(a => !byPath.ContainsKey(a)).Select(a => $"{a} has no Provenance entry"));
        foreach (var entry in provenance)
        {
            var file = Path.Combine(folder, entry.Path);
            if (!File.Exists(file))
            {
                problems.Add($"{entry.Path} has a Provenance entry but no file");
                continue;
            }

            var licensedFor = provenance.Where(p => p.LicenceFile == entry.Path).Select(p => p.Kind).ToArray();
            if (LicencePolicy.CheckAsset(entry.Licence, entry.Kind, licensedFor.Contains("font"), licensedFor.Contains("logo")) is { } licence)
            {
                problems.Add($"{entry.Path}: {licence}");
            }

            if (entry.LicenceFile is { } licenceFile && !byPath.ContainsKey(licenceFile))
            {
                problems.Add($"{entry.Path}: its licence file {licenceFile} is not an Asset with Provenance");
            }

            if (entry.Path.EndsWith(".txt", StringComparison.Ordinal) && entry.Kind != "licence")
            {
                problems.Add($"{entry.Path}: text files in assets/ ship as notices, so they must be of kind licence");
            }

            // Third-party files record where they came from and pin their bytes; own work needs neither.
            if (entry.Source is not null && entry.Sha256 is null)
            {
                problems.Add($"{entry.Path}: a third-party Asset records its sha256");
            }

            // A checkout without Git LFS holds pointer files; a pointer's oid is the SHA-256 of the content it stands for.
            if (entry.Sha256 is { } sha && !string.Equals(sha, Repository.LfsPointerOid(file) ?? Hash(file), StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"{entry.Path}: its bytes no longer match the sha256 in its Provenance");
            }

            if (string.IsNullOrWhiteSpace(entry.Author) && string.IsNullOrWhiteSpace(entry.Copyright))
            {
                problems.Add($"{entry.Path}: needs an author or a copyright");
            }
        }

        // An Asset packed from many files has their Provenance in a file of its own beside this one, for the bytes that ship.
        foreach (var file in Directory.GetFiles(folder, "provenance-*.json"))
        {
            using var packed = JsonDocument.Parse(File.ReadAllBytes(file));
            var (name, asset) = (Path.GetFileName(file), packed.RootElement.GetProperty("asset"u8).GetString()!);
            if (!byPath.TryGetValue(asset, out var entry) || entry.Sha256 != packed.RootElement.GetProperty("sha256"u8).GetString())
            {
                problems.Add($"{name}: is about other bytes than {asset} in provenance.json");
            }

            problems.AddRange(packed.RootElement.GetProperty("files"u8).EnumerateArray()
                .Where(source => LicencePolicy.CheckAsset(source.GetProperty("licence"u8).GetString()!, "mesh", false, false) is not null || source.GetProperty("copyright"u8).GetString() is null or "")
                .Select(source => $"{name}: {source.GetProperty("path"u8)} has no owner or no licence that allows it"));
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    /// <summary>
    /// The nightly aot-publish job points this at a published Game (CAELITHAS_APP_DIR, CAELITHAS_APP_LOCKFILE,
    /// CAELITHAS_APP_EXE); by default it checks this test's own output, which the same build targets fill. NativeAOT leaves out the
    /// Assets of a package whose code an app never calls: CAELITHAS_APP_UNUSED_ASSETS names them, separated by spaces, and they must
    /// really be absent, so that the list can't hide one the app needs.
    /// </summary>
    [Fact]
    public void AppOutput_Holds_EveryNoticeAndEngineAsset()
    {
        // Relative paths are from the repository's root.
        var app = FromRoot("CAELITHAS_APP_DIR") ?? AppContext.BaseDirectory;
        var lockFile = FromRoot("CAELITHAS_APP_LOCKFILE")
            ?? Path.Combine(Repository.Root, "tests", "CaelithasEngine.Architecture.Tests", "packages.lock.json");
        var executable = FromRoot("CAELITHAS_APP_EXE");
        var unused = (Environment.GetEnvironmentVariable("CAELITHAS_APP_UNUSED_ASSETS") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var (enginePackages, packages) = Repository.ReadLockFile(lockFile);
        var notices = Path.Combine(app, "notices");
        var problems = new List<string>();

        var brutalNotice = Path.Combine(Repository.PackageFolder("Ahwoo.BRUTAL.Core", packages["Ahwoo.BRUTAL.Core"]), "NOTICE.txt");
        ExpectCopy(brutalNotice, Path.Combine(app, "NOTICE.txt"), problems);

        foreach (var (id, version) in packages.Where(p => Repository.Ships(p.Key, p.Value)))
        {
            var folder = Repository.PackageFolder(id, version);
            foreach (var file in Repository.PackageNoticeFiles(id, version))
            {
                ExpectCopy(file, Path.Combine(notices, id, Path.GetRelativePath(folder, file)), problems);
            }
        }

        foreach (var enginePackage in enginePackages)
        {
            var vendored = Repository.Source(enginePackage, "notices");
            var assets = Repository.Source(enginePackage, "assets");
            var noticeFiles = (Directory.Exists(vendored) ? Directory.GetFiles(vendored, "*", SearchOption.AllDirectories) : [])
                .Select(f => (Source: f, Relative: Path.GetRelativePath(vendored, f)));
            var assetNotices = Repository.ReadProvenance(enginePackage)
                .Where(p => p.Kind == "licence")
                .Select(p => (Source: Path.Combine(assets, p.Path), Relative: p.Path))
                .Append((Source: Path.Combine(assets, "provenance.json"), Relative: "provenance.json"))
                .Where(f => File.Exists(f.Source));
            foreach (var (source, relative) in noticeFiles.Concat(assetNotices))
            {
                ExpectCopy(source, Path.Combine(notices, enginePackage, relative), problems);
            }

            // Assets are embedded resources (ADR 0019); NativeAOT must keep them although no code names them literally.
            var image = executable ?? Path.Combine(app, enginePackage + ".dll");
            var bytes = File.Exists(image) ? File.ReadAllBytes(image) : [];
            foreach (var asset in Repository.ReadProvenance(enginePackage).Where(p => p.Kind != "licence"))
            {
                var isThere = bytes.AsSpan().IndexOf(File.ReadAllBytes(Path.Combine(assets, asset.Path))) >= 0;
                if (isThere == unused.Contains(asset.Path))
                {
                    problems.Add($"{Path.GetFileName(image)} {(isThere ? "holds, though it is listed as unused," : "lacks")} the bytes of {enginePackage} Asset {asset.Path}");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    private static string? FromRoot(string variable) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } path ? Path.GetFullPath(path, Repository.Root) : null;

    private static void ExpectCopy(string source, string copy, List<string> problems)
    {
        if (!File.Exists(copy))
        {
            problems.Add($"{copy} is missing");
        }
        else if (Hash(copy) != Hash(source))
        {
            problems.Add($"{copy} differs from {source}");
        }
    }

    private static string Text(string path) => File.ReadAllText(path).ReplaceLineEndings("\n");

    // A notice for code the package bundles, not the package's own LICENSE or NOTICE at its root.
    private static bool IsBundled(string relativePath) =>
        relativePath.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal)
        || !(relativePath.StartsWith("LICENSE", StringComparison.OrdinalIgnoreCase) || relativePath.StartsWith("NOTICE", StringComparison.OrdinalIgnoreCase));

    private static string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
}
