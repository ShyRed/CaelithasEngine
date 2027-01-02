using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Physics.Tests;

/// <summary>What something long does that is steered: a horse with a will of its own, a hand cart without one and a hull, seen only through their scene.</summary>
public sealed class LongBodyTests : IDisposable
{
    private const double Degree = Math.PI / 180;
    private const double Step = 1.0 / PhysicsScene.StepsPerSecond;
    private const float Trunk = 0.25f;
    private static readonly double3 North = new(0, 0, 1);

    // The numbers of three unlike bodies. A cart turns about its axle and has nobody who looks out; a hull must go to turn, and slowly.
    private static readonly LongBodySettings Horse = new() { Will = 0.7f };
    private static readonly LongBodySettings Cart = new() { Length = 2.4f, Radius = 0.55f, Height = 1.1f, Ahead = 0.5f, Stance = 0.6f, StepHeight = 0.15f, Rake = 0.3f, Pivot = -0.3f, TopSpeed = 1.6f, BackSpeed = 1.2f, SpotTurn = 1, LeastBend = 1.2f };
    private static readonly LongBodySettings Hull = new() { Length = 6, Radius = 0.9f, Height = 1.2f, Ahead = 0, Stance = 3, StepHeight = 0, Rake = 0, Pivot = 1, TopSpeed = 3, Acceleration = 0.4f, Braking = 0.3f, SpotTurn = 0, LeastBend = 8, TurnAcceleration = 0.3f, WadeDepth = float.PositiveInfinity };

    private readonly GenerationPool _pool = new(new GenerationPoolOptions { Threads = 4, TeamThreads = 4, Priority = ThreadPriority.Normal });

    public void Dispose() => _pool.Dispose();

