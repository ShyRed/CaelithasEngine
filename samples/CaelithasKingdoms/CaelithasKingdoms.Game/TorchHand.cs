using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;

namespace CaelithasKingdoms.Game;

// How a person of any build carries a torch in the right hand: how the arm is held and the fist closed, worked out from the hand's own joints, and where the torch is then.
internal sealed class TorchHand
{
    // How far above the fist the flame begins, along the stick, in metres.
    private const double FlameAboveFist = 0.39;

    private readonly int _hand;

    // From the wrist, at rest: the middle of the stick in the fist, and the way the stick lies across the palm.
    private readonly Vector3 _grip;
    private readonly Vector3 _stick;

    public TorchHand(Human human)
    {
        var (wrist, index, middle) = (At(HumanoidBones.RightHand), At(HumanoidBones.RightIndexProximal), At(HumanoidBones.RightMiddleProximal));
        _hand = human.Names.IndexOf(HumanoidBones.RightHand);
        _stick = Vector3.Normalize(index - middle);

        // Off the middle finger's knuckle into the palm and a little towards the wrist, as thick as stick and finger are.
        _grip = middle - wrist + new Vector3(0.025f, 0.011f, 0);
        Arm = Holding(_stick);

        Vector3 At(string bone) => human.Skeleton.Bones[human.Names.IndexOf(bone)].Position;
    }

    // For a layer on the right upper arm.
    public Clip Arm { get; }

    // Where the flame begins and which way the torch points, in the pose's body-fixed frame.
    [HotPath]
    public (double3 Flame, double3 Way) Hold(Pose pose)
    {
        var fist = pose.Place(_hand, _grip, Quaternion.Identity).Position;
        var way = pose.Place(_hand, _grip + _stick, Quaternion.Identity).Position - fist;
        way *= 1 / way.Length();
        return (fist + (way * FlameAboveFist), way);
    }

    // The right arm with a torch: the upper arm ahead and a little out, the forearm nearly level, the stick upright and leaning off the head, the fist closed round it.
    // knuckles: the line the fingers bend about, from the little finger's side to the index finger's.
    private static Clip Holding(Vector3 knuckles)
    {
        var draft = new ClipDraft("torch arm", seconds: 1);
        Turn("UpperArm", About(Vector3.UnitZ, -0.3f) * About(Vector3.UnitX, -0.9f));
        Turn("LowerArm", About(Vector3.UnitX, -0.85f));
        Turn("Hand", About(Vector3.UnitX, 0.6f) * About(Vector3.UnitY, -0.3f));
        foreach (var finger in (string[])["Index", "Middle"])
        {
            // At rest they are half bent already.
            Turn(finger + "Proximal", About(knuckles, -0.05f));
            Turn(finger + "Intermediate", About(knuckles, 0.9f));
            Turn(finger + "Distal", About(knuckles, 1.05f));
        }

        // Across the palm, then down over the stick.
        Turn("ThumbMetacarpal", About(Vector3.UnitY, 0.7f) * About(Vector3.UnitX, 0.2f));
        Turn("ThumbProximal", About(Vector3.UnitX, 0.6f));
        Turn("ThumbDistal", About(Vector3.UnitX, 0.6f));
        return draft.Build();

        void Turn(string bone, Quaternion turn) => draft.Turn("right" + bone, 0, turn);

        static Quaternion About(Vector3 axis, float angle) => Quaternion.CreateFromAxisAngle(axis, angle);
    }
}
