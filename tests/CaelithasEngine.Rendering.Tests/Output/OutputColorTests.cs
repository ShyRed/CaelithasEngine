using Brutal.Numerics;
using CaelithasEngine.Rendering.Output;
using CaelithasEngine.Rendering.Swapchains;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Output;

public sealed class OutputColorTests
{
    // References computed apart in double precision (docs/research/hdr-output.md section 7), paper white 203 nits.
    // A row with a UI draws opaque UI white over the scene: it must land at paper white whatever the scene is.
    [Theory]
    [InlineData(OutputEncoding.Pq, 80.0, false, 0.485857)]
    [InlineData(OutputEncoding.Pq, 100.0, false, 0.508078)]
    [InlineData(OutputEncoding.Pq, 203.0, false, 0.580689)]
    [InlineData(OutputEncoding.Pq, 1000.0, false, 0.751827)]
    [InlineData(OutputEncoding.Pq, 10000.0, false, 1.0)]
    [InlineData(OutputEncoding.Pq, 5000.0, true, 0.580689)]
    [InlineData(OutputEncoding.ScRgb, 203.0, false, 2.5375)]
    [InlineData(OutputEncoding.ScRgb, 1000.0, false, 12.5)]
    [InlineData(OutputEncoding.ScRgb, 0.0, true, 2.5375)]
    [InlineData(OutputEncoding.Srgb, 203.0, false, 1.0)]
    [InlineData(OutputEncoding.Srgb, 36.54, false, 0.461356)]
    [InlineData(OutputEncoding.Srgb, 400.0, true, 1.0)]
    [InlineData(OutputEncoding.SrgbByFormat, 36.54, false, 0.18)]
    public void Encode_GreyWithoutTonemapping_MatchesCpuReferencesAndUiWhiteIsPaperWhite(
        OutputEncoding encoding, double nits, bool opaqueUi, double expected)
    {
        var settings = new OutputSettings(encoding, PaperWhiteNits: 203f, PeakNits: 10000f, Tonemapper.Clip);
        var scene = (float)(nits / 203.0);
        var ui = opaqueUi ? new float4(1f, 1f, 1f, 1f) : default;

        var encoded = OutputColor.Encode(new float3(scene, scene, scene), ui, settings);

        var tolerance = encoding == OutputEncoding.ScRgb ? 1e-4 : 2e-6 + (0.5 / 1023);
        Assert.Equal(expected, encoded.X, tolerance);
        Assert.Equal(expected, encoded.Y, tolerance);
        Assert.Equal(expected, encoded.Z, tolerance);
    }

    // A calibration pattern is absolute luminance: the same signal at any paper white and with either tonemapper, so a
    // player compares the display's real peak with known levels. References from ST 2084 and scRGB's 80 nits per 1.0.
    [Theory]
    [InlineData(OutputEncoding.Pq, 1000.0, 0.751827)]
    [InlineData(OutputEncoding.Pq, 10000.0, 1.0)]
    [InlineData(OutputEncoding.Pq, 20000.0, 1.0)]
    [InlineData(OutputEncoding.ScRgb, 10000.0, 125.0)]
    [InlineData(OutputEncoding.ScRgb, 400.0, 5.0)]
    [InlineData(OutputEncoding.Srgb, 600.0, 1.0)]
    public void EncodeNits_AnyPaperWhiteAndTonemapper_IsTheAbsoluteLevel(OutputEncoding encoding, double nits, double expected)
    {
        float[] encoded =
        [
            OutputColor.EncodeNits((float)nits, new OutputSettings(encoding, 80f, 400f, Tonemapper.AgX)).X,
            OutputColor.EncodeNits((float)nits, new OutputSettings(encoding, 203f, 1000f, Tonemapper.Clip)).Y,
            OutputColor.EncodeNits((float)nits, new OutputSettings(encoding, 480f, 10000f, Tonemapper.AgX)).Z,
        ];

        var tolerance = encoding == OutputEncoding.ScRgb ? 1e-3 : 1e-5;
        Assert.All(encoded, channel => Assert.Equal(expected, channel, tolerance));
    }

    [Fact]
    public void AgX_AnyPeakFrom400To4000Nits_KeepsGreyRisesMonotonicallyAndReachesThePeakAtItsWhite()
    {
        Gen.Select(Gen.Float[400f, 4000f], Gen.Float[80f, 400f], Gen.Float[0f, 100f], Gen.Float[0f, 1f]).Sample((peak, paper, x, step) =>
        {
            var headroom = new OutputSettings(OutputEncoding.Pq, paper, peak).Headroom;

            Assert.Equal(OutputColor.MiddleGrey, OutputColor.AgXCurve(OutputColor.MiddleGrey, headroom), 1e-5f);
            Assert.Equal(headroom, OutputColor.AgXCurve(OutputColor.WhitePerHeadroom * headroom, headroom), headroom * 1e-4f);
            Assert.InRange(OutputColor.AgXCurve(x, headroom), 0f, headroom);
            Assert.True(OutputColor.AgXCurve(x + step, headroom) >= OutputColor.AgXCurve(x, headroom) - 1e-6f, "the curve never falls");

            // Grey stays grey through the inset and outset matrices.
            var grey = OutputColor.Tonemap(new float3(x, x, x), Tonemapper.AgX, headroom);
            Assert.Equal(grey.X, grey.Y, 1e-4f * MathF.Max(1f, grey.X));
            Assert.Equal(grey.X, grey.Z, 1e-4f * MathF.Max(1f, grey.X));
        });
    }

