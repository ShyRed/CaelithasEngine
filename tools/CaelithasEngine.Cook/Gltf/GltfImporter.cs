using System.Collections.ObjectModel;
using CaelithasEngine.Cook.Textures;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Cook.Gltf;

/// <summary>
/// Imports glTF 2.0 models, <c>.glb</c> and <c>.gltf</c>: cooks the default scene into one cooked mesh,
/// <c>&lt;name&gt;.mesh</c>, read by <see cref="MeshFile"/>, and cooks the images the model embeds into textures.
/// </summary>
/// <remarks>
/// <para>
/// For <c>props/barrel.glb</c> it adds <c>props/barrel.mesh</c> (Zstandard) and, for each image stored inside the
/// model that a texture shows, <c>props/barrel.image&lt;i&gt;.ktx2</c>, cooked by <see cref="TextureImporter"/> as the
/// material slots using it decide (<see cref="GltfImages"/>). An image kept in a separate file is named by the texture
/// that file cooks into, such as <c>props/bark.png.ktx2</c>; <see cref="FindOptions"/> gives that file the slot's kind
/// as its texture importer option, so its name does not decide it.
/// </para>
/// <para>
/// A <c>.gltf</c>'s external buffers (<c>.bin</c>) are its dependencies: their content enters its key, and they are
/// read from the source folder. A <c>.bin</c> is claimed here so that it is never cooked alone; it adds nothing.
/// </para>
/// </remarks>
public sealed class GltfImporter : IImporter
{
    /// <inheritdoc/>
    public string Id => "gltf";

