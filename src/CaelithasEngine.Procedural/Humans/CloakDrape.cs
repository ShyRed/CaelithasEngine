using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Humans;

// How a cloak lies on a form. Seen from above, cloth goes from the neck outwards in every direction: over whatever lies there, never back in, and
// from below the shoulders freely down, a little wider all the way. Round it counts 0 at the right edge and 1 at the left one; along it from the
// collar, which is turned over, by way of Free, where its bones begin, to 1 at the hem.
[VisualOutput]
internal sealed class CloakDrape
{
    // Up to here it is the turned-over collar; and from here on it hangs free.
    public const float Roll = 0.08f;
    public const float Free = 0.21f;

    private const int Round = 96;
    private const int Upper = 24;
    private const int Lower = 24;

    // Heights at which the form is measured, and how thick such a slice is, in metres.
    private const float Slice = 0.012f;

    // How far off what lies beneath it is, at the neck, on the shoulders and where it hangs, in metres.
    private const float NeckRoom = 0.005f;
    private const float ShoulderRoom = 0.012f;
    private const float FreeRoom = 0.026f;
    private const float HangRoom = 0.04f;

    // How wide the collar is turned over, how far it stands off where it turns, and how far at its edge.
    private const float Collar = 0.035f;
    private const float Stand = 0.008f;
    private const float Lying = 0.002f;

    // About how many metres of cloth lie between two whole numbers along, on the shoulders.
    private const float Metre = 0.9f;

    // Between the highest and the lowest beginning of a fold, as a share of the way from the collar to the hem.
    private const float Uneven = 0.28f;

    // How much thicker than its sleeve an elbow counts, in metres.
    private const float Elbow = 0.02f;

    // How far above the arms' joints it begins to hang, in metres. Beside an arm lower, just outside it, or the cloth slides off the shoulder; behind
    // and before it higher, on top of the shoulder, as an arm that swings sweeps through what lies below. An arm turns about a line from side to side,
    // so beside it nothing sweeps.
    private const float BesideArms = 0.03f;
    private const float BehindArms = 0.08f;

    // From the middle in front, how far round each edge is held at the throat.
    private const float Throat = 0.10f;

    private readonly Cloak _cloak;
    private readonly GarmentForm _form;
    private readonly int[] _points;
    private readonly Vector2[] _places = new Vector2[(Upper + Lower + 1) * Round];
    private readonly Vector3 _middle;

    // The valleys of its folds: where round it, where along each begins, how deep it is against the others, and how far it runs aside on its way down.
    private readonly (float Round, float From, float Deep, float Aside)[] _folds;
    private readonly int _chest;

    // Cut flat, it is a part of a ring: how far its collar is from the ring's middle, how wide the part is in radians, and how long the cloth is down to
    // where it hangs free and from there on.
    private readonly (float Collar, float Angle, float Upper, float Lower) _cut;

    public CloakDrape(Cloak cloak, GarmentForm form, Seed seed)
    {
        (_cloak, _form, _chest) = (cloak, form, form.Names.IndexOf(HumanoidBones.UpperChest));
        var (neck, chest) = (At(HumanoidBones.Neck), At(HumanoidBones.UpperChest));
        _middle = new Vector3(0, 0, (neck.Z + chest.Z) / 2);

        // Not the head but for where it meets the neck, nor what an arm does below the elbow.
        var names = form.Names.All;
        var isBeneath = names.Select(static name => !(name.Contains("Eye", StringComparison.Ordinal) || name.Contains("Lid", StringComparison.Ordinal)
            || name.Contains("LowerArm", StringComparison.Ordinal) || name.Contains("Hand", StringComparison.Ordinal) || name.Contains("Thumb", StringComparison.Ordinal)
            || name.Contains("Index", StringComparison.Ordinal) || name.Contains("Middle", StringComparison.Ordinal))).ToArray();
        _points = [.. Enumerable.Range(0, form.Points.Length).Where(point => isBeneath[Holds(point)])];
        float Lot(int fold, int which) => (float)seed.At((ulong)((8 * fold) + which)).ToUnitDouble();
        _folds = [.. Enumerable.Range(0, cloak.FoldCount).Select(i => (
            (i + 0.5f + (0.55f * (Lot(i, 0) - 0.5f))) / cloak.FoldCount, Roll + ((1 - Roll) * (cloak.FoldsFrom + (Uneven * (Lot(i, 1) - 0.4f)))), 0.6f + (0.4f * Lot(i, 2)), 0.5f * (Lot(i, 3) - 0.5f) / cloak.FoldCount))];
        Lay(neck.Y);
        var (upper, lower) = (Vector3.Distance(Under(Roll, 0.5f), Under(Free, 0.5f)), Vector3.Distance(Under(Free, 0.5f), Under(1, 0.5f)));
        var (collar, hem) = (Wide(Roll), Wide(1));
        var angle = Math.Max((hem - collar) / (upper + lower), 0.05f);
        _cut = (collar / angle, angle, upper, lower);

        float Wide(float along)
        {
            var sum = 0f;
            for (var i = 0; i < 48; i++)
            {
                sum += Vector3.Distance(Under(along, i / 48f), Under(along, (i + 1) / 48f));
            }

            return sum;
        }
    }

