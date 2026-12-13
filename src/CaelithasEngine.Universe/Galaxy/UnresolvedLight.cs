using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Universe.Galaxy;

/// <summary>
/// The Stellar Population's light by how bright its stars are: for a luminosity limit, the mean visual luminosity per
/// star of the stars fainter than it, and their light-weighted log temperature. The glow tiles take the light of stars
/// too faint to draw from it.
/// </summary>
/// <remarks>
/// Integrated over every Star Tier rectangle on a grid of 4 masses by 1 (main sequence), 32 (giants) or 8 (dead) ages,
/// into bins of 0.05 dex of luminosity. Built once, on first use, in about a millisecond.
/// </remarks>
[Deterministic]
internal static class UnresolvedLight
{
    private const double LogMin = -8;
    private const double Step = 0.05;
    private const int Bins = 320;

    private static readonly double[] Light = new double[Bins + 1];
    private static readonly double[] Colour = new double[Bins + 1];

    static UnresolvedLight()
    {
        var light = new double[Bins];
        var colour = new double[Bins];
        for (var i = 0; i < StarTiers.RectCount; i++)
        {
            ref readonly var rect = ref StarTiers.Rect(i);
            const int Masses = 4;
            var ages = rect.Kinds == TierRect.MainSequence ? 1 : (rect.Kinds & TierRect.Giant) != 0 ? 32 : 8;
            var weight = rect.Area / (Masses * ages);
            for (var a = 0; a < Masses; a++)
            {
                for (var b = 0; b < ages; b++)
                {
                    StarTiers.Light(i, (a + 0.5) / Masses, (b + 0.5) / ages, out var logLight, out var logTemperature);
                    if (double.IsNegativeInfinity(logLight))
                    {
                        continue;
                    }

                    var bin = (int)Math.Clamp(Math.Floor((logLight - LogMin) / Step), 0, Bins - 1);
                    var l = DetMath.Exp(logLight * Photometry.Ln10) * weight;
                    light[bin] += l;
                    colour[bin] += l * logTemperature;
                }
            }
        }

        for (var k = 0; k < Bins; k++)
        {
            Light[k + 1] = Light[k] + light[k];
            Colour[k + 1] = Colour[k] + colour[k];
        }
    }

    /// <summary>The mean visual luminosity per star, in solar units.</summary>
    public static double Total => Light[Bins];

    /// <summary>
    /// The light per star, in solar visual luminosities, of the stars fainter than 10^<paramref name="logLimit"/>, and
    /// that light times log10 of its stars' temperature.
    /// </summary>
    public static void Below(double logLimit, out double light, out double colour)
    {
        var position = (logLimit - LogMin) / Step;
        if (!(position > 0))
        {
            light = 0;
            colour = 0;
            return;
        }

        if (position >= Bins)
        {
            light = Light[Bins];
            colour = Colour[Bins];
            return;
        }

        var k = (int)position;
        var f = position - k;
        light = Light[k] + ((Light[k + 1] - Light[k]) * f);
        colour = Colour[k] + ((Colour[k + 1] - Colour[k]) * f);
    }
}
