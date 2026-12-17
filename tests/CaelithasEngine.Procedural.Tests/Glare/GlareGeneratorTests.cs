using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Glare;

namespace CaelithasEngine.Procedural.Tests.Glare;

public sealed class GlareGeneratorTests
{
    // The sun's PSF is Visual Output (ADR 0029): it comes out the same twice, and no hash pins it. Its luminance over the
    // texture sums to 1, so a strength is a share of the sun's light; it is finite and never negative, with alpha 0; and
    // it is 0 inside the sun's disc, where the source draws its own core, and from the window's edge outward, so the
    // quad drawn with it shows no square.
    [Fact]
    public void Sun_FixedRecipe_IsPureAndSpreadsExactlyOneUnitOfLuminance()
    {
        GoldenTest.CheckPure(new GlareGenerator(), GlareRecipe.Sun, (psf, golden) => golden.Add<float>(psf.Texels));

        var recipe = GlareRecipe.Sun;
        var psf = new GlareGenerator().Generate(recipe, new GenContext(new GenScratch(0)));
        var texel = 2 * recipe.RadiusDegrees / psf.Size;
        var sum = 0.0;
        for (var p = 0; p < psf.Size * psf.Size; p++)
        {
            sum += (0.2126 * psf.Texels[p * 4]) + (0.7152 * psf.Texels[(p * 4) + 1]) + (0.0722 * psf.Texels[(p * 4) + 2]);
            var (dx, dy) = (((p % psf.Size) + 0.5 - (psf.Size * 0.5)) * texel, ((p / psf.Size) + 0.5 - (psf.Size * 0.5)) * texel);
            var theta = Math.Sqrt((dx * dx) + (dy * dy));
            var dark = theta < 0.27 || theta >= recipe.RadiusDegrees;
            for (var c = 0; c < 3; c++)
            {
                var value = psf.Texels[(p * 4) + c];
                if (!float.IsFinite(value) || value < 0 || (dark && value != 0))
                {
                    Assert.Fail($"texel {p} channel {c} at {theta:0.000}°: {value}");
                }
            }

            if (psf.Texels[(p * 4) + 3] != 0)
            {
                Assert.Fail($"texel {p} has alpha {psf.Texels[(p * 4) + 3]}");
            }
        }

        Assert.Equal(1.0, sum * psf.TexelSolidAngle, 1e-5);
    }
}
