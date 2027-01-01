using System.Globalization;
using Brutal.KtxApi;
using Brutal.StbApi;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Textures;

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
/// <para>
/// A colour or normal map that asks for it (<c>colour+even</c>, <c>normal+even</c> in <c>cook.settings.json</c>) cooks to a second one as well,
/// <c>&lt;name&gt;.even.ktx2</c>, without its broad light and dark places or slopes (<see cref="TextureMips.Even"/>): for ground that is
/// drawn without hex tiling, where those draw a grid.
/// </para>
/// <para>Bump <see cref="Version"/> with any change to the output, including a new caelithas_texenc.</para>
/// </remarks>
public sealed class TextureImporter : IImporter
{
    // Name tokens that mark a texture's kind, matched against the lower-case stem split at '_', '-' and '.'. They cover
    // Poly Haven (rock_nor_gl_1k, rock_rough_1k, rock_arm_1k) and ambientCG (Rock_1K-PNG_NormalGL, _AmbientOcclusion).
    private static readonly string[] NormalTokens = ["nor", "nrm", "normal", "normals", "normalgl"];
    private static readonly string[] DirectXNormalTokens = ["normaldx", "nordx", "nrmdx"];
    private static readonly string[] DataTokens =
    [
        "rough", "roughness", "arm", "orm", "ao", "occlusion", "ambientocclusion", "metal", "metallic", "metalness",
        "metallicroughness", "disp", "displacement", "height", "bump", "mask", "opacity", "alpha", "spec", "specular",
        "gloss", "glossiness", "smoothness",
    ];

    private const string EvenChoice = "+even";

    // In the settings, with the width behind it.
    private const string EvenSettings = " even-copy-";

    /// <inheritdoc/>
    public string Id => "texture";

