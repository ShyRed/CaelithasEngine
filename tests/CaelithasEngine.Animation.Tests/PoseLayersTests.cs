using System.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;

namespace CaelithasEngine.Animation.Tests;

/// <summary>Movements over a walking body: what they move, what they leave alone, and how they begin and end.</summary>
public sealed class PoseLayersTests
{
    private const double Frame = 1.0 / 60;
    private const double Radius = 6_371_000;

    private static readonly Quaternion Raised = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -1.4f);
    private static readonly Quaternion Bent = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.6f);

    // An arm held up, whose hand's bone the walker lacks: that one is left out.
    private static Clip Carry { get; } = new ClipDraft("carry", seconds: 1)
        .Turn(HumanoidBones.RightUpperArm, 0, Raised)
        .Turn(HumanoidBones.RightLowerArm, 0, Bent)
        .Turn(HumanoidBones.RightHand, 0, Bent)
        .Build();

    private static Clip Wave { get; } = new ClipDraft("wave", seconds: 0.8, isLoop: true)
        .Turn(HumanoidBones.RightUpperArm, 0, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 2.4f))
        .Turn(HumanoidBones.RightLowerArm, 0, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.5f))
        .Turn(HumanoidBones.RightLowerArm, 0.4, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.5f))
        .Build();

    // One cooked clip on unlike bodies: a tall and a short person, whose arms hang down at rest, a Stone Walker, and a body that holds its arms out at rest. Its bones point the same way on all of them, as
    // the clip says, whatever way they point at rest; the hand, which the clip has nothing for, goes along with the arm.
    [Theory]
    [InlineData("tall")]
    [InlineData("short")]
    [InlineData("stone")]
    [InlineData("arms out")]
    public void From_ACookedClip_PointsTheBonesOfUnlikeBodiesAlike(string body)
    {
        var (skeleton, names) = body switch
        {
            "tall" => Person(1.95f),
            "short" => Person(1.5f),
            "stone" => (GaitDriverTests.Walker(2, 3).Skeleton, GaitDriverTests.Walker(2, 3).Names),
            _ => (new Skeleton(
                [new(-1, new(0, 1, 0)), new(0, new(-0.2f, 1.4f, 0)), new(1, new(-0.5f, 1.4f, 0)), new(2, new(-0.75f, 1.4f, 0))], []),
                new BoneNames([HumanoidBones.Hips, HumanoidBones.RightUpperArm, HumanoidBones.RightLowerArm, HumanoidBones.RightHand])),
        };

        // Held out in the stance; here the upper arm hangs down and ahead, and the forearm points ahead.
        var (down, ahead) = (Vector3.Normalize(new Vector3(0, -1, 0.5f)), Vector3.UnitZ);
        var upper = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.Atan(0.5f)) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
        var lower = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
        var file = new ClipFile(
            [HumanoidBones.RightUpperArm, HumanoidBones.RightLowerArm, "wing"], [upper, lower, Quaternion.Identity, upper, lower, Quaternion.Identity], [default, default], 1 / 30f, isLoop: false, 0.9f, [], []);

        var clip = Clip.From(file, "point", skeleton, names);

        Assert.Equal([HumanoidBones.RightUpperArm, HumanoidBones.RightLowerArm], clip.Bones);
        var turn = Quaternion.Identity;
        foreach (var (bone, expected) in ((int, Vector3)[])[(0, down), (1, ahead)])
        {
            turn *= clip.TurnAt(bone, 0);
            var (from, to) = (names.IndexOf(clip.Bones[bone]), names.IndexOf(bone == 0 ? HumanoidBones.RightLowerArm : HumanoidBones.RightHand));

            // A Stone Walker's arm ends at its forearm: that one goes on as the upper arm does.
            var rest = to < 0 ? skeleton.Bones[from].Position - skeleton.Bones[skeleton.Bones[from].Parent].Position : skeleton.Bones[to].Position - skeleton.Bones[from].Position;
            Assert.True(Vector3.Distance(expected, Vector3.Transform(Vector3.Normalize(rest), turn)) < 1e-3f, clip.Bones[bone]);
        }

        static (Skeleton, BoneNames) Person(float height)
        {
            var human = new HumanGenerator().Generate(HumanRecipe.From(height, Seed.From(3)), new GenContext(new GenScratch(64 << 20)));
            return (human.Skeleton, human.Names);
        }
    }

    // While it walks over hills: the arm is as the clip has it, the rest of the body to the bit as the gait has it, and once the clip has
    // gone the whole body is. No change jumps: a bone turns at most as far in a Frame as a quick arm does.
    [Fact]
    public void Apply_OverAWalk_MovesItsBonesAloneAndNeverJumps()
    {
        var walker = GaitDriverTests.Walker(2, 3);
        var (upper, lower) = (walker.Names.IndexOf(HumanoidBones.RightUpperArm), walker.Names.IndexOf(HumanoidBones.RightLowerArm));
        var (plain, layered) = (new GaitDriver(walker.Skeleton, walker.Gait), new GaitDriver(walker.Skeleton, walker.Gait));
        var layers = new PoseLayers(walker.Skeleton, walker.Names);
        var arm = layers.Add(HumanoidBones.RightUpperArm, "tail");
        var ground = new HillySurface(Radius, height: 0.6, length: 22);
        var walk = new GaitDriverTests.Walk(Radius, walker.Gait.Speed);
        var last = new Quaternion[walker.Skeleton.Bones.Length];
        for (var frame = 0; frame < 420; frame++)
        {
            var motion = walk.Next(frame, Frame);
            plain.Advance(ground, motion, Frame);
            layered.Advance(ground, motion, Frame);
            switch (frame)
            {
                case 60: arm.Play(Carry); break;
                case 150: arm.Play(Wave, fade: 0.3); break;
                case 156: arm.Play(Carry, fade: 0.3); break;
                case 300: arm.Stop(); break;
            }

            layers.Apply(layered.Pose, Frame);
            var bones = layered.Pose.Bones;
            var gait = plain.Pose.Bones;
            for (var i = 0; i < bones.Length; i++)
            {
                var isArm = i == upper || i == lower;
                Assert.True((isArm && frame is >= 60 and < 316) || bones[i] == gait[i], $"Frame {frame}, bone {i}: {bones[i]}, not {gait[i]}.");
                var turn = Local(walker.Skeleton, bones, i);
                Assert.True(frame == 0 || Between(turn, last[i]) < 0.35, $"Frame {frame}, bone {i} turned by {Between(turn, last[i]):F2} at once.");
                last[i] = turn;
            }

            if (frame is >= 80 and < 150 or >= 180 and < 300)
            {
                Assert.True(Between(Local(walker.Skeleton, bones, upper), Raised) < 0.002 && Between(Local(walker.Skeleton, bones, lower), Bent) < 0.002, $"Frame {frame}: the arm isn't up.");
                Assert.Equal(
                    Vector3.Distance(walker.Skeleton.Bones[upper].Position, walker.Skeleton.Bones[lower].Position), Vector3.Distance(bones[upper].Position, bones[lower].Position), 1e-4f);
            }
        }
    }

    // A loop goes through its end without a step, at any speed, and a clip that isn't one holds its last pose.
    [Fact]
    public void TurnAt_RoundALoop_NeverJumps()
    {
        var bone = Wave.Bones.IndexOf(HumanoidBones.RightLowerArm);
        for (var t = -1.0; t < 2; t += 0.01)
        {
            Assert.True(Between(Wave.TurnAt(bone, t), Wave.TurnAt(bone, t + 0.01)) < 0.06, $"At {t:F2} s.");
            Assert.True(Between(Wave.TurnAt(bone, t), Wave.TurnAt(bone, t + Wave.Seconds)) < 0.001, $"At {t:F2} s.");
        }

        Assert.True(Between(Carry.TurnAt(0, 9), Raised) < 0.001);
    }

    [Fact]
    public void Apply_WhileClipsChange_AllocatesNothing()
    {
        var walker = GaitDriverTests.Walker(2, 3);
        var layers = new PoseLayers(walker.Skeleton, walker.Names);
        var (arm, head) = (layers.Add(HumanoidBones.RightUpperArm), layers.Add(HumanoidBones.Head));
        head.Play(Wave);
        var pose = new Pose(walker.Skeleton);
        var frame = 0;
        Allocations.AssertNone(() =>
        {
            if (frame++ % 20 == 0)
            {
                arm.Play(frame % 40 == 1 ? Wave : Carry);
            }

            layers.Apply(pose, Frame);
        }, runs: 200);
    }

    private static Quaternion Local(Skeleton skeleton, ReadOnlySpan<BoneTransform> bones, int bone) =>
        skeleton.Bones[bone].Parent is >= 0 and var parent ? Quaternion.Conjugate(bones[parent].Rotation) * bones[bone].Rotation : bones[bone].Rotation;

    private static double Between(Quaternion a, Quaternion b) => 2 * Math.Acos(Math.Min(1, Math.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b)))));
}
