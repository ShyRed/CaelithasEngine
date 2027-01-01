using System.Numerics;

namespace CaelithasEngine.Animation;

// Getting onto a back with a leg over it, and off again (SeatOver): one way, run through ahead or back, so that who changes their mind half way goes back along it. All places here are from the seat, in metres, X away from
// the side one gets on by, Y up and Z ahead: getting on at the right is the same mirrored.
public sealed partial class Seated
{
    // When each part of it is, from 0, where one stands, to 1, on the seat.
    private const float Lifts = 0.04f;
    private const float Steps = 0.27f;
    private const float Springs = 0.38f;
    private const float Lands = 0.96f;

    // How straight the leg in the iron gets as one stands in it, and how near the other one comes to straight as it swings.
    private const float Stretched = 0.95f;

    // How far the sole that swings over keeps off what it passes, in metres.
    private const float OverRoom = 0.14f;

    // How quickly the speed along the way changes, a second.
    private const double Eases = 4.5;

    // How high a foot gets up from the ground, its ankle as a share of how high the hips are: a little over them, on the other foot's toes.
    private const float StepsUp = 1.12f;

    private double _way;
    private double _waySpeed;

    private SeatOver? WayOver => Seat.Exits[Exit].Over;

    private void AdvanceOver(double seconds)
    {
        var goal = _doing == Doing.SitsDown ? 1 / Math.Max(Seat.Moves.Over, 1e-3) : -1 / Math.Max(Seat.Moves.Back, 1e-3);
        var left = Math.Exp(-Eases * seconds);
        var (speed, off) = (goal + ((_waySpeed - goal) * left), _waySpeed - goal);
        _way += (goal * seconds) + (off * (1 - left) / Eases);
        _waySpeed = speed;
        if (_doing == Doing.SitsDown && _way >= 1)
        {
            (_doing, _way, _waySpeed, _since) = (Doing.Sits, 1, 0, Yielded);
            if (_then >= 0)
            {
                Rise(_then);
            }
        }
        else if (_doing == Doing.GetsUp && _way <= 0)
        {
            (_doing, _way, _waySpeed, Share) = (Doing.Stands, 0, 0, 0);
        }
    }

    // The leg of the side one gets on by: the first one at the left.
    private int NearLeg(in SeatExit exit) => Vector3.Dot(exit.At!.Value - Seat.At, Vector3.Cross(Vector3.UnitY, Seat.Facing)) < 0 ? 1 : 0;

