using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation;

// The breath and the weight of a RestPlan at work on one body: both over the gait's pose, whose feet they leave where they are. Bones are found by the names of HumanoidBones, and what a body
// lacks is left out. Owned by one thread; Apply allocates nothing.
internal sealed class RestStance
{
    // Whose lengths a plan has: how high a grown person's hips are, in metres.
    private const float UsualHips = 0.92f;

    // How straight a leg gets at most, if it is so at rest, and over how many metres one leg takes over from another in saying how high the hips are: else they would change their speed at once.
    private const float MostStretch = 0.998f;
    private const float Rounding = 0.012f;

    // How long the hips take from one side to the other, in seconds.
    private const float ShiftSeconds = 1.7f;

    // How long somebody takes to stand up straight after a walk, and to go over into one again, in seconds.
    private const float RiseSeconds = 0.5f;

    // How much of a breath is breathing in.
    private const double Inhaling = 0.42;

    // How far the back leans against the tilt of the hips, as shares of it: a little further than back to upright, as people's does.
    private const float AtSpine = 0.85f;
    private const float AtChest = 0.5f;

    private readonly Skeleton _skeleton;
    private readonly RestBreath? _breath;
    private readonly RestWeight? _weight;
    private readonly Seed _seed;
    private readonly float _size;
    private readonly Limb[] _legs;

    // What is turned for each bone, seen from the bone it hangs on, before the turn that the pose has it at; and whether it is.
    private readonly Quaternion[] _extra;
    private readonly bool[] _isTurned;
    private readonly Quaternion[] _turns;
    private readonly BoneTransform[] _feet;

    // The bones that hang on a leg and are none of it, such as toes, each after the one it hangs on.
    private readonly int[] _onLegs;
    private readonly int _spine;
    private readonly int _chest;
    private readonly int _neck;
    private readonly int _head;
    private readonly (int Shoulder, int Arm, int Side)[] _arms;

    // From the joint that breathes to what comes up with it, in metres; and where in each of the hips' small waves they begin.
    private readonly float _lever;
    private readonly double[] _waves;

    private ulong _draws;
    private double _full;
    private double _time;
    private float _from;
    private float _to;
    private double _shifting = 1;
    private double _left;
    private double _stands = 1;

    public RestStance(Skeleton skeleton, BoneNames names, RestPlan plan, Seed seed)
    {
        (_skeleton, _breath, _weight, _seed) = (skeleton, plan.Breath, plan.Weight, seed);
        var feet = plan.Weight?.Feet ?? default;
        foreach (var number in (ReadOnlySpan<float>)[
            plan.Breath?.Rate ?? 0, plan.Breath?.Rise ?? 0, plan.Weight?.Every.From ?? 0, plan.Weight?.Every.To ?? 0, plan.Weight?.Aside ?? 0, plan.Weight?.Tilt ?? 0, feet.Apart, feet.Outwards])
        {
            if (!(number >= 0 && float.IsFinite(number)))
            {
                throw new ArgumentException($"The numbers of a {nameof(RestPlan.Breath)} and a {nameof(RestPlan.Weight)} are 0 or more, not {number}.", nameof(plan));
            }
        }

        if (plan.Weight is not null && (skeleton.Legs.IsEmpty || skeleton.Legs.Any(static leg => leg.Cannon >= 0)))
        {
            throw new ArgumentException($"A body shifts its {nameof(RestPlan.Weight)} on legs of two bones, a thigh and a shin. This one has none, or legs of three: leave it out of its plan.", nameof(plan));
        }

        var bones = skeleton.Bones;
        (_extra, _isTurned, _turns) = (new Quaternion[bones.Length], new bool[bones.Length], new Quaternion[bones.Length]);
        _legs = plan.Weight is null ? [] : [.. skeleton.Legs.Select(leg => new Limb(skeleton, leg))];
        _feet = new BoneTransform[_legs.Length];
        _size = skeleton.Legs.IsEmpty ? 1 : skeleton.Legs.Average(leg => bones[leg.Upper].Position.Y - leg.Sole.Y) / UsualHips;
        var legs = skeleton.Legs.SelectMany(static leg => (int[])[leg.Upper, leg.Lower, leg.Foot]).ToHashSet();
        var on = new bool[bones.Length];
        for (var i = 1; i < on.Length; i++)
        {
            on[i] = on[bones[i].Parent] || legs.Contains(i);
        }

        _onLegs = [.. Enumerable.Range(0, on.Length).Where(i => on[i] && !legs.Contains(i))];
        (_spine, _chest, _neck) = (names.IndexOf(HumanoidBones.Spine), names.IndexOf(HumanoidBones.Chest), names.IndexOf(HumanoidBones.Neck));
        _head = names.IndexOf(HumanoidBones.Head) is >= 0 and var head ? head : skeleton.Head;
        _arms =
        [
            (names.IndexOf(HumanoidBones.LeftShoulder), names.IndexOf(HumanoidBones.LeftUpperArm), 1),
            (names.IndexOf(HumanoidBones.RightShoulder), names.IndexOf(HumanoidBones.RightUpperArm), -1),
        ];
        var top = _neck >= 0 ? _neck : _head;
        _lever = _chest >= 0 && top >= 0 ? Math.Max(bones[top].Position.Y - bones[_chest].Position.Y, 0.05f) : 1;
        _waves = [.. Enumerable.Range(0, 4).Select(i => seed.Derive("sway").At((ulong)i).ToUnitDouble())];

        // Somewhere within its first breath and its first wait, or a row of guards would move as one.
        _full = Draw();
        if (_weight is { } weight)
        {
            _from = _to = Side();
            _left = weight.Every.At(Draw()) * Draw();
        }
    }

