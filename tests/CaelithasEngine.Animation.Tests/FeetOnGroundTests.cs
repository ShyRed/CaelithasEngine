using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;

namespace CaelithasEngine.Animation.Tests;

/// <summary>Poses made for level ground, put on the ground that is there.</summary>
public sealed class FeetOnGroundTests
{
    private const double Radius = 6_371_000;
    private const double Frame = 1.0 / 60;

    // A person, a hind and a stone on six legs, each in a pose that knows nothing of the ground, on hills: every foot is on the ground and lies on it, the trunk comes down no farther than its legs need, and
    // no leg turns over. Carried over the hills at a walk the same pose follows them, and trunk and thighs never jump.
    [Theory]
    [InlineData("person")]
    [InlineData("hind")]
    [InlineData("stone")]
    public void Apply_APoseForLevelGround_StandsOnHillsAndFollowsThemSoftly(string body)
    {
        var skeleton = Body(body);
        var hills = new HillySurface(Radius, height: 0.25, length: 9);
        var feet = new FeetOnGround(skeleton);
        for (var place = 0; place < 40; place++)
        {
            var pose = At(skeleton, hills, metres: place * 1.7);
            feet.Reset();
            feet.Apply(pose, hills, Frame);

            var crouching = At(skeleton, hills, metres: place * 1.7);
            for (var i = 0; i < skeleton.Bones.Length; i++)
            {
                var isFoot = skeleton.Legs.Any(leg => leg.Foot == i || leg.Foot == skeleton.Bones[i].Parent);
                crouching.Writable[i] = crouching.Writable[i] with { Position = crouching.Writable[i].Position - new Vector3(0, isFoot ? 0 : 0.3f, 0) };
            }

            new FeetOnGround(skeleton).Apply(crouching, hills, Frame);
            var straightest = 0f;
            foreach (var leg in skeleton.Legs)
            {
                var foot = pose.Bones[leg.Foot];
                var sole = foot.Position + Vector3.Transform(leg.Sole - skeleton.Bones[leg.Foot].Position, foot.Rotation);
                var (at, _) = pose.Place(leg.Foot, leg.Sole - skeleton.Bones[leg.Foot].Position, Quaternion.Identity);
                var sample = hills.Sample(at / at.Length());

                // A heel may have come up a little; a hoof and a stone haven't got one.
                Assert.InRange(at.Length() - Radius - sample.Height, -0.004, leg.Toe > 0 && leg.Cannon < 0 ? 0.02 : 0.004);
                Assert.True(sole.Y < 0.6f, "a foot is up in the air");

                // The ball of a foot stands where it would if the body crouched and no heel had to come up.
                if (Enumerable.Range(0, skeleton.Bones.Length).FirstOrDefault(i => skeleton.Bones[i].Parent == leg.Foot, -1) is >= 0 and var toes && leg.Cannon < 0)
                {
                    Assert.InRange((pose.Bones[toes].Position - crouching.Bones[toes].Position).Length(), 0, 0.004f);
                }

                straightest = MathF.Max(straightest, Stretch(skeleton, pose, leg) / Stretch(skeleton, new Pose(skeleton), leg));
            }

            // Lowered only as far as the leg that has farthest to go needs it.
            Assert.True(feet.Sunk < 1e-4f || straightest > 0.99f, $"{feet.Sunk} m lower with every leg bent, the straightest {straightest}.");
        }

        // Over the hills, then over humps so short that what the feet ask for sets in all at once. There the trunk alone is looked at: a straight leg can only bend at once if its foot has to come up at once.
        foreach (var (ground, isGentle) in ((HillySurface, bool)[])[(hills, true), (new HillySurface(Radius, height: 0.1, length: 2.5), false)])
        {
            feet.Reset();
            var (last, sunk, sank) = (Array.Empty<BoneTransform>(), 0f, 0f);
            for (var frame = 0; frame < 900; frame++)
            {
                var pose = At(skeleton, ground, metres: frame * Frame * 1.3);
                feet.Apply(pose, ground, Frame);
                var now = pose.Bones.ToArray();
                if (frame > 1)
                {
                    Assert.True(Math.Abs(feet.Sunk - sunk - sank) < 0.0005f, $"Frame {frame}: the trunk's speed jumps from {sank} to {feet.Sunk - sunk} m a Frame.");
                    foreach (var leg in skeleton.Legs)
                    {
                        var turned = 2 * MathF.Acos(Math.Min(1, MathF.Abs(Quaternion.Dot(now[leg.Upper].Rotation, last[leg.Upper].Rotation))));
                        Assert.True(!isGentle || turned < 0.12f, $"Frame {frame}: a thigh turns by {turned} rad.");
                    }
                }

                (sank, sunk, last) = (feet.Sunk - sunk, feet.Sunk, now);
            }
        }
    }

