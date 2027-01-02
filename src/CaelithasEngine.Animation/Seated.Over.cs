using System.Numerics;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation;

// Getting onto a back with a leg over it, and off again (SeatOver): one way, run through ahead or back, so that who changes their mind half way goes back along it. All places here are from the seat, in metres, X away from
// the side one gets on by, Y up and Z ahead: getting on at the right is the same mirrored.
public sealed partial class Seated
{
    // How straight the leg in the iron gets as one stands in it.
    private const float Stretched = 0.95f;

    // How far the knee's and the ankle's joints stay over what the leg passes, in metres: about as thick as it is there, and a little.
    private const float KneeOver = 0.11f;
    private const float AnkleOver = 0.09f;

    // How long a leg is, as a share of straight, from where on its foot trails, and at most: 0.994 is a knee bent by some 12 degrees. And how far its ankle is behind the ball of the foot, in metres.
    private const float Trails = 0.92f;
    private const float Locks = 0.994f;
    private const float HeelToBall = 0.13f;

    // How quickly the speed along the way changes, a second.
    private const double Eases = 4.5;

    // How high a foot gets up from the ground, its ankle as a share of how high the hips are: a little over them, on the other foot's toes.
    private const float StepsUp = 1.12f;

    // How far along the way, in seconds of getting on, and how fast it goes: 1 on the way up.
    private double _way;
    private double _waySpeed;

    private SeatOver? WayOver => Seat.Exits[Exit].Over;

