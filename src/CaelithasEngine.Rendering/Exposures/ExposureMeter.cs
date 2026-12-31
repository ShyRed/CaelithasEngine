using System.Collections.Immutable;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Rendering.Exposures;

// The CPU half of auto exposure (docs/design/exposure.md): metering a Frame's luminance histogram, as exposure.slang
// fills it, and adapting the EV100 towards the metered one. Pure functions of their inputs; nothing allocates.
//
// The histogram counts pre-exposed luminance, Y = 0.2126 R + 0.7152 G + 0.0722 B of the Scene Target, by log2: bin 0
// holds black, NaN and infinity (never metered), and bins 1 to 127 have their centres evenly from MinLog2 to MaxLog2. A pixel splits its
// Weight between the two bins whose centres it lies between, in proportion, so the mean of bin centres is its exact log2
// luminance: a scene of a few flat colours meters without the bin-edge jumps that would make the exposure hunt.
// Values outside fall into the end bins. Pre-exposed values sit near Middle Grey whatever the exposure, so the fixed
// range follows the scene: 11.5 stops below grey and 8.5 above.
internal static class ExposureMeter
{
    public const int Bins = 128;
    public const float MinLog2 = -14f;
    public const float MaxLog2 = 6f;
    public const double MiddleGrey = 0.18;

    // What one pixel adds, split between two bins: 256 parts, so 4K's 8.3 million pixels fit a uint bin.
    public const uint Weight = 256;

    // Within this many EV of the target the exposure eases in exponentially; beyond it, it moves at its speed (Unreal's
    // exponential transition distance).
    public const double Transition = 1.5;

    // The shares of the picture, as log2, up to which a part lit by local lights doesn't count, and from which it counts in full. Below
    // the first a tower lit from inside, seen from afar, would already take the stars out of its night.
    private const double SmallestPart = -8;
    private const double WholePart = -4;

    // Bin i's centre is MinLog2 + (i - 0.5) BinWidth.
    private const double BinWidth = (MaxLog2 - MinLog2) / (Bins - 1);

    // The EV100 a Frame drawn at frameEv100 asks for: its trimmed mean of log luminance at Middle Grey, less the
    // compensation and the curve's at the scene's level against open light, within the clamp. openLuminance is what a
    // white surface on open level ground showed in that Frame, pre-exposed; 0, negative or not finite for none, when the
    // curve gives nothing. sunAltitude: the sun's over the horizon there, in radians, which picks the curve. localLights: whether local lights are in a scene with an Atmosphere, whose nights are
    // then exposed for them (LitTarget); no open light then means a night without a moon. holdColorStops: from where local light was
    // pressed before it was counted (PostEffects.HoldColorStops). False when the Frame has no lit pixel.
    [HotPath]
    public static bool TryMeter(ReadOnlySpan<uint> histogram, double frameEv100, AutoExposure settings, double openLuminance, bool localLights, out double ev100, double holdColorStops = 16, double sunAltitude = Math.PI / 2)
    {
        ev100 = 0;
        var total = 0.0;
        for (var i = 1; i < histogram.Length; i++)
        {
            total += histogram[i];
        }

        if (total == 0)
        {
            return false;
        }

        // A pre-exposed mean above Middle Grey asks for that many more EV: L = value · 1.2 · 2^EV, and the target puts it at
        // 0.18 · 1.2 · 2^target.
        var meanLog2 = MeanBetween(histogram, total * settings.LowPercentile, total * settings.HighPercentile);
        // Against a grey card in the open light, both pre-exposed alike, so the exposure cancels: the scene's level.
        var hasOpenLight = openLuminance > 0 && double.IsFinite(openLuminance);
        var curve = hasOpenLight ? CompensationAt(settings, meanLog2 - Math.Log2(MiddleGrey * openLuminance), sunAltitude) : 0;
        var target = frameEv100 + meanLog2 - Math.Log2(MiddleGrey) - settings.Compensation - curve;
        if (localLights)
        {
            target = Math.Max(target, LitTarget(histogram, total, frameEv100, settings, hasOpenLight ? openLuminance : 0, target, holdColorStops));
        }

        ev100 = Math.Clamp(target, settings.MinEv100, settings.MaxEv100);
        return true;
    }

    // What a night lit by local lights asks for: its brightest quarter at LocalLightStops. A mean of logs can't say that:
    // the black ground past a fire's reach pulls it down without end, and the fire's own circle blows out. It counts
    // fully up to a full moon's open light and not from twilight on, and only where that quarter outshines the open light.
    private static double LitTarget(ReadOnlySpan<uint> histogram, double total, double frameEv100, AutoExposure settings, double openLuminance, double metered, double holdColorStops)
    {
        // The open light's white in cd/m², out of the Frame's exposure: 1 up to 0.5, 0 from 16. With none at all, both
        // logs are minus infinity and both shares 1.
        var open = Math.Log2(openLuminance * 1.2) + frameEv100;
        var night = Math.Clamp((4 - open) / 5, 0, 1);
        if (night == 0)
        {
            return metered;
        }

        var litLog2 = MeanBetween(histogram, total * 0.72, total * 0.97);
        var outshines = Math.Clamp((litLog2 - Math.Log2(MiddleGrey * openLuminance) - 1) / 2, 0, 1);
        var lit = frameEv100 + litLog2 - Math.Log2(MiddleGrey) - settings.Compensation - settings.LocalLightStops;
        var target = metered + ((lit - metered) * night * outshines);

        // On top of what the clamp leaves of it.
        var asked = Math.Max(target, settings.MinEv100);
        var more = SmallPart(histogram, total, frameEv100, settings, openLuminance, asked, holdColorStops);
        return more > 0 ? asked + (night * more) : target;
    }

