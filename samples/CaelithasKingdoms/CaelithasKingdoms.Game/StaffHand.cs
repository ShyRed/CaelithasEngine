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

// Where the hand holds a staff, from the shoulder and in lengths of the arm down to the wrist, so that it fits a child and a giant: further aside, ahead and up; and how far the staff's upper end leans off the head, in radians. The
// foot stands where that puts it.
internal readonly record struct StaffStand(float Aside, float Ahead, float Over, float Leans);

// Somebody of any build who stands with a staff beside them: its foot on the ground, the right hand round it at the shoulder's height, the elbow low (docs/design/staffs.md). The staff stays where it stands and the hand keeps to
// it, however the body sways: play Arm on a layer, then put this over the pose, and draw the staff as Staff says then.
internal sealed class StaffHand
{
    // How far off the middle finger's knuckle the staff's surface is, out of the palm and towards the fingertips, in metres; and how far out of the palm it lies at the little finger's side. In a glove, with HandPose.Pole.
    private const float Palm = 0.0273f;
    private const float Along = 0.0145f;
    private const float Across = 0.15f;

    // How much a forearm that isn't upright counts against a bent wrist: so much that the wrist gives up to about 10 degrees for it.
    private const float Steep = 0.04f;

    // How far the elbow may stand off the body, from straight down, in radians.
    private const float MostOut = 0.9f;

    private readonly Reach _arm;
    private readonly StaffStand _stand;
    private readonly Vector3 _place;
    private readonly int _hand;

    // What stands off the staff in the fist, from the wrist at rest, and where it points as he takes hold: how far the fist has turned the staff.
    private readonly Vector3 _off;
    private readonly Vector3 _pointed;
    private doubleQuat _stood;

    // radius: the staff's where it is held (RadiusOf), in metres.
    public StaffHand(Human human, float radius, StaffStand? stand = null)
    {
        var fist = HandPose.Pole;
        _stand = stand ?? Beside;
        _place = Place(human, _stand);
        var (wrist, index, middle) = (At(HumanoidBones.RightHand), At(HumanoidBones.RightIndexProximal), At(HumanoidBones.RightMiddleProximal));
        var along = Vector3.Normalize(middle - wrist);
        Stick = Vector3.Normalize(Vector3.Normalize(index - middle) - (Vector3.UnitX * Across) + (along * MathF.Tan(fist.Slant)));
        Grip = middle - wrist + new Vector3(Palm + radius, Along, 0);

        // As it will stand on level ground.
        var way = Way;
        var (upper, lower, hand, bend) = Straightest(At(HumanoidBones.RightUpperArm), At(HumanoidBones.RightLowerArm), wrist, _place, way);
        _hand = human.Names.IndexOf(HumanoidBones.RightHand);
        _off = Vector3.Normalize(along - (Stick * Vector3.Dot(along, Stick)));
        _pointed = Vector3.Transform(_off, hand);
        var draft = new ClipDraft("staff arm", seconds: 1).Turn(HumanoidBones.RightUpperArm, 0, upper).Turn(HumanoidBones.RightLowerArm, 0, Quaternion.Conjugate(upper) * lower).Turn(HumanoidBones.RightHand, 0, Quaternion.Conjugate(lower) * hand);
        Arm = fist.AddTo(draft, 0, human.Skeleton, human.Names, isLeft: false).Build();
        _arm = new Reach(human.Skeleton, human.Names, new ReachPlan(HumanoidBones.RightUpperArm, HumanoidBones.RightHand, Grip) { Front = Stick, Bend = bend });

        Vector3 At(string bone) => human.Skeleton.Bones[human.Names.IndexOf(bone)].Position;
    }

    // As two halberdiers in a photograph of 1930 stand (docs/design/staffs.md).
    public static StaffStand Beside { get; } = new(Aside: 0.4f, Ahead: 0.66f, Over: 0.08f, Leans: 0.12f);

    // The arm where it will be, and the fist closed round the staff, for a layer on the right upper arm.
    public Clip Arm { get; }

    // From the wrist, at rest: the middle of the staff in the fist, and the way it lies there.
    public Vector3 Grip { get; }

    public Vector3 Stick { get; }

    private Vector3 Way => Vector3.Normalize(new Vector3(-_stand.Leans, 1, 0));

    // How thick a staff is where somebody holds it, as a radius in metres: for the fist.
    public static float RadiusOf(in StaffRecipe staff, Human human) => staff.RadiusAt(Place(human, Beside).Y);

    // Where the staff's foot stands, from the body's centre in the body-fixed frame, and its turn: its blade looks ahead.
    public (double3 Foot, doubleQuat Turn) Staff { get; private set; }

    // Sets the staff on the ground beside whoever stands so and faces that way, and the hand to it at once.
    public void Stand(Pose pose, double3 heading, ISurface ground)
    {
        var up = pose.Origin * (1 / pose.Origin.Length());
        var ahead = heading - (up * double3.Dot(heading, up));
        ahead *= 1 / ahead.Length();
        var left = double3.Cross(up, ahead);
        var over = pose.Origin + (left * (_place.X - (Way.X / Way.Y * _place.Y))) + (ahead * _place.Z);
        var direction = over * (1 / over.Length());
        var foot = direction * (ground.Radius + ground.Sample(direction).Height);
        var on = foot - pose.Origin;
        var from = new Vector3((float)double3.Dot(on, left), (float)double3.Dot(on, up), (float)double3.Dot(on, ahead));
        _arm.Go(from + (Way * ((_place.Y - from.Y) / Way.Y)), Way, fade: 0);
        _stood = Rotation.Compose(pose.Axes, Rotation.About(new double3(0, 0, 1), Math.Atan(_stand.Leans)));
        Staff = (foot, _stood);
    }

