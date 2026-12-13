using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe.Galaxy;
using CaelithasEngine.Universe.Stars;
using CaelithasEngine.Universe.Systems;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// Star Systems are built from a Star Id and a System Brief: physics places planets and moons where they can stay,
/// a Pin wins over physics, and every constraint check says whether it held or which Pin broke it.
/// </summary>
public sealed class StarSystemGeneratorTests
{
    private const double Degree = Math.PI / 180;
    private const double Au = 149_597_870_700;
    private const long Hour = 3_600_000_000;
    private const long SiderealMonth = 2_360_591_500_000; // 27.321661 days, our moon's sidereal period

    private static readonly Seed Galaxy = Seed.From(0xCAE1_17A5);

    /// <summary>The physical Recipe: a home in the Habitable Zone with a 2.5° moon, and no Pins.</summary>
    public static SystemBrief Physical => new()
    {
        HabitableHome = true,
        SkyFeature = new SkyFeature(BodyRole.Home, BodyRole.Moon, 2.5 * Degree),
    };

    /// <summary>The sample's Recipe: a 5° moon with our moon's sidereal period, and a 24-hour day.</summary>
    public static SystemBrief Sample => new()
    {
        HabitableHome = true,
        MoonAngularSize = 5 * Degree,
        MoonPeriod = SiderealMonth,
        HomeDayLength = 24 * Hour,
    };

    // Physics alone: planets sit 10 to 20 mutual Hill radii apart, and every moon between its planet's Roche limit and
    // 0.4 of its Hill radius, or its checks say it is not. Checked over 300 systems, with no Brief at all.
    [Fact]
    public void Generate_WithoutABrief_SpacesPlanetsAndKeepsMoonsWhereTheyCanStay()
    {
        for (var i = 0; i < 300; i++)
        {
            var system = Generate(new StarId(new long3(i, -i, 3), i), default);
            var bodies = system.Bodies;
            double previousA = 0, previousMass = 0;
            for (var b = 0; b < bodies.Length; b++)
            {
                var body = bodies[b];
                if (body.Parent < 0)
                {
                    if (previousA > 0)
                    {
                        var mutualHill = (previousA + body.Orbit.SemiMajorAxis) / 2 * Math.Cbrt((previousMass + body.Mass) / (3 * system.Star.Mass));
                        var spacing = (body.Orbit.SemiMajorAxis - previousA) / mutualHill;
                        Assert.True(spacing >= 10 * 0.999 && spacing <= 20 * 1.001 || IsCappedGiantPair(previousMass, body.Mass, system), $"System {i}, planet {b}: {spacing:F2} mutual Hill radii.");
                    }

                    previousA = body.Orbit.SemiMajorAxis;
                    previousMass = body.Mass;
                    continue;
                }

                var parent = bodies[body.Parent];
                var e = body.Orbit.Elements.Eccentricity;
                var roche = 2.44 * parent.Radius * Math.Cbrt(Density(parent) / Density(body));
                var hill = parent.Orbit.SemiMajorAxis * (1 - parent.Orbit.Elements.Eccentricity) * Math.Cbrt(parent.Mass / (3 * system.Star.Mass));
                var outsideRoche = body.Orbit.SemiMajorAxis * (1 - e) >= roche;
                var insideHill = body.Orbit.SemiMajorAxis * (1 + e) <= 0.4 * hill;
                if (b == system.Moon)
                {
                    // The home always has a moon; around a dim star its Hill sphere can be smaller than its Roche limit,
                    // and then the checks must say so.
                    Assert.Equal(outsideRoche, Find(system, ConstraintKind.RocheLimit).Outcome == CheckOutcome.Held);
                    Assert.Equal(insideHill, Find(system, ConstraintKind.HillStability).Outcome == CheckOutcome.Held);
                    continue;
                }

                Assert.True(outsideRoche, $"System {i}, moon {b} inside its Roche limit.");
                Assert.True(insideHill, $"System {i}, moon {b} outside 0.4 Hill radii.");
            }

            Assert.True(system.Home >= 0 && bodies[system.Home].Parent < 0, $"System {i} has no home planet.");
            Assert.Equal(system.Home, bodies[system.Moon].Parent);
        }
    }

