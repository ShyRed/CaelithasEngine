using Brutal.Numerics;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Views;

// The sun's cascades on the CPU (SunShadows), and the choice of cascade as shadows.slang makes it in float
// (SunShadows.Select and Weights mirror it): slice 20's measured bars in docs/plans/m3-slices-forest.md.
public sealed class SunShadowsTests
{
    private static readonly FrameId Frame = new ReferenceFrames().Root;
    private static readonly ShadowSettings High = ShadowSettings.Of(ShadowQuality.High, software: false);

    // A camera anywhere on a shell 6,400 km from its frame's origin, turned any way, and a sun anywhere above or below.
    private static readonly Gen<(double3 Camera, doubleQuat Turn, double3 Sun, double3 Step)> Poses = Gen.Select(
        Gen.Double[-1, 1].Array[3], Gen.Double[-1, 1].Array[4], Gen.Double[-1, 1].Array[3], Gen.Double[-1, 1].Array[3],
        (camera, q, sun, step) => (
            Normalize(new double3(camera[0], camera[1], camera[2] + 1e-3)) * 6.4e6,
            Normalize(new doubleQuat(q[0], q[1], q[2], q[3] + 1e-3)),
            Normalize(new double3(sun[0], sun[1] + 1e-3, sun[2])),
            new double3(step[0], step[1], step[2])));

    // A camera moving less than a texel of the nearest cascade moves each cascade by whole texels, so a fixed point
    // lands on the same spot of a texel in the map: the shadow's edges do not crawl. The point is followed through the
    // receivers' float maths.
    [Fact]
    public void A_snapped_cascade_moves_a_fixed_point_by_whole_texels_under_sub_texel_camera_motion_6400_km_from_the_body_centre()
    {
        Poses.Sample(
            pose =>
            {
                var sun = new SunShadows();
                var before = Prepare(sun, pose.Camera, pose.Turn, pose.Sun);
                var first = Receiver(sun, before);
                var step = pose.Step * (sun[0].Texel * 0.99 / Math.Sqrt(3));
                var after = Prepare(sun, pose.Camera + step, pose.Turn, pose.Sun);
                var second = Receiver(sun, after);

                for (var c = 0; c < High.Cascades; c++)
                {
                    // A point a third of the way into the cascade's box, ahead of the camera.
                    var point = pose.Camera - (before.AxisZ * (sun[c].Extent(High.Size) / 3));
                    var (u0, v0) = MapTexel(first.Cascades[c], ToView(before, point));
                    var (u1, v1) = MapTexel(second.Cascades[c], ToView(after, point));
                    var du = u1 - u0;
                    var dv = v1 - v0;
                    Assert.True(
                        Math.Abs(du - Math.Round(du)) < 0.02 && Math.Abs(dv - Math.Round(dv)) < 0.02,
                        $"Cascade {c} moved a fixed point by ({du:F4}, {dv:F4}) texels.");
                }
            },
            iter: 2_000);
    }

    // Turning the camera keeps every cascade's texel, so its shadows' resolution does not breathe, and each cascade's
    // box holds its whole slice of the frustum.
    [Fact]
    public void A_cascade_keeps_its_texel_size_under_rotation_and_holds_its_slice_of_the_frustum()
    {
        Poses.Sample(
            pose =>
            {
                var sun = new SunShadows();
                var view = Prepare(sun, pose.Camera, pose.Turn, pose.Sun);
                var texels = new double[High.Cascades];
                for (var c = 0; c < High.Cascades; c++)
                {
                    texels[c] = sun[c].Texel;
                }

                var receiver = Receiver(sun, view);
                Span<double> ends = stackalloc double[High.Cascades + 1];
                SunShadows.Splits(ShadowSettings.Near, High.Far, ShadowSettings.Lambda, ends);
                Assert.Equal(ShadowSettings.Near, ends[0]);
                Assert.Equal(High.Far, ends[^1]);
                var (tanX, tanY) = Tangents(view);
                for (var c = 0; c < High.Cascades; c++)
                {
                    foreach (var d in (ReadOnlySpan<double>)[ends[c], ends[c + 1]])
                    {
                        foreach (var corner in (ReadOnlySpan<(int, int)>)[(-1, -1), (-1, 1), (1, -1), (1, 1)])
                        {
                            var p = new float3((float)(corner.Item1 * tanX * d), (float)(corner.Item2 * tanY * d), (float)-d);
                            Assert.True(SunShadows.Inside(receiver.Cascades[c], p).Inside, $"Cascade {c} misses its slice's corner {d:F2} m away.");
                        }
                    }
                }

                _ = Prepare(sun, pose.Camera, Normalize(new doubleQuat(pose.Step.X, pose.Step.Y, pose.Step.Z, 0.5)), pose.Sun);
                for (var c = 0; c < High.Cascades; c++)
                {
                    Assert.Equal(texels[c], sun[c].Texel);
                }
            },
            iter: 2_000);
    }

