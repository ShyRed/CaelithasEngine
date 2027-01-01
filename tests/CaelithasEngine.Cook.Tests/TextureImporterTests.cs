using System.Security.Cryptography;
using Brutal.KtxApi;
using Brutal.StbApi;
using CaelithasEngine.Cook.Textures;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Textures;
using CsCheck;

namespace CaelithasEngine.Cook.Tests;

/// <summary>The texture importer's output: golden bytes on every OS, PSNR floors per format, and correct mips.</summary>
public sealed class TextureImporterTests
{
    // Each fixture (Assets/textures/README.md) cooks to the same KTX2 bytes on Windows and Linux, which Core's reader
    // takes as a full mip chain, and level 0 decodes within the format's PSNR floor of the source. Floors sit about
    // 1 dB under what each fixture measured; colour_64 and odd_37x23 are hard on purpose (hashed noise, a hard-edged
    // disc, an alpha fade). A change in the bytes is a new importer version (docs/design/asset-cook.md).
    [Theory]
    [InlineData("colour_64.png", Ktx2Format.Bc7Srgb, 64, 64, 7, 35.0,
        "35eef3eecb571bdf244b3da35752f7b34967178564d2011912592dcf5e2c481a")]
    [InlineData("odd_37x23.jpg", Ktx2Format.Bc7Srgb, 37, 23, 6, 33.0,
        "cebc51bf41be4bacadfa6998a521837295cbef66d5a3b699ab6ba99d4719b2b9")]
    [InlineData("bark_rough_32.png", Ktx2Format.Bc7Unorm, 32, 32, 6, 50.0,
        "1cd30b374f0bbe3c720cd7a4b4aa82d5abda41e26b8e748b398a437141def25b")]
    [InlineData("rock_nor_gl_64.png", Ktx2Format.Bc5Unorm, 64, 64, 7, 44.0,
        "3eecb68c89a006be2b57f23ba44ff81d6a28372751f414544a40d4c0baaf2709")]
    [InlineData("sky_32.hdr", Ktx2Format.Bc6HUfloat, 32, 32, 6, 45.0,
        "47e3fc77fe0f1beb64c30a7f99f11d167e9ffaf6d7324ab5e6d689882f72a58f")]
    public void Import_Fixture_GivesGoldenBytesAFullChainAndAPsnrAboveTheFloor(
        string file, Ktx2Format format, int width, int height, int levelCount, double psnrFloor, string sha256)
    {
        var source = Fixture(file);
        var output = new ImportOutput();

        new TextureImporter().Import(new ImportSource(AssetName.Parse("textures/" + file), source), output);

        var cooked = Assert.Single(output.Assets);
        Assert.Equal("textures/" + file + ".ktx2", cooked.Name.Value);
        var levels = new Ktx2Level[Ktx2File.MaxLevels];
        Assert.True(Ktx2File.TryReadHeader(cooked.Content, cooked.Content.Length, out var header, levels, out var problem), problem);
        Assert.Equal(new Ktx2Header(format, width, height, 1, false, 1, levelCount, Ktx2Supercompression.Zstandard), header);
        var level0 = new byte[levels[0].UncompressedLength];
        Assert.True(Ktx2File.TryDecodeLevel(header, levels[0], cooked.Content.AsSpan((int)levels[0].Offset, (int)levels[0].Length), level0, out problem), problem);
        var psnr = Psnr(format, source, width, height, level0);
        Assert.True(psnr >= psnrFloor, $"{file}: {psnr:F2} dB, under the {psnrFloor} dB floor");
        Assert.Equal(sha256, Convert.ToHexStringLower(SHA256.HashData(cooked.Content)));
    }

    // Colour mips average light, not sRGB numbers: black and white texels average to linear 0.5, which is sRGB 188,
    // not 128. Data maps average their stored values.
    [Theory]
    [InlineData(TextureKind.Colour, 188)]
    [InlineData(TextureKind.Data, 128)]
    public void Chain_BlackAndWhiteChecker_AveragesInTheKindsSpace(TextureKind kind, byte expected)
    {
        var checker = new byte[4 * 4 * 4];
        for (var t = 0; t < 16; t++)
        {
            var white = ((t % 4) + (t / 4)) % 2 == 0;
            checker.AsSpan(t * 4, 3).Fill(white ? (byte)255 : (byte)0);
            checker[(t * 4) + 3] = 255;
        }

        var chain = TextureMips.Chain(kind, TextureMips.FromBytes(kind, 4, 4, checker));

        Assert.Equal(3, chain.Count);
        Assert.All(TextureMips.ToBytes(kind, chain[1]), (value, i) => Assert.Equal(i % 4 == 3 ? 255 : expected, value));
    }

