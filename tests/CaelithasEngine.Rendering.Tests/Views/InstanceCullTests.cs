using Brutal.Numerics;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Views;

// The cull's maths as the GPU runs it (InstanceCull, the CPU mirror of cull.slang) against a double-precision oracle of
// the same tests: a sphere farther than its radius outside a frustum plane, or wholly nearer than the near plane, is
// culled; otherwise it draws in the finest Detail Level whose switch height its height on screen reaches.
public sealed class InstanceCullTests
{
    private static readonly FrameId Frame = new ReferenceFrames().Root;

    private static readonly Gen<Scene> Scenes =
        from camera in Vector(1e9)
        from turn in Gen.Double[-1, 1].Array[4]
        from fov in Gen.Double[0.3, 2.0]
        from aspect in Gen.Double[0.5, 2.5]
        from groupOffset in Vector(1e4)
        from position in Vector(512)
        from rotation in Gen.Double[-1, 1].Array[4]
        from scale in Gen.Float[0.25f, 4f]
        from centre in Vector(3)
        from radius in Gen.Float[0.05f, 30f]
        from distance in Gen.Double[-1, 4]
        from levels in Gen.Int[1, InstanceCull.MaxLevels]
        from heights in Gen.Float[0f, 1f].Array[InstanceCull.MaxLevels]
        select new Scene(camera, Rotation.Normalize(new doubleQuat(turn[0], turn[1], turn[2], turn[3] + 1e-3)), fov, aspect,
            groupOffset, position, new doubleQuat(rotation[0], rotation[1], rotation[2], rotation[3] + 1e-3), scale, centre, radius,
            Math.Pow(10, distance), levels, heights);

    [Fact]
    public void The_cull_keeps_what_the_frustum_holds_and_picks_the_Detail_Level_by_height_on_screen_from_1_m_to_1e9_m()
    {
        Scenes.Sample(
            scene =>
            {
                var camera = new Camera
                {
                    Position = new UniversePosition(Frame, scene.Camera),
                    Orientation = scene.Turn,
                    VerticalFieldOfView = scene.Fov,
                };
                var view = new CameraView(camera, scene.Aspect);
                var cull = new CullView(view);

                // The group's origin is placed so the instance's sphere lies about Distance in front of the camera, at a
                // random bearing: half of the cases land outside the frustum.
                var record = new InstanceRecord(Narrow(scene.Position), scene.Rotation, scene.Scale, 0, default);
                var q = record.Rotation();
                var sphereCentre = Narrow(scene.Centre);
                var offset = Add(new double3(scene.Position.X, scene.Position.Y, scene.Position.Z), Rotate(q, Widen(sphereCentre) * scene.Scale));
                var ahead = Add(Scale(view.AxisZ, -scene.Distance), Scale(scene.GroupOffset, scene.Distance * 1e-4));
                var groupOrigin = Add(Subtract(scene.Camera, offset), ahead);
                var group = new GroupView(view.Relative(FrameTransform.Identity, groupOrigin, doubleQuat.Identity, 1), 1);
                var mesh = new MeshRow
                {
                    Sphere = new float4(sphereCentre, scene.Radius),
                    SwitchHeight = Descending(scene.Heights),
                    Levels = (uint)scene.Levels,
                };

                var actual = InstanceCull.Level(cull, group, record, mesh);
                var (expected, margin) = Oracle(view, groupOrigin, record, mesh);

                // Within a part in 1e5 of a plane or a switch, float rounding may land either way.
                if (margin > 1e-5)
                {
                    Assert.True(
                        expected == actual,
                        $"Level {actual}, expected {expected}, for a sphere of {scene.Radius * scene.Scale:F2} m at {scene.Distance:E2} m with the camera {Length(scene.Camera):E2} m from its frame's origin.");
                }
            },
            iter: 20_000);
    }

    // The same tests in double, on the instance as the record stores it, with the planes worked exactly; and how far
    // the nearest decision was from going the other way, relative to the sphere's distance.
    private static (int Level, double Margin) Oracle(in CameraView view, double3 groupOrigin, in InstanceRecord record, in MeshRow mesh)
    {
        var q = record.Rotation();
        var sphere = new double3(mesh.Sphere.X, mesh.Sphere.Y, mesh.Sphere.Z);
        var centre = Add(Add(groupOrigin, Widen(record.Position)), Rotate(q, sphere * record.Scale));
        var relative = Subtract(centre, view.Origin);
        var radius = (double)mesh.Sphere.W * record.Scale;
        var v = new double3(Dot(view.AxisX, relative), Dot(view.AxisY, relative), Dot(view.AxisZ, relative));
        var distance = Length(relative);
        var scale = distance + radius;

        double x = view.Projection.X;
        double y = view.Projection.Y;
        var lx = Math.Sqrt((x * x) + 1);
        var ly = Math.Sqrt((y * y) + 1);
        ReadOnlySpan<double> outside =
        [
            (v.Z - radius) + view.Projection.Z,
            (((v.X * x) + v.Z) / lx) - radius,
            (((-v.X * x) + v.Z) / lx) - radius,
            (((v.Y * y) + v.Z) / ly) - radius,
            (((-v.Y * y) + v.Z) / ly) - radius,
        ];
        var margin = double.MaxValue;
        var culled = false;
        foreach (var amount in outside)
        {
            margin = Math.Min(margin, Math.Abs(amount) / scale);
            culled |= amount > 0;
        }

        if (culled)
        {
            return (-1, margin);
        }

        // Height on screen as a fraction of the screen's: f r / d.
        var height = y * radius / distance;
        for (var level = 0; level < mesh.Levels; level++)
        {
            var s = level switch { 0 => mesh.SwitchHeight.X, 1 => mesh.SwitchHeight.Y, 2 => mesh.SwitchHeight.Z, _ => mesh.SwitchHeight.W };
            margin = Math.Min(margin, Math.Abs(height - s) / Math.Max(height, 1e-30));
            if (height >= s)
            {
                return (level, margin);
            }
        }

        return (-1, margin);
    }

    private static float4 Descending(float[] heights)
    {
        var sorted = heights.OrderDescending().ToArray();
        return new float4(sorted[0], sorted[1], sorted[2], sorted[3]);
    }

    private static Gen<double3> Vector(double size) =>
        Gen.Double[-1, 1].Array[3].Select(v => new double3(v[0] * size, v[1] * size, v[2] * size));

    private static double3 Rotate(float4 q, double3 v)
    {
        var u = new double3(q.X, q.Y, q.Z);
        var t = Cross(u, v) * 2;
        return Add(Add(v, t * q.W), Cross(u, t));
    }

    private static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double3 Add(double3 a, double3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    private static double3 Subtract(double3 a, double3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    private static double3 Scale(double3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Length(double3 v) => Math.Sqrt(Dot(v, v));

    private static double3 Widen(float3 v) => new(v.X, v.Y, v.Z);

    private static float3 Narrow(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    private sealed record Scene(
        double3 Camera, doubleQuat Turn, double Fov, double Aspect, double3 GroupOffset, double3 Position, doubleQuat Rotation,
        float Scale, double3 Centre, float Radius, double Distance, int Levels, float[] Heights);
}
