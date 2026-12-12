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
    string Path, string Sha256, string Importer, int ImporterVersion, string Settings, string Key, IReadOnlyList<CookLockOutput> Outputs);

/// <summary>One cooked Asset in the <see cref="CookLock"/>.</summary>
/// <param name="Name">Its name in the Pack.</param>
/// <param name="Compression">How the Pack stores it.</param>
/// <param name="Length">Its length in bytes, uncompressed.</param>
/// <param name="Hash">Its Pack entry hash: 128 bits of its SHA-256, 32 hex digits.</param>
internal sealed record CookLockOutput(string Name, string Compression, long Length, string Hash);

/// <summary>The fields of a <c>provenance.json</c> that Cook reads.</summary>
internal sealed record ProvenanceFile(IReadOnlyList<ProvenanceFileEntry> Files);

/// <summary>One Provenance entry: Cook needs only its path and kind.</summary>
internal sealed record ProvenanceFileEntry(string Path, string? Kind);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    NewLine = "\n",
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(CookLock))]
[JsonSerializable(typeof(ProvenanceFile))]
internal sealed partial class CookJson : JsonSerializerContext;

/// <summary>Reads source files and the SHA-256 of their content, from the bytes or from a Git LFS pointer.</summary>
internal static class SourceFiles
{
    private const string LfsHeader = "version https://git-lfs.github.com/spec/v1";
    private const string LfsOid = "oid sha256:";

    /// <summary>
    /// The SHA-256 of a source's content as 64 lower-case hex digits. For a Git LFS pointer it is the pointer's oid, the
    /// SHA-256 of the content it stands for, and <paramref name="content"/> is null.
    /// </summary>
    public static string Sha256(string path, out byte[]? content)
    {
        var bytes = File.ReadAllBytes(path);
        if (LfsPointerOid(bytes) is { } oid)
        {
            content = null;
            return oid;
        }

        content = bytes;
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    private static string? LfsPointerOid(byte[] bytes)
    {
        // The Git LFS spec caps a pointer at 1024 bytes and starts it with the version line.
        if (bytes.Length > 1024 || !bytes.AsSpan().StartsWith(Encoding.ASCII.GetBytes(LfsHeader)))
        {
            return null;
        }

        foreach (var line in Encoding.ASCII.GetString(bytes).Split('\n'))
        {
            var oid = line.TrimEnd('\r');
            if (oid.StartsWith(LfsOid, StringComparison.Ordinal) && oid.Length == LfsOid.Length + 64)
            {
                return oid[LfsOid.Length..].ToLowerInvariant();
            }
        }

        return null;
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