    // What a texture holds comes from the words in its name, as Poly Haven and ambientCG (lower-cased) name their maps;
    // an option in cook.settings.json overrides the name.
    [Theory]
    [InlineData("rock/rock_face_diff_1k.png", null, "colour bc7-srgb box-mips")]
    [InlineData("rock/rock_face_nor_gl_1k.png", null, "normal bc5 renormalised-box-mips")]
    [InlineData("rock/rock_face_nor_dx_1k.png", null, "normal-dx bc5 flip-green renormalised-box-mips")]
    [InlineData("rock/rock_face_arm_1k.jpg", null, "data bc7-linear box-mips")]
    [InlineData("bricks/bricks076c_1k-png_color.png", null, "colour bc7-srgb box-mips")]
    [InlineData("bricks/bricks076c_1k-png_normalgl.png", null, "normal bc5 renormalised-box-mips")]
    [InlineData("bricks/bricks076c_1k-png_normaldx.png", null, "normal-dx bc5 flip-green renormalised-box-mips")]
    [InlineData("bricks/bricks076c_1k-png_ambientocclusion.png", null, "data bc7-linear box-mips")]
    [InlineData("bricks/bricks076c_1k-png_opacity.png", null, "data bc7-linear box-mips")]
    [InlineData("leaf_gloss.png", null, "data bc7-linear box-mips")]
    [InlineData("leaf_smoothness.png", null, "data bc7-linear box-mips")]
    [InlineData("wall_bump.png", null, "data bc7-linear box-mips")]
    [InlineData("helmet_metallicroughness.png", null, "data bc7-linear box-mips")]
    [InlineData("dx_logo.png", null, "colour bc7-srgb box-mips")] // "dx" alone is not a normal map
    [InlineData("sky/noon.hdr", null, "hdr bc6h-ufloat box-mips")]
    [InlineData("ui/button.ktx2", null, "ktx2 basis-to-bc7")]
    [InlineData("terrain/cliff.png", "normal", "normal bc5 renormalised-box-mips")]
    [InlineData("terrain/cliff_n.png", "normal-dx", "normal-dx bc5 flip-green renormalised-box-mips")]
    [InlineData("ui/mask_icon.png", "colour", "colour bc7-srgb box-mips")]
    [InlineData("terrain/rock.png", "colour+even", "colour bc7-srgb box-mips even-mips-0.06")]
    [InlineData("terrain/mud.png", "colour+even:0.15", "colour bc7-srgb box-mips even-mips-0.15")]
    [InlineData("terrain/rock_nor_gl.png", "normal+even", "normal bc5 renormalised-box-mips even-mips-0.06")]
    public void Settings_SourceNameOrOption_SaysWhatTheTextureHolds(string name, string? option, string expected)
    {
        var importer = new TextureImporter();
        var source = AssetName.Parse(name);

        Assert.Equal(expected, option is null ? importer.Settings(source) : importer.Settings(source, option));
    }

