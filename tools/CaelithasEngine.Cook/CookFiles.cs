using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CaelithasEngine.Cook;

/// <summary>
/// <c>cook.lock.json</c>, committed beside the sources: what each source was cooked from and into. <c>Cook --check</c>
/// compares it with the sources, so it works on a checkout that holds only Git LFS pointers.
/// </summary>
internal sealed record CookLock
{
    /// <summary>The lock's file name, in the source folder's root.</summary>
    public const string FileName = "cook.lock.json";

    /// <summary>Bump when the lock's fields change.</summary>
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    public IReadOnlyList<CookLockSource> Sources { get; init; } = [];
}

/// <summary>One source in the <see cref="CookLock"/>.</summary>
/// <param name="Path">Its Asset name in the source folder.</param>
/// <param name="Sha256">The SHA-256 of its content, 64 hex digits, as Provenance and a Git LFS pointer record it.</param>
/// <param name="Importer">The importer's id.</param>
/// <param name="ImporterVersion">The importer's version.</param>
/// <param name="Settings">The importer's settings for this source.</param>
/// <param name="Key">The Asset Cache key of its import, 32 hex digits.</param>
/// <param name="Outputs">What it cooked into.</param>
internal sealed record CookLockSource(
    string Path, string Sha256, string Importer, int ImporterVersion, string Settings, string Key, IReadOnlyList<CookLockOutput> Outputs)
{
    /// <summary>The other sources its import read, such as a <c>.gltf</c>'s <c>.bin</c>; left out when none.</summary>
    /// <remarks><c>--check</c> uses them for a source it has only as a Git LFS pointer, whose content it can't parse.</remarks>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Dependencies { get; init; }

    /// <summary>The options its import gives other sources, by their path, such as a model's normal map; left out when none.</summary>
    /// <remarks><c>--check</c> uses them as it does <see cref="Dependencies"/>.</remarks>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string>? Options { get; init; }
}

/// <summary>One cooked Asset in the <see cref="CookLock"/>.</summary>
/// <param name="Name">Its name in the Pack.</param>
/// <param name="Compression">How the Pack stores it.</param>
/// <param name="Length">Its length in bytes, uncompressed.</param>
/// <param name="Hash">Its Pack entry hash: 128 bits of its SHA-256, 32 hex digits.</param>
/// <param name="Info">What its importer reports about it, such as a texture's format and size or a sound's channel layout and length; left out when none.</param>
internal sealed record CookLockOutput(
    string Name, string Compression, long Length, string Hash, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Info = null);

/// <summary>The fields of a <c>provenance.json</c> that Cook reads.</summary>
internal sealed record ProvenanceFile(IReadOnlyList<ProvenanceFileEntry> Files);

/// <summary>One Provenance entry: Cook needs its path and kind, and that it names a licence.</summary>
internal sealed record ProvenanceFileEntry(string Path, string? Kind = null, string? Licence = null);

/// <summary>
/// <c>cook.settings.json</c>, beside the sources: an importer option per source path, such as <c>normal</c> for a
/// texture whose name doesn't say it is a normal map.
/// </summary>
internal sealed record CookSettingsFile(IReadOnlyDictionary<string, string>? Options = null)
{
    public const string FileName = "cook.settings.json";
}

[JsonSourceGenerationOptions(
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    NewLine = "\n",
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(CookLock))]
[JsonSerializable(typeof(ProvenanceFile))]
[JsonSerializable(typeof(CookSettingsFile))]
internal sealed partial class CookJson : JsonSerializerContext;

/// <summary>A source as read: its SHA-256 and content, or for a Git LFS pointer the SHA-256 alone, or a problem.</summary>
internal sealed record SourceRead(string? Sha256, byte[]? Content, string? Problem);

/// <summary>Reads source files and the SHA-256 of their content, from the bytes or from a Git LFS pointer.</summary>
internal static class SourceFiles
{
    private const string LfsHeader = "version https://git-lfs.github.com/spec/v1";
    private const string LfsOid = "oid sha256:";
    private const int MaxPointerLength = 1024;

    /// <summary>
    /// Reads a source: its content and the SHA-256 of it as 64 lower-case hex digits. For a Git LFS pointer the SHA-256
    /// is the pointer's oid, the SHA-256 of the content it stands for, and the content is null. A file that starts like
    /// a pointer but breaks the pointer format gives a problem instead.
    /// </summary>
    public static SourceRead Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length > MaxPointerLength || !bytes.AsSpan().StartsWith("version https://git-lfs"u8))
        {
            return new SourceRead(Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes, null);
        }

        return TryReadPointer(Encoding.ASCII.GetString(bytes), out var oid)
            ? new SourceRead(oid, null, null)
            : new SourceRead(null, null, "a damaged Git LFS pointer: it needs the spec/v1 version line, then 'oid sha256:' and 64 lower-case hex digits, then 'size' and a length, each ending in a line feed");
    }

    // The Git LFS pointer format (docs/spec.md in git-lfs): the version line first, then keys in order, each line
    // ending in '\n'. Cook needs the oid and requires the size; other keys (extensions) are allowed.
    private static bool TryReadPointer(string text, out string oid)
    {
        oid = "";
        if (!text.EndsWith('\n'))
        {
            return false;
        }

        var lines = text[..^1].Split('\n');
        if (lines[0] != LfsHeader)
        {
            return false;
        }

        var size = false;
        foreach (var line in lines.AsSpan(1))
        {
            if (line.StartsWith(LfsOid, StringComparison.Ordinal))
            {
                var hex = line[LfsOid.Length..];
                if (oid.Length > 0 || hex.Length != 64 || !hex.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')))
                {
                    return false;
                }

                oid = hex;
            }
            else if (line.StartsWith("size ", StringComparison.Ordinal))
            {
                var digits = line[5..];
                if (size || digits.Length is 0 or > 19 || !digits.All(char.IsAsciiDigit))
                {
                    return false;
                }

                size = true;
            }
            else if (!line.Contains(' ', StringComparison.Ordinal))
            {
                return false;
            }
        }

        return oid.Length > 0 && size;
    }

    public static T? ReadJson<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(path), type);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{path} is not valid: {exception.Message}", exception);
        }
    }
}
