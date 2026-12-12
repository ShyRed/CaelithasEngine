using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Rails;

namespace CaelithasEngine.Universe;

/// <summary>How a body-fixed frame turns: a pole, a period, and the prime meridian's angle at an epoch.</summary>
/// <remarks>
/// <para>
/// The body-fixed frame's +z is the body's positive pole (right-hand rule: the body turns counter-clockwise seen from
/// above it) and +x is its prime meridian. At time <c>t</c> its rotation from body-fixed to the parent inertial frame is
/// <c>Pole · Rz(W)</c>, with <c>W = PrimeMeridianAtEpoch + 2π · PhaseOf(Period, Epoch) / Period</c>. The phase is reduced
/// in whole microseconds first, so a body turns exactly once per period at any age. A retrograde body has its pole
/// flipped, never a negative period. This is the IAU WGCCRE convention; <see cref="FromPole"/> builds it from
/// right ascension and declination (<c>docs/research/reference-frames.md</c>).
/// </para>
/// </remarks>
/// <param name="Pole">Turns the body's +z onto its pole in the parent frame, and its +x onto the node where W is measured from.</param>
/// <param name="PeriodMicroseconds">The sidereal rotation period; must be positive.</param>
/// <param name="Epoch">The instant at which the prime meridian is at <paramref name="PrimeMeridianAtEpoch"/>.</param>
/// <param name="PrimeMeridianAtEpoch">W at the epoch, in radians.</param>
[Deterministic]
public readonly record struct Spin(doubleQuat Pole, long PeriodMicroseconds, UniverseTime Epoch, double PrimeMeridianAtEpoch)
{
    private const double Tau = 2 * Math.PI;

    /// <summary>A spin from the IAU rotational elements: the pole's right ascension and declination in the parent frame's equatorial axes.</summary>
    /// <remarks>Pole is <c>Rz(α0 + 90°) · Rx(90° − δ0)</c>, so W = 0 puts the prime meridian at the node, right ascension α0 + 90°.</remarks>
    /// <param name="rightAscension">α0 of the positive pole, in radians.</param>
    /// <param name="declination">δ0 of the positive pole, in radians.</param>
    /// <param name="primeMeridianAtEpoch">W0, in radians.</param>
    /// <param name="periodMicroseconds">The sidereal rotation period.</param>
    /// <param name="epoch">The instant W equals W0.</param>
    public static Spin FromPole(double rightAscension, double declination, double primeMeridianAtEpoch, long periodMicroseconds, UniverseTime epoch)
    {
        var node = Rotation.About(double3.UnitZ, rightAscension + (Math.PI / 2));
        var tilt = Rotation.About(double3.UnitX, (Math.PI / 2) - declination);
        return new Spin(Rotation.Compose(node, tilt), periodMicroseconds, epoch, primeMeridianAtEpoch);
    }

    /// <summary>A spin about a pole that leans <paramref name="axialTilt"/> from the normal of the body's own orbit.</summary>
    /// <remarks>
    /// The equator crosses the orbit's plane at the orbit's ascending node, which is the body's +x at W = 0: the equinox.
    /// The pole leans toward 90° past the node, so northern midsummer comes when the body is 270° past it. A tilt above
    /// π/2 turns the body retrograde. Choose the node, and so the seasons, with <see cref="OrbitElements.AscendingNode"/>;
    /// for an orbit in the parent's xy plane it only sets where the equinox is. W0 holds at the orbit's epoch.
    /// </remarks>
    /// <param name="orbit">The body's own orbit around its parent.</param>
    /// <param name="axialTilt">The angle between the pole and the orbit's normal, in radians, from 0 to π.</param>
    /// <param name="periodMicroseconds">The sidereal rotation period.</param>
    /// <param name="primeMeridianAtEpoch">W at the orbit's epoch, from the equinox, in radians.</param>
    public static Spin FromOrbit(in Orbit orbit, double axialTilt, long periodMicroseconds, double primeMeridianAtEpoch)
    {
        var elements = orbit.Elements;
        var plane = Rotation.Compose(Rotation.About(double3.UnitZ, elements.AscendingNode), Rotation.About(double3.UnitX, elements.Inclination));
        return new Spin(Rotation.Compose(plane, Rotation.About(double3.UnitX, -axialTilt)), periodMicroseconds, elements.Epoch, primeMeridianAtEpoch);
    }

    /// <summary>A tidally locked spin: no tilt, the orbit's period, and the prime meridian facing the parent.</summary>
    /// <remarks>
    /// The body turns once per orbit at a steady rate, with +x toward the parent at periapsis and apoapsis. On an
    /// eccentric orbit the parent swings about +x by up to <c>2e</c>, which is libration, as on our moon.
    /// </remarks>
    /// <param name="orbit">The body's orbit around the parent it keeps one face to.</param>
    public static Spin TidallyLocked(in Orbit orbit) =>
        FromOrbit(orbit, 0, orbit.PeriodMicroseconds, orbit.Elements.ArgumentOfPeriapsis + orbit.Elements.MeanAnomalyAtEpoch + Math.PI);

    /// <summary>The prime meridian's angle W at <paramref name="time"/>, in radians, from 0 to 2π past <see cref="PrimeMeridianAtEpoch"/>.</summary>
    public double MeridianAt(UniverseTime time) =>
        PrimeMeridianAtEpoch + (Tau * (time.PhaseOf(PeriodMicroseconds, Epoch) / (double)PeriodMicroseconds));

    /// <summary>The rotation from the body-fixed frame to its parent at <paramref name="time"/>.</summary>
    public doubleQuat RotationAt(UniverseTime time) =>
        Rotation.Compose(Rotation.Normalize(Pole), Rotation.About(double3.UnitZ, MeridianAt(time)));
}