    // The even copy, beside the texture as it always was: what is broad in the tile is gone, as it draws a grid where the tile repeats, and what is fine
    // and the mean colour stay.
    [Fact]
    public void Import_ColourWithAnEvenCopy_LosesTheBroadAndKeepsTheFine()
    {
        const int Size = 128;
        var rgba = new byte[Size * Size * 4];
        for (var t = 0; t < Size * Size; t++)
        {
            var (x, y) = (t % Size, t / Size);
            var light = 0.3 + (0.15 * Math.Sin(Math.Tau * x / Size)) + (((x + y) & 1) == 0 ? 0.05 : -0.05);
            (rgba[t * 4], rgba[(t * 4) + 1], rgba[(t * 4) + 2], rgba[(t * 4) + 3]) = (Srgb.FromLinear((float)light), Srgb.FromLinear((float)light * 0.5f), 0, 255);
        }

        var level0 = TextureMips.FromBytes(TextureKind.Colour, Size, Size, rgba);
        var even = TextureMips.Even(TextureKind.Colour, level0);

        var (broadBefore, fineBefore, meanBefore) = Variation(level0);
        var (broad, fine, mean) = Variation(even);
        Assert.InRange(broad, 0, broadBefore / 20);
        Assert.InRange(fine, fineBefore * 0.9, fineBefore * 1.3);
        Assert.InRange(mean, meanBefore * 0.97, meanBefore * 1.03);

        // A level whose texels are wider than what goes has only the repeat left, so it is the mean.
        var chain = TextureMips.Chain(TextureKind.Colour, level0, evenWidth: TextureMips.EvenWidth);
        Assert.Equal((true, false), (IsPlain(chain.Single(level => level.Width == 16)), IsPlain(chain.Single(level => level.Width == 64))));

        // A normal map's broad slope goes likewise.
        for (var t = 0; t < Size * Size; t++)
        {
            (rgba[t * 4], rgba[(t * 4) + 1], rgba[(t * 4) + 2]) = ((byte)(128 + (40 * Math.Sin(Math.Tau * (t % Size) / Size)) + ((t & 1) == 0 ? 20 : -20)), 128, 240);
        }

        var normals = TextureMips.FromBytes(TextureKind.Normal, Size, Size, rgba);
        var (slope, grain, _) = Variation(normals);
        var (left, kept, _) = Variation(TextureMips.Even(TextureKind.Normal, normals));
        Assert.InRange(left, 0, slope / 20);
        Assert.InRange(kept, grain * 0.9, grain * 1.1);

        var (plain, both) = (new ImportOutput(), new ImportOutput());
        var (importer, name) = (new TextureImporter(), AssetName.Parse("terrain/colour_64.png"));
        importer.Import(new ImportSource(name, Fixture("colour_64.png")), plain);
        importer.Import(new ImportSource(name, Fixture("colour_64.png"), importer.Settings(name, "colour+even")), both);
        Assert.Equal(["terrain/colour_64.png.even.ktx2", "terrain/colour_64.png.ktx2"], both.Assets.Select(asset => asset.Name.Value).Order(StringComparer.Ordinal));
        Assert.Equal(Assert.Single(plain.Assets).Content, both.Assets.Single(asset => asset.Name.Value == "terrain/colour_64.png.ktx2").Content);

        static bool IsPlain(MipLevel level) => level.Texels.Where((_, i) => i % 4 == 0).Distinct().Count() == 1;

        // Of the red: how far means of columns 4 wide lie apart, how far neighbours do, and the mean.
        static (double Broad, double Fine, double Mean) Variation(MipLevel level)
        {
            var columns = new double[Size / 4];
            var (apart, sum) = (0.0, 0.0);
            for (var t = 0; t < Size * Size; t++)
            {
                var (x, red) = (t % Size, level.Texels[t * 4]);
                columns[x / 4] += red / (4.0 * Size);
                sum += red;
                apart += x > 0 ? Math.Abs(red - level.Texels[(t - 1) * 4]) : 0;
            }

            return (columns.Max() - columns.Min(), apart / (Size * (Size - 1)), sum / (Size * Size));
        }
    }

    // A transparent texel keeps its colour: level 0 as the image has it, and a mip of only transparent texels their
    // plain average, so filtering at a cut-out's edge never bleeds black.
    [Fact]
    public void Cook_TransparentTexels_KeepTheirColourAtEveryLevel()
    {
        var ktx2 = TextureImporter.Cook(TextureKind.Colour, Fixture("cutout_8.png")); // left half opaque blue, right half transparent red

        var levels = new Ktx2Level[Ktx2File.MaxLevels];
        Assert.True(Ktx2File.TryReadHeader(ktx2, ktx2.Length, out var header, levels, out var problem), problem);
        for (var level = 0; level < 2; level++)
        {
            var (width, height) = (8 >> level, 8 >> level);
            var blocks = new byte[levels[level].UncompressedLength];
            Assert.True(Ktx2File.TryDecodeLevel(header, levels[level], ktx2.AsSpan((int)levels[level].Offset, (int)levels[level].Length), blocks, out problem), problem);
            var texels = BlockEncoder.Decode(Ktx2Format.Bc7Srgb, width, height, blocks);
            for (var y = 0; y < height; y++)
            {
                var (left, right) = (y * width * 4, ((y * width) + width - 1) * 4);
                for (var c = 0; c < 4; c++)
                {
                    // Within BC7's rounding of flat colour.
                    Assert.InRange(texels[left + c], c >= 2 ? 253 : 0, c >= 2 ? 255 : 2);
                    Assert.InRange(texels[right + c], c == 0 ? 253 : 0, c == 0 ? 255 : 2);
                }
            }
        }
    }

    // Normal map mips keep unit vectors at every level and size, odd sides included, and stay inside the hemisphere
    // a tangent-space map can hold.
    [Fact]
    public void Chain_AnyNormalMap_KeepsUnitLengthAtEveryLevel()
    {
        Gen.Select(Gen.Int[1, 19], Gen.Int[1, 19]).SelectMany((w, h) => Gen.Byte.Array[w * h * 4].Select(bytes => (w, h, bytes))).Sample(sample =>
        {
            var (w, h, bytes) = sample;
            for (var i = 2; i < bytes.Length; i += 4)
            {
                bytes[i] = (byte)(128 + (bytes[i] / 2)); // z >= 0
            }

            foreach (var level in TextureMips.Chain(TextureKind.Normal, TextureMips.FromBytes(TextureKind.Normal, w, h, bytes)))
            {
                for (var t = 0; t < level.Texels.Length; t += 4)
                {
                    var (x, y, z) = (level.Texels[t], level.Texels[t + 1], level.Texels[t + 2]);
                    Assert.InRange(MathF.Sqrt((x * x) + (y * y) + (z * z)), 0.9999f, 1.0001f);
                    Assert.True(z >= 0f);
                }
            }
        });
    }