    // On level ground a pose is left alone to the bit, whether its legs are straight, bent or in the air.
    [Fact]
    public void Apply_OnLevelGround_LeavesThePoseToTheBit()
    {
        var skeleton = Body("person");
        var level = new HillySurface(Radius, height: 0, length: 10, above: 12);
        var (feet, legs) = (new FeetOnGround(skeleton), new LegIk(skeleton));
        for (var i = 0; i < 20; i++)
        {
            var pose = At(skeleton, level, metres: i);
            for (var leg = 0; leg < 2; leg++)
            {
                var foot = skeleton.Bones[skeleton.Legs[leg].Foot].Position + new Vector3(0, leg * i * 0.01f, 0.02f * i * (1 - (2 * leg)));
                legs.Bend(leg, pose.Writable, new BoneTransform(foot, Quaternion.CreateFromAxisAngle(Vector3.UnitX, leg * i * 0.03f)), Vector3.UnitZ, 1);
            }

            legs.CarryToes(pose.Writable);
            var before = pose.Bones.ToArray();

            feet.Apply(pose, level, Frame);

            Assert.Equal(before, pose.Bones.ToArray());
        }
    }

    // The slightest slope changes a pose the slightest bit: a person on bent toes with the other foot up, and a hind whose lifted hind leg is folded at the hock more than at the knee.
    [Theory]
    [InlineData("person", 1)]
    [InlineData("hind", 2.25)]
    public void Apply_OnTheSlightestSlope_HardlyChangesThePose(string body, float folds)
    {
        var skeleton = Body(body);
        var slight = new HillySurface(Radius, height: 0.0002, length: 1);
        var legs = new LegIk(skeleton);
        for (var i = 0; i < 20; i++)
        {
            var pose = At(skeleton, slight, metres: i * 0.13);
            for (var leg = 0; leg < skeleton.Legs.Length; leg++)
            {
                // Every other foot is up in the air, the others on their toes.
                var plan = skeleton.Legs[leg];
                var up = leg % 2 == 0 ? 0.25f : 0.02f;
                var foot = new BoneTransform(skeleton.Bones[plan.Foot].Position + new Vector3(0, up, -0.02f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, up * 2));
                legs.Bend(leg, pose.Writable, foot, plan.Pole, plan.Cannon < 0 ? 1 : folds);
            }

            legs.CarryToes(pose.Writable);
            for (var bone = 0; bone < skeleton.Bones.Length; bone++)
            {
                pose.Writable[bone] = skeleton.Legs.Any(leg => leg.Foot == skeleton.Bones[bone].Parent) ? pose.Writable[bone] with { Rotation = Quaternion.Identity } : pose.Writable[bone];
            }

            var before = pose.Bones.ToArray();

            new FeetOnGround(skeleton).Apply(pose, slight, Frame);

            for (var bone = 0; bone < before.Length; bone++)
            {
                var turned = 2 * MathF.Acos(Math.Min(1, MathF.Abs(Quaternion.Dot(before[bone].Rotation, pose.Bones[bone].Rotation))));
                Assert.True(turned < 0.02f && (before[bone].Position - pose.Bones[bone].Position).Length() < 0.004f, $"Bone {bone} turns by {turned} rad.");
            }
        }
    }

