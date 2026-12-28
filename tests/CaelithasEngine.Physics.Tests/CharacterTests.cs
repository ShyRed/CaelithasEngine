using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Physics.Tests;

/// <summary>What a Character does on ground, among things and in water, seen only through its scene.</summary>
public sealed class CharacterTests : IDisposable
{
    private const double Degree = Math.PI / 180;
    private const double Step = 1.0 / PhysicsScene.StepsPerSecond;
    private static readonly Gravity Down = Gravity.Uniform(new double3(0, -9.81, 0));

    private readonly GenerationPool _pool = new(new GenerationPoolOptions { Threads = 4, TeamThreads = 4, Priority = ThreadPriority.Normal });

    public void Dispose() => _pool.Dispose();

    // The small body is walked right round, over both poles, so up turns through every direction the walk has. Its scene moves
    // its origin along every 20 m. Every step is as long as it should be: a stop, a hop or a jump of the origin would show.
    [Theory]
    [InlineData(6_371_000, 0, 1.4, 250)]
    [InlineData(6_371_000, 0.3, 3.5, 400)]
    [InlineData(300, 0.25, 6, 1_950)]
    public void Walk_OverHillsAndChunkBorders_KeepsItsPaceAndTheGround(double radius, double slope, float speed, double metres)
    {
        var body = TestGround.Rolling(radius, slope);
        var start = double3.Normalize(radius < 1_000 ? new double3(0.02, 1, 0) : new double3(0.3, 0.5, -0.8));
        using var scene = new PhysicsScene(At(start * radius), Gravity.OnSurface(radius, 9.81), new PhysicsSceneOptions { RecentreDistance = 20 });
        var ground = scene.AddGround(body, _pool);
        var walker = scene.AddCharacter(At(start * (radius + body.Sample(start).Height)), new CharacterSettings { WalkSpeed = speed });
        Await(scene, ground);
        Run(scene, 0.5);

        var ahead = double3.Normalize(double3.Cross(start, new double3(0, 0, 1)));
        var level = CubeSphere.ContactLevel(radius);
        var (borders, node) = (0, CubeSphere.NodeAt(start, level));
        for (var i = 0; i * speed * Step < metres; i++)
        {
            Await(scene, ground);
            ahead = double3.Normalize(ahead - (walker.Up * double3.Dot(ahead, walker.Up)));
            walker.Input = new CharacterInput { Move = ahead };
            var before = walker.Position.Offset;
            scene.Step();
            var place = walker.Position.Offset;
            var direction = double3.Normalize(place);
            var above = place.Length() - radius - body.Sample(direction).Height;
            Assert.True(walker.Footing == Footing.Ground && above is > -0.05 and < 0.08, $"Step {i}: {walker.Footing}, {above:F3} m above the ground.");

            // Two thirds of a second to get to its speed.
            var pace = double3.Distance(place, before) / Step;
            Assert.True(i < 40 || Math.Abs(pace - speed) < 0.08 * speed, $"Step {i}: {pace:F2} m/s instead of {speed}.");
            borders += CubeSphere.NodeAt(direction, level) == node ? 0 : 1;
            node = CubeSphere.NodeAt(direction, level);
        }

        Assert.True(borders >= 3, $"Only {borders} borders crossed.");
        Assert.True(ground.Count < 60, $"{ground.Count} Surface Chunks are held: those far behind must go.");
    }

    // In a hall without any ground: what is in the way at 3 m. Four seconds take a free walker 5.5 m; much longer, and one who leans on a round trunk slips past it.
    [Theory]
    [InlineData("trunk", false, false, true)]
    [InlineData("rock", false, false, true)]
    [InlineData("wall", false, false, true)]
    [InlineData("step", false, false, false)]
    [InlineData("trunk", true, false, false)]
    [InlineData("trunk", true, true, true)]
    public void Walk_IntoSomething_StopsWhereItsLayersSay(string what, bool isCustom, bool asksForCustom, bool stops)
    {
        var mine = Layers.Custom(3);
        using var scene = Hall();
        var thing = scene.AddStatic(Thing(what), At(new double3(3, 0, 0)), layers: isCustom ? mine : null, scale: 1.5f);
        var walker = scene.AddCharacter(At(default), new CharacterSettings { CollidesWith = asksForCustom ? Layers.Default | mine : Layers.Default });
        walker.Input = new CharacterInput { Move = new double3(1, 0, 0) };
        Run(scene, 4);

        Assert.Equal(stops, walker.Position.Offset.X < 3);
        Assert.True(!stops || walker.Velocity.Length() < 0.1, "Whoever is stopped has no speed.");

        // Once it is gone the way is free, and it can't be taken out twice.
        Assert.True(scene.Remove(thing));
        Assert.False(scene.Remove(thing));
        Run(scene, 5);
        Assert.True(walker.Position.Offset.X > 6);
    }

