// Reference Set gatherer: finds the reference library, searches Wikimedia Commons (and optionally Openverse) for
// CC0 and public-domain photographs, downloads chosen ones into <library>/<area>/<subject>/ with a sources.md, and
// scaffolds the "Reference Set" section of a research write-up. See SKILL.md beside this file for usage.
#:property RestorePackagesWithLockFile=false
#:property PublishAot=false

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

return await Cli.Run(args);

internal static partial class Cli
{
    private const string Usage = """
        dotnet run refs.cs -- library
        dotnet run refs.cs -- search (--category <Commons category> | --query <search text>) [--limit 30]
                              [--thumbs <dir>] [--openverse]
        dotnet run refs.cs -- fetch --subject <area>/<subject> --what <aspect> "<File:Title> :: <what it shows>" ...
                              [--width 1920] [--max-mb 15]
        dotnet run refs.cs -- scaffold --slice <id> --subject <area>/<subject> ... [--what <aspect>] [--stat <name>] ...
        Every command takes --library <dir>; otherwise CAELITHAS_REFERENCES, then CLAUDE.local.md, name the library.
        """;

    public static async Task<int> Run(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            Console.WriteLine(Usage);
            return args.Length == 0 ? 2 : 0;
        }

        var options = Options.Parse(args.AsSpan(1));
        try
        {
            switch (args[0])
            {
                case "library":
                    Console.WriteLine(Library.Resolve(options.Get("library")));
                    return 0;
                case "search":
                    return await Gather.Search(options);
                case "fetch":
                    return await Gather.Fetch(options);
                case "scaffold":
                    return Scaffold.Write(options);
                default:
                    Console.Error.WriteLine($"Unknown command '{args[0]}'.\n{Usage}");
                    return 2;
            }
        }
        catch (InvalidOperationException e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}

/// <summary>Options as <c>--name value</c> pairs (repeatable) plus positional values.</summary>
internal sealed class Options
{
    private readonly Dictionary<string, List<string>> named = [];

    public List<string> Positional { get; } = [];

    public static Options Parse(ReadOnlySpan<string> args)
    {
        var options = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal))
            {
                var name = args[i][2..];
                var value = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : "true";
                if (!options.named.TryGetValue(name, out var list))
                {
                    options.named[name] = list = [];
                }

                list.Add(value);
            }
            else
            {
                options.Positional.Add(args[i]);
            }
        }

        return options;
    }

    public string? Get(string name) => named.TryGetValue(name, out var list) ? list[^1] : null;

    public IReadOnlyList<string> All(string name) => named.TryGetValue(name, out var list) ? list : [];

    public string Require(string name) => Get(name) ?? throw new InvalidOperationException($"--{name} is required.");

    public int Int(string name, int fallback) => Get(name) is { } v ? int.Parse(v, CultureInfo.InvariantCulture) : fallback;

    public bool Flag(string name) => Get(name) is "true";
}