    // The Anime Shading Preset's curve keeps flat colours flat: grey below the shoulder is untouched, nothing passes the
    // peak, brighter grey never maps darker, and the channels keep their order, so a hue never turns into another.
    [Fact]
    public void AnimeCurve_AnyColourAndPeak_LeavesGreyBelowTheShoulderAloneStaysUnderThePeakAndKeepsChannelOrder()
    {
        Gen.Select(Gen.Float[1f, 20f], Gen.Float[0f, 50f], Gen.Float[0f, 1f], Gen.Float[0f, 1f]).Sample((headroom, x, g, b) =>
        {
            var mapped = OutputColor.Tonemap(new float3(x, x * g, x * g * b), Tonemapper.Anime, headroom);
            Assert.All((float[])[mapped.X, mapped.Y, mapped.Z], channel => Assert.InRange(channel, 0f, headroom));
            Assert.True(mapped.X >= mapped.Y - 1e-5f && mapped.Y >= mapped.Z - 1e-5f, $"{mapped} lost the order of its channels");

            var grey = OutputColor.AnimeCurve(new float3(x, x, x), headroom).X;
            Assert.True(OutputColor.AnimeCurve(new float3(x + 0.01f, x + 0.01f, x + 0.01f), headroom).X >= grey - 1e-6f, "the curve never falls");
            if (x <= OutputColor.AnimeShoulder * headroom)
            {
                Assert.Equal(x, grey, 1e-5f * MathF.Max(1f, x));
            }
        });
    }

    // CIE 191's mesopic weight is 0 (all rods) at 0.005 cd/m² and below, 1 (all cones) at 5 and above, and never falls in
    // between. Night vision keeps every colour's luminance at any exposure and strength, and changes nothing once the
    // eye or the pixel is photopic.
    [Fact]
    public void NightVision_AnyColourAndExposure_KeepsLuminanceAndFadesOutAboveFiveCandelas()
    {
        Assert.Equal(0f, OutputColor.MesopicWeight(0.005f));
        Assert.Equal(0f, OutputColor.MesopicWeight(1e-6f));
        Assert.Equal(1f, OutputColor.MesopicWeight(5f));
        Assert.Equal(1f, OutputColor.MesopicWeight(1e5f));

        // White paper at 0.05 cd/m²: moonlight's faint warmth is nearly gone, a fire's orange is still most of what is seen.
        var (moon, fire) = (new float3(1f, 0.8f, 0.6f), LocalLight.ColorOf(1_850));
        Assert.InRange(Kept(moon), 0.25f, 0.45f);
        Assert.InRange(Kept(fire), 0.5f, 0.75f);

        // With a torch in the hand, 0.2 cd/m² of its light scattered in the eye, even paper at a fortieth of that stays orange.
        Assert.InRange(Kept(fire, 0.005f, 0.2f), 0.65f, 0.8f);
        Assert.InRange(Kept(fire, 0.005f), 0f, 0.05f);

        // The ground a metre from a fire that is seen from the dark: 5 cd/m², held to a few stops over middle grey. It keeps
        // its colour as the bright ground it is; without knowing, night vision would take a good part.
        const float Night = 1f / (1.2f * 0.0625f), Start = 0.18f * 2.828f;
        var held = OutputColor.HoldColor(fire * (5f * Night / Luminance(fire)), Start);
        Assert.InRange(Orange(OutputColor.NightVision(held, Night, 1f, 0f, 1f, Start)), 0.85f, 1.01f);
        Assert.InRange(Orange(OutputColor.NightVision(held, Night, 1f)), 0.3f, 0.75f);

        // How far from grey a colour of the fire's hue lies, as a share of the fire's own.
        float Orange(float3 colour)
        {
            var grey = OutputColor.NightTint * (Luminance(colour) / Luminance(OutputColor.NightTint));
            var own = fire * (Luminance(colour) / Luminance(fire));
            return (colour - grey).Length() / (own - grey).Length();
        }

        // A game may let warm light keep more; what the moon lights doesn't change with it.
        Assert.InRange(Kept(fire, warm: 3f), 0.8f, 0.95f);
        Assert.Equal(Kept(moon), Kept(moon, warm: 3f), 1e-4f);

        // What is too dim for the eye's cones, such as a night's reddened horizon, keeps no more than the published fit
        // gives it, whatever a game sets, though the eye beside it is as awake as by a torch; from there on ever more.
        Assert.Equal(Dim(0.0004f, 1f), Dim(0.0004f, 3f), 1e-4f);
        Assert.True(Dim(0.001f, 3f) > Dim(0.001f, 1f) + 0.03f, "between the two it grows");
        Assert.True(Dim(0.003f, 3f) > Dim(0.001f, 3f) + 0.03f, "and is there in full at 0.003");
        Assert.Equal(Dim(0.004f, 3f), Dim(0.003f, 3f), 0.01f);

        float Dim(float level, float warm)
        {
            const float Scale = 0.18f / 0.0135f;
            var colour = fire * (level * Scale / Luminance(fire));
            var grey = OutputColor.NightTint * (Luminance(colour) / Luminance(OutputColor.NightTint));
            return (OutputColor.NightVision(colour, Scale, 1f, 0f, warm) - grey).Length() / (colour - grey).Length();
        }

        static float Kept(float3 colour, float level = 0.05f, float veil = 0f, float warm = 1f)
        {
            var paper = colour * (0.18f / Luminance(colour));
            var grey = OutputColor.NightTint * (0.18f / Luminance(OutputColor.NightTint));
            return (OutputColor.NightVision(paper, 0.18f / level, 1f, veil, warm) - grey).Length() / (paper - grey).Length();
        }

        var colour = Gen.Select(Gen.Float[0f, 50f], Gen.Float[0f, 50f], Gen.Float[0f, 50f]);
        Gen.Select(colour, Gen.Float[-6f, 17f], Gen.Float[0f, 1f], Gen.Float[0f, 2f]).Sample((rgb, ev100, strength, step) =>
        {
            var luminance = MathF.Exp((ev100 - 6f) * 0.5f);
            Assert.True(OutputColor.MesopicWeight(luminance * (1f + step)) >= OutputColor.MesopicWeight(luminance), "the weight never falls");

            var scene = new float3(rgb.Item1, rgb.Item2, rgb.Item3);
            var scale = (float)new Exposure(ev100).Scale;
            var night = OutputColor.NightVision(scene, scale, strength);
            Assert.Equal(Luminance(scene), Luminance(night), 2e-5f * MathF.Max(1f, Luminance(scene)));
            if (OutputColor.MesopicWeight(0.18f / scale) >= 1f)
            {
                Assert.Equal(scene, night);
            }
        });
    }

