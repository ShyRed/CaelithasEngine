using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Universe.Rails;

/// <summary>A body in the sky of the home body.</summary>
public enum SkyBody
{
    /// <summary>The star the home body orbits.</summary>
    Sun,

    /// <summary>The home body's moon.</summary>
    Moon,
}

/// <summary>Where a body appears from a point on the surface: its centre's altitude and azimuth, and its angular radius.</summary>
/// <param name="Altitude">The centre's geometric angle above the horizon, in radians, from −π/2 to π/2. No refraction is added.</param>
/// <param name="Azimuth">The centre's bearing from north through east, in radians, from 0 to 2π.</param>
/// <param name="SemiDiameter">The body's angular radius from the point, in radians.</param>
public readonly record struct HorizontalPosition(double Altitude, double Azimuth, double SemiDiameter);

/// <summary>A place and time where the moon rises a set time before the sun, from <see cref="HomeSky.TryFindMoonriseBeforeSunrise"/>.</summary>
/// <param name="LatitudeDegrees">The latitude asked for.</param>
/// <param name="LongitudeDegrees">The longitude found, from −180 to 180.</param>
/// <param name="Moonrise">When the moon's upper limb clears the horizon there.</param>
/// <param name="Sunrise">When the sun's does, next.</param>
public readonly record struct RisePlan(double LatitudeDegrees, double LongitudeDegrees, UniverseTime Moonrise, UniverseTime Sunrise);