    // From −1, all on the right, to 1, all on the left.
    public float Weight { get; private set; }

    // Off while the body walks: then the gait says where the hips are.
    public bool IsStanding { get; set; } = true;

    [HotPath]
    public void Apply(Pose pose, double seconds, double often)
    {
        ArgumentNullException.ThrowIfNull(pose);
        if (!ReferenceEquals(pose.Skeleton, _skeleton))
        {
            throw new ArgumentException("This pose is of another skeleton than the movements.", nameof(pose));
        }

        _time += seconds;
        _stands = Math.Clamp(_stands + ((IsStanding ? 1 : -1) * seconds / RiseSeconds), 0, 1);
        Lean(seconds, often);
        Write(pose, Breathe(seconds));
    }

    // How full the lungs are, from 0 to 1. No two breaths take the same time.
    private float Breathe(double seconds)
    {
        if (_breath is not { } breath)
        {
            return 0;
        }

        _full += breath.Rate / 60 * (1 + (0.12 * Math.Sin(_time * 0.31))) * seconds;
        _full -= Math.Floor(_full);
        return Smooth((float)(_full < Inhaling ? _full / Inhaling : (1 - _full) / (1 - Inhaling)));
    }

    // On which leg it stands.
    private void Lean(double seconds, double often)
    {
        if (_weight is not { } weight)
        {
            return;
        }

        _shifting = Math.Min(1, _shifting + (seconds / ShiftSeconds));
        _left -= seconds * often;
        if (_shifting >= 1 && (often > 0 ? _left <= 0 || _to == 0 : _to != 0))
        {
            // To the other side; and onto all legs once it has something better to do.
            (_from, _shifting) = (_to, 0);
            _to = often > 0 ? Side() : 0;
            _left = weight.Every.At(Draw());
        }

        // Begins and ends with neither speed nor push.
        var t = (float)_shifting;
        Weight = _from + ((_to - _from) * t * t * t * ((t * ((6 * t) - 15)) + 10));
    }

    private float Side() => (_to == 0 ? (Draw() < 0.5 ? -1 : 1) : -Math.Sign(_to)) * (0.6f + (0.4f * (float)Draw()));

