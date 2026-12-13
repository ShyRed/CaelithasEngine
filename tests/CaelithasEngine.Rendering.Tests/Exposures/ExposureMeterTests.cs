using CaelithasEngine.Rendering.Exposures;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Exposures;

// The CPU half of auto exposure, headless: metering a Frame's luminance histogram and adapting towards it. The GPU half
// (the histogram pass and its readback) is checked end to end in ExposureTests.
public sealed class ExposureMeterTests
{
    // A Frame drawn at EV100 10 whose pixels are grey, some of them far brighter or darker. The trimmed mean ignores a
    // sun disc in the brightest 5% and everything below the brightest quarter, such as unlit ground, and the metered EV
    // puts the mean at Middle Grey: one stop above it asks for one more EV. Within 0.12 EV: trimming a pixel split between
    // two bins leans towards one of them, by less than a bin (0.16 EV).
    [Theory]
    [InlineData(new[] { 100 }, new double[] { 0 }, 10.0)]
    [InlineData(new[] { 100 }, new double[] { 1 }, 11.0)]
    [InlineData(new[] { 96, 4 }, new double[] { -2, 14 }, 8.0)]
    [InlineData(new[] { 8, 92 }, new double[] { -12, 3 }, 13.0)]
    [InlineData(new[] { 50, 50 }, new double[] { -1, 1 }, 11.0)]
    public void The_meter_puts_the_trimmed_mean_at_Middle_Grey(int[] counts, double[] stopsFromGrey, double expectedEv)
    {
        var histogram = new uint[ExposureMeter.Bins];
        for (var i = 0; i < counts.Length; i++)
        {
            ExposureMeter.Add(histogram, ExposureMeter.MiddleGrey * Math.Pow(2, stopsFromGrey[i]), (uint)counts[i]);
        }

        // Black pixels (an empty View, say) are never metered.
        ExposureMeter.Add(histogram, 0, 1_000_000);

        Assert.True(ExposureMeter.TryMeter(histogram, frameEv100: 10, new AutoExposure { MinEv100 = -20, MaxEv100 = 30 }, out var metered));
        Assert.Equal(expectedEv, metered, 0.12);
    }

    [Fact]
    public void A_black_Frame_meters_nothing_and_the_clamp_bounds_any_other()
    {
        var histogram = new uint[ExposureMeter.Bins];
        ExposureMeter.Add(histogram, 0, 500);
        var settings = new AutoExposure { MinEv100 = -2, MaxEv100 = 4, Compensation = 1 };
        Assert.False(ExposureMeter.TryMeter(histogram, 10, settings, out _));

        ExposureMeter.Add(histogram, ExposureMeter.MiddleGrey, 10);
        Assert.True(ExposureMeter.TryMeter(histogram, 10, settings, out var metered));
        Assert.Equal(4, metered);
        Assert.True(ExposureMeter.TryMeter(histogram, -10, settings, out metered));
        Assert.Equal(-2, metered);
        Assert.True(ExposureMeter.TryMeter(histogram, 2, settings, out metered));
        Assert.Equal(1, metered, 0.12);   // compensation +1 is one stop brighter: one EV lower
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
}