    // A Pin wins: the value stated is the value generated, exactly, whatever physics would have chosen.
    [Theory]
    [InlineData(nameof(SystemPin.MoonAngularSize))]
    [InlineData(nameof(SystemPin.MoonPeriod))]
    [InlineData(nameof(SystemPin.MoonInclination))]
    [InlineData(nameof(SystemPin.HomeDayLength))]
    [InlineData(nameof(SystemPin.HomeAxialTilt))]
    [InlineData(nameof(SystemPin.HomeSemiMajorAxis))]
    [InlineData(nameof(SystemPin.StarMass))]
    public void Generate_PinnedValue_Wins(string pin)
    {
        for (var i = 0; i < 20; i++)
        {
            var id = new StarId(new long3(1, 2, 3), i);
            switch (pin)
            {
                case nameof(SystemPin.MoonAngularSize):
                    Assert.Equal(7.5 * Degree, Generate(id, new SystemBrief { MoonAngularSize = 7.5 * Degree }).MoonAngularSize, 1e-12);
                    break;
                case nameof(SystemPin.MoonPeriod):
                    var period = Generate(id, new SystemBrief { MoonPeriod = SiderealMonth });
                    Assert.Equal(SiderealMonth, period.Bodies[period.Moon].Orbit.PeriodMicroseconds);
                    Assert.True(period.Bodies[period.Moon].Orbit.IsPinned);
                    break;
                case nameof(SystemPin.MoonInclination):
                    var inclined = Generate(id, new SystemBrief { MoonInclination = 0.3 });
                    Assert.Equal(0.3, inclined.Bodies[inclined.Moon].Orbit.Elements.Inclination);
                    break;
                case nameof(SystemPin.HomeDayLength):
                    // The solar day, sunrise to sunrise: the sidereal day plus the turn that follows the sun.
                    var day = Generate(id, new SystemBrief { HomeDayLength = 30 * Hour });
                    var home = day.Bodies[day.Home];
                    var solar = 1 / ((1.0 / home.Spin.PeriodMicroseconds) - (1.0 / home.Orbit.PeriodMicroseconds));
                    Assert.Equal(30 * Hour, solar, 30 * Hour * 1e-6);
                    break;
                case nameof(SystemPin.HomeAxialTilt):
                    var tilted = Generate(id, new SystemBrief { HomeAxialTilt = 0.4 });
                    var axis = Rotate(tilted.Bodies[tilted.Home].Spin.Pole, double3.UnitZ);
                    var normal = tilted.Bodies[tilted.Home].Orbit.Normal;
                    Assert.Equal(0.4, Math.Acos((axis.X * normal.X) + (axis.Y * normal.Y) + (axis.Z * normal.Z)), 1e-9);
                    break;
                case nameof(SystemPin.HomeSemiMajorAxis):
                    var placed = Generate(id, new SystemBrief { HomeSemiMajorAxis = 1.3 * Au });
                    Assert.Equal(1.3 * Au, placed.Bodies[placed.Home].Orbit.SemiMajorAxis);
                    break;
                default:
                    Assert.Equal(0.9 * Star.SolarMass, Generate(id, new SystemBrief { StarMass = 0.9 * Star.SolarMass }).Star.Mass);
                    break;
            }
        }
    }

    // Each check reports that it held, that a Pin broke it (naming the Pin), or that physics could not meet it in 16
    // attempts. A 12° moon is inside the Roche limit; a 3-hour moon outruns the day and rises in the west; a home at
    // 3 AU around a sun-like star is outside the Habitable Zone; a moon at 0.1 AU leaves the Hill sphere. A 25° moon
    // without a Pin is a Sky Feature that physics cannot hold, and a Pin it does not hinge on (an Earth-mass home, a
    // circular moon) is not blamed. A moon pinned 7,600 km out touches a heavy home: it is drawn again, never thrown,
    // on any of 2,000 stars, and the pinned distance is named for the Roche limit.
    private static readonly SkyFeature Feature25 = new(BodyRole.Home, BodyRole.Moon, 25 * Degree);

