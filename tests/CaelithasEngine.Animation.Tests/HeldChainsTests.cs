using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation.Tests;

/// <summary>Chains held at both ends: a mooring rope between a boat that rolls and a bollard, which somebody takes, pulls taut and lets go.</summary>
public sealed class HeldChainsTests
{
    private const int Bones = 10;
    private const float Length = 2;
    private static readonly double3 Down = new(0, -9.81, 0);

    // The boat rolls, heaves and drifts to and fro, so that its rope is slack and taut by turns, and after 6 s a sailor takes the rope's end off the bollard and walks about with it. At any rate of Frames both ends are
    // where they are held in that very Frame, no bone is longer or shorter, and a rope that is too short says by how much. Let go, it falls. Far off, where the boat is too small for its rope to swing, both ends hold too.
    [Theory]
    [InlineData(30)]
    [InlineData(240)]
    [InlineData(60, 0.01f)]
    [InlineData(60, 1, 5)]
    public void HoldAt_BothEndsMove_KeepsThemAndItsLength(int rate, float small = 1, double leaves = double.MaxValue)
    {
        var (skeleton, names, rope) = Rope();
        var chains = new SwingingChains(skeleton, names, new ChainPlan { Chains = [rope, new Chain(["sheet"])], Joint = new ChainJoint { Mass = 1, Drag = 0.5f }, SwitchScreenHeight = 0.05f }) { ScreenHeight = small };
        var pose = new Pose(skeleton);
        var (wasTaut, wasSlack, off, longer) = (false, false, 0.0, 0f);
        for (var frame = 0; frame < rate * 12; frame++)
        {
            var time = (double)frame / rate;

            // Not on the boat's origin, but far from the body's centre, as everything in the game.
            pose.Origin = new double3(0, 6_371_000 + (0.15 * Math.Sin(1.9 * time)), 0.45 * Math.Sin(1.1 * time));
            pose.Axes = new doubleQuat(Math.Sin(0.1 * Math.Sin(2.3 * time)), 0, 0, Math.Cos(0.1 * Math.Sin(2.3 * time)));
            var held = time < 6 ? new double3(0, 6_371_000.3, 1.7) : new double3(0.5 * Math.Sin(2 * time), 6_371_000.9, 1.5 + (0.3 * Math.Cos(3 * time)));
            chains.HoldAt(0, held);
            chains.ScreenHeight = time > leaves ? 0.01f : small;
            chains.Apply(pose, Down, default, 1.0 / rate);
            longer = MathF.Max(longer, Stretched(skeleton, pose));
            var (apart, missing) = (double3.Distance(held, pose.Place(0, skeleton.Bones[1].Position, Quaternion.Identity).Position), chains.Missing(0));
            wasTaut |= missing > 0.02f;
            wasSlack |= apart < 0.8 * Length;

            // The first moments it is on its way there.
            if (time > 0.3)
            {
                Assert.Equal(Math.Max(apart - Length, 0), missing, 1e-3);
                off = Math.Max(off, double3.Distance(End(skeleton, pose), held) - missing);
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{rate} Frames a second: its end is {off * 1000:F2} mm off at most, a bone {longer * 1000:F3} mm longer or shorter.");
        Assert.True(wasTaut && wasSlack, "The rope was never taut, or never slack.");
        Assert.InRange(off, -0.001, 0.001);
        Assert.InRange(longer, 0, 1e-4f);

        if (small < 1 || leaves < 12)
        {
            return;
        }

        chains.LetGo(0);
        for (var frame = 0; frame < rate * 20; frame++)
        {
            chains.Apply(pose, Down, default, 1.0 / rate);
        }

        var hangs = pose.Place(0, skeleton.Bones[1].Position, Quaternion.Identity).Position - new double3(0, Length, 0);
        Assert.InRange(double3.Distance(End(skeleton, pose), hangs), 0, 0.02);
    }

    // Its plan holds it between two posts, and it comes to rest as a real rope does, a lantern in its middle or not: at every joint what hangs there is carried by the two bones beside it. With its ends and its length
    // that leaves one shape only, the catenary for a rope alone.
    [Theory]
    [InlineData(1.6f, 0, 1)]
    [InlineData(1.9f, 0.4f, 1)]
    [InlineData(1.6f, 0, 400)]
    public void Apply_HeldByItsPlan_HangsAsARopeDoes(float apart, float higher, float middle)
    {
        var (skeleton, names, rope) = Rope();
        var joint = new ChainJoint { Drag = 1 };
        var plan = new ChainPlan
        {
            Chains = [rope with { Hold = new ChainHold("boat", new Vector3(0, 1 + higher, apart)), Joints = [.. Enumerable.Range(0, Bones).Select(i => joint with { Mass = i is (Bones / 2) - 1 or Bones / 2 ? middle : 1 })] }],
        };
        var chains = new SwingingChains(skeleton, names, plan);
        var pose = new Pose(skeleton);
        for (var frame = 0; frame < 60 * 40 && !chains.IsAtRest; frame++)
        {
            chains.Apply(pose, Down, default, 1.0 / 60);
        }

        Assert.True(chains.IsAtRest);
        Assert.InRange(double3.Distance(End(skeleton, pose), new double3(0, 1 + higher, apart)), 0, 0.001);
        var still = pose.Bones.ToArray();
        chains.Apply(pose, Down, default, 1.0 / 60);
        Assert.Equal(still, pose.Bones.ToArray());

        // How steep each bone hangs: from joint to joint it turns by what hangs there over the pull across, which is the same all along.
        var (worst, turned, steep, hung) = (0f, 0f, new float[Bones], new float[Bones + 1]);
        for (var i = 0; i < Bones; i++)
        {
            var way = (i + 1 < Bones ? pose.Bones[i + 2].Position : new Vector3(0, 1 + higher, apart)) - pose.Bones[i + 1].Position;
            steep[i] = way.Y / way.Z;

            // Half of what a bone weighs is at either end of it.
            hung[i + 1] = hung[i] + (i + 1 < Bones ? (plan.Chains[0].Joints[i].Mass + plan.Chains[0].Joints[i + 1].Mass) / 2 : 0);
        }

        for (var i = 0; i < Bones; i++)
        {
            turned = steep[0] + ((steep[^1] - steep[0]) * hung[i] / hung[Bones - 1]);
            worst = MathF.Max(worst, MathF.Abs(MathF.Atan(turned) - MathF.Atan(steep[i])));
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"Its bones are {worst * 180 / MathF.PI:F2} degrees off at most.");
        Assert.InRange(worst, 0, 0.02f);
    }

    [Fact]
    public void HoldAt_EachFrame_AllocatesNothing()
    {
        var (skeleton, names, rope) = Rope();
        var chains = new SwingingChains(skeleton, names, new ChainPlan { Chains = [rope with { Hold = new ChainHold("boat", new Vector3(0, 1, 1)) }] });
        var pose = new Pose(skeleton);
        var frame = 0;
        Allocations.AssertNone(() =>
        {
            frame++;
            pose.Origin += new double3(0.01, 0, 0);
            if (frame % 50 < 25)
            {
                chains.HoldAt(0, pose.Origin + new double3(0, 0, 1.5 + (0.02 * (frame % 50))));
            }
            else
            {
                chains.HoldByPlan(0);
            }

            chains.Apply(pose, Down, new double3(4, 0, 1), 1.0 / 60);
        }, runs: 200);
    }

    // 2 m of rope from a cleat 1 m up on a boat, along the boat to begin with.
    private static (Skeleton Skeleton, BoneNames Names, Chain Chain) Rope()
    {
        ImmutableArray<string> names = [.. Enumerable.Range(1, Bones).Select(static i => $"rope{i}")];
        var skeleton = new Skeleton([new Bone(-1, Vector3.Zero), .. Enumerable.Range(0, Bones).Select(static i => new Bone(i, new Vector3(0, 1, Length * i / Bones)))], []);
        return (skeleton, new BoneNames(["boat", .. names]), new Chain(names));
    }

    private static double3 End(Skeleton skeleton, Pose pose) => pose.Place(Bones, skeleton.Bones[Bones].Position - skeleton.Bones[Bones - 1].Position, Quaternion.Identity).Position;

    private static float Stretched(Skeleton skeleton, Pose pose)
    {
        var most = 0f;
        for (var i = 2; i < pose.Bones.Length; i++)
        {
            most = MathF.Max(most, MathF.Abs(Vector3.Distance(pose.Bones[i].Position, pose.Bones[i - 1].Position) - Vector3.Distance(skeleton.Bones[i].Position, skeleton.Bones[i - 1].Position)));
        }

        return most;
    }
}
