using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation.Tests;

public sealed class GaitDriverTests
{
    private const double Frame = 1.0 / 60;

    // Straight on, in a bend, turning on the spot and stopping, over hills of up to some 20 degrees and at uneven Frame times: a
    // foot that is down is where it was to the bit, and the leg drawn reaches it. So nothing slides, however long the leg. One leg
    // hops along, as a game's own body may have.
    [Theory]
    [InlineData(1, 6_371_000)]
    [InlineData(2, 6_371_000)]
    [InlineData(4, 6_371_000)]
    [InlineData(6, 6_371_000)]
    [InlineData(4, 1_000)]
    public void A_foot_that_is_down_never_slides(int legs, double radius)
    {
        var ground = new HillySurface(radius, height: 0.6, length: 22);
        for (var seed = 0UL; seed < 12; seed++)
        {
            var walker = Walker(Math.Max(2, legs), seed);
            var (skeleton, gait) = (walker.Skeleton, walker.Gait);
            if (legs == 1)
            {
                (skeleton, gait) = (new Skeleton(skeleton.Bones, [skeleton.Legs[0]], skeleton.Head), gait with { Phases = [0] });
            }

            var driver = new GaitDriver(skeleton, gait);
            var walk = new Walk(radius, gait.Speed);
            var last = new FootContact[legs];
            var landings = new int[legs];
            for (var frame = 0; frame < 1_800; frame++)
            {
                var seconds = Frame * (1 + (0.8 * Math.Sin(frame * 1.7)));
                driver.Advance(ground, walk.Next(frame, seconds), seconds);
                for (var i = 0; i < legs; i++)
                {
                    var foot = driver.Feet[i];
                    landings[i] += foot.HasLanded ? 1 : 0;
                    if (!foot.IsDown)
                    {
                        continue;
                    }

                    var where = $"{legs} legs, Seed {seed}, Frame {frame}, leg {i}";
                    var leg = skeleton.Legs[i];
                    var sole = driver.Pose.Place(leg.Foot, leg.Sole - skeleton.Bones[leg.Foot].Position, Quaternion.Identity).Position;
                    Assert.True((sole - foot.Position).Length() < 0.002, $"{where}: drawn {(sole - foot.Position).Length() * 1000:F1} mm from where it stands");
                    Assert.True(frame == 0 || !last[i].IsDown || last[i].Position == foot.Position, $"{where}: moved while down");
                }

                driver.Feet.CopyTo(last);
            }

            Assert.All(landings, count => Assert.InRange(count, 8, 40));
        }
    }

    // It stops with every foot near its rest place, and then nothing of it moves.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void One_that_stops_squares_up_its_feet_and_stands_still(int legs)
    {
        var ground = new HillySurface(6_371_000, height: 0, length: 20);
        var walker = Walker(legs, 3);
        var driver = new GaitDriver(walker.Skeleton, walker.Gait);
        var walk = new Walk(ground.Radius, walker.Gait.Speed);
        for (var frame = 0; frame < 330; frame++)
        {
            driver.Advance(ground, walk.Next(frame, Frame), Frame);
        }

        var stopped = walk.Next(0, 0) with { Speed = 0, TurnRate = 0 };
        for (var frame = 0; frame < 600; frame++)
        {
            driver.Advance(ground, stopped, Frame);
        }

        var before = driver.Pose.Bones.ToArray();
        for (var frame = 0; frame < 60; frame++)
        {
            driver.Advance(ground, stopped, Frame);
            Assert.All(driver.Feet.ToArray(), foot => Assert.True(foot.IsDown));
        }

        for (var i = 0; i < before.Length; i++)
        {
            Assert.True(Vector3.Distance(before[i].Position, driver.Pose.Bones[i].Position) < 1e-4f, $"bone {i} still moves");
        }

        for (var i = 0; i < legs; i++)
        {
            var leg = walker.Skeleton.Legs[i];
            Assert.True(Vector3.Distance(driver.Pose.Bones[leg.Foot].Position, walker.Skeleton.Bones[leg.Foot].Position) < 0.12f * walker.Gait.Stride, $"leg {i} stands far from its place");
        }
    }

    // Over hills, in bends, stops and turns, no joint of a stone walker opens wider than a narrow line: it stays one body.
    // And walking on the flat its trunk rises and falls by at most a twentieth of the height of its hips, as something heavy does.
    // The first three Seeds, and those whose fractures cut a trunk off at a hip, or a slab and what it lies on.
    [Theory]
    [InlineData(2)]
    [InlineData(4, 6UL, 125UL)]
    [InlineData(6, 52UL, 62UL)]
    public void A_stone_walker_holds_together_and_walks_level(int legs, params ulong[] broken)
    {
        var (hills, flat) = (new HillySurface(6_371_000, height: 0.6, length: 22), new HillySurface(6_371_000, height: 0, length: 20, above: 400));
        foreach (var seed in (ulong[])[0, 1, 2, .. broken])
        {
            var walker = Walker(legs, seed);
            HoldsTogether(walker, hills, $"{legs} legs, Seed {seed}");
            var driver = new GaitDriver(walker.Skeleton, walker.Gait);
            var walk = new Walk(flat.Radius, walker.Gait.Speed);
            var (lowest, highest) = (float.PositiveInfinity, float.NegativeInfinity);
            for (var frame = 0; frame < 240; frame++)
            {
                driver.Advance(flat, walk.Next(frame, Frame), Frame);
                var height = driver.Pose.Bones[0].Position.Y;
                Assert.True(Vector3.Transform(Vector3.UnitY, driver.Pose.Bones[0].Rotation).Y > 0.99f, $"{legs} legs, Seed {seed}, Frame {frame}: the trunk tips over on flat ground");
                (lowest, highest) = frame < 90 ? (lowest, highest) : (Math.Min(lowest, height), Math.Max(highest, height));
            }

            Assert.InRange(highest - lowest, 0.002f, 0.05f * walker.Skeleton.Bones[0].Position.Y);
        }
    }