/// <summary>
/// The sky of the home body: where its sun and moon stand from any point on its surface, the moon's phase, and the rise
/// search that picks a place and time for a scene.
/// </summary>
/// <remarks>
/// <para>
/// Everything is a pure function of Universe Time and the Rails: the home body's <see cref="Orbit"/> around its star
/// (the star sits at the orbit's focus), its <see cref="Spin"/>, and the moon's orbit around it. Directions are
/// topocentric, taken from exact positions, so parallax needs no formula. Points are in the home body's body-fixed
/// frame; up is away from its centre, and north toward its positive pole.
/// </para>
/// <para>
/// A body rises when its upper limb reaches the horizon: <c>Altitude = −SemiDiameter − Refraction</c>. USNO uses 34′ of
/// refraction and the sun's 16′ (<c>docs/research/rails.md</c>); an airless body has none. The renderer draws from
/// these same positions, so light comes from where the sun and moon are drawn, whatever a Recipe pins (ADR 0023).
/// </para>
/// </remarks>
[Deterministic]
public readonly record struct HomeSky
{
    /// <summary>Refraction at the horizon for an Earth-like Atmosphere, 34′ (USNO), in radians.</summary>
    public const double StandardRefraction = 34.0 / 60 * Math.PI / 180;

    private const double Degree = Math.PI / 180;

    /// <summary>The home body's orbit around its star.</summary>
    public required Orbit Orbit { get; init; }

    /// <summary>The home body's rotation, from its body-fixed frame to its inertial frame.</summary>
    public required Spin Spin { get; init; }

    /// <summary>The home body's radius, in metres, for <see cref="SurfacePoint"/>.</summary>
    public required double Radius { get; init; }

    /// <summary>The star's radius, in metres.</summary>
    public required double SunRadius { get; init; }

    /// <summary>The moon's orbit around the home body.</summary>
    public required Orbit MoonOrbit { get; init; }

    /// <summary>The moon's radius, in metres.</summary>
    public required double MoonRadius { get; init; }

    /// <summary>Refraction at the horizon, in radians: <see cref="StandardRefraction"/> under an Earth-like Atmosphere, 0 on an airless body.</summary>
    public double Refraction { get; init; }

    /// <summary>A point on the home body's surface, in its body-fixed frame.</summary>
    /// <param name="latitudeDegrees">From −90 (south) to 90 (north).</param>
    /// <param name="longitudeDegrees">East of the prime meridian.</param>
    public double3 SurfacePoint(double latitudeDegrees, double longitudeDegrees)
    {
        var latitude = latitudeDegrees * Degree;
        var longitude = longitudeDegrees * Degree;
        var across = Radius * DetMath.Cos(latitude);
        return new double3(across * DetMath.Cos(longitude), across * DetMath.Sin(longitude), Radius * DetMath.Sin(latitude));
    }

    /// <summary>Where <paramref name="body"/> stands from <paramref name="point"/> at <paramref name="time"/>.</summary>
    /// <param name="body">The sun or the moon.</param>
    /// <param name="point">A point in the home body's body-fixed frame, off its centre; height above the surface is allowed.</param>
    /// <param name="time">The instant.</param>
    public HorizontalPosition At(SkyBody body, double3 point, UniverseTime time)
    {
        var toBody = Toward(body, point, time, out var distance);
        var up = Unit(point);
        var east = East(up);
        var north = Cross(up, east);
        var azimuth = DetMath.Atan2(double3.Dot(toBody, east), double3.Dot(toBody, north));
        return new HorizontalPosition(
            DetMath.Asin(Math.Clamp(double3.Dot(toBody, up), -1, 1)),
            azimuth < 0 ? azimuth + (2 * Math.PI) : azimuth,
            DetMath.Asin(Math.Min(RadiusOf(body) / distance, 1)));
    }

    /// <summary>The moon's phase angle at <paramref name="time"/>: the angle at the moon between the sun and the home body, in radians.</summary>
    /// <remarks>0 is a full moon, π a new one; the lit fraction of the disc is <c>(1 + cos i) / 2</c>. Seen from the home body's centre.</remarks>
    public double MoonPhaseAngle(UniverseTime time)
    {
        var moon = MoonOrbit.PositionAt(time);
        var toSun = -(Orbit.PositionAt(time) + moon);
        var toHome = -moon;
        return DetMath.Atan2(Cross(toSun, toHome).Length(), double3.Dot(toSun, toHome));
    }

    /// <summary>The first time at or after <paramref name="from"/> when <paramref name="body"/> rises at <paramref name="point"/>.</summary>
    /// <remarks>
    /// Samples every 5 minutes and bisects the crossing to a microsecond, which puts the limb within 1e-8° of the
    /// horizon. A body that clears the horizon for less than 5 minutes, near a pole, can be missed.
    /// </remarks>
    /// <param name="body">The sun or the moon.</param>
    /// <param name="point">A point in the home body's body-fixed frame.</param>
    /// <param name="from">The earliest instant to consider.</param>
    /// <param name="withinMicroseconds">How far past <paramref name="from"/> to look.</param>
    /// <param name="rise">The instant the upper limb clears the horizon.</param>
    /// <returns>Whether the body rises in the window.</returns>
    public bool TryFindRise(SkyBody body, double3 point, UniverseTime from, long withinMicroseconds, out UniverseTime rise)
    {
        const long step = 300_000_000;
        var before = from;
        var wasUp = Clearance(body, point, before) >= 0;
        for (long elapsed = 0; elapsed < withinMicroseconds; elapsed += step)
        {
            var after = from + Math.Min(elapsed + step, withinMicroseconds);
            var isUp = Clearance(body, point, after) >= 0;
            if (isUp && !wasUp)
            {
                rise = Bisect(body, point, before, after);
                return true;
            }

            before = after;
            wasUp = isUp;
        }

        rise = default;
        return false;
    }

    /// <summary>
    /// Finds a place on <paramref name="latitudeDegrees"/> and a time where the moon rises <paramref name="leadMicroseconds"/>
    /// before the sun, searching forward from <paramref name="from"/>: the rise search for a scene like a pre-dawn moonrise.
    /// </summary>
    /// <remarks>
    /// At longitude 0 it walks moonrises until the gap to the next sunrise passes the lead, then moves west between two
    /// moonrises, which slides both rises smoothly by up to a day, and bisects the longitude until the gap is within a
    /// microsecond of the lead. Both rises then hold to 1e-8° of the horizon. It costs a few milliseconds: run it when
    /// authoring a Recipe, or once at start-up, not per Tick.
    /// </remarks>
    /// <param name="latitudeDegrees">The latitude to search along.</param>
    /// <param name="leadMicroseconds">How long before sunrise the moon should rise; less than a day.</param>
    /// <param name="from">The earliest moonrise to consider.</param>
    /// <param name="withinMicroseconds">How far past <paramref name="from"/> to search; a synodic month or two finds every lead.</param>
    /// <param name="plan">The place and both rise times.</param>
    /// <returns>Whether such a place and time exist in the window; the moon may never rise at a high latitude.</returns>
    public bool TryFindMoonriseBeforeSunrise(double latitudeDegrees, long leadMicroseconds, UniverseTime from, long withinMicroseconds, out RisePlan plan)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(leadMicroseconds);
        plan = default;
        var day = SolarDay();
        if (leadMicroseconds >= day)
        {
            throw new ArgumentOutOfRangeException(nameof(leadMicroseconds), leadMicroseconds, "The lead must be shorter than a solar day.");
        }

        var origin = SurfacePoint(latitudeDegrees, 0);
        var until = from + withinMicroseconds;
        if (!TryGap(origin, from, until - from, 2 * day, out var moonrise, out var gap))
        {
            return false;
        }

        while (true)
        {
            if (!TryGap(origin, moonrise + 1, until - moonrise - 1, 2 * day, out var nextMoonrise, out var nextGap))
            {
                return false;
            }

            // The gap shrinks (or grows, for a moon that rises in the west) by a steady amount each moonrise and wraps
            // once a synodic month; a crossing of the lead without a wrap is one the longitude can slide across.
            if ((gap - leadMicroseconds >= 0) != (nextGap - leadMicroseconds >= 0) && Math.Abs(nextGap - gap) < day / 2)
            {
                return Refine(latitudeDegrees, leadMicroseconds, moonrise, nextMoonrise, gap, day, out plan);
            }

            (moonrise, gap) = (nextMoonrise, nextGap);
        }
    }

    // Moving west by u turns slides every rise later by about u of the way to the next one, so the gap moves smoothly
    // from one moonrise's to the next one's. Bisect u until the gap is the lead.
    private bool Refine(double latitudeDegrees, long lead, UniverseTime first, UniverseTime second, long firstGap, long day, out RisePlan plan)
    {
        var low = 0.0;
        var high = 1.0;
        var lowAbove = firstGap >= lead;
        var spacing = second - first;
        plan = default;
        for (var step = 0; step < 48; step++)
        {
            var u = 0.5 * (low + high);
            var longitude = -360 * u;
            var point = SurfacePoint(latitudeDegrees, longitude);
            var expected = first + (long)(u * spacing);
            if (!TryGap(point, expected + (-spacing / 4), spacing / 2, 2 * day, out var moonrise, out var gap))
            {
                return false;
            }

            plan = new RisePlan(latitudeDegrees, longitude < -180 ? longitude + 360 : longitude, moonrise, moonrise + gap);
            if (gap == lead || high - low < 1e-12)
            {
                return true;
            }

            if ((gap >= lead) == lowAbove)
            {
                low = u;
            }
            else
            {
                high = u;
            }
        }

        return Math.Abs((plan.Sunrise - plan.Moonrise) - lead) <= UniverseTime.MicrosecondsPerSecond;
    }

    // The first moonrise in the window, and the time from it to the next sunrise.
    private bool TryGap(double3 point, UniverseTime from, long within, long day, out UniverseTime moonrise, out long gap)
    {
        gap = 0;
        if (!TryFindRise(SkyBody.Moon, point, from, within, out moonrise) || !TryFindRise(SkyBody.Sun, point, moonrise, day, out var sunrise))
        {
            return false;
        }

        gap = sunrise - moonrise;
        return true;
    }

    // The sun's return to the same hour angle: 1 / (1/P_spin − 1/P_orbit) for a prograde spin, longer for a retrograde one.
    private long SolarDay()
    {
        var spin = (double)Spin.PeriodMicroseconds;
        var year = (double)Orbit.PeriodMicroseconds;
        var prograde = double3.Dot(Rotate(Spin.RotationAt(Orbit.Elements.Epoch), double3.UnitZ), Orbit.Normal) >= 0;
        return (long)(spin * year / (prograde ? year - spin : year + spin));
    }

    private UniverseTime Bisect(SkyBody body, double3 point, UniverseTime below, UniverseTime above)
    {
        while (above - below > 1)
        {
            var middle = below + ((above - below) / 2);
            if (Clearance(body, point, middle) >= 0)
            {
                above = middle;
            }
            else
            {
                below = middle;
            }
        }

        return above;
    }

    // How far the upper limb is above the horizon, with refraction, in radians.
    private double Clearance(SkyBody body, double3 point, UniverseTime time)
    {
        var toBody = Toward(body, point, time, out var distance);
        return DetMath.Asin(Math.Clamp(double3.Dot(toBody, Unit(point)), -1, 1)) + DetMath.Asin(Math.Min(RadiusOf(body) / distance, 1)) + Refraction;
    }

    // The unit direction from the point to the body, in the body-fixed frame, and the distance.
    private double3 Toward(SkyBody body, double3 point, UniverseTime time, out double distance)
    {
        var fromCentre = body == SkyBody.Sun ? -Orbit.PositionAt(time) : MoonOrbit.PositionAt(time);
        var turn = Spin.RotationAt(time);
        var inBodyFixed = Rotate(new doubleQuat(-turn.X, -turn.Y, -turn.Z, turn.W), fromCentre);
        var offset = inBodyFixed - point;
        distance = offset.Length();
        return offset / distance;
    }

    private double RadiusOf(SkyBody body) => body == SkyBody.Sun ? SunRadius : MoonRadius;

    // East is the pole crossed with up; at a pole, where every way is south or north, +y stands in.
    private static double3 East(double3 up)
    {
        var east = new double3(-up.Y, up.X, 0);
        var length = east.Length();
        return length > 1e-12 ? east / length : double3.UnitY;
    }

    // q · v · q*, for a unit quaternion.
    private static double3 Rotate(doubleQuat q, double3 v)
    {
        var axis = new double3(q.X, q.Y, q.Z);
        var t = Cross(axis, v) * 2;
        return v + (t * q.W) + Cross(axis, t);
    }

    private static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double3 Unit(double3 v) => v / v.Length();
}