    /// <inheritdoc/>
    public int Version => 2;

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; } = [".glb", ".gltf", ".bin"];

    /// <summary>The option of a <c>.glb</c> that is there for its movements alone: it cooks into nothing by itself. A <c>.clips</c> file that takes clips out of it gives it this.</summary>
    public const string Movements = "movements";

    /// <inheritdoc/>
    public string Settings(AssetName source) => IsBuffer(source) ? "buffer" : "mesh";

    /// <inheritdoc/>
    public string Settings(AssetName source, string choice) =>
        choice == Movements && source.Value.EndsWith(".glb", StringComparison.Ordinal) ? Movements : throw new InvalidDataException($"the {Id} importer's only option is '{Movements}', for a .glb.");

    /// <inheritdoc/>
    public IReadOnlyList<AssetName> FindDependencies(ImportSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (IsBuffer(source.Name) || source.Settings == Movements)
        {
            return [];
        }

        var uris = GltfDocument.ExternalBuffers(source.Content);
        var names = new List<AssetName>(uris.Count);
        foreach (var uri in uris)
        {
            names.Add(Resolve(source.Name, uri));
        }

        return names;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// For each external PNG or JPEG image a material slot uses, the slot's kind: <c>colour</c>, <c>data</c> or
    /// <c>normal</c>. A KTX2 image keeps its own format and gets none.
    /// </remarks>
    /// <exception cref="InvalidDataException">
    /// Two slots use one file as different kinds, also through two images whose URIs name the same file.
    /// </exception>
    public IReadOnlyDictionary<AssetName, string> FindOptions(ImportSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (IsBuffer(source.Name) || source.Settings == Movements)
        {
            return ReadOnlyDictionary<AssetName, string>.Empty;
        }

        var root = GltfDocument.ReadJson(source.Content);
        var kinds = GltfImages.Kinds(root);
        var options = new Dictionary<AssetName, string>();
        var from = new Dictionary<AssetName, int>();
        foreach (var (i, image) in ExternalImages(source.Name, root, shownOnly: false))
        {
            if (kinds[i] is not { } kind || image.Value.EndsWith(".ktx2", StringComparison.Ordinal))
            {
                continue;
            }

            var option = GltfImages.Option(kind);
            if (options.TryGetValue(image, out var other) && other != option)
            {
                throw new InvalidDataException(
                    $"images[{from[image]}] and images[{i}] both name {image}, one as '{other}' and one as '{option}'; a file cooks one way, so give each use its own file.");
            }

            options[image] = option;
            from.TryAdd(image, i);
        }

        return options;
    }

    /// <inheritdoc/>
    /// <remarks>Every external image a texture shows: the cooked mesh names the texture each one cooks into.</remarks>
    public IReadOnlyList<AssetName> FindReferences(ImportSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (IsBuffer(source.Name) || source.Settings == Movements)
        {
            return [];
        }

        var names = new List<AssetName>();
        foreach (var (_, image) in ExternalImages(source.Name, GltfDocument.ReadJson(source.Content), shownOnly: true))
        {
            if (!names.Contains(image))
            {
                names.Add(image);
            }
        }

        return names;
    }

    /// <inheritdoc/>
    public void Import(ImportSource source, ImportOutput output)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(output);
        if (IsBuffer(source.Name) || source.Settings == Movements)
        {
            return;
        }

        Import(
            source.Name,
            source.Content,
            uri => source.Dependencies.TryGetValue(Resolve(source.Name, uri), out var bytes)
                ? bytes
                : throw new InvalidDataException($"The buffer '{uri}' ({Resolve(source.Name, uri)}) is not in the source folder."),
            uri => GltfImages.CookedName(Resolve(source.Name, uri)),
            output);
    }

    /// <summary>Imports a model whose files may not be named as Assets, such as a sample's: the seam the goldens use.</summary>
    /// <param name="name">The model's Asset name; outputs are named after it.</param>
    /// <param name="content">The model's bytes.</param>
    /// <param name="buffer">The bytes of an external buffer, by its URI.</param>
    /// <param name="externalImage">The name of the texture an external image cooks into, by its URI.</param>
    /// <param name="output">Receives the cooked mesh and the embedded images' textures.</param>
    /// <param name="maxDecodedBytes">The most bytes to decode from data URIs and meshopt views; smaller when fuzzing.</param>
    /// <param name="maxElements">The most vertices, and indices, to cook; smaller when fuzzing.</param>
    /// <param name="cookImage">Cooks an embedded image of a kind; <see cref="GltfImages.Cook"/> unless fuzzing, which tests the reader, not stb_image.</param>
    internal static void Import(
        AssetName name,
        ReadOnlyMemory<byte> content,
        Func<string, ReadOnlyMemory<byte>> buffer,
        Func<string, AssetName> externalImage,
        ImportOutput output,
        long maxDecodedBytes = GltfDocument.DefaultMaxDecodedBytes,
        int maxElements = MeshFile.MaxElements,
        Func<GltfImage, ReadOnlyMemory<byte>, TextureKind, byte[]>? cookImage = null)
    {
        cookImage ??= static (image, bytes, kind) => GltfImages.Cook(image, bytes.Span, kind);
        var document = GltfDocument.Read(content, buffer, maxDecodedBytes);
        var stem = Stem(name);
        var images = document.Root.Images ?? [];
        var shown = GltfImages.Shown(document.Root);
        var kinds = GltfImages.Kinds(document.Root);
        var names = new AssetName[images.Length];
        for (var i = 0; i < images.Length; i++)
        {
            if (!shown[i])
            {
                continue; // a fallback behind KHR_texture_basisu, or unused: no cooked mesh names it
            }

            var bytes = document.ImageBytes(i);
            if (bytes.IsEmpty)
            {
                names[i] = externalImage(Uri.UnescapeDataString(images[i].Uri!));
                continue;
            }

            byte[] texture;
            try
            {
                texture = cookImage(images[i], bytes, kinds[i] ?? TextureKind.Colour);
            }
            catch (InvalidDataException exception)
            {
                throw new InvalidDataException($"images[{i}] can't be cooked: {exception.Message}", exception);
            }

            names[i] = AssetName.Parse($"{stem}.image{i}.ktx2");
            output.Add(names[i], texture, PackCompression.Stored, Info(texture));
        }

        output.Add(AssetName.Parse($"{stem}.mesh"), GltfMeshCooker.Cook(document, image => names[image], maxElements), PackCompression.Zstandard);
    }

    /// <summary>The Asset name a URI in <paramref name="source"/> names, relative to the source's folder.</summary>
    /// <exception cref="InvalidDataException">The URI is absolute, leaves the source folder or is not an Asset name.</exception>
    internal static AssetName Resolve(AssetName source, string uri)
    {
        var path = new List<string>(source.Value.Split('/')[..^1]);
        if (uri.Contains(':', StringComparison.Ordinal) || uri.StartsWith('/') || uri.Contains('\\', StringComparison.Ordinal))
        {
            throw new InvalidDataException($"'{uri}' is not a relative URI; a model names its files relative to itself.");
        }

        foreach (var segment in uri.Split('/'))
        {
            if (segment == "..")
            {
                if (path.Count == 0)
                {
                    throw new InvalidDataException($"'{uri}' leaves the source folder.");
                }

                path.RemoveAt(path.Count - 1);
            }
            else if (segment is not ("." or ""))
            {
                path.Add(segment);
            }
        }

        var joined = string.Join('/', path);
        return AssetName.TryParse(joined, out var name)
            ? name
            : throw new InvalidDataException($"'{uri}' names '{joined}', which is not an Asset name: use lower-case letters, digits, '.', '_' and '-'.");
    }

    // The images a model keeps in separate files, by index, resolved to Asset names.
    private static List<(int Index, AssetName Name)> ExternalImages(AssetName model, GltfRoot root, bool shownOnly)
    {
        var images = root.Images ?? [];
        var shown = GltfImages.Shown(root);
        var external = new List<(int, AssetName)>();
        for (var i = 0; i < images.Length; i++)
        {
            if ((shown[i] || !shownOnly) && images[i] is { BufferView: null, Uri: { } uri } && !uri.StartsWith("data:", StringComparison.Ordinal))
            {
                external.Add((i, Resolve(model, Uri.UnescapeDataString(uri))));
            }
        }

        return external;
    }

    private static bool IsBuffer(AssetName name) => name.Value.EndsWith(".bin", StringComparison.Ordinal);

    private static string Stem(AssetName name) => name.Value[..name.Value.LastIndexOf('.')];

    // A fuzzed model's images are not KTX2 when the cooker is skipped; they get no info then.
    private static string? Info(byte[] texture) =>
        texture.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB]) ? TextureImporter.Describe(texture) : null;
}
