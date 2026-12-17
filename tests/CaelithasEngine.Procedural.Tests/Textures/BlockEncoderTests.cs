using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Tests.Textures;

public sealed class BlockEncoderTests
{
    // The encoders' blocks for one fixed picture are pinned, so caelithas_texenc gives the same bytes on every CI OS and
    // a change in it is noticed. The Material Texture Generator's Version carries the encoder's, which keys the Asset
    // Cache; the maps it encodes are Visual Output and pin no hash of their own (ADR 0029).
    [Theory]
    [InlineData(Ktx2Format.Bc7Srgb, "fa68e520ff90c9231cf53a016c6fe0a7")]
    [InlineData(Ktx2Format.Bc5Unorm, "5edff81f1d1fc61003d6e706d2882bcc")]
    [InlineData(Ktx2Format.Bc6HUfloat, "4cd583a9e5b68a6eb920c7a9b63a46c5")]
    public void Encode_FixedPicture_GivesThePinnedBlocks(Ktx2Format format, string hash)
    {
        const int size = 16;
        var rgba = new byte[size * size * 4];
        var hdr = new float[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var t = ((y * size) + x) * 4;
                (rgba[t], rgba[t + 1], rgba[t + 2], rgba[t + 3]) = ((byte)(x * 16), (byte)(y * 16), (byte)((x ^ y) * 16), (byte)(255 - ((x + y) * 7)));
                (hdr[t], hdr[t + 1], hdr[t + 2], hdr[t + 3]) = (x / 4f, y / 8f, x * y / 32f, 1f);
            }
        }

        var blocks = format is Ktx2Format.Bc6HUfloat ? BlockEncoder.EncodeHdr(size, size, hdr) : BlockEncoder.Encode(format, size, size, rgba, parallel: false);
        using var golden = new GoldenHash();
        var actual = golden.Add<byte>(blocks).ToString();

        Assert.True(
            actual == hash,
            $"caelithas_texenc {Texenc.ExpectedVersion} now encodes the fixed picture as {format} blocks {actual}, not {hash}. If the encoder changed, bump Texenc.ExpectedVersion and pin {actual} in the same change; if not, the change is a bug.");
    }

    // The decoders hand native code 16 bytes for every 4 × 4 block, so a span short of that is refused before it is read.
    [Theory]
    [InlineData(Ktx2Format.Bc7Srgb, 16, 16, 255)]
    [InlineData(Ktx2Format.Bc5Unorm, 6, 6, 63)]
    [InlineData(Ktx2Format.Bc7Unorm, 4, 4, 0)]
    [InlineData(Ktx2Format.Bc6HUfloat, 8, 8, 63)]
    public void Decode_TooFewBlockBytes_Throws(Ktx2Format format, int width, int height, int bytes)
    {
        var blocks = new byte[bytes];
        Assert.Throws<ArgumentException>(() => format is Ktx2Format.Bc6HUfloat
            ? BlockEncoder.DecodeHdr(width, height, blocks)
            : (object)BlockEncoder.Decode(format, width, height, blocks));
    }
}
