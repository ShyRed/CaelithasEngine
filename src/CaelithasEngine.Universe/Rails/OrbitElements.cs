using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Universe.Rails;

/// <summary>
/// An orbit's shape, orientation and phase: every Keplerian element but its size and period, which
/// <see cref="Orbit.Physical"/> derives or <see cref="Orbit.Pinned"/> states. The defaults are a circle in the parent's
/// xy plane, at periapsis at the Universe epoch.
/// </summary>
/// <remarks>
/// Angles are radians, in the parent's inertial axes: the reference plane is its xy plane and the reference direction
/// its +x. An orbit with an inclination above π/2 is retrograde.
/// </remarks>
[Deterministic]
public readonly record struct OrbitElements
{
    /// <summary>Eccentricity, from 0 (a circle) to 0.999.</summary>
    public double Eccentricity { get; init; }

    /// <summary>Inclination <c>i</c> to the parent's xy plane, from 0 to π.</summary>
    public double Inclination { get; init; }

    /// <summary>Longitude of the ascending node <c>Ω</c>, from the parent's +x.</summary>
    public double AscendingNode { get; init; }

    /// <summary>Argument of periapsis <c>ω</c>, from the ascending node in the direction of motion.</summary>
    public double ArgumentOfPeriapsis { get; init; }

    /// <summary>Mean anomaly <c>M0</c> at <see cref="Epoch"/>.</summary>
    public double MeanAnomalyAtEpoch { get; init; }

    /// <summary>The instant the mean anomaly is <see cref="MeanAnomalyAtEpoch"/>.</summary>
    public UniverseTime Epoch { get; init; }
}
