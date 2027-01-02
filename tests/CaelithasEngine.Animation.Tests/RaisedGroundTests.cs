using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation.Tests;

/// <summary>Where the feet of a body are that stands on something that is no Surface.</summary>
public sealed class RaisedGroundTests
{
    private const double Radius = 6_371_000;
    private const double Frame = 1.0 / 60;

    // A person and a hind come down on a block of 1.5 m, level as a wall's top and a tower's floor or tilted as a rock's, stand, walk over it and off its edge. The feet that stand are on the block, not on the ground inside it, and
    // on the ground again below.
    [Theory]
    [InlineData("person", 0)]
    [InlineData("person", 18)]
    [InlineData("hind", 18)]
    public void Feet_stand_on_the_wall_or_rock_the_body_stands_on(string who, double degrees)
    {
        var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)(degrees * Math.PI / 180));
        var normal = Vector3.Transform(Vector3.UnitY, tilt);
        using var scene = new PhysicsScene(new UniversePosition(default, new double3(0, Radius, 0)), Gravity.OnSurface(Radius, 9.81));
        scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, -1, 0), Quaternion.Identity, new Vector3(20, 1, 20))]), new UniversePosition(default, new double3(0, Radius, 0)));
        scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, 1.5f, 0) - (normal * 0.5f), tilt, new Vector3(2, 0.5f, 2))]), new UniversePosition(default, new double3(0, Radius, 0)));
        var body = scene.AddCharacter(new UniversePosition(default, new double3(0, Radius + 1.8, 0)));
        var driver = Driver(who);
        var ground = new RaisedGround(new Flat());
        var (onBlock, onGround) = (0, 0);
        for (var frame = 0; frame < 4 / Frame; frame++)
        {
            body.Input = new CharacterInput { Move = frame < 60 ? default : new double3(0, 0, 1) };
            scene.Advance(TimeSpan.FromSeconds(Frame));
            var at = body.ViewPosition.Offset;
            var under = ground.Under(new FootPlace(at, body.GroundNormal, body.Footing == Footing.Ground), Frame);
            driver.Advance(under, new CreatureMotion(at / at.Length(), new double3(0, 0, 1), body.Velocity.Z), Frame);
            var isOnBlock = at.Z < 1.4;
            if (frame < 30 || body.Footing != Footing.Ground || !(isOnBlock || at.Z > 3.4))
            {
                continue;
            }

            foreach (var foot in driver.Feet)
            {
                if (foot.IsDown)
                {
                    var over = (foot.Position.Y - Radius - (isOnBlock ? 1.5 : 0)) * (isOnBlock ? normal.Y : 1);
                    var off = over + (isOnBlock ? foot.Position.X * normal.X : 0);
                    Assert.True(Math.Abs(off) < 0.03, $"{frame * Frame:F2} s, {at.Z:F1} m ahead: a foot stands {off * 100:F1} cm off what carries the body.");
                    (onBlock, onGround) = isOnBlock ? (onBlock + 1, onGround) : (onBlock, onGround + 1);
                }
            }
        }

        // Whoever asks for the water gets the ground's.
        Assert.Equal(-1, new RaisedGround(new Flat()).SampleLiquid(new double3(0, 1, 0)).Level);
        Assert.True(onBlock > 100 && onGround > 20, $"Feet stood {onBlock} times on the block and {onGround} times on the ground below.");
    }

    private static GaitDriver Driver(string who)
    {
        var context = new GenContext(new GenScratch(0));
        if (who == "person")
        {
            var human = new HumanGenerator().Generate(HumanRecipe.From(1.74f, Seed.From(7)), context);
            return new GaitDriver(human.Skeleton, human.Gait);
        }

        var hind = new AnimalGenerator().Generate(AnimalRecipe.From(AnimalPlan.RedDeerHind, 1.05f, Seed.From(5)), context);
        return new GaitDriver(hind.Skeleton, hind.Gait);
    }

    private sealed class Flat : ISurface
    {
        public double Radius => RaisedGroundTests.Radius;

        public bool IsForLookingOnly => false;

        public HeightRange Bounds(NodeId node) => new(0, 0);

        public SurfaceEstimate Estimate(NodeId node) => new(0, 0.3f, 0);

        public void Build(NodeId node, SurfaceChunk chunk) => throw new NotSupportedException();

        public SurfaceSample Sample(double3 direction) => new(0, direction);

        public LiquidSample SampleLiquid(double3 direction) => new(LiquidKind.Water, -1);
    }
}
