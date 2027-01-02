using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Tests.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation.Tests;

public sealed class GaitDriverTests
{
    private const double Frame = 1.0 / 60;

    // Straight on, in a bend, turning on the spot and stopping, over hills of up to some 20 degrees and at uneven Frame times: a
    // foot that is down is where it was to the bit, and the leg drawn reaches it, each of its bones as long as at rest. So nothing
    // slides, however long the leg. One leg hops along, as a game's own body may have. A horse's hoof stands by itself, whatever the pastern on it does. An animal's hind legs have three bones, with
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
    [InlineData(4, 6_371_000, "barrel")]
    [InlineData(4, 6_371_000, "horse")]
    [InlineData(4, 6_371_000, "donkey")]
    [InlineData(2, 6_371_000, "stones that roll")]
    [InlineData(2, 6_371_000, "stones that land on their heels")]
    public void A_foot_that_is_down_never_slides(int legs, double radius, string body = "stones")
    {
        var ground = new HillySurface(radius, height: 0.6, length: 22);
        for (var seed = 0UL; seed < (body == "stones" ? 12UL : 1); seed++)
        {
            var walker = Walker(Math.Max(2, legs), seed);
            var (skeleton, gait) = body switch { "animal" => Animal(), "hind" => Hind(), "barrel" => Planned(TestAnimals.Barrel, 0.7f), "horse" => Horse(), "donkey" => Planned(TestAnimals.Donkey, 1.1f), "insect" => Insect(), _ => (walker.Skeleton, walker.Gait) };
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

                    double3 Tip(float ahead) => driver.Pose.Place(Bears(leg), leg.Sole + new Vector3(0, 0, ahead) - skeleton.Bones[Bears(leg)].Position, Quaternion.Identity).Position;
                }

                driver.Feet.CopyTo(last);
            }