    // Nor do the joints open with the roughest, most broken stones a Recipe allows, as blocks or as cobbles, at the briskest pace.
    // The Seeds of the cobbles are those that fell apart the widest.
    [Theory]
    [InlineData(2, 0.2f, 0UL, 1UL)]
    [InlineData(4, 0.2f, 0UL, 1UL)]
    [InlineData(6, 0.2f, 0UL, 22UL)]
    [InlineData(2, 0.7f, 62UL, 82UL)]
    [InlineData(4, 0.7f, 6UL, 55UL)]
    [InlineData(6, 0.7f, 5UL, 29UL)]
    public void A_stone_walker_holds_together_at_the_limits_of_its_stones(int legs, float roundness, params ulong[] seeds)
    {
        var look = new StoneLook(roundness, Roughness: 0.4f, Fractures: 5);
        foreach (var seed in seeds)
        {
            var recipe = StoneWalkerRecipe.From(legs, Seed.From(seed)) with { Boulders = look, Slabs = look, Pace = 0.1 };
            var walker = new StoneWalkerGenerator().Generate(recipe, new GenContext(new GenScratch(0)));
            HoldsTogether(walker, new HillySurface(6_371_000, height: 0.6, length: 22), $"{legs} legs, Seed {seed}, roundness {roundness}");
        }
    }

    private static void HoldsTogether(StoneWalker walker, HillySurface hills, string name)
    {
        var joints = new StoneJoints(walker);
        var driver = new GaitDriver(walker.Skeleton, walker.Gait);
        var walk = new Walk(hills.Radius, walker.Gait.Speed);
        for (var frame = 0; frame < 900; frame++)
        {
            driver.Advance(hills, walk.Next(frame, Frame), Frame);
            if (frame % 45 == 0)
            {
                var (gap, stone) = joints.Widest(driver.Pose);
                Assert.True(gap < 0.05f, $"{name}, Frame {frame}: stone {stone} hangs {gap * 100:F1} cm off");
            }
        }
    }

    [Fact]
    public void A_body_without_legs_is_refused()
    {
        var walker = Walker(2, 1);

        Assert.Throws<ArgumentException>("skeleton", () => new GaitDriver(new Skeleton(walker.Skeleton.Bones, []), walker.Gait with { Phases = [] }));
    }

    [Fact]
    public void Walking_allocates_nothing()
    {
        var ground = new HillySurface(6_371_000, height: 0.6, length: 22);
        var walker = Walker(6, 1);
        var driver = new GaitDriver(walker.Skeleton, walker.Gait);
        var walk = new Walk(ground.Radius, walker.Gait.Speed);
        var frame = 0;

        Allocations.AssertNone(() => driver.Advance(ground, walk.Next(frame++, Frame), Frame), runs: 1_000);
    }

    internal static StoneWalker Walker(int legs, ulong seed) =>
        new StoneWalkerGenerator().Generate(StoneWalkerRecipe.From(legs, Seed.From(seed)), new GenContext(new GenScratch(0)));

    // A path with everything in it: straight on, a bend, a stop, a turn on the spot, and on again. Speeds ease as a body's do.
    internal sealed class Walk(double radius, double speed)
    {
        private double3 _direction = Unit(new double3(0.3, 0.5, -0.8));
        private double3 _heading = new(1, 0, 0);
        private double _speed;
        private double _turn;

        public CreatureMotion Next(int frame, double seconds)
        {
            var (wanted, turn) = (frame % 900) switch
            {
                < 240 => (speed, 0.0),
                < 480 => (speed, 0.45),
                < 580 => (0, 0),
                < 740 => (0, -0.7),
                _ => (1.2 * speed, -0.2),
            };
            _speed += Math.Clamp(wanted - _speed, -seconds, seconds);
            _turn += Math.Clamp(turn - _turn, -2 * seconds, 2 * seconds);
            var left = Unit(double3.Cross(_direction, _heading));
            _heading = Unit(_heading + (left * (_turn * seconds)));
            _direction = Unit(_direction + (_heading * (_speed * seconds / radius)));
            _heading = Unit(_heading - (_direction * double3.Dot(_heading, _direction)));
            return new CreatureMotion(_direction, _heading, _speed, _turn, frame % 400 < 100 ? _direction * (radius + 1.7) + (left * 5) : null);
        }

        private static double3 Unit(double3 v) => v / v.Length();
    }
}