    [Theory]
    [InlineData(20, false)]
    [InlineData(43, false)]
    [InlineData(50, true)]
    [InlineData(65, true)]
    public void Stand_OnASlope_SlidesOnlyAboveItsLimit(double degrees, bool slides)
    {
        using var scene = new PhysicsScene(At(default), Down);
        var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)(-degrees * Degree));
        scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(Vector3.Transform(new Vector3(0, -1, 0), tilt), tilt, new Vector3(50, 1, 5))]), At(default));
        var walker = scene.AddCharacter(At(new double3(0, 0.2, 0)));
        Run(scene, 1);
        var before = walker.Position.Offset;
        Run(scene, 2);
        var moved = walker.Position.Offset - before;

        Assert.Equal(slides ? Footing.Steep : Footing.Ground, walker.Footing);
        Assert.True(slides ? moved.X > 1 && moved.Y < -1 : moved.Length() < 0.01, $"Moved {moved}.");
    }

    // The same leap at home and on the Moon. It comes down as fast as it went up.
    [Theory]
    [InlineData(9.80665, 0.4)]
    [InlineData(1.62, 2.42)]
    public void Jump_ReachesItsHeight_AndSaysHowHardItLands(double pull, double height)
    {
        using var scene = Hall(Gravity.Uniform(new double3(0, -pull, 0)));
        var walker = scene.AddCharacter(At(default));
        Run(scene, 0.5);
        var floor = walker.Position.Offset.Y;

        // Pressed in a Frame too short for a step: it still counts.
        walker.Input = new CharacterInput { Jump = true };
        Assert.Equal(0, scene.Advance(TimeSpan.FromMilliseconds(5)));
        walker.Input = default;
        var (top, landing) = (0.0, 0.0);
        for (var i = 0; i < 600 && landing == 0; i++)
        {
            scene.Step();
            top = Math.Max(top, walker.Position.Offset.Y - floor);
            landing = walker.LandingSpeed;
        }

        Assert.Equal(height, top, 0.03);
        Assert.Equal(2.8, landing, 0.2);
        scene.Step();
        Assert.Equal((0.0, Footing.Ground), (walker.LandingSpeed, walker.Footing));
    }

    // Up to the hips it wades at half its pace. In deep water it hangs in the water by the chest and goes with the river.
    [Theory]
    [InlineData(0.05, 1.4, 0.05, Footing.Ground)]
    [InlineData(0.9, 0.7, 0.9, Footing.Ground)]
    [InlineData(6, 1.5, 1.3, Footing.Liquid)]
    public void Walk_InWater_WadesThenFloats(double depth, double pace, double feet, Footing footing)
    {
        const double Radius = 6_371_000;
        var up = new double3(0, 1, 0);
        var body = new TestGround(Radius, _ => 0, new LiquidSample(LiquidKind.Water, depth, new double3(0.5, 0, 0)));
        using var scene = new PhysicsScene(At(up * Radius), Gravity.OnSurface(Radius, 9.81));
        var ground = scene.AddGround(body, _pool);
        var walker = scene.AddCharacter(At(up * (Radius + 0.1)));
        walker.Input = new CharacterInput { Move = new double3(1, 0, 0) };
        Await(scene, ground);
        Run(scene, 5);

        Assert.Equal(footing, walker.Footing);
        Assert.Equal(feet, walker.LiquidDepth, 0.05);
        Assert.Equal(pace, walker.Velocity.Length(), 0.05);
    }

    [Fact]
    public void GroundThatIsNotThere_HoldsACharacterUntilItIs_AndSaysWhenItNeverWill()
    {
        const double Radius = 6_371_000;
        var place = At(new double3(0, Radius + 2, 0));
        var body = new LateGround(new TestGround(Radius, _ => 0));
        using var scene = new PhysicsScene(place, Gravity.OnSurface(Radius, 9.81));
        var ground = scene.AddGround(body, _pool);
        var walker = scene.AddCharacter(place);
        Run(scene, 2);
        Assert.Equal((place, Footing.Waiting, GroundState.Missing), (walker.Position, walker.Footing, ground.StateAt(place)));

        body.State = GroundState.Failed;
        Assert.Equal(GroundState.Failed, ground.StateAt(place));

        body.State = GroundState.Exact;
        Await(scene, ground);
        Run(scene, 2);
        Assert.Equal((Footing.Ground, GroundState.Exact), (walker.Footing, ground.StateAt(walker.Position)));
        Assert.Equal(Radius, walker.Position.Offset.Y, 0.05);
    }

    // Between two walls too steep to stand on, where nothing would ever be called ground.
    [Fact]
    public void Wedged_BetweenSteepSides_CanStillJump()
    {
        using var scene = new PhysicsScene(At(default), Down);
        var colliders = new BoxCollider[2];
        for (var i = 0; i < 2; i++)
        {
            var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)((i == 0 ? -65 : 65) * Degree));
            colliders[i] = new BoxCollider(Vector3.Transform(new Vector3(0, -1, 0), tilt), tilt, new Vector3(20, 1, 5));
        }

        scene.AddStatic(new PhysicsDescription(0, default, boxes: colliders), At(default));
        var walker = scene.AddCharacter(At(new double3(0, 3, 0)));
        Run(scene, 5);
        var low = walker.Position.Offset.Y;
        walker.Input = new CharacterInput { Jump = true };
        Run(scene, 0.2);

        Assert.True(walker.Position.Offset.Y > low + 0.2, $"From {low:F2} to {walker.Position.Offset.Y:F2} m.");
    }

    // At 144 Frames a second some have no step: what is seen still moves evenly.
    [Fact]
    public void Advance_AtAnyFrameRate_ShowsEvenMotion()
    {
        using var scene = Hall();
        var walker = scene.AddCharacter(At(default));
        walker.Input = new CharacterInput { Move = new double3(1, 0, 0) };
        Run(scene, 1);
        var frame = TimeSpan.FromSeconds(1.0 / 144);
        scene.Advance(frame);
        for (var i = 0; i < 100; i++)
        {
            var before = walker.ViewPosition.Offset.X;
            scene.Advance(frame);
            Assert.Equal(1.4 / 144, walker.ViewPosition.Offset.X - before, 1e-4);
        }

        // A hitch drops time instead of making up for all of it.
        Assert.Equal(5, scene.Advance(TimeSpan.FromSeconds(3)));
    }

    private static UniversePosition At(double3 place) => new(default, place);

    private static PhysicsScene Hall(Gravity? gravity = null)
    {
        var scene = new PhysicsScene(At(default), gravity ?? Down);
        scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, -1, 0), Quaternion.Identity, new Vector3(100, 1, 100))]), At(default));
        return scene;
    }

    private static PhysicsDescription Thing(string what)
    {
        Span<Vector3> corners = [new(0.6f, 0, 0.6f), new(-0.6f, 0, 0.6f), new(0.6f, 0, -0.6f), new(-0.6f, 0, -0.6f), new(0, 1.2f, 0)];
        return what switch
        {
            "trunk" => new PhysicsDescription(900, default, capsules: [new CapsuleCollider(default, new Vector3(0, 6, 0), 0.3f)]),
            "rock" => new PhysicsDescription(900, default, hulls: [new HullCollider(corners)]),
            "wall" => new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, 0.6f, 0), Quaternion.Identity, new Vector3(0.3f, 0.6f, 2))]),
            _ => new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, 0.1f, 0), Quaternion.Identity, new Vector3(0.3f, 0.1f, 2))]),
        };
    }

    private static void Run(PhysicsScene scene, double seconds)
    {
        for (var i = 0; i < seconds / Step; i++)
        {
            scene.Step();
        }
    }

    // Steps here follow each other much faster than in a game, so a walk waits for its ground.
    private static void Await(PhysicsScene scene, GroundColliders ground)
    {
        if (ground.Readiness != Readiness.Placed)
        {
            Eventually.Until(
                () =>
                {
                    scene.Advance(TimeSpan.Zero);
                    return ground.Readiness == Readiness.Placed;
                },
                "the ground around the Character");
        }
    }
}