    // How straight a leg is, 1 at the most.
    // One foot on a hold: its sole is there, turned as asked and with its toes as bent as they were, and every other limb stays to the bit. A hold out of reach stretches the leg towards it, and no further than it is long.
    [Theory]
    [InlineData("person")]
    [InlineData("hind")]
    [InlineData("stone")]
    public void Put_AFootOnAHold_LeavesTheOthersAlone(string body)
    {
        var skeleton = Body(body);
        var (pose, leg) = (new Pose(skeleton), skeleton.Legs[0]);
        bool OnLeg(int bone) => bone == leg.Upper || (bone > 0 && OnLeg(skeleton.Bones[bone].Parent));
        for (var i = 0; i < skeleton.Bones.Length; i++)
        {
            // Toes of all feet are bent up.
            var on = skeleton.Bones[i].Parent;
            pose.Writable[i] = on >= 0 && skeleton.Legs.Any(other => other.Foot == on) ? pose.Bones[i] with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.4f) } : pose.Bones[i];
        }

        var before = pose.Bones.ToArray();
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f);
        foreach (var (hold, isInReach) in ((Vector3, bool)[])[(leg.Sole + new Vector3(0.05f, 0.25f, 0.1f), true), (leg.Sole - new Vector3(0, 3, 0), false)])
        {
            new FeetOnGround(skeleton).Put(pose, 0, hold, turn);
            var bones = pose.Bones.ToArray();
            var bearing = leg.Hoof < 0 ? leg.Foot : leg.Hoof;
            var sole = bones[bearing].Position + Vector3.Transform(leg.Sole - skeleton.Bones[bearing].Position, bones[bearing].Rotation);
            Assert.True(isInReach ? Vector3.Distance(sole, hold) < 1e-3f : sole.Y < leg.Sole.Y + 0.05f && float.IsFinite(sole.Y), $"The sole is at {sole}, and the hold at {hold}.");
            for (var i = 0; i < bones.Length; i++)
            {
                Assert.True(OnLeg(i) || bones[i] == before[i], $"Bone {i} hangs on another limb and moved.");
                var on = skeleton.Bones[i].Parent;
                Assert.True(
                    !OnLeg(i) || i == leg.Upper || Math.Abs(Vector3.Distance(bones[i].Position, bones[on].Position) - Vector3.Distance(skeleton.Bones[i].Position, skeleton.Bones[on].Position)) < 1e-3f, $"Bone {i} came off.");
                Assert.True(
                    on != leg.Foot || i == leg.Hoof || MathF.Abs(Quaternion.Dot(Quaternion.Conjugate(bones[on].Rotation) * bones[i].Rotation, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.4f))) > 0.9999f, $"Toe {i} isn't bent as it was.");
            }
        }
    }

    private static float Stretch(Skeleton skeleton, Pose pose, Leg leg) =>
        (pose.Bones[leg.Upper].Position - pose.Bones[leg.Foot].Position).Length() / new LegIk(skeleton).Length(skeleton.Legs.IndexOf(leg));

    // The body at rest, some way along over a ground, as a game would place it.
    private static Pose At(Skeleton skeleton, HillySurface ground, double metres)
    {
        var angle = metres / Radius;
        var up = new double3(0, Math.Cos(angle), Math.Sin(angle));
        return new Pose(skeleton)
        {
            Origin = up * (Radius + ground.Sample(up).Height),
            Axes = new doubleQuat(Math.Sin(angle / 2), 0, 0, Math.Cos(angle / 2)),
        };
    }

    private static Skeleton Body(string body)
    {
        var context = new GenContext(new GenScratch(64 << 20));
        return body switch
        {
            "person" => new HumanGenerator().Generate(HumanRecipe.From(1.74f, Seed.From(7)), context).Skeleton,
            "hind" => new AnimalGenerator().Generate(AnimalRecipe.From(AnimalPlan.RedDeerHind, 1.05f, Seed.From(5)), context).Skeleton,
            _ => GaitDriverTests.Walker(6, 3).Skeleton,
        };
    }
}
