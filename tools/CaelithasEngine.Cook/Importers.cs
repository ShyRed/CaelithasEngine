using CaelithasEngine.Cook.Audio;
using CaelithasEngine.Cook.Clips;
using CaelithasEngine.Cook.Gltf;
using CaelithasEngine.Cook.Textures;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Cook;

/// <summary>Turns one source file into the cooked Assets a Pack holds, such as a PNG into a KTX2 texture.</summary>
/// <remarks>
/// <para>
/// An importer registers in an <see cref="ImporterSet"/> by its <see cref="Id"/> and claims file extensions. Its output
/// is cached in the Asset Cache under a key of its id, its <see cref="Version"/>, the source's Asset name, its
/// <see cref="Settings(AssetName)"/> for that source and the SHA-256 of the source's content, so it must depend on nothing else.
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

    /// <summary>The settings for a source given an option for it in the source folder's <c>cook.settings.json</c>.</summary>
    /// <remarks>
    /// Such as <c>normal</c> for a texture whose name doesn't say it is a normal map. The result enters the key as
    /// <see cref="Settings(AssetName)"/> does, and <see cref="Import"/> gets it in <see cref="ImportSource.Settings"/>.
    /// </remarks>
    /// <exception cref="InvalidDataException">The importer has no such option for this source; the message says which it has.</exception>
    string Settings(AssetName source, string choice) => throw new InvalidDataException($"the {Id} importer takes no options.");

    /// <summary>The other sources this one's import reads, such as a <c>.gltf</c>'s <c>.bin</c>; none by default.</summary>
    /// <remarks>
    /// Their names and the SHA-256 of their content enter the key, and <c>Cook</c> hands their bytes to
    /// <see cref="Import"/> in <see cref="ImportSource.Dependencies"/>. <see cref="ImportSource.Dependencies"/> is empty here.
    /// </remarks>
    /// <exception cref="InvalidDataException">The source is too damaged to tell.</exception>
    IReadOnlyList<AssetName> FindDependencies(ImportSource source) => [];

    /// <summary>
    /// The options this source gives other sources, as <c>cook.settings.json</c> would, such as <c>normal</c> for the
    /// image a <c>.gltf</c> uses as its normal map; none by default.
    /// </summary>
    /// <remarks>
    /// <c>Cook</c> hands each to its source's importer as <see cref="Settings(AssetName, string)"/>. It is a problem when
    /// that source is missing or refuses it, or when <c>cook.settings.json</c> or another source gives it a different
    /// option. The Cook Lock records them, so <c>--check</c> needs no content for a Git LFS pointer.
    /// </remarks>
    /// <exception cref="InvalidDataException">The source is too damaged to tell, or asks two options of one source.</exception>
    IReadOnlyDictionary<AssetName, string> FindOptions(ImportSource source) => System.Collections.ObjectModel.ReadOnlyDictionary<AssetName, string>.Empty;

    /// <summary>
    /// The other sources whose cooked Assets this source's output names, such as the images a model's textures show;
    /// none by default.
    /// </summary>
    /// <remarks>
    /// <c>Cook</c> fails when one is not a source, so nothing cooked names an Asset the Pack lacks. Unlike
    /// <see cref="FindDependencies"/>, their content does not enter the key: their own import cooks them.
    /// </remarks>
    /// <exception cref="InvalidDataException">The source is too damaged to tell.</exception>
    IReadOnlyList<AssetName> FindReferences(ImportSource source) => [];

    /// <summary>Imports one source, adding each cooked Asset to <paramref name="output"/>.</summary>
    /// <exception cref="InvalidDataException">The source is damaged or unsupported; the message says why.</exception>
    void Import(ImportSource source, ImportOutput output);
}

/// <summary>A source file an <see cref="IImporter"/> reads.</summary>
/// <param name="Name">Its Asset name: its path inside the source folder, such as <c>props/barrel.glb</c>.</param>
/// <param name="Content">Its bytes.</param>
/// <param name="Settings">
/// Its settings as the importer gave them for the key: from <see cref="IImporter.Settings(AssetName, string)"/> when
/// <c>cook.settings.json</c> gives the source an option, otherwise <see cref="IImporter.Settings(AssetName)"/>. Empty
/// means the importer's own <see cref="IImporter.Settings(AssetName)"/>.
/// </param>
public sealed record ImportSource(AssetName Name, ReadOnlyMemory<byte> Content, string Settings = "")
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
    /// <param name="info">
    /// What a reviewer should know about it, one line for the Cook Lock, such as a sound's channel layout and length.
    /// It must depend on the content alone.
    /// </param>
    /// <exception cref="ArgumentException">The name was added already.</exception>
    public void Add(AssetName name, ReadOnlySpan<byte> content, PackCompression compression, string? info = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name.Value, nameof(name));
        if (_assets.Exists(asset => asset.Name == name))
        {
            throw new ArgumentException($"'{name}' was added already; each cooked Asset name appears once.", nameof(name));
        }

        _assets.Add(new CookedAsset(name, content.ToArray(), compression, info));
    }
}

/// <summary>One Asset an importer cooked.</summary>
internal sealed record CookedAsset(AssetName Name, byte[] Content, PackCompression Compression, string? Info = null);

/// <summary>The importers <c>Cook</c> uses, each found by the extension of a source.</summary>
public sealed class ImporterSet
{
    private readonly Dictionary<string, IImporter> _byExtension = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);

    /// <summary>
    /// The set <c>Cook</c> runs with: <see cref="GltfImporter"/>, <see cref="TextureImporter"/>, <see cref="OggImporter"/>,
    /// <see cref="ClipImporter"/> and <see cref="CopyImporter"/> for the rest.
    /// </summary>
    public static ImporterSet CreateDefault() =>
        new ImporterSet().Add(new GltfImporter()).Add(new TextureImporter()).Add(new OggImporter()).Add(new ClipImporter()).Add(new CopyImporter());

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

/// <summary>Puts a source in the Pack unchanged, compressed with Zstandard.</summary>
/// <remarks>
/// The importer for every source type no real importer claims. <see cref="TextureImporter"/>, <see cref="OggImporter"/>
/// and <see cref="GltfImporter"/> took images, sounds and models.
/// </remarks>
public sealed class CopyImporter : IImporter
{
    /// <inheritdoc/>
    public string Id => "copy";

    /// <inheritdoc/>
    public int Version => 1;

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; } = [".json", ".wav", ".ttf", ".otf"];

    /// <inheritdoc/>
    public string Settings(AssetName source) => "zstandard";

    /// <inheritdoc/>
    public void Import(ImportSource source, ImportOutput output)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(output);
        output.Add(source.Name, source.Content.Span, PackCompression.Zstandard);
    }
}
