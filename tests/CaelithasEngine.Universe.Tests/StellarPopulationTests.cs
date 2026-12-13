using CaelithasEngine.Universe.Galaxy;
using CaelithasEngine.Universe.Stars;
using CsCheck;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// The stellar population shared by Star Systems and the Galaxy: Eker 2018's main sequence, rising smoothly with mass,
/// and a present-day population from Kroupa's IMF in which massive stars have aged into giants and remnants.
/// </summary>
public sealed class StellarPopulationTests
{
    // The Sun, from IAU 2015 B3's nominal values: an independent check of Eker's fits at one solar mass.
    [Fact]
    public void MainSequence_OneSolarMass_IsTheSunWithinThreePercent()
    {
        var sun = MainSequence.Of(Star.SolarMass);

        Assert.InRange(sun.Luminosity / Star.SolarLuminosity, 0.97, 1.03);
        Assert.InRange(sun.Radius / Star.SolarRadius, 0.97, 1.03);
        Assert.InRange(sun.Temperature / Star.SolarTemperature, 0.97, 1.03);
        Assert.Equal(StarStage.MainSequence, sun.Stage);
    }

    // Kopparapu et al. 2013's erratum (ApJ 770, 82) prints the Sun's runaway and maximum greenhouse edges in its Table 1
    // as 0.97 and 1.67 AU; its Table 3 coefficients give 0.981 and 1.689, so the check allows 2%. Stars that are not on
    // the main sequence, or outside 2,600 to 7,200 K, are outside the model.
    [Fact]
    public void HabitableZone_OfTheSun_IsKopparapusRunawayToMaximumGreenhouse()
    {
        const double Au = 149_597_870_700;
        var sun = new Star(Star.SolarMass, Star.SolarLuminosity, Star.SolarRadius, 5_780, StarStage.MainSequence, 0, Star.SolarMass);

        var zone = HabitableZone.Of(sun);

        Assert.InRange(zone.Inner / Au, 0.97 * 0.98, 0.97 * 1.02);
        Assert.InRange(zone.Outer / Au, 1.67 * 0.98, 1.67 * 1.02);
        Assert.True(zone.IsModelled);
        Assert.False(HabitableZone.Of(sun with { Temperature = 9_000 }).IsModelled);
        Assert.False(HabitableZone.Of(sun with { Stage = StarStage.Giant }).IsModelled);
    }

    // Eker's pieces do not meet at their breaks: luminosity drops 15% at 0.72 solar masses and 12% at 2.4, and above 1.5
    // the radius takes every drop. The blends must leave luminosity and radius never falling, from a dense sweep and
    // from random pairs, with the two worst breaks swept finely on their own. Temperature may dip, by Eker's own fits,
    // at most 0.4% below the highest temperature of any lighter star (0.34%, from 0.43 to 0.45 solar masses).
    [Theory]
    [InlineData(0.08, 150, 200_000)]
    [InlineData(2.3, 2.7, 20_000)]
    [InlineData(0.65, 0.8, 20_000)]
    public void MainSequence_RisesWithMass_WithoutAStepDown(double fromSolar, double toSolar, int steps)
    {
        var from = Math.Log(fromSolar);
        var span = Math.Log(toSolar) - from;
        var previous = MainSequence.Of(fromSolar * Star.SolarMass);
        var hottest = previous.Temperature;
        for (var i = 1; i <= steps; i++)
        {
            var mass = Math.Min(Math.Exp(from + (span * i / steps)) * Star.SolarMass, MainSequence.MaxMass);
            var star = MainSequence.Of(mass);
            Rises(previous, star, hottest);
            hottest = Math.Max(hottest, star.Temperature);
            previous = star;
        }

        Gen.Double[from, from + span].Sample(
            log =>
            {
                var mass = Math.Exp(log) * Star.SolarMass;
                var lighter = MainSequence.Of(mass);
                Rises(lighter, MainSequence.Of(Math.Min(mass * 1.000_01, MainSequence.MaxMass)), lighter.Temperature);
            },
            iter: 20_000);

        static void Rises(in Star lighter, in Star heavier, double hottest)
        {
            var solar = heavier.Mass / Star.SolarMass;
            Assert.True(heavier.Luminosity >= lighter.Luminosity, $"Luminosity falls at {solar} solar masses.");
            Assert.True(heavier.Radius >= lighter.Radius, $"Radius falls at {solar} solar masses.");
            Assert.True(heavier.Temperature >= hottest * 0.996, $"Temperature falls more than 0.4% at {solar} solar masses.");
        }
    }

