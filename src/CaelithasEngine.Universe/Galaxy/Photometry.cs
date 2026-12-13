using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe.Stars;

namespace CaelithasEngine.Universe.Galaxy;

/// <summary>How bright a star looks: its visual magnitude from its luminosity and temperature, and the light that reaches an observer.</summary>
/// <remarks>
/// <para>
/// A star's bolometric magnitude is <c>M_bol = 4.74 − 2.5 log10(L / L☉)</c> (IAU 2015 Resolution B2). Its visual (Johnson V)
/// magnitude is <c>M_V = M_bol − BC_V(T)</c>, with Flower 1996's bolometric correction as Torres 2010 (AJ 140, 1158,
/// Table 1) prints it, which gives the Sun −0.08 and peaks near 6,500 K. Hot stars put most of their light into the
/// ultraviolet and cool ones into the infrared, which is why a luminous O star looks a few magnitudes fainter than its
/// luminosity says. The fit is poor below 3,500 K (M dwarfs come out up to 1.7 magnitudes too faint) and is clamped to
/// 3,000–50,000 K.
/// </para>
/// <para>
/// A star of apparent visual magnitude 0 lights a surface facing it, outside any atmosphere, with 2.54e-6 lux (Allen
/// 1973, as quoted by Bara et al. 2017), so <c>m_V = −2.5 log10(E / lux) − 13.99</c>; sources differ by 0.2 magnitudes.
/// Magnitude 6.5, the naked-eye limit, is 6.5e-9 lux. Sources: <c>docs/research/galaxy-and-sky.md</c>.
/// </para>
/// </remarks>
[Deterministic]
public static class Photometry
{
    /// <summary>The Sun's absolute bolometric magnitude (IAU 2015 B2).</summary>
    public const double SolarBolometricMagnitude = 4.74;

    /// <summary><c>C</c> in <c>m_V = −2.5 log10(E / lux) + C</c>: a magnitude-0 star gives 2.54e-6 lux.</summary>
    public const double LuxZeroPoint = -13.99;

    /// <summary>The coolest temperature the bolometric correction is evaluated at, in kelvin; cooler stars use it.</summary>
    public const double MinTemperature = 3_000;

    /// <summary>The hottest temperature the bolometric correction is evaluated at, in kelvin; hotter stars use it.</summary>
    public const double MaxTemperature = 50_000;

    internal const double Ln10 = 2.302_585_092_994_045_7;

    // Torres 2010, Table 1: Flower 1996's BC_V = a + b x + c x² + … in x = log10 T, for x < 3.70, 3.70 to 3.90, above.
    private static readonly double[] Cool = [-0.190537291496456e5, 0.155144866764412e5, -0.421278819301717e4, 0.381476328422343e3];
    private static readonly double[] Mid = [-0.370510203809015e5, 0.385672629965804e5, -0.150651486316025e5, 0.261724637119416e4, -0.170623810323864e3];
    private static readonly double[] Hot = [-0.118115450538963e6, 0.137145973583929e6, -0.636233812100225e5, 0.147412923562646e5, -0.170587278406872e4, 0.788731721804990e2];

    /// <summary>The Sun's absolute visual magnitude, 4.82: its bolometric magnitude less its bolometric correction.</summary>
    public static double SolarVisualMagnitude { get; } = SolarBolometricMagnitude - BolometricCorrection(Star.SolarTemperature);

    /// <summary>The visual bolometric correction <c>BC_V = M_bol − M_V</c> at <paramref name="temperature"/> kelvin.</summary>
    public static double BolometricCorrection(double temperature)
    {
        var x = Log10(Math.Clamp(temperature, MinTemperature, MaxTemperature));
        var c = x < 3.70 ? Cool : x < 3.90 ? Mid : Hot;
        var sum = 0.0;
        for (var i = c.Length - 1; i >= 0; i--)
        {
            sum = (sum * x) + c[i];
        }

        return sum;
    }

    /// <summary>The absolute visual magnitude of a star of <paramref name="luminosity"/> watts at <paramref name="temperature"/> kelvin.</summary>
    /// <remarks>A dark star (luminosity 0) is <see cref="double.PositiveInfinity"/>.</remarks>
    public static double AbsoluteVisualMagnitude(double luminosity, double temperature) => luminosity > 0
        ? SolarBolometricMagnitude - (2.5 * Log10(luminosity / Star.SolarLuminosity)) - BolometricCorrection(temperature)
        : double.PositiveInfinity;

    /// <summary>The illuminance, in lux, from a star of apparent visual magnitude <paramref name="magnitude"/>.</summary>
    public static double Illuminance(double magnitude) => DetMath.Exp(-0.4 * Ln10 * (magnitude - LuxZeroPoint));

    /// <summary>The apparent visual magnitude of a star giving <paramref name="lux"/> lux.</summary>
    public static double Magnitude(double lux) => (-2.5 * Log10(lux)) + LuxZeroPoint;

    internal static double Log10(double x) => DetMath.Log(x) / Ln10;
}
