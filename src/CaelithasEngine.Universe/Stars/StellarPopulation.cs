using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Universe.Stars;

/// <summary>The present-day stellar population: what kind of star a Seed gives, shared by Star Systems and the Galaxy.</summary>
/// <remarks>
/// <para>
/// A star's initial mass comes from Kroupa 2001's IMF (MNRAS 322, 231, equation 2) from 0.08 to 150 solar masses:
/// <c>ξ ∝ m^−1.3</c> below 0.5 and <c>m^−2.3</c> above, drawn by inverting each segment's CDF. Brown dwarfs are not
/// stars here. Its age is uniform over <see cref="FormationSpan"/>, a steady star formation rate, which is the lifetime
/// weighting: a star outlives <see cref="MainSequence.Lifetime"/> and leaves the main sequence. It is then a
/// <see cref="StarStage.Giant"/> for <see cref="GiantShare"/> of that lifetime, and after that a <see cref="StarStage.WhiteDwarf"/>, or a
/// <see cref="StarStage.Remnant"/> above 8 solar masses. Without the weighting, stars of 8 solar masses would come
/// out 200 times too common (<c>docs/research/orbits-and-star-systems.md</c>).
/// </para>
/// <para>
/// Giants are coarse: at least the red clump's 50 L☉, twice their main-sequence luminosity, at 4,600 K (3,800 K for
/// supergiants). White dwarfs are 0.6 solar masses and Earth-sized, and fade by Mestel's cooling,
/// <c>L ∝ t^−7/5</c>. The Galaxy's sky count calibrated the giants' share (M2 slice 6). Sources and their checks:
/// <c>docs/research/star-systems.md</c>.
/// </para>
/// </remarks>
[Deterministic]
public static class StellarPopulation
{
    /// <summary>How long the population has been forming stars at a steady rate, in seconds: 10 Gyr.</summary>
    public const double FormationSpan = 10 * Star.Gigayear;

    /// <summary>The share of its main-sequence lifetime a star spends as a giant: 15%.</summary>
    /// <remarks>
    /// Calibrated by the Galaxy's sky (M2 slice 6): with the physical Milky Way it gives about 9,800 stars brighter than
    /// visual magnitude 6.5, 45% of them giants, against the Bright Star Catalogue's 9,096 and about half (0.1 gave 7,600).
    /// Stars of 1 to 3 solar masses spend 10% to 20% of their main-sequence life as subgiants, giants and clump stars.
    /// </remarks>
    public const double GiantShare = 0.15;

    private const double Lower = 0.08;
    private const double Break = 0.5;
    private const double Upper = 150;

    // The two Kroupa segments' shares of all stars: ∫ m^−1.3 from 0.08 to 0.5, and 0.5 ∫ m^−2.3 from 0.5 to 150.
    private static readonly double LowCount = (DetMath.Pow(Lower, -0.3) - DetMath.Pow(Break, -0.3)) / 0.3;
    private static readonly double HighCount = Break * (DetMath.Pow(Break, -1.3) - DetMath.Pow(Upper, -1.3)) / 1.3;

    /// <summary>The star a Seed gives: its initial mass, age and stage, and the light, size and temperature that follow.</summary>
    /// <param name="seed">The star's Seed, such as one derived from its Star Id.</param>
    public static Star Sample(Seed seed)
    {
        var mass = InitialMass(seed.Derive("mass").ToUnitDouble());
        var age = seed.Derive("age").ToUnitDouble() * FormationSpan;
        return AtAge(mass, age);
    }