            Assert.All(landings, count => Assert.InRange(count, 8, 40));
        }
    }

    // A leg's bones are as long as at rest, joined, and turned as their joints lie; and a hock never bends the knee's way.
    private static void KeepsItsBones(Skeleton skeleton, Pose pose, int leg, string where)
    {
        var (upper, lower, foot, _, _, cannon, _, _, _, _) = skeleton.Legs[leg];
        var hoof = skeleton.Legs[leg].Hoof;
        ReadOnlySpan<int> chain = cannon < 0 ? [upper, lower, foot] : hoof < 0 ? [upper, lower, cannon, foot] : [upper, lower, cannon, foot, hoof];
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
    [InlineData(4, "horse")]
    public void One_that_stops_squares_up_its_feet_and_stands_still(int legs, string body = "stones")
    {
        var ground = new HillySurface(6_371_000, height: 0, length: 20);
        var walker = Walker(legs, 3);
        var (skeleton, gait) = body switch { "animal" => Animal(), "hind" => Hind(), "horse" => Horse(), _ => (walker.Skeleton, walker.Gait) };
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

        // On ice it glides on as it stands: no foot steps, and all go along.
        var (slides, stood) = (stopped.Heading * 3.0, driver.Feet.ToArray());
        for (var frame = 0; frame < 120; frame++)
        {
            var direction = (stopped.Direction * ground.Radius) + (slides * ((frame + 1) * Frame));
            driver.Advance(ground, stopped with { Direction = direction * (1 / direction.Length()), Slides = slides }, Frame);
            Assert.All(driver.Feet.ToArray(), foot => Assert.True(foot.IsDown));
        }

        for (var i = 0; i < legs; i++)
        {
            Assert.Equal(120 * 3.0 * Frame, (driver.Feet[i].Position - stood[i].Position).Length(), 1e-3);
        }

        for (var i = 0; i < before.Length; i++)
        {
            Assert.True(Vector3.Distance(before[i].Position, driver.Pose.Bones[i].Position) < 0.01f * gait.Stride, $"bone {i} stays behind by {Vector3.Distance(before[i].Position, driver.Pose.Bones[i].Position):F4} m");
        }
    }

    // From standing to its fastest and back, and for some seconds at speeds that waver around where one gait takes over from the other, as a player can hold a stick there: a trot of a hind, a
    // run on two legs and a faster gait on six. A foot that is down stays where it is, no more are in the air than either gait has, and nothing of the body jumps. With moments in
    // the air it is highest there. Some seconds after it stopped all its feet are down. In a trot the feet across from each other land together, and back in the walk they land in the walk's own order again.
    [Theory]
    [InlineData("hind")]
    [InlineData("horse")]
    [InlineData("two legs")]
    [InlineData("six legs")]
    public void One_goes_over_from_gait_to_gait_without_a_jerk(string body)
    {
        var ground = new HillySurface(6_371_000, height: 0, length: 20);
        var (skeleton, walk, run, inTheAir) = Runner(body);
        var driver = new GaitDriver(skeleton, walk, run);
        var legs = skeleton.Legs.Length;
        var (direction, heading) = (new double3(1, 0, 0), new double3(0, 1, 0));
        var (last, before, landed) = (new FootContact[legs], new BoneTransform[skeleton.Bones.Length], new double[legs]);
        var (turn, evenTurn, most, up) = (0f, 0f, 0, 0f);

        // How fast the body goes up or down and how suddenly that changes, a Frame, and when: in the steady run and at any other time.
        var (steady, going) = ((Step: 0f, Jerk: 0f), (Step: 0f, Jerk: 0f, At: 0.0));
        var (high, low) = (new List<float>(), new List<float>());
        var (inWalk, inRun) = (new List<double>(), new List<double>());
        var seconds = 0.0;
        for (var frame = 0; frame < 60 * 48; frame++, seconds += Frame)
        {
            var speed = seconds switch
            {
                < 3 => walk.Speed * seconds / 3,
                < 8 => walk.Speed,
                < 12 => walk.Speed + ((run.Speed - walk.Speed) * (seconds - 8) / 4),
                < 20 => run.Speed,
                < 24 => run.Speed + ((walk.Until - run.Speed) * (seconds - 20) / 4),
                < 32 => walk.Until * (1 + (0.15 * Math.Sin((seconds - 24) * 2.1))),
                < 34 => walk.Until + ((walk.Speed - walk.Until) * (seconds - 32) / 2),
                < 39 => walk.Speed,
                < 40 => walk.Speed * (40 - seconds),
                _ => 0,
            };
            var angle = speed * Frame / ground.Radius;
            (direction, heading) = ((direction * Math.Cos(angle)) + (heading * Math.Sin(angle)), (heading * Math.Cos(angle)) - (direction * Math.Sin(angle)));
            driver.Advance(ground, new CreatureMotion(direction, heading, speed), Frame);
            var air = 0;
            for (var i = 0; i < legs; i++)
            {
                var foot = driver.Feet[i];
                air += foot.IsDown ? 0 : 1;
                Assert.True(frame == 0 || !foot.IsDown || !last[i].IsDown || foot.Position == last[i].Position, $"leg {i} slid at {seconds:F2} s");
                KeepsItsBones(skeleton, driver.Pose, i, $"{body} at {seconds:F2} s, leg {i}");
                landed[i] = foot.HasLanded ? seconds : landed[i];
            }

            // How long after the first leg the second one lands, as a share of the stride.
            if (driver.Feet[1].HasLanded || driver.Feet[legs / 2].HasLanded)
            {
                var other = legs == 2 ? 1 : 2;
                if (driver.Feet[other].HasLanded && seconds is (> 5 and < 8) or (> 36 and < 39) or (> 14 and < 20))
                {
                    (seconds is > 14 and < 20 ? inRun : inWalk).Add((seconds - landed[0]) * speed / (seconds is > 14 and < 20 ? run : walk).Stride);
                }
            }

            var bones = driver.Pose.Bones;
            if (frame > 0)
            {
                var (now, was) = (bones[0].Position.Y - before[0].Position.Y, up);
                up = now;
                if (seconds is > 14 and < 20)
                {
                    steady = (Math.Max(steady.Step, Math.Abs(now)), Math.Max(steady.Jerk, Math.Abs(now - was)));
                }
                else
                {
                    going = Math.Abs(now - was) > going.Jerk ? (Math.Max(going.Step, Math.Abs(now)), Math.Abs(now - was), seconds) : (Math.Max(going.Step, Math.Abs(now)), going.Jerk, going.At);
                }

                var turned = Enumerable.Range(0, bones.Length).Max(i => Angle(driver.Pose.Bones[i].Rotation, before[i].Rotation));
                (turn, evenTurn) = seconds is (> 5 and < 8) or (> 14 and < 20) ? (turn, Math.Max(evenTurn, turned)) : (Math.Max(turn, turned), evenTurn);
            }

            if (seconds is > 14 and < 20)
            {
                (air == legs ? high : low).Add(bones[0].Position.Y);
            }

            most = Math.Max(most, air);
            bones.CopyTo(before);
            driver.Feet.CopyTo(last);
        }

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{body}: most in the air {most}, body {steady.Step * 1000:F1} mm a Frame in the run and {going.Step * 1000:F1} else, changing by {steady.Jerk * 1000:F1} and {going.Jerk * 1000:F1} at {going.At:F1} s, a bone {evenTurn:F2} and {turn:F2} rad, in the air {(high.Count == 0 ? 0 : high.Average() - low.Average()) * 1000:F0} mm higher, off the ground {(double)high.Count / (high.Count + low.Count):P0}, second lands {inWalk.DefaultIfEmpty().Average():F2} in the walk and {inRun.DefaultIfEmpty().Average():F2} in the run");
        Assert.True(most <= inTheAir, $"{most} feet were in the air at once.");
        Assert.InRange(going.Step, 0, 1.25f * steady.Step);
        Assert.InRange(going.Jerk, 0, 1.25f * steady.Jerk);
        Assert.InRange(Math.Max(turn, evenTurn), 0, 0.35f);
        Assert.True(high.Count > 0 && high.Average() > low.Average(), "It isn't highest in the air.");
        if (body == "hind")
        {
            // Her folding knee turns no faster than in her own steady gaits. The others walk well above their own pace before they go over, and their legs turn faster there.
            Assert.InRange(turn, 0, 1.25f * evenTurn);
            Assert.InRange(inWalk.Average(), 0.28, 0.34);
            Assert.InRange(inRun.Average(), 0.47, 0.53);
        }

        Assert.All(driver.Feet.ToArray(), static foot => Assert.True(foot.IsDown));
    }

    private static float Angle(Quaternion a, Quaternion b) => 2 * MathF.Acos(Math.Min(1, MathF.Abs(Quaternion.Dot(a, b))));

    // A body with a walk and something faster, and how many of its feet may be in the air.
    private static (Skeleton Skeleton, Gait Walk, Gait Run, int InTheAir) Runner(string body)
    {
        switch (body)
        {
            case "hind":
                var hind = new AnimalGenerator().Generate(AnimalRecipe.From(AnimalPlan.RedDeerHind, 1.05f, Seed.From(5)), new GenContext(new GenScratch(0)));
                return (hind.Skeleton, hind.Gait, hind.Faster[0], 4);
            case "horse":
                var horse = new AnimalGenerator().Generate(AnimalRecipe.From(AnimalPlan.BlackForestHorse, 1.5f, Seed.From(5)), new GenContext(new GenScratch(0)));
                return (horse.Skeleton, horse.Gait, horse.Faster[0], 4);
            case "two legs":
                // A person's numbers (docs/research/human-movement-and-dress.md) on a body of stone.
                var two = Walker(2, 3);
                var (hips, slow) = (two.Skeleton.Bones[two.Skeleton.Legs[0].Upper].Position.Y, two.Gait);
                return (two.Skeleton, slow with { Until = 1.6f * slow.Speed, Longest = 1.1 }, slow with { Duty = 0.36f, Stride = 1.7f * slow.Stride, Speed = 2.4f * slow.Speed, Bob = 0.06f * hips, Sway = 0 }, 2);
            default:
                var six = Walker(6, 3);
                return (six.Skeleton, six.Gait with { Until = 1.6f * six.Gait.Speed }, six.Gait with { Phases = [0, 0.5f, 0.5f, 0, 0, 0.5f], Duty = 0.45f, Speed = 2 * six.Gait.Speed, Bob = 0.03f }, 6);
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
    [InlineData(4, "barrel")]
    [InlineData(4, "horse")]
    [InlineData(4, "canter")]
    public void Feet_lift_once_a_stride_and_stand_as_long_as_the_gait_says(int legs, string body = "stones")
    {
        var ground = new HillySurface(6_371_000, height: 0, length: 20);
        var walker = Walker(legs, 1);
        var (skeleton, gait) = body switch { "animal" => Animal(), "hind" => Hind(), "barrel" => Planned(TestAnimals.Barrel, 0.7f), "horse" => Horse(), "canter" => Horse(canters: true), _ => (walker.Skeleton, walker.Gait) };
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

            // A canter's stride is some 30 Frames, and a foot lifts and lands with one.
            var near = Math.Max(0.03, 1.5 / stride);
            Assert.InRange(stands / (600.0 * legs), gait.Duty - near, gait.Duty + near);
            Assert.True(body != "stones" || skeleton.Bones[0].Position.Y - lowest < 0.05f * skeleton.Bones[0].Position.Y, $"stop {stop}: its trunk falls by {(skeleton.Bones[0].Position.Y - lowest) * 100:F1} cm as it sets off");
        }
    }

    // Two people of unlike build walk at their own pace on the level and down a slope of 8 degrees. In the middle of its stand the knee of the leg that carries them is nearly straight, the
    // hips are highest there and lowest while both feet are down, by a few centimetres and without a jerk, and on the slope they hang hardly any lower. The toes stay on the feet all the time.
    [Theory]
    [InlineData(1.55f, 0f)]
    [InlineData(1.85f, 1f)]
    public void A_person_goes_over_a_nearly_straight_leg(float height, float build)
    {
        var person = new HumanGenerator().Generate(HumanRecipe.From(height, Seed.From(3)) with { Male = build, Muscle = build, Weight = build }, new GenContext(new GenScratch(64 << 20)));
        var (level, slope) = (Walks(0), Walks(-8));
        TestContext.Current.TestOutputHelper?.WriteLine($"{height} m: knee {level.Knee:F0} degrees, hips up by {level.Rise * 100:F1} cm, changing by {level.Jerk * 1000:F1} mm a Frame; downhill {slope.Knee:F0}, {slope.Rise * 100:F1}, {slope.Jerk * 1000:F1}, and {(level.Lowest - slope.Lowest) * 100:F1} cm lower");
        foreach (var walk in (ReadOnlySpan<(float Knee, float Rise, float Lowest, float Jerk)>)[level, slope])
        {
            Assert.InRange(walk.Knee, 0, 22);
            Assert.InRange(walk.Rise / height, 0.01f, 0.04f);
            Assert.InRange(walk.Jerk, 0, 0.006f);
        }

        Assert.InRange((level.Lowest - slope.Lowest) / height, -0.03f, 0.03f);
        // The most a knee bends from 0.2 to 0.35 of a stride after its foot has landed, how much higher the hips are then than with both feet down, and how low they get.
        (float Knee, float Rise, float Lowest, float Jerk) Walks(double degrees)
        {
            var (ground, driver) = (new Slope(degrees), new GaitDriver(person.Skeleton, person.Gait));
            var (landed, knee, lowest, jerk) = (0, 0f, float.PositiveInfinity, 0f);
            var (carried, shared, before, went) = (new List<float>(), new List<float>(), 0f, 0f);
            for (var frame = 0; frame < 1200; frame++)
            {
                var angle = frame * Frame * person.Gait.Speed / ground.Radius;
                driver.Advance(ground, new CreatureMotion(new double3(0, Math.Cos(angle), Math.Sin(angle)), new double3(0, -Math.Sin(angle), Math.Cos(angle)), person.Gait.Speed), Frame);
                landed = driver.Feet[0].HasLanded ? frame : landed;
                var leg = person.Skeleton.Legs[0];
                var bones = driver.Pose.Bones;
                var hips = (float)(driver.Pose.Origin.Length() - ground.Radius - (angle * ground.Radius * Math.Tan(degrees * Math.PI / 180))) + bones[0].Position.Y;
                var toes = person.Names.IndexOf(HumanoidBones.LeftToes);
                Assert.Equal(Vector3.Distance(person.Skeleton.Bones[leg.Foot].Position, person.Skeleton.Bones[toes].Position), Vector3.Distance(bones[leg.Foot].Position, bones[toes].Position), 1e-4f);
                if (frame > 400)
                {
                    var part = (frame - landed) * Frame * person.Gait.Speed / person.Gait.Stride;
                    if (part is > 0.2 and < 0.35)
                    {
                        var (thigh, shank) = (bones[leg.Lower].Position - bones[leg.Upper].Position, bones[leg.Foot].Position - bones[leg.Lower].Position);
                        knee = MathF.Max(knee, MathF.Acos(Vector3.Dot(thigh, shank) / (thigh.Length() * shank.Length())) * 180 / MathF.PI);
                        carried.Add(hips);
                    }

                    if (driver.Feet[0].IsDown && driver.Feet[1].IsDown)
                    {
                        shared.Add(hips);
                    }

                    (lowest, jerk) = (MathF.Min(lowest, hips), MathF.Max(jerk, MathF.Abs(hips - before - went)));
                }

                (before, went) = (hips, hips - before);
            }

            return (knee, carried.Max() - shared.Min(), lowest, jerk);
        }
    }

    // Ground that rises or falls evenly along +Z.
    private sealed class Slope(double degrees) : ISurface
    {
        public double Radius => 6_371_000;

        public bool IsForLookingOnly => false;

        public HeightRange Bounds(NodeId node) => new(-100, 100);

        public SurfaceEstimate Estimate(NodeId node) => new(0, 0.3f, 0);

        public void Build(NodeId node, SurfaceChunk chunk) => throw new NotSupportedException();

        public SurfaceSample Sample(double3 direction)
        {
            var (tan, along) = (Math.Tan(degrees * Math.PI / 180), Math.Atan2(direction.Z, direction.Y));
            var normal = new double3(0, Math.Cos(along) + (Math.Sin(along) * tan), Math.Sin(along) - (Math.Cos(along) * tan));
            return new SurfaceSample(along * Radius * tan, normal / normal.Length());
        }
    }

    [Fact]
    public void A_body_without_legs_or_with_one_that_folds_up_is_refused_and_so_are_gaits_out_of_order()
    {
        var walker = Walker(2, 1);

        Assert.Throws<ArgumentException>("skeleton", () => new GaitDriver(new Skeleton(walker.Skeleton.Bones, []), walker.Gait with { Phases = [] }));

        // Nor is one whose hock bends the knee's way.
        var (bones, legs) = (ImmutableArray.CreateBuilder<Bone>(), ImmutableArray.CreateBuilder<Leg>());
        bones.Add(new Bone(-1, new Vector3(0, 1, 0)));
        AddLeg(bones, legs, [new(0, 0.9f, 0), new(0, 0.6f, 0.1f), new(0, 0.3f, 0.1f), new(0, 0.05f, 0)], Vector3.Zero, Vector3.UnitZ);
        Assert.Throws<ArgumentException>("skeleton", () => new GaitDriver(new Skeleton(bones.ToImmutable(), legs.ToImmutable()), walker.Gait with { Phases = [0] }));

        // Nor gaits in the wrong order, or one that goes back no slower than the one before it gives over.
        Assert.Throws<ArgumentException>("gaits", () => new GaitDriver(walker.Skeleton, walker.Gait, walker.Gait));
        Assert.Throws<ArgumentException>("gaits", () => new GaitDriver(walker.Skeleton, walker.Gait with { Until = 2 }, walker.Gait with { Least = 2 }));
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

    // Animals from a body plan: a red deer hind, 1.05 m at the shoulder, whose shoulder blades swing with her forelegs, and a barrel on
    // short legs, with three bones behind and two ahead.
    private static (Skeleton Skeleton, Gait Gait) Planned(AnimalPlan plan, float height)
    {
        var animal = new AnimalGenerator().Generate(AnimalRecipe.From(plan, height, Seed.From(1)) with { Variety = 0, GirthVariety = 0 }, new GenContext(new GenScratch(0)));
        return (animal.Skeleton, animal.Gait);
    }

    // The bone that bears a leg's sole.
    private static int Bears(Leg leg) => leg.Hoof < 0 ? leg.Foot : leg.Hoof;

    private static (Skeleton Skeleton, Gait Gait) Horse(bool canters = false)
    {
        var horse = new AnimalGenerator().Generate(AnimalRecipe.From(AnimalPlan.BlackForestHorse, 1.5f, Seed.From(1)) with { Variety = 0, GirthVariety = 0 }, new GenContext(new GenScratch(0)));
        return (horse.Skeleton, canters ? horse.Faster[1] : horse.Gait);
    }

    // A horse walks on the level and up a slope of 12 degrees: in the middle of its stand a hoof lies flat on the ground, sloping as that does, while the fetlock over it goes down, by more than half a centimetre and less than three, and in the air the hoof is tucked under the
    // pastern. On the slope withers and croup stay as high over the ground as on the level, though the first of the trunk's three bones is the pelvis.
    [Fact]
    public void A_hoof_lies_flat_under_a_fetlock_that_gives()
    {
        var (skeleton, gait) = Horse();
        var (level, slope) = (Walks(0), Walks(12));
        TestContext.Current.TestOutputHelper?.WriteLine($"fetlocks sink by {level.Sinks * 100:F1} cm over a hoof that is {level.Flat:F1} degrees off the ground, {slope.Flat:F1} on the slope, hooves tuck by {level.Tucks:F0} degrees; the body sinks by {level.Body * 100:F1} cm; chest over pelvis {level.Chest * 100:F1} cm on the level and {slope.Chest * 100:F1} on the slope");
        Assert.InRange(level.Sinks, 0.005f, 0.03f);
        Assert.InRange(MathF.Max(level.Flat, slope.Flat), 0, 1);
        Assert.InRange(level.Tucks, 25, 60);
        Assert.InRange(level.Body, 0, 0.06f);
        Assert.InRange(slope.Chest - level.Chest, -0.03f, 0.03f);

        // Chest: how much higher over the ground under it the chest's joint is than the pelvis' over its own, on average.
        (float Sinks, float Flat, float Tucks, float Body, float Chest) Walks(double degrees)
        {
            var (ground, driver) = (new Slope(degrees), new GaitDriver(skeleton, gait));
            var (sinks, flat, tucks, body, chest, count) = (0f, 0f, 0f, 0f, 0f, 0);
            for (var frame = 0; frame < 600; frame++)
            {
                var angle = frame * Frame * gait.Speed / ground.Radius;
                driver.Advance(ground, new CreatureMotion(new double3(0, Math.Cos(angle), Math.Sin(angle)), new double3(0, -Math.Sin(angle), Math.Cos(angle)), gait.Speed), Frame);
                if (frame < 240)
                {
                    continue;
                }

                var bones = driver.Pose.Bones;
                foreach (var leg in skeleton.Legs)
                {
                    var (foot, hoof) = (bones[leg.Foot], bones[leg.Hoof]);
                    var (height, ahead) = (foot.Position.Y - hoof.Position.Y, hoof.Position.Z - skeleton.Bones[leg.Hoof].Position.Z);
                    var turn = Vector3.Transform(Vector3.UnitZ, hoof.Rotation);
                    if (driver.Feet[skeleton.Legs.IndexOf(leg)].IsDown && MathF.Abs(ahead) < 0.05f)
                    {
                        sinks = degrees != 0 ? 0 : MathF.Max(sinks, skeleton.Bones[leg.Foot].Position.Y - skeleton.Bones[leg.Hoof].Position.Y - height);
                        flat = MathF.Max(flat, MathF.Abs((MathF.Asin(turn.Y) * 180 / MathF.PI) - (float)degrees));
                    }

                    tucks = driver.Feet[skeleton.Legs.IndexOf(leg)].IsDown ? tucks : MathF.Max(tucks, Angle(foot.Rotation, hoof.Rotation) * 180 / MathF.PI);
                }

                var last = skeleton.Bones[skeleton.Bones[skeleton.Legs[2].Upper].Parent].Parent;
                body = MathF.Max(body, skeleton.Bones[0].Position.Y - bones[0].Position.Y);
                chest += Over(last) - Over(0);
                count++;

                float Over(int bone) => (float)(driver.Pose.Place(bone, Vector3.Zero, Quaternion.Identity).Position is var at ? at.Length() - ground.Radius - ground.Sample(at / at.Length()).Height : 0);
            }

            return (sinks, flat, tucks, body, chest / count);
        }
    }

    private static (Skeleton Skeleton, Gait Gait) Hind() => Planned(AnimalPlan.RedDeerHind, 1.05f);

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