    // Where a place lies on the flat cloth it is cut from, in metres: threads run straight there, and nowhere closer than elsewhere.
    public Vector2 Cut(float along, float around)
    {
        var down = along < Roll ? (along - Roll) / Roll * Collar : along < Free ? (along - Roll) / (Free - Roll) * _cut.Upper : _cut.Upper + ((along - Free) / (1 - Free) * _cut.Lower);
        var (sin, cos) = MathF.SinCos((around - 0.5f) * _cut.Angle);
        return new Vector2(sin, cos) * (_cut.Collar + down);
    }

    // A joint of a strip: number 0 where it begins to hang, the last at the hem.
    public Vector3 Joint(int strip, int joint) => Lies(Free + ((1 - Free) * joint / _cloak.Bones), strip / (_cloak.Strips.Length - 1f), 0.5f);

    public Vector3 At(float along, float around)
    {
        if (along >= Roll)
        {
            return Lies(along, around, Fold(along, around));
        }

        // From its edge up the outside, over the top, and down on the neck.
        const float Over = 0.7f;
        var part = Math.Max(along, 0) / Roll;
        var down = part < Over ? Collar * (1 - (part / Over)) : 0;
        var turn = part < Over ? 0 : MathF.PI * (part - Over) / (1 - Over);
        var (sin, cos) = MathF.SinCos(turn);
        var place = Roll + (down / Metre);
        var (here, off) = (Lies(place, around, 0.5f), Off(place, around));
        var stands = float.Lerp(Lying, Stand, Smooth(part / Over));
        return here + (off * (stands * (1 + cos) / 2)) + (Vector3.UnitY * (Stand * sin / 2));
    }

    // Darker in the depth of a fold, and beneath the collar.
    public float Light(float along, float around)
    {
        var deep = Math.Min(_cloak.Folds / 0.03f, 1);
        var collar = along > Roll ? Smooth((along - Roll) / 0.07f) : 1;
        return (1 - (0.45f * deep * Smooth(Full(along) / 0.5f) * (1 - Fold(along, around)))) * (0.75f + (0.25f * collar));
    }

    // On the shoulders with the skin beneath it, and hanging on the two strips beside it, there on the two bones whose middles it lies between.
    public BoneWeights Weigh(float along, float around)
    {
        Span<(int, float)> carried = stackalloc (int, float)[16];
        var count = 0;

        // It bends over the length of a bone, or the back would have a crease.
        var bone0 = (1 - Free) / _cloak.Bones;
        var hangs = Smooth((along - Free + (0.35f * bone0)) / (1.2f * bone0));
        if (along < Free)
        {
            var place = along >= Roll ? along : Roll + (Collar / Metre * (1 - (Math.Max(along, 0) / Roll)));
            var body = 1 - Smooth((place - (0.7f * Free)) / (0.3f * Free));
            count = Skin(Lies(place, around, 0.5f), body * (1 - hangs), carried);
            carried[count++] = (_chest, (1 - body) * (1 - hangs));
        }
        else
        {
            carried[count++] = (_chest, 1 - hangs);
        }

        if (hangs > 0)
        {
            var strip = Math.Clamp(around, 0, 1) * (_cloak.Strips.Length - 1);
            var right = Math.Min((int)strip, _cloak.Strips.Length - 2);
            var down = Math.Clamp(((along - Free) / (1 - Free) * _cloak.Bones) - 0.5f, 0, _cloak.Bones - 1);
            var bone = Math.Min((int)down, _cloak.Bones - 2);
            var (across, below) = (strip - right, down - bone);
            var first = _form.Joints.Length + (right * _cloak.Bones) + bone;
            carried[count++] = (first, hangs * (1 - across) * (1 - below));
            carried[count++] = (first + 1, hangs * (1 - across) * below);
            carried[count++] = (first + _cloak.Bones, hangs * across * (1 - below));
            carried[count++] = (first + _cloak.Bones + 1, hangs * across * below);
        }

        return BoneWeights.Of(carried[..count]);
    }

