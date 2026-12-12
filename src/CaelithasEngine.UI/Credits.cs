using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CaelithasEngine.UI;

/// <summary>
/// Who made the code and Assets a game ships, and under which licences: read from the <c>notices/</c> folder the build
/// puts beside the game (docs/design/assets.md, "Notices and Credits").
/// </summary>
/// <remarks>
/// <para>
/// Every engine package brings a Credits manifest (<c>notices.json</c>) and its Provenance manifest; every NuGet
/// package the game ships brings its licence files. <see cref="Load"/> turns them into <see cref="Entries"/>: the
/// engine's own first, then the third-party code each package ships, then third-party Assets, then any package folder
/// no manifest names, such as the game's own dependencies, under its package id. Tests keep the manifests complete.
/// </para>
/// <para>
/// <see cref="CreditsScreen"/> shows them. A game's own Credits Screen can list its team and then these.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// game.Ui.Show(new CreditsScreen(Credits.Load()));
/// </code>
/// </example>
public sealed class Credits
{
    private Credits(string notice, IReadOnlyList<CreditsEntry> entries)
    {
        Notice = notice;
        Entries = entries;
        Titles = [.. entries.Select(entry => entry.Title)];
    }

    /// <summary>
    /// BRUTAL's notice from <c>NOTICE.txt</c> beside the game, which the BRUTAL License v1.0 asks every game to show in
    /// its Credits; empty when the file is missing.
    /// </summary>
    public string Notice { get; }

    /// <summary>One entry per piece of third-party code or Asset, and the engine itself.</summary>
    public IReadOnlyList<CreditsEntry> Entries { get; }

    // The entries' titles, for the kit's List.
    internal string[] Titles { get; }

    /// <summary>Reads the Credits from <paramref name="folder"/>, by default the <c>notices</c> folder beside the game.</summary>
    /// <param name="folder">The notices folder, or <see langword="null"/> for <c>notices/</c> in <see cref="AppContext.BaseDirectory"/>.</param>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist: the build did not copy the notices.</exception>
    /// <exception cref="JsonException">A manifest is not valid JSON.</exception>
    public static Credits Load(string? folder = null)
    {
        folder = Path.GetFullPath(folder ?? Path.Combine(AppContext.BaseDirectory, "notices"));
        if (!Directory.Exists(folder))
        {
            throw new DirectoryNotFoundException($"'{folder}' does not exist. Engine packages copy it into the build and publish output; is CaelithasEngine.Core referenced?");
        }

        var notice = Path.Combine(Path.GetDirectoryName(folder)!, "NOTICE.txt");
        var owners = Directory.GetDirectories(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal)
            .OrderBy(name => name == "CaelithasEngine.Core" ? 0 : 1).ToArray();
        var entries = new List<CreditsEntry>();
        var covered = new List<string>();

        foreach (var owner in owners)
        {
            var manifest = Path.Combine(folder, owner!, "notices.json");
            if (!File.Exists(manifest))
            {
                continue;
            }

            covered.Add(owner!);
            var file = JsonSerializer.Deserialize(File.ReadAllBytes(manifest), CreditsJson.Default.NoticesFile);
            foreach (var entry in file?.Notices ?? [])
            {
                covered.AddRange(entry.Packages.Keys);
                covered.AddRange(entry.Files.Select(path => path.Split('/')[0]));
                entries.Add(new CreditsEntry(entry.Title, entry.Licence, entry.Copyright, entry.Source, Existing(folder, entry.Files)));
            }
        }

        foreach (var owner in owners)
        {
            var manifest = Path.Combine(folder, owner!, "provenance.json");
            if (!File.Exists(manifest))
            {
                continue;
            }

            covered.Add(owner!);
            var file = JsonSerializer.Deserialize(File.ReadAllBytes(manifest), CreditsJson.Default.ProvenanceFile);

            // Own work is the engine's; a logo belongs to a party the code's entries already credit.
            foreach (var asset in file?.Files ?? [])
            {
                if (asset.Source is null || asset.Kind is "licence" or "logo")
                {
                    continue;
                }

                var licence = asset.LicenceFile is null ? [] : Existing(folder, [$"{owner}/{asset.LicenceFile}"]);
                entries.Add(new CreditsEntry(asset.Title ?? asset.Path, asset.Licence, asset.Copyright ?? asset.Author ?? string.Empty, asset.Source, licence));
            }
        }

        foreach (var owner in owners.Where(owner => !covered.Any(pattern => Covers(pattern, owner!))))
        {
            var files = Directory.GetFiles(Path.Combine(folder, owner!), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();
            entries.Add(new CreditsEntry(owner!, string.Empty, string.Empty, string.Empty, files));
        }

        return new Credits(File.Exists(notice) ? File.ReadAllText(notice).Trim() : string.Empty, entries);
    }

    private static string[] Existing(string folder, IEnumerable<string> files) =>
        [.. files.Select(file => Path.Combine(folder, file)).Where(File.Exists)];

    // A package id, or one ending in * for every id with that start.
    private static bool Covers(string pattern, string id) => pattern.EndsWith('*')
        ? id.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase)
        : string.Equals(pattern, id, StringComparison.OrdinalIgnoreCase);
}

/// <summary>One entry of the <see cref="Credits"/>: what it is, under which licence, by whom, and its licence files.</summary>
/// <param name="Title">What is credited, such as <c>SDL</c> or <c>Noto Sans Regular</c>; a package id where no manifest names it.</param>
/// <param name="Licence">The licence as an SPDX expression, such as <c>MIT</c>; empty where no manifest names it.</param>
/// <param name="Copyright">The copyright line; empty where no manifest names it.</param>
/// <param name="Source">Where it comes from, such as its repository.</param>
/// <param name="Files">The full paths of its licence and notice files.</param>
public sealed record CreditsEntry(string Title, string Licence, string Copyright, string Source, IReadOnlyList<string> Files)
{
    /// <summary>Reads its licence and notice files from disk, one after another.</summary>
    /// <exception cref="IOException">A file can't be read.</exception>
    public string ReadTexts()
    {
        var text = new StringBuilder();
        foreach (var file in Files)
        {
            if (text.Length > 0)
            {
                text.Append("\n\n");
            }

            text.Append(File.ReadAllText(file).ReplaceLineEndings("\n").TrimEnd());
        }

        return text.ToString();
    }
}

internal sealed class NoticesFile
{
    public List<NoticeJson> Notices { get; set; } = [];
}

internal sealed class NoticeJson
{
    public string Title { get; set; } = string.Empty;

    public string Licence { get; set; } = string.Empty;

    public string Copyright { get; set; } = string.Empty;

    public string Source { get; set; } = string.Empty;

    public Dictionary<string, string> Packages { get; set; } = [];

    public List<string> Files { get; set; } = [];
}

internal sealed class ProvenanceFile
{
    public List<ProvenanceJson> Files { get; set; } = [];
}

internal sealed class ProvenanceJson
{
    public string Path { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    public string? Title { get; set; }

    public string? Author { get; set; }

    public string? Copyright { get; set; }

    public string Licence { get; set; } = string.Empty;

    public string? LicenceFile { get; set; }

    public string? Source { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(NoticesFile))]
[JsonSerializable(typeof(ProvenanceFile))]
internal sealed partial class CreditsJson : JsonSerializerContext;
