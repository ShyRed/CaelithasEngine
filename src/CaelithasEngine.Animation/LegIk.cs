using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation;

// The legs of one skeleton, bent so that each foot is where it should be. Holds how they are at rest and nothing of the moment, so whoever has a pose and knows where its feet go can use it.
internal sealed class LegIk
{
    // The least a joint gives for each radian of the other, however straight it is.
    private const float LeastShare = 0.05f;

    private readonly Skeleton _skeleton;

    // Each leg's segments, and how far knee and hock are from straight at rest; Cannon is 0 for a leg of two segments.
    private readonly (float Upper, float Lower, float Cannon, float Knee, float Hock)[] _limbs;
    private readonly Matrix4x4[] _uppersAtRest;
    private readonly Matrix4x4[] _lowersAtRest;
    private readonly Matrix4x4[] _cannonsAtRest;

    // The bones that hang on a foot, each after the one it hangs on, and which leg's foot that is. A hoof is one of them, but turns by itself.
    private readonly int[] _onFeet;
    private readonly int[] _whose;

    public LegIk(Skeleton skeleton)
    {
        _skeleton = skeleton;
        var legs = skeleton.Legs;
        _limbs = new (float, float, float, float, float)[legs.Length];
        _uppersAtRest = new Matrix4x4[legs.Length];
        _lowersAtRest = new Matrix4x4[legs.Length];
        _cannonsAtRest = new Matrix4x4[legs.Length];
        (_onFeet, _whose) = OnFeet(skeleton);
        for (var i = 0; i < legs.Length; i++)
        {
            var (hip, knee, ankle) = (At(legs[i].Upper), At(legs[i].Lower), At(legs[i].Foot));
            if (legs[i].Cannon < 0)
            {
                _limbs[i] = ((knee - hip).Length(), (ankle - knee).Length(), 0, 0, 0);
                _uppersAtRest[i] = Frame(hip - knee, legs[i].Pole);
                _lowersAtRest[i] = Frame(knee - ankle, legs[i].Pole);
                continue;
            }

            var hock = At(legs[i].Cannon);
            var (first, second) = (Vector3.Cross(knee - hip, hock - knee), Vector3.Cross(hock - knee, ankle - hock));
            if (Vector3.Dot(first, second) > 1e-3f * first.Length() * second.Length())
            {
                throw new ArgumentException($"Leg {i}'s knee and hock bend the same way at rest: in a leg of three segments they bend against each other.", nameof(skeleton));
            }

            _limbs[i] = (
                (knee - hip).Length(), (hock - knee).Length(), (ankle - hock).Length(),
                MathF.Atan2(first.Length(), Vector3.Dot(knee - hip, hock - knee)), MathF.Atan2(second.Length(), Vector3.Dot(hock - knee, ankle - hock)));
            var across = Across(hip, ankle, legs[i].Pole);
            _uppersAtRest[i] = FrameAcross(hip - knee, across);
            _lowersAtRest[i] = FrameAcross(knee - hock, across);
            _cannonsAtRest[i] = FrameAcross(hock - ankle, across);
        }

        Vector3 At(int bone) => skeleton.Bones[bone].Position;
    }

    // How long a leg is, stretched straight.
    public float Length(int leg) => _limbs[leg].Upper + _limbs[leg].Lower + _limbs[leg].Cannon;

    // How far a hip has to come down to be within reach of its foot. way: from the foot's joint to the hip.
    [HotPath]
    public static float Missing(Vector3 way, float reach)
    {
        var flat = (way.X * way.X) + (way.Z * way.Z);
        return way.LengthSquared() > reach * reach ? way.Y - MathF.Sqrt(MathF.Max(0, (reach * reach) - flat)) : 0;
    }

    // The same from how the leg is bent now: a foot that stays where it is leaves knee and hock as they are, however the pose folds them. asBent: each of the two gives by as much of what the leg is too long or too short as it is
    // bent. A horse stands on a foreleg whose lower joint is nearly straight, and a few millimetres shared out alike would bend that one by many degrees and back.
    [HotPath]
    public void BendOn(int leg, Span<BoneTransform> bones, in BoneTransform foot, Vector3 towards, bool asBent = false)
    {
        var (upper, lower, end, _, _, cannon, _, _, _, _) = _skeleton.Legs[leg];
        if (cannon < 0)
        {
            Bend(leg, bones, foot, towards, folds: 1);
            return;
        }

        var shank = bones[cannon].Position - bones[lower].Position;
        var (atKnee, atHock) = (Angle(bones[lower].Position - bones[upper].Position, shank), Angle(shank, bones[end].Position - bones[cannon].Position));
        Bend(leg, bones, foot, towards, asBent ? Math.Clamp(atHock / MathF.Max(atKnee, 1e-3f), LeastShare, 1) : 1, atKnee, atHock);
    }

    // Bends a leg from its hip, where the bones have it, to a foot. towards: where its knee points. folds: how far the second joint folds for each radian of the first, in a leg of three segments.
    [HotPath]
    public void Bend(int leg, Span<BoneTransform> bones, in BoneTransform foot, Vector3 towards, float folds) =>
        Bend(leg, bones, foot, towards, folds, _limbs[leg].Knee, _limbs[leg].Hock);

