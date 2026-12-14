using Brutal.Numerics;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Views;

// The camera path as the GPU runs it (CPU double maths, then the shader's float maths, mirrored by CameraRelative.Apply,
// CameraView.ToView and CameraView.Clip) against an exact oracle, as slice 1a's spike measured it
// (docs/research/precision-and-rebasing.md section 6).
public sealed class CameraViewTests
{
    // 2^-32 m: positions on this grid subtract exactly in Int128.
    private const double Unit = 1.0 / 4294967296.0;
    private const double Au = 1.495978707e11;

    // A 4K row count at 60 degrees: pixels from the centre per unit of NDC.
    private const double HalfHeight = 1080;

    private static readonly FrameId Frame = new ReferenceFrames().Root;

    // Camera within 1e9 m of its frame's origin, a vertex 0.1 m to 1 AU in front of it, 0 to 4 km from its mesh's origin.
    private static readonly Gen<(double3 Camera, doubleQuat Turn, double3 Direction, double Distance, double3 Local)> Cases = Gen.Select(
        Vector(5.7e8), Gen.Double[-1, 1].Array[4], Gen.Double[-0.4, 0.4].Array[2], Gen.Double[-1, 11.17], Vector(4e3),
        (camera, q, tilt, exponent, local) => (
            camera,
            Rotation.Normalize(new doubleQuat(q[0], q[1], q[2], q[3] + 1e-3)),
            new double3(tilt[0], tilt[1], -1),
            Math.Pow(10, exponent),
            local));

    [Fact]
    public void A_camera_relative_vertex_lands_within_2_5e_3_px_of_its_exact_position_from_10_cm_to_1_AU()
    {
        Cases.Sample(
            sample =>
            {
                var camera = new Camera { Position = new UniversePosition(Frame, OnGrid(sample.Camera)), Orientation = sample.Turn };
                var view = new CameraView(camera, aspect: 1);

                // The vertex sits Distance along a direction in the camera's view; its mesh's origin is Local behind it.
                var direction = Normalize(Rotate(sample.Turn, sample.Direction));
                var local = new float3((float)sample.Local.X, (float)sample.Local.Y, (float)sample.Local.Z);
                var vertex = sample.Camera + (direction * sample.Distance);
                var origin = OnGrid(vertex - new double3(local.X, local.Y, local.Z));

                var relative = view.Relative(FrameTransform.Identity, origin, doubleQuat.Identity, 1);
                var clip = view.Clip(view.ToView(relative.Apply(local)));
                var actual = (X: (double)clip.X / clip.W * HalfHeight, Y: (double)clip.Y / clip.W * HalfHeight);
                var expected = Oracle(view, camera.Position.Offset, origin, local);

                var error = Math.Max(Math.Abs(actual.X - expected.X), Math.Abs(actual.Y - expected.Y));
                Assert.True(
                    error <= 2.5e-3,
                    $"{error:E2} px off at {sample.Distance:E2} m with the mesh origin {Length(sample.Local):F0} m away and the camera {Length(sample.Camera):E2} m from its frame's origin.");
            },
            iter: 20_000);
    }

