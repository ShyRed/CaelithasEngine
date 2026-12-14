using CaelithasEngine.Cook.Textures;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Cook.Gltf;

/// <summary>
/// How a model's images become textures: which images its textures show, and the <see cref="TextureKind"/> the material
/// slots that use each one decide.
/// </summary>
/// <remarks>
/// Base colour and emissive are colour, the normal map a normal map (OpenGL style, as glTF defines it), and
/// metallic-roughness and occlusion linear data. The slot decides, not the file's name: a <c>bark_rough.png</c> used as
/// base colour is colour. A PNG or JPEG image two slots use as different kinds is refused, since it cooks one way; a
/// KTX2 image keeps its own format, so its kind decides nothing. Works on a
/// model <see cref="GltfDocument.Read"/> has not checked: an index out of range is skipped here and refused there.
/// </remarks>
internal static class GltfImages
{
    /// <summary>The image each texture shows, by texture: <c>KHR_texture_basisu</c>'s KTX2 image wins over the fallback.</summary>
    public static int? ImageOf(GltfRoot root, int texture)
    {
        var textures = root.Textures ?? [];
        return (uint)texture < (uint)textures.Length && textures[texture] is { } t ? t.Extensions?.Basisu?.Source ?? t.Source : null;
    }

    /// <summary>Whether a texture shows the image, by its index in <c>images</c>: the images a cooked mesh names.</summary>
    public static bool[] Shown(GltfRoot root)
    {
        var shown = new bool[(root.Images ?? []).Length];
        for (var t = 0; t < (root.Textures ?? []).Length; t++)
        {
            if (ImageOf(root, t) is { } image && (uint)image < (uint)shown.Length)
            {
                shown[image] = true;
            }
        }

        return shown;
    }

    /// <summary>The kind each image is cooked as, by its index in <c>images</c>; null where no material slot uses it.</summary>
    /// <exception cref="InvalidDataException">Two slots use one image as different kinds; the message names both.</exception>
    public static TextureKind?[] Kinds(GltfRoot root)
    {
        var kinds = new TextureKind?[(root.Images ?? []).Length];
        var uses = new string?[kinds.Length];
        var materials = root.Materials ?? [];
        for (var m = 0; m < materials.Length; m++)
        {
            if (materials[m] is not { } material)
            {
                continue;
            }

            var pbr = material.PbrMetallicRoughness;
            Use(root, kinds, uses, pbr?.BaseColorTexture, TextureKind.Colour, $"materials[{m}].pbrMetallicRoughness.baseColorTexture");
            Use(root, kinds, uses, pbr?.MetallicRoughnessTexture, TextureKind.Data, $"materials[{m}].pbrMetallicRoughness.metallicRoughnessTexture");
            Use(root, kinds, uses, material.NormalTexture, TextureKind.Normal, $"materials[{m}].normalTexture");
            Use(root, kinds, uses, material.OcclusionTexture, TextureKind.Data, $"materials[{m}].occlusionTexture");
            Use(root, kinds, uses, material.EmissiveTexture, TextureKind.Colour, $"materials[{m}].emissiveTexture");
        }

        return kinds;
    }

    /// <summary>The texture importer's option for a kind, as <c>cook.settings.json</c> spells it.</summary>
    public static string Option(TextureKind kind) => kind switch
    {
        TextureKind.Colour => "colour",
        TextureKind.Data => "data",
        _ => "normal",
    };

    /// <summary>
    /// The name the texture importer gives an image file it cooks: <c>&lt;name&gt;.ktx2</c> for a PNG or JPEG, and a
    /// KTX2 file's own name.
    /// </summary>
    /// <exception cref="InvalidDataException">The texture importer does not cook such a file into a texture a material can use.</exception>
    public static AssetName CookedName(AssetName image)
    {
        var name = image.Value;
        if (name.EndsWith(".ktx2", StringComparison.Ordinal))
        {
            return image;
        }

        return name.EndsWith(".png", StringComparison.Ordinal) || name.EndsWith(".jpg", StringComparison.Ordinal) || name.EndsWith(".jpeg", StringComparison.Ordinal)
            ? AssetName.Parse(name + ".ktx2")
            : throw new InvalidDataException($"The image {image} is not a PNG, JPEG or KTX2 file, which are what a material's texture can be cooked from.");
    }

    /// <summary>Cooks an image the model holds as a texture of the given kind: a PNG or JPEG encoded, a Basis Universal KTX2 transcoded to BC7.</summary>
    /// <exception cref="InvalidDataException">The image is damaged, too large, or WebP or another format the texture importer does not read.</exception>
    public static byte[] Cook(GltfImage image, ReadOnlySpan<byte> bytes, TextureKind kind)
    {
        if (image.MimeType == "image/ktx2" || bytes.StartsWith((ReadOnlySpan<byte>)[0xAB, 0x4B, 0x54, 0x58, 0x20, 0x32, 0x30, 0xBB]))
        {
            return TextureImporter.IsBasis(bytes) ? TextureImporter.TranscodeBasisToBc7(bytes) : TextureImporter.Checked(bytes);
        }

        return image.MimeType is "image/png" or "image/jpeg"
            || bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])
            || bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])
            ? TextureImporter.Cook(kind, bytes)
            : throw new InvalidDataException($"It has mime type '{image.MimeType}'; the texture importer reads PNG, JPEG and KTX2, not WebP or others.");
    }

    private static void Use(GltfRoot root, TextureKind?[] kinds, string?[] uses, GltfTextureInfo? info, TextureKind kind, string use)
    {
        if (info?.Index is not { } texture || ImageOf(root, texture) is not { } image || (uint)image >= (uint)kinds.Length)
        {
            return;
        }

        if (kinds[image] is { } other && other != kind)
        {
            if (IsKtx2((root.Images ?? [])[image]))
            {
                return; // a KTX2 image keeps its own format whatever the slot, so two kinds don't conflict
            }

            throw new InvalidDataException(
                $"images[{image}] is {Describe(other)} for {uses[image]} and {Describe(kind)} for {use}; an image cooks one way, so give each use its own image.");
        }

        kinds[image] = kind;
        uses[image] ??= use;
    }

    private static bool IsKtx2(GltfImage? image) =>
        image is not null && (image.MimeType == "image/ktx2"
            || image.Uri?.StartsWith("data:image/ktx2", StringComparison.Ordinal) == true
            || image.Uri?.EndsWith(".ktx2", StringComparison.OrdinalIgnoreCase) == true);

    private static string Describe(TextureKind kind) => kind switch
    {
        TextureKind.Colour => "colour",
        TextureKind.Data => "linear data",
        _ => "a normal map",
    };
}
