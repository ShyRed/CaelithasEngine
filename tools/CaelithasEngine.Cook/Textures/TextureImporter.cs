using System.Globalization;
using Brutal.KtxApi;
using Brutal.StbApi;
using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.Cook.Textures;

/// <summary>
/// Cooks PNG, JPEG and Radiance HDR images into KTX2 textures with a full mip chain: BC7 for colour and data, BC5 for
/// normal maps, BC6H for HDR, each level a Zstandard frame. A <c>.ktx2</c> source in Basis Universal is transcoded
/// to BC7; any other <c>.ktx2</c> source is checked and kept.
/// </summary>
/// <remarks>
/// <para>
/// The output is <c>&lt;name&gt;.ktx2</c> beside the source's name: <c>terrain/rock_diff.jpg</c> cooks to
/// <c>terrain/rock_diff.jpg.ktx2</c>, so a PNG and a JPEG of the same stem never collide. What a texture holds comes
/// from its name (<see cref="KindOf"/>). Images decode with stb_image at 8 bits per channel (16-bit PNGs are rounded);
/// mips come from <see cref="TextureMips"/>; blocks from caelithas_texenc: bc7enc_rdo for BC7 and BC5, DirectXTex for
/// BC6H. Every step gives the same bytes on Windows and Linux (docs/design/asset-cook.md).
/// </para>
/// <para>Bump <see cref="Version"/> with any change to the output, including a new caelithas_texenc.</para>
/// </remarks>
public sealed class TextureImporter : IImporter
{
    // Name tokens that mark a texture's kind, matched against the stem split at '_', '-' and '.'.
    private static readonly string[] NormalTokens = ["nor", "nrm", "normal", "normals"];
    private static readonly string[] DataTokens =
        ["rough", "roughness", "arm", "orm", "ao", "occlusion", "metal", "metallic", "metalness", "disp", "displacement", "height", "mask", "spec", "specular"];

    /// <inheritdoc/>
    public string Id => "texture";

