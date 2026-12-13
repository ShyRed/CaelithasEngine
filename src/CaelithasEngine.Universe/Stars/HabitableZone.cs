using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Universe.Stars;

/// <summary>A star's conservative Habitable Zone: from the runaway greenhouse limit out to the maximum greenhouse limit.</summary>
/// <remarks>
/// <para>
/// Kopparapu et al. 2013 (ApJ 765, 131), with the coefficients of its erratum (ApJ 770, 82, Table 3) for a planet of one
/// Earth mass: <c>S_eff = S☉ + aT + bT² + cT³ + dT⁴</c> with <c>T = Teff − 5780 K</c>, and the edge at
/// <c>√(L/L☉ / S_eff)</c> AU. For the Sun that is 0.98 to 1.69 AU (<c>docs/research/star-systems.md</c>).
/// </para>
/// <para>
/// The fits hold from 2,600 to 7,200 K on the main sequence. Outside, the edges are computed from the nearer end of that
/// range and <see cref="IsModelled"/> is false: a giant's or white dwarf's zone is not Kopparapu's.
/// </para>
/// </remarks>
/// <param name="Inner">The runaway greenhouse edge, in metres from the star.</param>
/// <param name="Outer">The maximum greenhouse edge, in metres from the star.</param>
/// <param name="IsModelled">Whether the star is on the main sequence and inside Kopparapu's 2,600 to 7,200 K.</param>
[Deterministic]
public readonly record struct HabitableZone(double Inner, double Outer, bool IsModelled)
{
    /// <summary>The coolest star Kopparapu's fits cover, in kelvin.</summary>
    public const double MinTemperature = 2_600;

    /// <summary>The hottest star Kopparapu's fits cover, in kelvin.</summary>
    public const double MaxTemperature = 7_200;

    private const double AstronomicalUnit = 149_597_870_700;

    /// <summary>The Habitable Zone of <paramref name="star"/>.</summary>
    public static HabitableZone Of(in Star star)
    {
        var temperature = Math.Clamp(star.Temperature, MinTemperature, MaxTemperature);
        var t = temperature - 5_780;
        var luminosity = star.Luminosity / Star.SolarLuminosity;

        // Erratum Table 3, runaway greenhouse and maximum greenhouse, 1 Earth mass.
        var runaway = Flux(t, 1.0385, 1.2456e-4, 1.4612e-8, -7.6345e-12, -1.7511e-15);
        var maximum = Flux(t, 0.3507, 5.9578e-5, 1.6707e-9, -3.0058e-12, -5.1925e-16);
        var modelled = star.Stage == StarStage.MainSequence && star.Temperature >= MinTemperature && star.Temperature <= MaxTemperature;
        return new HabitableZone(
            Math.Sqrt(luminosity / runaway) * AstronomicalUnit,
            Math.Sqrt(luminosity / maximum) * AstronomicalUnit,
            modelled);
    }

    /// <summary>Whether <paramref name="distance"/> metres from the star lies inside the zone.</summary>
    public bool Contains(double distance) => distance >= Inner && distance <= Outer;

    private static double Flux(double t, double sun, double a, double b, double c, double d) =>
        sun + (t * (a + (t * (b + (t * (c + (t * d)))))));
}
