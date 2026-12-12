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

    // Longitude 0 faces away from the sun at the epoch, so the centre rises a quarter of a 24 h day later. The upper limb
    // clears the horizon earlier by the sun's 16' (and 34' of refraction) at 15' a minute: 1.07 min airless, 3.33 with air.
    // The spec's "a quarter day ± 2 min" holds airless; refraction alone moves it further.
    [Theory]
    [InlineData(0.0)]
    [InlineData(HomeSky.StandardRefraction)]
    public void EquatorialSunrise_WithoutTilt_ComesAQuarterDayAfterMidnight_LessTheLimbAndRefraction(double refraction)
    {
        var sky = Sky(Spin.FromOrbit(HomeOrbit, axialTilt: 0, SiderealDay, primeMeridianAtEpoch: 0), Moon(physical: true), refraction);

        Assert.True(sky.TryFindRise(SkyBody.Sun, sky.SurfacePoint(0, 0), UniverseTime.Epoch, Day, out var sunrise));

        var minutesFromQuarterDay = (sunrise.Microseconds - (Day / 4)) / 60e6;
        var expected = -(Math.Asin(6.957e8 / Au) + refraction) / (2 * Math.PI / (24 * 60));
        Assert.True(Math.Abs(minutesFromQuarterDay - expected) < 0.05, $"Sunrise {minutesFromQuarterDay:F3} min from a quarter day, expected {expected:F3}.");
        Assert.True(refraction > 0 || Math.Abs(minutesFromQuarterDay) < 2);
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

    // Where the moon rises every day, the unwrapped gap from moonrise to sunrise passes every lead once a synodic month,
    // so a month plus two days from any start must hold a plan. Starts 11 days apart (0.37 of a synodic month) put the
    // gap's wrap all over the window; leads cover short, pre-dawn and nearly a day.
    [Theory]
    [InlineData(false, 40.0, true, 45)]
    [InlineData(false, 40.0, true, 5)]
    [InlineData(false, 40.0, true, 1420)]
    [InlineData(true, 0.0, false, 10)]
    [InlineData(true, -35.0, true, 30)]
    public void RiseSearch_FromAnyStart_FindsMoonriseALeadBeforeSunrise_WithBothLimbsOnTheHorizon(bool physical, double latitude, bool air, int leadMinutes)
    {
        var lead = leadMinutes * 60_000_000L;
        var sky = Sky(Spin.FromOrbit(HomeOrbit, 23.44 * Degree, SiderealDay, 0), Moon(physical), air ? HomeSky.StandardRefraction : 0);

        for (var start = 0; start < 220; start += 11)
        {
            var from = new UniverseTime(start * Day);
            Assert.True(sky.TryFindMoonriseBeforeSunrise(latitude, lead, from, 32 * Day, out var plan), $"No plan from day {start}.");

            var point = sky.SurfacePoint(plan.LatitudeDegrees, plan.LongitudeDegrees);
            Assert.Equal(latitude, plan.LatitudeDegrees);
            Assert.True(plan.Moonrise >= from, $"Moonrise {plan.Moonrise} before the start, day {start}.");
            Assert.InRange(plan.Sunrise - plan.Moonrise, lead - 1_000_000, lead + 1_000_000);
            AssertOnHorizon(sky, SkyBody.Moon, point, plan.Moonrise);
            AssertOnHorizon(sky, SkyBody.Sun, point, plan.Sunrise);
            Assert.True(sky.TryFindRise(SkyBody.Sun, point, plan.Moonrise, Day, out var nextSunrise));
            Assert.Equal(plan.Sunrise, nextSunrise); // no other sunrise in between
        }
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
