using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Universe;

/// <summary>Rotations for Reference Frames, built with <see cref="DetMath"/> so every machine gets the same bits.</summary>
/// <remarks>
/// Quaternions are Hamilton's, rotating vectors actively: <c>Compose(a, b)</c> turns by <c>b</c> first, then <c>a</c>.
/// Axes are right-handed and angles are counter-clockwise looking down the axis. BRUTAL's own factories call the
/// runtime's trigonometry, which differs between operating systems, so frame code uses these instead.
/// </remarks>
[Deterministic]
public static class Rotation
{
    /// <summary>A turn of <paramref name="angle"/> radians about a unit axis.</summary>
    public static doubleQuat About(double3 unitAxis, double angle)
    {
        var half = angle * 0.5;
        var sin = DetMath.Sin(half);
        return new doubleQuat(unitAxis.X * sin, unitAxis.Y * sin, unitAxis.Z * sin, DetMath.Cos(half));
    }

    /// <summary>The rotation <paramref name="second"/> after <paramref name="first"/>.</summary>
    public static doubleQuat Compose(doubleQuat second, doubleQuat first) => new(
        (second.W * first.X) + (second.X * first.W) + (second.Y * first.Z) - (second.Z * first.Y),
        (second.W * first.Y) - (second.X * first.Z) + (second.Y * first.W) + (second.Z * first.X),
        (second.W * first.Z) + (second.X * first.Y) - (second.Y * first.X) + (second.Z * first.W),
        (second.W * first.W) - (second.X * first.X) - (second.Y * first.Y) - (second.Z * first.Z));

    /// <summary>The quaternion scaled to unit length; a zero quaternion becomes the identity.</summary>
    public static doubleQuat Normalize(doubleQuat rotation)
    {
        var lengthSquared = (rotation.X * rotation.X) + (rotation.Y * rotation.Y) + (rotation.Z * rotation.Z) + (rotation.W * rotation.W);
        if (lengthSquared == 0)
        {
            return doubleQuat.Identity;
        }

        var scale = 1 / Math.Sqrt(lengthSquared);
        return new doubleQuat(rotation.X * scale, rotation.Y * scale, rotation.Z * scale, rotation.W * scale);
    }
}