    private void Climb(Pose pose, Span<BoneTransform> bones, SeatOver over, Quaternion yaw, Vector3 hips, Vector3 sits, in Frame frame)
    {
        var u = (float)_way;
        var near = NearLeg(Seat.Exits[Exit]);
        var (far, side) = (1 - near, near == 0 ? 1f : -1f);
        var top = sits - new Vector3(0, Under, 0);
        var back = Quaternion.Conjugate(yaw);
        var turn = frame.Turn;

        Vector3 In(Vector3 place)
        {
            var way = Vector3.Transform(place - top, back);
            return way with { X = way.X * side };
        }

        Vector3 Out(Vector3 place) => top + Vector3.Transform(place with { X = place.X * side }, yaw);

        // What stays: where hips and feet stand, and where they come to. Ankles, as legs bend to them.
        var (nearLeg, farLeg) = (_skeleton.Legs[near], _skeleton.Legs[far]);
        var (length, size) = (_legs.Length(near), _size);
        var (stands, onSeat) = (In(hips), In(sits));
        var (nearFrom, farFrom) = (_from[nearLeg.Foot], _from[farLeg.Foot]);
        var (nearTo, farTo) = (frame.Out(_held[near]), frame.Out(_held[far]));
        var (nearStood, farStood, iron, farIron) = (In(nearFrom.Position), In(farFrom.Position), In(nearTo.Position), In(farTo.Position));
        var half = MathF.Abs(Hip(nearLeg).X);

        // Hips: over the foot that stays, a little down before the spring, up beside the back until the leg in the iron is straight, over it, and down.
        var (ankle, clear) = (_skeleton.Bones[farLeg.Foot].Position.Y, over.Clear + OverRoom);
        var beside = over.Wide + (0.15f * size);
        float High(float x, float z) => iron.Y + MathF.Sqrt(MathF.Max(Square(Stretched * length) - Square(MathF.Abs(iron.X - x) - (half * 0.6f)) - Square(iron.Z - z), 0.2f * length * length));
        var gathers = Vector3.Lerp(stands, new Vector3(beside + (0.12f * size), stands.Y, iron.Z - (0.06f * size)), 0.75f) - new Vector3(0, 0.04f * size, 0);
        Vector3 On(float x, float z) => new(x, High(x, z), z);
        ReadOnlySpan<float> hipsAt = [0, 0.2f, Springs - 0.03f, 0.55f, 0.62f, 0.7f, 0.82f, 1];
        ReadOnlySpan<Vector3> hipsTo =
        [
            stands, Vector3.Lerp(stands, gathers, 0.55f) + new Vector3(0, 0.03f * size, 0), gathers,
            On(beside, iron.Z - (0.05f * size)), On(beside * 0.68f, iron.Z - (0.01f * size)), On(beside * 0.3f, iron.Z), Vector3.Lerp(onSeat, On(0, 0), 0.5f), onSeat,
        ];

        // Never further from the iron than the leg is long, or the foot would leave it.
        var up = Spline(hipsAt, hipsTo, u);
        if (u > Steps)
        {
            var most = iron.Y + MathF.Sqrt(MathF.Max(Square(0.998f * length) - Square(MathF.Abs(iron.X - up.X) - (half * 0.6f)) - Square(iron.Z - up.Z), 0.1f * length * length));
            up.Y = MathF.Min(up.Y, most);
        }

        var middle = Out(up);

        // Which way the pelvis faces, and how far the trunk leans ahead and to the near side.
        var stood = Vector3.Transform(Vector3.UnitZ, back);
        var facing = MathF.Atan2(stood.X * side, stood.Z);
        ReadOnlySpan<float> turnsAt = [0, 0.3f, 0.54f, 0.68f, 0.82f, 1];
        ReadOnlySpan<Vector3> turnsTo = [new(facing, 0, 0), new(facing * 0.95f, 0.26f, 0), new(facing * 0.5f, 0.98f, 0.05f), new(facing * 0.16f, 0.92f, 0.28f), new(0, 0.42f, 0.1f), default];
        var turns = Spline(turnsAt, turnsTo, u);
        var share = Over(u, 0.6f, 1);
        var pelvis = yaw * Quaternion.CreateFromAxisAngle(Vector3.UnitY, turns.X * side);
        Turn(bones, pelvis, turns.Y, -turns.Z * side, share, middle);

        // The near foot up into the iron, from outside; the far one beside it, straight back and up, over, and down on the other side.
        ReadOnlySpan<float> nearAt = [Lifts, 0.13f, 0.21f, Steps];
        ReadOnlySpan<Vector3> nearTos = [nearStood, Vector3.Lerp(nearStood, iron, 0.4f) + new Vector3(0.07f, 0.02f, 0) * size, Vector3.Lerp(nearStood, iron, 0.88f) + new Vector3(0.06f, 0.05f, -0.02f) * size, iron];
        var highest = clear + ankle;
        var outside = over.Wide + (0.13f * size);
        ReadOnlySpan<float> farAt = [Springs, 0.49f, 0.615f, 0.7f, 0.785f, 0.875f, Lands];
        var (hangs, lifts, crosses, falls) = (Spline(hipsAt, hipsTo, farAt[1]), Spline(hipsAt, hipsTo, farAt[2]), Spline(hipsAt, hipsTo, farAt[3]), Spline(hipsAt, hipsTo, farAt[4]));

        // How straight that leg is then, as a share of its length: it hangs straight, and its knee bends as the thigh leads over the back and the shank comes after it.
        ReadOnlySpan<Vector3> bends = [new(0.97f, 0, 0), new(0.96f, 0, 0), new(0.9f, 0, 0), new(0.82f, 0, 0), new(0.82f, 0, 0), new(0.85f, 0, 0), new(0.8f, 0, 0)];
        Vector3 Behind(Vector3 hip, float x, float y, float straight) => new(x, y, hip.Z - MathF.Sqrt(MathF.Max(Square(straight * length) - Square(hip.X - x) - Square(hip.Y - y), 0.02f * length * length)));
        ReadOnlySpan<Vector3> farTos =
        [
            farStood, hangs + new Vector3(0.05f * size, -0.95f * length, -0.14f * size), Behind(lifts, outside, highest - (0.04f * size), bends[2].X), Behind(crosses, 0.03f, highest + (0.05f * size), bends[3].X),
            Behind(falls, -outside, highest - (0.05f * size), bends[4].X), new(-outside - (0.05f * size), farIron.Y + (0.14f * size), farIron.Z - (0.2f * size)), farIron,
        ];
        Foot(bones, near, nearFrom, nearTo, Out(Spline(nearAt, nearTos, u)), _feet[near] = Over(u, Lifts, Steps), 0, 0);
        var swings = MathF.Min(Over(u, Springs, 0.55f), 1 - Over(u, 0.78f, Lands));
        Foot(bones, far, farFrom, farTo, Out(Spline(farAt, farTos, u)), _feet[far] = Over(u, 0.6f, Lands), swings, Spline(farAt, bends, u).X);
        CarryLegs(bones);

        void Foot(Span<BoneTransform> bones, int i, in BoneTransform from, in BoneTransform to, Vector3 place, float gone, float free, float straight)
        {
            var leg = _skeleton.Legs[i];
            var hip = bones[leg.Upper].Position;
            var way = place - hip;
            var stretch = way.Length() / (0.995f * length);
            way = stretch > 1 ? way / stretch : way / MathF.Max(stretch, 0.1f) * MathF.Max(stretch, straight * free);
            var down = Vector3.Normalize(way);

            // A leg that swings takes its foot along, toes stretched; the front of the knee is where the pelvis faces, turned with the leg.
            var along = Between(-Vector3.UnitY, down);
            var foot = Quaternion.Slerp(Quaternion.Slerp(from.Rotation, to.Rotation, gone), Quaternion.Normalize(along * pelvis * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f)), free);
            var faces = Vector3.Transform(Vector3.Normalize(new Vector3(MathF.Sign(Hip(leg).X) * 0.25f, 0, 1)), along * pelvis);

            // Beside the back a knee points ahead along it and not into it; as the leg swings it points to the far side, or it would hang down into the croup.
            var level = Math.Clamp(1.15f + down.Y, 0, 1);
            var clears = i == near ? Vector3.Transform(new Vector3(0.35f * side, 0.9f, 0.8f), yaw) : Vector3.Transform(new Vector3(-1.2f * level * side, 0.1f, 1 - (0.65f * level)), yaw);
            var pole = Vector3.Lerp(faces, Vector3.Normalize(clears), i == near ? gone * 0.8f : free);
            var bent = Vector3.Normalize(Vector3.Transform(Vector3.Normalize(leg.Pole), yaw) + new Vector3(0, 1.2f, 0) + (Vector3.Transform(new Vector3(Hip(leg).X, 0, 0), yaw) * (1.2f / _size)));
            _legs.BendOn(i, bones, new BoneTransform(hip + way, Quaternion.Normalize(foot)), Vector3.Lerp(pole, bent, share));
        }

