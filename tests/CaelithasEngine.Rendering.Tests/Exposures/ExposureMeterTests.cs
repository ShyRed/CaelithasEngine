using CaelithasEngine.Rendering.Exposures;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Exposures;

// The CPU half of auto exposure, headless: metering a Frame's luminance histogram and adapting towards it. The GPU half
// (the histogram pass and its readback) is checked end to end in ExposureTests.
public sealed class ExposureMeterTests
{
    // A Frame drawn at EV100 10 whose pixels are grey, some of them far brighter or darker. The trimmed mean ignores a
    // sun disc in the brightest 10% and a black corner in the darkest 10%, weighs what lies between alike, so bright
    // clouds over half the picture do not expose for themselves alone (#248), and the metered EV puts the mean at Middle
    // Grey: one stop above it asks for one more EV, and a compensation of +1 one less. The clamp
    // bounds the result, and a Frame with only black or broken pixels meters nothing. Within 0.12 EV: trimming
    // a pixel split between two bins leans towards one of them, by less than a bin (0.16 EV).
    [Theory]
    [InlineData(new[] { 100 }, new double[] { 0 }, 0.0, 10.0)]
    [InlineData(new[] { 100 }, new double[] { 1 }, 0.0, 11.0)]
    [InlineData(new[] { 96, 4 }, new double[] { -2, 14 }, 0.0, 8.0)]
    [InlineData(new[] { 8, 92 }, new double[] { -12, 3 }, 0.0, 13.0)]
    [InlineData(new[] { 50, 50 }, new double[] { -1, 1 }, 0.0, 10.0)]
    [InlineData(new[] { 100 }, new double[] { 0 }, 1.0, 9.0)]
    [InlineData(new[] { 100 }, new double[] { 25 }, 0.0, 15.0)]
    [InlineData(new[] { 100 }, new double[] { -25 }, 0.0, 5.0)]
    [InlineData(new int[0], new double[0], 0.0, null)]
    public void The_meter_puts_the_trimmed_mean_at_Middle_Grey_within_the_clamp(int[] counts, double[] stopsFromGrey, double compensation, double? expectedEv)
    {
        var histogram = new uint[ExposureMeter.Bins];
        for (var i = 0; i < counts.Length; i++)
        {
            Count(histogram, ExposureMeter.MiddleGrey * Math.Pow(2, stopsFromGrey[i]), (uint)counts[i]);
        }

        // Black pixels (an empty View, say) and NaN or infinite ones are never metered.
        Count(histogram, 0, 1_000_000);
        Count(histogram, double.NaN, 1_000);
        Count(histogram, double.PositiveInfinity, 1_000);

        // Out of range values fall into the end bins: 25 stops either way meters 9 to 11 stops off, so the clamp bites.
        var settings = new AutoExposure { MinEv100 = 5, MaxEv100 = 15, Compensation = compensation };
        var meters = ExposureMeter.TryMeter(histogram, frameEv100: 10, settings, openLuminance: 0, out var metered);
        Assert.Equal(expectedEv is not null, meters);
        Assert.Equal(expectedEv ?? 0, metered, 0.12);
    }

    // A compensation curve keeps a darker scene darker (N9c): it reads the scene against a grey card in the open light,
    // what a white surface on open level ground showed in the Frame. The forest curve holds the exposure at the open
    // ground's while the scene darkens up to 2 EV below it, as a forest's shade does, then follows it 2 stops under grey;
    // a scene as bright as open ground or brighter, at noon or at dawn alike, meters as without it. A dimmer open light
    // moves the scene's level, not the exposure's. Without an open light (no Atmosphere) the curve gives nothing. A slope
    // past 1 stop per EV either way would meter a brighter scene darker or let the meter's lean make it hunt: refused.
    [Theory]
    [InlineData(1.0, 1.0, 11.0)]
    [InlineData(0.0, 1.0, 10.0)]
    [InlineData(-1.0, 1.0, 10.0)]
    [InlineData(-2.0, 1.0, 10.0)]
    [InlineData(-4.0, 1.0, 8.0)]
    [InlineData(-1.0, 0.5, 9.0)]
    [InlineData(-2.0, 0.0, 8.0)]
    [InlineData(-2.0, double.NaN, 8.0)]
    public void A_compensation_curve_holds_the_exposure_while_the_scene_darkens_against_the_open_light(double stopsFromGrey, double openLuminance, double expectedEv)
    {
        var histogram = new uint[ExposureMeter.Bins];
        Count(histogram, ExposureMeter.MiddleGrey * Math.Pow(2, stopsFromGrey), 100);
        var settings = new AutoExposure { CompensationCurve = [new(-2, -2), new(0, 0)] };
        settings.Validate();

        Assert.True(ExposureMeter.TryMeter(histogram, frameEv100: 10, settings, openLuminance, out var metered));
        Assert.Equal(expectedEv, metered, 0.12);
        Assert.Throws<ArgumentOutOfRangeException>(() => (settings with { CompensationCurve = [new(-2, -2), new(-1, 0)] }).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => (settings with { CompensationCurve = [new(0, 0), new(0.5, -1)] }).Validate());
    }