    // A dome of 2 cm across half, from its middle outwards, on the collar at the throat.
    public Vector3 Brooch(float along, float around)
    {
        const float Wide = 0.019f;
        var (right, left) = (At(Roll * 0.35f, 0), At(Roll * 0.35f, 1));
        var middle = (right + left) / 2;
        var ahead = Vector3.Normalize(new Vector3(0, 0.25f, 1));
        var up = Vector3.Normalize(Vector3.Cross(ahead, Vector3.UnitX));
        var (sin, cos) = MathF.SinCos(around);
        var out_ = Math.Clamp(along, 0, 1);
        return middle + (((Vector3.UnitX * cos) + (up * sin)) * (Wide * (1 - out_))) + (ahead * (0.004f + (0.009f * MathF.Sqrt(Math.Max(1 - ((1 - out_) * (1 - out_)), 0)))));
    }

    // Trunk, hips, legs and upper arms as capsules, as wide as what hangs on those bones is.
    public ImmutableArray<BodyCapsule> Body()
    {
        var shapes = ImmutableArray.CreateBuilder<BodyCapsule>();
        var (spine, hips) = (At(HumanoidBones.Spine), At(HumanoidBones.Hips));
        var (left, right) = (At(HumanoidBones.LeftUpperLeg), At(HumanoidBones.RightUpperLeg));

        // A trunk is wider than deep, and most of a cloak lies behind it: between the two. It goes with the chest: on the lowest bone of the back it
        // would stay behind as somebody twists at a run, and the cloak hangs on the chest.
        shapes.Add(Fit(HumanoidBones.Chest, spine, At(HumanoidBones.UpperChest) + new Vector3(0, 0.08f, 0), [HumanoidBones.Spine, HumanoidBones.Chest, HumanoidBones.UpperChest], 0.5f));
        shapes.Add(Seat());
        foreach (var side in (ReadOnlySpan<string>)["left", "right"])
        {
            var (hip, knee, ankle) = (At(side + "UpperLeg"), At(side + "LowerLeg"), At(side + "Foot"));
            shapes.Add(Fit(side + "UpperLeg", hip, knee, [side + "UpperLeg"], 0.85f));
            shapes.Add(Fit(side + "LowerLeg", knee, ankle, [side + "LowerLeg"], 0.9f));

            // An arm in two, as a runner's is bent; the lower one with the hand. Thicker at the elbow, or it comes out between two strips.
            var (elbow, hand) = (At(side + "LowerArm"), At(side + "Hand"));
            // The upper one as wide as nearly all that hangs on it, or the edge of a cape comes out behind the shoulder.
            var upper = Fit(side + "UpperArm", At(side + "UpperArm"), elbow, [side + "UpperArm"], 0.97f);
            var lower = Fit(side + "LowerArm", elbow, hand + (0.3f * (hand - elbow)), [side + "LowerArm"], 0.9f);
            shapes.Add(upper with { ToRadius = upper.ToRadius + Elbow });
            shapes.Add(lower with { FromRadius = lower.FromRadius + Elbow });
        }

        return shapes.ToImmutable();

        // From the hips down between the legs, as deep as what hangs there behind: a skirt fills the gap between two thighs, and a cloak would sink into it.
        BodyCapsule Seat()
        {
            var (hip, knee) = ((left + right) / 2, At(HumanoidBones.LeftLowerLeg).Y);
            var behind = _form.Points.Where(point => MathF.Abs(point.X - hip.X) < 0.06f && point.Y < hip.Y + 0.06f && point.Y > knee && point.Z < hip.Z).ToArray();
            var (low, deep) = behind.Length == 0 ? (hip.Y - 0.1f, 0.1f) : (behind.Min(static point => point.Y), behind.Select(point => hip.Z - point.Z).Order().ElementAt((int)(0.9f * (behind.Length - 1))));
            var end = Math.Min(low + (0.5f * deep), hip.Y - 0.02f);
            return new BodyCapsule(HumanoidBones.Hips, hip - hips, new Vector3(hip.X, end, hip.Z) - hips, deep, deep);
        }

        BodyCapsule Fit(string bone, Vector3 from, Vector3 to, ReadOnlySpan<string> on, float share)
        {
            var held = new HashSet<int>();
            foreach (var name in on)
            {
                held.Add(_form.Names.IndexOf(name));
            }

            var points = _form.Points.Where((_, point) => held.Contains(Holds(point))).ToArray();
            var way = to - from;
            float Along(Vector3 point) => Math.Clamp(Vector3.Dot(point - from, way) / way.LengthSquared(), 0, 1);

            // First its middle line, as a skirt hangs in front of the thigh more than behind it.
            var aside = points.Length == 0 ? default : points.Aggregate(default(Vector3), (sum, point) => sum + point - (from + (way * Along(point)))) / points.Length;
            aside -= way * (Vector3.Dot(aside, way) / way.LengthSquared());
            var (first, last) = (Wide(static along => along < 0.6f), Wide(static along => along > 0.4f));
            return new BodyCapsule(bone, from + aside - At(bone), to + aside - At(bone), first, last);

            float Wide(Func<float, bool> isHere)
            {
                var far = points.Where(point => isHere(Along(point))).Select(point => Vector3.Distance(point, from + aside + (way * Along(point)))).Order().ToArray();
                return far.Length == 0 ? 0.05f : far[(int)(share * (far.Length - 1))];
            }
        }
    }