        // Each hand at its hold, and then at what the seat has for it.
        for (var hand = 0; hand < 2; hand++)
        {
            if (_arms[hand] is not { } arm)
            {
                continue;
            }

            var isNear = hand == near;
            var (sat, satFaces) = HandOf(bones, hand, yaw, frame);
            var takes = Over(u, isNear ? 0.72f : 0.66f, isNear ? 0.97f : 0.9f);
            _hands[hand] = takes;
            var held = sat;
            var holds = takes;
            if (over.Holds.Length > (isNear ? 0 : 1))
            {
                held = Vector3.Lerp(frame.At + Vector3.Transform(over.Holds[isNear ? 0 : 1].At, turn), sat, takes) + new Vector3(0, 0.05f * size * MathF.Sin(MathF.PI * takes), 0);
                holds = Over(u, 0.01f, isNear ? 0.2f : 0.26f);
            }

            if (holds > 0)
            {
                arm.Hold(held, takes > 0.5f ? satFaces : null, holds);
                arm.Apply(pose, 0);
            }
        }

        Share = Over(u, 0.4f, 1);
    }

    // Turns pelvis, back and head over where it faces, and puts the hips' middle where it goes.
    private void Turn(Span<BoneTransform> bones, Quaternion facing, float ahead, float aside, float share, Vector3 middle)
    {
        var rest = _skeleton.Bones;
        for (var i = 0; i < bones.Length; i++)
        {
            var along = _along[i];
            if (along < 0)
            {
                _deltas[i] = _isArm[i] ? Quaternion.Normalize(_deltas[rest[i].Parent] * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.8f * ahead)) : _deltas[rest[i].Parent];
            }
            else
            {
                var (low, high) = (Math.Clamp(along, 0, 1), Math.Clamp(along - 1, 0, 1));
                var tips = Mix(1, TipsChest, 0);
                var pitch = (Mix(0.9f, 1, 0.35f) * ahead) + (Mix(-Seat.Pelvis, Seat.Chest, 0) * share) + (Seat.Give is null ? _pitch.Value * share * tips : 0) + Mix(_gives, _leans, 0);
                _deltas[i] = Quaternion.Normalize(facing * About(new Vector3(pitch, 0, (Mix(1, 0.6f, 0.1f) * aside) + (_roll.Value * share * tips))));

                float Mix(float pelvis, float chest, float head) => ((pelvis + ((chest - pelvis) * low)) * (1 - high)) + (head * high);
            }

            var turn = Quaternion.Normalize(_deltas[i] * _from[i].Rotation);
            var place = i == 0 ? middle - Vector3.Transform(_hipsToMiddle, turn) : bones[rest[i].Parent].Position + Vector3.Transform(_from[i].Position - _from[rest[i].Parent].Position, _deltas[rest[i].Parent]);
            bones[i] = new BoneTransform(place, turn);
        }
    }

    private static float Square(float x) => x * x;

    // The shortest turn from one way to another.
    private static Quaternion Between(Vector3 from, Vector3 to)
    {
        var w = 1 + Vector3.Dot(from, to);
        return w < 1e-4f ? Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI) : Quaternion.Normalize(new Quaternion(Vector3.Cross(from, to), w));
    }

    // A curve through places at their times whose speed and push never jump, at rest at both ends and beyond them.
    private static Vector3 Spline(ReadOnlySpan<float> at, ReadOnlySpan<Vector3> to, float u)
    {
        var n = at.Length;
        if (u <= at[0] || u >= at[n - 1])
        {
            return u <= at[0] ? to[0] : to[n - 1];
        }

        // The pushes at the places, by the usual three-diagonal sweep.
        Span<float> shares = stackalloc float[n];
        Span<Vector3> pushes = stackalloc Vector3[n];
        for (var i = 0; i < n; i++)
        {
            var (before, after) = (i > 0 ? at[i] - at[i - 1] : 0, i < n - 1 ? at[i + 1] - at[i] : 0);
            var bend = (i < n - 1 ? (to[i + 1] - to[i]) / after : default) - (i > 0 ? (to[i] - to[i - 1]) / before : default);
            var pivot = (2 * (before + after)) - (i > 0 ? before * shares[i - 1] : 0);
            shares[i] = after / pivot;
            pushes[i] = ((6 * bend) - (i > 0 ? before * pushes[i - 1] : default)) / pivot;
        }

        for (var i = n - 2; i >= 0; i--)
        {
            pushes[i] -= shares[i] * pushes[i + 1];
        }

        var k = 0;
        while (u > at[k + 1])
        {
            k++;
        }

        var (wide, a, b) = (at[k + 1] - at[k], at[k + 1] - u, u - at[k]);
        return (((pushes[k] * (a * a * a)) + (pushes[k + 1] * (b * b * b))) / (6 * wide)) + (((to[k] / wide) - (pushes[k] * wide / 6)) * a) + (((to[k + 1] / wide) - (pushes[k + 1] * wide / 6)) * b);
    }
}