    /// <inheritdoc/>
    public int Version => 2;

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; } = [".png", ".jpg", ".jpeg", ".hdr", ".ktx2"];

    /// <summary>What a texture source holds, from its name.</summary>
    /// <remarks>
    /// <c>.hdr</c> is <see cref="TextureKind.Hdr"/>. Otherwise a stem token such as <c>nor</c>, <c>normal</c> or
    /// <c>normalgl</c> makes a <see cref="TextureKind.Normal"/> map, and <c>normaldx</c>, or a normal token with
    /// <c>dx</c> (Poly Haven's <c>rock_nor_dx_1k</c>), a <see cref="TextureKind.NormalDirectX"/> one. A token such as
    /// <c>rough</c>, <c>ao</c>, <c>arm</c>, <c>disp</c>, <c>opacity</c> or <c>gloss</c> makes
    /// <see cref="TextureKind.Data"/>, and anything else is <see cref="TextureKind.Colour"/>. A name that says the wrong
    /// thing is overridden per source in <c>cook.settings.json</c> (docs/design/asset-cook.md).
    /// </remarks>
    public static TextureKind KindOf(AssetName source)
    {
        var name = source.Value;
        if (name.EndsWith(".hdr", StringComparison.Ordinal))
        {
            return TextureKind.Hdr;
        }

        var stem = name[(name.LastIndexOf('/') + 1)..];
        var dot = stem.LastIndexOf('.');
        stem = dot > 0 ? stem[..dot] : stem;
        var tokens = stem.ToLowerInvariant().Split('_', '-', '.');
        var normal = Array.Exists(tokens, t => Array.IndexOf(NormalTokens, t) >= 0);
        return Array.Exists(tokens, t => Array.IndexOf(DirectXNormalTokens, t) >= 0) || (normal && Array.IndexOf(tokens, "dx") >= 0)
            ? TextureKind.NormalDirectX
            : normal ? TextureKind.Normal
            : Array.Exists(tokens, t => Array.IndexOf(DataTokens, t) >= 0) ? TextureKind.Data
            : TextureKind.Colour;
    }

    /// <summary>The block format a texture of this kind cooks to.</summary>
    public static Ktx2Format FormatOf(TextureKind kind) => kind switch
    {
        TextureKind.Colour => Ktx2Format.Bc7Srgb,
        TextureKind.Data => Ktx2Format.Bc7Unorm,
        TextureKind.Normal or TextureKind.NormalDirectX => Ktx2Format.Bc5Unorm,
        _ => Ktx2Format.Bc6HUfloat,
    };

    /// <inheritdoc/>
    /// <remarks>Such as <c>colour bc7-srgb box-mips</c>; a <c>.ktx2</c> source is <c>ktx2 basis-to-bc7</c>.</remarks>
    public string Settings(AssetName source) => source.Value.EndsWith(".ktx2", StringComparison.Ordinal)
        ? "ktx2 basis-to-bc7"
        : SettingsOf(KindOf(source));

    /// <inheritdoc/>
    /// <remarks>
    /// The choice is the kind a PNG or JPEG holds, whatever its name says: <c>colour</c>, <c>data</c>, <c>normal</c>
    /// (OpenGL style) or <c>normal-dx</c> (DirectX style). Any but data takes <c>+even</c>, as in <c>colour+even</c>,
    /// for its even copy beside it, and the width in tiles from which on it is evened out, as in <c>colour+even:0.15</c>
    /// (<see cref="TextureMips.EvenWidth"/> unless it says so). The wider, the more of the texture stays, and the more of its grid.
    /// </remarks>
    public string Settings(AssetName source, string choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        var name = source.Value;
        if (name.EndsWith(".hdr", StringComparison.Ordinal) || name.EndsWith(".ktx2", StringComparison.Ordinal))
        {
            throw new InvalidDataException("the texture importer takes an option only for a PNG or JPEG.");
        }

        var at = choice.IndexOf(EvenChoice, StringComparison.Ordinal);
        if (KindNamed(at < 0 ? choice : choice[..at]) is { } kind and not TextureKind.Hdr)
        {
            if (at < 0)
            {
                return SettingsOf(kind);
            }

            var behind = choice.AsSpan(at + EvenChoice.Length);
            var width = TextureMips.EvenWidth;
            if (kind != TextureKind.Data && (behind.IsEmpty || (behind[0] == ':' && double.TryParse(behind[1..], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out width) && width is > 0 and <= 0.5)))
            {
                return string.Create(CultureInfo.InvariantCulture, $"{SettingsOf(kind)}{EvenSettings}{width}");
            }
        }

        throw new InvalidDataException($"'{choice}' is not a texture kind; use colour, data, normal or normal-dx, and behind any but data +even, or +even:0.1 with a width over 0 and at most 0.5.");
    }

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
            var settings = source.Settings.Length > 0 ? source.Settings : Settings(source.Name);
            var kind = KindNamed(settings[..settings.IndexOf(' ')]) ?? throw new ArgumentException($"'{settings}' are not texture settings.", nameof(source));
            ktx2 = Cook(kind, source.Content.Span);
            if (settings.IndexOf(EvenSettings, StringComparison.Ordinal) is > 0 and var at)
            {
                var even = Cook(kind, source.Content.Span, double.Parse(settings.AsSpan(at + EvenSettings.Length), CultureInfo.InvariantCulture));
                output.Add(AssetName.Parse(source.Name.Value + ".even.ktx2"), even, PackCompression.Stored, Describe(even));
            }
        }

        output.Add(name, ktx2, PackCompression.Stored, Describe(ktx2));
    }

    private static string SettingsOf(TextureKind kind) => kind switch
    {
        TextureKind.Colour => "colour bc7-srgb box-mips",
        TextureKind.Data => "data bc7-linear box-mips",
        TextureKind.Normal => "normal bc5 renormalised-box-mips",
        TextureKind.NormalDirectX => "normal-dx bc5 flip-green renormalised-box-mips",
        _ => "hdr bc6h-ufloat box-mips",
    };

    private static TextureKind? KindNamed(string word) => word switch
    {
        "colour" => TextureKind.Colour,
        "data" => TextureKind.Data,
        "normal" => TextureKind.Normal,
        "normal-dx" => TextureKind.NormalDirectX,
        "hdr" => TextureKind.Hdr,
        _ => null,
    };

    /// <summary>Cooks a decoded-from-bytes image as a texture of the given kind.</summary>
    /// <remarks>Level 0 keeps the image's own texels, the colour of transparent ones included; only normal maps are renormalised.</remarks>
    /// <param name="kind">What the image holds.</param>
    /// <param name="image">A PNG, JPEG or Radiance HDR file.</param>
    /// <param name="evenWidth">For colour and normals: evens them out first, as <see cref="TextureMips.Even"/> says.</param>
    /// <exception cref="InvalidDataException">
    /// stb_image can't read the image, an HDR kind was given an LDR image, or a side is over <see cref="Ktx2File.MaxDimension"/>.
    /// </exception>
    public static byte[] Cook(TextureKind kind, ReadOnlySpan<byte> image, double? evenWidth = null)
    {
        var format = FormatOf(kind);
        if (kind == TextureKind.Hdr)
        {
            if (!Stb.IsHdrFromMemory(image))
            {
                throw new InvalidDataException("It is not a Radiance HDR image.");
            }

            using var hdr = new StbFloats(Stb.LoadFFromMemory(image, 3));
            CheckSize(hdr.Image.Width, hdr.Image.Height);
            var chain = TextureMips.Chain(kind, TextureMips.FromFloats(hdr.Image.Width, hdr.Image.Height, hdr.Image.AsSpan()));
            return Ktx2Writer.Write(format, chain[0].Width, chain[0].Height, chain.ConvertAll(l => BlockEncoder.EncodeHdr(l.Width, l.Height, l.Texels)));
        }

        using var ldr = new StbBytes(Stb.LoadFromMemory(image, 4));
        CheckSize(ldr.Image.Width, ldr.Image.Height);
        var level0 = TextureMips.FromBytes(kind, ldr.Image.Width, ldr.Image.Height, ldr.Image.AsSpan());
        var levels = TextureMips.Chain(kind, evenWidth is { } width ? TextureMips.Even(kind, level0, width) : level0);
        var blocks = new List<byte[]>(levels.Count);
        for (var i = 0; i < levels.Count; i++)
        {
            var rgba = i == 0 && evenWidth is null && kind is TextureKind.Colour or TextureKind.Data ? ldr.Image.AsSpan().ToArray() : TextureMips.ToBytes(kind, levels[i]);
            blocks.Add(BlockEncoder.Encode(format, levels[i].Width, levels[i].Height, rgba));
        }

        return Ktx2Writer.Write(format, levels[0].Width, levels[0].Height, blocks);
    }

    private static void CheckSize(int width, int height)
    {
        if (width > Ktx2File.MaxDimension || height > Ktx2File.MaxDimension)
        {
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture, $"it is {width} x {height}; a texture side is at most {Ktx2File.MaxDimension} texels."));
        }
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
    internal static bool IsBasis(ReadOnlySpan<byte> ktx2) =>
        ktx2.Length >= Ktx2File.HeaderLength && (BitConverter.ToUInt32(ktx2[12..]) == 0 || BitConverter.ToUInt32(ktx2[44..]) == 1);

    internal static byte[] Checked(ReadOnlySpan<byte> ktx2)
    {
        Span<Ktx2Level> levels = stackalloc Ktx2Level[Ktx2File.MaxLevels];
        if (!Ktx2File.TryReadHeader(ktx2[..Math.Min(ktx2.Length, Ktx2File.MaxIndexLength)], ktx2.Length, out _, levels, out var problem))
        {
            throw new InvalidDataException(problem);
        }

        return ktx2.ToArray();
    }

    internal static string Describe(byte[] ktx2)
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