    // How much more a small lit part asks for, in EV over what is asked already: for each share of the picture, brightest first, how
    // far its mean lies over LocalLightMostStops, by how much such a share counts; the most of them. Brighter light or more of it
    // never asks for less, and nothing takes hold at once.
    [HotPath]
    private static double SmallPart(ReadOnlySpan<uint> histogram, double total, double frameEv100, AutoExposure settings, double openLuminance, double asked, double holdColorStops)
    {
        var grey = Math.Log2(MiddleGrey);
        var open = Math.Log2(MiddleGrey * openLuminance) + 2;
        var (weight, sum, most) = (0.0, 0.0, 0.0);
        for (var i = histogram.Length - 1; i > 0; i--)
        {
            // Past what firelight shows once its colour is held lie the moon and the stars, which it doesn't light.
            var stops = MinLog2 + ((i - 0.5) * BinWidth) - grey;
            var count = histogram[i] * Math.Clamp(6 - stops, 0, 1);
            if (count == 0)
            {
                continue;
            }

            if (stops + grey < open)
            {
                break;
            }

            weight += count;
            sum += count * Released(stops, holdColorStops);
            var share = Math.Clamp((Math.Log2(weight / total) - SmallestPart) / (WholePart - SmallestPart), 0, 1);
            if (share > 0)
            {
                most = Math.Max(most, share * share * (3 - (2 * share)) * ((sum / weight) + frameEv100 - settings.LocalLightMostStops - asked));
            }
        }

        return most;
    }

    // The stops over Middle Grey before OutputColor.HoldColor pressed them. Newton's steps on a curve that only bends one way.
    private static double Released(double stops, double start)
    {
        var held = stops - start;
        var x = Math.Max(held, 4 * held);
        for (var i = 0; i < 4; i++)
        {
            var power = Math.Exp(x * 2 * Math.Log(2));
            x -= (x - (0.375 * Math.Log2(1 + power)) - held) / (1 - (0.75 * power / (1 + power)));
        }

        return start + x;
    }

    // The mean bin centre over the weight ranked between two of its sums, counting a bin's part of that band.
    [HotPath]
    private static double MeanBetween(ReadOnlySpan<uint> histogram, double low, double high)
    {
        var below = 0.0;
        var sum = 0.0;
        var weight = 0.0;
        for (var i = 1; i < histogram.Length; i++)
        {
            var count = (double)histogram[i];
            var inBand = Math.Min(below + count, high) - Math.Max(below, low);
            if (inBand > 0)
            {
                sum += inBand * (MinLog2 + ((i - 0.5) * BinWidth));
                weight += inBand;
            }

            below += count;
        }

        return sum / weight;
    }

    // The stops at a scene's level against open light under a sun at that altitude: the low sun's curve, the day's, or a blend of
    // both. Neither rises or falls by more than 1 stop per EV, so the blend doesn't either.
    [HotPath]
    private static double CompensationAt(AutoExposure settings, double relativeEv, double sunAltitude)
    {
        var day = CurveAt(settings.CompensationCurve, relativeEv);
        if (settings.LowSunCurve is not { } low)
        {
            return day;
        }

        var high = Math.Clamp((sunAltitude - settings.LowSunAltitude) / (settings.HighSunAltitude - settings.LowSunAltitude), 0, 1);
        return ((1 - high) * CurveAt(low, relativeEv)) + (high * day);
    }

    // A compensation curve's stops at a scene's level against open light: linear between its points, flat past its
    // ends, 0 when empty.
    [HotPath]
    public static double CurveAt(ImmutableArray<ExposureCompensation> curve, double relativeEv)
    {
        if (curve.IsDefaultOrEmpty)
        {
            return 0;
        }

        if (relativeEv <= curve[0].RelativeEv)
        {
            return curve[0].Stops;
        }

        for (var i = 1; i < curve.Length; i++)
        {
            var (low, high) = (curve[i - 1], curve[i]);
            if (relativeEv <= high.RelativeEv)
            {
                return low.Stops + ((high.Stops - low.Stops) * (relativeEv - low.RelativeEv) / (high.RelativeEv - low.RelativeEv));
            }
        }

        return curve[^1].Stops;
    }

    // Moves ev100 towards target over the given seconds: at the side's speed until within Transition, then exponentially
    // with the same slope there. The closed form of d' = -speed · min(1, d / Transition), so any split of the time lands in
    // the same place. A top speed towards dark stretches Transition by as much, so the slope near the target stays.
    [HotPath]
    public static double Adapt(double ev100, double target, double seconds, AutoExposure settings)
    {
        var difference = target - ev100;
        if (difference == 0 || !(seconds > 0))
        {
            return ev100;
        }

        var speed = difference > 0 ? settings.LightAdaptationSpeed : settings.DarkAdaptationSpeed;
        var top = difference > 0 ? speed : settings.DarkAdaptationTopSpeed ?? speed;
        var transition = Transition * top / speed;
        var distance = Math.Abs(difference);
        var steady = Math.Max(0, (distance - transition) / top);
        if (seconds <= steady)
        {
            distance -= top * seconds;
        }
        else
        {
            distance = Math.Min(distance, transition) * Math.Exp(-speed * (seconds - steady) / Transition);
        }

        return target - (Math.Sign(difference) * distance);
    }
}
