using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Physics;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Rendering.Tests.Views;

/// <summary>A camera behind somebody, among things of a real Physics Scene: where it stands, and that it is never inside one.</summary>
public sealed class FollowCameraTests
{
    private const double Degree = Math.PI / 180;
    private const double Frame = 1.0 / 60;
    private static readonly double3 Up = new(0, 1, 0);
    private static readonly double3 North = new(0, 0, -1);

    // One look at each tight place, standing still for a second: south is behind, right is east. A wall close behind; a doorway of 1 m
    // in a wall of 1.5 m, 1.9 m high, as the sample's tower has it; looking up, where it sinks a quarter of a metre and comes nearer; nothing at all.
    [Theory]
    [InlineData("open", 0, 3.5, 0.4)]
    [InlineData("wall behind", 0, 0.8, 0.4)]
    [InlineData("door", 0, 3.5, 0.29)]
    [InlineData("open", 30, 3.04, 0.4)]
    [InlineData("open", 80, 0.66, 0.4)]
    public void Update_WhereItIsTight_StandsAsFarAsThereIsRoom(string place, double pitch, double reach, double side)
    {
        using var scene = Scene(place);
        var eyes = new EyeCamera(At(default), Up, North) { Pitch = pitch * Degree };
        var camera = new FollowCamera(eyes) { Cast = CastIn(scene) };
        Stand(eyes, camera, default, 1);

        Assert.Equal(reach, camera.Reach, 0.03);
        Assert.Equal(side, camera.Camera.Position.Offset.X, 0.01);
        Assert.Equal(eyes.Camera.Orientation, camera.Camera.Orientation);
        Assert.False(camera.HidesBody);

        // At the eyes exactly, and back.
        camera.IsBehind = false;
        Stand(eyes, camera, default, 0.5);
        Assert.Equal(eyes.Camera.Position, camera.Camera.Position);
        Assert.True(camera.HidesBody);
        camera.IsBehind = true;
        Stand(eyes, camera, default, 3);
        Assert.Equal(reach, camera.Reach, 0.03);
    }

    // Past a trunk the camera doesn't stir. Whoever stops with it between gets the camera in front of it. A thick wall never waits.
    [Theory]
    [InlineData("trunk", false, false)]
    [InlineData("trunk", true, true)]
    [InlineData("thick", false, true)]
    public void Update_WithSomethingBetween_WaitsOnlyForWhatIsThinAndPasses(string what, bool stops, bool comesNearer)
    {
        using var scene = Scene(what);
        var eyes = new EyeCamera(At(new double3(-3, 0, 0)), Up, North);
        var camera = new FollowCamera(eyes) { Cast = CastIn(scene) };
        var nearest = double.PositiveInfinity;
        for (var x = -3.0; x < 3; x += 3.5 * Frame)
        {
            if (stops && x > -0.4)
            {
                Stand(eyes, camera, new double3(x, 0, 0), 1);
                nearest = Math.Min(nearest, camera.Reach);
                break;
            }

            Stand(eyes, camera, new double3(x, 0, 0), Frame);
            nearest = Math.Min(nearest, camera.Reach);
        }

        Assert.Equal(comesNearer, nearest < 3.4);
    }

    // A walk between trunks, a wall and over hills while looking about: the camera never comes nearer to anything than the near plane's
    // corners, and moves out softly.
    [Theory]
    [InlineData(0.25, -0.15)]
    [InlineData(-0.6, 0)]
    public void Update_RoundToASide_StandsThereAndLooksPastWhomItFollows(double round, double pitch)
    {
        var eyes = new EyeCamera(new UniversePosition(default, default), new double3(0, 1, 0), new double3(0, 0, -1)) { Pitch = pitch };
        var camera = new FollowCamera(eyes) { Round = round, Settings = new FollowSettings { Side = 0, Drop = 0, MostSink = 10 } };
        camera.Update(1);
        var from = camera.Camera.Position.Offset - eyes.Camera.Position.Offset;

        // North is ahead, −Z, so right is +X; and it looks back along the way it came.
        Assert.Equal(3.5 * Math.Cos(pitch) * Math.Sin(round), from.X, 1e-6);
        Assert.Equal(3.5 * Math.Cos(pitch) * Math.Cos(round), from.Z, 1e-6);
        var (q, axis) = (camera.Camera.Orientation, new double3(camera.Camera.Orientation.X, camera.Camera.Orientation.Y, camera.Camera.Orientation.Z));
        var twice = double3.Cross(axis, new double3(0, 0, -1)) * 2;
        var looks = new double3(0, 0, -1) + (twice * q.W) + double3.Cross(axis, twice);
        Assert.InRange((looks + (from / from.Length())).Length(), 0, 1e-6);
        Assert.InRange((eyes.Heading - new double3(0, 0, -1)).Length(), 0, 1e-12);
    }

