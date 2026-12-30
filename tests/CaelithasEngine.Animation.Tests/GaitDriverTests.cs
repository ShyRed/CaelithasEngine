using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation.Tests;

public sealed class GaitDriverTests
{
    private const double Frame = 1.0 / 60;

    // Straight on, in a bend, turning on the spot and stopping, over hills of up to some 20 degrees and at uneven Frame times: a
    // foot that is down is where it was to the bit, and the leg drawn reaches it, each of its bones as long as at rest. So nothing
    // slides, however long the leg. One leg hops along, as a game's own body may have. An animal's hind legs have three bones, with
    // the hock behind the knee, and an insect's six do too, with the knees up in the air. A hind's feet roll over their toes, and so can those of two legs: there the
    // toe is what keeps its place, and the heel under one that lands on it.
    [Theory]
    [InlineData(1, 6_371_000)]
    [InlineData(2, 6_371_000)]
    [InlineData(4, 6_371_000)]
    [InlineData(6, 6_371_000)]
    [InlineData(4, 1_000)]
    [InlineData(4, 6_371_000, "animal")]
    [InlineData(6, 6_371_000, "insect")]
    [InlineData(4, 6_371_000, "hind")]
    [InlineData(2, 6_371_000, "stones that roll")]
    [InlineData(2, 6_371_000, "stones that land on their heels")]
    public void A_foot_that_is_down_never_slides(int legs, double radius, string body = "stones")
    {
        var ground = new HillySurface(radius, height: 0.6, length: 22);
        for (var seed = 0UL; seed < (body == "stones" ? 12UL : 1); seed++)
        {
            var walker = Walker(Math.Max(2, legs), seed);
            var (skeleton, gait) = body switch { "animal" => Animal(), "hind" => Hind(), "insect" => Insect(), _ => (walker.Skeleton, walker.Gait) };
            if (body == "stones that roll")
            {
                (skeleton, gait) = (new Skeleton(skeleton.Bones, [.. skeleton.Legs.Select(static leg => leg with { Toe = 0.25f })], skeleton.Head), gait with { Roll = 0.5f });
            }

            if (body == "stones that land on their heels")
            {
                (skeleton, gait) = Heeled(skeleton, gait);
            }

            if (legs == 1)
            {
                (skeleton, gait) = (new Skeleton(skeleton.Bones, [skeleton.Legs[0]], skeleton.Head), gait with { Phases = [0] });
            }

            var driver = new GaitDriver(skeleton, gait);
            var walk = new Walk(radius, gait.Speed);
            var last = new FootContact[legs];
            var tips = new (double3 Toe, double3 Heel)[legs];
            var landings = new int[legs];
            for (var frame = 0; frame < 1_800; frame++)
            {
                var seconds = Frame * (1 + (0.8 * Math.Sin(frame * 1.7)));
                driver.Advance(ground, walk.Next(frame, seconds), seconds);
                for (var i = 0; i < legs; i++)
                {
                    var foot = driver.Feet[i];
                    landings[i] += foot.HasLanded ? 1 : 0;
                    KeepsItsBones(skeleton, driver.Pose, i, $"{body}, Seed {seed}, Frame {frame}, leg {i}");
                    if (!foot.IsDown)
                    {
                        continue;
                    }

                    var where = $"{legs} legs, Seed {seed}, Frame {frame}, leg {i}";
                    var leg = skeleton.Legs[i];
                    var (toe, heel) = (Tip(leg.Toe), Tip(-leg.Heel));
                    var stood = frame > 0 && last[i].IsDown;
                    var off = Math.Min(Math.Abs((toe - foot.Position).Length() - leg.Toe), Math.Abs((heel - foot.Position).Length() - leg.Heel));
                    var slid = Math.Min((toe - tips[i].Toe).Length(), (heel - tips[i].Heel).Length());
                    Assert.True(off < 0.002, $"{where}: neither toe nor heel is drawn where it stands, by {off * 1000:F1} mm");
                    Assert.True(!stood || slid < 0.002, $"{where}: toe and heel slid, by {slid * 1000:F1} mm at least");
                    Assert.True(!stood || last[i].Position == foot.Position, $"{where}: moved while down");
                    tips[i] = (toe, heel);

                    double3 Tip(float ahead) => driver.Pose.Place(leg.Foot, leg.Sole + new Vector3(0, 0, ahead) - skeleton.Bones[leg.Foot].Position, Quaternion.Identity).Position;
                }

                driver.Feet.CopyTo(last);
            }

            Assert.All(landings, count => Assert.InRange(count, 8, 40));
        }
    }

