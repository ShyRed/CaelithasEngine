using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation;

// The legs of one skeleton, bent so that each foot is where it should be. Holds how they are at rest and nothing of the moment, so whoever has a pose and knows where its feet go can use it.
internal sealed class LegIk
{
    private readonly Skeleton _skeleton;

    // Each leg's segments, and how far knee and hock are from straight at rest; Cannon is 0 for a leg of two segments.
    private readonly (float Upper, float Lower, float Cannon, float Knee, float Hock)[] _limbs;
    private readonly Matrix4x4[] _uppersAtRest;
    private readonly Matrix4x4[] _lowersAtRest;
    private readonly Matrix4x4[] _cannonsAtRest;

    // The bones that hang on a foot, each after the one it hangs on.
    private readonly int[] _onFeet;

    public LegIk(Skeleton skeleton)
    {
        _skeleton = skeleton;
        var legs = skeleton.Legs;
        _limbs = new (float, float, float, float, float)[legs.Length];
        _uppersAtRest = new Matrix4x4[legs.Length];
        _lowersAtRest = new Matrix4x4[legs.Length];
        _cannonsAtRest = new Matrix4x4[legs.Length];
        _onFeet = OnFeet(skeleton);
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

    public float Lower(int leg) => _limbs[leg].Lower;

    // How far a hip has to come down to be within reach of its foot. way: from the foot's joint to the hip.
    [HotPath]
    public static float Missing(Vector3 way, float reach)
    {
        var flat = (way.X * way.X) + (way.Z * way.Z);
        return way.LengthSquared() > reach * reach ? way.Y - MathF.Sqrt(MathF.Max(0, (reach * reach) - flat)) : 0;
    }

    // Bends a leg from its hip, where the bones have it, to a foot. towards: where its knee points. folds: how far the second joint folds for each radian of the first, in a leg of three segments.
    [HotPath]
    public void Bend(int leg, Span<BoneTransform> bones, in BoneTransform foot, Vector3 towards, float folds)
    {
        var (upper, lower, end, _, _, cannon, _, _, _, _) = _skeleton.Legs[leg];
        ref readonly var limb = ref _limbs[leg];
        var hip = bones[upper].Position;
        if (cannon >= 0)
        {
            var (stifle, hock, fetlock) = ThreeBoneIk.Solve(hip, foot.Position, towards, limb.Upper, limb.Lower, limb.Cannon, limb.Knee, limb.Hock, folds);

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

    // Toes, or a spur: what hangs on a foot goes where the foot is now.
    [HotPath]
    public void CarryToes(Span<BoneTransform> bones)
    {
        var rest = _skeleton.Bones;
        foreach (var i in _onFeet)
        {
            ref readonly var on = ref bones[rest[i].Parent];
            bones[i] = new BoneTransform(on.Position + Vector3.Transform(rest[i].Position - rest[rest[i].Parent].Position, on.Rotation), on.Rotation);
        }
    }

    private static int[] OnFeet(Skeleton skeleton)
    {
        var follows = new bool[skeleton.Bones.Length];
        var bones = new List<int>();
        for (var i = 1; i < follows.Length; i++)
        {
            var parent = skeleton.Bones[i].Parent;
            follows[i] = follows[parent] || skeleton.Legs.Any(leg => leg.Foot == parent);
            if (follows[i])
            {
                bones.Add(i);
            }
        }

        return [.. bones];
    }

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
