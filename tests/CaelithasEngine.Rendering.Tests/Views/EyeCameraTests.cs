using Brutal.Numerics;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Tests.Views;

/// <summary>A camera at somebody's eyes: how mouse and stick turn it, and how it follows a body's feet.</summary>
public sealed class EyeCameraTests
{
    private const double Degree = Math.PI / 180;
    private static readonly double3 Up = new(0, 1, 0);
    private static readonly double3 North = new(0, 0, -1);

    // The mouse turns by how far it moved, in one Frame or in ten. A stick turns by how long it is held.
    [Theory]
    [InlineData(1, false)]
    [InlineData(10, false)]
    [InlineData(10, true)]
    public void LookBy_MouseAndStick_TurnTheSameAtAnyFrameRate(int frames, bool isInverted)
    {
        var mouse = Eyes(new LookSettings { MouseDegreesPerPixel = 0.1, IsMouseInverted = isInverted });
        var stick = Eyes(new LookSettings { TurnDegreesPerSecond = 90, PitchDegreesPerSecond = 40, IsStickInverted = isInverted });
        for (var i = 0; i < frames; i++)
        {
            mouse.LookBy(new float2(300f / frames, -200f / frames), default, 1.0 / frames);
            stick.LookBy(default, new float2(1f / 3, 0.5f), 1.0 / frames);
        }

        // 30 degrees to the right and 20 up; north is −Z, so right is +X.
        foreach (var eyes in new[] { mouse, stick })
        {
            AssertNear(new double3(Math.Sin(30 * Degree), 0, -Math.Cos(30 * Degree)), eyes.Heading);
            Assert.Equal((isInverted ? -20 : 20) * Degree, eyes.Pitch, 1e-6);
            AssertNear((eyes.Heading * Math.Cos(eyes.Pitch)) + (Up * Math.Sin(eyes.Pitch)), Turned(eyes.Camera.Orientation, new double3(0, 0, -1)));
        }

        mouse.LookBy(new float2(0, isInverted ? 1e6f : -1e6f), default, 0);
        Assert.Equal(85 * Degree, mouse.Pitch, 1e-9);
    }

    // Somebody rides to the east and last looked north. For a second and a half nothing happens, then the view comes round and never past it, at any rate of Frames; and a touch of the mouse stops it, for as long as it is to.
    [Theory]
    [InlineData(30)]
    [InlineData(240)]
    public void ComeRound_OnceNobodyLooksElsewhere_FacesTheWayAndStopsAtATouch(int rate)
    {
        var (eyes, east, turned) = (Eyes(new LookSettings { MouseDegreesPerPixel = 0.1 }), new double3(1, 0, 0), new List<double>());
        for (var frame = 0; frame < 5 * rate; frame++)
        {
            eyes.LookBy(default, default, 1.0 / rate);
            eyes.ComeRound(east, 1.0 / rate);
            turned.Add(Math.Atan2(eyes.Heading.X, -eyes.Heading.Z) / Degree);
        }

        Assert.Equal(0, turned[(int)(1.4 * rate)], 1e-9);
        Assert.InRange(turned[2 * rate], 25, 60);
        Assert.Equal(90, turned[^1], 0.1);
        Assert.All(turned.Zip(turned.Skip(1)), static pair => Assert.InRange(pair.Second - pair.First, -1e-9, 12));
        eyes.LookBy(new float2(-900, 0), default, 1.0 / rate);
        eyes.ComeRound(east, 1.0 / rate);
        eyes.LookBy(default, default, 5);
        eyes.ComeRound(east, 5, after: double.PositiveInfinity);
        Assert.InRange(double3.Dot(North, eyes.Heading), 0.999999, 1.000001);
    }

    // Right round a body over both poles: it ends facing as it began, and never turns aside by itself.
    [Fact]
    public void Follow_AroundABody_KeepsFacingAhead()
    {
        const double Radius = 500;
        var eyes = new EyeCamera(At(Up * Radius), Up, North);
        for (var i = 1; i <= 3_600; i++)
        {
            var (sin, cos) = Math.SinCos(i * 0.1 * Degree);
            var up = (Up * cos) + (North * sin);
            eyes.Follow(At(up * Radius), up, up, 1.0 / 60);
            AssertNear((North * cos) - (Up * sin), eyes.WayOf(new float2(0, 1)));
            Assert.Equal(Radius + 1.7, eyes.Camera.Position.Offset.Length(), 1e-3);
        }
    }

    // Up and down a hill of 30 degrees at a run, the eyes stay as far above the feet as on level ground.
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Follow_ASteadySlope_DoesNotLag(int way)
    {
        var eyes = Eyes(new LookSettings());
        var (sin, cos) = Math.SinCos(30 * Degree);
        var ground = (Up * cos) - (North * sin);
        for (var i = 1; i <= 120; i++)
        {
            var feet = ((North * cos) + (Up * sin)) * (way * i * 3.5 / 60);
            eyes.Follow(At(feet), Up, ground, 1.0 / 60);
            Assert.Equal(1.7, eyes.Camera.Position.Offset.Y - feet.Y, 1e-9);
        }
    }

    // A stair of 0.4 m: on the ground the eyes glide up, in the air they are where the body is, and a teleport is no stair.
    [Fact]
    public void Follow_AStepUp_GlidesOnlyOnTheGround()
    {
        var eyes = Eyes(new LookSettings());
        var (last, longest) = (1.7, 0.0);
        for (var i = 0; i < 60; i++)
        {
            eyes.Follow(At(Up * 0.4), Up, Up, 1.0 / 60);
            longest = Math.Max(longest, eyes.Camera.Position.Offset.Y - last);
            last = eyes.Camera.Position.Offset.Y;
        }

        Assert.InRange(longest, 0.01, 0.1);
        Assert.Equal(2.1, last, 1e-3);
        eyes.Follow(At(Up * 0.8), Up, null, 1.0 / 60);
        Assert.Equal(2.5, eyes.Camera.Position.Offset.Y, 1e-3);
        eyes.Follow(At(Up * 50), Up, Up, 1.0 / 60);
        Assert.Equal(51.7, eyes.Camera.Position.Offset.Y, 1e-9);
    }

    private static EyeCamera Eyes(LookSettings look) => new(At(default), Up, North) { Look = look };

    private static UniversePosition At(double3 place) => new(default, place);

    private static void AssertNear(double3 expected, double3 actual) =>
        Assert.True(double3.Distance(expected, actual) < 1e-6, $"Expected {expected}, got {actual}.");

    // v + 2w (u × v) + 2 u × (u × v), for a unit quaternion.
    private static double3 Turned(doubleQuat q, double3 v)
    {
        var u = new double3(q.X, q.Y, q.Z);
        var side = double3.Cross(u, v) * 2;
        return v + (side * q.W) + double3.Cross(u, side);
    }
}
