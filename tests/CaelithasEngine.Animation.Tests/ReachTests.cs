using System.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation.Tests;

/// <summary>Bringing a limb's end to a place, on three unlike bodies: a hind's muzzle while she walks, a crane's hook, and a hand whose palm turns to a door.</summary>
public sealed class ReachTests
{
    private const double Frame = 1.0 / 60;
    private const double Radius = 6_371_000;

    // It goes to one place, on the way there to another, holds it, and is let go of. Before and after, the pose is the gait's to the bit. In between the
    // end is where it should be, no bone changes its length, nothing else moves, and nothing jumps.
    [Theory]
    [InlineData("muzzle")]
    [InlineData("hook")]
    [InlineData("hand")]
    public void Go_AnyLimb_BringsItsEndThereWithoutAJump(string limb)
    {
        var (skeleton, names, plan, first, second, facing) = Limb(limb);
        var front = Vector3.Normalize(plan.Front ?? plan.Tip);
        var gait = limb == "muzzle" ? Hind().Gait : null;
        var (plain, bent) = gait is null ? (null, null) : (new GaitDriver(skeleton, gait), new GaitDriver(skeleton, gait));
        var ground = new HillySurface(Radius, height: 0, length: 22);
        var walk = new GaitDriverTests.Walk(Radius, gait?.Speed ?? 1);
        var (still, own) = (new Pose(skeleton), new Pose(skeleton));
        var reach = new Reach(skeleton, names, plan);
        var (end, bone) = (names.IndexOf(plan.To), names.IndexOf(plan.From));
        var last = Vector3.Zero;
        for (var frame = 0; frame < 420; frame++)
        {
            if (gait is not null)
            {
                var motion = walk.Next(frame, Frame);
                plain!.Advance(ground, motion, Frame);
                bent!.Advance(ground, motion, Frame);
                (still, own) = (plain.Pose, bent.Pose);
            }
            else
            {
                own = new Pose(skeleton);
            }

            switch (frame)
            {
                case 60: reach.Go(first, facing is { } other ? new Vector3(-other.X, other.Y, other.Z) : null, fade: 0.8); break;
                case 80: reach.Go(second, facing, fade: 0.8); break;
                case 240: reach.Stop(fade: 0.8); break;
            }

            reach.Apply(own, Frame);
            var bones = own.Bones;
            var at = bones[end].Position + Vector3.Transform(plan.Tip, bones[end].Rotation);
            if (frame is < 60 or > 400)
            {
                Assert.True(bones.SequenceEqual(still.Bones), $"Frame {frame}: the pose isn't as it was.");
                Assert.False(reach.IsActive);
            }

            for (var i = 1; i < bones.Length; i++)
            {
                var parent = skeleton.Bones[i].Parent;
                Assert.True(HangsOn(skeleton, i, bone) || bones[i] == still.Bones[i], $"Frame {frame}: bone {i} moved, too.");
                Assert.Equal(
                    Vector3.Distance(still.Bones[i].Position, still.Bones[parent].Position), Vector3.Distance(bones[i].Position, bones[parent].Position), 1e-4f);
            }

            // The way is about a metre in 0.8 s, so 5 cm a Frame is its fastest.
            Assert.True(frame == 0 || Vector3.Distance(at, last) < 0.07f, $"Frame {frame}: the end went {Vector3.Distance(at, last):F3} m at once.");
            last = at;
            if (frame is >= 150 and < 240)
            {
                Assert.True(Vector3.Distance(at, second) < 0.005f, $"Frame {frame}: {Vector3.Distance(at, second):F3} m from where it should be.");
                Assert.True(facing is not { } way || Vector3.Dot(Vector3.Transform(front, bones[end].Rotation), way) > 0.999f, $"Frame {frame}: its front points elsewhere.");
            }
        }
    }

    // A hind's neck over grass that lies low, level and high, with her head hanging back or held ahead, and an arm that lays its hand on a board: the end gets
    // there, and no joint between leaves the straight line by more than a twenty-fifth of its length.
    [Theory]
    [InlineData("muzzle", 0.05f, -0.1f)]
    [InlineData("muzzle", 0.12f, 0.35f)]
    [InlineData("muzzle", 0.35f, 0.1f)]
    [InlineData("hand", 1.1f, 0.5f)]
    public void Stretched_AtAnyHeight_IsWhereTheBonesAreNearlyStraight(string limb, float up, float ahead)
    {
        var (skeleton, names, plan, _, _, _) = Limb(limb);
        var (reach, pose) = (new Reach(skeleton, names, plan), new Pose(skeleton));
        var facing = Vector3.Normalize(new Vector3(0.1f, -1, ahead));
        var place = reach.Stretched(pose, -0.1f, up, facing);
        reach.Go(place, facing, fade: 0);
        reach.Apply(pose, Frame);

        var (from, end) = (pose.Bones[names.IndexOf(plan.From)].Position, pose.Bones[names.IndexOf(plan.To)]);
        Assert.Equal(new Vector2(-0.1f, up), new Vector2(place.X, place.Y));
        Assert.True(Vector3.Distance(end.Position + Vector3.Transform(plan.Tip, end.Rotation), place) < 0.005f);
        var line = end.Position - from;
        for (var bone = skeleton.Bones[names.IndexOf(plan.To)].Parent; bone != names.IndexOf(plan.From); bone = skeleton.Bones[bone].Parent)
        {
            var at = pose.Bones[bone].Position - from;
            Assert.InRange(Vector3.Cross(at, line).Length() / line.LengthSquared(), 0, 0.04f);
        }
    }

