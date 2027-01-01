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

    // The same leap at home, on the Moon and on two small moons, where its top is slow. It comes down as fast as it went up, and can't
    // leap again in the air.
    [Theory]
    [InlineData(9.80665, 0.4)]
    [InlineData(1.62, 2.42)]
    [InlineData(0.11, 35.7)]
    [InlineData(0.05, 78.5)]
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
        for (var i = 0; i < 8_000 && landing == 0; i++)
        {
            walker.Input = new CharacterInput { Jump = walker.Position.Offset.Y - floor > 0.9 * height };
            scene.Step();
            top = Math.Max(top, walker.Position.Offset.Y - floor);
            landing = walker.LandingSpeed;
        }

        Assert.Equal(height, top, 0.03 + (0.01 * height));
        Assert.Equal(2.8, landing, 0.2);
        scene.Step();
        Assert.Equal((0.0, Footing.Ground), (walker.LandingSpeed, walker.Footing));
    }

    // Onto a face of 65 degrees, down it, and onto the flat below: two landings, and none of the slide itself. Then it walks at once.
    [Fact]
    public void Fall_OntoASteepFaceAndTheFlatBelow_SaysHowHardEachWas()
    {
        using var scene = Hall();
        var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)(-65 * Degree));
        scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(Vector3.Transform(new Vector3(-20, -1, 0), tilt), tilt, new Vector3(20, 1, 5))]), At(default));
        var middle = Vector3.Transform(new Vector3(-20, 0, 0), tilt);
        var walker = scene.AddCharacter(At(new double3(middle.X, middle.Y + 3, 0)));
        var landings = new List<double>();
        for (var i = 0; i < 600 && walker.Footing != Footing.Ground; i++)
        {
            scene.Step();
            if (walker.LandingSpeed > 0)
            {
                landings.Add(walker.LandingSpeed);
            }
        }

        Assert.Equal(2, landings.Count);
        Assert.Equal(3.2, landings[0], 0.6);
        Assert.Equal(16.6, landings[1], 1.5);
        Assert.Equal(0, walker.Velocity.Y, 0.05);
    }

    // A wall touched in the air is no ground: it neither holds nor counts as a landing, and one can turn back from it.
    [Fact]
    public void Leap_AgainstAWall_IsNoLanding_AndLeavesItAgain()
    {
        using var scene = Hall();
        scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(2, 5, 0), Quaternion.Identity, new Vector3(1, 5, 5))]), At(default));
        var walker = scene.AddCharacter(At(default), new CharacterSettings { JumpHeight = 3, AirControl = 1 });
        Run(scene, 0.5);
        walker.Input = new CharacterInput { Move = new double3(1, 0, 0), Run = true, Jump = true };
        Run(scene, 0.5);
        var atWall = walker.Position.Offset;
        walker.Input = new CharacterInput { Move = new double3(-1, 0, 0) };
        for (var i = 0; i < 30; i++)
        {
            Assert.Equal((Footing.Air, 0.0), (walker.Footing, walker.LandingSpeed));
            scene.Step();
        }

        Assert.Equal(0.7, atWall.X, 0.05);
        Assert.True(walker.Position.Offset.X < 0.4, $"Still at {walker.Position.Offset.X:F2} m.");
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

    // Out of the water onto the beach. The smallest one's water is as shallow as a hand.
    [Theory]
    [InlineData(1.8, 0.3)]
    [InlineData(0.15, 0.05)]
    public void Swim_ToTheShore_EndsOnDryGround(double height, double radius)
    {
        const double Radius = 6_371_000;
        const double Beach = 0.2;
        var body = new TestGround(Radius, d => d.X * Radius * Beach, new LiquidSample(LiquidKind.Water, 0));
        var start = double3.Normalize(new double3(-10 * height, Radius, 0));
        using var scene = new PhysicsScene(At(start * Radius), Gravity.OnSurface(Radius, 9.81));
        var ground = scene.AddGround(body, _pool);
        var swimmer = scene.AddCharacter(At(start * (Radius - (1.5 * height))), new CharacterSettings { Height = (float)height, Radius = (float)radius, StepHeight = (float)height / 4 });
        Await(scene, ground);
        Run(scene, 1);
        Assert.Equal(Footing.Liquid, swimmer.Footing);

        swimmer.Input = new CharacterInput { Move = new double3(1, 0, 0) };
        Run(scene, 25);
        Assert.Equal((Footing.Ground, 0.0), (swimmer.Footing, swimmer.LiquidDepth));
    }

    // The Node it is in is there and the next one isn't: it stops at the edge, and leaps there as it does anywhere.
    [Fact]
    public void GroundThatIsMissingAhead_StopsACharacterAtItsEdge()
    {
        const double Radius = 6_371_000;
        var node = CubeSphere.NodeAt(double3.Normalize(new double3(0.3, 1, 0.2)), CubeSphere.ContactLevel(Radius));
        var start = CubeSphere.LatticeDirection(node, 62, 32, 64);
        var edge = CubeSphere.LatticeDirection(node, 64, 32, 64);
        using var scene = new PhysicsScene(At(start * Radius), Gravity.OnSurface(Radius, 9.81));
        var ground = scene.AddGround(new LateGround(new TestGround(Radius, _ => 0)) { Made = node }, _pool);
        var walker = scene.AddCharacter(At(start * Radius));
        Eventually.Until(
            () =>
            {
                scene.Advance(TimeSpan.Zero);
                return ground.Count == 1;
            },
            "the ground below the Character");
        walker.Input = new CharacterInput { Move = double3.Normalize(edge - start) };
        Run(scene, 4);
        Assert.Equal((0, Footing.Ground), ((int)(double3.Distance(walker.Position.Offset, edge * Radius) / 0.2), walker.Footing));

        walker.Input = walker.Input with { Jump = true };
        walker.Input = walker.Input with { Jump = false };
        var (top, landing) = (0.0, 0.0);
        for (var i = 0; i < 120; i++)
        {
            scene.Step();
            top = Math.Max(top, walker.Position.Offset.Length() - Radius);
            landing = Math.Max(landing, walker.LandingSpeed);
        }

        Assert.Equal(0.42, top, 0.04);
        Assert.Equal(2.8, landing, 0.2);
        Assert.Equal((GroundState.Exact, Footing.Ground), (ground.StateAt(walker.Position), walker.Footing));
    }

    // A post stands 3 m ahead on the ground itself, from a rule of its own; another rule fails. The chunk waits for the posts, comes with
    // them and without the other's, and takes them along when the Character goes elsewhere.
    [Theory]
    [InlineData(false, 1f)]
    [InlineData(true, 0.5f)]
    public void ThingsOnAChunk_ComeAndGoWithIt(bool isUnasked, float scale)
    {
        const double Radius = 6_371_000;
        var body = TestGround.Rolling(Radius, 0.1);
        var up = double3.Normalize(new double3(0.3, 1, 0.2));
        var ahead = double3.Normalize(double3.Cross(up, new double3(0, 0, 1)));
        var spot = double3.Normalize((up * Radius) + (ahead * 3));
        var posts = new Posts(spot * (Radius + body.Sample(spot).Height), scale, isUnasked ? Layers.Custom(2) : Layers.Solid) { State = GroundState.Missing };
        using var scene = new PhysicsScene(At(up * Radius), Gravity.OnSurface(Radius, 9.81));
        var ground = scene.AddGround(body, _pool, new GroundColliderOptions { Sources = [posts, new Broken()] });
        var start = At(up * (Radius + body.Sample(up).Height));
        var walker = scene.AddCharacter(start);
        Run(scene, 0.5);
        Assert.Equal((Footing.Waiting, 0), (walker.Footing, ground.Count));

        posts.State = GroundState.Exact;
        Await(scene, ground);
        Assert.Equal(isUnasked, scene.HasRoom(At(posts.Place)));
        Assert.True(scene.HasRoom(start));
        walker.Input = new CharacterInput { Move = ahead };
        Run(scene, 4);
        Assert.Equal(isUnasked, double3.Dot(walker.Position.Offset - posts.Place, ahead) > 0);

        walker.Teleport(At(double3.Normalize(up + (ahead * 0.001)) * (Radius + 5)));
        Await(scene, ground);
        Eventually.Until(() => scene.Advance(TimeSpan.Zero) == 0 && ground.StateAt(start) == GroundState.Missing, "the first chunk to go", maxSpins: 1_000);
        Assert.True(scene.HasRoom(At(posts.Place)));
    }

    // A post of the next chunk reaches over the border to where somebody stands. When that chunk comes they are moved aside in small
    // steps, stand there, and can go.
    [Fact]
    public void ThingAtTheBorder_MovesWhoStandsThereAside()
    {
        const double Radius = 6_371_000;
        const double Apart = 0.7;
        var node = CubeSphere.NodeAt(double3.Normalize(new double3(0.3, 1, 0.2)), CubeSphere.ContactLevel(Radius));
        var edge = CubeSphere.LatticeDirection(node, 64, 32, 64);
        var ahead = double3.Normalize(edge - CubeSphere.LatticeDirection(node, 63, 32, 64));
        var post = new Posts(double3.Normalize((edge * Radius) + (ahead * 0.1)) * Radius, 1, Layers.Solid) { State = GroundState.Exact };
        var late = new LateGround(new TestGround(Radius, _ => 0)) { Made = node };
        var start = At(double3.Normalize((edge * Radius) - (ahead * 0.1)) * Radius);
        using var scene = new PhysicsScene(start, Gravity.OnSurface(Radius, 9.81));
        var ground = scene.AddGround(late, _pool, new GroundColliderOptions { Sources = [post] });
        var walker = scene.AddCharacter(start);
        Eventually.Until(() => scene.Advance(TimeSpan.Zero) == 0 && ground.Count == 1, "the ground below the Character");
        Run(scene, 0.5);
        Assert.Equal(Footing.Ground, walker.Footing);

        late.State = GroundState.Exact;
        Await(scene, ground);
        var (before, longest) = (walker.Position.Offset, 0.0);
        for (var i = 0; i < 60; i++)
        {
            scene.Step();
            longest = Math.Max(longest, double3.Distance(walker.Position.Offset, before));
            before = walker.Position.Offset;
        }

        Assert.InRange(longest, 0.01, 0.15);
        Assert.InRange(double3.Distance(before, post.Place), Apart - 0.02, Apart + 0.1);
        Assert.Equal((Footing.Ground, 0.0), (walker.Footing, Math.Round(walker.Velocity.Length(), 1)));
        walker.Input = new CharacterInput { Move = -ahead };
        Run(scene, 2);
        Assert.True(double3.Distance(walker.Position.Offset, post.Place) > 2.5);
    }

    // A collider is added where somebody stands or has just landed: one box, or hulls that overlap, each of which would push them into the next. They come out on top, or beside it where a roof is too low
    // for that or it is taller than they are, in small steps, and can go.
    [Theory]
    [InlineData("box", 0, false, false)]
    [InlineData("box", 0.3, true, false)]
    [InlineData("tents", 0.3, false, false)]
    [InlineData("tents", 0.3, true, false)]
    [InlineData("blocks", 0.75, false, false)]
    [InlineData("blocks", 0.75, true, false)]
    [InlineData("blocks", 0.75, true, true)]
    [InlineData("towers", 0.75, false, true)]
    public void ThingAddedRoundSomebody_LetsThemOut(string what, double along, bool lands, bool isBeside)
    {
        using var scene = Hall();
        var isLow = isBeside && what == "blocks";
        if (isLow)
        {
            scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, 3.1f, 0), Quaternion.Identity, new Vector3(20, 1, 20))]), At(default));
        }

        var walker = scene.AddCharacter(At(new double3(along, lands ? 2 : 0, 0.1)));
        Eventually.Until(() => Landed(scene, walker), "the floor below the Character");
        scene.AddStatic(Heap.Of(what), At(default));
        var (before, longest) = (walker.Position.Offset, 0.0);
        for (var i = 0; i < 180; i++)
        {
            scene.Step();
            longest = Math.Max(longest, double3.Distance(walker.Position.Offset, before));
            before = walker.Position.Offset;
        }

        Assert.True(scene.HasRoom(walker.Position) && (isBeside ? before.Y < 0.05 : before.Y > 0.3), $"At {before}, {walker.Footing}.");
        Assert.Equal((Footing.Ground, 0.0), (walker.Footing, Math.Round(walker.Velocity.Length(), 1)));
        Assert.InRange(longest, 0.01, 0.25);
        walker.Input = new CharacterInput { Move = new double3(before.X < 0 ? -1 : 1, 0, 0) };
        Run(scene, 2);
        Assert.True(Math.Abs(walker.Position.Offset.X - before.X) > 2, $"From {before} to {walker.Position.Offset}.");

        static bool Landed(PhysicsScene scene, Character walker)
        {
            scene.Step();
            return walker.Footing == Footing.Ground;
        }
    }

    // Too many bodies: what doesn't fit is said once and given up, so the scene doesn't try for ever.
    [Fact]
    public void GroundThatDoesNotFit_CountsAsFailed()
    {
        const double Radius = 6_371_000;
        var place = At(new double3(0, Radius, 0));
        using var scene = new PhysicsScene(place, Gravity.OnSurface(Radius, 9.81), new PhysicsSceneOptions { MaxBodies = 1 });
        var ground = scene.AddGround(new TestGround(Radius, _ => 0), _pool);
        scene.AddCharacter(place);
        Await(scene, ground);

        Assert.Equal(1, ground.Count);
    }

    // Put there above where the ground then is, or below it, as by a coarser look at it: either way they stand on it, and so does a horse. Who was put into a mine stays there,
    // and who comes up inside a heap of hulls gets out on top of it.
    [Theory]
    [InlineData(2, "nothing")]
    [InlineData(-3, "nothing")]
    [InlineData(-3, "mine")]
    [InlineData(-3, "heap")]
    public void GroundThatIsNotThere_HoldsACharacterUntilItIs_AndSaysWhenItNeverWill(double above, string what)
    {
        const double Radius = 6_371_000;
        var place = At(new double3(0, Radius + above, 0));
        var body = new LateGround(new TestGround(Radius, _ => 0));
        using var scene = new PhysicsScene(place, Gravity.OnSurface(Radius, 9.81));
        var ground = scene.AddGround(body, _pool);
        var floor = what == "mine" ? Radius - 4 : Radius;
        if (what == "heap")
        {
            scene.AddStatic(Heap.Of("blocks"), At(new double3(-0.75, Radius, 0)));
        }
        else if (what == "mine")
        {
            scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, -1, 0), Quaternion.Identity, new Vector3(20, 1, 20))]), At(new double3(0, floor, 0)));
        }

        var walker = scene.AddCharacter(place);
        var horse = scene.AddLongBody(At(new double3(5, Radius + above, 0)), new double3(0, 0, 1));
        Run(scene, 2);
        Assert.Equal((place, Footing.Waiting, GroundState.Missing), (walker.Position, walker.Footing, ground.StateAt(place)));

        body.State = GroundState.Failed;
        Assert.Equal(GroundState.Failed, ground.StateAt(place));

        body.State = GroundState.Exact;
        Await(scene, ground);
        Run(scene, 2);
        Assert.Equal((Footing.Ground, GroundState.Exact), (walker.Footing, ground.StateAt(walker.Position)));
        Assert.Equal(what == "heap" ? floor + 0.72 : floor, walker.Position.Offset.Y, 0.05);
        Assert.Equal((Footing.Ground, floor), (horse.Footing, Math.Round(horse.Position.Offset.Y, 1)));

        // It goes with the last who needs it.
        scene.Remove(walker);
        scene.Remove(horse);
        Eventually.Until(() => scene.Advance(TimeSpan.Zero) == 0 && ground.Count == 0, "the ground to go", maxSpins: 1_000);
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

    // A gate 2 m long and as high as a man swings shut on somebody who stands with their back to its wall. In the open it pushes them along
    // the wall, in a corner they can't go anywhere. Either way they stay on their feet and out of the walls, and once it is half through
    // them they come out on its other side, in small steps. When it opens it takes them along.
    [Theory]
    [InlineData(0.5, false)]
    [InlineData(1.5, false)]
    [InlineData(0.5, true)]
    [InlineData(1.5, true)]
    public void GateThatSwings_OnWhoStandsAtAWall_NeitherThrowsThemNorPushesThemIntoIt(double speed, bool isCorner)
    {
        const double Radius = 0.3;
        using var scene = Hall();
        scene.AddStatic(Wall(new Vector3(0.5f, 2, 10)), At(new double3(Radius + 0.5, 0, 0)));
        if (isCorner)
        {
            scene.AddStatic(Wall(new Vector3(5, 2, 0.5f)), At(new double3(0, 0, Radius + 0.5)));
        }

        var leaf = new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, 0.9f, 1), Quaternion.Identity, new Vector3(0.04f, 0.9f, 1))]);
        var hinge = At(new double3(Radius, 0, -1.2));
        var gate = scene.AddMoving(leaf, hinge, Open(Math.PI / 2));
        var person = scene.AddCharacter(At(default));
        Run(scene, 0.5);

        var (longest, before) = (0.0, person.Position.Offset);
        for (var angle = Math.PI / 2; angle > 0; angle -= speed * Step)
        {
            Swing(angle);
        }

        Run(scene, 0.5);
        var place = person.Position.Offset;
        Assert.True(isCorner ? Math.Abs(place.Z) < 0.1 : place.Z > 0.25, $"Pushed to {place}.");
        Assert.True(scene.HasRoom(person.Position), "Still inside something.");
        Assert.Equal((Footing.Ground, 0.0), (person.Footing, Math.Round(person.Velocity.Length(), 1)));

        for (var angle = 0.0; angle < Math.PI / 2; angle += speed * Step)
        {
            Swing(angle);
        }

        person.Input = new CharacterInput { Move = new double3(-1, 0, 0) };
        Run(scene, 2);
        Assert.True(person.Position.Offset.X < -2, $"Still at {person.Position.Offset}.");

        void Swing(double angle)
        {
            gate.MoveTo(hinge, Open(angle));
            scene.Step();
            var now = person.Position.Offset;
            (longest, before) = (Math.Max(longest, double3.Distance(now, before)), now);
            Assert.True(now.X < 0.03 && Math.Abs(now.Y) < 0.06 && longest < 0.1 && (!isCorner || now.Z < 0.03), $"At {angle:F2}: {now}, {person.Footing}, {longest:F2} m in one step.");
        }

        static doubleQuat Open(double angle) => new(0, -Math.Sin(angle / 2), 0, Math.Cos(angle / 2));

        static PhysicsDescription Wall(Vector3 half) => new(0, default, boxes: [new BoxCollider(new Vector3(0, half.Y, 0), Quaternion.Identity, half)]);
    }

    // Something as long as a horse comes at 1 m/s at whoever stands in its way, while the scene moves its origin, and takes them along at its
    // own even pace at any Frame rate, each step as long as the last. Nobody who doesn't collide with it is touched. Then it stands, and stops whoever walks at it.
    [Theory]
    [InlineData(30, false)]
    [InlineData(60, false)]
    [InlineData(144, false)]
    [InlineData(60, true)]
    public void ThingThatComes_TakesWhoIsInItsWayAlong_ThenStopsThem(int rate, bool isUnasked)
    {
        using var scene = Hall();
        var trunk = new PhysicsDescription(400, default, capsules: [new CapsuleCollider(new Vector3(-0.8f, 1.2f, 0), new Vector3(0.8f, 1.2f, 0), 0.4f)]);
        var horse = scene.AddMoving(trunk, At(new double3(-3, 0, 0)), layers: isUnasked ? Layers.Custom(1) : null);
        var person = scene.AddCharacter(At(default));
        var x = -3.0;
        for (var i = 0; i < 5 * rate; i++)
        {
            x += 1.0 / rate;
            horse.MoveTo(At(new double3(x, 0, 0)));
            var before = person.Position.Offset.X;
            var steps = scene.Advance(TimeSpan.FromSeconds(1.0 / rate));
            Assert.True(isUnasked || x < -1.3 || Math.Abs(person.Position.Offset.X - before - (steps * Step)) < 0.0005 * steps + 1e-5, $"{person.Position.Offset.X - before:F4} m in {steps} steps.");
            scene.Shift(new double3(0.01, 0, 0.01));
            var ahead = person.Position.Offset.X - horse.Position.Offset.X;
            Assert.True(isUnasked || x < -1.4 || ahead is > 1.45 and < 1.65, $"{ahead:F3} m ahead of it, which is at {x:F2}.");
        }

        Assert.Equal(isUnasked ? 0 : 3.5, person.Position.Offset.X, 0.1);
        Assert.Equal(Footing.Ground, person.Footing);
        person.Input = new CharacterInput { Move = new double3(-1, 0, 0) };
        Run(scene, 1);
        Assert.Equal(isUnasked, person.Position.Offset.X < 1);
        Assert.True(scene.Remove(horse));
        Assert.False(scene.Remove(horse));
        Run(scene, 4);
        Assert.True(person.Position.Offset.X < 0.5);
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

    private sealed class Posts(double3 place, float scale, LayerMask layers) : IGroundColliderSource
    {
        private static readonly PhysicsDescription Post = new(0, default, capsules: [new CapsuleCollider(default, new Vector3(0, 4, 0), 0.4f)]);

        public double3 Place => place;

        public GroundState State { get; set; }

        public GroundState StateOf(NodeId node, IExactGround ground) => State;

        public bool TryCollect(NodeId node, IExactGround ground, ChunkColliders into)
        {
            if (CubeSphere.NodeAt(double3.Normalize(place), node.Level) == node)
            {
                into.Add(Post, place, Upright(double3.Normalize(place)), scale, layers);
            }

            return true;
        }

        private static floatQuat Upright(double3 up)
        {
            var turn = Quaternion.Normalize(new Quaternion((float)up.Z, 0, (float)-up.X, (float)(1 + up.Y)));
            return new floatQuat(turn.X, turn.Y, turn.Z, turn.W);
        }
    }

    private sealed class Broken : IGroundColliderSource
    {
        public GroundState StateOf(NodeId node, IExactGround ground) => GroundState.Exact;

        public bool TryCollect(NodeId node, IExactGround ground, ChunkColliders into)
        {
            // One thing gets in first, right where the Character is: it must go too.
            var middle = CubeSphere.LatticeDirection(node, 1, 1, 2) * ground.Radius;
            into.Add(new PhysicsDescription(0, default, boxes: [new BoxCollider(default, Quaternion.Identity, new Vector3(200, 200, 200))]), middle);
            throw new InvalidOperationException("This rule never works.");
        }
    }

    // A ball of 0.2 m on its way to something 3 m off whose side is 0.45 m nearer, with the origin moved in between.
    [Theory]
    [InlineData("trunk", false)]
    [InlineData("wall", false)]
    [InlineData("wall", true)]
    public void CastSphere_TowardSomething_StopsWhereItTouches(string what, bool moves)
    {
        var mine = Layers.Custom(3);
        using var scene = Hall();
        var place = At(new double3(3, 0, 0));
        if (moves)
        {
            scene.AddMoving(Thing(what), place, layers: mine, scale: 1.5f);
        }
        else
        {
            scene.AddStatic(Thing(what), place, layers: mine, scale: 1.5f);
        }

        scene.Shift(new double3(-7, 2, 5));
        var (from, east) = (At(new double3(0, 0.8, 0)), new double3(1, 0, 0));
        var hit = Assert.NotNull(scene.CastSphere(from, east * 5, 0.2, mine));
        Assert.Equal(2.35, hit.Distance, 0.01);
        Assert.True(double3.Distance(new double3(2.55, 0.8, 0), hit.Position.Offset) < 0.02, $"It touches at {hit.Position.Offset}.");
        Assert.True(double3.Distance(-east, hit.Normal) < 0.02, $"The way out is {hit.Normal}.");
        Assert.Equal(mine, hit.Layers);

        // Too short a way, layers it isn't on, and from inside, on the way in and on the way out.
        Assert.Null(scene.CastSphere(from, east * 2.3, 0.2, mine));
        Assert.Null(scene.CastSphere(from, east * 5, 0.2));
        Assert.Equal(0, Assert.NotNull(scene.CastSphere(At(new double3(2.6, 0.8, 0)), east, 0.2, mine)).Distance);
        Assert.Equal(0, Assert.NotNull(scene.CastSphere(At(new double3(2.6, 0.8, 0)), -east, 0.2, mine)).Distance);
    }

    // The ground of a body has no inside: a ball meets it from above and from below.
    [Theory]
    [InlineData(5, -1)]
    [InlineData(-3, 1)]
    public void CastSphere_TowardTheGround_MeetsItFromEitherSide(double height, int way)
    {
        const double Radius = 6_371_000;
        var body = TestGround.Rolling(Radius, 0);
        using var scene = new PhysicsScene(At(new double3(0, Radius, 0)), Gravity.OnSurface(Radius, 9.81));
        var ground = scene.AddGround(body, _pool);
        scene.AddCharacter(At(new double3(0, Radius, 0)));
        Await(scene, ground);
        var hit = Assert.NotNull(scene.CastSphere(At(new double3(0, Radius + height, 0)), new double3(0, 10 * way, 0), 0.2));
        Assert.Equal(Math.Abs(height) - 0.2, hit.Distance, 0.02);
        Assert.Equal(Layers.Ground, hit.Layers);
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
