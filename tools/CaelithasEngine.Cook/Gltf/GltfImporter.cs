using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Cook.Gltf;

/// <summary>
/// Imports glTF 2.0 models, <c>.glb</c> and <c>.gltf</c>: cooks the default scene into one cooked mesh,
/// <c>&lt;name&gt;.mesh</c>, read by <see cref="MeshFile"/>, and adds the images the model embeds.
/// </summary>
/// <remarks>
/// <para>
/// For <c>props/barrel.glb</c> it adds <c>props/barrel.mesh</c> (Zstandard) and, for each image stored inside the
/// model, <c>props/barrel.image&lt;i&gt;.&lt;png|jpg|ktx2&gt;</c> (stored as it is). A material names an image the
/// model keeps in a separate file by that file's Asset name, which the texture importer cooks on its own. Until it can
/// be handed embedded images, they ship unchanged: the texture importer's BC7 and BC5 encoding and its
/// <c>KHR_texture_basisu</c> transcode are slice 9's (docs/design/asset-cook.md).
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
    public int Version => 1;

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; } = [".glb", ".gltf", ".bin"];

    /// <inheritdoc/>
    public string Settings(AssetName source) => IsBuffer(source) ? "buffer" : "mesh";

    /// <inheritdoc/>
    public IReadOnlyList<AssetName> FindDependencies(ImportSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (IsBuffer(source.Name))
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
    public void Import(ImportSource source, ImportOutput output)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(output);
        if (IsBuffer(source.Name))
        {
            return;
        }

        Import(
            source.Name,
            source.Content,
            uri => source.Dependencies.TryGetValue(Resolve(source.Name, uri), out var bytes)
                ? bytes
                : throw new InvalidDataException($"The buffer '{uri}' ({Resolve(source.Name, uri)}) is not in the source folder."),
            uri => Resolve(source.Name, uri),
            output);
    }

    /// <summary>Imports a model whose files may not be named as Assets, such as a sample's: the seam the goldens use.</summary>
    /// <param name="name">The model's Asset name; outputs are named after it.</param>
    /// <param name="content">The model's bytes.</param>
    /// <param name="buffer">The bytes of an external buffer, by its URI.</param>
    /// <param name="externalImage">The Asset name of an external image, by its URI.</param>
    /// <param name="output">Receives the cooked mesh and the embedded images.</param>
    /// <param name="maxDecodedBytes">The most bytes to decode from data URIs and meshopt views; smaller when fuzzing.</param>
    /// <param name="maxElements">The most vertices, and indices, to cook; smaller when fuzzing.</param>
    internal static void Import(
        AssetName name,
        ReadOnlyMemory<byte> content,
        Func<string, ReadOnlyMemory<byte>> buffer,
        Func<string, AssetName> externalImage,
        ImportOutput output,
        long maxDecodedBytes = GltfDocument.DefaultMaxDecodedBytes,
        int maxElements = MeshFile.MaxElements)
    {
        var document = GltfDocument.Read(content, buffer, maxDecodedBytes);
        var stem = Stem(name);
        var images = document.Root.Images ?? [];
        var names = new AssetName[images.Length];
        for (var i = 0; i < images.Length; i++)
        {
            var bytes = document.ImageBytes(i);
            if (bytes.IsEmpty)
            {
                names[i] = externalImage(Uri.UnescapeDataString(images[i].Uri!));
                continue;
            }

            names[i] = AssetName.Parse($"{stem}.image{i}.{ImageExtension(images[i], bytes.Span)}");
            output.Add(names[i], bytes.Span, PackCompression.Stored);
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

    private static bool IsBuffer(AssetName name) => name.Value.EndsWith(".bin", StringComparison.Ordinal);

    private static string Stem(AssetName name) => name.Value[..name.Value.LastIndexOf('.')];

    private static string ImageExtension(GltfImage image, ReadOnlySpan<byte> bytes) => image.MimeType switch
    {
        "image/png" => "png",
        "image/jpeg" => "jpg",
        "image/ktx2" => "ktx2",
        "image/webp" => "webp",
        _ when bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) => "png",
        _ when bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) => "jpg",
        _ => throw new InvalidDataException($"An embedded image has mime type '{image.MimeType}', which is not PNG, JPEG, KTX2 or WebP."),
    };
}