    private void Write(Pose pose, float breath)
    {
        var bones = pose.Writable;
        var rest = _skeleton.Bones;
        for (var i = 1; i < bones.Length; i++)
        {
            _turns[i] = Quaternion.Conjugate(bones[rest[i].Parent].Rotation) * bones[i].Rotation;
        }

        for (var i = 0; i < _legs.Length; i++)
        {
            _feet[i] = Foot(_legs[i], bones);
        }

        var stands = Smooth((float)_stands);
        var tilt = (_weight?.Tilt ?? 0) * Weight * stands;
        Turn(breath, tilt);
        if (_weight is { } weight)
        {
            // Nobody stands still: the hips go to and fro by a few millimetres.
            var aside = (weight.Aside * Weight) + (0.0022f * Wave(0.17, 0)) + (0.0012f * Wave(0.43, 1));
            var along = (0.003f * Wave(0.13, 2)) + (0.0015f * Wave(0.37, 3));
            bones[0] = new BoneTransform(bones[0].Position + (new Vector3(aside, 0, along) * (_size * stands)), Quaternion.Normalize(About(Vector3.UnitZ, tilt) * bones[0].Rotation));
        }

        for (var i = 1; i < bones.Length; i++)
        {
            Hang(bones, i, _isTurned[i] ? _extra[i] * _turns[i] : _turns[i]);
        }

        if (_legs.Length == 0)
        {
            return;
        }

        // The leg that has the furthest to its foot is as straight as at rest: a gait stops with the knees bent, and nobody stands like that.
        // On the way from a walk and back they are somewhere between, but no foot is out of reach.
        var (missing, least) = (float.NegativeInfinity, 0f);
        for (var i = 0; i < _legs.Length; i++)
        {
            var (own, atMost) = _legs[i].Missing(bones[_legs[i].Upper].Position, _feet[i].Position);
            missing = i == 0 ? own : Most(missing, own, Rounding * _size);
            least = MathF.Max(least, atMost);
        }

        missing = _stands < 1 ? MathF.Max(missing * stands, least) : missing;
        for (var i = 0; i < bones.Length; i++)
        {
            bones[i] = bones[i] with { Position = bones[i].Position - new Vector3(0, missing, 0) };
        }

        for (var i = 0; i < _legs.Length; i++)
        {
            _legs[i].Bend(bones, _feet[i]);
        }

        foreach (var i in _onLegs)
        {
            Hang(bones, i, _turns[i]);
        }
    }

    // How back, neck and arms are turned: the back against the tilt of the hips, the head level again, and for a breath the chest back about its lowest joint, neck and arms forward again.
    private void Turn(float breath, float tilt)
    {
        Array.Clear(_isTurned);
        var over = tilt;
        var lift = 0f;
        if (_chest >= 0)
        {
            over = (1 - AtSpine - AtChest) * tilt;
            lift = (_breath?.Rise ?? 0) * _size / _lever * breath;
            Set(_spine, About(Vector3.UnitZ, -AtSpine * tilt));
            Set(_chest, About(Vector3.UnitZ, -(_spine >= 0 ? AtChest : AtSpine + AtChest) * tilt) * About(Vector3.UnitX, -lift));
        }

        foreach (var (shoulder, arm, side) in _arms)
        {
            var raised = shoulder >= 0 ? 0.8f * lift : 0;
            Set(shoulder, About(Vector3.UnitZ, side * raised));
            Set(arm, About(Vector3.UnitZ, -over - (side * raised)) * About(Vector3.UnitX, lift));
        }

        Set(_neck, About(Vector3.UnitZ, -0.5f * over) * About(Vector3.UnitX, lift));
        Set(_head, _neck >= 0 ? About(Vector3.UnitZ, -0.5f * over) : About(Vector3.UnitZ, -over) * About(Vector3.UnitX, lift));

        void Set(int bone, Quaternion turn)
        {
            if (bone >= 0)
            {
                (_extra[bone], _isTurned[bone]) = (turn, true);
            }
        }
    }

    // Where a foot stands: where the gait has it, or further out on the ground it lies on.
    private BoneTransform Foot(in Limb leg, ReadOnlySpan<BoneTransform> bones)
    {
        ref readonly var foot = ref bones[leg.Foot];
        var (apart, ahead, outwards) = _weight!.Feet;
        if (apart == 0 && ahead == 0 && outwards == 0)
        {
            return foot;
        }

        var side = leg.Sole.X >= 0 ? 1 : -1;
        var sole = foot.Position + Vector3.Transform(leg.Sole + new Vector3(side * apart * _size, 0, side * ahead * _size / 2), foot.Rotation);
        var turn = Quaternion.Normalize(foot.Rotation * About(Vector3.UnitY, side * outwards));
        return new BoneTransform(sole - Vector3.Transform(leg.Sole, turn), turn);
    }

