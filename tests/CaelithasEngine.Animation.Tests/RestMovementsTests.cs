using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;

namespace CaelithasEngine.Animation.Tests;

/// <summary>What a body does by itself now and then: how often, with which bones, and that it comes and goes without a jump.</summary>
public sealed class RestMovementsTests
{
    private const double Frame = 1.0 / 60;
    private const int Calm = 60 * 60 * 10;
    private const int Busy = 60 * 60;

    // Ten minutes of a hind, whose ear turns and stays while her tail flicks, and of a walker of stone, who lifts an arm and holds it; each plan
    // has a bone more than the body. Then a minute in which it has better things to do.
    [Theory]
    [InlineData("hind")]
    [InlineData("walker")]
    public void Each_movement_comes_as_often_as_planned_with_its_own_bones_and_never_jumps(string body)
    {
        var (skeleton, names, plan) = body == "hind" ? Hind() : Walker();
        var (rest, other) = (new RestMovements(skeleton, names, plan, Seed.From(3)), new RestMovements(skeleton, names, plan, Seed.From(4)));
        var still = new Pose(skeleton);
        int[] bones = [.. plan.Movements.Select(movement => names.IndexOf(movement.Bones[0]))];
        var (times, frames) = (new int[bones.Length], new int[bones.Length]);
        var (last, together) = (still, 0);
        for (var frame = 0; frame < Calm + Busy; frame++)
        {
            var (pose, beside) = (new Pose(skeleton), new Pose(skeleton));
            rest.Apply(pose, Frame, often: frame < Calm ? 1 : 0);
            other.Apply(beside, Frame);
            for (var i = 0; i < pose.Bones.Length; i++)
            {
                var (now, before, own) = (pose.Bones[i], last.Bones[i], bones.IndexOf(i));
                if (now != still.Bones[i])
                {
                    Assert.True(own >= 0 || bones.Contains(skeleton.Bones[i].Parent), $"Frame {frame}: bone {i} moves, and no movement has it.");
                    Assert.True(frame < Calm + (Busy / 4), $"Frame {frame}: bone {i} still moves.");
                }

                var turn = 2 * Math.Acos(Math.Min(1, Math.Abs(Quaternion.Dot(now.Rotation, before.Rotation))));
                Assert.True(turn < 0.2, $"Frame {frame}: bone {i} jumps by {turn:F2} rad.");
                if (own >= 0 && now != still.Bones[i])
                {
                    times[own] += before == still.Bones[i] ? 1 : 0;
                    frames[own]++;
                    together += beside.Bones[i] != still.Bones[i] ? 1 : 0;
                }
            }

            last = pose;
        }

        for (var i = 0; i < bones.Length - 1; i++)
        {
            // From one start to the next, on average.
            var movement = plan.Movements[i];
            var round = movement.Every.At(0.5) + movement.Hold.At(0.5) + movement.Back + movement.Clips.Average(static clip => clip.Seconds);
            Assert.InRange(times[i] * round / (Calm * Frame), 0.8, 1.2);
        }

        Assert.True(bones[^1] < 0 && together < 0.5 * frames.Sum(), "Two bodies move at the same times.");

        // Broken off, it is back before its movement would have come to its end.
        var begun = -1;
        for (var frame = 0; begun < 0 || frame < begun + (0.9 / Frame); frame++)
        {
            var pose = new Pose(skeleton);
            rest.Apply(pose, Frame, often: begun < 0 ? 1 : 0);
            if (begun < 0 && !pose.Bones.SequenceEqual(still.Bones))
            {
                begun = frame;
                rest.Stop();
            }

            last = pose;
        }

        Assert.True(last.Bones.SequenceEqual(still.Bones), "It still moves after it was broken off.");
    }

