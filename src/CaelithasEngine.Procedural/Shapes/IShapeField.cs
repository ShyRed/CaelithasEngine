using System.Numerics;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>A solid as a function of place: negative inside, zero on its surface, and near there about the distance to it, in metres.</summary>
/// <remarks>
/// <para>
/// A game adds a form of its own to a <see cref="ShapeDraft"/> by implementing this. The value may be wrong by a factor of two at most:
/// the mesher skips ahead by half of it, and would otherwise step over the surface. It never needs to be exact away from the surface.
/// </para>
/// <para>
/// Several threads call <see cref="Distance"/> at once, so an implementation changes nothing. Where a collider is made from it, it keeps
/// to exact arithmetic: <c>+ − × ÷</c>, square roots and <c>DetMath</c> (ADR 0029).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// sealed class Ring(double radius, double thickness) : IShapeField
/// {
///     public (Vector3 Min, Vector3 Max) Bounds => (new((float)-(radius + thickness)), new((float)(radius + thickness)));
///
///     public double Distance(double x, double y, double z)
///     {
///         var out_ = Math.Sqrt((x * x) + (z * z)) - radius;
///         return Math.Sqrt((out_ * out_) + (y * y)) - thickness;
///     }
/// }
/// </code>
/// </example>
public interface IShapeField
{
    /// <summary>A box that holds the solid.</summary>
    (Vector3 Min, Vector3 Max) Bounds { get; }

    /// <summary>The field at a point.</summary>
    double Distance(double x, double y, double z);
}
