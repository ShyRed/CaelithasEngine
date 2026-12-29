using System.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Physics;

/// <summary>
/// The physics a Generator returns with its mesh: mass, centre of mass and colliders, in the mesh's own axes and metres
/// (docs/design/physics.md, "Generated content").
/// </summary>
/// <remarks>
/// Colliders are fitted from the Generator's own data, such as a tree's skeleton or a rock's simplified level, never
/// from the render mesh. The description is part of the Generator's output, so it is cached and golden-tested with
/// the mesh. Wheels, wings, buoyancy points and Seats join it with Vehicles; a <see cref="PhysicsScene"/> collides with it.
/// </remarks>
/// <example>
/// <code>
/// var trunk = new PhysicsDescription(mass: 900, centreOfMass: new Vector3(0, 3, 0),
///     capsules: [new CapsuleCollider(Vector3.Zero, new Vector3(0, 6, 0), 0.35f)]);
/// </code>
/// </example>
[GameplayOutput]
public sealed class PhysicsDescription
{
    /// <summary>The most points a convex hull collider may have.</summary>
    public const int MaxHullPoints = 64;

    private readonly BoxCollider[] _boxes;
    private readonly CapsuleCollider[] _capsules;
    private readonly HullCollider[] _hulls;

    /// <summary>Creates a description; it copies the colliders.</summary>
    /// <param name="mass">The mass in kilograms; zero for content that never moves.</param>
    /// <param name="centreOfMass">The centre of mass.</param>
    /// <param name="boxes">Box colliders.</param>
    /// <param name="capsules">Capsule colliders.</param>
    /// <param name="hulls">Convex hull colliders.</param>
    /// <exception cref="ArgumentOutOfRangeException">The mass is negative or not finite.</exception>
    public PhysicsDescription(
        float mass,
        Vector3 centreOfMass,
        ReadOnlySpan<BoxCollider> boxes = default,
        ReadOnlySpan<CapsuleCollider> capsules = default,
        ReadOnlySpan<HullCollider> hulls = default)
    {
        if (!float.IsFinite(mass) || mass < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(mass), mass, "The mass must be finite and not negative.");
        }

        Mass = mass;
        CentreOfMass = centreOfMass;
        _boxes = boxes.ToArray();
        _capsules = capsules.ToArray();
        _hulls = hulls.ToArray();
    }

    /// <summary>No mass and no colliders: content nothing collides with, such as grass.</summary>
    public static PhysicsDescription None { get; } = new(0, Vector3.Zero);

    /// <summary>The mass in kilograms; zero for content that never moves.</summary>
    public float Mass { get; }

    /// <summary>The centre of mass.</summary>
    public Vector3 CentreOfMass { get; }

    /// <summary>Box colliders.</summary>
    public ReadOnlySpan<BoxCollider> Boxes => _boxes;

    /// <summary>Capsule colliders.</summary>
    public ReadOnlySpan<CapsuleCollider> Capsules => _capsules;

    /// <summary>Convex hull colliders.</summary>
    public ReadOnlySpan<HullCollider> Hulls => _hulls;
}

/// <summary>A box collider.</summary>
/// <param name="Centre">Its centre.</param>
/// <param name="Rotation">Its rotation, a unit quaternion.</param>
/// <param name="HalfExtents">Half its size along each of its own axes.</param>
public readonly record struct BoxCollider(Vector3 Centre, Quaternion Rotation, Vector3 HalfExtents);

/// <summary>A capsule collider: every point within <paramref name="Radius"/> of the segment from A to B.</summary>
/// <param name="A">One end of its axis.</param>
/// <param name="B">The other end.</param>
/// <param name="Radius">Its radius.</param>
public readonly record struct CapsuleCollider(Vector3 A, Vector3 B, float Radius);

/// <summary>A convex hull collider: the hull of up to <see cref="PhysicsDescription.MaxHullPoints"/> points.</summary>
[GameplayOutput]
public sealed class HullCollider
{
    private readonly Vector3[] _points;

    /// <summary>Creates a hull collider; it copies the points.</summary>
    /// <param name="points">At least four points, at most <see cref="PhysicsDescription.MaxHullPoints"/>; they need not all be on the hull.</param>
    /// <exception cref="ArgumentException">Fewer than four or more than <see cref="PhysicsDescription.MaxHullPoints"/> points.</exception>
    public HullCollider(ReadOnlySpan<Vector3> points)
    {
        if (points.Length is < 4 or > PhysicsDescription.MaxHullPoints)
        {
            throw new ArgumentException($"A hull collider takes 4 to {PhysicsDescription.MaxHullPoints} points, not {points.Length}.", nameof(points));
        }

        _points = points.ToArray();
    }

    /// <summary>The points.</summary>
    public ReadOnlySpan<Vector3> Points => _points;
}
