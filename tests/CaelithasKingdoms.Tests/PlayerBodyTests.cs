using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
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

        // A stone walker comes at them from 6 m ahead at 1 m/s and takes them along, at 144 Frames a second without a hitch in what they see. It
        // stands, and they can't walk through it; once it is gone they can.
        var stone = new StoneWalkerGenerator().Generate(StoneWalkerRecipe.From(4, Seed.From(7)), new GenContext(new GenScratch(0)));
        var (from, way, upright) = (walker.Direction, walker.Heading * -1, walker.Direction);
        var axes = Facing(upright, way);
        var gone = -6.0;
        for (; gone < 0; gone += 1.0 / 144)
        {
            var eye = walker.Direction;
            Put();
            player.Frame(walker, default, false, false, default, default, 0, look, behind: null, 1.0 / 144);
            var moved = Level(walker.Direction, eye) * ground.Radius * 144;
            Assert.True(gone < -1.7 || moved is > 0.7 and < 1.2, $"The eye moves at {moved:F2} m/s, {-gone:F2} m before the walker stands.");
        }

        var pushed = double3.Dot(walker.Direction - from, way) * ground.Radius;
        Assert.InRange(pushed, 1, 3);
        Assert.InRange(walker.EyeHeight, 1.6, 1.8);

        // From 3 m before it, straight at its head: off the middle they would slip past.
        walker.StandAt(from + (way * (3 / ground.Radius)), walker.Heading);
        Await();
        Walk(90, new float2(0, 1), default);
        var stopped = double3.Dot(walker.Direction - from, way) * ground.Radius;
        Assert.InRange(stopped, 1.7, 2.4);
        player.TakeWalkers();
        Walk(90, new float2(0, 1), default);
        Assert.InRange(double3.Dot(walker.Direction - from, way) * ground.Radius, stopped - 2.3, stopped - 1.5);

        void Put()
        {
            var at = Unit(from + (way * (gone / ground.Radius)));
            player.PutWalker(0, stone.Physics, new UniversePosition(default, at * (ground.Radius + ground.Sample(at).Height)), axes);
        }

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
                player.Frame(walker, move, false, jumps, mouse, default, 0, look, behind: null, Frame);
                stepped += player.Stepped;
            }
        }
    }

    // A tree uphill of the start, as the High Quality places it, with nothing else in the last metres to it: on the sphere of the body's
    // radius.
    // Beside the tower, on its slope, the player's own body walks to the stirrup of a horse that is solid for them: there they turn, and get on as they have, not because a time limit lets them.
    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(144)]
    public void At_the_stirrup_the_player_gets_on_without_waiting(int rate)
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var ground = world.Ground;
        using var host = TestHost.Start();
        using var player = new PlayerBody(host.Game, NullLogger.Instance);
        var site = HomeTower.Sample.On(ground, Unit(world.Point)).Site;
        var horse = Unit(site.Origin + (site.X * -5.2) - (site.Z * 7.5));
        var ahead = Unit(site.X - (horse * double3.Dot(site.X, horse)));
        var place = horse * (ground.Radius + ground.Sample(horse).Height);
        var left = double3.Cross(horse, ahead);
        var start = Unit(place + (left * 2.2) + (ahead * 0.3));
        var walker = new GroundCamera(ground, default, start, left * -1);
        player.EnterHome(this, default, ground, QualityLevel.Of(new KingdomsGraphics { Quality = GraphicsQuality.High }), null, new UniversePosition(default, world.ModelDirection * (ground.Radius + ground.Sample(world.ModelDirection).Height)));
        Eventually.Until(
            () =>
            {
                player.Follow(walker);
                return player.IsReady;
            },
            "the ground below the player");

        var human = new HumanGenerator().Generate(HumanRecipe.From(1.74f, Seed.From(7)) with { Male = 0.8f }, new GenContext(new GenScratch(0)));
        var tack = new TackGenerator().Generate(new TackRecipe(HorseKind.Ridden.Recipe, TackPlan.Riding), new GenContext(new GenScratch(64 << 20)));
        var (mount, bone) = (new Pose(tack.Skeleton), tack.Names.IndexOf(tack.Seats[0].Bone));
        mount.PutAt(place, ahead);
        var (at, axes) = mount.Place(bone, default, Quaternion.Identity);
        var walk = new SeatWalk(new Seated(human.Skeleton, human.Names, Seat.Of(tack)));
        var step = 1.0 / rate;
        var moves = new TravellerMoves(human.Skeleton, human.Names, new GaitDriver(human.Skeleton, new StrideClips(human.Skeleton, human.Names).Add(1.4f, TravellerMovesTests.Clip("strides", "walk")).Add(3, TravellerMovesTests.Clip("strides", "run"))), null, null, null);
        var (heading, turning, there, solid) = (left * -1, 0.0, -1, (MovingBody?)null);
        Assert.True(walk.Begin(walk.Nearest(player.Feet.Position, at, axes, ground)));
        for (var frame = 0; frame < 6 * rate; frame++)
        {
            solid = player.PutSolid(solid, SaddledHorse.Solid, new UniversePosition(default, place), mount.Axes);
            var goes = walk.Frame(player.Feet.Position, heading, at, axes, step, ground) ?? default;
            there = there < 0 && walk.Faces is not null ? frame : there;
            if (walk.Seated.IsActive)
            {
                TestContext.Current.TestOutputHelper?.WriteLine($"There after {there * step:F2} s, on after {frame * step:F2}.");
                Assert.InRange(there * step, 0, 2.5);
                Assert.InRange((frame - there) * step, 0, 0.6);
                return;
            }

            player.Frame(walker, default, false, false, default, default, 0, new LookSettings(), behind: null, step, goes);
            var (feet, up) = (player.Feet, Unit(player.Feet.Position));
            var velocity = player.WayVelocity;
            var wanted = walk.Faces ?? (velocity.Length() > 0.1 ? velocity : heading);
            turning += ((64 * Math.Atan2(double3.Dot(double3.Cross(heading, wanted), up), double3.Dot(heading, wanted))) - (16 * turning)) * step;
            heading = (heading * Math.Cos(turning * step)) + (double3.Cross(up, heading) * Math.Sin(turning * step));
            heading = Unit(heading - (up * double3.Dot(heading, up)));
            moves.Frame(ground, new CreatureMotion(up, heading, double3.Dot(velocity, heading), turning), feet, 0, false, step);
            walk.Look(moves.Pose, step);
        }

        Assert.Fail("They never got on.");
    }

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

    // From a creature's axes, x left, y up, z ahead.
    private static doubleQuat Facing(double3 up, double3 ahead)
    {
        var left = double3.Cross(up, ahead);
        var turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            (float)left.X, (float)left.Y, (float)left.Z, 0, (float)up.X, (float)up.Y, (float)up.Z, 0, (float)ahead.X, (float)ahead.Y, (float)ahead.Z, 0, 0, 0, 0, 1));
        return new doubleQuat(turn.X, turn.Y, turn.Z, turn.W);
    }

    private static double Level(double3 a, double3 b) => (a - b).Length();

    private static double3 Unit(double3 v) => v / v.Length();
}
