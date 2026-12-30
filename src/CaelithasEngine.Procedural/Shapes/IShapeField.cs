using System.Numerics;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>A solid as a function of place: negative inside, zero on its surface, and near there about the distance to it, in metres.</summary>
/// <remarks>
/// <para>
/// A game adds a form of its own to a <see cref="ShapeDraft"/> by implementing this. Outside, the value may be up to twice the way to the
/// solid, not more: the mesher skips ahead by half of it, and would otherwise step over the surface. It may be less. Inside, only its sign
/// counts to the mesher. It should change evenly, by no more than twice the way: where it jumps, a Blend shows a crack.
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

/// <summary>A form that knows how far the solid is at least, beside its field, which may overstate that far off.</summary>
internal interface IShapeClearance
{
    /// <summary>How much room there is around a point outside, never more than there really is; 0 or less where that isn't known.</summary>
    double Clear(double x, double y, double z);
}