/// <summary>Finds the reference library folder without ever writing its path into the repository.</summary>
internal static partial class Library
{
    public static string Resolve(string? argument)
    {
        if (!string.IsNullOrWhiteSpace(argument))
        {
            return Existing(argument, "--library");
        }

        if (Environment.GetEnvironmentVariable("CAELITHAS_REFERENCES") is { Length: > 0 } fromEnvironment)
        {
            return Existing(fromEnvironment, "CAELITHAS_REFERENCES");
        }

        foreach (var root in RepositoryRoots())
        {
            var notes = Path.Combine(root, "CLAUDE.local.md");
            if (!File.Exists(notes))
            {
                continue;
            }

            foreach (var line in File.ReadLines(notes))
            {
                if (!line.Contains("reference", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (Match match in BacktickedPath().Matches(line))
                {
                    var path = match.Groups[1].Value.TrimEnd('\\', '/');
                    if (Directory.Exists(path))
                    {
                        return path;
                    }
                }
            }
        }

        throw new InvalidOperationException(
            "No reference library found. Pass --library <dir>, set CAELITHAS_REFERENCES, or name the folder in " +
            "CLAUDE.local.md (a line about the reference library with the path in backticks).");
    }

    /// <summary>This checkout's root, then the main checkout's (CLAUDE.local.md is git-ignored, so worktrees lack it).</summary>
    public static IEnumerable<string> RepositoryRoots()
    {
        var output = Git("rev-parse --path-format=absolute --show-toplevel --git-common-dir");
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length >= 1)
        {
            yield return lines[0];
        }

        if (lines.Length >= 2 && Path.GetDirectoryName(lines[1].TrimEnd('/', '\\')) is { } main)
        {
            yield return main;
        }

        yield return Directory.GetCurrentDirectory();
    }

    public static string Git(string arguments)
    {
        try
        {
            using var git = Process.Start(new ProcessStartInfo("git", arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            if (git is null)
            {
                return "";
            }

            var output = git.StandardOutput.ReadToEnd();
            git.WaitForExit();
            return git.ExitCode == 0 ? output : "";
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "";
        }
    }

    private static string Existing(string path, string source) =>
        Directory.Exists(path) ? Path.GetFullPath(path) : throw new InvalidOperationException($"{source} names '{path}', which does not exist.");

    [GeneratedRegex(@"`((?:[A-Za-z]:[\\/]|/)[^`<>]+)`")]
    private static partial Regex BacktickedPath();
}

/// <summary>One CC0 or public-domain photograph as its own file page describes it.</summary>
internal sealed record Photo(
    string Title, string PageUrl, string DownloadUrl, string Author, string Licence, string Description,
    long Bytes, int Width, int Height, string Mime, string? Restrictions, bool Scaled = false);

internal static partial class Gather
{
    // Wikimedia asks tools for a descriptive User-Agent. This one names the tool only: no person, project or email.
    // REFERENCE_SET_USER_AGENT overrides it, for example to add contact details you are willing to share.
    private static readonly string UserAgent = Environment.GetEnvironmentVariable("REFERENCE_SET_USER_AGENT")
        is { Length: > 0 } custom ? custom : "reference-set-gatherer/1.0 (.NET; collects CC0 and public-domain photographs)";

    private const string CommonsApi = "https://commons.wikimedia.org/w/api.php";
    private static readonly TimeSpan Spacing = TimeSpan.FromSeconds(1.5);
    private static readonly HttpClient Http = CreateClient();
    private static DateTime lastRequest = DateTime.MinValue;

    public static async Task<int> Search(Options options)
    {
        var limit = options.Int("limit", 30);
        var thumbs = options.Get("thumbs");
        var photos = options.Flag("openverse")
            ? await SearchOpenverse(options.Require("query"), limit)
            : await SearchCommons(SearchText(options), limit, thumbs is null ? 0 : 330);

        if (thumbs is not null)
        {
            Directory.CreateDirectory(thumbs);
        }

        var index = new StringBuilder();
        for (var i = 0; i < photos.Count; i++)
        {
            var p = photos[i];
            var line = string.Create(CultureInfo.InvariantCulture,
                $"{i + 1,2}. {p.Title} | {p.Licence} | {p.Author} | {p.Width}x{p.Height}, {p.Bytes / 1e6:0.0} MB | {Shorten(p.Description, 110)}");
            Console.WriteLine(line);
            index.AppendLine(line);
            if (thumbs is not null && p.DownloadUrl.Length > 0)
            {
                var file = Path.Combine(thumbs, string.Create(CultureInfo.InvariantCulture, $"{i + 1:00}{Extension(p.DownloadUrl, p.Mime)}"));
                await Download(p.DownloadUrl, file, 5_000_000);
            }
        }

        if (thumbs is not null)
        {
            await File.WriteAllTextAsync(Path.Combine(thumbs, "candidates.txt"), index.ToString());
            Console.WriteLine($"Thumbnails in {thumbs}. Review them at once: dotnet run sheet.cs -- grid --dir \"{thumbs}\" --out <png>");
        }

        Console.WriteLine($"{photos.Count} CC0 or public-domain candidates.");
        return 0;
    }

    public static async Task<int> Fetch(Options options)
    {
        var library = Library.Resolve(options.Get("library"));
        var subjectPath = options.Require("subject").Replace('\\', '/').Trim('/');
        var what = Slug(options.Require("what"));
        var width = options.Int("width", 1920);
        var maxBytes = options.Int("max-mb", 15) * 1_000_000L;
        var folder = Path.Combine(library, subjectPath);
        Directory.CreateDirectory(folder);
        var subject = Slug(subjectPath[(subjectPath.LastIndexOf('/') + 1)..]);
        var sources = Path.Combine(folder, "sources.md");
        var listed = File.Exists(sources) ? await File.ReadAllTextAsync(sources) : "";
        var added = 0;

        foreach (var entry in options.Positional)
        {
            var split = entry.Split("::", 2, StringSplitOptions.TrimEntries);
            var title = split[0].StartsWith("File:", StringComparison.OrdinalIgnoreCase) ? split[0] : "File:" + split[0];
            var shows = split.Length > 1 ? split[1] : "";
            var photo = await Describe(title, width);
            if (photo is null)
            {
                Console.Error.WriteLine($"skip {title}: not found, or not a photograph file.");
                continue;
            }

            if (Refusal(photo, maxBytes) is { } reason)
            {
                Console.Error.WriteLine($"skip {title}: {reason}");
                continue;
            }

            if (listed.Contains(photo.PageUrl, StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"skip {title}: already in sources.md.");
                continue;
            }

            var stem = $"{subject}_{what}_{Slug(photo.Author)}";
            var extension = Extension(photo.DownloadUrl, photo.Mime);
            var name = stem + extension;
            for (var n = 2; File.Exists(Path.Combine(folder, name)); n++)
            {
                name = string.Create(CultureInfo.InvariantCulture, $"{stem}-{n}{extension}");
            }

            await Download(photo.DownloadUrl, Path.Combine(folder, name), maxBytes);
            var row = string.Create(CultureInfo.InvariantCulture,
                $"| {name} | {Cell(shows.Length > 0 ? shows : Shorten(photo.Description, 120))} | {Cell(photo.Author)} | {photo.Licence} | {photo.PageUrl} | {DateTime.UtcNow:yyyy-MM-dd} |");
            if (!File.Exists(sources))
            {
                await File.WriteAllTextAsync(sources,
                    $"# {subject}: reference photographs\n\nEach is CC0 or public domain as its own file page states. Never commit these photographs.\n\n" +
                    "| File | Shows | Author | Licence | Source | Fetched |\n| --- | --- | --- | --- | --- | --- |\n");
            }

            await File.AppendAllTextAsync(sources, row + "\n");
            listed += photo.PageUrl;
            added++;
            Console.WriteLine($"got {name} ({photo.Licence}, {photo.Author})");
        }

        Console.WriteLine($"{added} added to {subjectPath}/.");
        return added == 0 && options.Positional.Count > 0 ? 1 : 0;
    }

    /// <summary>Why a photograph is not taken, or null when it is CC0 or public domain, unrestricted and small enough.</summary>
    private static string? Refusal(Photo photo, long maxBytes)
    {
        if (!IsFree(photo.Licence))
        {
            return $"licence is '{photo.Licence}', not CC0 or public domain.";
        }

        if (!string.IsNullOrWhiteSpace(photo.Restrictions))
        {
            return $"restrictions '{photo.Restrictions}' (personality, trademark or similar).";
        }

        if (photo.Mime is not ("image/jpeg" or "image/png" or "image/webp" or "image/tiff"))
        {
            return $"'{photo.Mime}' is not a photograph format.";
        }

        return !photo.Scaled && photo.Bytes > maxBytes
            ? string.Create(CultureInfo.InvariantCulture, $"{photo.Bytes / 1e6:0.0} MB is over the cap.")
            : null;
    }

    private static bool IsFree(string licence) =>
        licence.StartsWith("CC0", StringComparison.OrdinalIgnoreCase) ||
        licence.StartsWith("Public domain", StringComparison.OrdinalIgnoreCase) ||
        licence.Equals("pd", StringComparison.OrdinalIgnoreCase) ||
        licence.Equals("pdm", StringComparison.OrdinalIgnoreCase);

    private static string SearchText(Options options) =>
        options.Get("category") is { } category
            ? $"incategory:\"{category.Replace("Category:", "", StringComparison.OrdinalIgnoreCase)}\" filetype:bitmap"
            : options.Require("query") + " filetype:bitmap";

    private static async Task<List<Photo>> SearchCommons(string search, int limit, int thumbWidth)
    {
        var found = new List<Photo>();
        string? offset = null;
        for (var page = 0; page < 10 && found.Count < limit; page++)
        {
            var query = $"action=query&format=json&formatversion=2&maxlag=5&generator=search&gsrnamespace=6&gsrlimit=50" +
                        $"&gsrsearch={Uri.EscapeDataString(search)}{(offset is null ? "" : "&gsroffset=" + offset)}" + ImageInfo(thumbWidth);
            var json = await Api(query);
            foreach (var node in json["query"]?["pages"]?.AsArray() ?? [])
            {
                if (node is not null && Parse(node, thumbWidth) is { } photo && Refusal(photo, long.MaxValue) is null)
                {
                    found.Add(photo);
                }
            }

            offset = json["continue"]?["gsroffset"]?.ToString();
            if (offset is null)
            {
                break;
            }
        }

        return found.Count > limit ? found[..limit] : found;
    }

    private static async Task<Photo?> Describe(string title, int width)
    {
        var json = await Api($"action=query&format=json&formatversion=2&maxlag=5&titles={Uri.EscapeDataString(title)}" + ImageInfo(width));
        var page = json["query"]?["pages"]?.AsArray().FirstOrDefault();
        return page is null ? null : Parse(page, width);
    }

    private static string ImageInfo(int width) =>
        "&prop=imageinfo&iiprop=url|size|mime|extmetadata" +
        "&iiextmetadatafilter=LicenseShortName|License|Artist|ImageDescription|ObjectName|Restrictions" +
        (width > 0 ? string.Create(CultureInfo.InvariantCulture, $"&iiurlwidth={width}") : "");

    private static Photo? Parse(JsonNode page, int width)
    {
        if (page["imageinfo"]?.AsArray().FirstOrDefault() is not JsonObject info)
        {
            return null;
        }

        // extmetadata is an empty JSON array, not an object, when a file has none.
        var meta = info["extmetadata"] as JsonObject;
        string Meta(string key) => meta?[key]?["value"]?.ToString() ?? "";
        var original = info["url"]?.ToString() ?? "";
        var thumb = info["thumburl"]?.ToString();
        var originalWidth = info["width"]?.GetValue<int>() ?? 0;
        var useThumb = width > 0 && thumb is not null && originalWidth > width;
        var licence = Meta("LicenseShortName") is { Length: > 0 } shortName ? shortName : Meta("License");
        var description = Meta("ImageDescription") is { Length: > 0 } d ? d : Meta("ObjectName");
        return new Photo(
            Title: page["title"]?.ToString() ?? "",
            PageUrl: info["descriptionurl"]?.ToString() ?? "",
            DownloadUrl: useThumb ? thumb! : original,
            Author: TalkLink().Replace(Plain(Meta("Artist")), "").Trim() is { Length: > 0 } artist ? artist : "unknown",
            Licence: Plain(licence),
            Description: Plain(description),
            Bytes: info["size"]?.GetValue<long>() ?? 0,
            Width: useThumb ? info["thumbwidth"]?.GetValue<int>() ?? width : originalWidth,
            Height: useThumb ? info["thumbheight"]?.GetValue<int>() ?? 0 : info["height"]?.GetValue<int>() ?? 0,
            Mime: info["mime"]?.ToString() ?? "",
            Restrictions: Plain(Meta("Restrictions")),
            Scaled: useThumb);
    }

    private static async Task<List<Photo>> SearchOpenverse(string query, int limit)
    {
        // Openverse's licence is its own reading of the source site: check the landing page before you rely on it.
        var url = string.Create(CultureInfo.InvariantCulture,
            $"https://api.openverse.org/v1/images/?q={Uri.EscapeDataString(query)}&license=cc0,pdm&category=photograph&page_size={Math.Min(limit, 20)}");
        var json = await Get(url);
        var found = new List<Photo>();
        foreach (var r in json["results"]?.AsArray() ?? [])
        {
            if (r is null)
            {
                continue;
            }

            var licence = r["license"]?.ToString() switch { "cc0" => "CC0", "pdm" => "Public domain mark", var other => other ?? "" };
            found.Add(new Photo(
                Title: r["title"]?.ToString() ?? "", PageUrl: r["foreign_landing_url"]?.ToString() ?? "",
                DownloadUrl: r["thumbnail"]?.ToString() ?? "", Author: r["creator"]?.ToString() ?? "unknown",
                Licence: licence, Description: r["source"]?.ToString() ?? "",
                Bytes: r["filesize"]?.GetValue<long?>() ?? 0, Width: r["width"]?.GetValue<int?>() ?? 0,
                Height: r["height"]?.GetValue<int?>() ?? 0, Mime: "image/jpeg", Restrictions: null));
        }

        Console.WriteLine("Openverse: verify each licence on its landing page; fetch only Commons files with 'fetch'.");
        return found;
    }

    private static Task<JsonNode> Api(string query) => Get($"{CommonsApi}?{query}");

    private static async Task<JsonNode> Get(string url)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var response = await Send(url);
            var text = await response.Content.ReadAsStringAsync();
            var json = JsonNode.Parse(text) ?? throw new InvalidOperationException($"Empty answer from {url}.");
            if (json["error"] is not { } error)
            {
                return json;
            }

            // maxlag, rate limits and a busy search cluster are temporary: back off and ask again.
            var code = error["code"]?.ToString() ?? "";
            var info = error["info"]?.ToString() ?? error.ToJsonString();
            var temporary = code is "maxlag" or "ratelimited" || info.Contains("too busy", StringComparison.OrdinalIgnoreCase);
            if (!temporary || attempt >= 5)
            {
                throw new InvalidOperationException($"API error: {info}");
            }

            Console.Error.WriteLine($"API busy ({code}); waiting {15 * (attempt + 1)} s.");
            await Task.Delay(TimeSpan.FromSeconds(15 * (attempt + 1)));
        }
    }

    private static async Task Download(string url, string path, long maxBytes)
    {
        using var response = await Send(url);
        if (response.Content.Headers.ContentLength > maxBytes)
        {
            throw new InvalidOperationException($"{url} is over the {maxBytes / 1_000_000} MB cap.");
        }

        var bytes = await response.Content.ReadAsByteArrayAsync();
        if (bytes.Length > maxBytes)
        {
            throw new InvalidOperationException($"{url} is over the {maxBytes / 1_000_000} MB cap.");
        }

        await File.WriteAllBytesAsync(path, bytes);
    }

    /// <summary>One request at a time, spaced out, retrying on 429 and 5xx as Retry-After says.</summary>
    private static async Task<HttpResponseMessage> Send(string url)
    {
        for (var attempt = 0; ; attempt++)
        {
            var wait = lastRequest + Spacing - DateTime.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait);
            }

            lastRequest = DateTime.UtcNow;
            var response = await Http.GetAsync(url);
            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            var retryable = response.StatusCode is HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError;
            if (!retryable || attempt >= 5)
            {
                var status = response.StatusCode;
                response.Dispose();
                throw new InvalidOperationException($"HTTP {(int)status} for {url}.");
            }

            var delay = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(10 * (attempt + 1));
            Console.Error.WriteLine($"HTTP {(int)response.StatusCode}; waiting {delay.TotalSeconds:0} s.");
            response.Dispose();
            await Task.Delay(delay);
        }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        return client;
    }

    private static string Extension(string url, string mime)
    {
        var extension = Path.GetExtension(new Uri(url).AbsolutePath).ToLowerInvariant();
        return extension is ".jpg" or ".jpeg" or ".png" or ".webp" ? (extension == ".jpeg" ? ".jpg" : extension)
            : mime switch { "image/png" => ".png", "image/webp" => ".webp", _ => ".jpg" };
    }

    /// <summary>Text of an extmetadata value, which is HTML.</summary>
    private static string Plain(string html) =>
        Spaces().Replace(WebUtility.HtmlDecode(Tags().Replace(html, " ")), " ").Trim();

    private static string Slug(string text)
    {
        var builder = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                builder.Append(c);
            }
        }

        return builder.Length == 0 ? "unknown" : builder.ToString(0, Math.Min(builder.Length, 24));
    }

    private static string Cell(string text) => text.Replace("|", "/", StringComparison.Ordinal).Replace('\n', ' ');

    private static string Shorten(string text, int length) => text.Length <= length ? text : string.Concat(text.AsSpan(0, length - 1), "…");

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>The "(talk)" link Commons signatures often carry after a user name.</summary>
    [GeneratedRegex(@"\(\s*talk\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex TalkLink();
}

/// <summary>The "Reference Set" section of a research write-up, from the subjects' sources.md files.</summary>
internal static class Scaffold
{
    public static int Write(Options options)
    {
        var library = Library.Resolve(options.Get("library"));
        var slice = options.Require("slice");
        var subjects = options.All("subject").Select(s => s.Replace('\\', '/').Trim('/')).ToList();
        if (subjects.Count == 0)
        {
            throw new InvalidOperationException("--subject <area>/<subject> is required, once per subject.");
        }

        var what = options.Get("what")?.ToLowerInvariant();
        var names = subjects.Select(s => s[(s.LastIndexOf('/') + 1)..]).ToList();
        var output = new StringBuilder();
        output.AppendLine("## Reference Set").AppendLine();
        output.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"{slice}'s photographs are in the reference library under {string.Join(", ", subjects.Select(s => $"`{s}/`"))}, outside the repository: `CLAUDE.local.md` names the folder. Each is CC0 or public domain as its own file page states. No photograph is committed."));
        output.AppendLine().AppendLine("### Photographs").AppendLine();
        output.AppendLine("| Subject | Shows | Source | Author | Licence |").AppendLine("| --- | --- | --- | --- | --- |");
        var count = 0;
        for (var i = 0; i < subjects.Count; i++)
        {
            var sources = Path.Combine(library, subjects[i], "sources.md");
            if (!File.Exists(sources))
            {
                Console.Error.WriteLine($"warning: {subjects[i]}/sources.md is missing; run fetch first.");
                continue;
            }

            foreach (var line in File.ReadLines(sources))
            {
                var cells = line.Split('|', StringSplitOptions.TrimEntries);
                if (cells.Length < 7 || !cells[5].StartsWith("http", StringComparison.Ordinal) ||
                    what is not null && !cells[1].Contains($"_{what}", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var file = Uri.UnescapeDataString(cells[5][(cells[5].LastIndexOf('/') + 1)..]).Replace("File:", "", StringComparison.Ordinal);
                output.AppendLine(CultureInfo.InvariantCulture, $"| {names[i]} | {cells[2]} | [{file}]({cells[5]}) | {cells[3]} | {cells[4]} |");
                count++;
            }
        }

        var stats = options.All("stat");
        var header = "| Statistic | " + string.Join(" | ", names) + " | Generated today |";
        var rule = "| --- | " + string.Join(" | ", names.Select(_ => "---")) + " | --- |";
        output.AppendLine().AppendLine("### Measured numbers").AppendLine();
        output.AppendLine("Primary sources only (floras, standards, surveys); tag each value [V], [S], [M], [calc] or [A] with its source.").AppendLine();
        output.AppendLine(header).AppendLine(rule);
        foreach (var stat in stats.Count > 0 ? stats : ["<statistic>"])
        {
            output.AppendLine("| " + stat + " | " + string.Join(" | ", names.Select(_ => "<value> [V] <source>")) + " | <value> [calc] |");
        }

        output.AppendLine().AppendLine("### Targets").AppendLine();
        output.AppendLine("What the Recipe must hit. Each row names the test or Preview statistic that checks it.").AppendLine();
        output.AppendLine("| Target | Subject | Value | Tolerance | Checked by |").AppendLine("| --- | --- | --- | --- | --- |");
        foreach (var stat in stats.Count > 0 ? stats : ["<statistic>"])
        {
            foreach (var name in names)
            {
                output.AppendLine(CultureInfo.InvariantCulture, $"| {stat} | {name} | <value> | <±> | `<test>` or Preview statistic `<name>` |");
            }
        }

        Console.Write(output.ToString());
        Console.Error.WriteLine($"{count} photographs listed.");
        return 0;
    }
}
