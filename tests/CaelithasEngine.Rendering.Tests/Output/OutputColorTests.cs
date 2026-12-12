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
}