    /// <summary>The star that formed with <paramref name="initialMass"/> kilograms, <paramref name="age"/> seconds ago.</summary>
    /// <param name="initialMass">From <see cref="MainSequence.MinMass"/> to <see cref="MainSequence.MaxMass"/>.</param>
    /// <param name="age">Seconds since it formed; not negative.</param>
    /// <exception cref="ArgumentOutOfRangeException">The mass is out of range, or the age negative or not finite.</exception>
    public static Star AtAge(double initialMass, double age)
    {
        if (!(age >= 0) || !double.IsFinite(age))
        {
            throw new ArgumentOutOfRangeException(nameof(age), age, "A star's age must be finite and not negative.");
        }

        var star = MainSequence.Of(initialMass);
        var life = MainSequence.Lifetime(initialMass);
        if (age < life)
        {
            return star with { Age = age };
        }

        var m = initialMass / Star.SolarMass;
        if (age < life * (1 + GiantShare))
        {
            var luminosity = Math.Max(50, 2 * star.Luminosity / Star.SolarLuminosity);
            var temperature = m < 8 ? 4_600.0 : 3_800.0;
            return new Star(initialMass, luminosity * Star.SolarLuminosity, RadiusOf(luminosity, temperature) * Star.SolarRadius, temperature, StarStage.Giant, age, initialMass);
        }

        if (m < 8)
        {
            // 0.6 M☉, the observed peak, at 0.0125 R☉; Mestel's cooling for carbon: L/L☉ = (M/M☉) (1e8 yr / (12 t))^1.4.
            const double mass = 0.6;
            const double radius = 0.0125;
            var cooling = Math.Max((age - (life * (1 + GiantShare))) / Star.Gigayear, 0.01);
            var luminosity = mass * DetMath.Pow(0.1 / (12 * cooling), 1.4);
            var temperature = Star.SolarTemperature * Math.Sqrt(Math.Sqrt(luminosity / (radius * radius))); // T☉ (L/R²)^¼, solar units
            return new Star(mass * Star.SolarMass, luminosity * Star.SolarLuminosity, radius * Star.SolarRadius, temperature, StarStage.WhiteDwarf, age, initialMass);
        }

        // A neutron star of 1.4 M☉ and 12 km below 20 M☉; above, a black hole of a quarter the mass, at its Schwarzschild radius.
        var remnant = m < 20 ? 1.4 * Star.SolarMass : 0.25 * initialMass;
        var size = m < 20 ? 12_000 : 2 * Rails.Orbit.GravitationalConstant * remnant / (SpeedOfLight * SpeedOfLight);
        return new Star(remnant, 0, size, 0, StarStage.Remnant, age, initialMass);
    }

    /// <summary>The initial mass, in kilograms, at quantile <paramref name="u"/> of Kroupa's IMF from 0.08 to 150 solar masses.</summary>
    /// <param name="u">From 0 to 1.</param>
    public static double InitialMass(double u)
    {
        var target = Math.Clamp(u, 0, 1) * (LowCount + HighCount);
        var m = target < LowCount
            ? Segment(Lower, Break, 1.3, target / LowCount)
            : Segment(Break, Upper, 2.3, (target - LowCount) / HighCount);
        return Math.Clamp(m, Lower, Upper) * Star.SolarMass;
    }

    /// <summary>The quantile of <paramref name="mass"/> kilograms in Kroupa's IMF: the inverse of <see cref="InitialMass"/>.</summary>
    /// <param name="mass">An initial mass in kilograms; outside 0.08 to 150 solar masses the result is clamped to 0 or 1.</param>
    public static double MassQuantile(double mass)
    {
        var m = Math.Clamp(mass / Star.SolarMass, Lower, Upper);
        var count = m < Break
            ? (DetMath.Pow(Lower, -0.3) - DetMath.Pow(m, -0.3)) / 0.3
            : LowCount + (Break * (DetMath.Pow(Break, -1.3) - DetMath.Pow(m, -1.3)) / 1.3);
        return Math.Clamp(count / (LowCount + HighCount), 0, 1);
    }

    // The quantile u of m^−α between lo and hi: (lo^(1−α) + u (hi^(1−α) − lo^(1−α)))^(1/(1−α)).
    private static double Segment(double lo, double hi, double alpha, double u)
    {
        var k = 1 - alpha;
        var a = DetMath.Pow(lo, k);
        return DetMath.Pow(a + (u * (DetMath.Pow(hi, k) - a)), 1 / k);
    }

    private static double RadiusOf(double luminosity, double temperature)
    {
        var ratio = Star.SolarTemperature / temperature;
        return Math.Sqrt(luminosity) * ratio * ratio;
    }

    private const double SpeedOfLight = 299_792_458;
}
