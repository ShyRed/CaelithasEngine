using Brutal.Numerics;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CsCheck;

namespace CaelithasEngine.Rendering.Tests.Terrain;

// The ground camera on a real terrain Surface: wherever it stands and however it walks or turns, its eye stays its eye
// height above the sampled ground, or the sea where that is higher, it looks along its heading with up away from the body's centre, a step covers its
// length on the reference sphere, and a step forward and back returns to the start.
public sealed class GroundCameraTests
{
    [Fact]
    public void Walking_keeps_the_eye_above_the_sampled_ground_looking_along_the_heading()
    {
        var surface = TerrainStreamingTests.Surface();
        var centre = new UniversePosition(new ReferenceFrames().Root, new double3(10, -20, 30));
        var component = Gen.Double[-1, 1];
        Gen.Select(Gen.Select(component, component, component), Gen.Select(component, component, component), Gen.Double[-3000, 3000], Gen.Double[-3000, 3000], Gen.Double[-4, 4])
            .Sample((d, h, forward, right, turn) =>
            {
                var direction = new double3(d.Item1, d.Item2, d.Item3);
                var heading = new double3(h.Item1, h.Item2, h.Item3);
                if (Length(direction) < 0.1 || Length(Cross(direction, heading)) < 0.1)
                {
                    return;
                }

                var walker = new GroundCamera(surface, centre, direction, heading) { EyeHeight = 2 };
                var start = walker.Direction;
                AssertStands(walker, centre);

                walker.Walk(forward, right);
                AssertStands(walker, centre);
                var arc = Math.Atan2(Length(Cross(start, walker.Direction)), Dot(start, walker.Direction)) * surface.Radius;
                Assert.Equal(Math.Sqrt((forward * forward) + (right * right)), arc, 1e-6);

                walker.Walk(-forward, -right);
                Assert.True(Length(walker.Direction - start) < 1e-9, $"Back and forth ended {Length(walker.Direction - start) * surface.Radius:F6} m off.");

                walker.Turn(turn);
                walker.Pitch = 0.3;
                AssertStands(walker, centre);
            },
            iter: 200);
    }

    private static void AssertStands(GroundCamera walker, UniversePosition centre)
    {
        var surface = walker.Surface;
        var up = walker.Direction;
        Assert.Equal(1, Length(up), 1e-12);
        Assert.Equal(1, Length(walker.Heading), 1e-12);
        Assert.Equal(0, Dot(up, walker.Heading), 1e-12);

        var position = walker.Camera.Position.Offset - centre.Offset;
        Assert.Equal(surface.Radius + Math.Max(surface.Sample(up).Height, surface.SampleLiquid(up).Level) + walker.EyeHeight, Length(position), 1e-6);
        Assert.Equal(1, Dot(position * (1 / Length(position)), up), 1e-12);

        // The camera's axes in its frame: +Y up turned back by the pitch, −Z the heading turned up by it.
        var view = new CameraView(walker.Camera, 1);
        var (sin, cos) = Math.SinCos(walker.Pitch);
        var forward = (walker.Heading * cos) + (up * sin);
        var cameraUp = (up * cos) - (walker.Heading * sin);
        Assert.True(Length(Wide(view.ViewRow1) - cameraUp) < 1e-6, $"Up is {view.ViewRow1}, expected {cameraUp}.");
        Assert.True(Length(Wide(view.ViewRow2) + forward) < 1e-6, $"Back is {view.ViewRow2}, expected {forward * -1}.");
    }

    private static double3 Wide(float3 v) => new(v.X, v.Y, v.Z);

    private static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double Length(double3 v) => Math.Sqrt(Dot(v, v));
}
