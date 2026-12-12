using Brutal.Numerics;
using CaelithasEngine.Universe.Rails;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// The sun and moon seen from the home body's surface: sunrise comes when the turn of the body says it must, the tilt
/// gives the seasons, a locked moon keeps one face to home, the phase follows the geometry, and the rise search finds a
/// moonrise a set time before sunrise with both limbs on the horizon.
/// </summary>
public sealed class HomeSkyTests
{
    private const double Au = 149_597_870_700;
    private const double SunMass = 1.988_47e30;
    private const double EarthMass = 5.972_2e24;
    private const double MoonMass = 7.342e22;
    private const long Hour = 3_600_000_000;
    private const long Day = 24 * Hour;
    private const double Degree = Math.PI / 180;

    // A circular home orbit at 1 AU, home on +x at the epoch, and a spin whose solar day is exactly 24 h.
    private static readonly Orbit HomeOrbit = Orbit.Physical(SunMass, EarthMass, Au, default);
    private static readonly long SiderealDay = (long)((Int128)Day * HomeOrbit.PeriodMicroseconds / (HomeOrbit.PeriodMicroseconds + Day));

    [Fact]
    public void EquatorialSunrise_WithoutTiltOrAir_ComesAQuarterDayAfterMidnight()
    {
        // Longitude 0 faces away from the sun at the epoch. Without refraction the limb clears the horizon 16' early,
        // which is a minute at the equator; 34' of refraction would add 2.3 more.
        var sky = Sky(Spin.FromOrbit(HomeOrbit, axialTilt: 0, SiderealDay, primeMeridianAtEpoch: 0), Moon(physical: true), refraction: 0);

        Assert.True(sky.TryFindRise(SkyBody.Sun, sky.SurfacePoint(0, 0), UniverseTime.Epoch, Day, out var sunrise));

        var minutesFromQuarterDay = (sunrise.Microseconds - (Day / 4)) / 60e6;
        Assert.True(Math.Abs(minutesFromQuarterDay) < 2, $"Sunrise {minutesFromQuarterDay:F2} min from a quarter day.");
        Assert.InRange(sky.At(SkyBody.Sun, sky.SurfacePoint(0, 0), sunrise).Azimuth, 89.9 * Degree, 90.1 * Degree); // due east
    }

    [Theory]
    [InlineData(270, 1)] // northern midsummer: home 270° past the ascending node, the sun above the north pole by the tilt
    [InlineData(90, -1)]
    public void AxialTilt_RaisesTheSunAtThePole_ByTheTiltAtSolstice(double degreesPastNode, int sign)
    {
        const double tilt = 23.44 * Degree;
        var sky = Sky(Spin.FromOrbit(HomeOrbit, tilt, SiderealDay, primeMeridianAtEpoch: 0), Moon(physical: true), HomeSky.StandardRefraction);
        var time = new UniverseTime(HomeOrbit.PeriodMicroseconds * (long)degreesPastNode / 360);

        var sun = sky.At(SkyBody.Sun, sky.SurfacePoint(90, 0), time);

        Assert.Equal(sign * tilt, sun.Altitude, 1e-4); // parallax at the pole is R / 1 AU, 4e-5 rad
    }

    [Theory]
    [InlineData(0.0, 1e-9)]
    [InlineData(0.0549, (2 * 0.0549) + (1.25 * 0.0549 * 0.0549))] // optical libration in longitude: ν − M at most 2e + 5e²/4
    public void TidallyLockedMoon_KeepsOneFaceToHome(double eccentricity, double libration)
    {
        var moonOrbit = Orbit.Physical(EarthMass, MoonMass, 3.844e8, new OrbitElements { Eccentricity = eccentricity, Inclination = 0.3, AscendingNode = 1, ArgumentOfPeriapsis = 2, MeanAnomalyAtEpoch = 0.5 });
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var home = frames.Add(FrameKind.BodyInertial, system, FramePlacement.At(new double3(Au, 0, 0)));
        var moon = frames.Add(FrameKind.BodyInertial, home, FramePlacement.At(moonOrbit.PositionAt(UniverseTime.Epoch)));
        var moonFixed = frames.AddBodyFixed(moon, Spin.TidallyLocked(moonOrbit));

        for (var t = new UniverseTime(0); t.Microseconds < 3 * moonOrbit.PeriodMicroseconds; t += moonOrbit.PeriodMicroseconds / 101)
        {
            frames.Place(moon, FramePlacement.At(moonOrbit.PositionAt(t)));
            frames.Update(t);

            var toHome = frames.Convert(new UniversePosition(home, default), moonFixed).Offset;
            var offFace = Math.Atan2(Math.Sqrt((toHome.Y * toHome.Y) + (toHome.Z * toHome.Z)), toHome.X);
            Assert.True(offFace <= libration, $"Home is {offFace:e2} rad off the moon's +x at {t}.");
        }
    }