    // Two minutes in a wood of 60 trunks, ramps it can and can't go up, and ledges inside four walls, told a new way every two seconds and to back off now and then: whatever it is told, nothing is ever inside it, it goes only the way
    // it faces but for what pushes it aside, and it neither starts, stops nor bends harder than it can. And there is no place it can't leave: every ten seconds, wherever that finds it, some word gets it away.
    [Theory]
    [InlineData("horse", 1)]
    [InlineData("horse", 2)]
    [InlineData("cart", 3)]
    [InlineData("hull", 4)]
    public void Steered_AmongTrunksAndWalls_NeverHasOneInsideIt(string kind, int seed)
    {
        var settings = Of(kind);
        using var scene = Hall();
        var random = new Random(seed);
        var trunks = Wood(scene, random, count: kind == "hull" ? 12 : 60, half: 20, clear: settings.Length);
        foreach (var (x, z, degrees) in ((float, float, float)[])[(9, 9, 22), (-9, 9, 34), (9, -9, 45), (-9, -9, 12)])
        {
            // A roof of two slopes, 8 m long; the last is hardly more than a ledge.
            var half = degrees > 30 ? 3 : 5;
            foreach (var side in (int[])[1, -1])
            {
                var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitX, (float)(side * degrees * Degree));
                var top = new Vector3(x, half * MathF.Tan((float)(degrees * Degree)) * (degrees < 15 ? 0.6f : 0.9f), z);
                scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(top + Vector3.Transform(new Vector3(0, -1, side * half / 2f), tilt), tilt, new Vector3(4, 1, half / 2f))]), At(default));
            }
        }

        var body = scene.AddLongBody(At(default), North, settings);
        var (went, backed, turnedStanding) = (0.0, 0.0, 0.0);
        for (var i = 0; i < 120 * PhysicsScene.StepsPerSecond; i++)
        {
            if (i % 600 == 599)
            {
                GetFree(scene, body);
            }

            if (i % 120 == 0)
            {
                var way = random.NextDouble() * Math.Tau;
                var speed = random.Next(6) switch { 0 => -1, 1 => 0, 2 => 1.5f, 3 => 3.3f, _ => 4.5f };
                body.Input = new LongBodyInput { Way = new double3(Math.Sin(way), 0, Math.Cos(way)), Speed = speed };
            }

            var (place, heading, pace) = (body.Position.Offset, body.Heading, body.Speed);
            scene.Step();
            var moved = body.Position.Offset - place;
            foreach (var trunk in trunks)
            {
                var room = Apart(body, settings, trunk) - settings.Radius - Trunk;
                Assert.True(room > -0.002, $"Step {i}: a trunk is {-room * 100:F1} cm inside.");
            }

            foreach (var end in (double[])[(settings.Length / 2) - settings.Radius, settings.Radius - (settings.Length / 2)])
            {
                var tip = body.Position.Offset + (body.Heading * (settings.Ahead + end));
                Assert.True(Math.Max(Math.Abs(tip.X), Math.Abs(tip.Z)) + settings.Radius < 20.002, $"Step {i}: it is in a wall at {tip}.");
            }

            // About its pivot it goes straight on; what it touches may push it aside, and a turn away from a wall too.
            var pivot = moved + ((body.Heading - heading) * settings.Pivot);
            var aside = Math.Abs(double3.Dot(pivot, double3.Cross(new double3(0, 1, 0), heading)));
            Assert.True(aside < (2.2 * settings.Give * Step) + (Math.Abs(body.Speed * body.TurnRate) * Step * Step) + 0.016, $"Step {i}: {aside * 100:F1} cm sideways.");
            Assert.True(Math.Abs(body.Speed) <= Math.Abs(pace) + (settings.Acceleration * Step) + 1e-6, $"Step {i}: from {pace:F2} to {body.Speed:F2} m/s.");

            // By the speed it had in the step: what stops it does so after the turn.
            var fast = Math.Max(Math.Abs(pace), Math.Abs(body.Speed));
            Assert.True(fast < 1 || Math.Abs(body.TurnRate) <= (Math.Min(fast / settings.LeastBend, settings.SideGrip / fast) * 1.05) + 0.01, $"Step {i}: turns by {body.TurnRate:F2} at {body.Speed:F2} m/s.");
            went += Math.Max(body.Speed, 0) * Step;
            backed -= Math.Min(body.Speed, 0) * Step;
            turnedStanding += Math.Abs(body.Speed) < 0.05 ? Math.Abs(body.TurnRate) * Step : 0;
        }

        // It didn't pass by standing still.
        TestContext.Current.TestOutputHelper?.WriteLine($"{kind}: {went:F0} m ahead, {backed:F0} m back, {turnedStanding:F1} rad on the spot");
        Assert.True(went > 25 && backed > 1 && (settings.SpotTurn == 0 || turnedStanding > 1), $"{went:F0} m ahead, {backed:F0} m back, {turnedStanding:F1} rad on the spot.");
    }

    // Straight at a trunk that stands 12 m ahead, at each of a horse's paces. One with a will goes round it and on; one that may not leave its way stops before it softly; one without any runs up to it.
    [Theory]
    [InlineData(0.7f, 1.5f)]
    [InlineData(0.7f, 3.3f)]
    [InlineData(0.7f, 4.5f)]
    [InlineData(0.001f, 4.5f)]
    [InlineData(0, 4.5f)]
    public void ToldThroughATrunk_GoesByItsWill(float will, float speed)
    {
        using var scene = Hall();
        Post(scene, new double3(0.05, 0, 12));
        var horse = scene.AddLongBody(At(default), North, Horse with { Will = will });
        horse.Input = new LongBodyInput { Way = North, Speed = speed };
        var (hardest, farthest) = (0.0, 0.0);
        for (var i = 0; i * Step < 40 / speed; i++)
        {
            var before = horse.Speed;
            scene.Step();
            (hardest, farthest) = (Math.Max(hardest, (before - horse.Speed) / Step), Math.Max(farthest, Math.Abs(horse.Position.Offset.X)));
        }

        var place = horse.Position.Offset;
        if (will > 0.1f)
        {
            Assert.True(place.Z > 22 && hardest <= Horse.Braking + 0.01 && farthest < 3, $"It is at {place}, was up to {farthest:F1} m off its way and slowed by {hardest:F1} m/s².");
            Assert.Equal(1, horse.Heading.Z, 0.01);
        }
        else
        {
            // Its nose is 1.35 m ahead of its middle.
            var room = 12 - Trunk - 1.35 - place.Z;
            Assert.True(will > 0 ? room is > 0.1 and < 1 && hardest <= Horse.Braking + 0.01 : room < 0.1 && hardest > 20, $"{room:F2} m are left before the trunk, and it slowed by {hardest:F1} m/s².");
            Assert.Equal(0, horse.Speed, 0.05);
        }
    }

    // Into a corner, and there it is told to turn round: it turns as far as there is room. Then it backs off and gets away.
    [Theory]
    [InlineData("horse")]
    [InlineData("cart")]
    public void InACorner_TurnsAsFarAsThereIsRoom_AndBacksOut(string kind)
    {
        var settings = Of(kind) with { Will = 0 };
        using var scene = Hall();
        Walls(scene, half: 6);
        var body = scene.AddLongBody(At(new double3(3, 0, 3)), new double3(1, 0, 1), settings);
        body.Input = new LongBodyInput { Way = new double3(1, 0, 1), Speed = 1.5f };
        Run(scene, 5);
        var stuck = body.Position.Offset;
        Assert.Equal(0, body.Speed, 0.05);

        body.Input = new LongBodyInput { Way = new double3(-1, 0, 0.2) };
        for (var i = 0; i < 300; i++)
        {
            scene.Step();
            var tip = body.Position.Offset + (body.Heading * (settings.Ahead + (settings.Length / 2) - settings.Radius));
            Assert.True(Math.Max(tip.X, tip.Z) + settings.Radius < 6.002, $"Step {i}: it is in a wall at {tip}.");
        }

        body.Input = new LongBodyInput { Way = new double3(1, 0, 1), Speed = -1 };
        Run(scene, 10);
        Assert.True(double3.Distance(body.Position.Offset, stuck) > 2, $"It came only from {stuck} to {body.Position.Offset}.");
        body.Input = new LongBodyInput { Way = new double3(-1, 0, -1), Speed = 1.5f };
        Run(scene, 10);
        Assert.True(double3.Dot(body.Heading, double3.Normalize(new double3(-1, 0, -1))) > 0.99, $"It faces {body.Heading}.");
    }

    // Nose first in a dead end, too narrow for it to turn round, and told to go back out: without a will it stays there until somebody backs it, with one it steps back by itself until it can turn, and goes.
    [Theory]
    [InlineData("horse", 0.7f)]
    [InlineData("horse", 0)]
    [InlineData("cart", 0.7f)]
    public void InADeadEnd_ToldToTurnRound_StepsBackByItsWill(string kind, float will)
    {
        using var scene = Hall();
        foreach (var (at, size) in ((Vector3, Vector3)[])[(new(-1.3f, 1, 0), new(0.5f, 1, 2)), (new(1.3f, 1, 0), new(0.5f, 1, 2)), (new(0, 1, 2.5f), new(3, 1, 0.5f))])
        {
            scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(at, Quaternion.Identity, size)]), At(default));
        }

        var body = scene.AddLongBody(At(new double3(0, 0, 0.3)), North, Of(kind) with { Will = will });
        body.Input = new LongBodyInput { Way = North * -1, Speed = 1.5f };
        Run(scene, 25);
        Assert.Equal(will > 0, body.Position.Offset.Z < -6);
    }

    // Over the crest between two slopes and through the hollow between two, straight and slantwise: the ground under its fore end is up to 0.6 m above or below that under its middle, more than it steps over. Both ends stay on
    // it, and it neither stops nor hops there.
    [Theory]
    [InlineData(28, 0)]
    [InlineData(28, 35)]
    [InlineData(-28, 0)]
    [InlineData(-28, 35)]
    public void CrestAndHollow_AreFollowedByBothEnds(double degrees, double slantwise)
    {
        // Two slopes that meet at Z = 0: up and down again above 0, down and up again below.
        using var scene = new PhysicsScene(At(default), Gravity.Uniform(new double3(0, -9.81, 0)));
        var rise = Math.Tan(degrees * Degree);
        double Height(double3 at) => -rise * Math.Abs(at.Z);
        foreach (var side in (int[])[1, -1])
        {
            var tilt = Quaternion.CreateFromAxisAngle(Vector3.UnitX, (float)(side * degrees * Degree));
            var middle = Vector3.Transform(new Vector3(0, -1, side * 30), tilt);
            scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(middle, tilt, new Vector3(60, 1, 30))]), At(default));
        }

        var way = new double3(Math.Sin(slantwise * Degree), 0, Math.Cos(slantwise * Degree));
        var from = way * -8;
        var horse = scene.AddLongBody(At(from + new double3(0, Height(from) + 0.05, 0)), way);
        horse.Input = new LongBodyInput { Way = way, Speed = 4.5f };
        Run(scene, 2);
        var (off, slowest, hop) = (0.0, double.PositiveInfinity, 0.0);
        while (horse.Position.Offset.Z < 6 && off < 1)
        {
            var before = horse.Position.Offset;
            scene.Step();
            var moved = double3.Distance(horse.Position.Offset, before) / Step;
            (slowest, hop) = (Math.Min(slowest, horse.Speed), Math.Max(hop, moved - (horse.Speed / Math.Cos(Math.Abs(degrees) * Degree))));
            Assert.Equal(Footing.Ground, horse.Footing);
            foreach (var end in (double[])[0.5, -0.5])
            {
                var foot = horse.Position.Offset + (Ahead(horse.Rotation) * (end / Math.Cos(horse.Pitch)));
                off = Math.Max(off, Math.Abs(foot.Y - Height(foot)));
            }

            Assert.True(slowest > 0.5, $"It stops at {horse.Position.Offset}.");
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{degrees} degrees, {slantwise} slantwise: at most {off * 100:F1} cm off the ground, at least {slowest:F2} m/s, {hop:F2} m/s too fast");
        Assert.True(off < 0.2 && hop < 1.5, $"An end is up to {off * 100:F1} cm off the ground, and it is up to {hop:F2} m/s too fast.");
    }

    // A hill of an even slope, straight up, straight down and along it. It lies on it, gets slower from 15 degrees on, and doesn't go onto one of more than 30, whichever way.
    [Theory]
    [InlineData(10, 0, 1)]
    [InlineData(20, 0, 0.78)]
    [InlineData(-20, 0, 0.78)]
    [InlineData(20, 90, 0.78)]
    [InlineData(34, 0, 0)]
    [InlineData(-34, 0, 0)]
    [InlineData(34, 60, 0)]
    public void Slope_TiltsAndSlowsIt_AndEndsItsWay(double degrees, double across, double share)
    {
        // From level ground onto a hill that begins at 6 m, turned by an angle against its way.
        using var scene = new PhysicsScene(At(default), Gravity.Uniform(new double3(0, -9.81, 0)));
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(across * Degree));
        var tilt = turn * Quaternion.CreateFromAxisAngle(Vector3.UnitX, (float)(-degrees * Degree));
        var uphill = Vector3.Transform(Vector3.UnitZ, turn);
        var foot = across == 90 ? Vector3.Zero : uphill * 6;
        Vector3 Slab(Vector3 at, Quaternion way) => at + Vector3.Transform(new Vector3(0, -1, across == 90 ? 0 : 60), way);
        scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(Slab(foot, tilt), tilt, new Vector3(60, 1, 60))]), At(default));
        if (across != 90)
        {
            var back = turn * Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
            scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(Slab(foot, back), back, new Vector3(60, 1, 60))]), At(default));
        }

        var horse = scene.AddLongBody(At(new double3(0, 0.05, 0)), North);
        horse.Input = new LongBodyInput { Way = North, Speed = 1.5f };
        Run(scene, 14);

        Assert.Equal(share * 1.5, horse.Speed, 0.04);
        Assert.Equal(Footing.Ground, horse.Footing);
        if (share > 0)
        {
            Assert.Equal(across == 90 ? 0 : degrees, horse.Pitch / Degree, 0.5);
            Assert.Equal(across == 90 ? degrees : 0, Math.Abs(horse.Roll) / Degree, 0.5);
            Assert.Equal(Math.Cos(degrees * Degree), horse.GroundNormal.Y, 0.01);
        }
        else
        {
            Assert.True(horse.Position.Offset.Z is > 4 and < 9 / 0.5, $"It stopped at {horse.Position.Offset}.");
            horse.Input = new LongBodyInput { Way = -North, Speed = 1.5f };
            Run(scene, 25);
            Assert.True(horse.Position.Offset.Z < 0, $"It doesn't get away again from {horse.Position.Offset}.");
        }
    }

    // Over hills and the borders of Surface Chunks on a small body, right round its pole, and into its sea: both ends stay on the ground, and no step of it jumps.
    [Theory]
    [InlineData(0.25)]
    [InlineData(0.45)]
    public void OverHills_BothEndsStayOnTheGround(double slope)
    {
        const double Radius = 300;
        var hills = TestGround.Rolling(Radius, slope);
        var start = double3.Normalize(new double3(0.02, 1, 0));
        using var scene = new PhysicsScene(At(start * Radius), Gravity.OnSurface(Radius, 9.81), new PhysicsSceneOptions { RecentreDistance = 20 });
        var ground = scene.AddGround(hills, _pool);
        var horse = scene.AddLongBody(At(start * (Radius + hills.Sample(start).Height)), new double3(1, 0, 0.3));
        var (off, jump, borders, node) = (0.0, 0.0, 0, default(NodeId));
        for (var i = 0; i < 120 * PhysicsScene.StepsPerSecond; i++)
        {
            Await(scene, ground);
            horse.Input = new LongBodyInput { Speed = 4.5f };
            var (before, pace) = (horse.Position.Offset, horse.Speed);
            scene.Step();
            var moved = double3.Distance(horse.Position.Offset, before) / Step;
            Assert.True(horse.Speed > pace - (horse.Settings.Braking * Step) - 1e-6, $"Step {i}: something stops it, from {pace:F2} to {horse.Speed:F2} m/s.");
            var on = CubeSphere.NodeAt(double3.Normalize(horse.Position.Offset), CubeSphere.ContactLevel(Radius));
            (borders, node) = (borders + (on == node ? 0 : 1), on);
            jump = i < 200 ? 0 : Math.Max(jump, moved - (horse.Speed / Math.Cos(horse.Pitch)));
            foreach (var end in (double[])[0.5, -0.5])
            {
                var foot = horse.Position.Offset + (Ahead(horse.Rotation) * (end / Math.Cos(horse.Pitch)));
                off = i < 60 ? 0 : Math.Max(off, Math.Abs(foot.Length() - Radius - hills.Sample(double3.Normalize(foot)).Height));
            }

            Assert.Equal(Footing.Ground, horse.Footing);
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{borders} borders, at most {off * 100:F1} cm off the ground, {jump:F2} m/s too fast");
        Assert.True(borders > 3, $"Only {borders} borders crossed.");
        Assert.True(off < 0.12 && jump < 0.3, $"An end is up to {off * 100:F1} cm off the ground, and it is up to {jump:F2} m/s too fast.");
    }

    // The sea begins 20 m ahead and gets deeper by a tenth. To the belly and no farther; a hull doesn't mind.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Water_StopsItWhereItIsTooDeep(bool isHorse)
    {
        const double Radius = 6_371_000;
        var shore = new TestGround(Radius, d => 2 - (0.1 * d.Z * Radius), new LiquidSample(LiquidKind.Water, 0));
        using var scene = new PhysicsScene(At(new double3(0, Radius, 0)), Gravity.OnSurface(Radius, 9.81));
        var ground = scene.AddGround(shore, _pool);
        var body = scene.AddLongBody(At(new double3(0, Radius + 2, 0)), North, isHorse ? Horse : Horse with { WadeDepth = float.PositiveInfinity });
        body.Input = new LongBodyInput { Way = North, Speed = 3.3f };
        for (var i = 0; i < 20 * PhysicsScene.StepsPerSecond; i++)
        {
            Await(scene, ground);
            scene.Step();
        }

        Assert.True(isHorse ? body.LiquidDepth is > 0.5 and <= 0.8 && Math.Abs(body.Speed) < 0.05 : body.LiquidDepth > 2, $"It stands {body.LiquidDepth:F2} m deep at {body.Speed:F2} m/s.");
    }

    // The edge of a table 2 m high: it stops before it, with a will or without. Lifted over it, it falls and stands below.
    [Theory]
    [InlineData(0)]
    [InlineData(0.7f)]
    public void Edge_StopsIt_AndPutOverItItFalls(float will)
    {
        using var scene = Hall();
        scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, 1, 0), Quaternion.Identity, new Vector3(5, 1, 5))]), At(default));
        var horse = scene.AddLongBody(At(new double3(0, 2, 0)), North, Horse with { Will = will });
        horse.Input = new LongBodyInput { Way = North, Speed = 4.5f };
        Run(scene, 5);
        Assert.True(horse.Position.Offset is { Y: > 1.9, Z: > 2 and < 5 }, $"It is at {horse.Position.Offset}.");

        horse.Teleport(At(new double3(0, 2, 9)), North);
        Run(scene, 0.3);
        Assert.Equal(Footing.Air, horse.Footing);
        Run(scene, 2);
        Assert.Equal((Footing.Ground, 0.0), (horse.Footing, Math.Round(horse.Position.Offset.Y, 2)));
    }

    // The same ride by one script, drawn at 30 and at 240 Frames a second: it is seen to go evenly, and ends at the same place, among trunks too. Steps are the same sixtieths of a second at either rate and a word comes on the
    // same step, so touching a trunk makes no difference either.
    [Theory]
    [InlineData("horse")]
    [InlineData("cart")]
    public void Ride_AtAnyFrameRate_IsTheSame(string kind)
    {
        var ends = new List<(double3 Place, double3 Heading)>();
        foreach (var rate in (int[])[30, 240])
        {
            using var scene = Hall();
            Wood(scene, new Random(5), count: 40, half: 20, clear: 4);
            var body = scene.AddLongBody(At(default), North, Of(kind));
            var (seen, uneven) = (body.ViewPosition.Offset, 0.0);
            for (var i = 0; i < 40 * rate; i++)
            {
                // A new word every second, on the same step at either rate.
                var second = i / rate;
                body.Input = new LongBodyInput { Way = new double3(Math.Sin(second * 0.7), 0, Math.Cos(second * 0.4)), Speed = second % 9 == 8 ? -0.8f : 1.5f + (second % 3 * 1.5f) };
                scene.Advance(TimeSpan.FromTicks(((i + 1L) * TimeSpan.TicksPerSecond / rate) - (i * TimeSpan.TicksPerSecond / rate)));
                var now = body.ViewPosition.Offset;
                uneven = Math.Max(uneven, double3.Distance(now, seen) * rate);
                seen = now;
            }

            Assert.True(uneven < 5.2, $"At {rate} Frames a second it is seen at up to {uneven:F1} m/s.");
            scene.Step();
            ends.Add((body.Position.Offset, body.Heading));
        }

        Assert.True(double3.Distance(ends[0].Place, ends[1].Place) < 0.01 && double3.Dot(ends[0].Heading, ends[1].Heading) > 0.999, $"At 30 a second it ends at {ends[0]}, at 240 at {ends[1]}.");
    }

    // What comes at it pushes it, as it does a Character; and there is room for one only where nothing stands.
    [Fact]
    public void GateThatComes_PushesItAlong_AndHasRoomSaysWhereItFits()
    {
        using var scene = Hall();
        var wall = new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, 1, 0), Quaternion.Identity, new Vector3(0.2f, 1, 3))]);
        var gate = scene.AddMoving(wall, At(new double3(-2, 0, 0)));
        var horse = scene.AddLongBody(At(default), North);
        for (var i = 1; i <= 180; i++)
        {
            gate.MoveTo(At(new double3(-2 + (i * Step), 0, 0)));
            scene.Step();
        }

        Assert.Equal(1 + 0.2 + 0.35, horse.Position.Offset.X, 0.05);
        Post(scene, new double3(10, 0, 1));
        Assert.False(scene.HasRoom(At(new double3(10, 0, 0)), North));
        Assert.True(scene.HasRoom(At(new double3(10, 0, 0)), new double3(1, 0, 0)));

        // Somebody gets off where the post is: they stand beside it. With a wall on the one side they come down on the other, and where all is full nowhere.
        var (post, sits) = (At(new double3(10, 0, 1)), At(new double3(10, 1.5, 0)));
        Assert.Null(scene.RoomNear(post, sits, 0));
        var beside = scene.RoomNear(post, sits, 1.25)!.Value.Offset;
        Assert.InRange(double3.Distance(beside, post.Offset), 0.4, 0.8);
        scene.AddStatic(wall, At(new double3(20, 0, 0)));
        Assert.True(scene.RoomNear(At(new double3(20.1, 0, 0)), At(new double3(19, 1.5, 0)), 1.25)!.Value.Offset.X < 19.55);
        scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, 2, 0), Quaternion.Identity, new Vector3(3, 2, 3))]), At(new double3(30, 0, 0)));
        Assert.Null(scene.RoomNear(At(new double3(30, 0, 0)), At(new double3(30, 5, 0)), 1.25));
        Assert.True(scene.Remove(horse));
        Assert.False(scene.Remove(horse));
        Assert.Empty(scene.LongBodies.ToArray());
    }

    // A collider is added where it stands, as in CharacterTests: it comes out, and can go.
    [Theory]
    [InlineData("horse", -1, false)]
    [InlineData("horse", 0, true)]
    [InlineData("cart", 0.5, true)]
    public void ThingAddedRoundIt_LetsItOut(string kind, double along, bool isAlong)
    {
        using var scene = Hall();
        var body = scene.AddLongBody(At(new double3(along, 0, 0.1)), isAlong ? new double3(1, 0, 0) : North, Of(kind));
        for (var i = 0; i < 300; i++)
        {
            if (i == 30)
            {
                scene.AddStatic(Heap.Of("towers"), At(default));
            }

            scene.Step();
        }

        Assert.True(scene.HasRoom(body.Position, body.Heading, Of(kind)) && body.Footing == Footing.Ground, $"At {body.Position.Offset}, {body.Footing}.");
        GetFree(scene, body);
    }

    // Tries one word after another, for four seconds each, until it is more than a metre away.
    private static void GetFree(PhysicsScene scene, LongBody body)
    {
        var (from, ahead) = (body.Position.Offset, body.Heading);
        var left = double3.Cross(body.Up, ahead);
        foreach (var (way, speed) in ((double3, float)[])[(ahead, -1), (ahead, 1.5f), (left - ahead, -1), (-left - ahead, -1), (left, 1.5f), (-left, 1.5f), (-ahead, 1.5f)])
        {
            body.Input = new LongBodyInput { Way = way, Speed = speed };
            for (var i = 0; i < 240; i++)
            {
                scene.Step();
                if (double3.Distance(body.Position.Offset, from) > 1)
                {
                    return;
                }
            }
        }

        Assert.Fail($"Nothing gets it away from {from}, facing {ahead}.");
    }

    private static LongBodySettings Of(string kind) => kind switch { "horse" => Horse, "cart" => Cart, _ => Hull };

    private static UniversePosition At(double3 place) => new(default, place);

    private static double3 Ahead(doubleQuat turn)
    {
        var ahead = Vector3.Transform(Vector3.UnitZ, new Quaternion((float)turn.X, (float)turn.Y, (float)turn.Z, (float)turn.W));
        return new double3(ahead.X, ahead.Y, ahead.Z);
    }

    private static PhysicsScene Hall()
    {
        var scene = new PhysicsScene(At(default), Gravity.Uniform(new double3(0, -9.81, 0)));
        scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(0, -1, 0), Quaternion.Identity, new Vector3(100, 1, 100))]), At(default));
        return scene;
    }

    private static void Walls(PhysicsScene scene, float half)
    {
        foreach (var (x, z) in ((float, float)[])[(1, 0), (-1, 0), (0, 1), (0, -1)])
        {
            var size = new Vector3(x == 0 ? half + 2 : 1, 2, z == 0 ? half + 2 : 1);
            scene.AddStatic(new PhysicsDescription(0, default, boxes: [new BoxCollider(new Vector3(x * (half + 1), 2, z * (half + 1)), Quaternion.Identity, size)]), At(default));
        }
    }

    private static void Post(PhysicsScene scene, double3 place) =>
        scene.AddStatic(new PhysicsDescription(0, default, capsules: [new CapsuleCollider(default, new Vector3(0, 6, 0), Trunk)]), At(place));

    private static List<double3> Wood(PhysicsScene scene, Random random, int count, float half, double clear)
    {
        Walls(scene, half);
        var trunks = new List<double3>();
        while (trunks.Count < count)
        {
            var place = new double3((random.NextDouble() - 0.5) * 2 * half, 0, (random.NextDouble() - 0.5) * 2 * half);
            if (place.Length() > clear)
            {
                Post(scene, place);
                trunks.Add(place);
            }
        }

        return trunks;
    }

    // How far a trunk's middle is from the line along its middle, seen from above: at its top, where it is longest, and at its underside between its feet. Tilted it is shorter, and its top leans.
    private static double Apart(LongBody body, LongBodySettings settings, double3 trunk)
    {
        var (sin, cos) = Math.SinCos(body.Pitch);
        return Math.Min(
            At((settings.Ahead * cos) - (settings.Height * sin), (settings.Length / 2 * cos) - settings.Radius),
            At(-settings.StepHeight * sin, Math.Max((settings.Stance / 2 * cos) - settings.Radius, 0)));

        double At(double ahead, double half)
        {
            var way = trunk - body.Position.Offset - (body.Heading * ahead);
            way -= body.Heading * Math.Clamp(double3.Dot(way, body.Heading), -half, half);
            return Math.Sqrt((way.X * way.X) + (way.Z * way.Z));
        }
    }

    private static void Run(PhysicsScene scene, double seconds)
    {
        for (var i = 0; i < seconds / Step; i++)
        {
            scene.Step();
        }
    }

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
                "the ground around the Long Body");
        }
    }
}