    // Moving a point a centimetre changes what each cascade contributes to its shadow by no more than the blend band's
    // slope allows: no seam where one cascade hands over to the next, or to lit past the last. A cascade not yet drawn
    // gives nothing.
    [Fact]
    public void The_cascade_pick_is_continuous_across_the_blend_band()
    {
        var points = Gen.Select(Gen.Double[-1, 1], Gen.Double[-1, 1], Gen.Double[-0.3, 3.1], Gen.Double[-1, 1].Array[3], (x, y, exponent, step) => (x, y, Math.Pow(10, exponent), step));
        Gen.Select(Poses, points).Sample(
            sample =>
            {
                var (pose, (x, y, distance, step)) = sample;
                var sun = new SunShadows();
                var view = Prepare(sun, pose.Camera, pose.Turn, pose.Sun);
                var receiver = Receiver(sun, view);
                var (tanX, tanY) = Tangents(view);
                var p = new float3((float)(x * tanX * distance), (float)(y * tanY * distance), (float)-distance);
                var delta = Normalize(new double3(step[0], step[1], step[2] + 1e-3)) * 0.01;
                var q = p + new float3((float)delta.X, (float)delta.Y, (float)delta.Z);

                Span<float> a = stackalloc float[ShadowSettings.MaxCascades];
                Span<float> b = stackalloc float[ShadowSettings.MaxCascades];
                SunShadows.Weights(receiver, p, a);
                SunShadows.Weights(receiver, q, b);
                var bar = (0.01f * receiver.Cascades[0].Scales.X / ShadowSettings.Band * 2) + 1e-4f;
                for (var c = 0; c < ShadowSettings.MaxCascades; c++)
                {
                    Assert.True(Math.Abs(a[c] - b[c]) <= bar, $"Cascade {c}'s share jumps from {a[c]} to {b[c]} {distance:F1} m away.");
                }

                // Prepared once, a far cascade has not had its turn yet: it holds no point, so its layer is not read.
                var once = new SunShadows();
                once.Prepare(High, view, tanX, tanY, pose.Sun, anchor: default, content: 0);
                var first = Receiver(once, view);
                for (var c = 0; c < High.Cascades; c++)
                {
                    Assert.True(once[c].Drawn || !SunShadows.Inside(first.Cascades[c], p).Inside, $"Cascade {c}, never drawn, holds a point {distance:F1} m away.");
                }
            },
            iter: 5_000);
    }

    // Every cascade drawn: the far ones take alternate Frames, so the same pose is prepared twice.
    private static CameraView Prepare(SunShadows sun, double3 position, doubleQuat turn, double3 toLight)
    {
        var camera = new Camera { Position = new UniversePosition(Frame, position), Orientation = turn };
        var view = new CameraView(camera, 16.0 / 9);
        var (tanX, tanY) = Tangents(view);
        sun.Prepare(High, view, tanX, tanY, toLight, anchor: default, content: 0);
        sun.Prepare(High, view, tanX, tanY, toLight, anchor: default, content: 0);
        return view;
    }

    private static ShadowConstants Receiver(SunShadows sun, in CameraView view) => sun.Receiver(view, FrameTransform.Identity);

    private static (double X, double Y) Tangents(in CameraView view) => (1 / (double)view.Projection.X, 1 / (double)view.Projection.Y);

    // A point relative to the camera in its view axes, as the GPU gets it.
    private static float3 ToView(in CameraView view, double3 point)
    {
        var d = point - view.Origin;
        return new float3((float)Dot(d, view.AxisX), (float)Dot(d, view.AxisY), (float)Dot(d, view.AxisZ));
    }

    // shadows.slang's map coordinates of a point in texels, in float.
    private static (double U, double V) MapTexel(in ShadowCascadeConstants c, float3 p)
    {
        var x = (c.RowX.X * p.X) + (c.RowX.Y * p.Y) + (c.RowX.Z * p.Z) + c.RowX.W;
        var y = (c.RowY.X * p.X) + (c.RowY.Y * p.Y) + (c.RowY.Z * p.Z) + c.RowY.W;
        var size = High.Size;
        return ((((x * c.Scales.X * 0.5f) + 0.5f) * size), (((-y * c.Scales.X * 0.5f) + 0.5f) * size));
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double3 Normalize(double3 v) => v * (1 / Math.Sqrt(Dot(v, v)));

    private static doubleQuat Normalize(doubleQuat q)
    {
        var length = Math.Sqrt((q.X * q.X) + (q.Y * q.Y) + (q.Z * q.Z) + (q.W * q.W));
        return new doubleQuat(q.X / length, q.Y / length, q.Z / length, q.W / length);
    }
}