    private Vector3 At(string bone) => _form.Joints[_form.Names.IndexOf(bone) is >= 0 and var index ? index : throw new ArgumentException($"A cloak needs the bone \"{bone}\", and what wears it has none.", nameof(bone))];

    // The bone a point hangs on most.
    private int Holds(int point)
    {
        var (bone, most) = (0, -1);
        for (var k = 0; k < BoneWeights.MaxBones; k++)
        {
            (bone, most) = _form.Weights[point][k].Share > most ? (_form.Weights[point][k].Bone, _form.Weights[point][k].Share) : (bone, most);
        }

        return bone;
    }

    // Measures the form in slices from the neck down, and lays a line of cloth over it in every direction.
    private void Lay(float neck)
    {
        var (arms, knees, hips, feet) = ((At(HumanoidBones.LeftUpperArm).Y + At(HumanoidBones.RightUpperArm).Y) / 2, At(HumanoidBones.LeftLowerLeg).Y, At(HumanoidBones.LeftUpperLeg).Y, At(HumanoidBones.LeftFoot).Y);
        var hem = _cloak.Reach < 1 ? float.Lerp(hips, knees, _cloak.Reach) : float.Lerp(knees, feet, _cloak.Reach - 1);
        var top = neck + 0.075f;
        var slices = (int)((top - hem) / Slice) + 2;
        var wide = Measure(top, slices);
        var lines = new Vector2[slices + 1];
        var begins = Begins(wide, top - neck);
        for (var a = 0; a < Round; a++)
        {
            var beside = 1 - Smooth((MathF.Abs(MathF.Abs(MathF.IEEERemainder(Angle(a), MathF.Tau)) - (MathF.PI / 2)) - 0.15f) / 0.35f);
            var freeSlice = (int)((top - arms - float.Lerp(BehindArms, BesideArms, beside)) / Slice);
            var first = (int)(begins[a] / Slice) + 1;
            var far = float.MaxValue;
            for (var row = 0; row <= first; row++)
            {
                far = Math.Min(far, wide[(row * Round) + a]);
            }

            // Close round the neck, at a height of its own in each direction.
            lines[first - 1] = new Vector2(far, top - begins[a]);
            for (var row = first; row < slices; row++)
            {
                far = Math.Max(far, wide[(row * Round) + a]);
                far = row > freeSlice ? Math.Max(far, lines[freeSlice].X + (_cloak.Flare * (row - freeSlice) * Slice)) : far;
                lines[row] = new Vector2(far, top - (row * Slice));
            }

            Share(lines.AsSpan(first - 1, Math.Max(freeSlice - first + 1, 1) + 1), a, 0, Upper);
            Share(lines.AsSpan(freeSlice, slices - freeSlice), a, Upper, Lower);
        }

        // Evened out, more round it than along it.
        for (var time = 0; time < 16; time++)
        {
            var old = (Vector2[])_places.Clone();
            for (var row = 0; row <= Upper + Lower; row++)
            {
                for (var a = 0; a < Round; a++)
                {
                    var round = (old[(row * Round) + ((a + 1) % Round)] + old[(row * Round) + ((a + Round - 1) % Round)]) / 2;
                    var along = row is 0 or Upper + Lower ? old[(row * Round) + a] : (old[((row - 1) * Round) + a] + old[((row + 1) * Round) + a]) / 2;
                    _places[(row * Round) + a] = (old[(row * Round) + a] * 0.4f) + (round * 0.4f) + (along * 0.2f);
                }
            }
        }

        Lift();

        // Places spread evenly over a line's length.
        void Share(ReadOnlySpan<Vector2> line, int a, int from, int count)
        {
            var length = 0f;
            for (var i = 1; i < line.Length; i++)
            {
                length += Vector2.Distance(line[i - 1], line[i]);
            }

            var (at, gone) = (0, 0f);
            for (var i = 0; i <= count; i++)
            {
                var wanted = length * i / count;
                while (at < line.Length - 2 && gone + Vector2.Distance(line[at], line[at + 1]) < wanted)
                {
                    gone += Vector2.Distance(line[at], line[at + 1]);
                    at++;
                }

                var step = line.Length < 2 ? 0 : Vector2.Distance(line[at], line[at + 1]);
                _places[((from + i) * Round) + a] = step < 1e-6f ? line[at] : Vector2.Lerp(line[at], line[at + 1], Math.Clamp((wanted - gone) / step, 0, 1));
            }
        }
    }