    [Theory]
    [InlineData(0.0, 0.0)]        // the moon beyond home: full
    [InlineData(Math.PI, 180.0)]  // between home and sun: new
    [InlineData(Math.PI / 2, 90.0)] // quadrature, less the angle 384,400 km subtends at 1 AU
    public void MoonPhaseAngle_FollowsTheSunMoonHomeGeometry(double moonMeanAnomaly, double degrees)
    {
        const double moonDistance = 3.844e8;
        var moonOrbit = Orbit.Physical(EarthMass, MoonMass, moonDistance, new OrbitElements { MeanAnomalyAtEpoch = moonMeanAnomaly });
        var sky = Sky(Spin.FromOrbit(HomeOrbit, 0, SiderealDay, 0), moonOrbit, 0);
        var expected = degrees == 90 ? (90 * Degree) - Math.Atan(moonDistance / Au) : degrees * Degree;

        Assert.Equal(expected, sky.MoonPhaseAngle(UniverseTime.Epoch), 1e-9);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RiseSearch_FindsMoonriseALeadBeforeSunrise_WithBothLimbsOnTheHorizon(bool physical)
    {
        var lead = 45 * 60_000_000L;
        var sky = Sky(Spin.FromOrbit(HomeOrbit, 23.44 * Degree, SiderealDay, 0), Moon(physical), HomeSky.StandardRefraction);

        Assert.True(sky.TryFindMoonriseBeforeSunrise(latitudeDegrees: 40, lead, UniverseTime.Epoch, 60 * Day, out var plan));

        var point = sky.SurfacePoint(plan.LatitudeDegrees, plan.LongitudeDegrees);
        Assert.Equal(40, plan.LatitudeDegrees);
        Assert.InRange(plan.Sunrise - plan.Moonrise, lead - 1_000_000, lead + 1_000_000);
        AssertOnHorizon(sky, SkyBody.Moon, point, plan.Moonrise);
        AssertOnHorizon(sky, SkyBody.Sun, point, plan.Sunrise);
        Assert.True(sky.TryFindRise(SkyBody.Sun, point, plan.Moonrise, Day, out var nextSunrise));
        Assert.Equal(plan.Sunrise, nextSunrise); // no other sunrise in between
    }

    private static void AssertOnHorizon(HomeSky sky, SkyBody body, double3 point, UniverseTime time)
    {
        var position = sky.At(body, point, time);
        var upperLimb = (position.Altitude + position.SemiDiameter + sky.Refraction) / Degree;
        Assert.True(Math.Abs(upperLimb) < 1e-4, $"{body}'s upper limb is {upperLimb:e2}° from the horizon at {time}.");
        Assert.True(sky.At(body, point, time + 60_000_000).Altitude > position.Altitude, $"{body} is setting, not rising."); // a minute later
    }

    // A physical moon like ours, or the sample's pin: about 5° across with our moon's 27.3-day sidereal period.
    private static Orbit Moon(bool physical)
    {
        var elements = new OrbitElements { Eccentricity = 0.0549, Inclination = 5.145 * Degree, AscendingNode = 1, ArgumentOfPeriapsis = 2, MeanAnomalyAtEpoch = 3 };
        return physical
            ? Orbit.Physical(EarthMass, MoonMass, 3.844e8, elements)
            : Orbit.Pinned(1.7374e6 / Math.Tan(2.5 * Degree), 2_360_591_500_000, elements);
    }

    private static HomeSky Sky(Spin spin, Orbit moon, double refraction) => new()
    {
        Orbit = HomeOrbit,
        Spin = spin,
        Radius = 6.371e6,
        SunRadius = 6.957e8,
        MoonOrbit = moon,
        MoonRadius = 1.7374e6,
        Refraction = refraction,
    };
}