    // Unlike bodies that stand on a hill for five minutes, as their gait leaves them: a guard with the feet apart, a small person who fidgets, a Stone Walker on two legs and one on six, a hind on legs of three bones. Every foot
    // stays where it is, flat on the hill, and every leg reaches its own; the hips go over both sides, as often as planned and never with a jerk; the head stays over the feet and as level as the gait has it. Then somebody
    // comes: the weight is on all legs alike, and stays there.
    [Theory]
    [InlineData("guard")]
    [InlineData("restless")]
    [InlineData("stone")]
    [InlineData("six legs")]
    [InlineData("hind")]
    public void A_body_shifts_its_weight_over_feet_that_stay(string body)
    {
        const double Radius = 6_371_000;
        const int Alone = 9_000;
        const float Step = 1 / 30f;
        var ground = new HillySurface(Radius, height: 0.6, length: 22);
        var (skeleton, names, gait) = Standing(body);
        Between every = body == "restless" ? (3, 8) : (18, 50);
        var weight = body switch { "guard" => new RestWeight { Feet = (0.025f, 0.05f, 0.2f) }, "restless" => new RestWeight { Every = every, Aside = 0.05f, Tilt = 0.09f }, _ => new RestWeight() };
        var rest = new RestMovements(skeleton, names, new RestPlan { Movements = [], Weight = weight, Breath = new RestBreath() }, Seed.From(3));
        var driver = new GaitDriver(skeleton, gait);
        var (up, ahead) = (new double3(0, 1, 0), new double3(0, 0, 1));
        var size = skeleton.Bones[skeleton.Legs[0].Upper].Position.Y / 0.92f;
        BoneTransform[] first = [], last = [];
        var (left, right, shifts, side) = (0f, 0f, 0, 0);
        for (var frame = 0; frame < Alone + 300; frame++)
        {
            driver.Advance(ground, new CreatureMotion(up, ahead, 0), Step);
            var hips = driver.Pose.Bones[0].Position.X;
            var level = Up(driver.Pose);
            rest.Stand(driver.Pose, Step, often: frame < Alone ? 1 : 0);
            var bones = driver.Pose.Bones;
            (first, last) = frame == 0 ? (bones.ToArray(), bones.ToArray()) : (first, last);
            foreach (var leg in skeleton.Legs)
            {
                Assert.True(Vector3.Distance(first[leg.Foot].Position, bones[leg.Foot].Position) < 2e-4f * size, $"Frame {frame}: a foot moved by {Vector3.Distance(first[leg.Foot].Position, bones[leg.Foot].Position)} m");
                var under = leg.Cannon < 0 ? leg.Foot : leg.Cannon;
                Assert.True(Vector3.Distance(skeleton.Bones[leg.Lower].Position, skeleton.Bones[under].Position) - Vector3.Distance(bones[leg.Lower].Position, bones[under].Position) is > -1e-3f and < 1e-3f, $"Frame {frame}: a shin's length");
                if (frame == 0)
                {
                    var sole = driver.Pose.Place(leg.Foot, leg.Sole - skeleton.Bones[leg.Foot].Position, Quaternion.Identity).Position;
                    Assert.Equal(Radius + ground.Sample(sole / sole.Length()).Height, sole.Length(), 0.006 * size);
                }
            }

            for (var i = 0; i < bones.Length; i++)
            {
                Assert.True(Vector3.Distance(last[i].Position, bones[i].Position) < 0.25f * size * Step, $"Frame {frame}: {names.All[i]} moves at {Vector3.Distance(last[i].Position, bones[i].Position) / Step} m/s");
            }

            var aside = bones[0].Position.X - hips;
            (left, right) = (Math.Max(left, aside), Math.Min(right, aside));
            var now = MathF.Abs(rest.Weight) > 0.5f ? MathF.Sign(rest.Weight) : side;
            (shifts, side) = (shifts + (now != side && side != 0 ? 1 : 0), now);
            if (skeleton.Head >= 0)
            {
                Assert.InRange(MathF.Abs(bones[skeleton.Head].Position.X), 0, (0.04f + (1.2f * weight.Aside)) * size);
                Assert.InRange(Vector3.Dot(level, Up(driver.Pose)), 0.998f, 1.001f);
            }

            last = bones.ToArray();
        }

        Assert.InRange(left, 0.55f * weight.Aside * size, (weight.Aside + 0.004f) * size);
        Assert.InRange(right, -(weight.Aside + 0.004f) * size, -0.55f * weight.Aside * size);
        Assert.InRange(shifts, (int)(300 / (every.To + 2) * 0.7), (int)(300 / every.From));
        Assert.Equal(0, rest.Weight);

        // Off for a walk the hips are the gait's again, but for a few millimetres where the feet stand further apart than it has them.
        var off = weight.Feet == default ? 1e-3f : 0.01f;
        rest.IsStanding = false;
        for (var frame = 0; frame < 30; frame++)
        {
            driver.Advance(ground, new CreatureMotion(up, ahead, 0), Step);
            var hips = driver.Pose.Bones[0];
            rest.Stand(driver.Pose, Step);
            Assert.True(frame < 20 || Vector3.Distance(hips.Position, driver.Pose.Bones[0].Position) < off * size, $"the hips are {driver.Pose.Bones[0].Position - hips.Position} off the gait's");
        }

        Vector3 Up(Pose pose) => skeleton.Head < 0 ? Vector3.UnitY : Vector3.Transform(Vector3.UnitY, pose.Bones[skeleton.Head].Rotation);
    }

