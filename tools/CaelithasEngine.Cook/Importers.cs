using CaelithasEngine.Cook.Gltf;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Cook;

/// <summary>Turns one source file into the cooked Assets a Pack holds, such as a PNG into a KTX2 texture.</summary>
/// <remarks>
/// <para>
/// An importer registers in an <see cref="ImporterSet"/> by its <see cref="Id"/> and claims file extensions. Its output
/// is cached in the Asset Cache under a key of its id, its <see cref="Version"/>, the source's Asset name, its
/// <see cref="Settings"/> for that source and the SHA-256 of the source's content, so it must depend on nothing else.
/// </para>
/// <para>
/// Bump <see cref="Version"/> in the same change as anything that changes the output for the same input: every source
/// it imports then misses the cache, and <c>Cook --check</c> reports the committed <c>cook.lock.json</c> stale until the
/// sources are cooked again. The output must be the same bytes on every machine and OS.
/// </para>
/// </remarks>
public interface IImporter
{
    /// <summary>A short, stable name: lower-case letters, digits and <c>-</c>, such as <c>texture</c>.</summary>
    string Id { get; }

    /// <summary>The output version; bump it whenever the output changes for the same input.</summary>
    int Version { get; }

    /// <summary>The source extensions it imports, lower case with the dot, such as <c>.png</c>.</summary>
    IReadOnlyList<string> Extensions { get; }

    /// <summary>Everything besides the source's name and content that decides the output for it, as text.</summary>
    /// <remarks>Such as <c>bc7 srgb</c> for a colour texture. It enters the key, so a change in it imports the source again.</remarks>
    string Settings(AssetName source);

    /// <summary>The other sources this one's import reads, such as a <c>.gltf</c>'s <c>.bin</c>; none by default.</summary>
    /// <remarks>
    /// Their names and the SHA-256 of their content enter the key, and <c>Cook</c> hands their bytes to
    /// <see cref="Import"/> in <see cref="ImportSource.Dependencies"/>. <see cref="ImportSource.Dependencies"/> is empty here.
    /// </remarks>
    /// <exception cref="InvalidDataException">The source is too damaged to tell.</exception>
    IReadOnlyList<AssetName> FindDependencies(ImportSource source) => [];

    /// <summary>Imports one source, adding each cooked Asset to <paramref name="output"/>.</summary>
    /// <exception cref="InvalidDataException">The source is damaged or unsupported; the message says why.</exception>
    void Import(ImportSource source, ImportOutput output);
}

/// <summary>A source file an <see cref="IImporter"/> reads.</summary>
/// <param name="Name">Its Asset name: its path inside the source folder, such as <c>props/barrel.glb</c>.</param>
/// <param name="Content">Its bytes.</param>
public sealed record ImportSource(AssetName Name, ReadOnlyMemory<byte> Content)
{
    /// <summary>The content of each source <see cref="IImporter.FindDependencies"/> named.</summary>
    public IReadOnlyDictionary<AssetName, ReadOnlyMemory<byte>> Dependencies { get; init; } = new Dictionary<AssetName, ReadOnlyMemory<byte>>();
}

/// <summary>Collects what an <see cref="IImporter"/> cooks from one source.</summary>
public sealed class ImportOutput
{
    private readonly List<CookedAsset> _assets = [];

    internal IReadOnlyList<CookedAsset> Assets => _assets;

    /// <summary>Adds a cooked Asset to the Pack.</summary>
    /// <param name="name">Its name in the Pack. Usually the source's name, or that name with another extension.</param>
    /// <param name="content">Its bytes.</param>
    /// <param name="compression">Store what is compressed already, such as KTX2 and Ogg; use Zstandard for the rest.</param>
    /// <exception cref="ArgumentException">The name was added already.</exception>
    public void Add(AssetName name, ReadOnlySpan<byte> content, PackCompression compression)
    {
        ArgumentException.ThrowIfNullOrEmpty(name.Value, nameof(name));
        if (_assets.Exists(asset => asset.Name == name))
        {
            throw new ArgumentException($"'{name}' was added already; each cooked Asset name appears once.", nameof(name));
        }

        _assets.Add(new CookedAsset(name, content.ToArray(), compression));
    }
}

/// <summary>One Asset an importer cooked.</summary>
internal sealed record CookedAsset(AssetName Name, byte[] Content, PackCompression Compression);

/// <summary>The importers <c>Cook</c> uses, each found by the extension of a source.</summary>
public sealed class ImporterSet
{
    private readonly Dictionary<string, IImporter> _byExtension = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);

    /// <summary>The set <c>Cook</c> runs with: <see cref="GltfImporter"/>, and <see cref="CopyImporter"/> for the rest.</summary>
    /// <remarks>Slice 9 adds the texture and Ogg importers here and takes their extensions from the copy importer.</remarks>
    public static ImporterSet CreateDefault() => new ImporterSet().Add(new GltfImporter()).Add(new CopyImporter());

    /// <summary>Registers an importer for its extensions.</summary>
    /// <exception cref="ArgumentException">Its id or one of its extensions is taken, or its id breaks the naming rules.</exception>
    public ImporterSet Add(IImporter importer)
    {
        ArgumentNullException.ThrowIfNull(importer);
        using (new AssetCacheKeyBuilder(AssetCacheSection.Imported, importer.Id, importer.Version))
        {
            // Checks the id against the Asset Cache's producer rules.
        }

        if (!_ids.Add(importer.Id))
        {
            throw new ArgumentException($"An importer named '{importer.Id}' is registered already.", nameof(importer));
        }

        foreach (var extension in importer.Extensions)
        {
            if (!_byExtension.TryAdd(extension, importer))
            {
                throw new ArgumentException(
                    $"'{importer.Id}' claims {extension}, which '{_byExtension[extension].Id}' imports already.", nameof(importer));
            }
        }

        return this;
    }

    /// <summary>Finds the importer for a source by its extension.</summary>
    public bool TryFind(AssetName source, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IImporter? importer)
    {
        var name = source.Value;
        var dot = name.LastIndexOf('.');
        importer = null;
        return dot > name.LastIndexOf('/') && _byExtension.TryGetValue(name[dot..], out importer);
    }
}

/// <summary>Puts a source in the Pack unchanged: stored if it is compressed already, otherwise as Zstandard.</summary>
/// <remarks>
/// The importer for every source type until a real importer claims its extension: slice 9's texture importer takes
/// <c>.png</c> and <c>.jpg</c>; <see cref="GltfImporter"/> took <c>.glb</c>, <c>.gltf</c> and <c>.bin</c>.
/// </remarks>
public sealed class CopyImporter : IImporter
{
    private static readonly string[] Stored = [".png", ".jpg", ".jpeg", ".ogg", ".ktx2"];
    private static readonly string[] Compressed = [".json", ".wav", ".ttf", ".otf"];

    /// <inheritdoc/>
    public string Id => "copy";

    /// <inheritdoc/>
    public int Version => 1;

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; } = [.. Stored, .. Compressed];

    /// <inheritdoc/>
    public string Settings(AssetName source) => CompressionOf(source) == PackCompression.Stored ? "stored" : "zstandard";

    /// <inheritdoc/>
    public void Import(ImportSource source, ImportOutput output)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(output);
        output.Add(source.Name, source.Content.Span, CompressionOf(source.Name));
    }

    private static PackCompression CompressionOf(AssetName source) =>
        Array.Exists(Stored, extension => source.Value.EndsWith(extension, StringComparison.Ordinal))
            ? PackCompression.Stored
            : PackCompression.Zstandard;
}
