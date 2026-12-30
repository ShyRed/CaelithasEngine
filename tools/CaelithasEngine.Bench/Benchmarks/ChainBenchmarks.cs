using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// What a joint of a chain costs a step (<see cref="SwingingChains"/>), the pose included: Frames of 1/30 s, four steps each.
/// <c>Animation.ChainJointInWind</c> is a banner's, 4 linked chains of 6 that flutter; <c>Animation.ChainJointOfTail</c> a tail's of 3, pulled back to
/// its pose on a body that moves. Neither ever rests.
/// </summary>
internal sealed class ChainJoints(bool isTail) : Benchmark
{
    private const int Frames = 50;

    private readonly int _chains = isTail ? 1 : 4;
    private readonly int _bones = isTail ? 3 : 6;
    private SwingingChains _swinging = null!;
    private Pose _pose = null!;
    private int _frame;

    public override string Name => isTail ? "Animation.ChainJointOfTail" : "Animation.ChainJointInWind";

    public override int OperationsPerInvoke => Frames * 4 * _chains * _bones;

    public override void Setup(BenchContext context)
    {
        var bones = ImmutableArray.CreateBuilder<Bone>();
        var names = ImmutableArray.CreateBuilder<string>();
        bones.Add(new Bone(-1, Vector3.Zero));
        names.Add("beam");
        for (var chain = 0; chain < _chains; chain++)
        {
            for (var i = 0; i < _bones; i++)
            {
                bones.Add(new Bone(i == 0 ? 0 : bones.Count - 1, new Vector3(chain * 0.3f, i * -0.4f, 0)));
                names.Add($"{chain}.{i}");
            }
        }

        var skeleton = new Skeleton(bones.ToImmutable(), []);
        var plan = new ChainPlan
        {
            Chains = [.. Enumerable.Range(0, _chains).Select(c => new Chain([.. Enumerable.Range(0, _bones).Select(i => $"{c}.{i}")]))],
            IsLinked = !isTail,
            Joint = isTail ? new ChainJoint { PullBack = 2.5f, Drag = 3, Weight = 0 } : new ChainJoint { Air = 2, Drag = 0.5f, Flutter = 0.25f },
        };
        _swinging = new SwingingChains(skeleton, new BoneNames(names.ToImmutable()), plan);
        _pose = new Pose(skeleton);
    }

    public override void Invoke()
    {
        for (var i = 0; i < Frames; i++)
        {
            _frame++;
            _pose.Origin = isTail ? new double3(0.1 * Math.Sin(_frame * 0.2), 0, 0) : default;
            _swinging.Apply(_pose, new double3(0, -9.81, 0), isTail ? default : new double3(5, 0, 0.5 * Math.Sin(_frame * 0.1)), 1.0 / 30);
        }
    }
}
