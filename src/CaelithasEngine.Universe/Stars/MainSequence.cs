using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Universe.Stars;

/// <summary>A main-sequence star's luminosity, radius and temperature from its mass: Eker et al. 2018's relations.</summary>
/// <remarks>
/// <para>
/// Eker et al. 2018 (MNRAS 479, 5491), fitted to 509 detached eclipsing binaries from 0.179 to 31 solar masses: a
/// six-piece <c>log L = a log M + b</c> (their Table 4), <c>R = 0.438 M² + 0.479 M + 0.075</c> up to 1.5 solar masses
/// (Table 5), and <c>log T = −0.170 (log M)² + 0.888 log M + 3.671</c> above it. Below 1.5 solar masses the temperature
/// follows from <c>L = 4πR²σT⁴</c>; above, the radius does (<c>docs/research/star-systems.md</c>).
/// </para>
/// <para>
/// The pieces do not meet at their breaks: luminosity drops 15% at 0.72 solar masses, and the radius jumps 3% at 1.5.
/// Each break is blended linearly in log M over ±0.01 dex (±2.3% in mass), so the values rise with mass without a
/// jump. Outside 0.179 to 31 solar masses the end pieces are extended, a guess Eker does not make.
/// </para>
/// </remarks>
[Deterministic]
public static class MainSequence
{
    /// <summary>The smallest mass a star has: 0.08 solar masses, the hydrogen-burning limit, in kilograms.</summary>
    public const double MinMass = 0.08 * Star.SolarMass;

    /// <summary>The largest mass, 150 solar masses, in kilograms.</summary>
    public const double MaxMass = 150 * Star.SolarMass;

    private const double Ln10 = 2.302_585_092_994_045_7;
    private const double Blend = 0.01; // dex of log M on each side of a break
    private static readonly double LogSolarTemperature = DetMath.Log(Star.SolarTemperature) / Ln10;

    // Eker et al. 2018, Table 4: the upper mass of each piece, and log L = a log M + b.
    private static readonly double[] Breaks = [0.45, 0.72, 1.05, 2.4, 7];

    private static readonly double[] Slopes = [2.028, 4.572, 5.743, 4.329, 3.967, 2.865];

    private static readonly double[] Intercepts = [-0.976, -0.102, -0.007, 0.010, 0.093, 1.105];

    /// <summary>The main-sequence star of <paramref name="mass"/> kilograms, at age 0.</summary>
    /// <param name="mass">From <see cref="MinMass"/> to <see cref="MaxMass"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">The mass is outside that range.</exception>
    public static Star Of(double mass)
    {
        if (!(mass >= MinMass && mass <= MaxMass))
        {
            throw new ArgumentOutOfRangeException(nameof(mass), mass, "A star's mass is from 0.08 to 150 solar masses.");
        }

        var m = mass / Star.SolarMass;
        var logM = Log10(m);
        var logL = LogLuminosity(logM);

        // Radius below 1.5 solar masses (Table 5), from L and Eker's temperature above it, blended across 1.5.
        var logLow = Log10((((0.438 * m) + 0.479) * m) + 0.075);
        var logT = (((-0.170 * logM) + 0.888) * logM) + 3.671;
        var logHigh = (0.5 * logL) - (2 * (logT - LogSolarTemperature));
        var logR = Mix(logLow, logHigh, Weight(logM, Log10(1.5)));

        var luminosity = Pow10(logL);
        var radius = Pow10(logR);
        var temperature = Star.SolarTemperature * Math.Sqrt(Math.Sqrt(luminosity / (radius * radius)));
        return new Star(mass, luminosity * Star.SolarLuminosity, radius * Star.SolarRadius, temperature, StarStage.MainSequence, 0, mass);
    }

    /// <summary>The main-sequence lifetime of a star of <paramref name="mass"/> kilograms, in seconds: <c>10 Gyr (M/M☉)^−2.5</c>.</summary>
    public static double Lifetime(double mass) => 10 * Star.Gigayear * DetMath.Pow(mass / Star.SolarMass, -2.5);

    private static double LogLuminosity(double logM)
    {
        var breaks = Breaks;
        var piece = 0;
        while (piece < breaks.Length && logM > Log10(breaks[piece]))
        {
            piece++;
        }

        var value = Line(piece, logM);

        // Blend with the neighbouring piece inside ±Blend of a break.
        if (piece > 0)
        {
            var edge = Log10(breaks[piece - 1]);
            if (logM < edge + Blend)
            {
                value = Mix(Line(piece - 1, logM), value, Weight(logM, edge));
            }
        }

        if (piece < breaks.Length)
        {
            var edge = Log10(breaks[piece]);
            if (logM > edge - Blend)
            {
                value = Mix(value, Line(piece + 1, logM), Weight(logM, edge));
            }
        }

        return value;
    }

    private static double Line(int piece, double logM) => (Slopes[piece] * logM) + Intercepts[piece];

    // 0 below edge − Blend, 1 above edge + Blend, linear between.
    private static double Weight(double logM, double edge) => Math.Clamp((logM - (edge - Blend)) / (2 * Blend), 0, 1);

    private static double Mix(double low, double high, double weight) => low + ((high - low) * weight);

    private static double Log10(double x) => DetMath.Log(x) / Ln10;

    private static double Pow10(double x) => DetMath.Exp(x * Ln10);
}
