using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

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