    // The hand to the staff, which stays where it stands. By how little an arm that sways turns the fist about it, the staff turns along: nobody's hand slips round what it holds.
    [HotPath]
    public void Apply(Pose pose, double seconds)
    {
        _arm.Apply(pose, seconds);
        var points = Vector3.Transform(_off, pose.Bones[_hand].Rotation);
        var turned = Math.Atan2(Vector3.Dot(Vector3.Cross(_pointed, points), Way), Vector3.Dot(_pointed, points));
        Staff = (Staff.Foot, Rotation.Compose(_stood, Rotation.About(new double3(0, 1, 0), turned)));
    }

    // Where the hand holds it, from between the feet.
    private static Vector3 Place(Human human, StaffStand stand)
    {
        var (shoulder, elbow, wrist) = (At(HumanoidBones.RightUpperArm), At(HumanoidBones.RightLowerArm), At(HumanoidBones.RightHand));
        return shoulder + (new Vector3(-stand.Aside, stand.Over, stand.Ahead) * (Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist)));

        Vector3 At(string bone) => human.Skeleton.Bones[human.Names.IndexOf(bone)].Position;
    }

    // A fist round a staff may still turn about it, and the elbow about the line from shoulder to wrist. Of all such arms the one whose wrist is nearly straight and whose forearm is steep, the elbow rather low than out: each bone's turn from rest, and which way the
    // elbow stands off that line. shoulder, elbow, wrist: at rest. place, way: the staff's in the fist.
    private (Quaternion Upper, Quaternion Lower, Quaternion Hand, Vector3 Bend) Straightest(Vector3 shoulder, Vector3 elbow, Vector3 wrist, Vector3 place, Vector3 way)
    {
        var (a, b) = (elbow - shoulder, wrist - elbow);
        var closed = Between(Stick, way);
        var (least, best) = (float.MaxValue, (Quaternion.Identity, Quaternion.Identity, Quaternion.Identity, -Vector3.UnitY));
        for (var turn = 0; turn < 360; turn++)
        {
            var hand = Quaternion.CreateFromAxisAngle(way, MathF.Tau * turn / 360) * closed;
            var end = place - Vector3.Transform(Grip, hand);
            if (Vector3.Distance(shoulder, end) > 0.98f * (a.Length() + b.Length()))
            {
                continue;
            }

            for (var out_ = 0f; out_ <= MostOut; out_ += 0.05f)
            {
                var (sin, cos) = MathF.SinCos(out_);
                var (middle, _) = TwoBoneIk.Solve(shoulder, end, new Vector3(-sin, -cos, 0), a.Length(), b.Length());
                var bent = Angle(end - middle, Vector3.Transform(b, hand));

                // An elbow is a hinge, and a forearm turns about its own length: by a quarter without effort.
                var hinge = Vector3.Normalize(Vector3.Cross(middle - shoulder, end - middle));
                var (upper, lower) = (Framed(a, -Vector3.UnitX, middle - shoulder, hinge), Framed(b, -Vector3.UnitX, end - middle, hinge));
                var left = Quaternion.Conjugate(lower) * hand;
                var axis = Vector3.Normalize(b);
                var rolled = 2 * MathF.Atan2(Vector3.Dot(new Vector3(left.X, left.Y, left.Z), axis), left.W);
                rolled = MathF.IEEERemainder(rolled, MathF.Tau);
                var steep = Angle(end - middle, Vector3.UnitY);
                var cost = (bent * bent) + (Steep * steep * steep) + (0.03f * out_ * out_) + (0.5f * MathF.Pow(MathF.Max(MathF.Abs(rolled) - 1.3f, 0), 2));
                if (cost < least)
                {
                    // Half of the roll in the forearm, the rest at the wrist, so that no sleeve is wrung.
                    var line = Vector3.Normalize(end - shoulder);
                    var off = middle - shoulder;
                    (least, best) = (cost, (upper, lower * Quaternion.CreateFromAxisAngle(axis, rolled / 2), hand, Vector3.Normalize(off - (line * Vector3.Dot(off, line)))));
                }
            }
        }

        return best;
    }

    // The turn that takes one way to another, and what stands across the first as far as it can to what stands across the second.
    private static Quaternion Framed(Vector3 from, Vector3 across, Vector3 to, Vector3 toAcross)
    {
        var turn = Between(from, to);
        var (axis, side) = (Vector3.Normalize(to), Vector3.Transform(across, turn));
        (side, toAcross) = (side - (axis * Vector3.Dot(side, axis)), toAcross - (axis * Vector3.Dot(toAcross, axis)));
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(axis, MathF.Atan2(Vector3.Dot(Vector3.Cross(side, toAcross), axis), Vector3.Dot(side, toAcross))) * turn);
    }

    // The shortest turn from one way to another. No arm here points right against where it hangs.
    private static Quaternion Between(Vector3 from, Vector3 to)
    {
        (from, to) = (Vector3.Normalize(from), Vector3.Normalize(to));
        return Quaternion.Normalize(new Quaternion(Vector3.Cross(from, to), 1 + Vector3.Dot(from, to)));
    }

    private static float Angle(Vector3 from, Vector3 to) => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(from), Vector3.Normalize(to)), -1, 1));
}
