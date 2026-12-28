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
        var meters = ExposureMeter.TryMeter(histogram, frameEv100: 10, settings, openLuminance: 0, localLights: false, out var metered);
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

        Assert.True(ExposureMeter.TryMeter(histogram, frameEv100: 10, settings, openLuminance, localLights: false, out var metered));
        Assert.Equal(expectedEv, metered, 0.12);
        Assert.Throws<ArgumentOutOfRangeException>(() => (settings with { CompensationCurve = [new(-2, -2), new(-1, 0)] }).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => (settings with { CompensationCurve = [new(0, 0), new(0.5, -1)] }).Validate());
    }

    // A fire at night: its circle shows a stop under grey however much of the picture past it is black, where a mean of logs
    // alone opens the exposure until the circle blows out. By day, or without a local light, the same picture meters as ever.
    [Theory]
    [InlineData(0, 40, true)]
    [InlineData(0.002, 40, true)]
    [InlineData(0.002, 70, true)]
    [InlineData(0.25, 40, true)]
    [InlineData(0.002, 40, false)]
    [InlineData(20_000, 40, true)]
    public void A_night_lit_by_a_local_light_is_exposed_for_the_lit_part(double openLux, int litPercent, bool localLights)
    {
        const double frameEv = -2;
        var settings = AutoExposure.Landscape with { MinEv100 = -10 };
        var white = openLux / Math.PI * new Exposure(frameEv).Scale;
        var lit = 8 * Math.Max(white, 0.01);
        var histogram = new uint[ExposureMeter.Bins];
        Count(histogram, lit, (uint)litPercent);
        Count(histogram, 1e-3 * lit, (uint)(100 - litPercent));

        Assert.True(ExposureMeter.TryMeter(histogram, frameEv, settings, white, localLights, out var target));
        Assert.True(ExposureMeter.TryMeter(histogram, frameEv, settings, white, localLights: false, out var without));
        var shown = Math.Log2(lit / ExposureMeter.MiddleGrey) + frameEv - target;
        if (localLights && openLux < 1)
        {
            Assert.Equal(settings.LocalLightStops, shown, 0.12);
            Assert.True(target >= without, "The light's own rule never opens the exposure.");
        }
        else
        {
            Assert.Equal(without, target);
        }
    }

    // Walking up to a fire at night, from out of sight to all around: while it lights under 3% of the picture, or stands
    // behind the camera, the picture meters as if it weren't there, and from there on the exposure follows without a jump.
    [Theory]
    [InlineData(0)]
    [InlineData(0.002)]
    [InlineData(0.05)]
    [InlineData(0.25)]
    public void The_exposure_follows_how_much_of_a_night_a_local_light_lights_without_a_jump(double openLux)
    {
        const double frameEv = -4;
        var settings = AutoExposure.Landscape with { MinEv100 = -4, MaxEv100 = 15 };
        var white = openLux / Math.PI * new Exposure(frameEv).Scale;
        var lit = 0.3 * new Exposure(frameEv).Scale;
        var ground = Math.Max(0.2 * white, 1e-4 * lit);
        var last = double.NaN;
        for (var share = 0; share <= 1000; share++)
        {
            var histogram = new uint[ExposureMeter.Bins];
            Count(histogram, lit, (uint)share);
            Count(histogram, ground, (uint)(1000 - share));
            Assert.True(ExposureMeter.TryMeter(histogram, frameEv, settings, white, localLights: true, out var target));
            Assert.True(ExposureMeter.TryMeter(histogram, frameEv, settings, white, localLights: false, out var without));
            if (share <= 30)
            {
                Assert.Equal(without, target, 1e-9);
            }

            Assert.False(Math.Abs(target - last) > 0.1, $"The exposure jumped by {target - last:0.00} EV where the light reaches {share / 10.0:0.0}% of the picture.");
            last = target;
        }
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

    // Looking up from the land to a bright sky moves the exposure by over 2 EV (#248), most of it in the last tenth of the
    // tilt, as a sky pixel counts a tenth. The whole loop at 60 Frames a second, the histogram three Frames old: over a
    // slow tilt up and down again the exposure never swings back, and held at any tilt, a horizon through the middle
    // among them, it settles on one value instead of hunting between the land's and the sky's. The land and the sky are
    // two flat tones each, the hardest case for bins: a real picture spreads over many.
    [Fact]
    public void A_slow_tilt_from_the_land_to_the_sky_never_makes_the_exposure_hunt()
    {
        const double Seconds = 1.0 / 60;
        const int Steps = 40;
        var settings = AutoExposure.Landscape;
        var histogram = new uint[ExposureMeter.Bins];
        var drawnAt = new Queue<(double Ev, double Sky)>();
        var ev = 12.0;
        var (lowest, highest, back, restless) = (double.MaxValue, double.MinValue, 0.0, 0.0);
        for (var step = 0; step <= 2 * Steps; step++)
        {
            var up = step <= Steps;
            var sky = (up ? step : (2 * Steps) - step) / (double)Steps;
            var (furthest, settledLow, settledHigh) = (ev, double.MaxValue, double.MinValue);
            for (var frame = 0; frame < 900; frame++)
            {
                drawnAt.Enqueue((ev, sky));
                if (drawnAt.Count <= 3)
                {
                    continue;
                }

                // Scene levels as the EV100 that puts each at Middle Grey: shaded grass and trees, blue sky and sunlit
                // cloud, under an open light of 13.8, as measured at the sample's Meadow.
                var (frameEv, frameSky) = drawnAt.Dequeue();
                histogram.AsSpan().Clear();
                var skyWeight = (uint)Math.Round(settings.SkyWeight * ExposureMeter.Weight);
                Count(histogram, Exposed(12.9, frameEv), (uint)(7_000 * (1 - frameSky)));
                Count(histogram, Exposed(11.3, frameEv), (uint)(3_000 * (1 - frameSky)));
                Count(histogram, Exposed(14.0, frameEv), (uint)(6_000 * frameSky), skyWeight);
                Count(histogram, Exposed(16.4, frameEv), (uint)(4_000 * frameSky), skyWeight);
                Assert.True(ExposureMeter.TryMeter(histogram, frameEv, settings, Exposed(13.8, frameEv) / ExposureMeter.MiddleGrey, localLights: false, out var target));
                ev = ExposureMeter.Adapt(ev, target, Seconds, settings);
                if (step is not 0)
                {
                    furthest = up ? Math.Max(furthest, ev) : Math.Min(furthest, ev);
                    back = Math.Max(back, Math.Abs(furthest - ev));
                }

                if (frame >= 780)
                {
                    (settledLow, settledHigh) = (Math.Min(settledLow, ev), Math.Max(settledHigh, ev));
                }
            }

            restless = Math.Max(restless, settledHigh - settledLow);
            (lowest, highest) = (Math.Min(lowest, ev), Math.Max(highest, ev));
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"EV100 {lowest:F2} to {highest:F2}, swings back {back:F3} EV, moves {restless:F4} EV in a tilt's last 2 s");
        Assert.True(highest - lowest > 2, $"The tilt moves the exposure by only {highest - lowest:F2} EV.");
        Assert.InRange(back, 0, 0.12);
        Assert.InRange(restless, 0, 0.01);

        static double Exposed(double level, double frameEv) => ExposureMeter.MiddleGrey * Math.Pow(2, level - frameEv);
    }

    // Counts pixels of a pre-exposed luminance into the histogram as exposure.slang's count does, so the meter can be
    // fed scenes headless. The GPU tests check the shader end to end through the metered exposure.
    private static void Count(Span<uint> histogram, double luminance, uint pixels, uint weight = ExposureMeter.Weight)
    {
        if (!double.IsFinite(luminance) || !(luminance > 0))
        {
            histogram[0] += pixels * weight;
            return;
        }

        // Bin i's centre is MinLog2 + (i - 0.5) bins.
        const double BinWidth = (ExposureMeter.MaxLog2 - ExposureMeter.MinLog2) / (ExposureMeter.Bins - 1);
        var x = ((Math.Log2(luminance) - ExposureMeter.MinLog2) / BinWidth) + 0.5;
        if (x <= 1)
        {
            histogram[1] += pixels * weight;
            return;
        }

        if (x >= ExposureMeter.Bins - 1)
        {
            histogram[ExposureMeter.Bins - 1] += pixels * weight;
            return;
        }

        var bin = (int)Math.Floor(x);
        var upper = (uint)Math.Round((x - bin) * weight);
        histogram[bin] += pixels * (weight - upper);
        histogram[bin + 1] += pixels * upper;
    }
}
