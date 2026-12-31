using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Humans;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// Somebody of any build who stands with a staff beside them: its foot on the ground, the right hand round it at the shoulder's height, the elbow out (docs/design/staffs.md). The staff stays where it stands and the hand keeps to
// it, however the body sways: put it over a pose after gait, rest and layers. The fist is a TorchHand's.
internal sealed class StaffHand
{
    // Where the staff's foot stands from between the feet, and how far its upper end leans off the head, for somebody 1.8 m tall: to the right, ahead, and in radians.
    private const float Aside = 0.43f;
    private const float Ahead = 0.39f;
    private const float Leans = 0.05f;
    private const float Tall = 1.8f;

    // How high the hand holds it, as a share of how high the eyes are.
    private const float Grips = 0.79f;

    private readonly Reach _arm;
    private readonly float _size;
    private readonly float _eyes;
    public StaffHand(Human human, TorchHand fist)
    {
        (_size, _eyes) = (human.Height / Tall, human.EyeHeight);
        _arm = new Reach(human.Skeleton, human.Names, new ReachPlan(HumanoidBones.RightUpperArm, HumanoidBones.RightHand, fist.Grip) { Front = fist.Stick, Bend = new Vector3(-0.45f, -0.9f, 0) });
    }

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
}
