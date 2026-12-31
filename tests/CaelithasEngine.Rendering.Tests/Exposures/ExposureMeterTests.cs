using Brutal.Numerics;
using CaelithasEngine.Rendering.Exposures;
using CaelithasEngine.Rendering.Output;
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

    // Ground that fills the picture, by its stops against a grey card in the open light: salt of reflectance 0.6 lies 1.74 over it,
    // sand of 0.35 0.96, grass of 0.15 0.26 under it. By day grass shows at Middle Grey, sand a little over it and salt most of a stop,
    // as in photographs, and snow never more than one. At a low sun land as far above the open light is dark
    // land under a bright sky: the exposure goes with the sky, as it did when one curve counted all day. Dark ground doesn't
    // care, and a game that sets one curve keeps it at any sun.
    [Theory]
    [InlineData(3, 60, 1)]
    [InlineData(1.74, 60, 0.83)]
    [InlineData(0.96, 60, 0.31)]
    [InlineData(-0.26, 60, 0)]
    [InlineData(1.74, 16, 0.83)]
    [InlineData(1.74, 12, -0.35)]
    [InlineData(1.74, 8, -1.52)]
    [InlineData(1.74, 1, -1.52)]
    [InlineData(1.74, -20, -1.52)]
    [InlineData(-0.5, 60, 0)]
    [InlineData(-0.5, 1, 0)]
    [InlineData(-3, 60, -0.75)]
    [InlineData(-3, 1, -0.75)]
    public void Bright_ground_shows_bright_by_day_and_only_a_low_sun_darkens_it(double relativeEv, double sunDegrees, double expectedStops)
    {
        const double Open = 0.5;
        var histogram = new uint[ExposureMeter.Bins];
        Count(histogram, ExposureMeter.MiddleGrey * Open * Math.Pow(2, relativeEv), 100);
        var allDay = AutoExposure.Landscape with { CompensationCurve = AutoExposure.Landscape.LowSunCurve!.Value, LowSunCurve = null };
        AutoExposure.Landscape.Validate();

        Assert.Equal(expectedStops, Shown(AutoExposure.Landscape, sunDegrees), 0.12);
        Assert.Equal(Shown(AutoExposure.Landscape, 8), Shown(allDay, sunDegrees), 1e-9);
        Assert.Throws<ArgumentOutOfRangeException>(() => (allDay with { LowSunCurve = [new(0, 0), new(0.5, -1)] }).Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => (allDay with { LowSunAltitude = 0.3, HighSunAltitude = 0.3 }).Validate());

        double Shown(AutoExposure settings, double degrees)
        {
            Assert.True(ExposureMeter.TryMeter(histogram, 10, settings, Open, localLights: false, out var target, sunAltitude: degrees * Math.PI / 180));
            return Math.Log2(Open) + relativeEv + 10 - target;
        }
    }

    // A morning over salt, from night to a high sun, at the sample's pace (a day in 72 minutes) and ten times
    // faster, through the whole loop with its three Frames of delay: the exposure follows the light and the rule's end without a
    // jump or a swing. It opens a little while the rule ends, as the salt brightens faster in the picture than under the sun.
    [Theory]
    [InlineData(20)]
    [InlineData(200)]
    public void The_exposure_follows_a_rising_sun_over_salt_without_a_jump(double daySpeed)
    {
        const double Seconds = 1.0 / 60;
        var settings = AutoExposure.Landscape;
        var histogram = new uint[ExposureMeter.Bins];
        var drawnAt = new Queue<(double Ev, double Sun)>();
        var (ev, fastest, turns, way, last) = (double.NaN, 0.0, 0, 0, double.NaN);
        for (var sun = 0.0; sun < 50; sun += 360.0 / 86_400 * daySpeed * Seconds)
        {
            // The open light in EV100 of a grey card: the sun's by its height through the air, and the sky's.
            var sine = Math.Sin(sun * Math.PI / 180);
            var lux = (128_000 * sine * Math.Exp(-0.21 / (sine + 0.03))) + (800 + (17_000 * sine));
            var open = Math.Log2(lux / Math.PI / 1.2);
            if (double.IsNaN(ev))
            {
                ev = open + 1.74 + 1.52;
            }

            drawnAt.Enqueue((ev, sun));
            if (drawnAt.Count <= 3)
            {
                continue;
            }

            var (frameEv, frameSun) = drawnAt.Dequeue();
            histogram.AsSpan().Clear();
            var white = Math.Pow(2, open - frameEv);
            Count(histogram, 0.6 * white, 1_000);
            Assert.True(ExposureMeter.TryMeter(histogram, frameEv, settings, white, localLights: false, out var target, sunAltitude: frameSun * Math.PI / 180));
            ev = ExposureMeter.Adapt(ev, target, Seconds, settings);
            if (Math.Abs(ev - last) > 0.05)
            {
                var now = Math.Sign(ev - last);
                turns += way != 0 && now != way ? 1 : 0;
                (way, last) = (now, ev);
            }
            else if (double.IsNaN(last))
            {
                last = ev;
            }

            fastest = Math.Max(fastest, Math.Abs(target - ev));
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{daySpeed} times: at most {fastest:F3} EV behind, turns {turns} times");
        Assert.InRange(fastest, 0, 0.7);
        Assert.InRange(turns, 0, 2);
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

    // Walking up to a fire at night, from out of sight to all around: while it lights under a 250th of the picture, or stands
    // behind the camera, the picture meters as if it weren't there. From there on the exposure follows without a jump, and the more
    // is lit the darker it gets.
    [Theory]
    [InlineData(0)]
    [InlineData(0.002)]
    [InlineData(0.05)]
    [InlineData(0.25)]
    public void The_exposure_follows_how_much_of_a_night_a_local_light_lights_without_a_jump(double openLux)
    {
        const double frameEv = -4;
        const uint Pixels = 1 << 20;
        var settings = AutoExposure.Landscape with { MinEv100 = -4, MaxEv100 = 15 };
        var white = openLux / Math.PI * new Exposure(frameEv).Scale;
        var ground = Math.Max(0.2 * white, 1e-4 * Exposed(-4, frameEv));
        foreach (var level in (double[])[0.5, 5])
        {
            var last = double.NaN;
            for (var share = 1.0 / (1 << 16); share <= 1; share = Math.Min(share * 1.02, share + 0.001))
            {
                var histogram = new uint[ExposureMeter.Bins];
                var lit = (uint)(share * Pixels);
                Count(histogram, Held(Exposed(level, frameEv)), lit);
                Count(histogram, ground, Pixels - lit);
                Assert.True(ExposureMeter.TryMeter(histogram, frameEv, settings, white, localLights: true, out var target, HoldStops));
                Assert.True(ExposureMeter.TryMeter(histogram, frameEv, settings, white, localLights: false, out var without));
                if (share < 1.0 / 260)
                {
                    Assert.Equal(without, target, 1e-9);
                }

                Assert.False(Math.Abs(target - last) > 0.1 || target < last - 0.01, $"The exposure went from {last:0.00} to {target:0.00} where the light reaches {share:0.0000%} of the picture.");
                last = target;
            }
        }
    }

    // Walls round a fire that would show grey at EV100 5, seen from the dark: through a door they fill a sixteenth of the picture and
    // show as bright as LocalLightMostStops says. From afar they are less of it and stay brighter. Pressed or not as the Frame before
    // was darker or brighter, they ask for the same. Without that setting they run to white, and a moon beside them asks for nothing.
    [Theory]
    [InlineData(-4)]
    [InlineData(0)]
    [InlineData(3)]
    public void A_small_part_lit_by_a_local_light_shows_the_brighter_the_smaller_it_is(double frameEv)
    {
        const uint Pixels = 1 << 20;
        var settings = AutoExposure.Landscape with { MinEv100 = -4, MaxEv100 = 15 };
        Assert.Equal(2, Shown(Pixels / 16, settings), 0.3);
        Assert.InRange(Shown(Pixels / 64, settings), 4, 7);
        Assert.InRange(Shown(Pixels / 128, settings), 7, 8.7);
        Assert.Equal(9, Shown(Pixels / 512, settings), 0.01);
        Assert.Equal(0, Shown(Pixels / 16, settings with { LocalLightMostStops = 0 }), 0.3);
        Assert.Equal(9, Shown(Pixels / 16, settings with { LocalLightMostStops = double.PositiveInfinity }), 0.01);

        double Shown(uint lit, AutoExposure settings)
        {
            var histogram = new uint[ExposureMeter.Bins];
            Count(histogram, Held(Exposed(5, frameEv)), lit);
            Count(histogram, Exposed(-12, frameEv), Pixels - lit);
            Count(histogram, Exposed(20, frameEv), 500, (uint)(settings.SkyWeight * ExposureMeter.Weight));
            Assert.True(ExposureMeter.TryMeter(histogram, frameEv, settings, 0, localLights: true, out var target, HoldStops));
            return 5 - target;
        }
    }

    // A fire whose light swings by 30% eight times a second, through a door and all around: the picture doesn't pump with it.
    [Theory]
    [InlineData(6)]
    [InlineData(50)]
    public void A_flickering_fire_does_not_pump_the_picture(int litPercent)
    {
        const double Seconds = 1.0 / 60;
        var settings = AutoExposure.Landscape with { MinEv100 = -4, MaxEv100 = 15 };
        var drawnAt = new Queue<(double Ev, double Level)>();
        var (ev, low, high) = (-4.0, double.MaxValue, double.MinValue);
        for (var frame = 0; frame < 1_200; frame++)
        {
            drawnAt.Enqueue((ev, 5 + Math.Log2(1 + (0.3 * Math.Sin(2 * Math.PI * 8 * frame * Seconds)))));
            if (drawnAt.Count <= 3)
            {
                continue;
            }

            var (frameEv, level) = drawnAt.Dequeue();
            var histogram = new uint[ExposureMeter.Bins];
            Count(histogram, Held(Exposed(level, frameEv)), (uint)litPercent);
            Count(histogram, Exposed(-12, frameEv), (uint)(100 - litPercent));
            Assert.True(ExposureMeter.TryMeter(histogram, frameEv, settings, 0, localLights: true, out var target, HoldStops));
            ev = ExposureMeter.Adapt(ev, target, Seconds, settings);
            if (frame > 900)
            {
                (low, high) = (Math.Min(low, ev), Math.Max(high, ev));
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"EV100 {low:F2} to {high:F2}");
        Assert.InRange(high - low, 0, 0.1);
    }

    // Adapting is frame-rate independent: one step of t1 + t2 lands where a step of t1 then one of t2 does. It moves
    // towards the target, never past it, and never faster than the speed on that side.
    [Fact]
    public void Adapting_is_frame_rate_independent_and_never_overshoots()
    {
        Gen.Select(Gen.Double[-10, 20], Gen.Double[-10, 20], Gen.Double[0, 3], Gen.Double[0, 3], Gen.Double[1, 9]).Sample((ev, target, t1, t2, top) =>
        {
            var settings = new AutoExposure { DarkAdaptationTopSpeed = top };
            var once = ExposureMeter.Adapt(ev, target, t1 + t2, settings);
            var twice = ExposureMeter.Adapt(ExposureMeter.Adapt(ev, target, t1, settings), target, t2, settings);
            var speed = target > ev ? settings.LightAdaptationSpeed : top;
            return Math.Abs(once - twice) < 1e-9
                && Math.Abs(target - once) <= Math.Abs(target - ev) + 1e-12
                && (once - ev) * Math.Sign(target - ev) >= -1e-12
                && Math.Abs(once - ev) <= (speed * (t1 + t2)) + 1e-9;
        });
    }

    // The light step the plan measures, at 60 Frames a second with the default speeds: from within 0.1 EV of the old
    // target to within 0.1 EV of the new one. Lighter is faster than darker, as an eye adapts (docs/research/auto-exposure.md).
    // With a top speed the night past a fire's door is readable, half a stop off, after 4.4 s instead of 7.9, and a wood by day
    // comes as slowly as without.
    [Theory]
    [InlineData(10.0, 18.0, null, 0.1, 212)]
    [InlineData(18.0, 10.0, null, 0.1, 634)]
    [InlineData(3.75, -4.0, null, 0.5, 474)]
    [InlineData(3.75, -4.0, 3.0, 0.5, 263)]
    [InlineData(14.0, 11.95, null, 0.1, 277)]
    [InlineData(14.0, 11.95, 3.0, 0.1, 277)]
    public void A_light_step_converges_within_a_set_number_of_Frames(double from, double to, double? topSpeed, double within, int frames)
    {
        var settings = new AutoExposure { DarkAdaptationTopSpeed = topSpeed };
        var ev = from;
        var taken = 0;
        while (Math.Abs(ev - to) > within)
        {
            ev = ExposureMeter.Adapt(ev, to, 1.0 / 60, settings);
            taken++;
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{from} to {to} EV100: {taken} Frames at 60 Hz");
        Assert.InRange(taken, frames - 10, frames);
    }

    // Looking up from the land to a bright sky moves the exposure by over 2 EV at a low sun (#248), and by day by nearly as much, as
    // what is bright then shows bright (#451). Most of that comes in the last tenth of the
    // tilt, as a sky pixel counts a tenth. The whole loop at 60 Frames a second, the histogram three Frames old: over a
    // slow tilt up and down again the exposure never swings back, and held at any tilt, a horizon through the middle
    // among them, it settles on one value instead of hunting between the land's and the sky's. The land and the sky are
    // two flat tones each, the hardest case for bins: a real picture spreads over many.
    [Theory]
    [InlineData(5, 2)]
    [InlineData(12, 2)]
    [InlineData(60, 1.8)]
    public void A_slow_tilt_from_the_land_to_the_sky_never_makes_the_exposure_hunt(double sunDegrees, double atLeast)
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
                Assert.True(ExposureMeter.TryMeter(histogram, frameEv, settings, Exposed(13.8, frameEv) / ExposureMeter.MiddleGrey, localLights: false, out var target, sunAltitude: sunDegrees * Math.PI / 180));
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
        Assert.True(highest - lowest > atLeast, $"The tilt moves the exposure by only {highest - lowest:F2} EV.");
        Assert.InRange(back, 0, 0.12);
        Assert.InRange(restless, 0, 0.01);
    }

    // From how many stops over Middle Grey local light is pressed (PostEffects.HoldColorStops), and what is left of a luminance then.
    private const double HoldStops = 1.5;

    private static double Held(double luminance)
    {
        var held = OutputColor.HoldColor(new float3((float)luminance), (float)(ExposureMeter.MiddleGrey * Math.Pow(2, HoldStops)));
        return held.X;
    }

    // What shows as Middle Grey at the EV100 level, pre-exposed for a Frame.
    private static double Exposed(double level, double frameEv) => ExposureMeter.MiddleGrey * Math.Pow(2, level - frameEv);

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