    // Adapting is frame-rate independent: one step of t1 + t2 lands where a step of t1 then one of t2 does. It moves
    // towards the target, never past it, and never faster than the speed on that side.
    [Fact]
    public void Adapting_is_frame_rate_independent_and_never_overshoots()
    {
        var settings = new AutoExposure();
        Gen.Select(Gen.Double[-10, 20], Gen.Double[-10, 20], Gen.Double[0, 3], Gen.Double[0, 3]).Sample((ev, target, t1, t2) =>
        {
            var once = ExposureMeter.Adapt(ev, target, t1 + t2, settings);
            var twice = ExposureMeter.Adapt(ExposureMeter.Adapt(ev, target, t1, settings), target, t2, settings);
            var speed = target > ev ? settings.LightAdaptationSpeed : settings.DarkAdaptationSpeed;
            return Math.Abs(once - twice) < 1e-9
                && Math.Abs(target - once) <= Math.Abs(target - ev) + 1e-12
                && (once - ev) * Math.Sign(target - ev) >= -1e-12
                && Math.Abs(once - ev) <= (speed * (t1 + t2)) + 1e-9;
        });
    }

    // The light step the plan measures, at 60 Frames a second with the default speeds: from within 0.1 EV of the old
    // target to within 0.1 EV of the new one. Lighter is faster than darker, as an eye adapts (docs/research/auto-exposure.md).
    [Theory]
    [InlineData(10.0, 18.0, 212)]
    [InlineData(18.0, 10.0, 634)]
    public void An_eight_stop_light_step_converges_within_a_set_number_of_Frames(double from, double to, int frames)
    {
        var settings = new AutoExposure();
        var ev = from;
        var taken = 0;
        while (Math.Abs(ev - to) > 0.1)
        {
            ev = ExposureMeter.Adapt(ev, to, 1.0 / 60, settings);
            taken++;
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{from} to {to} EV100: {taken} Frames at 60 Hz");
        Assert.InRange(taken, frames - 10, frames);
    }

    // Counts pixels of a pre-exposed luminance into the histogram as exposure.slang's count does, so the meter can be
    // fed scenes headless. The GPU tests check the shader end to end through the metered exposure.
    private static void Count(Span<uint> histogram, double luminance, uint pixels)
    {
        if (!double.IsFinite(luminance) || !(luminance > 0))
        {
            histogram[0] += pixels * ExposureMeter.Weight;
            return;
        }

        // Bin i's centre is MinLog2 + (i - 0.5) bins.
        const double BinWidth = (ExposureMeter.MaxLog2 - ExposureMeter.MinLog2) / (ExposureMeter.Bins - 1);
        var x = ((Math.Log2(luminance) - ExposureMeter.MinLog2) / BinWidth) + 0.5;
        if (x <= 1)
        {
            histogram[1] += pixels * ExposureMeter.Weight;
            return;
        }

        if (x >= ExposureMeter.Bins - 1)
        {
            histogram[ExposureMeter.Bins - 1] += pixels * ExposureMeter.Weight;
            return;
        }

        var bin = (int)Math.Floor(x);
        var upper = (uint)Math.Round((x - bin) * ExposureMeter.Weight);
        histogram[bin] += pixels * (ExposureMeter.Weight - upper);
        histogram[bin + 1] += pixels * upper;
    }
}