    // A leg's bones are as long as at rest, joined, and turned as their joints lie; and a hock never bends the knee's way.
    private static void KeepsItsBones(Skeleton skeleton, Pose pose, int leg, string where)
    {
        var (upper, lower, foot, _, _, cannon, _, _, _) = skeleton.Legs[leg];
        ReadOnlySpan<int> chain = cannon < 0 ? [upper, lower, foot] : [upper, lower, cannon, foot];
        for (var k = 1; k < chain.Length; k++)
        {
            var (from, to) = (pose.Bones[chain[k - 1]], pose.Bones[chain[k]].Position);
            var drawn = from.Position + Vector3.Transform(skeleton.Bones[chain[k]].Position - skeleton.Bones[chain[k - 1]].Position, from.Rotation);
            Assert.True(Vector3.Distance(drawn, to) < 0.003f, $"{where}: bone {chain[k - 1]} ends {Vector3.Distance(drawn, to) * 1000:F1} mm from the next joint");
        }

        if (cannon >= 0)
        {
            var (hip, knee, hock, ankle) = (pose.Bones[upper].Position, pose.Bones[lower].Position, pose.Bones[cannon].Position, pose.Bones[foot].Position);
            Assert.True(Vector3.Dot(Vector3.Cross(knee - hip, hock - knee), Vector3.Cross(hock - knee, ankle - hock)) < 1e-5f, $"{where}: the hock bends the knee's way");
        }
    }

