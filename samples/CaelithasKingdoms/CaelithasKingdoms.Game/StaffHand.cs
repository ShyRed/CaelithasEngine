using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Procedural.Staffs;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// Somebody of any build who stands with a staff beside them: its foot on the ground, the right hand round it at the shoulder's height, the elbow out (docs/design/staffs.md). The staff stays where it stands and the hand keeps to
// it, however the body sways: play Arm on a layer, then put this over the pose.
internal sealed class StaffHand
{
    // Where the staff's foot stands from between the feet, and how far its upper end leans off the head, for somebody 1.8 m tall: to the right, ahead, and in radians.
    private const float Aside = 0.43f;
    private const float Ahead = 0.39f;
    private const float Leans = 0.05f;
    private const float Tall = 1.8f;

    // How high the hand holds it, as a share of how high the eyes are.
    private const float Grips = 0.79f;

    // Half as thick as a finger, and as a palm in a glove with the bones in it, in metres.
    private const float Finger = 0.01f;
    private const float Palm = 0.028f;

    // How far the staff lies across the palm, out of it at the little finger's side: square to the hand it would go through ring and little finger, or the first ones would float off it.
    private const float Across = 0.21f;

    private readonly Reach _arm;
    private readonly float _size;
    private readonly float _eyes;

    // radius: the staff's where it is held (RadiusOf), in metres.
    public StaffHand(Human human, float radius)
    {
        var (wrist, index, middle) = (At(HumanoidBones.RightHand), At(HumanoidBones.RightIndexProximal), At(HumanoidBones.RightMiddleProximal));
        (_size, _eyes) = (human.Height / Tall, human.EyeHeight);
        Stick = Vector3.Normalize(Vector3.Normalize(index - middle) - (Vector3.UnitX * Across));
        Grip = middle - wrist + new Vector3(Palm + radius, 0.004f, 0);
        Arm = Holding(human, radius);
        _arm = new Reach(human.Skeleton, human.Names, new ReachPlan(HumanoidBones.RightUpperArm, HumanoidBones.RightHand, Grip) { Front = Stick, Bend = new Vector3(-0.45f, -0.9f, 0) });

        Vector3 At(string bone) => human.Skeleton.Bones[human.Names.IndexOf(bone)].Position;
    }

    // The arm about where it will be, and the fist closed round the staff, for a layer on the right upper arm.
    public Clip Arm { get; }

    // From the wrist, at rest: the middle of the staff in the fist, and the way it lies there.
    public Vector3 Grip { get; }

    public Vector3 Stick { get; }

    // How thick a staff is where somebody holds it, as a radius in metres: for the fist.
    public static float RadiusOf(in StaffRecipe staff, Human human) => staff.RadiusAt(Grips * human.EyeHeight);

    // Where the staff's foot stands, from the body's centre in the body-fixed frame, and its turn: its blade looks ahead.
    public (double3 Foot, doubleQuat Turn) Staff { get; private set; }

    // Sets the staff on the ground beside whoever stands so and faces that way, and the hand to it at once.
    public void Stand(Pose pose, double3 heading, ISurface ground)
    {
        var up = pose.Origin * (1 / pose.Origin.Length());
        var ahead = heading - (up * double3.Dot(heading, up));
        ahead *= 1 / ahead.Length();
        var left = double3.Cross(up, ahead);
        var over = pose.Origin - (left * (Aside * _size)) + (ahead * (Ahead * _size));
        var direction = over * (1 / over.Length());
        var foot = direction * (ground.Radius + ground.Sample(direction).Height);
        var on = foot - pose.Origin;
        var from = new Vector3((float)double3.Dot(on, left), (float)double3.Dot(on, up), (float)double3.Dot(on, ahead));
        var way = Vector3.Normalize(new Vector3(-Leans, 1, 0));
        _arm.Go(from + (way * ((Grips * _eyes) - from.Y)), way, fade: 0);
        Staff = (foot, Rotation.Compose(pose.Axes, Rotation.About(new double3(0, 0, 1), Math.Atan(Leans))));
    }

    // The hand to the staff, which stays where it stands.
    [HotPath]
    public void Apply(Pose pose, double seconds) => _arm.Apply(pose, seconds);

    // Fitted to the skin of a gloved hand, on sticks of 13 to 18 mm: fingertips and thumb lie on it, and nothing goes deeper into it than leather gives way, about 4 mm. A bare thumb goes 7 mm into the thickest. A finger's bones lie round a stick as the
    // sides of a polygon do, which turns less from one to the next the thicker it is.
    private static Clip Holding(Human human, float radius)
    {
        var fist = new HandPose { Knuckles = 0.5f, MiddleJoints = Turned(0.84f), EndJoints = Turned(0.91f), Thumb = new Vector3(0.71f, -0.05f, 0.85f), ThumbJoints = 0.07f };
        var draft = new ClipDraft("staff arm", seconds: 1)
            .Turn(HumanoidBones.RightUpperArm, 0, About(Vector3.UnitZ, -0.3f) * About(Vector3.UnitX, -0.9f))
            .Turn(HumanoidBones.RightLowerArm, 0, About(Vector3.UnitX, -0.85f))
            .Turn(HumanoidBones.RightHand, 0, About(Vector3.UnitX, 0.6f) * About(Vector3.UnitY, -0.3f));
        return fist.AddTo(draft, 0, human.Skeleton, human.Names, isLeft: false).Build();

        // By how far it bends round one of 18 mm.
        float Turned(float bend) => 2 * MathF.Atan(MathF.Tan(bend / 2) * (Finger + 0.018f) / (Finger + radius));

        static Quaternion About(Vector3 axis, float angle) => Quaternion.CreateFromAxisAngle(axis, angle);
    }
}