    [Theory]
    [InlineData("roche-pin", ConstraintKind.RocheLimit, CheckOutcome.BrokenByPin, SystemPin.MoonAngularSize)]
    [InlineData("east-pin", ConstraintKind.RisesInEast, CheckOutcome.BrokenByPin, SystemPin.MoonPeriod)]
    [InlineData("zone-pin", ConstraintKind.HabitableZone, CheckOutcome.BrokenByPin, SystemPin.HomeSemiMajorAxis)]
    [InlineData("hill-pin", ConstraintKind.HillStability, CheckOutcome.BrokenByPin, SystemPin.MoonSemiMajorAxis)]
    [InlineData("feature", ConstraintKind.RocheLimit, CheckOutcome.Unmet, SystemPin.None)]
    [InlineData("feature-earth", ConstraintKind.RocheLimit, CheckOutcome.Unmet, SystemPin.None)]
    [InlineData("feature-circular", ConstraintKind.RocheLimit, CheckOutcome.Unmet, SystemPin.None)]
    [InlineData("touch", ConstraintKind.RocheLimit, CheckOutcome.BrokenByPin, SystemPin.MoonSemiMajorAxis)]
    [InlineData("sample", ConstraintKind.RisesInEast, CheckOutcome.Held, SystemPin.None)]
    public void Checks_ReportWhetherTheyHeld_OrWhichPinBrokeThem(string brief, ConstraintKind kind, CheckOutcome outcome, SystemPin pin)
    {
        var recipe = brief switch
        {
            "roche-pin" => new SystemBrief { MoonAngularSize = 12 * Degree, MoonRadius = 1_000_000 },
            "east-pin" => new SystemBrief { MoonPeriod = 3 * Hour },
            "zone-pin" => new SystemBrief { HabitableHome = true, HomeSemiMajorAxis = 3 * Au },
            "hill-pin" => new SystemBrief { MoonSemiMajorAxis = 0.1 * Au },
            "feature" => new SystemBrief { SkyFeature = Feature25 },
            "feature-earth" => new SystemBrief { SkyFeature = Feature25, HomeMass = 5.9722e24 },
            "feature-circular" => new SystemBrief { SkyFeature = Feature25, MoonEccentricity = 0 },
            "touch" => new SystemBrief { MoonSemiMajorAxis = 7.6e6, MoonRadius = 3e5 },
            _ => Sample,
        };

        foreach (var star in SunLikeStars(brief == "touch" ? 2_000 : 1))
        {
            var system = Generate(star, recipe);

            var result = Find(system, kind);
            Assert.Equal(outcome, result.Outcome);
            Assert.Equal(pin, result.BrokenBy);
            Assert.Equal(outcome != CheckOutcome.Unmet, system.ConstraintsHold);
        }
    }

    // The golden Star Systems: one with no Brief per Generator Version, the physical Recipe and the sample's pinned one.
    // Pinned on Windows; CI's Linux run must agree to the bit.
    [Theory]
    [InlineData("none", "d86da936e8a9ff58521451b3f635debd")]
    [InlineData("physical", "a10981c635be37e52a7bf9cf7fc59766")]
    [InlineData("sample", "41876a54402d3234f64202c737461976")]
    public void Generate_FixedRecipe_IsPinnedByGoldenHash(string brief, string hash)
    {
        var recipe = new StarSystemRecipe(Galaxy, SunLikeStars(1)[0], brief switch
        {
            "physical" => Physical,
            "sample" => Sample,
            _ => default,
        });

        GoldenTest.Check(new StarSystemGenerator(), recipe, version: 2, hash, (system, golden) =>
        {
            var star = system.Star;
            golden.Add(star.Mass).Add(star.Luminosity).Add(star.Radius).Add(star.Temperature).Add(star.Age).Add((long)star.Stage);
            golden.Add((long)system.Home).Add((long)system.Moon);
            foreach (var body in system.Bodies)
            {
                var o = body.Orbit;
                var e = o.Elements;
                golden.Add((long)body.Kind).Add((long)body.Parent).Add(body.Mass).Add(body.Radius).Add(body.TidallyLocked ? 1L : 0L);
                golden.Add(o.SemiMajorAxis).Add(o.PeriodMicroseconds).Add(e.Eccentricity).Add(e.Inclination).Add(e.AscendingNode).Add(e.ArgumentOfPeriapsis).Add(e.MeanAnomalyAtEpoch);
                golden.Add(body.Spin.PeriodMicroseconds).Add(body.Spin.PrimeMeridianAtEpoch);
                golden.Add(body.Spin.Pole.X).Add(body.Spin.Pole.Y).Add(body.Spin.Pole.Z).Add(body.Spin.Pole.W);
            }

            foreach (var check in system.Checks)
            {
                golden.Add((long)check.Kind).Add((long)check.Outcome).Add((long)check.BrokenBy);
            }
        });
    }