    // Evened out, a line cuts through what is round, such as a shoulder: lifted off again as far as anything beneath stands out.
    private void Lift()
    {
        const float Beside = 0.022f;
        const float Most = 0.05f;
        const int Hand = 3;
        var (lifts, offs) = (new float[_places.Length], new Vector2[_places.Length]);
        for (var row = 0; row <= Upper + Lower; row++)
        {
            var (above, below) = (Math.Max(row - 1, 0) * Round, Math.Min(row + 1, Upper + Lower) * Round);
            for (var a = 0; a < Round; a++)
            {
                var (at, way) = (_places[(row * Round) + a], Way(Angle(a)));
                var down = Vector2.Normalize(_places[below + a] - _places[above + a]);
                var off = new Vector2(-down.Y, down.X);
                var (place, out_) = (_middle + (way * at.X) + (Vector3.UnitY * at.Y), (way * off.X) + (Vector3.UnitY * off.Y));
                var most = 0f;
                foreach (var point in _points)
                {
                    var to = _form.Points[point] - place;
                    var high = Vector3.Dot(to, out_);
                    most = high > most && high < Most && (to - (out_ * high)).LengthSquared() < Beside * Beside ? high : most;
                }

                // At the neck it keeps the round line it has.
                (lifts[(row * Round) + a], offs[(row * Round) + a]) = (most * Smooth((row - 2) / 5f), off);
            }
        }

        // The most within a hand's breadth, then evened out as far: a soft rise over a shoulder, no dents.
        lifts = Spread(static (most, lift, _) => Math.Max(most, lift));
        lifts = Spread(static (sum, lift, count) => sum + (lift / count));
        lifts = Spread(static (sum, lift, count) => sum + (lift / count));
        for (var i = 0; i < _places.Length; i++)
        {
            _places[i] += offs[i] * lifts[i];
        }

        float[] Spread(Func<float, float, int, float> take)
        {
            var spread = new float[lifts.Length];
            for (var i = 0; i < spread.Length; i++)
            {
                for (var step = -Hand; step <= Hand; step++)
                {
                    for (var turn = -Hand; turn <= Hand; turn++)
                    {
                        var beside = (Math.Clamp((i / Round) + step, 0, Upper + Lower) * Round) + (((i % Round) + turn + Round) % Round);
                        spread[i] = take(spread[i], lifts[beside], ((2 * Hand) + 1) * ((2 * Hand) + 1));
                    }
                }
            }

            return spread;
        }
    }