    // It stops with every foot near its rest place, and then nothing of it moves.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(4, "animal")]
    [InlineData(4, "hind")]
    public void One_that_stops_squares_up_its_feet_and_stands_still(int legs, string body = "stones")
    {
        var ground = new HillySurface(6_371_000, height: 0, length: 20);
        var walker = Walker(legs, 3);
        var (skeleton, gait) = body switch { "animal" => Animal(), "hind" => Hind(), _ => (walker.Skeleton, walker.Gait) };
        var driver = new GaitDriver(skeleton, gait);
        var walk = new Walk(ground.Radius, gait.Speed);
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
            var leg = skeleton.Legs[i];
            Assert.True(Vector3.Distance(driver.Pose.Bones[leg.Foot].Position, skeleton.Bones[leg.Foot].Position) < 0.12f * gait.Stride, $"leg {i} stands far from its place");
        }
    }

    // A hind's stride is longer than its legs reach from a stiff trunk with their feet flat, so its body would sink by a third of a
    // metre at every step. Feet that roll over their toes carry the ankles along, and blades that swing with the feet the shoulders:
    // with both it sinks by a few centimetres, with one of them at least twice as far.
    [Fact]
    public void Feet_that_roll_and_blades_that_swing_let_a_long_stride_leave_the_body_up()
    {
        var ground = new HillySurface(6_371_000, height: 0, length: 20);
        var (hind, stride) = Hind();
        var stiff = new Skeleton(hind.Bones, [.. hind.Legs.Select(static leg => leg with { Blade = 0 })], hind.Head);
        var (neither, flat) = Sinks(stiff, stride with { Roll = 0 });
        var (rolls, _) = Sinks(stiff, stride);
        var (swings, _) = Sinks(hind, stride with { Roll = 0 });
        var (both, up) = Sinks(hind, stride);
        TestContext.Current.TestOutputHelper?.WriteLine($"sinks by {neither * 100:F1} cm stiff and flat, {rolls * 100:F1} rolling, {swings * 100:F1} with blades, {both * 100:F1} with both; soles rise by {flat * 100:F1} and {up * 100:F1} cm");
        Assert.InRange(both, 0, 0.06f);
        Assert.InRange(Math.Min(rolls, swings), 2 * both, neither);
        Assert.InRange(flat, 0, 0.001f);
        Assert.InRange(up, 0.01f, 0.05f);

        // How far below its height at rest the body comes once it has walked for two strides, and how high the middle of a sole that is down.
        (float Sunk, float Up) Sinks(Skeleton skeleton, Gait gait)
        {
            var driver = new GaitDriver(skeleton, gait);
            var walk = new Walk(ground.Radius, gait.Speed);
            var (lowest, highest) = (float.PositiveInfinity, 0f);
            for (var frame = 0; frame < 239; frame++)
            {
                driver.Advance(ground, walk.Next(frame, Frame), Frame);
                lowest = frame < 150 ? lowest : Math.Min(lowest, driver.Pose.Bones[0].Position.Y);
                for (var i = 0; i < 4 && frame >= 150; i++)
                {
                    var leg = skeleton.Legs[i];
                    var under = driver.Pose.Place(leg.Foot, leg.Sole - skeleton.Bones[leg.Foot].Position, Quaternion.Identity).Position;
                    highest = driver.Feet[i].IsDown ? Math.Max(highest, (float)(under.Length() - driver.Feet[i].Position.Length())) : highest;
                }
            }

            return (skeleton.Bones[0].Position.Y - lowest, highest);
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

    // In a steady walk each foot lifts once a stride and stands as long as the gait says. No more of them are ever in the air at once
    // than the gait has there, also when it stops, at once or slowly, wherever in its stride. And one that sets off again doesn't fall
    // into its first steps: a stone walker's trunk comes down by less than a twentieth of the height of its hips.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(4, "animal")]
    [InlineData(4, "hind")]
    public void Feet_lift_once_a_stride_and_stand_as_long_as_the_gait_says(int legs, string body = "stones")
    {
        var ground = new HillySurface(6_371_000, height: 0, length: 20);
        var walker = Walker(legs, 1);
        var (skeleton, gait) = body switch { "animal" => Animal(), "hind" => Hind(), _ => (walker.Skeleton, walker.Gait) };
        var most = Enumerable.Range(0, 100).Max(at => gait.Phases.Count(phase => ((at / 100.0) + 1 - phase) % 1 > gait.Duty));
        var stride = gait.Stride / (gait.Speed * Frame);
        for (var stop = 0; stop < 16; stop++)
        {
            var driver = new GaitDriver(skeleton, gait);
            var (at, speed, stands, lowest, again) = (0.0, 0.0, 0, 9f, 900 + (int)(stop / 2 * stride / 8));
            var brake = stop % 2 == 0 ? gait.Speed : Frame;
            var lifts = new List<int>[legs];
            for (var frame = 0; frame < again + 330; frame++)
            {
                var wasDown = driver.Feet.ToArray().Select(static foot => foot.IsDown).ToArray();
                speed += Math.Clamp((frame < again || frame >= again + 200 ? gait.Speed : 0) - speed, -brake, Frame);
                at += speed * Frame / ground.Radius;
                var (sin, cos) = Math.SinCos(at);
                driver.Advance(ground, new CreatureMotion(new double3(cos, sin, 0), new double3(-sin, cos, 0), speed, 0, null), Frame);
                for (var i = 0; i < legs && frame is >= 300 and < 900; i++)
                {
                    stands += driver.Feet[i].IsDown ? 1 : 0;
                    if (wasDown[i] && !driver.Feet[i].IsDown)
                    {
                        (lifts[i] ??= []).Add(frame);
                    }
                }

                Assert.True(driver.Feet.ToArray().Count(static foot => !foot.IsDown) <= most, $"stop {stop}, Frame {frame - again} from it: more than {most} feet in the air");
                lowest = frame < again + 200 ? lowest : Math.Min(lowest, driver.Pose.Bones[0].Position.Y);
            }

            Assert.All(lifts, foot => Assert.InRange((foot[^1] - foot[0]) / (foot.Count - 1) / stride, 0.97, 1.03));
            Assert.InRange(stands / (600.0 * legs), gait.Duty - 0.03, gait.Duty + 0.03);
            Assert.True(body != "stones" || skeleton.Bones[0].Position.Y - lowest < 0.05f * skeleton.Bones[0].Position.Y, $"stop {stop}: its trunk falls by {(skeleton.Bones[0].Position.Y - lowest) * 100:F1} cm as it sets off");
        }
    }

    [Fact]
    public void A_body_without_legs_or_with_one_that_folds_up_is_refused()
    {
        var walker = Walker(2, 1);

        Assert.Throws<ArgumentException>("skeleton", () => new GaitDriver(new Skeleton(walker.Skeleton.Bones, []), walker.Gait with { Phases = [] }));

        // Nor is one whose hock bends the knee's way.
        var (bones, legs) = (ImmutableArray.CreateBuilder<Bone>(), ImmutableArray.CreateBuilder<Leg>());
        bones.Add(new Bone(-1, new Vector3(0, 1, 0)));
        AddLeg(bones, legs, [new(0, 0.9f, 0), new(0, 0.6f, 0.1f), new(0, 0.3f, 0.1f), new(0, 0.05f, 0)], Vector3.Zero, Vector3.UnitZ);
        Assert.Throws<ArgumentException>("skeleton", () => new GaitDriver(new Skeleton(bones.ToImmutable(), legs.ToImmutable()), walker.Gait with { Phases = [0] }));
    }

    [Fact]
    public void Walking_allocates_nothing()
    {
        var ground = new HillySurface(6_371_000, height: 0.6, length: 22);
        var walker = Walker(6, 1);
        var (skeleton, gait) = Animal();
        var (stones, animal) = (new GaitDriver(walker.Skeleton, walker.Gait), new GaitDriver(skeleton, gait));
        var walk = new Walk(ground.Radius, walker.Gait.Speed);
        var frame = 0;

        Allocations.AssertNone(() =>
        {
            var motion = walk.Next(frame++, Frame);
            stones.Advance(ground, motion, Frame);
            animal.Advance(ground, motion, Frame);
        }, runs: 1_000);
    }

    // About a deer: 0.9 m at the hips, elbows and hocks behind, knees ahead.
    private static (Skeleton Skeleton, Gait Gait) Animal()
    {
        var bones = ImmutableArray.CreateBuilder<Bone>();
        var legs = ImmutableArray.CreateBuilder<Leg>();
        bones.Add(new Bone(-1, new Vector3(0, 0.95f, 0)));
        foreach (var side in (float[])[0.1f, -0.1f])
        {
            AddLeg(bones, legs, [new(side, 0.9f, -0.42f), new(side, 0.66f, -0.27f), new(side, 0.42f, -0.5f), new(side, 0.1f, -0.44f)], new Vector3(side, 0, -0.42f), Vector3.UnitZ);
            AddLeg(bones, legs, [new(side, 0.85f, 0.42f), new(side, 0.63f, 0.28f), new(side, 0.33f, 0.36f), new(side, 0.08f, 0.34f)], new Vector3(side, 0, 0.36f), -Vector3.UnitZ);
        }

        return (new Skeleton(bones.ToImmutable(), legs.ToImmutable()), new Gait { Phases = [0, 0.25f, 0.5f, 0.75f], Duty = 0.65f, Stride = 0.9f, Speed = 0.8f, Lift = 0.08f, Bob = 0.01f, Sway = 0.01f });
    }

    // The legs of a stone walker with a person's feet and stride: they land on their heels and roll over their toes.
    private static (Skeleton Skeleton, Gait Gait) Heeled(Skeleton skeleton, Gait gait) => (
        new Skeleton(skeleton.Bones, [.. skeleton.Legs.Select(static leg => leg with { Toe = 0.25f, Heel = 0.12f })], skeleton.Head), gait with { Roll = 0.5f, Strike = 0.35f });

    // A person's stride is half as long again as their legs. The leg behind reaches it over its toe, and the one ahead on its heel: a
    // body whose feet do both goes up and down by a fifth less at least than one whose feet only roll.
    [Fact]
    public void Feet_that_land_on_their_heels_keep_a_long_stride_level()
    {
        var ground = new HillySurface(6_371_000, height: 0, length: 20);
        var walker = Walker(2, 1);
        var (skeleton, gait) = Heeled(walker.Skeleton, walker.Gait with { Stride = 2.4f, Speed = 1.8f, Bob = 0 });
        var (rolls, lands) = (Goes(gait with { Strike = 0 }), Goes(gait));
        TestContext.Current.TestOutputHelper?.WriteLine($"up and down by {rolls * 1000:F0} mm rolling, {lands * 1000:F0} mm on its heels too");
        Assert.InRange(lands, 0, 0.8f * rolls);

        float Goes(Gait gait)
        {
            var driver = new GaitDriver(skeleton, gait);
            var walk = new Walk(ground.Radius, gait.Speed);
            var (low, high) = (float.PositiveInfinity, float.NegativeInfinity);
            for (var frame = 0; frame < 239; frame++)
            {
                driver.Advance(ground, walk.Next(frame, Frame), Frame);
                (low, high) = frame < 120 ? (low, high) : (Math.Min(low, driver.Pose.Bones[0].Position.Y), Math.Max(high, driver.Pose.Bones[0].Position.Y));
            }

            return high - low;
        }
    }

    // A red deer hind, 1.05 m at the shoulder: joints off a drawing and photographs, stride and speed after Froude's number, the order
    // of the feet as measured for a white-tailed hind. Her shoulder blades swing with the forelegs.
    private static (Skeleton Skeleton, Gait Gait) Hind()
    {
        const float Tall = 1.05f;
        var bones = ImmutableArray.CreateBuilder<Bone>();
        var legs = ImmutableArray.CreateBuilder<Leg>();
        bones.Add(new Bone(-1, new Vector3(0, 0.8f, 0) * Tall));
        foreach (var side in (float[])[0.075f, -0.075f])
        {
            Add(0, [new(side, 0.80f, -0.46f), new(side, 0.57f, -0.29f), new(side, 0.39f, -0.55f), new(side, 0.11f, -0.49f)], new(side, 0, -0.455f), Vector3.UnitZ);
            var blade = bones.Count;
            bones.Add(new Bone(0, new Vector3(side, 0.95f, 0.34f) * Tall));
            Add(blade, [new(side, 0.70f, 0.50f), new(side, 0.59f, 0.33f), new(side, 0.34f, 0.36f), new(side, 0.11f, 0.35f)], new(side, 0, 0.385f), -Vector3.UnitZ, swing: 0.35f);
        }

        return (new Skeleton(bones.ToImmutable(), legs.ToImmutable()), new Gait
        {
            Phases = [0, 0.31f, 0.5f, 0.81f], Duty = 0.68f, Stride = 1.31f, Speed = 1.16f, Lift = 0.09f, Bob = 0.01f, Sway = 0.01f, Roll = 0.7f,
        });

        void Add(int on, ReadOnlySpan<Vector3> joints, Vector3 sole, Vector3 pole, float swing = 0)
        {
            var first = bones.Count;
            for (var i = 0; i < joints.Length; i++)
            {
                bones.Add(new Bone(i == 0 ? on : first + i - 1, joints[i] * Tall));
            }

            legs.Add(new Leg(first, first + 1, first + 3, sole * Tall, pole, first + 2, Toe: 0.04f * Tall, Blade: swing));
        }
    }

    private static (Skeleton Skeleton, Gait Gait) Insect()
    {
        var bones = ImmutableArray.CreateBuilder<Bone>();
        var legs = ImmutableArray.CreateBuilder<Leg>();
        bones.Add(new Bone(-1, new Vector3(0, 0.5f, 0)));
        foreach (var side in (float[])[1, -1])
        {
            foreach (var along in (float[])[0.45f, 0, -0.45f])
            {
                AddLeg(bones, legs, [new(side * 0.15f, 0.5f, along), new(side * 0.45f, 0.8f, along), new(side * 0.75f, 0.2f, along), new(side * 0.85f, 0.05f, along)], new Vector3(side * 0.88f, 0, along), Vector3.UnitY);
            }
        }

        return (new Skeleton(bones.ToImmutable(), legs.ToImmutable()), new Gait { Phases = [0, 0.5f, 0, 0.5f, 0, 0.5f], Duty = 0.6f, Stride = 0.6f, Speed = 0.45f, Lift = 0.1f, Bob = 0.01f, Sway = 0.01f });
    }

    private static void AddLeg(ImmutableArray<Bone>.Builder bones, ImmutableArray<Leg>.Builder legs, ReadOnlySpan<Vector3> joints, Vector3 sole, Vector3 pole)
    {
        var first = bones.Count;
        for (var i = 0; i < joints.Length; i++)
        {
            bones.Add(new Bone(i == 0 ? 0 : first + i - 1, joints[i]));
        }

        legs.Add(new Leg(first, first + 1, first + 3, sole, pole, first + 2));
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
