using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Textures;

namespace CaelithasEngine.Procedural.Tests.Textures;

public sealed class BlockEncoderTests
{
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
