using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Glare;

namespace CaelithasEngine.Procedural.Tests.Glare;

public sealed class GlareGeneratorTests
{
    // The sun's PSF is pinned, and its luminance over the texture sums to 1, so a strength is a share of the sun's light.
    [Fact]
    public void Sun_FixedRecipe_IsPinnedAndSpreadsExactlyOneUnitOfLuminance()
    {
        GoldenTest.Check(new GlareGenerator(), GlareRecipe.Sun, version: 1, "917fdb1058b30b7898635b22ace2e772", (psf, golden) => golden.Add<float>(psf.Texels));

        var psf = new GlareGenerator().Generate(GlareRecipe.Sun, new GenContext(new GenScratch(0)));
        var sum = 0.0;
        for (var p = 0; p < psf.Size * psf.Size; p++)
        {
            sum += (0.2126 * psf.Texels[p * 4]) + (0.7152 * psf.Texels[(p * 4) + 1]) + (0.0722 * psf.Texels[(p * 4) + 2]);
        }

        Assert.Equal(1.0, sum * psf.TexelSolidAngle, 1e-5);
    }
}