    [Fact]
    public void Update_OnAWalkAmongThings_IsNeverInsideOne()
    {
        using var scene = Scene("grove");
        var cast = CastIn(scene);
        var eyes = new EyeCamera(At(new double3(-20, 0, 0)), Up, new double3(1, 0, 0));
        var camera = new FollowCamera(eyes) { Cast = cast };
        Stand(eyes, camera, new double3(-20, 0, 0), Frame);
        var before = camera.Reach;
        for (var i = 0; i < 1_200; i++)
        {
            eyes.Turn(Math.Sin(i * 0.013) * 0.05, Math.Sin(i * 0.021) * 0.03);
            Stand(eyes, camera, new double3(-20 + (i * 0.033), 0, Math.Sin(i * 0.01) * 0.8), Frame);
            Assert.Null(cast(camera.Camera.Position, new double3(0, 1e-3, 0), 0.17));
            Assert.True(camera.Reach - before < 0.2, $"Frame {i}: out by {camera.Reach - before:F2} m at once.");
            before = camera.Reach;
        }
    }

    private static void Stand(EyeCamera eyes, FollowCamera camera, double3 feet, double seconds)
    {
        for (var t = 0.0; t < seconds - 1e-9; t += Frame)
        {
            eyes.Follow(At(feet), Up, Up, Frame);
            camera.Update(Frame);
        }
    }

    private static CameraCast CastIn(PhysicsScene scene) =>
        (in from, way, radius) => scene.CastSphere(from, way, radius) is { } hit ? new CameraObstacle(hit.Distance, MayPass: hit.Layers != Layers.Ground) : null;

    private static PhysicsScene Scene(string what)
    {
        var scene = new PhysicsScene(At(default), Gravity.Uniform(new double3(0, -9.81, 0)));
        Box(new Vector3(0, -1, 0), new Vector3(60, 1, 60), Layers.Ground);
        switch (what)
        {
            case "wall behind":
                Box(new Vector3(0, 2, 2), new Vector3(5, 2, 1));
                break;
            case "door":
                Box(new Vector3(-2.5f, 1.5f, 0), new Vector3(2, 1.5f, 0.75f));
                Box(new Vector3(2.5f, 1.5f, 0), new Vector3(2, 1.5f, 0.75f));
                Box(new Vector3(0, 2.45f, 0), new Vector3(0.5f, 0.55f, 0.75f));
                break;
            case "trunk":
                Trunk(0, 2);
                break;
            case "thick":
                Box(new Vector3(0, 2, 1.9f), new Vector3(1, 2, 0.75f));
                break;
            case "grove":
                for (var i = 0; i < 24; i++)
                {
                    Trunk(-19 + (i * 1.6f), i % 2 == 0 ? 2.1f : -1.9f);
                }

                Box(new Vector3(4, 1.5f, 3.2f), new Vector3(6, 1.5f, 0.4f));
                break;
        }

        return scene;

        void Box(Vector3 centre, Vector3 half, LayerMask? layers = null) =>
            scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(centre, Quaternion.Identity, half)]), At(default), layers: layers);

        void Trunk(float x, float z) =>
            scene.AddStatic(new PhysicsDescription(0, default, capsules: [new CapsuleCollider(new Vector3(x, 0, z), new Vector3(x, 8, z), 0.25f)]), At(default));
    }

    private static UniversePosition At(double3 place) => new(default, place);
}