    private void AdvanceOver(double seconds)
    {
        var all = Seat.Moves.Over.Seconds;
        var goal = _doing == Doing.SitsDown ? 1 : -all / Math.Max(Seat.Moves.Back, 1e-3);
        var left = Math.Exp(-Eases * seconds);
        var (speed, off) = (goal + ((_waySpeed - goal) * left), _waySpeed - goal);
        _way += (goal * seconds) + (off * (1 - left) / Eases);
        _waySpeed = speed;
        if (_doing == Doing.SitsDown && _way >= all)
        {
            (_doing, _way, _waySpeed, _since) = (Doing.Sits, all, 0, Yielded);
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

    // How far they are on their way from the iron to the seat, from 0 to 1.
    private float ShareOver()
    {
        var climb = Seat.Moves.Over;
        return Over((float)_way, climb.Step, climb.Step + climb.Spring + climb.Swing + climb.Fall);
    }

    private void Climb(Pose pose, Span<BoneTransform> bones, SeatOver over, Quaternion yaw, Vector3 hips, Vector3 sits, in Frame frame)
    {
        // When the foot is in its iron, the hips are up, the leg is over, one sits, and the other foot has found its iron, in seconds.
        var (t, climb) = ((float)_way, Seat.Moves.Over);
        var steps = climb.Step;
        var up = steps + climb.Spring;
        var overs = up + climb.Swing;
        var lands = overs + climb.Fall;
        var all = climb.Seconds;
        var leaves = steps + (0.25f * climb.Spring);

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
        var (nearStood, iron, farIron) = (In(nearFrom.Position), In(nearTo.Position), In(farTo.Position));
        var half = MathF.Abs(Hip(nearLeg).X);

        // Hips: over the foot that stays, a little down before the spring, up beside the back until the leg in the iron is straight, over it, and down.
        var beside = over.Wide + (0.15f * size);
        float High(float x, float z) => iron.Y + MathF.Sqrt(MathF.Max(Square(Stretched * length) - Square(MathF.Abs(iron.X - x) - (half * 0.6f)) - Square(iron.Z - z), 0.2f * length * length));
        var gathers = Vector3.Lerp(stands, new Vector3(beside + (0.12f * size), stands.Y, iron.Z - (0.06f * size)), 0.75f) - new Vector3(0, 0.04f * size, 0);
        Vector3 On(float x, float z) => new(x, High(x, z), z);
        ReadOnlySpan<float> hipsAt = [0, 0.7f * steps, steps + (0.04f * climb.Spring), up, up + (0.5f * climb.Swing), overs, lands];
        ReadOnlySpan<Vector3> hipsTo =
        [
            stands, Vector3.Lerp(stands, gathers, 0.55f), gathers,
            On(beside * 0.95f, iron.Z - (0.05f * size)), On(beside * 0.55f, iron.Z), Vector3.Lerp(onSeat, On(beside * 0.2f, iron.Z), 0.75f), onSeat,
        ];

        // Never further from the iron than the leg is long, or the foot would leave it.
        var hipsNow = Spline(hipsAt, hipsTo, t);
        if (t > steps)
        {
            var most = iron.Y + MathF.Sqrt(MathF.Max(Square(0.998f * length) - Square(MathF.Abs(iron.X - hipsNow.X) - (half * 0.6f)) - Square(iron.Z - hipsNow.Z), 0.1f * length * length));
            hipsNow.Y = MathF.Min(hipsNow.Y, most);
        }

        // Which way the pelvis faces, and how far the trunk leans ahead and to the near side.
        var stood = Vector3.Transform(Vector3.UnitZ, back);
        var facing = MathF.Atan2(stood.X * side, stood.Z);
        ReadOnlySpan<float> turnsAt = [0, steps, up, up + (0.5f * climb.Swing), overs, lands + (0.2f * climb.Find)];
        ReadOnlySpan<Vector3> turnsTo = [new(facing, 0, 0), new(facing * 0.95f, 0.26f, 0), new(facing * 0.5f, 0.8f, 0.05f), new(facing * 0.25f, 0.9f, 0.25f), new(facing * 0.05f, 0.6f, 0.15f), default];
        var turns = Spline(turnsAt, turnsTo, t);
        var share = Over(t, up, lands);
        var pelvis = yaw * Quaternion.CreateFromAxisAngle(Vector3.UnitY, turns.X * side);
        Turn(bones, pelvis, turns.Y, -turns.Z * side, share, Out(hipsNow));

        // The near foot up into the iron, from outside.
        ReadOnlySpan<float> nearAt = [0.12f * steps, 0.48f * steps, 0.78f * steps, steps];
        ReadOnlySpan<Vector3> nearTos = [nearStood, Vector3.Lerp(nearStood, iron, 0.4f) + (new Vector3(0.07f, 0.02f, 0) * size), Vector3.Lerp(nearStood, iron, 0.88f) + (new Vector3(0.06f, 0.05f, -0.02f) * size), iron];
        _feet[near] = Over(t, nearAt[0], steps);
        Near(bones, nearFrom, nearTo, Out(Spline(nearAt, nearTos, t)), _feet[near]);

        // The far leg by which way its thigh and its shank point, as filmed (docs/research/riding.md): it hangs straight beside the other; the thigh comes up behind and over with the shank folded after it, so the knee is over first;
        // the shank unfolds over the croup, the foot last; then all of it comes down along the far side, and the foot feels for its iron.
        var (thigh, shank) = (Vector3.Distance(_skeleton.Bones[farLeg.Lower].Position, _skeleton.Bones[farLeg.Upper].Position), 0f);
        shank = _legs.Length(far) - thigh;
        var farHip = bones[farLeg.Upper].Position;
        var seated = Out(onSeat) + Vector3.Transform(Hip(farLeg), yaw);
        var kneeSits = TwoBoneIk.Solve(seated, farTo.Position, Bent(farLeg), thigh, shank).Middle;
        Vector3 Local(Vector3 way)
        {
            var local = Vector3.Normalize(Vector3.Transform(way, back));
            return local with { X = local.X * side };
        }

        // No lower than what it passes, by where the hips are then.
        Vector3 Clears(Vector3 way, float from, float bone, float least) => Vector3.Normalize(way with { Y = MathF.Max(way.Y, (over.Clear + least - from) / bone) });
        var (halfway, late) = (Spline(hipsAt, hipsTo, up + (0.5f * climb.Swing)).Y, Spline(hipsAt, hipsTo, up + (0.75f * climb.Swing)).Y);
        var crosses = Clears(new Vector3(-0.35f, -0.05f, -0.93f), halfway, thigh, KneeOver * size);
        var follows = Clears(new Vector3(-0.62f, -0.3f, -0.72f), late, thigh, 0.3f * KneeOver * size);
        var folds = new Vector3(0.93f, 0.15f, -0.33f);
        var unfolds = Folded(follows, new Vector3(0.35f, 0.28f, -0.89f), 0.68f * climb.Bend);
        unfolds = Clears(unfolds, late + (follows.Y * thigh), shank, AnkleOver * size);
        ReadOnlySpan<float> legAt = [leaves, up, up + (0.25f * climb.Swing), up + (0.5f * climb.Swing), up + (0.75f * climb.Swing), overs, overs + (0.5f * climb.Fall), lands, lands + (0.5f * climb.Find), all - (0.05f * climb.Find)];
        ReadOnlySpan<Vector3> thighs =
        [
            Local(_from[farLeg.Lower].Position - _from[farLeg.Upper].Position), Vector3.Normalize(new(0.14f, -1, -0.06f)), Vector3.Normalize(new(0.16f, -0.5f, -0.86f)), crosses, follows, Vector3.Normalize(new(-0.62f, -0.52f, -0.58f)),
            Vector3.Normalize(new(-0.58f, -0.77f, -0.25f)), Vector3.Normalize(new(-0.6f, -0.76f, 0.2f)), Vector3.Normalize(Local(kneeSits - seated) + new Vector3(-0.1f, -0.06f, -0.1f)), Local(kneeSits - seated),
        ];
        ReadOnlySpan<Vector3> shanks =
        [
            Local(_from[farLeg.Foot].Position - _from[farLeg.Lower].Position), Vector3.Normalize(new(0.14f, -0.88f, -0.45f)), Folded(thighs[2], folds, 0.56f * climb.Bend), Folded(crosses, folds, climb.Bend), unfolds, Folded(thighs[5], new Vector3(0, 0.12f, -1), 0.28f * climb.Bend),
            Vector3.Normalize(new(-0.3f, -0.72f, -0.62f)), Vector3.Normalize(new(-0.22f, -0.9f, -0.36f)), Vector3.Normalize(Local(farTo.Position - kneeSits) + new Vector3(-0.06f, 0, -0.2f)), Local(farTo.Position - kneeSits),
        ];
        var (thighNow, shankNow) = (Vector3.Normalize(Spline(legAt, thighs, t)), Vector3.Normalize(Spline(legAt, shanks, t)));
        Vector3 Along(Vector3 way) => Vector3.Transform(way with { X = way.X * side }, yaw);
        var knee = farHip + (Along(thighNow) * thigh);
        var ankle = knee + (Along(shankNow) * shank);

        // It sets off from the ground and ends in the iron, both to the millimetre.
        var (free, ends) = (Over(t, leaves, leaves + (0.5f * climb.Spring)), Over(t, lands, all));

        // As the hips spring up the foot trails them, heel first, before the leg runs out of length: a knee that locks looks stiff, and would snap free.
        var stays = farFrom.Position - farHip;
        var reach = stays.Length() / length;
        var kept = reach > Trails ? Trails + ((Locks - Trails) * MathF.Tanh((reach - Trails) / (Locks - Trails))) : reach;
        kept = reach + ((kept - reach) * Over(t, 0, 0.45f * steps));
        var heel = MathF.Min((reach - kept) * length / (HeelToBall * size), 0.9f);
        ankle = Vector3.Lerp(Vector3.Lerp(farHip + (stays * (kept / reach)), ankle, free), farTo.Position, ends);
        _feet[far] = ends;
        var swung = Quaternion.Normalize(Between(-Vector3.UnitY, Along(shankNow)) * Quaternion.Slerp(pelvis, yaw, share) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f));
        var foot = Quaternion.Slerp(Quaternion.Slerp(farFrom.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitX, heel), swung, free), farTo.Rotation, Over(t, overs, all));
        var line = Vector3.Normalize(ankle - farHip);
        var bends = knee - farHip - (line * Vector3.Dot(knee - farHip, line));
        _legs.BendOn(far, bones, new BoneTransform(ankle, Quaternion.Normalize(foot)), Vector3.Lerp(bends * (1 / MathF.Max(bends.Length(), 1e-3f)), Bent(farLeg), ends));
        CarryLegs(bones);

        // Where a knee points on the seat.
        Vector3 Bent(in Leg leg) => Vector3.Normalize(Vector3.Transform(Vector3.Normalize(leg.Pole), yaw) + new Vector3(0, 1.2f, 0) + (Vector3.Transform(new Vector3(Hip(leg).X, 0, 0), yaw) * (1.2f / _size)));

        void Near(Span<BoneTransform> bones, in BoneTransform from, in BoneTransform to, Vector3 place, float gone)
        {
            var leg = _skeleton.Legs[near];
            var hip = bones[leg.Upper].Position;
            var way = place - hip;
            way /= MathF.Max(way.Length() / (0.995f * length), 1);

            // Beside the back a knee points ahead along it and not into it.
            var along = Between(-Vector3.UnitY, Vector3.Normalize(way));
            var faces = Vector3.Transform(Vector3.Normalize(new Vector3(MathF.Sign(Hip(leg).X) * 0.25f, 0, 1)), along * pelvis);
            var pole = Vector3.Lerp(faces, Vector3.Normalize(Vector3.Transform(new Vector3(0.65f * side, 0.9f, 0.8f), yaw)), gone * 0.8f);
            _legs.BendOn(near, bones, new BoneTransform(hip + way, Quaternion.Normalize(Quaternion.Slerp(from.Rotation, to.Rotation, gone))), Vector3.Lerp(pole, Bent(leg), share));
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
            var takes = isNear ? Over(t, overs + (0.3f * climb.Fall), lands + (0.7f * climb.Find)) : Over(t, overs, lands + (0.5f * climb.Find));
            _hands[hand] = takes;
            var held = sat;
            var holds = takes;
            if (over.Holds.Length > (isNear ? 0 : 1))
            {
                held = Vector3.Lerp(frame.At + Vector3.Transform(over.Holds[isNear ? 0 : 1].At, turn), sat, takes) + new Vector3(0, 0.05f * size * MathF.Sin(MathF.PI * takes), 0);
                holds = Over(t, 0.03f, (isNear ? 0.8f : 1) * steps);
            }

            if (holds > 0)
            {
                arm.Hold(held, takes > 0.5f ? satFaces : null, holds);
                arm.Apply(pose, 0);
            }
        }

        Share = ShareOver();
    }

    // Which way a shank points that is bent by an angle from where its thigh points, to the side that a given way lies on.
    private static Vector3 Folded(Vector3 thigh, Vector3 towards, float angle)
    {
        var aside = Vector3.Normalize(towards - (thigh * Vector3.Dot(towards, thigh)));
        var (sin, cos) = MathF.SinCos(angle);
        return (thigh * cos) + (aside * sin);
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