    // A KHR_texture_basisu source (here UASTC, written by libktx) transcodes to BC7 in Cook, keeping its size, levels
    // and sRGB transfer, close to the image it was made from.
    [Fact]
    public void TranscodeBasisToBc7_UastcTexture_GivesSrgbBc7NearTheSource()
    {
        var source = Fixture("colour_64.png");
        byte[] rgba;
        var image = Stb.LoadFromMemory(source, 4);
        try
        {
            rgba = image.AsSpan().ToArray();
        }
        finally
        {
            image.Dispose();
        }

        var ktx2 = TextureImporter.TranscodeBasisToBc7(Uastc(rgba, 64, 64));

        var levels = new Ktx2Level[Ktx2File.MaxLevels];
        Assert.True(Ktx2File.TryReadHeader(ktx2, ktx2.Length, out var header, levels, out var problem), problem);
        Assert.Equal(new Ktx2Header(Ktx2Format.Bc7Srgb, 64, 64, 1, false, 1, 1, Ktx2Supercompression.Zstandard), header);
        var level0 = new byte[levels[0].UncompressedLength];
        Assert.True(Ktx2File.TryDecodeLevel(header, levels[0], ktx2.AsSpan((int)levels[0].Offset, (int)levels[0].Length), level0, out problem), problem);
        Assert.InRange(Psnr(Ktx2Format.Bc7Srgb, source, 64, 64, level0), 33.0, 99.0); // UASTC is lossy before BC7
    }

    internal static byte[] Fixture(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "textures", file));

    // PSNR of level 0 against the decoded source: RGBA for BC7, RG for BC5 normals, and for BC6H RGB against the
    // image's brightest value as the peak.
    private static double Psnr(Ktx2Format format, byte[] source, int width, int height, byte[] blocks)
    {
        double error = 0, peak = 255;
        var channels = format == Ktx2Format.Bc5Unorm ? 2 : format == Ktx2Format.Bc6HUfloat ? 3 : 4;
        if (format == Ktx2Format.Bc6HUfloat)
        {
            var decoded = BlockEncoder.DecodeHdr(width, height, blocks);
            var image = Stb.LoadFFromMemory(source, 3);
            try
            {
                var expected = image.AsSpan();
                peak = 0;
                for (var t = 0; t < width * height; t++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        peak = Math.Max(peak, expected[(t * 3) + c]);
                        var d = decoded[(t * 4) + c] - expected[(t * 3) + c];
                        error += d * d;
                    }
                }
            }
            finally
            {
                image.Dispose();
            }
        }
        else
        {
            var decoded = BlockEncoder.Decode(format, width, height, blocks);
            var image = Stb.LoadFromMemory(source, 4);
            try
            {
                var expected = image.AsSpan();
                for (var t = 0; t < width * height; t++)
                {
                    for (var c = 0; c < channels; c++)
                    {
                        double d = decoded[(t * 4) + c] - expected[(t * 4) + c];
                        error += d * d;
                    }
                }
            }
            finally
            {
                image.Dispose();
            }
        }

        var mse = error / (width * height * channels);
        return mse == 0 ? 99.0 : 10 * Math.Log10(peak * peak / mse);
    }

    // A one-level UASTC KTX2 file of the pixels, as a glTF's KHR_texture_basisu image would hold.
    internal static unsafe byte[] Uastc(byte[] rgba, int width, int height)
    {
        var info = new KtxTextureCreateInfo
        {
            VkFormat = (uint)VkFormat.R8G8B8A8Srgb,
            BaseWidth = (uint)width,
            BaseHeight = (uint)height,
            BaseDepth = 1,
            NumDimensions = 2,
            NumLevels = 1,
            NumLayers = 1,
            NumFaces = 1,
        };
        Assert.Equal(KtxErrorCode.Success, KtxTexture2.Create(ref info, KtxTextureCreateStorageEnum.TextureCreateAllocStorage, out var texture));
        try
        {
            Assert.Equal(KtxErrorCode.Success, KtxTexture2.SetImageFromMemory(texture, 0, 0, 0, rgba));
            var parameters = KtxBasisParams.Create();
            parameters.Uastc = true;
            parameters.ThreadCount = 1;
            Assert.Equal(KtxErrorCode.Success, KtxTexture2.CompressBasisEx(texture, ref parameters));
            Assert.Equal(KtxErrorCode.Success, KtxTexture2.WriteToMemory(texture, out var buffer));
            using (buffer)
            {
                return buffer.Span.ToArray();
            }
        }
        finally
        {
            KtxTexture2.Destroy(texture);
        }
    }
}
