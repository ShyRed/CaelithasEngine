using Brutal.Numerics;

namespace CaelithasEngine.Rendering.Atmospheres;

/// <summary>The light of the sun disc, the moon and the stars, in lux and cd/m²: the CPU twin of the <c>sky objects</c> pass.</summary>
/// <remarks>
/// <para>
/// The pass draws with these same formulas, before multipliers, transmittance and exposure. Sources and the reasons for
/// each choice: docs/research/sky-objects.md.
/// </para>
/// <list type="bullet">
/// <item><b>Sun:</b> Hestroffer and Magnan 1998's limb darkening <c>I(μ) = I(1) μ^α</c>, with α from their fit at 610,
/// 550 and 465 nm for red, green and blue; the disc's mean radiance keeps the sun's illuminance in every channel.</item>
/// <item><b>Moon:</b> <c>E = E_sun · p · (R/d)² · Φ(α)</c>, with p the geometric albedo and Φ the Moon's empirical phase
/// law (Allen), <c>10^(−0.4 (0.026 α + 4e−9 α⁴))</c> in degrees, which holds to 150°; past it Φ follows the
/// Lommel–Seeliger law down. The disc is shaded Lommel–Seeliger, <c>μ0 / (μ0 + μ)</c>, scaled so the disc sums to E.
/// The opposition surge is left out: about 20% within 0.25° of full, a few percent out to a few degrees.</item>
/// <item><b>Earthshine:</b> the home body as a Lambert sphere lit by the sun, seen from the moon at phase 180° − α.</item>
/// <item><b>Stars:</b> Hecht's contrast threshold <c>I = c (1 + √(k B))²</c> in Schaefer's constants, in lux and
/// cd/m²; a star fades in over a log₁₀ span of 0.8 about it.</item>
/// </list>
/// </remarks>
public static class SkyObjectLight
{
    /// <summary>Our sun's angular radius from Earth, 16′, in radians.</summary>
    public const double SunAngularRadius = 4.652e-3;

    /// <summary>Our moon's geometric albedo, 0.12 (NASA's Moon fact sheet).</summary>
    public const double LunarAlbedo = 0.12;

    /// <summary>Earth's geometric albedo, 0.434 (NASA's Earth fact sheet), for earthshine.</summary>
    public const double EarthAlbedo = 0.434;

    /// <summary>The default twinkle: a 20% swing in a star's light at the zenith.</summary>
    public const double DefaultTwinkle = 0.2;

    /// <summary>The limb darkening exponents α of <c>I(μ) = I(1) μ^α</c>, for red, green and blue.</summary>
    public static double3 LimbDarkening => new(0.455, 0.508, 0.605);

    // Hecht's constants in Schaefer's fit, converted to lux and cd/m² (docs/research/sky-objects.md, section 4): the
    // night branch below 4.71e-3 cd/m², the day branch above, blended over a decade.
    internal const double NightC = 1.706e-9;
    internal const double NightK = 3955;
    internal const double DayC = 4.808e-8;
    internal const double DayK = 0.3955;
    internal const double BranchLuminance = 4.71e-3;

    // Past this phase angle, in degrees, the empirical law turns up again: Φ follows Lommel–Seeliger instead.
    private const double LawLimit = 150;

    // The limb's μ is clamped here: μ^α has no light at the very edge, which the real sun has.
    private const double LimbFloor = 0.02;

    /// <summary>The moon's disc-integrated phase law Φ(α), 1 when full.</summary>
    /// <param name="phaseAngle">The angle at the moon between the sun and the observer, in radians: 0 full, π new.</param>
    public static double MoonPhaseLaw(double phaseAngle)
    {
        var degrees = Math.Abs(phaseAngle) * 180 / Math.PI;
        if (degrees <= LawLimit)
        {
            return Allen(degrees);
        }

        return Allen(LawLimit) * LommelSeeliger(degrees) / LommelSeeliger(LawLimit);
    }

    /// <summary>The illuminance a moon gives the observer outside any Atmosphere, in lux: <c>E_sun · p · sin²(radius) · Φ(α)</c>.</summary>
    /// <param name="sunIlluminance">The sun's illuminance at the moon, in lux.</param>
    /// <param name="albedo">The moon's geometric albedo.</param>
    /// <param name="angularRadius">The moon's angular radius from the observer, in radians.</param>
    /// <param name="phaseAngle">Its phase angle, in radians.</param>
    public static double MoonIlluminance(double sunIlluminance, double albedo, double angularRadius, double phaseAngle)
    {
        var size = Math.Sin(angularRadius);
        return sunIlluminance * albedo * size * size * MoonPhaseLaw(phaseAngle);
    }

    /// <summary>The luminance of a sunlit point of the moon, in cd/m²: Lommel–Seeliger, scaled so the disc sums to <see cref="MoonIlluminance"/>.</summary>
    /// <param name="sunIlluminance">The sun's illuminance at the moon, in lux.</param>
    /// <param name="albedo">The moon's geometric albedo.</param>
    /// <param name="phaseAngle">Its phase angle, in radians.</param>
    /// <param name="mu0">The cosine of the sun's angle from the point's normal; 0 or less is night.</param>
    /// <param name="mu">The cosine of the observer's angle from the point's normal.</param>
    public static double MoonLuminance(double sunIlluminance, double albedo, double phaseAngle, double mu0, double mu) =>
        mu0 <= 0 ? 0 : MoonScale(sunIlluminance, albedo, phaseAngle) * mu0 / (mu0 + mu);