    // An instance in an Instance Group stores its origin as floats from the group's, which is the hi/lo pair (the 1b
    // spike's layout). Near the camera the instance's origin then rounds to a float of its distance, about 1.9e-6 m
    // 32 m away: 3.6e-3 px at 4K seen from 1 m, the bar below, where a lone mesh keeps 2.5e-3 px from 10 cm.
    [Fact]
    public void An_instance_vertex_512_m_from_its_group_origin_and_32_m_from_its_own_errs_under_5e_3_px_at_1_m_from_10_cm_to_1_AU()
    {
        Cases.Sample(
            sample =>
            {
                var camera = new Camera { Position = new UniversePosition(Frame, OnGrid(sample.Camera)), Orientation = sample.Turn };
                var view = new CameraView(camera, aspect: 1);
                var direction = Normalize(Rotate(sample.Turn, sample.Direction));

                // The shared cases' offsets of up to 4 km per axis, scaled to 32 m from the instance's origin and about
                // 512 m from the group's, the second with its axes swapped round so the two are not parallel.
                var local = new float3((float)(sample.Local.X / 125), (float)(sample.Local.Y / 125), (float)(sample.Local.Z / 125));
                var position = new float3((float)(sample.Local.Z / 7.8), (float)(sample.Local.X / 7.8), (float)(sample.Local.Y / 7.8));
                var vertex = sample.Camera + (direction * sample.Distance);
                var origin = OnGrid(vertex - new double3(local.X + (double)position.X, local.Y + (double)position.Y, local.Z + (double)position.Z));

                var group = new GroupView(view.Relative(FrameTransform.Identity, origin, doubleQuat.Identity, 1), 1);
                var record = new InstanceRecord(position, doubleQuat.Identity, 1, 0, default);
                var clip = view.Clip(view.ToView(group.Place(record, local)));
                var actual = (X: (double)clip.X / clip.W * HalfHeight, Y: (double)clip.Y / clip.W * HalfHeight);
                var expected = Oracle(view, camera.Position.Offset, OnGrid(origin + new double3(position.X, position.Y, position.Z)), local);
                var error = Math.Max(Math.Abs(actual.X - expected.X), Math.Abs(actual.Y - expected.Y));
                var bar = (5e-3 / sample.Distance) + 5e-4;
                Assert.True(error <= bar, $"{error:E2} px off at {sample.Distance:E2} m, over the bar of {bar:E2} px.");
            },
            iter: 20_000);
    }

    [Theory]
    [InlineData(0.1, 1.0)]          // the near plane maps to 1
    [InlineData(1.0, 0.1)]
    [InlineData(6.4e6, 1.5625e-8)]
    [InlineData(1e9, 1e-10)]
    [InlineData(Au, 6.684587122268445e-13)]
    public void Reversed_Z_puts_the_near_plane_at_1_and_infinity_at_0(double distance, double depth)
    {
        var view = new CameraView(new Camera { Position = new UniversePosition(Frame, default) }, aspect: 1);

        var clip = view.Clip(new float3(0, 0, (float)-distance));

        Assert.Equal(depth, clip.Z / clip.W, depth * 1e-6);
        Assert.Equal((float)distance, clip.W);
        Assert.True(view.Clip(new float3(0, 0, -0.05f)) is var inside && inside.Z > inside.W, "Points nearer than the near plane must fall outside the clip volume.");
    }

    // Exact: the difference of grid positions in Int128, then the float view rotation the GPU uses, read as doubles,
    // and the projection in double.
    private static (double X, double Y) Oracle(in CameraView view, double3 camera, double3 origin, float3 local)
    {
        var exact = new double3(
            Exact(origin.X, local.X, camera.X), Exact(origin.Y, local.Y, camera.Y), Exact(origin.Z, local.Z, camera.Z));
        var r0 = view.ToView(new float3(1, 0, 0));
        var r1 = view.ToView(new float3(0, 1, 0));
        var r2 = view.ToView(new float3(0, 0, 1));
        var v = new double3(
            (r0.X * exact.X) + (r1.X * exact.Y) + (r2.X * exact.Z),
            (r0.Y * exact.X) + (r1.Y * exact.Y) + (r2.Y * exact.Z),
            (r0.Z * exact.X) + (r1.Z * exact.Y) + (r2.Z * exact.Z));
        var projection = view.Projection;
        var depth = -v.Z;
        return ((double)projection.X * v.X / depth * HalfHeight, -(double)projection.Y * v.Y / depth * HalfHeight);
    }

    private static double Exact(double origin, float local, double camera)
    {
        var units = Grid(origin) + Grid(local) - Grid(camera);
        return (double)units * Unit;
    }

    private static Int128 Grid(double metres) => (Int128)Math.Round(metres / Unit);

    private static double3 OnGrid(double3 v) => new((double)Grid(v.X) * Unit, (double)Grid(v.Y) * Unit, (double)Grid(v.Z) * Unit);

    private static Gen<double3> Vector(double size) =>
        Gen.Double[-1, 1].Array[3].Select(v => new double3(v[0] * size, v[1] * size, v[2] * size));

    private static double3 Rotate(doubleQuat q, double3 v)
    {
        var u = new double3(q.X, q.Y, q.Z);
        var t = Cross(u, v) * 2;
        return v + (t * q.W) + Cross(u, t);
    }

    private static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double Length(double3 v) => Math.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z));

    private static double3 Normalize(double3 v) => v * (1 / Length(v));
}
