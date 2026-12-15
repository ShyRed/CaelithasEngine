using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe.Rails;
using CsCheck;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// Orbits are pure functions of Universe Time: a physical one takes its period from Kepler's third law, a pinned one
/// keeps the period it states, both conserve energy for a thousand years, and every machine gets the same positions.
/// </summary>
public sealed class OrbitTests
{
    private const double Au = 149_597_870_700;
    private const double SunMass = 1.988_47e30; // IAU 2015 nominal GM_sun / CODATA 2018 G
    private const double EarthMoonMass = 6.045_6e24;
    private const long Year = 31_557_600_000_000; // a Julian year, in microseconds

    // Earth–Moon barycentre, J2000: a = 1.00000261 au, e = 0.01671123, from E. M. Standish, "Approximate Positions of the
    // Planets", JPL Solar System Dynamics, Table 1 (https://ssd.jpl.nasa.gov/planets/approx_pos.html), used with
    // attribution as docs/research/rails.md records. Its sidereal year is 365.25636 days.
    private static readonly OrbitElements EarthMoonElements = new()
    {
        Eccentricity = 0.016_711_23,
        ArgumentOfPeriapsis = 102.937_681_93 * Math.PI / 180,
        MeanAnomalyAtEpoch = (100.464_571_66 - 102.937_681_93) * Math.PI / 180,
    };

    [Fact]
    public void PhysicalOrbit_TakesItsPeriodFromKeplersThirdLaw()
    {
        var orbit = Orbit.Physical(SunMass, EarthMoonMass, 1.000_002_61 * Au, EarthMoonElements);

        var days = orbit.PeriodMicroseconds / 86_400e6;
        Assert.True(Math.Abs(days - 365.256_36) < 0.005, $"Sidereal year {days} days.");
        Assert.False(orbit.IsPinned);
    }

    // Energy v²/2 − μ/r is the difference of two terms (1 + e)/(1 − e) times its size at periapsis, so the rounding of the
    // state and of measuring it costs about an ulp times that: the bound is 1e-12, or 2e-15 (1 + e)/(1 − e) where that is
    // larger, above e = 0.996 (4e-12 at 0.999; worst of 1.2 million states 1.4e-15 (1 + e)/(1 − e), universe-rails.md).
    // Half the orbits start near periapsis and half the times are whole periods, so periapsis, where the error peaks, is
    // sampled on purpose; the rest spread over the thousand years. The first orbit is CsCheck seed 7tyI8DWXgBy3, which
    // broke the earlier 1e-15 (1 + e)/(1 − e) with 1.28e-12.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Energy_IsConservedToOneE12_OverAThousandYears(bool pinned)
    {
        AssertEnergyConserved(pinned, 0.998_316_874_809_021, 6.47e-89, 1d / 31, 49d / 23, 0);
        var meanAnomaly = Gen.OneOf(Gen.Double[-1e-3, 1e-3], Gen.Double[0, 2 * Math.PI]);
        Gen.Select(Gen.Double[0, 0.999], Gen.Double[0, Math.PI], Gen.Double[0, 2 * Math.PI], Gen.Double[0, 2 * Math.PI], meanAnomaly)
            .Sample((e, i, node, periapsis, m0) => AssertEnergyConserved(pinned, e, i, node, periapsis, m0), iter: 2_000);
    }

    // Pinned on Windows x64; CI checks it on Linux. A change here moves every body on Rails in every save: it needs a
    // reason and a version bump.
    [Fact]
    public void Positions_GiveTheSameBitsOnEveryMachine()
    {
        using var hash = new GoldenHash();
        var seed = Seed.From(0x4A11_5EED);
        for (ulong i = 0; i < 1_000; i++)
        {
            var random = seed.At(i);
            var elements = new OrbitElements
            {
                Eccentricity = Unit(random, "e") * 0.999,
                Inclination = Unit(random, "i") * Math.PI,
                AscendingNode = Unit(random, "node") * 2 * Math.PI,
                ArgumentOfPeriapsis = Unit(random, "periapsis") * 2 * Math.PI,
                MeanAnomalyAtEpoch = Unit(random, "m0") * 2 * Math.PI,
                Epoch = new UniverseTime((long)(Unit(random, "epoch") * Year)),
            };
            var orbit = i % 2 == 0
                ? Orbit.Physical(SunMass * (0.1 + Unit(random, "star")), EarthMoonMass, (0.1 + (40 * Unit(random, "a"))) * Au, elements)
                : Orbit.Pinned(1e7 + (1e9 * Unit(random, "a")), 3_600_000_000 + (long)(Unit(random, "period") * Year), elements);
            for (long t = 0; t < 100; t++)
            {
                var position = orbit.PositionAt(new UniverseTime(t * 37 * Year / 10));
                hash.Add(position.X).Add(position.Y).Add(position.Z);
            }
        }

        Assert.Equal("f66edf8d6345bab4c7bb56554e8c1be6", hash.ToString());
    }

    private static double Unit(Seed seed, string name) => seed.Derive(name).ToUnitDouble();

    private static void AssertEnergyConserved(bool pinned, double e, double i, double node, double periapsis, double m0)
    {
        var elements = new OrbitElements { Eccentricity = e, Inclination = i, AscendingNode = node, ArgumentOfPeriapsis = periapsis, MeanAnomalyAtEpoch = m0 };
        var orbit = pinned
            ? Orbit.Pinned(3.8e8, 2_360_591_500_000, elements) // a 27.3-day moon at 380,000 km, whatever its mass
            : Orbit.Physical(SunMass, EarthMoonMass, 1.5 * Au, elements);
        var mu = orbit.GravitationalParameter;
        var expected = -mu / (2 * orbit.SemiMajorAxis);
        var bound = Math.Max(1e-12, 2e-15 * (1 + e) / (1 - e));
        var periods = 1_000 * Year / orbit.PeriodMicroseconds;

        for (long k = 0; k <= 40; k++)
        {
            var t = k % 2 == 0 ? k / 2 * periods / 20 * orbit.PeriodMicroseconds : k * 1_000 * Year / 40;
            var state = orbit.StateAt(new UniverseTime(t));
            var energy = (double3.Dot(state.Velocity, state.Velocity) / 2) - (mu / state.Position.Length());
            Assert.True(Math.Abs((energy - expected) / expected) < bound, $"e = {e}: energy off by {(energy - expected) / expected:e2} at {t} µs.");
        }
    }
}