    /// <inheritdoc/>
    public int Version => 1;

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; } = [".png", ".jpg", ".jpeg", ".hdr", ".ktx2"];

    /// <summary>What a texture source holds, from its name.</summary>
    /// <remarks>
    /// <c>.hdr</c> is <see cref="TextureKind.Hdr"/>. Otherwise a stem token such as <c>nor</c> or <c>normal</c> (as in
    /// Poly Haven's <c>rock_face_nor_gl_1k</c>) makes a <see cref="TextureKind.Normal"/> map, one such as
    /// <c>rough</c>, <c>ao</c>, <c>arm</c> or <c>disp</c> makes <see cref="TextureKind.Data"/>, and anything else is
    /// <see cref="TextureKind.Colour"/>. Normal maps must be OpenGL style (+Y up).
    /// </remarks>
    public static TextureKind KindOf(AssetName source)
    {
        var name = source.Value;
        if (name.EndsWith(".hdr", StringComparison.Ordinal))
        {
            return TextureKind.Hdr;
        }

        var stem = name[(name.LastIndexOf('/') + 1)..];
        stem = stem[..stem.LastIndexOf('.')];
        var tokens = stem.ToLowerInvariant().Split('_', '-', '.');
        return Array.Exists(tokens, t => Array.IndexOf(NormalTokens, t) >= 0) ? TextureKind.Normal
            : Array.Exists(tokens, t => Array.IndexOf(DataTokens, t) >= 0) ? TextureKind.Data
            : TextureKind.Colour;
    }

    /// <summary>The block format a texture of this kind cooks to.</summary>
    public static Ktx2Format FormatOf(TextureKind kind) => kind switch
    {
        TextureKind.Colour => Ktx2Format.Bc7Srgb,
        TextureKind.Data => Ktx2Format.Bc7Unorm,
        TextureKind.Normal => Ktx2Format.Bc5Unorm,
        _ => Ktx2Format.Bc6HUfloat,
    };

    /// <inheritdoc/>
    /// <remarks>Such as <c>colour bc7-srgb box-mips</c>; a <c>.ktx2</c> source is <c>ktx2 basis-to-bc7</c>.</remarks>
    public string Settings(AssetName source) => source.Value.EndsWith(".ktx2", StringComparison.Ordinal)
        ? "ktx2 basis-to-bc7"
        : KindOf(source) switch
        {
            TextureKind.Colour => "colour bc7-srgb box-mips",
            TextureKind.Data => "data bc7-linear box-mips",
            TextureKind.Normal => "normal bc5 renormalised-box-mips",
            _ => "hdr bc6h-ufloat box-mips",
        };

    /// <inheritdoc/>
    public void Import(ImportSource source, ImportOutput output)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(output);
        var name = AssetName.Parse(source.Name.Value + ".ktx2");
        byte[] ktx2;
        if (source.Name.Value.EndsWith(".ktx2", StringComparison.Ordinal))
        {
            name = source.Name;
            ktx2 = IsBasis(source.Content.Span) ? TranscodeBasisToBc7(source.Content.Span) : Checked(source.Content.Span);
        }
        else
        {
            ktx2 = Cook(KindOf(source.Name), source.Content.Span);
        }

        output.Add(name, ktx2, PackCompression.Stored, Describe(ktx2));
    }

    /// <summary>Cooks a decoded-from-bytes image as a texture of the given kind.</summary>
    /// <exception cref="InvalidDataException">stb_image can't read the image, or an HDR kind was given an LDR image.</exception>
    public static byte[] Cook(TextureKind kind, ReadOnlySpan<byte> image)
    {
        var format = FormatOf(kind);
        if (kind == TextureKind.Hdr)
        {
            if (!Stb.IsHdrFromMemory(image))
            {
                throw new InvalidDataException("It is not a Radiance HDR image.");
            }

            using var hdr = new StbFloats(Stb.LoadFFromMemory(image, 3));
            var chain = TextureMips.Chain(kind, TextureMips.FromFloats(hdr.Image.Width, hdr.Image.Height, hdr.Image.AsSpan()));
            return Ktx2Writer.Write(format, chain[0].Width, chain[0].Height, chain.ConvertAll(l => TextureBlocks.EncodeHdr(l.Width, l.Height, l.Texels)));
        }

        using var ldr = new StbBytes(Stb.LoadFromMemory(image, 4));
        var levels = TextureMips.Chain(kind, TextureMips.FromBytes(kind, ldr.Image.Width, ldr.Image.Height, ldr.Image.AsSpan()));
        return Ktx2Writer.Write(
            format, levels[0].Width, levels[0].Height, levels.ConvertAll(l => TextureBlocks.Encode(format, l.Width, l.Height, TextureMips.ToBytes(kind, l))));
    }

    /// <summary>
    /// Transcodes a KTX2 texture in Basis Universal (ETC1S or UASTC, as <c>KHR_texture_basisu</c> embeds them) to a
    /// BC7 KTX2 texture like the ones this importer writes, keeping its levels and its sRGB or linear transfer.
    /// </summary>
    /// <remarks>For slice 10's glTF importer. Runs in Cook only: a game never transcodes at load.</remarks>
    /// <exception cref="InvalidDataException">The bytes are not a 2D Basis Universal KTX2 texture libktx can read.</exception>
    public static unsafe byte[] TranscodeBasisToBc7(ReadOnlySpan<byte> ktx2)
    {
        if (KtxTexture2.CreateFromMemory(ktx2, KtxTextureCreateFlagBits.LoadImageDataBit, out var texture) != KtxErrorCode.Success || texture.IsNull())
        {
            throw new InvalidDataException("libktx can't read it as a KTX2 texture.");
        }

        try
        {
            if (!KtxTexture2.NeedsTranscoding(texture))
            {
                throw new InvalidDataException("It is not in Basis Universal (ETC1S or UASTC), so there is nothing to transcode.");
            }

            if (texture.NumLayers > 1 || texture.NumFaces != 1 || texture.BaseDepth > 1 || texture.IsArray)
            {
                throw new InvalidDataException("Only 2D textures of one layer and face are transcoded.");
            }

            var srgb = KtxTexture2.GetTransferFunctionE(texture) == KhrDfTransfer.Srgb;
            var result = KtxTexture2.TranscodeBasis(texture, KtxTranscodeFmt.Bc7Rgba, 0);
            if (result != KtxErrorCode.Success)
            {
                throw new InvalidDataException($"libktx could not transcode it to BC7: {result}.");
            }

            var levels = new List<byte[]>();
            var data = KtxTexture2.GetData(texture);
            for (uint level = 0; level < texture.NumLevels; level++)
            {
                if (KtxTexture2.GetImageOffset(texture, level, 0, 0, out var offset) != KtxErrorCode.Success)
                {
                    throw new InvalidDataException($"libktx gave no data for level {level}.");
                }

                levels.Add(new ReadOnlySpan<byte>(data + offset, checked((int)KtxTexture2.GetImageSize(texture, level))).ToArray());
            }

            return Ktx2Writer.Write(srgb ? Ktx2Format.Bc7Srgb : Ktx2Format.Bc7Unorm, (int)texture.BaseWidth, (int)texture.BaseHeight, levels);
        }
        finally
        {
            KtxTexture2.Destroy(texture);
        }
    }

    // A KTX2 file's supercompression scheme 1 is BasisLZ (ETC1S); UASTC has vkFormat 0 (undefined) and its own model.
    private static bool IsBasis(ReadOnlySpan<byte> ktx2) =>
        ktx2.Length >= Ktx2File.HeaderLength && (BitConverter.ToUInt32(ktx2[12..]) == 0 || BitConverter.ToUInt32(ktx2[44..]) == 1);

    private static byte[] Checked(ReadOnlySpan<byte> ktx2)
    {
        Span<Ktx2Level> levels = stackalloc Ktx2Level[Ktx2File.MaxLevels];
        if (!Ktx2File.TryReadHeader(ktx2[..Math.Min(ktx2.Length, Ktx2File.MaxIndexLength)], ktx2.Length, out _, levels, out var problem))
        {
            throw new InvalidDataException(problem);
        }

        return ktx2.ToArray();
    }

    private static string Describe(byte[] ktx2)
    {
        Span<Ktx2Level> levels = stackalloc Ktx2Level[Ktx2File.MaxLevels];
        if (!Ktx2File.TryReadHeader(ktx2.AsSpan(0, Math.Min(ktx2.Length, Ktx2File.MaxIndexLength)), ktx2.Length, out var header, levels, out var problem))
        {
            throw new InvalidOperationException($"Cook wrote a KTX2 file its own reader refuses: {problem}");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{header.Format}, {header.Width} x {header.Height}, {header.Levels} levels");
    }

    // stb's images, freed on every path; a null image is the source's fault.
    private readonly struct StbBytes : IDisposable
    {
        public StbBytes(StbImage8 image)
        {
            if (image.IsNull())
            {
                throw new InvalidDataException(Stb.TryGetFailureReason(out var reason) ? $"stb_image can't read it: {reason}." : "stb_image can't read it.");
            }

            Image = image;
        }

        public StbImage8 Image { get; }

        public void Dispose() => Image.Dispose();
    }

    private readonly struct StbFloats : IDisposable
    {
        public StbFloats(StbImageF image)
        {
            if (image.IsNull())
            {
                throw new InvalidDataException(Stb.TryGetFailureReason(out var reason) ? $"stb_image can't read it: {reason}." : "stb_image can't read it.");
            }

            Image = image;
        }

        public StbImageF Image { get; }

        public void Dispose() => Image.Dispose();
    }
}
