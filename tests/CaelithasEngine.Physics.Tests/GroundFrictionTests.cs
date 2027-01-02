using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe;

namespace CaelithasEngine.Physics.Tests;

/// <summary>How much hold each Surface Class gives who walks on it (<see cref="GroundFriction"/>).</summary>
public sealed class GroundFrictionTests : IDisposable
{
    private const double Radius = 6_371_000;
    private static readonly double3 Up = new(0, 1, 0);

    private readonly GenerationPool _pool = new(new GenerationPoolOptions { Threads = 4, TeamThreads = 4, Priority = ThreadPriority.Normal });

    public void Dispose() => _pool.Dispose();

    // From a run to a stop: as far as the speed's square over twice what holds, which is never more than they brake with anyway. A rink is a game's own. On the Moon it is as much
    // slipperier as less pulls. A slab on it isn't the rink, and a game can make all ground firm.
    [Theory]
    [InlineData("grass", 9.81, 1f, 0.51)]
    [InlineData("rink", 9.81, 1f, 4.16)]
    [InlineData("rink", 1.62, 1f, 25.2)]
    [InlineData("rink", 9.81, 5f, 0.83)]
    [InlineData("mud flat", 9.81, 1f, 1.78)]
    [InlineData("rink", 9.81, 1f, 0.51, true)]
    [InlineData("rink", 9.81, 1f, 0.51, false, true)]
    public void Run_ThenStop_SlidesAsFarAsTheGroundsClassLetsIt(string ground, double pull, float grip, double metres, bool hasSlab = false, bool isFirm = false)
    {
        using var scene = Scene(ground, 0, pull, isFirm);
        if (hasSlab)
        {
            scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, 0.05f, 0), Quaternion.Identity, new Vector3(200, 0.1f, 200))]), At(Up * Radius));
        }

        var runner = scene.AddCharacter(At(Up * (Radius + 0.2)), new CharacterSettings { Grip = grip });
        runner.Input = new CharacterInput { Move = new double3(1, 0, 0), Run = true };
        Run(scene, 16);
        Assert.Equal(3.5, runner.Velocity.Length(), 0.01);
        Assert.False(runner.IsSlipping);

        var from = runner.Position.Offset.X;
        runner.Input = default;
        scene.Step();
        Assert.Equal(metres > 0.6, runner.IsSlipping);
        Run(scene, 30);
        Assert.Equal(metres, runner.Position.Offset.X - from, 0.04 * metres + 0.03);
        Assert.Equal(0, runner.Velocity.Length(), 1e-3);
        Assert.False(runner.IsSlipping);
    }

    // The same for what is long: a horse at a trot and a hand cart, with studs and over a bridge. At full speed a bend is as much wider as less holds.
    [Theory]
    [InlineData("grass", 1f, 4.05, 7)]
    [InlineData("rink", 1f, 6.88, 13.8)]
    [InlineData("rink", 4f, 4.05, 7)]
    [InlineData("mud flat", 0.5f, 5.90, 11.8)]
    [InlineData("rink", 1f, 4.05, 7, true)]
    public void Ride_ThenStop_AndBend_GoByTheGroundsClass(string ground, float grip, double metres, double radius, bool hasSlab = false)
    {
        using var scene = Scene(ground, 0, 9.81, false);
        if (hasSlab)
        {
            scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, 0.05f, 0), Quaternion.Identity, new Vector3(200, 0.1f, 200))]), At(Up * Radius));
        }

        var horse = scene.AddLongBody(At(Up * (Radius + 0.2)), new double3(1, 0, 0), new LongBodySettings { Grip = grip });
        horse.Input = new LongBodyInput { Speed = 4.5f };
        Run(scene, 6);
        Assert.Equal(4.5, horse.Speed, 0.01);

        // Round to where it came from: as tight as it gets.
        horse.Input = new LongBodyInput { Way = new double3(-1, 0, 0.5), Speed = 4.5f };
        Run(scene, 1.5);
        Assert.Equal(radius, horse.Speed / Math.Abs(horse.TurnRate), 0.05 * radius);

        horse.Input = new LongBodyInput { Way = horse.Heading, Speed = 4.5f };
        Run(scene, 3);
        var from = horse.Position.Offset;
        horse.Input = new LongBodyInput { Way = horse.Heading, Speed = 0 };
        scene.Step();
        Assert.Equal(metres > 4.5, horse.IsSlipping);
        Run(scene, 6);
        Assert.Equal(0, horse.Speed, 1e-3);
        Assert.Equal(metres, (horse.Position.Offset - from).Length(), 0.04 * metres);
    }

    // Ground holds who stands on it up to the slope whose rise over run is its friction, and lets go above.
    [Theory]
    [InlineData("rink", 7, false)]
    [InlineData("rink", 11, true)]
    [InlineData("grass", 11, false)]
    [InlineData("scree", 33, false)]
    [InlineData("scree", 38, true)]
    public void Stand_OnASlope_SlidesWhereItIsSteeperThanTheGroundHolds(string ground, double degrees, bool slides)
    {
        using var scene = Scene(ground, Math.Tan(degrees * Math.PI / 180), 9.81, false);
        var stands = scene.AddCharacter(At(Up * (Radius + 0.1)));

        // It comes down on a slope, and slides on a little before that holds it.
        Run(scene, 4);
        var from = stands.Position.Offset.X;
        Run(scene, 2);
        var went = from - stands.Position.Offset.X;
        Assert.Equal(Footing.Ground, stands.Footing);
        Assert.Equal(slides, stands.IsSlipping);

        // On a seam of the mesh the contact's normal is a little off, and what presses everybody to the ground, on any ground, moves them some millimetres there.
        Assert.True(slides ? went > 1 : Math.Abs(went) < 0.01, $"It went {went:F4} m down in two seconds.");
    }

    private static UniversePosition At(double3 place) => new(default, place);

    private PhysicsScene Scene(string of, double slope, double pull, bool isFirm)
    {
        var scene = new PhysicsScene(At(Up * Radius), Gravity.OnSurface(Radius, pull));
        scene.AddGround(new TestGround(Radius, d => slope * d.X * Radius, of: of), _pool, new GroundColliderOptions { Friction = isFirm ? GroundFriction.Firm : GroundFriction.Default.With("rink", 0.15) });
        return scene;
    }

    private static void Run(PhysicsScene scene, double seconds)
    {
        for (var i = 0; i < seconds * PhysicsScene.StepsPerSecond; i++)
        {
            if (scene.Ground!.Readiness != Readiness.Placed)
            {
                Eventually.Until(
                    () =>
                    {
                        scene.Advance(TimeSpan.Zero);
                        return scene.Ground.Readiness == Readiness.Placed;
                    },
                    "the ground around the Character");
            }

            scene.Step();
        }
    }
}