    private void Hang(Span<BoneTransform> bones, int bone, Quaternion turn)
    {
        var rest = _skeleton.Bones;
        var parent = rest[bone].Parent;
        ref readonly var on = ref bones[parent];
        bones[bone] = new BoneTransform(on.Position + Vector3.Transform(rest[bone].Position - rest[parent].Position, on.Rotation), Quaternion.Normalize(on.Rotation * turn));
    }

    private float Wave(double often, int which) => (float)Math.Sin(2 * Math.PI * ((_time * often) + _waves[which]));

    private double Draw() => _seed.At(_draws++).ToUnitDouble();

    // The larger of two, and a little more where they are nearly equal, so that nothing jumps as one overtakes the other.
    private static float Most(float a, float b, float width)
    {
        var near = MathF.Max(width - MathF.Abs(a - b), 0) / width;
        return MathF.Max(a, b) + (near * near * width / 4);
    }

    private static float Smooth(float x) => x * x * (3 - (2 * x));

    private static Quaternion About(Vector3 axis, float angle) => Quaternion.CreateFromAxisAngle(axis, angle);

    // A leg of two bones, and how it is at rest. For now: GaitDriver bends its legs in the same way, and once that lies in a place of its own (LegIk, #677) this goes.
    private readonly struct Limb
    {
        public readonly int Upper;
        public readonly int Foot;

        // From the ankle, at rest.
        public readonly Vector3 Sole;
        private readonly int _lower;
        private readonly Vector3 _pole;
        private readonly float _thigh;
        private readonly float _shin;
        private readonly float _reach;
        private readonly Quaternion _thighAtRest;
        private readonly Quaternion _shinAtRest;

        public Limb(Skeleton skeleton, Leg leg)
        {
            var (hip, knee, ankle) = (skeleton.Bones[leg.Upper].Position, skeleton.Bones[leg.Lower].Position, skeleton.Bones[leg.Foot].Position);
            (Upper, _lower, Foot, Sole, _pole) = (leg.Upper, leg.Lower, leg.Foot, leg.Sole - ankle, leg.Pole);
            (_thigh, _shin) = ((knee - hip).Length(), (ankle - knee).Length());
            _reach = MathF.Min((hip - ankle).Length(), MostStretch * (_thigh + _shin));
            var across = Across(hip, ankle, _pole);
            (_thighAtRest, _shinAtRest) = (Quaternion.Conjugate(Frame(hip - knee, across)), Quaternion.Conjugate(Frame(knee - ankle, across)));
        }

        // How far the hip has to come down for the leg to be as straight as at rest, below 0 how far up; and how far at least, for one that is as straight as it gets.
        public (float AsAtRest, float AtLeast) Missing(Vector3 hip, Vector3 ankle)
        {
            var way = hip - ankle;
            var flat = (way.X * way.X) + (way.Z * way.Z);
            return (Down(_reach), Down(MostStretch * (_thigh + _shin)));

            float Down(float reach) => way.Y - MathF.Sqrt(MathF.Max(0, (reach * reach) - flat));
        }

        public void Bend(Span<BoneTransform> bones, in BoneTransform ankle)
        {
            var hip = bones[Upper].Position;

            // The knee points where the toes do.
            var pole = Vector3.Transform(_pole, ankle.Rotation);
            var (knee, foot) = TwoBoneIk.Solve(hip, ankle.Position, pole, _thigh, _shin);
            var across = Across(hip, ankle.Position, pole);
            bones[Upper] = new BoneTransform(hip, Quaternion.Normalize(Frame(hip - knee, across) * _thighAtRest));
            bones[_lower] = new BoneTransform(knee, Quaternion.Normalize(Frame(knee - foot, across) * _shinAtRest));
            bones[Foot] = new BoneTransform(foot, ankle.Rotation);
        }

        // The axis a leg bends about.
        private static Vector3 Across(Vector3 hip, Vector3 ankle, Vector3 pole)
        {
            var (along, bend, _) = TwoBoneIk.Towards(hip, ankle, pole);
            return Vector3.Cross(bend, along);
        }

        // The turn onto a bone's axes: Y along it, X as near as can be to an axis across it.
        private static Quaternion Frame(Vector3 along, Vector3 across)
        {
            var y = Vector3.Normalize(along);
            var x = Vector3.Normalize(across - (y * Vector3.Dot(across, y)));
            var z = Vector3.Cross(x, y);
            return Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));
        }
    }
}
