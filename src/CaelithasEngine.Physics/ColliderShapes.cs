using System.Numerics;
using Brutal.JoltApi;
using Brutal.Numerics;

namespace CaelithasEngine.Physics;

/// <summary>Makes one Jolt shape of a <see cref="PhysicsDescription"/>'s colliders, in the mesh's own axes.</summary>
internal static class ColliderShapes
{
    // Jolt rounds the edges of boxes and hulls by this much, or by less where they are thinner.
    private const float Rounding = 0.05f;

    /// <summary>The shape, which the caller disposes once; null for a description without colliders. Any thread.</summary>
    public static Shape? Build(PhysicsDescription description, float scale)
    {
        if (description.Boxes.IsEmpty && description.Capsules.IsEmpty && description.Hulls.IsEmpty)
        {
            return null;
        }

        // Jolt makes one shape of one part, and a tree of boxes over several.
        using var parts = StaticCompoundShapeSettings.Create();
        foreach (var box in description.Boxes)
        {
            var half = box.HalfExtents;
            using var shape = BoxShape.Create(ToFloat3(half), Math.Min(Rounding, MathF.Min(half.X, MathF.Min(half.Y, half.Z)) / 2));
            Add(parts, box.Centre, box.Rotation, shape);
        }

        foreach (var capsule in description.Capsules)
        {
            var axis = capsule.B - capsule.A;
            var length = axis.Length();
            var centre = (capsule.A + capsule.B) / 2;
            if (length < 1e-4f)
            {
                using var ball = SphereShape.Create(capsule.Radius);
                Add(parts, centre, Quaternion.Identity, ball);
                continue;
            }

            using var shape = CapsuleShape.Create(length / 2, capsule.Radius);
            var turn = Axes.TurnTo(ToFloat3(axis / length));
            Add(parts, centre, new Quaternion(turn.X, turn.Y, turn.Z, turn.W), shape);
        }

        Span<float3> points = stackalloc float3[PhysicsDescription.MaxHullPoints];
        foreach (var hull in description.Hulls)
        {
            var count = 0;
            foreach (var point in hull.Points)
            {
                points[count++] = ToFloat3(point);
            }

            using var settings = ConvexHullShapeSettings.Create(points[..count], Rounding);
            using var shape = settings.CreateShape();
            Add(parts, Vector3.Zero, Quaternion.Identity, shape);
        }

        var whole = parts.CreateShape();
        if (scale == 1)
        {
            return whole;
        }

        using (whole)
        {
            return ScaledShape.Create(whole, new float3(scale, scale, scale));
        }
    }

    private static void Add(StaticCompoundShapeSettings parts, Vector3 centre, Quaternion rotation, Shape shape) =>
        parts.AddShape(ToFloat3(centre), new floatQuat(rotation.X, rotation.Y, rotation.Z, rotation.W), shape, 0);

    private static float3 ToFloat3(Vector3 v) => new(v.X, v.Y, v.Z);
}
