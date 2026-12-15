using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Universe.Rails;

/// <summary>A body's Rails around its parent: a Kepler ellipse whose position is a pure function of Universe Time.</summary>
/// <remarks>
/// <para>
/// Per ADR 0023 an orbit is physical or pinned, with one code path. <see cref="Physical"/> takes the two masses and the
/// semi-major axis, and Kepler's third law gives the period. <see cref="Pinned"/> states the period and the semi-major
/// axis directly, for a sky physics would not allow; its <see cref="GravitationalParameter"/> is then the one that period
/// implies, so velocities and energy stay consistent with the motion. Either way the period is whole microseconds.
/// </para>
/// <para>
/// Positions are relative to the parent's centre, in the parent's inertial axes: place the body's inertial frame there
/// each Tick with <c>FramePlacement.At(orbit.PositionAt(now))</c>. The mean anomaly is reduced in integer time
/// (<see cref="UniverseTime.PhaseOf"/>), so precision does not decay with age; <see cref="KeplerSolver"/> and
/// <see cref="DetMath"/> make every machine agree to the bit. Cost: about 110 ns a position (Bench <c>Universe.OrbitPosition</c>). Nothing allocates.
/// </para>
/// </remarks>
[Deterministic]
public readonly record struct Orbit
{
    /// <summary>The Newtonian constant of gravitation, CODATA 2018, in m³ kg⁻¹ s⁻².</summary>
    public const double GravitationalConstant = 6.674_30e-11;

    private const double Tau = 2 * Math.PI;

    private readonly double3 _periapsis; // unit vector from the parent's centre to periapsis
    private readonly double3 _ahead;     // unit vector 90° ahead of periapsis, in the direction of motion
    private readonly double _semiMinorAxis;
    private readonly double _speed;      // n·a in m/s, with n the mean motion the period gives
    private readonly double _root;       // √(1 − e²), so b = a·√(1 − e²)

    private Orbit(double semiMajorAxis, long periodMicroseconds, bool isPinned, in OrbitElements elements)
    {
        if (!(elements.Eccentricity >= 0 && elements.Eccentricity <= KeplerSolver.MaxBoundEccentricity))
        {
            throw new ArgumentOutOfRangeException(nameof(elements), elements.Eccentricity, "Rails are bound orbits: eccentricity from 0 to 0.999.");
        }

        if (!double.IsFinite(elements.Inclination) || !double.IsFinite(elements.AscendingNode) || !double.IsFinite(elements.ArgumentOfPeriapsis) || !double.IsFinite(elements.MeanAnomalyAtEpoch))
        {
            throw new ArgumentOutOfRangeException(nameof(elements), elements, "Every angle must be finite.");
        }

        SemiMajorAxis = semiMajorAxis;
        PeriodMicroseconds = periodMicroseconds;
        IsPinned = isPinned;
        Elements = elements;

        // μ = (n·a)²·a from the period actually used, and the velocity scales the same n·a, so the two share its rounding.
        // Taking μ as 4π²a³/P² apart from n cost energy up to 1.6e-15 (1 + e)/(1 − e); this, 1.4e-15 (universe-rails.md).
        _speed = Tau * UniverseTime.MicrosecondsPerSecond / periodMicroseconds * semiMajorAxis;
        GravitationalParameter = _speed * _speed * semiMajorAxis;
        if (!double.IsFinite(GravitationalParameter) || !(GravitationalParameter > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(semiMajorAxis), semiMajorAxis, "The semi-major axis and period give no finite gravitational parameter.");
        }
        _root = Math.Sqrt((1 - elements.Eccentricity) * (1 + elements.Eccentricity)); // 1 − e² without cancelling
        _semiMinorAxis = semiMajorAxis * _root;

        // Rz(Ω) · Rx(i) · Rz(ω) applied to +x and +y.
        double sinNode = DetMath.Sin(elements.AscendingNode), cosNode = DetMath.Cos(elements.AscendingNode);
        double sinI = DetMath.Sin(elements.Inclination), cosI = DetMath.Cos(elements.Inclination);
        double sinW = DetMath.Sin(elements.ArgumentOfPeriapsis), cosW = DetMath.Cos(elements.ArgumentOfPeriapsis);
        _periapsis = new double3((cosNode * cosW) - (sinNode * sinW * cosI), (sinNode * cosW) + (cosNode * sinW * cosI), sinW * sinI);
        _ahead = new double3(-(cosNode * sinW) - (sinNode * cosW * cosI), -(sinNode * sinW) + (cosNode * cosW * cosI), cosW * sinI);
        Normal = new double3(sinNode * sinI, -(cosNode * sinI), cosI);
    }

    /// <summary>The semi-major axis, in metres.</summary>
    public double SemiMajorAxis { get; }

    /// <summary>The sidereal orbital period, in whole microseconds.</summary>
    public long PeriodMicroseconds { get; }

    /// <summary>Whether the period was pinned by a Recipe rather than derived from masses.</summary>
    public bool IsPinned { get; }

    /// <summary>The shape, orientation and phase.</summary>
    public OrbitElements Elements { get; }

    /// <summary>The gravitational parameter <c>4π² a³ / P²</c> in m³/s², from the period actually used.</summary>
    /// <remarks>
    /// For a physical orbit that is <c>G(M + m)</c> to within the rounding of the period to a microsecond; for a pinned one
    /// it is the value the pinned period implies. Either way position, velocity and energy agree.
    /// </remarks>
    public double GravitationalParameter { get; }

    /// <summary>The unit normal of the orbit's plane, along its angular momentum, in the parent's axes.</summary>
    public double3 Normal { get; }

    /// <summary>A physical orbit: the period follows from the masses by Kepler's third law, rounded to a microsecond.</summary>
    /// <param name="parentMass">The parent's mass, in kilograms.</param>
    /// <param name="bodyMass">The orbiting body's mass, in kilograms; may be 0.</param>
    /// <param name="semiMajorAxis">The semi-major axis, in metres.</param>
    /// <param name="elements">Shape, orientation and phase.</param>
    /// <exception cref="ArgumentOutOfRangeException">A mass or the axis is not positive and finite, the period passes 292,000 years, or an element is out of range.</exception>
    public static Orbit Physical(double parentMass, double bodyMass, double semiMajorAxis, in OrbitElements elements)
    {
        if (!(parentMass > 0) || !double.IsFinite(parentMass))
        {
            throw new ArgumentOutOfRangeException(nameof(parentMass), parentMass, "The parent's mass must be positive and finite.");
        }

        if (!(bodyMass >= 0) || !double.IsFinite(bodyMass))
        {
            throw new ArgumentOutOfRangeException(nameof(bodyMass), bodyMass, "The body's mass must be finite and not negative.");
        }

        RequirePositive(semiMajorAxis);
        var mu = GravitationalConstant * (parentMass + bodyMass);
        var microseconds = Math.Round(Tau * Math.Sqrt(semiMajorAxis * semiMajorAxis * semiMajorAxis / mu) * UniverseTime.MicrosecondsPerSecond);
        if (!(microseconds >= 1 && microseconds < long.MaxValue))
        {
            throw new ArgumentOutOfRangeException(nameof(semiMajorAxis), semiMajorAxis, "The period must be from a microsecond to 292,000 years.");
        }

        return new Orbit(semiMajorAxis, (long)microseconds, isPinned: false, elements);
    }

    /// <summary>A pinned orbit: the Recipe states the period and size, and no mass enters.</summary>
    /// <param name="semiMajorAxis">The semi-major axis, in metres.</param>
    /// <param name="periodMicroseconds">The sidereal period, in microseconds.</param>
    /// <param name="elements">Shape, orientation and phase.</param>
    /// <exception cref="ArgumentOutOfRangeException">The axis or period is not positive, they give no finite gravitational parameter, or an element is out of range.</exception>
    public static Orbit Pinned(double semiMajorAxis, long periodMicroseconds, in OrbitElements elements)
    {
        RequirePositive(semiMajorAxis);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(periodMicroseconds);
        return new Orbit(semiMajorAxis, periodMicroseconds, isPinned: true, elements);
    }

    /// <summary>The mean anomaly at <paramref name="time"/>, in radians: <c>M0</c> plus a fraction of a turn reduced in whole microseconds.</summary>
    public double MeanAnomalyAt(UniverseTime time) =>
        Elements.MeanAnomalyAtEpoch + (Tau * (time.PhaseOf(PeriodMicroseconds, Elements.Epoch) / (double)PeriodMicroseconds));

    /// <summary>The body's position relative to its parent's centre at <paramref name="time"/>, in metres, in the parent's axes.</summary>
    [HotPath]
    public double3 PositionAt(UniverseTime time)
    {
        var anomaly = KeplerSolver.Solve(MeanAnomalyAt(time), Elements.Eccentricity);
        var cos = DetMath.Cos(anomaly);
        var sin = DetMath.Sin(anomaly);
        return Place(sin, Versine(cos, sin));
    }

    /// <summary>The body's position and velocity relative to its parent at <paramref name="time"/>, in the parent's axes.</summary>
    [HotPath]
    public OrbitState StateAt(UniverseTime time)
    {
        var anomaly = KeplerSolver.Solve(MeanAnomalyAt(time), Elements.Eccentricity);
        var cos = DetMath.Cos(anomaly);
        var sin = DetMath.Sin(anomaly);

        // dE/dt = n / (1 − e cos E), so v = n·a / (1 − e cos E) · (−sin E, √(1 − e²) cos E); 1 − e cos E = (1 − e) + e·(1 − cos E).
        var versine = Versine(cos, sin);
        var e = Elements.Eccentricity;
        var speed = _speed / ((1 - e) + (e * versine));
        var velocity = (_periapsis * (-sin * speed)) + (_ahead * (_root * cos * speed));
        return new OrbitState(Place(sin, versine), velocity);
    }

    // cos E − e = (1 − e) − (1 − cos E). Near periapsis cos E − e and 1 − e cos E cancel all but the last digits of
    // (1 − e), which cost energy 3e-10 at e = 0.999 (it grows as 1 / (1 − e)²); 1 − e is exact for e ≥ 0.5 and the
    // versine below keeps its own digits, so both stay accurate to a few ulp of their value.
    private double3 Place(double sin, double versine) =>
        (_periapsis * (SemiMajorAxis * ((1 - Elements.Eccentricity) - versine))) + (_ahead * (_semiMinorAxis * sin));

    // 1 − cos E, from sin² E / (1 + cos E) where cos E is positive, so it does not cancel near periapsis.
    private static double Versine(double cos, double sin) => cos > 0 ? sin * sin / (1 + cos) : 1 - cos;

    private static void RequirePositive(double semiMajorAxis)
    {
        if (!(semiMajorAxis > 0) || !double.IsFinite(semiMajorAxis))
        {
            throw new ArgumentOutOfRangeException(nameof(semiMajorAxis), semiMajorAxis, "The semi-major axis must be positive and finite.");
        }
    }
}

/// <summary>A body's position and velocity relative to its parent, in the parent's inertial axes.</summary>
/// <param name="Position">Metres from the parent's centre.</param>
/// <param name="Velocity">Metres per second.</param>
public readonly record struct OrbitState(double3 Position, double3 Velocity);