    /// <summary>The illuminance earthshine gives the moon, in lux: the home body, a Lambert sphere, lit by the sun.</summary>
    /// <param name="sunIlluminance">The sun's illuminance at the home body, in lux.</param>
    /// <param name="homeAlbedo">The home body's geometric albedo.</param>
    /// <param name="homeAngularRadius">The home body's angular radius seen from the moon, in radians.</param>
    /// <param name="phaseAngle">The moon's phase angle seen from the home body, in radians; the home body's own is π minus it.</param>
    public static double EarthshineIlluminance(double sunIlluminance, double homeAlbedo, double homeAngularRadius, double phaseAngle)
    {
        var size = Math.Sin(homeAngularRadius);
        var beta = Math.PI - Math.Abs(phaseAngle);
        var lambert = (Math.Sin(beta) + ((Math.PI - beta) * Math.Cos(beta))) / Math.PI;
        return sunIlluminance * homeAlbedo * size * size * Math.Max(0, lambert);
    }

    /// <summary>The luminance of a point of the sun's disc per channel, in cd/m², for a sun of <paramref name="sunIlluminance"/> lux.</summary>
    /// <param name="sunIlluminance">The sun's illuminance, in lux; a white sun.</param>
    /// <param name="angularRadius">The disc's angular radius, in radians.</param>
    /// <param name="mu">The cosine of the angle between the sun's surface normal there and the line of sight: 1 at the centre, 0 at the limb.</param>
    public static double3 SunLuminance(double sunIlluminance, double angularRadius, double mu)
    {
        var centre = SunCentre(sunIlluminance, angularRadius);
        var m = Math.Max(mu, LimbFloor);
        var limb = LimbDarkening;
        return new double3(centre.X * Math.Pow(m, limb.X), centre.Y * Math.Pow(m, limb.Y), centre.Z * Math.Pow(m, limb.Z));
    }

    /// <summary>How visible a star is against the background luminance behind it: 0 below the contrast threshold, 1 above.</summary>
    /// <remarks>At a dark sky, 2e-4 cd/m², the threshold is magnitude 6.5; at 1 cd/m² it is magnitude 3.3.</remarks>
    /// <param name="starIlluminance">The star's illuminance at the observer, in lux.</param>
    /// <param name="backgroundLuminance">The sky's luminance behind it, in cd/m².</param>
    public static double StarVisibility(double starIlluminance, double backgroundLuminance)
    {
        var x = Math.Log10(Math.Max(starIlluminance, 1e-30) / StarThreshold(backgroundLuminance));
        var t = Math.Clamp((x + 0.3) / 0.8, 0, 1);
        return t * t * (3 - (2 * t));
    }

    /// <summary>The illuminance at which a star against <paramref name="backgroundLuminance"/> cd/m² is just seen, in lux (Hecht, Schaefer).</summary>
    public static double StarThreshold(double backgroundLuminance)
    {
        var b = Math.Max(backgroundLuminance, 0);
        var night = Math.Log10(NightC * Square(1 + Math.Sqrt(NightK * b)));
        var day = Math.Log10(DayC * Square(1 + Math.Sqrt(DayK * b)));
        var t = Math.Clamp((Math.Log10(Math.Max(b, 1e-30) / BranchLuminance) + 0.5) / 1.0, 0, 1);
        return Math.Pow(10, night + ((day - night) * t));
    }

    // The sun's centre luminance per channel: its mean, E / Ω, times (α + 2) / 2.
    internal static double3 SunCentre(double sunIlluminance, double angularRadius)
    {
        // 2π(1 − cos R), without the cancellation that makes it 0 for a tiny disc.
        var half = Math.Sin(angularRadius / 2);
        var solidAngle = 4 * Math.PI * half * half;
        var mean = sunIlluminance / solidAngle;
        var limb = LimbDarkening;
        return new double3(mean * (limb.X + 2) / 2, mean * (limb.Y + 2) / 2, mean * (limb.Z + 2) / 2);
    }

    // The moon's luminance per unit of mu0 / (mu0 + mu): (2p/π) E_sun Φ(α) / Φ_LS(α).
    internal static double MoonScale(double sunIlluminance, double albedo, double phaseAngle)
    {
        var degrees = Math.Min(Math.Abs(phaseAngle) * 180 / Math.PI, 179.9);
        return 2 * albedo / Math.PI * sunIlluminance * MoonPhaseLaw(phaseAngle) / LommelSeeliger(degrees);
    }

    // The disc-integrated phase law of a Lommel–Seeliger sphere, 1 when full and 0 when new.
    private static double LommelSeeliger(double degrees)
    {
        if (degrees < 1e-9)
        {
            return 1;
        }

        // Near new, tan(α/2) grows as the logarithm vanishes and their product rounds past 1: use the series,
        // 2δ²/3 with δ = (π − α)/2, within a relative 1e-6 of the law there; 0 at and past new.
        var a = degrees * Math.PI / 180;
        var delta = (Math.PI - a) / 2;
        if (delta < 1e-3)
        {
            return delta <= 0 ? 0 : 2 * delta * delta / 3;
        }

        return Math.Max(0, 1 - (Math.Sin(a / 2) * Math.Tan(a / 2) * Math.Log(1 / Math.Tan(a / 4))));
    }

    private static double Allen(double degrees) => Math.Pow(10, -0.4 * ((0.026 * degrees) + (4e-9 * degrees * degrees * degrees * degrees)));

    private static double Square(double x) => x * x;
}
