using System.Collections.Immutable;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// What a joint of a chain costs a step (<see cref="SwingingChains"/>), the pose included: Frames of 1/30 s, four steps each.
/// <c>Animation.ChainJointInWind</c> is a banner's, 4 linked chains of 6 that flutter; <c>Animation.ChainJointOfTail</c> a tail's of 3, pulled back to
/// its pose on a body that moves. <c>Animation.ChainJointOnShapes</c> is a cloak's, 5 linked chains of 5 that the wind presses on a body as it sways,
/// six shapes. None ever rests.
/// </summary>
internal sealed class ChainJoints(ChainJoints.Kind kind) : Benchmark
{
    private const int Frames = 50;

    private readonly int _chains = kind switch { Kind.Tail => 1, Kind.Banner => 4, _ => 5 };
    private readonly int _bones = kind switch { Kind.Tail => 3, Kind.Banner => 6, _ => 5 };
    private SwingingChains _swinging = null!;
    private Pose _pose = null!;
    private int _frame;

    public enum Kind
    {
        Banner,
        Tail,
        Cloak,
    }

    public override string Name => kind switch { Kind.Tail => "Animation.ChainJointOfTail", Kind.Banner => "Animation.ChainJointInWind", _ => "Animation.ChainJointOnShapes" };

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

        // What the wind presses the cloak on, all on the beam: a trunk, hips, two thighs and two calves.
        var shapes = ImmutableArray.CreateBuilder<ChainShape>();
        if (kind == Kind.Cloak)
        {
            shapes.Add(new ChainShape("beam", new Vector3(0.6f, 0, 0.25f), new Vector3(0.6f, -0.5f, 0.25f), 0.14f, 0.14f));
            shapes.Add(new ChainShape("beam", new Vector3(0.45f, -0.7f, 0.25f), new Vector3(0.75f, -0.7f, 0.25f), 0.13f, 0.13f));
            foreach (var side in (ReadOnlySpan<float>)[0.45f, 0.75f])
            {
                shapes.Add(new ChainShape("beam", new Vector3(side, -0.8f, 0.25f), new Vector3(side, -1.3f, 0.25f), 0.15f, 0.16f));
                shapes.Add(new ChainShape("beam", new Vector3(side, -1.3f, 0.25f), new Vector3(side, -1.7f, 0.25f), 0.07f, 0.06f));
            }
        }

        var skeleton = new Skeleton(bones.ToImmutable(), []);
        var plan = new ChainPlan
        {
            Chains = [.. Enumerable.Range(0, _chains).Select(c => new Chain([.. Enumerable.Range(0, _bones).Select(i => $"{c}.{i}")]))],
            IsLinked = kind != Kind.Tail,
            Shapes = shapes.ToImmutable(),
            Joint = kind == Kind.Tail ? new ChainJoint { PullBack = 2.5f, Drag = 3, Weight = 0 } : new ChainJoint { Air = 2, Drag = 0.5f, Flutter = 0.25f },
        };
        _swinging = new SwingingChains(skeleton, new BoneNames(names.ToImmutable()), plan);
        _pose = new Pose(skeleton);
    }

    public override void Invoke()
    {
        for (var i = 0; i < Frames; i++)
        {
            _frame++;
            _pose.Origin = kind == Kind.Banner ? default : new double3(0.1 * Math.Sin(_frame * 0.2), 0, 0);
            _swinging.Apply(_pose, new double3(0, -9.81, 0), kind == Kind.Tail ? default : kind == Kind.Cloak ? new double3(0, 0, 7) : new double3(5, 0, 0.5 * Math.Sin(_frame * 0.1)), 1.0 / 30);
        }
    }
}
