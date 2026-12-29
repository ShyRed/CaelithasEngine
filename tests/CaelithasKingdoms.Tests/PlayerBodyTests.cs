using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;
using CaelithasKingdoms.Game;
using Microsoft.Extensions.Logging.Abstractions;

namespace CaelithasKingdoms.Tests;

/// <summary>The player's body at home, without a window: the forest that is drawn is in their way, and the camera goes where they go.</summary>
// Serial: a built app routes BRUTAL's process-wide LogSystem.
[Collection(SerialTests.Name)]
public sealed class PlayerBodyTests
{
    private const double Frame = 1.0 / 60;

    // Straight at a tree of the forest's edge from 3 m away for 4 s, which take a free walker 5.5 m: they stop at its trunk. Then the mouse turns
    // them round and they walk off; and when a Camera Stop puts the camera elsewhere, the body is there with it.
    [Fact]
    public void A_tree_stops_the_player_and_the_camera_goes_with_them()
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var quality = QualityLevel.Of(new KingdomsGraphics { Quality = GraphicsQuality.High });
        var (tree, up) = FindTree(world, quality);
        using var host = TestHost.Start();
        using var player = new PlayerBody(host.Game, NullLogger.Instance);
        var ground = world.Ground;
        var ahead = Unit(double3.Cross(up, new double3(0, 0, 1)));
        var walker = new GroundCamera(ground, default, tree - (ahead * 3), ahead);
        player.EnterHome(this, default, ground, quality, null, new UniversePosition(default, world.ModelDirection * (ground.Radius + ground.Sample(world.ModelDirection).Height)));
        Assert.False(player.IsReady);
        Await();
        var look = new LookSettings { MouseDegreesPerPixel = 0.1 };
        var stepped = 0.0;

        Walk(240, new float2(0, 1), default);
        var apart = Level(walker.Direction * ground.Radius, tree);
        Assert.InRange(apart, 0.3, 1.2);
        Assert.InRange(stepped, 2.9 - apart, 3.1 - apart);

        // 180 degrees to the right in one Frame.
        var facing = walker.Heading;
        Walk(1, default, new float2(1_800, 0));
        Assert.Equal(-1, double3.Dot(facing, walker.Heading), 0.001);
        Walk(120, new float2(0, 1), default);
        Assert.InRange(Level(walker.Direction * ground.Radius, tree), apart + 1.5, apart + 3);
        Assert.Equal(Footing.Ground, player.Footing);
        Assert.InRange(walker.EyeHeight, 1.6, 1.8);

        // A leap on the way takes no steps, which would raise dust.
        var (leapt, before) = (walker.Direction, stepped);
        Walk(1, new float2(0, 1), default, jumps: true);
        Walk(19, new float2(0, 1), default);
        Assert.Equal(Footing.Air, player.Footing);
        Assert.InRange(Level(walker.Direction, leapt) * ground.Radius, 0.3, 0.6);
        Assert.InRange(stepped - before, 0, 0.05);

        // While the ground isn't there they walk as the camera alone does, here 4 m in steps of 2 cm that turn a little: the body is where that
        // took them.
        var left = walker.Direction;
        for (var i = 0; i < 200; i++)
        {
            walker.StandAt(walker.Direction + (walker.Heading * (0.02 / ground.Radius)), walker.Heading);
            walker.Turn(0.001);
            player.Follow(walker);
        }

        var walked = walker.Direction;
        Await();
        Walk(1, default, default);
        Assert.InRange(Level(walked, left) * ground.Radius, 3.9, 4.1);
        Assert.InRange(Level(walker.Direction, walked) * ground.Radius, 0, 0.01);

        walker.StandAt(world.Point, world.StartHeading);
        Await();
        Walk(60, default, default);
        Assert.InRange(Level(walker.Direction * ground.Radius, Unit(world.Point) * ground.Radius), 0, 0.05);

        void Await() => Eventually.Until(
            () =>
            {
                player.Follow(walker);
                return player.IsReady;
            },
            "the ground below the player");

        void Walk(int frames, float2 move, float2 mouse, bool jumps = false)
        {
            for (var i = 0; i < frames; i++)
            {
                player.Frame(walker, move, false, jumps, mouse, default, 0, look, Frame);
                stepped += player.Stepped;
            }
        }
    }

    // A tree uphill of the start, as the High Quality places it, with nothing else in the last metres to it: on the sphere of the body's
    // radius.
    private static (double3 Place, double3 Up) FindTree(DawnWorld world, in QualityLevel quality)
    {
        var ground = world.Ground;
        var scatter = new ScatterGenerator().Generate(ForestRecipe.Sample.Scatter(ground.Radius, quality.Density, quality.Mantle), new GenContext(new GenScratch(0)));
        var (around, chunk) = (new ScatterGround(), new ScatterChunk(scatter));
        var start = Unit(world.Point);
        var west = Unit(double3.Cross(start, new double3(0, 0, 1)));
        for (var metres = 0; metres < 600; metres += 40)
        {
            around.Build(ground, CubeSphere.NodeAt(start + (west * (metres / ground.Radius)), scatter.Level));
            scatter.Place(around, chunk);
            var things = chunk.Instances.ToArray().Select(thing => Unit(chunk.Origin + new double3(thing.Position.X, thing.Position.Y, thing.Position.Z)) * ground.Radius).ToArray();
            foreach (var tree in things.Take(chunk.Layer(ForestRecipe.TreeLayer).Length))
            {
                var up = Unit(tree);
                var ahead = Unit(double3.Cross(up, new double3(0, 0, 1)));
                if (things.All(other => other == tree || Enumerable.Range(0, 9).All(i => Level(tree - (ahead * (i * 0.5)), other) > 1.3)))
                {
                    return (tree, up);
                }
            }
        }

        throw new InvalidOperationException("No tree west of the start stands free.");
    }

    private static double Level(double3 a, double3 b) => (a - b).Length();

    private static double3 Unit(double3 v) => v / v.Length();
}
