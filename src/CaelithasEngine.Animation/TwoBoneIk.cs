using System.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Animation;

/// <summary>Bends a limb of two bones, such as a leg or an arm, so that its end reaches a point.</summary>
/// <example>
/// <code>
/// var (knee, ankle) = TwoBoneIk.Solve(hip, target, pole: Vector3.UnitZ, upper: 0.45f, lower: 0.42f);
/// </code>
/// </example>
public static class TwoBoneIk
{
    /// <summary>Where the middle joint and the end go.</summary>
    /// <remarks>Both bones keep their lengths. A target out of reach is pointed at with the limb stretched straight, and one
    /// closer than the bones' difference with it folded.</remarks>
    /// <param name="root">The first joint, such as the hip.</param>
    /// <param name="target">Where the end should be.</param>
    /// <param name="pole">The direction the middle joint bends towards. Any length but zero.</param>
    /// <param name="upper">The first bone's length, above 0.</param>
    /// <param name="lower">The second bone's length, above 0.</param>
    /// <returns>The middle joint and the end.</returns>
    [HotPath]
    public static (Vector3 Middle, Vector3 End) Solve(Vector3 root, Vector3 target, Vector3 pole, float upper, float lower)
    {
        var (along, bend, distance) = Towards(root, target, pole);
        var reach = Math.Clamp(distance, MathF.Abs(upper - lower), upper + lower);
        var share = reach > 1e-6f ? ((reach * reach) + (upper * upper) - (lower * lower)) / (2 * reach) : 0;
        var height = MathF.Sqrt(MathF.Max(0, (upper * upper) - (share * share)));
        return (root + (along * share) + (bend * height), root + (along * reach));
    }

    // The way to the target, and at right angles to it the way the limb bends; any will do where the pole lies along it, to
    // within a milliradian: what is left of the pole there is mostly rounding, and points partly along the limb.
    [HotPath]
    internal static (Vector3 Along, Vector3 Bend, float Distance) Towards(Vector3 root, Vector3 target, Vector3 pole)
    {
        var line = target - root;
        var distance = line.Length();
        var along = distance > 1e-6f ? line / distance : -Vector3.UnitY;
        if (pole.LengthSquared() < 1e-20f)
        {
            // Squares of so short a pole are too small for a float to hold well.
            var most = MathF.Max(MathF.Max(MathF.Abs(pole.X), MathF.Abs(pole.Y)), MathF.Abs(pole.Z));
            pole = most > 0 ? pole / most : pole;
        }

        var bend = pole - (along * Vector3.Dot(pole, along));
        if (bend.LengthSquared() <= 1e-6f * pole.LengthSquared())
        {
            var other = MathF.Abs(along.X) < 0.7f ? Vector3.UnitX : Vector3.UnitZ;
            bend = other - (along * Vector3.Dot(other, along));
        }

        return (along, Vector3.Normalize(bend), distance);
    }
}