    // The M2 measurement: for 10,000 sun-like stars, every check holds or is broken only by a Pin in at least 95% of
    // Star Systems, for the physical Recipe and for the sample's pinned one. Two Recipes of 10,000 systems take a few
    // seconds, so this runs nightly.
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("physical")]
    [InlineData("sample")]
    public void Constraints_HoldForAtLeast95Percent_OfTenThousandSeeds(string brief)
    {
        const int Seeds = 10_000;
        var recipe = brief == "physical" ? Physical : Sample;
        var generator = new StarSystemGenerator();
        var context = new GenContext(new GenScratch(1 << 16));
        var held = 0;
        var unmet = new int[4];
        foreach (var id in SunLikeStars(Seeds))
        {
            var system = generator.Generate(new StarSystemRecipe(Galaxy, id, recipe), context);
            held += system.ConstraintsHold ? 1 : 0;
            foreach (var check in system.Checks)
            {
                unmet[(int)check.Kind] += check.Outcome == CheckOutcome.Unmet ? 1 : 0;
            }
        }

        Assert.True(held >= Seeds * 0.95, $"{held} of {Seeds} held. Unmet: Roche {unmet[0]}, Hill {unmet[1]}, east {unmet[2]}, zone {unmet[3]}.");
    }

    // A game picks its home star from the Galaxy's sky: here, main-sequence stars of 0.85 to 1.15 solar masses, the
    // first ones of Star Tiers 3 to 5 in one Sector.
    private static StarId[] SunLikeStars(int count)
    {
        var ids = new StarId[count];
        var found = 0;
        for (var index = 0; found < count; index++)
        {
            var id = new StarId(new long3(4, -7, 2), ((3 + (index % 3)) << StarTiers.IndexBits) | (index / 3));
            var star = GalaxyGenerator.StarOf(Galaxy, id);
            if (star.Stage == StarStage.MainSequence && star.Mass >= 0.85 * Star.SolarMass && star.Mass <= 1.15 * Star.SolarMass)
            {
                ids[found++] = id;
            }
        }

        return ids;
    }

    private static StarSystem Generate(StarId id, SystemBrief brief) =>
        new StarSystemGenerator().Generate(new StarSystemRecipe(Galaxy, id, brief), new GenContext(new GenScratch(1 << 16)));

    private static ConstraintResult Find(StarSystem system, ConstraintKind kind)
    {
        foreach (var check in system.Checks)
        {
            if (check.Kind == kind)
            {
                return check;
            }
        }

        throw new InvalidOperationException($"No {kind} check.");
    }

    private static double Density(in OrbitalBodyDesc body) => body.Mass / (4.0 / 3 * Math.PI * body.Radius * body.Radius * body.Radius);

    // Two giants too heavy for 10 mutual Hill radii to fit a ratio of 4 in semi-major axis are spaced at that ratio.
    private static bool IsCappedGiantPair(double inner, double outer, StarSystem system) =>
        10 * Math.Cbrt((inner + outer) / (3 * system.Star.Mass)) / 2 > StarSystemGenerator.MaxSpacingStep;

    private static double3 Rotate(doubleQuat q, double3 v)
    {
        var u = new double3(q.X, q.Y, q.Z);
        var t = 2 * Cross(u, v);
        return v + (q.W * t) + Cross(u, t);
    }

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));
}