    // Fifteen times a minute the breastbone comes up and forward by the few millimetres that are measured on people at rest, and the head stays level.
    [Fact]
    public void A_breath_lifts_the_chest_and_not_the_head()
    {
        var (skeleton, names, _) = Standing("guard");
        var rest = new RestMovements(skeleton, names, new RestPlan { Movements = [], Breath = new RestBreath() }, Seed.From(8));
        var chest = names.IndexOf(HumanoidBones.Chest);
        var front = skeleton.Bones[names.IndexOf(HumanoidBones.Neck)].Position - skeleton.Bones[chest].Position + new Vector3(0, -0.06f, 0.1f);
        var (breaths, isFull, low, high) = (0, false, float.MaxValue, float.MinValue);
        for (var frame = 0; frame < 5 * 60 * 30; frame++)
        {
            var pose = new Pose(skeleton);
            rest.Stand(pose, 1 / 30.0);
            var out_ = (Vector3.Transform(front, pose.Bones[chest].Rotation) - front).Length();
            (low, high) = (Math.Min(low, out_), Math.Max(high, out_));
            var isIn = out_ > (isFull ? 0.0015f : 0.0028f);
            (breaths, isFull) = (breaths + (isIn && !isFull ? 1 : 0), isIn);
            Assert.InRange(Vector3.Transform(Vector3.UnitY, pose.Bones[names.IndexOf(HumanoidBones.Head)].Rotation).Y, 0.9999f, 1.0001f);
        }

        Assert.InRange(high - low, 0.003f, 0.005f);
        Assert.InRange(breaths / 5.0, 14, 16);
    }

    private static (Skeleton, BoneNames, Gait) Standing(string body)
    {
        if (body == "hind")
        {
            var hind = new AnimalGenerator().Generate(AnimalRecipe.From(AnimalPlan.RedDeerHind, 1.05f, Seed.From(1)), new GenContext(new GenScratch(0)));
            return (hind.Skeleton, hind.Names, hind.Gait);
        }

        if (body is "stone" or "six legs")
        {
            var walker = GaitDriverTests.Walker(body == "stone" ? 2 : 6, 3);
            return (walker.Skeleton, walker.Names, walker.Gait);
        }

        var human = new HumanGenerator().Generate(HumanRecipe.From(body == "guard" ? 1.86f : 1.5f, Seed.From(4)), new GenContext(new GenScratch(0)));
        return (human.Skeleton, human.Names, human.Gait);
    }

    private static (Skeleton, BoneNames, RestPlan) Hind()
    {
        var hind = new AnimalGenerator().Generate(AnimalRecipe.From(AnimalPlan.RedDeerHind, 1.05f, Seed.From(1)), new GenContext(new GenScratch(0)));
        var side = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.6f);
        var flick = new ClipDraft("flick", 0.6).Turn("tail", 0, Quaternion.Identity).Turn("tail", 0.2, side).Turn("tail", 0.6, Quaternion.Identity).Build();
        var turn = new ClipDraft("turn", 0.4).Turn("left ear", 0, Quaternion.Identity).Turn("left ear", 0.4, Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1.2f)).Build();
        return (hind.Skeleton, hind.Names, new RestPlan
        {
            Movements = [new(["tail"], [flick], Every: (3, 9)), new(["left ear"], [turn], Every: (1, 4)) { Hold = (0.5, 3) }, new(["mane"], [flick], Every: 1)],
        });
    }

    private static (Skeleton, BoneNames, RestPlan) Walker()
    {
        var walker = GaitDriverTests.Walker(2, 3);
        var high = Lift("high", -1.4f);
        return (walker.Skeleton, walker.Names, new RestPlan
        {
            Movements = [new([HumanoidBones.RightUpperArm], [high, high, Lift("low", -0.7f)], Every: (5, 20)) { Hold = (1, 2), Back = 0.8f }, new(["tail"], [high], Every: 1)],
        });

        static Clip Lift(string name, float turn) => new ClipDraft(name, 0.9).Turn(HumanoidBones.RightUpperArm, 0, Quaternion.Identity)
            .Turn(HumanoidBones.RightUpperArm, 0.9, Quaternion.CreateFromAxisAngle(Vector3.UnitX, turn)).Build();
    }
}