    // How far below the top cloth begins in each direction: where the neck widens into the shoulders, and in front lower, at the throat.
    private static float[] Begins(float[] wide, float toNeck)
    {
        const float Wider = 0.008f;
        var heights = new float[Round];
        for (var a = 0; a < Round; a++)
        {
            var (last, least) = ((int)((toNeck + 0.02f) / Slice), float.MaxValue);
            for (var row = 0; row <= last; row++)
            {
                least = Math.Min(least, wide[(row * Round) + a]);
            }

            var here = 0;
            while (here < last && wide[((here + 1) * Round) + a] < least + Wider)
            {
                here++;
            }

            // The chin is ahead there, and no guide.
            heights[a] = float.Lerp(here * Slice, toNeck + 0.014f, Smooth((-MathF.Cos(Angle(a)) - 0.1f) / 0.6f));
        }

        for (var time = 0; time < 12; time++)
        {
            var old = (float[])heights.Clone();
            for (var a = 0; a < Round; a++)
            {
                heights[a] = (old[(a + Round - 1) % Round] + (2 * old[a]) + old[(a + 1) % Round]) / 4;
            }
        }

        return heights;
    }

    // How far the form reaches in each direction at each height, as cloth spans a hollow: by the hull round a slice.
    private float[] Measure(float top, int slices)
    {
        var (wide, hull) = (new float[slices * Round], new float[Round]);
        for (var row = 0; row < slices; row++)
        {
            Array.Clear(hull);
            var height = top - (row * Slice);
            foreach (var point in _points)
            {
                var at = _form.Points[point] - _middle;
                if (MathF.Abs(at.Y - height) < Slice)
                {
                    for (var a = 0; a < Round; a++)
                    {
                        var way = Way(Angle(a));
                        hull[a] = Math.Max(hull[a], (at.X * way.X) + (at.Z * way.Z));
                    }
                }
            }

            for (var a = 0; a < Round; a++)
            {
                var far = float.MaxValue;
                for (var turn = -Round / 5; turn <= Round / 5; turn++)
                {
                    far = Math.Min(far, hull[(a + turn + Round) % Round] / MathF.Cos(turn * MathF.Tau / Round));
                }

                wide[(row * Round) + a] = far;
            }
        }

        return wide;
    }

    // The skin's bones near a place on the shoulders. An arm swings, and cloth that lies on it moves with the shoulder more than with the arm.
    private int Skin(Vector3 at, float share, Span<(int, float)> carried)
    {
        Span<(int Point, float Far)> near = stackalloc (int, float)[6];
        near.Fill((-1, float.MaxValue));
        foreach (var point in _points)
        {
            var far = Vector3.DistanceSquared(_form.Points[point], at);
            for (var i = 0; i < near.Length; i++)
            {
                if (far < near[i].Far)
                {
                    near[i..^1].CopyTo(near[(i + 1)..]);
                    near[i] = (point, far);
                    break;
                }
            }
        }

        Span<float> all = stackalloc float[_form.Joints.Length];
        all.Clear();
        var sum = 0f;
        foreach (var (point, far) in near)
        {
            for (var k = 0; point >= 0 && k < BoneWeights.MaxBones; k++)
            {
                var (bone, part) = _form.Weights[point][k];
                var weight = part / (MathF.Sqrt(far) + 0.004f);
                (all[bone], sum) = (all[bone] + weight, sum + weight);
            }
        }

        foreach (var side in (ReadOnlySpan<string>)["left", "right"])
        {
            const float Follows = 0.3f;
            var (arm, shoulder) = (_form.Names.IndexOf(side + "UpperArm"), _form.Names.IndexOf(side + "Shoulder"));
            (all[arm], all[shoulder]) = (all[arm] * Follows, all[shoulder] + (all[arm] * (1 - Follows)));
        }

        // The four heaviest.
        var count = 0;
        for (; count < BoneWeights.MaxBones; count++)
        {
            var most = 0;
            for (var bone = 1; bone < all.Length; bone++)
            {
                most = all[bone] > all[most] ? bone : most;
            }

            carried[count] = (most, share * all[most] / Math.Max(sum, 1e-6f));
            all[most] = 0;
        }

        return count;
    }