    private void Bend(int leg, Span<BoneTransform> bones, in BoneTransform foot, Vector3 towards, float folds, float atKnee, float atHock)
    {
        var (upper, lower, end, _, _, cannon, _, _, _, _) = _skeleton.Legs[leg];
        ref readonly var limb = ref _limbs[leg];
        var hip = bones[upper].Position;
        if (cannon >= 0)
        {
            var (stifle, hock, fetlock) = ThreeBoneIk.Solve(hip, foot.Position, towards, limb.Upper, limb.Lower, limb.Cannon, atKnee, atHock, folds);

            // Turned about the axis the whole leg bends about: a shank lies nearly along the pole when the leg folds, and would flip.
            var across = Across(hip, foot.Position, towards);
            bones[upper] = new BoneTransform(hip, Between(_uppersAtRest[leg], FrameAcross(hip - stifle, across)));
            bones[lower] = new BoneTransform(stifle, Between(_lowersAtRest[leg], FrameAcross(stifle - hock, across)));
            bones[cannon] = new BoneTransform(hock, Between(_cannonsAtRest[leg], FrameAcross(hock - fetlock, across)));
            bones[end] = new BoneTransform(fetlock, foot.Rotation);
            return;
        }

        var (knee, ankle) = TwoBoneIk.Solve(hip, foot.Position, towards, limb.Upper, limb.Lower);

        // About the leg's own axis here too: a shin that comes up behind past level goes past the pole.
        var about = Across(hip, foot.Position, towards);
        bones[upper] = new BoneTransform(hip, Between(_uppersAtRest[leg], FrameAcross(hip - knee, about)));
        bones[lower] = new BoneTransform(knee, Between(_lowersAtRest[leg], FrameAcross(knee - ankle, about)));
        bones[end] = new BoneTransform(ankle, foot.Rotation);
    }

    // Toes, or a spur: what hangs on a foot goes where the foot is now, and turns with it. A hoof keeps the turn it was given.
    [HotPath]
    public void CarryToes(Span<BoneTransform> bones)
    {
        var rest = _skeleton.Bones;
        foreach (var i in _onFeet)
        {
            ref readonly var on = ref bones[rest[i].Parent];
            bones[i] = new BoneTransform(on.Position + Vector3.Transform(rest[i].Position - rest[rest[i].Parent].Position, on.Rotation), IsHoof(i) ? bones[i].Rotation : on.Rotation);
        }

        bool IsHoof(int bone)
        {
            foreach (ref readonly var leg in _skeleton.Legs.AsSpan())
            {
                if (leg.Hoof == bone)
                {
                    return true;
                }
            }

            return false;
        }
    }

    // The same for one leg whose foot was moved and turned in a pose that turns its toes, too: they keep the turn they had, but for what the ground adds.
    [HotPath]
    public void CarryToes(Span<BoneTransform> bones, int leg, Quaternion ground)
    {
        var rest = _skeleton.Bones;
        for (var at = 0; at < _onFeet.Length; at++)
        {
            if (_whose[at] == leg)
            {
                var i = _onFeet[at];
                ref readonly var on = ref bones[rest[i].Parent];
                bones[i] = new BoneTransform(on.Position + Vector3.Transform(rest[i].Position - rest[rest[i].Parent].Position, on.Rotation), Quaternion.Normalize(ground * bones[i].Rotation));
            }
        }
    }

    private static (int[] Bones, int[] Whose) OnFeet(Skeleton skeleton)
    {
        var whose = new int[skeleton.Bones.Length];
        Array.Fill(whose, -1);
        for (var i = 1; i < whose.Length; i++)
        {
            var parent = skeleton.Bones[i].Parent;
            for (var leg = 0; leg < skeleton.Legs.Length; leg++)
            {
                whose[i] = skeleton.Legs[leg].Foot == parent ? leg : whose[i];
            }

            whose[i] = whose[i] < 0 ? whose[parent] : whose[i];
        }

        var bones = Enumerable.Range(0, whose.Length).Where(i => whose[i] >= 0).ToArray();
        return (bones, [.. bones.Select(i => whose[i])]);
    }

    private static float Angle(Vector3 a, Vector3 b) => MathF.Atan2(Vector3.Cross(a, b).Length(), Vector3.Dot(a, b));

    // The axes of a bone: Y along it, X at right angles to it and the pole. As rows, as System.Numerics has them.
    private static Matrix4x4 Frame(Vector3 along, Vector3 pole)
    {
        var y = Vector3.Normalize(along);
        var x = Vector3.Cross(y, pole);
        if (x.LengthSquared() < 1e-10f)
        {
            x = Vector3.Cross(y, MathF.Abs(y.Z) < 0.7f ? Vector3.UnitZ : Vector3.UnitX);
        }

        x = Vector3.Normalize(x);
        return Rows(x, y, Vector3.Cross(x, y));
    }

    // The axis a leg bends about.
    private static Vector3 Across(Vector3 hip, Vector3 ankle, Vector3 pole)
    {
        var (along, bend, _) = TwoBoneIk.Towards(hip, ankle, pole);
        return Vector3.Cross(bend, along);
    }

    // The axes of a bone: Y along it, X as near as can be to an axis across it.
    private static Matrix4x4 FrameAcross(Vector3 along, Vector3 across)
    {
        var y = Vector3.Normalize(along);
        var x = Vector3.Normalize(across - (y * Vector3.Dot(across, y)));
        return Rows(x, y, Vector3.Cross(x, y));
    }

    private static Matrix4x4 Rows(Vector3 x, Vector3 y, Vector3 z) => new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);

    // The turn that takes one frame onto another.
    private static Quaternion Between(in Matrix4x4 from, in Matrix4x4 to) =>
        Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(Matrix4x4.Transpose(from) * to));
}