    // The present-day population: Kroupa 2001 masses born at a steady rate over 10 Gyr, so a star whose main-sequence
    // lifetime has passed is a giant for 15% of it, then a remnant. The expected shares come from integrating that
    // model numerically here, an independent route from the sampler's inverse CDF. 200,000 samples hold each share to
    // about 1% of its value for the common bands; rare bands get a wider allowance from their Poisson noise. The Galaxy
    // draws the same population through its Star Tiers: a Tier by its share, then a star within it. The M2 measurement
    // holds that to 1% with a million samples, which take over a second, so it runs nightly.
    [Theory]
    [InlineData(false, 200_000)]
    [InlineData(true, 200_000)]
    [InlineData(true, 1_000_000, Traits = ["Category", "Slow"])]
    public void Sample_MatchesKroupaWithLifetimeWeighting_PerMassBandAndStage(bool throughTiers, int samples)
    {
        double[] edges = [0.08, 0.5, 1, 2, 8, 150];
        var counts = new int[edges.Length - 1, 4];
        for (var i = 0; i < samples; i++)
        {
            var seed = Core.Generation.Seed.From(0x5EED).At((ulong)i);
            var star = throughTiers ? FromTiers(seed) : StellarPopulation.Sample(seed);
            var initial = star.InitialMass / Star.SolarMass;
            var band = 0;
            while (initial >= edges[band + 1])
            {
                band++;
            }

            counts[band, (int)star.Stage]++;
        }

        var total = Integrate(0.08, 150, m => Kroupa(m));
        for (var band = 0; band < edges.Length - 1; band++)
        {
            for (var stage = 0; stage < 4; stage++)
            {
                var expected = samples * Integrate(edges[band], edges[band + 1], m => Kroupa(m) * StageShare(m, (StarStage)stage)) / total;
                var allowance = Math.Max(0.01 * expected, 4 * Math.Sqrt(expected) + 1);
                Assert.True(
                    Math.Abs(counts[band, stage] - expected) <= allowance,
                    $"{(StarStage)stage} from {edges[band]} to {edges[band + 1]} solar masses: {counts[band, stage]}, expected {expected:F0}.");
            }
        }
    }

    private static Star FromTiers(Core.Generation.Seed seed)
    {
        var u = seed.Derive("tier").ToUnitDouble();
        var tier = 0;
        while (tier < StarTiers.Count - 1 && u >= StarTiers.Share(tier))
        {
            u -= StarTiers.Share(tier++);
        }

        return StarTiers.Sample(seed, tier);
    }

    // Kroupa 2001, equation 2, from 0.08 solar masses: α = 1.3 below 0.5, 2.3 above, continuous at 0.5.
    private static double Kroupa(double m) => m < 0.5 ? Math.Pow(m, -1.3) : 0.5 * Math.Pow(m, -2.3);

    // Born uniformly over 10 Gyr; main sequence for 10 Gyr · m^−2.5, then a giant for 15% of that.
    private static double StageShare(double m, StarStage stage)
    {
        const double Span = 10;
        var life = 10 * Math.Pow(m, -2.5);
        var main = Math.Min(life, Span) / Span;
        var giant = Math.Clamp(Span - life, 0, StellarPopulation.GiantShare * life) / Span;
        return stage switch
        {
            StarStage.MainSequence => main,
            StarStage.Giant => giant,
            StarStage.WhiteDwarf => m < 8 ? 1 - main - giant : 0,
            _ => m < 8 ? 0 : 1 - main - giant,
        };
    }

    // Simpson's rule in log m, fine enough that its error is far below the sampling noise.
    private static double Integrate(double from, double to, Func<double, double> f)
    {
        const int Steps = 20_000;
        double a = Math.Log(from), h = (Math.Log(to) - a) / Steps, sum = 0;
        for (var i = 0; i <= Steps; i++)
        {
            var m = Math.Exp(a + (i * h));
            var weight = i == 0 || i == Steps ? 1 : i % 2 == 1 ? 4 : 2;
            sum += weight * f(m) * m;
        }

        return sum * h / 3;
    }
}
