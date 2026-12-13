using Brutal.Numerics;
using CaelithasEngine.Rendering.Atmospheres;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Atmospheres;

// The CPU twins of sky-objects.slang: the light the sun, the moon and the stars put on screen, checked against
// independent references, headless.
public sealed class SkyObjectLightTests
{
    private const double SunAtOneAu = 128_000;

    // Our moon from Earth at its mean distance, with multiplier 1, summed pixel by pixel over its shaded disc as the pass
    // draws it: full, 0.31 lux (the M2 plan's target; V = -12.74 is 0.316 lux); at quarter, Schaefer's V = -10.13, which is
    // 0.0286 lux by the lux zero point. Within 10%. New, none: never negative.
    [Theory]
    [InlineData(0.0, 0.31)]
    [InlineData(90.0, 0.0286)]
    [InlineData(180.0, 0.0)]
    public void A_moon_of_lunar_size_shaded_over_its_disc_gives_the_measured_illuminance(double phaseDegrees, double lux)
    {
        var radius = Math.Asin(1737.4 / 384_400);
        var phase = phaseDegrees * Math.PI / 180;
        var sun = new double3(Math.Sin(phase), 0, Math.Cos(phase));
        const int steps = 600;
        var cell = 2.0 / steps;
        var sum = 0.0;
        for (var j = 0; j < steps; j++)
        {
            for (var i = 0; i < steps; i++)
            {
                // A point of the disc seen from far away: the sphere's normal there, the observer along +z.
                var x = -1 + ((i + 0.5) * cell);
                var y = -1 + ((j + 0.5) * cell);
                var r2 = (x * x) + (y * y);
                if (r2 >= 1)
                {
                    continue;
                }

                var mu = Math.Sqrt(1 - r2);
                var mu0 = (x * sun.X) + (mu * sun.Z);
                sum += SkyObjectLight.MoonLuminance(SunAtOneAu, SkyObjectLight.LunarAlbedo, phase, mu0, mu) * cell * cell;
            }
        }

        var illuminance = sum * Math.Sin(radius) * Math.Sin(radius);

        Assert.InRange(illuminance, lux * 0.9, lux * 1.1);
        Assert.Equal(SkyObjectLight.MoonIlluminance(SunAtOneAu, SkyObjectLight.LunarAlbedo, radius, phase), illuminance, illuminance * 2e-3);
    }

    // Limb darkening moves light from the limb to the centre but keeps the sun's illuminance in every channel, and the
    // limb is redder than the centre.
    [Fact]
    public void The_limb_darkened_sun_keeps_its_illuminance_in_every_channel_and_reddens_at_the_limb()
    {
        var radius = SkyObjectLight.SunAngularRadius;
        const int rings = 4000;
        var sum = default(double3);
        for (var k = 0; k < rings; k++)
        {
            // Rings of the projected disc, radius r of 1: area 2πr dr, times the disc's solid angle per unit area.
            var r = (k + 0.5) / rings;
            var mu = Math.Sqrt(1 - (r * r));
            sum += SkyObjectLight.SunLuminance(SunAtOneAu, radius, mu) * (2 * Math.PI * r / rings);
        }

        var illuminance = sum * (Math.Sin(radius) * Math.Sin(radius));
        Assert.Equal(SunAtOneAu, illuminance.X, SunAtOneAu * 3e-3);
        Assert.Equal(SunAtOneAu, illuminance.Y, SunAtOneAu * 3e-3);
        Assert.Equal(SunAtOneAu, illuminance.Z, SunAtOneAu * 3e-3);

        var centre = SkyObjectLight.SunLuminance(SunAtOneAu, radius, 1);
        var limb = SkyObjectLight.SunLuminance(SunAtOneAu, radius, 0.3);
        Assert.True(limb.X / centre.X > limb.Y / centre.Y && limb.Y / centre.Y > limb.Z / centre.Z, $"limb/centre {limb.X / centre.X:F3}, {limb.Y / centre.Y:F3}, {limb.Z / centre.Z:F3}");
    }

    // A star shows only above the eye's contrast threshold against the sky behind it: magnitude 6.5 under a dark sky
    // (2e-4 cd/m²), about 3.3 in twilight at 1 cd/m² (Schaefer's Hecht fit), and none of the night's stars in daylight.
    [Theory]
    [InlineData(2e-4, 5.5, true)]
    [InlineData(2e-4, 7.5, false)]
    [InlineData(1.0, 2.0, true)]
    [InlineData(1.0, 4.5, false)]
    [InlineData(5_000.0, -1.46, false)]
    public void A_star_shows_only_above_the_contrast_threshold_of_the_sky_behind_it(double background, double magnitude, bool visible)
    {
        var lux = Math.Pow(10, -0.4 * (magnitude + 13.99));

        var seen = SkyObjectLight.StarVisibility(lux, background);

        Assert.True(visible ? seen > 0.95 : seen < 0.05, $"magnitude {magnitude} against {background} cd/m²: visibility {seen:F3}");
    }

    // A star splat is a Gaussian integrated over each pixel and normalised over its block, so whatever the star's
    // sub-pixel position its pixels sum to the star's light, and their centroid follows the star: no flicker in total
    // light and no snapping as it drifts. A sun or moon of any size, from a tenth of a pixel up, keeps its light too as
    // it fades from splat to disc, within 2%.
    [Fact]
    public void A_star_splat_conserves_its_light_and_follows_the_star_under_sub_pixel_motion()
    {
        Gen.Select(Gen.Float[0f, 1f], Gen.Float[0f, 1f], Gen.Float[0.1f, 6f]).Sample((x, y, rho) =>
        {
            var side = (2 * StarSplat.DiscRadius(rho)) + 1;
            Span<float> weights = stackalloc float[side * side];
            StarSplat.WriteDisc(new float2(100 + x, 40 + y), rho, weights);

            double sum = 0;
            foreach (var w in weights)
            {
                sum += w;
            }

            Assert.Equal(1.0, sum, 0.02);
        });

        Gen.Select(Gen.Float[0f, 1f], Gen.Float[0f, 1f], Gen.Float[StarSplat.MinSigma, StarSplat.MaxSigma]).Sample((x, y, sigma) =>
        {
            var position = new float2(100 + x, 40 + y);
            var radius = StarSplat.Radius(sigma);
            var side = (2 * radius) + 1;
            Span<float> weights = stackalloc float[side * side];
            var origin = StarSplat.Write(position, sigma, weights);

            double sum = 0;
            double cx = 0;
            double cy = 0;
            for (var j = 0; j < side; j++)
            {
                for (var i = 0; i < side; i++)
                {
                    var w = weights[(j * side) + i];
                    sum += w;
                    cx += w * (origin.X + i + 0.5);
                    cy += w * (origin.Y + j + 0.5);
                }
            }

            Assert.Equal(1.0, sum, 1e-5);
            Assert.Equal(position.X, cx, 1e-2);
            Assert.Equal(position.Y, cy, 1e-2);
        });
    }
}
