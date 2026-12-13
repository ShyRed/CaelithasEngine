using CaelithasEngine.Core.Assets;
using CaelithasEngine.Rendering.Streaming;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Streaming;

public sealed class TextureTests
{
    // Any size and any on-screen size: the level picked is the smallest at least as large as the screen asks, within
    // the levels that stream, and the tail when the screen asks for nothing.
    [Fact]
    public void LevelFor_AnyTextureAndScreenSize_PicksTheSmallestLevelAtLeastThatLargeBetweenLevelZeroAndTheTail()
    {
        Gen.Select(Gen.Int[1, 16384], Gen.Int[1, 16384], Gen.Int[1, 15], Gen.Float[-1f, 40000f]).Sample(
            (width, height, levels, texels) =>
            {
                levels = Math.Min(levels, 1 + (int)Math.Log2(Math.Max(width, height)));
                var header = new Ktx2Header(Ktx2Format.Bc7Unorm, width, height, 1, false, 1, levels, Ktx2Supercompression.None);
                var texture = new Texture(AssetName.Parse("t.ktx2"), header, new Ktx2Level[levels], [], null);
                int Across(int level) => Math.Max(1, Math.Max(width, height) >> level);

                var level = texture.LevelFor(texels);

                Assert.InRange(texture.TailLevel, 0, levels - 1);
                Assert.True(texture.TailLevel == levels - 1 || Across(texture.TailLevel) <= Texture.TailSize);
                Assert.True(texture.TailLevel == 0 || Across(texture.TailLevel - 1) > Texture.TailSize);
                if (!(texels > 0))
                {
                    Assert.Equal(texture.TailLevel, level);
                    return;
                }

                Assert.InRange(level, 0, texture.TailLevel);
                Assert.True(level == 0 || Across(level) >= texels, $"level {level} is {Across(level)} across, under {texels}");
                Assert.True(level == texture.TailLevel || Across(level + 1) < texels, $"level {level + 1} would cover {texels}");
            },
            iter: 5000);

        var big = new Texture(AssetName.Parse("t.ktx2"), new Ktx2Header(Ktx2Format.Bc7Unorm, 4096, 4096, 1, false, 1, 13, Ktx2Supercompression.None), new Ktx2Level[13], [], null);
        Assert.Equal((0, 6, 6), (big.LevelFor(float.PositiveInfinity), big.LevelFor(float.NaN), big.TailLevel));
    }
}