    [Fact]
    public void New_AWrongBone_SaysWhich()
    {
        var hind = Hind();
        Assert.Contains("'trunk'", Assert.Throws<ArgumentException>("plan", () => new Reach(hind.Skeleton, hind.Names, new ReachPlan("trunk", "head", Vector3.UnitZ))).Message, StringComparison.Ordinal);
        Assert.Contains("'snout'", Assert.Throws<ArgumentException>("plan", () => new Reach(hind.Skeleton, hind.Names, new ReachPlan("neck", "snout", Vector3.UnitZ))).Message, StringComparison.Ordinal);
        var leg = hind.Skeleton.Legs[0];
        Assert.Contains("a leg", Assert.Throws<ArgumentException>("plan", () => new Reach(hind.Skeleton, hind.Names, new ReachPlan(hind.Names.All[leg.Upper], hind.Names.All[leg.Lower], Vector3.UnitY))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Apply_WhileItReaches_AllocatesNothing()
    {
        var (skeleton, names, plan, first, _, _) = Limb("hand");
        var (reach, pose) = (new Reach(skeleton, names, plan), new Pose(skeleton));
        reach.Go(first, Vector3.UnitZ);
        Allocations.AssertNone(() => reach.Apply(pose, 1e-4), runs: 200);
    }

    private static (Skeleton Skeleton, BoneNames Names, ReachPlan Plan, Vector3 First, Vector3 Second, Vector3? Facing) Limb(string limb)
    {
        switch (limb)
        {
            case "muzzle":
                // To the tops of the grass before her, then nearly down to the ground a little to her left, with her head upright as grazing deer hold it: all of her neck has to
                // bend for that.
                var hind = Hind();
                return (hind.Skeleton, hind.Names, new ReachPlan("neck", "head", new Vector3(0, -0.16f, 0.35f)), new Vector3(0, 0.25f, 0.75f), new Vector3(0.1f, 0.1f, 0.75f), Vector3.Normalize(new Vector3(0.1f, -1, 0.12f)));
            case "hook":
                // A mast of 6 m that nothing walks on, and a boom of four parts that lies dead straight: it bends up.
                return (new Skeleton([new(-1, default), new(0, new(0, 6, 0)), new(1, new(0, 6, 0.6f)), new(2, new(0, 6, 1.1f)), new(3, new(0, 6, 1.5f))], []), new BoneNames(["mast", "1", "2", "3", "4"]),
                    new ReachPlan("1", "4", new Vector3(0, -0.3f, 0.3f)), new Vector3(0.5f, 5.5f, 1.2f), new Vector3(-0.3f, 5.2f, 0.9f), null);
            default:
                // An arm that hangs down, with a hand and a finger. The palm faces inwards, the elbow goes back.
                return (new Skeleton([new(-1, new(0, 0.95f, 0)), new(0, new(-0.2f, 1.45f, 0)), new(1, new(-0.2f, 1.15f, -0.02f)), new(2, new(-0.2f, 0.88f, 0)), new(3, new(-0.2f, 0.8f, 0))], []),
                    new BoneNames(["hips", "upper", "lower", "hand", "finger"]), new ReachPlan("upper", "hand", new Vector3(0.02f, -0.08f, 0)) { Front = Vector3.UnitX, Bend = new Vector3(0, -0.5f, -1) },
                    new Vector3(-0.35f, 1.1f, 0.35f), new Vector3(-0.15f, 1.3f, 0.4f), Vector3.Normalize(new Vector3(0.3f, 0.2f, 1)));
        }
    }

    private static Animal Hind() => new AnimalGenerator().Generate(AnimalRecipe.From(AnimalPlan.RedDeerHind, 1.05f, Seed.From(5)), new GenContext(new GenScratch(0)));

    private static bool HangsOn(Skeleton skeleton, int bone, int on)
    {
        while (bone > 0 && bone != on)
        {
            bone = skeleton.Bones[bone].Parent;
        }

        return bone == on;
    }
}