    // A fire's light on the ground, seen from the dark: more light is always brighter, a stop far past the start by a
    // quarter; two stops below the start nothing changes; and the hue never does.
    [Fact]
    public void HoldColor_AnyBrightness_KeepsTheHueAndRisesByAQuarterPastTheStart()
    {
        const float start = 0.18f * 2.828f;
        var fire = LocalLight.ColorOf(1_850);
        fire *= 1f / Luminance(fire);
        Gen.Float[-10f, 14f].Sample(stops =>
        {
            var held = OutputColor.HoldColor(fire * (start * MathF.Pow(2, stops)), start);
            var next = OutputColor.HoldColor(fire * (start * MathF.Pow(2, stops + 0.1f)), start);
            Assert.True(Luminance(next) > Luminance(held), "more light is brighter");
            Assert.Equal(fire.Y / fire.X, held.Y / held.X, 1e-4f);
            var shown = MathF.Log2(Luminance(held) / start);
            if (stops < -2)
            {
                Assert.Equal(stops, shown, 0.04f);
            }

            if (stops > 3)
            {
                Assert.Equal(stops * 0.25f, shown, 0.02f);
            }
        });
    }

    // Local exposure at contrast 1 and detail 1 is the identity whatever the grid says. Otherwise it moves the base
    // towards Middle Grey by the contrast, its highlights' above it and its shadows' below, and scales the detail.
    [Fact]
    public void LocalExposure_AnyPixelAndBase_IsTheIdentityAtContrastOneAndDetailOneAndScalesBaseAndDetailOtherwise()
    {
        Gen.Select(Gen.Float[-14f, 6f], Gen.Float[-14f, 6f], Gen.Float[0.2f, 1.5f], Gen.Float[0.2f, 1.5f], Gen.Float[0.2f, 2f])
            .Sample((pixel, baseLog, highlights, shadows, detail) =>
            {
                Assert.Equal(1f, OutputColor.LocalExposure(pixel, baseLog, 1f, 1f, 1f));

                var shifted = pixel + MathF.Log2(OutputColor.LocalExposure(pixel, baseLog, highlights, shadows, detail));
                var middle = MathF.Log2(OutputColor.MiddleGrey);
                var contrast = baseLog > middle ? highlights : shadows;
                Assert.Equal(middle + (contrast * (baseLog - middle)) + (detail * (pixel - baseLog)), shifted, 2e-3f);
            });
    }

    private static float Luminance(float3 c) => (0.2126f * c.X) + (0.7152f * c.Y) + (0.0722f * c.Z);
}