    // Where the cloth lies, with a fold that is so high, from 0 to 1.
    private Vector3 Lies(float along, float around, float fold) =>
        Under(along, around) + (Off(along, around) * (Room(along) + (_cloak.Folds * Full(along) * fold)));

    private static float Room(float along) =>
        float.Lerp(float.Lerp(float.Lerp(NeckRoom, ShoulderRoom, Smooth((along - Roll) / 0.1f)), FreeRoom, Smooth((along - (0.6f * Free)) / (0.4f * Free))), HangRoom, Smooth((along - Free) / 0.3f));

    // The way off what lies beneath.
    private Vector3 Off(float along, float around)
    {
        const float Hair = 0.03f;
        var (from, to) = (Math.Max(along - Hair, Roll), Math.Min(Math.Max(along, Roll) + Hair, 1));
        var down = Under(to, around) - Under(from, around);
        var round = Under(along, Math.Min(around + Hair, 1)) - Under(along, Math.Max(around - Hair, 0));
        return Vector3.Normalize(Vector3.Cross(round, down));
    }

    private Vector3 Under(float along, float around)
    {
        // The edges are held at the throat and go round from there, each to its place.
        var held = 1 - Math.Clamp((along - Roll) / (Free - Roll), 0, 1);
        var part = 1 - (held * held);
        var angle = float.Lerp(float.Lerp(Throat - MathF.PI, MathF.PI - Throat, around), Hangs(around), part);
        var row = along < Free ? (along - Roll) / (Free - Roll) * Upper : Upper + ((along - Free) / (1 - Free) * Lower);
        var column = angle / MathF.Tau * Round;
        row = Math.Clamp(row, 0, Upper + Lower);
        var (r, c) = (Math.Min((int)row, Upper + Lower - 1), (int)MathF.Floor(column));
        var at = Cubic(Line(r - 1), Line(r), Line(r + 1), Line(r + 2), row - r);
        return _middle + (Way(angle) * at.X) + (Vector3.UnitY * at.Y);

        Vector2 Line(int line)
        {
            line = Math.Clamp(line, 0, Upper + Lower) * Round;
            return Cubic(_places[line + Wrapped(c - 1)], _places[line + Wrapped(c)], _places[line + Wrapped(c + 1)], _places[line + Wrapped(c + 2)], column - c);
        }

        static int Wrapped(int a) => ((a % Round) + Round) % Round;
    }

    // How far round a place hangs that is so far from the right edge to the left one.
    private float Hangs(float around)
    {
        var strip = Math.Clamp(around, 0, 1) * (_cloak.Strips.Length - 1);
        var right = Math.Min((int)strip, _cloak.Strips.Length - 2);
        return float.Lerp(_cloak.Strips[right], _cloak.Strips[right + 1], strip - right);
    }

    // How far its folds have grown so far down: evenly, from where the first begin to the hem.
    private float Full(float along)
    {
        var from = Roll + ((1 - Roll) * Math.Max(_cloak.FoldsFrom - (0.4f * Uneven), 0));
        return Math.Clamp((along - from) / (1 - from), 0, 1);
    }

    // From 0 in the depth of a fold to 1 on the panels between: each valley narrow where it begins and wider all the way down.
    private float Fold(float along, float around)
    {
        var (panel, round) = (1f, (Hangs(around) - _cloak.Strips[0]) / (_cloak.Strips[^1] - _cloak.Strips[0]));
        foreach (var (at, from, deep, aside) in _folds)
        {
            var down = Math.Clamp((along - from) / (1 - from), 0, 1);
            if (down > 0)
            {
                var wide = _cloak.FoldWidth * (0.45f + (0.55f * down)) / _cloak.FoldCount;
                var off = MathF.Abs(round - at - (aside * down)) / wide;
                panel *= 1 - (deep * Smooth(down / 0.18f) * (1 - Smooth(off)));
            }
        }

        return panel;
    }

    private static float Angle(int a) => a * MathF.Tau / Round;

    // From the middle of the back round to the left.
    private static Vector3 Way(float angle)
    {
        var (sin, cos) = MathF.SinCos(angle);
        return new Vector3(sin, 0, -cos);
    }

    private static float Smooth(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - (2 * t));
    }

    private static Vector2 Cubic(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t) =>
        b + (0.5f * t * (c - a + (t * ((2 * a) - (5 * b) + (4 * c) - d + (t * ((3 * (b - c)) + d - a))))));
}
