using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Cook.Clips;

/// <summary>Makes a <see cref="ClipFile"/> of a stretch of a movement: turned to face ahead, freed of the lengths of whoever was recorded, its footfalls found.</summary>
/// <remarks>
/// <para>
/// All lengths in here are hip heights, so one set of limits does for a child and a giant. A foot is taken to stand where it is low and nearly still over the ground, by its ankle or its toes: recordings
/// slide and float by a few millimetres, and height alone finds feet that only pass low.
/// </para>
/// <para>Exact operations only (<see cref="DetMath"/>): the bytes are the same on every machine.</para>
/// </remarks>
[Deterministic]
internal static class ClipCooker
{
    // How often a second footfalls are looked for.
    private const double Looks = 60;

    // As many times as often for a body that is no person: a horse's hoof is down for a quarter of a second, and an eighth of that too long pulls a leg straight that already folds.
    private const int Finer = 4;

    // How many keys a second a clip has, and as many times as many for such a body: a horse's pastern turns by a right angle within a 30th of a second.
    private const int KeysPerSecond = 30;
    private const int FinerKeys = 3;

    // A foot stands while a point of it is no higher than this above where it is at rest, and no faster than this share of the body's speed and a little more.
    private const double Low = 0.055;
    private const double StillShare = 0.35;
    private const double Still = 0.12;

    // A foot that is off for no longer, or down for less, was not: in looks. No swing is as short as 0.13 s; a foot that hitches as it pushes off, as animators let it, is.
    private const int Blink = 8;
    private const int Touch = 3;

    // How long the way of hips and trunk is evened out over to be the way of the body, in seconds; a loop's is evened out over all of it.
    private const double Even = 0.5;

    // How far to the side of its way a body may face and still be said to go straight ahead, in radians.
    private const double Ahead = 0.35;

    // From how steep on hips face down or up, and not ahead: some 50 degrees, further than anybody bends who stands or falls.
    private const double Lies = 0.77;

    // Most that is left between a loop's end and its start, as half a turn's sine: 50 degrees for a bone. More is no loop.
    private const double Gap = 0.42;

    /// <summary>Makes the clip.</summary>
    /// <param name="movement">The movement.</param>
    /// <param name="map">Which of its bones are ours (<see cref="BoneMap"/>).</param>
    /// <param name="rest">How its bones are when the body simply stands.</param>
    /// <param name="entry">What to make of it.</param>
    /// <param name="scale">How many metres one of the file's units is; null for 1, or 0.01 where the hips would be more than 10 m up.</param>
    /// <param name="who">Which of our bones are its hips and legs; null for a person.</param>
    /// <exception cref="InvalidDataException">The movement isn't what the list asks for; the message says why.</exception>
    public static ClipFile Cook(SourceMovement movement, IReadOnlyList<(string Ours, int Bone)> map, SourceBone[] rest, ClipEntry entry, double? scale, ClipBody? who = null)
    {
        var body = new Body(movement, map, rest, who);
        var metres = scale ?? (body.Height > 10 ? 0.01 : 1);
        var (start, end) = (entry.Start ?? 0, entry.End ?? movement.Seconds);
        if (!(end <= movement.Seconds + 1e-3) || !(end - start >= 2.0 / 30))
        {
            throw new InvalidDataException(Say($"it asks for {start:F2} to {end:F2} s of a movement of {movement.Seconds:F2} s."));
        }

        end = Math.Min(end, movement.Seconds);
        var way = Way.Look(body, start, end);
        var ground = entry.Speed is { } speed ? Direction(way) * (speed / (metres * body.Height)) : entry.Loop || entry.Stride ? way.GroundSpeed() : default;
        way.Pass(ground);
        if (entry.Stride)
        {
            (start, end) = BestStride(way, start);
            way = Way.Look(body, start, end);
            way.Pass(ground);
        }

        var isLoop = entry.Loop || entry.Stride;
        var round = isLoop ? way.Round() : default;
        var (places, headings) = way.Root(isLoop, round);
        return Keys(body, way, places, headings, isLoop, metres, entry.Tags);
    }

    private static ClipFile Keys(Body body, Way way, double3[] places, double[] headings, bool isLoop, double metres, string[]? tags)
    {
        var looks = way.Count - 1;
        var count = Math.Max(2, (int)Math.Round(way.Seconds * KeysPerSecond * (body.Fine > 1 ? FinerKeys : 1)) + 1);
        var bones = body.Names.Length;
        var turns = new Turn[count * bones];
        var hips = new double3[count];
        var roots = new ClipRoot[count];
        var floor = way.Floor();
        for (var key = 0; key < count; key++)
        {
            var part = (double)key / (count - 1);
            var (place, heading) = (At(places, part * looks), At(headings, part * looks));
            var frame = body.At(way.Start + (part * way.Seconds));
            var back = Turn.About(new double3(0, 1, 0), -heading);
            hips[key] = back.Apply(frame.Hips + (way.Ground * (part * way.Seconds)) - place) - new double3(0, body.HipsAtRest + floor, 0);
            for (var bone = 0; bone < bones; bone++)
            {
                turns[(key * bones) + bone] = (back * frame.Turns[bone]).Unit();
            }

            var gone = Turn.About(new double3(0, 1, 0), -headings[0]).Apply(place - places[0]);
            roots[key] = new ClipRoot(new Vector2((float)gone.X, (float)gone.Z), (float)(heading - headings[0]), default);
        }

        if (isLoop)
        {
            Close(body.Names, turns, hips);
        }

        var contacts = Contacts(body, way, isLoop);
        return new ClipFile(
            body.Names,
            [.. turns.Select(static turn => new Quaternion((float)turn.X, (float)turn.Y, (float)turn.Z, (float)turn.W))],
            [.. roots.Select((root, key) => root with { Hips = new Vector3((float)hips[key].X, (float)hips[key].Y, (float)hips[key].Z) })],
            (float)way.Seconds, isLoop, (float)(body.Height * metres), contacts, [.. tags ?? []], body.Stance);
    }

    // What is left between the end and the start is spread over the whole loop.
    private static void Close(ImmutableArray<string> names, Turn[] turns, double3[] hips)
    {
        var last = hips.Length - 1;
        for (var bone = 0; bone < names.Length; bone++)
        {
            var (first, end) = (turns[bone], turns[(last * names.Length) + bone]);
            if (Turn.Apart(first, end) is var apart and > Gap)
            {
                throw new InvalidDataException(Say($"{names[bone]} is {2 * DetMath.Asin(Math.Min(1, apart)) * 180 / Math.PI:F0} degrees off at the end from where it was at the start: that is no loop. Choose another start and end, or 'stride'."));
            }

            var left = (first * end.Back).Unit();
            for (var key = 1; key <= last; key++)
            {
                ref var turn = ref turns[(key * names.Length) + bone];
                turn = key == last ? first : (Turn.Mix(Turn.None, left, (double)key / last) * turn).Unit();
            }
        }

        var gap = hips[0] - hips[last];
        for (var key = 1; key <= last; key++)
        {
            hips[key] = key == last ? hips[0] : hips[key] + (gap * ((double)key / last));
        }
    }

    // The straightest stride that ends most as it began, from one landing of the left foot to its next.
    private static (double Start, double End) BestStride(Way way, double start)
    {
        var landings = way.Down(leg: 0, isLoop: false).Select(static down => down.From).Where(static at => at > 0).ToArray();
        var best = (Score: double.MaxValue, From: 0, To: 0);
        for (var i = 0; i + 1 < landings.Length; i++)
        {
            var (from, to) = (landings[i], landings[i + 1]);
            if ((to - from) * way.Step is < 0.4 or > 2)
            {
                continue;
            }

            var gone = way.Over(to) - way.Over(from);
            gone -= new double3(0, gone.Y, 0);
            var length = gone.Length();
            if (length < 0.2)
            {
                continue;
            }

            // How far the way bends to the side, how far the body faces off it, and how far each bone is from where it was.
            var ahead = gone / length;
            var (bow, facing) = (0.0, 0.0);
            for (var at = from; at <= to; at++)
            {
                var off = way.Over(at) - way.Over(from);
                bow = Math.Max(bow, Math.Abs((off.X * ahead.Z) - (off.Z * ahead.X)));
                facing += Turned(way.Facing[at] - DetMath.Atan2(ahead.X, ahead.Z)) / (to - from + 1);
            }

            var score = way.Apart(from, to) + (0.6 * bow) + (0.25 * Math.Abs(facing));
            best = score < best.Score ? (score, from, to) : best;
        }

        return best.To > 0
            ? (start + (best.From * way.Step), start + (best.To * way.Step))
            : throw new InvalidDataException(Say($"there is no whole stride between {start:F2} and {start + way.Seconds:F2} s: the first leg's foot lands {landings.Length} times, and 0.4 to 2 s must lie between two landings."));
    }

    private static ImmutableArray<ClipContact> Contacts(Body body, Way way, bool isLoop)
    {
        var contacts = new List<ClipContact>();
        for (var leg = 0; leg < body.Feet.Length; leg++)
        {
            var foot = body.Names.IndexOf(body.Feet[leg]);
            foreach (var (from, to) in way.Down(leg, isLoop))
            {
                var (lands, lifts) = ((float)(from * way.Step), (float)(to * way.Step));
                contacts.Add(new ClipContact(foot, Math.Min(lands, (float)way.Seconds), isLoop ? Math.Min(lifts, lands + (float)way.Seconds) : Math.Min(lifts, (float)way.Seconds)));
            }
        }

        return [.. contacts.Where(static contact => contact.Lifts > contact.Lands).OrderBy(static contact => contact.Lands).ThenBy(static contact => contact.Bone)];
    }

    // Where a walk on the spot goes when somebody says only how fast: where it faces.
    private static double3 Direction(Way way) => new(DetMath.Sin(way.Facing.Average()), 0, DetMath.Cos(way.Facing.Average()));

    private static double3 At(double3[] values, double at)
    {
        var from = Math.Min((int)at, values.Length - 2);
        return values[from] + ((values[from + 1] - values[from]) * (at - from));
    }

    private static double At(double[] values, double at)
    {
        var from = Math.Min((int)at, values.Length - 2);
        return values[from] + ((values[from + 1] - values[from]) * (at - from));
    }

    // An angle between minus and plus half round.
    private static double Turned(double angle) => angle - (2 * Math.PI * Math.Floor((angle / (2 * Math.PI)) + 0.5));

    private static string Say(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    // Where the bones are at one moment: turns from the shared stance, places of the points looked at.
    private readonly record struct Moment(double3 Hips, Turn[] Turns, double3[] Places);

    // Whoever moves: turned to face +Z, on the ground, one hip height tall to the hips.
    private sealed class Body
    {
        private readonly SourceMovement _movement;
        private readonly int[] _bones;
        private readonly Turn _front;
        private readonly double3 _ground;
        private readonly Turn[] _fromStance;
        private readonly SourceBone[] _now;
        private readonly int _hips;

        public Body(SourceMovement movement, IReadOnlyList<(string Ours, int Bone)> map, SourceBone[] rest, ClipBody? who)
        {
            var legs = (who ?? ClipBody.Person).Legs!;
            Feet = [.. legs.Select(static leg => leg[^1])];
            (Fine, Low) = (who is null ? 1 : Finer, who?.Low ?? ClipCooker.Low);
            _movement = movement;
            _now = new SourceBone[movement.Bones.Length];

            // Knuckles without the rest of their fingers tell how the hands lie, and bend nothing.
            var names = map.Select(static pair => pair.Ours).ToArray();
            Names = [.. names.Where(name => !HumanoidStance.IsKnuckleOnly(name, names))];
            _bones = [.. map.Where(pair => Names.Contains(pair.Ours)).Select(static pair => pair.Bone)];
            var (left, right) = (Rest(legs[0][0]), Rest(legs[1][0]));
            var across = left - right;
            var down = Rest(Feet[0]) - left;
            if (!(-down.Y > 0.7 * down.Length()) || !(across.Length() > 1e-6 * down.Length()))
            {
                throw new InvalidDataException("the legs don't hang down along -Y while the body stands, one beside the other: the file has another axis up, or its rest is no stance. Name one that stands with 'rest'.");
            }

            _front = Turn.About(new double3(0, 1, 0), DetMath.Atan2(across.Z, across.X));

            // The ground is where the lowest point of the feet is, toes and tips of toes with them.
            var feet = Feet.Select(Bone).ToArray();
            var ground = feet.Min(foot => rest[foot].Position.Y);
            var tips = feet.ToArray();
            for (var i = 0; i < rest.Length; i++)
            {
                for (var side = 0; side < feet.Length; side++)
                {
                    if (HangsOn(i, feet[side]))
                    {
                        ground = Math.Min(ground, rest[i].Position.Y);
                        tips[side] = tips[side] == feet[side] ? i : tips[side];
                    }
                }
            }

            Height = (legs.Sum(leg => Rest(leg[0]).Y) / legs.Length) - ground;
            _hips = Bone((who ?? ClipBody.Person).Hips!);
            Hips = Names.IndexOf((who ?? ClipBody.Person).Hips!);
            _ground = new double3(0, ground, 0);
            HipsAtRest = Scaled(rest[_hips].Position).Y;

            // Each foot by its ankle, its toes and their tip, or by whatever hangs on it: it rolls over them, and the tip is what leaves the ground last.
            Points = [.. feet.SelectMany((foot, side) =>
            {
                var toes = who is not null ? tips[side] : Toes(side == 0 ? HumanoidBones.LeftToes : HumanoidBones.RightToes, tips[side]);
                return (int[])[foot, toes, Tip(toes)];
            })];
            PointsAtRest = [.. Points.Select(point => Scaled(rest[point].Position).Y)];

            // A person turns from the stance that all people share. Whoever else it is turns from how they stand themselves; how their legs point then goes along, for a body whose legs are bent otherwise.
            Stance = who is null ? [] : [.. Names.Select((name, i) =>
            {
                var leg = Array.Find(legs, leg => Array.IndexOf(leg, name) is >= 0 and var at && at < leg.Length - 1);
                if (leg is null)
                {
                    return ClipStance.AtRest;
                }

                var next = Names.IndexOf(leg[Array.IndexOf(leg, name) + 1]);
                var way = _front.Apply(rest[_bones[next]].Position - rest[_bones[i]].Position);
                if (!(way.Length() > 1e-9))
                {
                    return ClipStance.AtRest;
                }

                way /= way.Length();
                return new ClipStance(new Vector3((float)way.X, (float)way.Y, (float)way.Z), next);
            })];

            // From the people's stance to how its bones point at rest; how their own axes lie there means nothing outside the file.
            var toStance = HumanoidStance.TurnsFrom([.. names], [.. map.Select(pair => On(pair.Bone))], [.. map.Select(pair => _front.Apply(rest[pair.Bone].Position))]);
            _fromStance = [.. Names.Select(name => who is null ? toStance[Array.IndexOf(names, name)] : new doubleQuat(0, 0, 0, 1)).Select(static turn => new Turn(-turn.X, -turn.Y, -turn.Z, turn.W))];

            _atRest = [.. _bones.Select(bone => (rest[bone].Rotation.Back * _front.Back).Unit())];

            int Bone(string name) => _bones[Names.IndexOf(name)];

            double3 Rest(string name) => rest[Bone(name)].Position;

            int Toes(string name, int otherwise) => Names.IndexOf(name) is >= 0 and var i ? _bones[i] : otherwise;

            int Tip(int toes) => Array.FindIndex(movement.Parents, parent => parent == toes) is >= 0 and var tip ? tip : toes;

            // Which of the bones in the map it hangs on, past any that aren't.
            int On(int bone)
            {
                for (var parent = movement.Parents[bone]; parent >= 0; parent = movement.Parents[parent])
                {
                    for (var i = 0; i < map.Count; i++)
                    {
                        if (map[i].Bone == parent)
                        {
                            return i;
                        }
                    }
                }

                return -1;
            }

            bool HangsOn(int bone, int foot)
            {
                for (var parent = movement.Parents[bone]; parent >= 0; parent = movement.Parents[parent])
                {
                    if (parent == foot)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        private readonly Turn[] _atRest;

        public ImmutableArray<string> Names { get; }

        // Each leg's foot, by our name.
        public string[] Feet { get; }

        // How many times as often as a person it is looked at, and how high a point of a foot that stands may be.
        public int Fine { get; }

        public double Low { get; }

        // Which of the names the hips are.
        public int Hips { get; }

        public ImmutableArray<ClipStance> Stance { get; }

        // In the file's units.
        public double Height { get; }

        public double HipsAtRest { get; }

        // Of each leg the ankle, the toes and their tip.
        public int[] Points { get; }

        public double[] PointsAtRest { get; }

        public Moment At(double seconds)
        {
            _movement.Sample(seconds, _now);
            var turns = new Turn[_bones.Length];
            var places = new double3[_bones.Length + Points.Length];
            for (var i = 0; i < turns.Length; i++)
            {
                var bone = _now[_bones[i]];
                turns[i] = (_front * bone.Rotation * _atRest[i] * _fromStance[i]).Unit();
                places[Points.Length + i] = Scaled(bone.Position);
            }

            for (var i = 0; i < Points.Length; i++)
            {
                places[i] = Scaled(_now[Points[i]].Position);
            }

            return new Moment(Scaled(_now[_hips].Position), turns, places);
        }

        private double3 Scaled(double3 place) => _front.Apply(place - _ground) / Height;
    }

    // The way of a body over a stretch of time, looked at some 60 times a second.
    private sealed class Way
    {
        private readonly Body _body;
        private readonly Moment[] _moments;

        private Way(Body body, double start, double seconds, Moment[] moments)
        {
            (_body, Start, Seconds, _moments) = (body, start, seconds, moments);
            Step = seconds / (moments.Length - 1);
            Facing = new double[moments.Length];
            var hips = body.Hips;
            for (var i = 0; i < moments.Length; i++)
            {
                // Who lies on their belly or back, as a swimmer does, faces down or up: then they go the way their head points, or their feet.
                var ahead = moments[i].Turns[hips].Apply(new double3(0, 0, 1));
                ahead = Math.Abs(ahead.Y) > Lies ? moments[i].Turns[hips].Apply(new double3(0, -Math.Sign(ahead.Y), 0)) : ahead;
                var facing = DetMath.Atan2(ahead.X, ahead.Z);

                // Without jumps from one side of half round to the other.
                Facing[i] = i == 0 ? facing : Facing[i - 1] + Turned(facing - Facing[i - 1]);
            }
        }

        public double Start { get; }

        public double Seconds { get; }

        public double Step { get; }

        public int Count => _moments.Length;

        // Which way the hips face, in radians to the left of +Z.
        public double[] Facing { get; }

        // How fast the ground goes by under a body on the spot.
        public double3 Ground { get; private set; }

        public static Way Look(Body body, double start, double end)
        {
            var count = Math.Max(4, (int)Math.Round((end - start) * Looks * body.Fine)) + 1;
            var moments = new Moment[count];
            for (var i = 0; i < count; i++)
            {
                moments[i] = body.At(start + ((end - start) * i / (count - 1)));
            }

            return new Way(body, start, end - start, moments);
        }

        public void Pass(double3 ground) => Ground = ground;

        // Where the hips are over the ground.
        public double3 Over(int at) => _moments[at].Hips + (Ground * (at * Step));

        // How far the ground of the recording is off, by where the feet are when they are lowest.
        public double Floor() => Percentile([.. Enumerable.Range(0, Count).Select(Lowest)], 0.05);

        // The body walks on the spot if its feet go back under it while its hips stay: then as fast as they do.
        public double3 GroundSpeed()
        {
            var gone = _moments[^1].Hips - _moments[0].Hips;
            if (Math.Sqrt((gone.X * gone.X) + (gone.Z * gone.Z)) > 0.15 * Seconds)
            {
                return default;
            }

            var floor = Floor();
            var (x, z) = (new List<double>(), new List<double>());
            for (var i = 1; i + 1 < Count; i++)
            {
                for (var point = 0; point < _body.Points.Length; point++)
                {
                    if (Height(i, point) - floor < 0.02)
                    {
                        var speed = (_moments[i + 1].Places[point] - _moments[i - 1].Places[point]) / (2 * Step);
                        x.Add(-speed.X);
                        z.Add(-speed.Z);
                    }
                }
            }

            var ground = x.Count < 4 ? default : new double3(Percentile(x, 0.5), 0, Percentile(z, 0.5));
            return ground.Length() > 0.1 ? ground : default;
        }

        // How far the bones are from where they were, each from the hips and turned to face the same way.
        public double Apart(int from, int to)
        {
            var (a, b) = (_moments[from], _moments[to]);
            var turn = Turn.About(new double3(0, 1, 0), Facing[from] - Facing[to]);
            var sum = 0.0;
            for (var i = _body.Points.Length; i < a.Places.Length; i++)
            {
                sum += (turn.Apply(b.Places[i] - new double3(b.Hips.X, 0, b.Hips.Z)) - (a.Places[i] - new double3(a.Hips.X, 0, a.Hips.Z))).Length();
            }

            return sum / (a.Places.Length - _body.Points.Length);
        }

        // What one round of a loop adds: how far it goes, and how far it turns if it turns at all.
        public (double3 Gone, double Turned) Round()
        {
            var turned = Facing[^1] - Facing[0];
            var gone = Over(Count - 1) - Over(0);
            return (gone - new double3(0, gone.Y, 0), Math.Abs(turned) < 0.2 ? 0 : turned);
        }

        // Where the body is on the ground and which way it goes: the hips' way and facing without the sway of each step.
        public (double3[] Places, double[] Headings) Root(bool isLoop, (double3 Gone, double Turned) round)
        {
            var last = Count - 1;
            var (places, headings) = (new double3[Count], new double[Count]);
            var half = isLoop ? last / 2.0 : Even / Step / 2;
            for (var i = 0; i < Count; i++)
            {
                // As far to both sides; a clip that isn't a loop has less to even out near its ends.
                var reach = isLoop ? half : Math.Min(half, Math.Min(i, last - i));
                var (place, heading, weight) = (default(double3), 0.0, 0.0);
                for (var j = (int)Math.Ceiling(i - reach); j <= i + reach; j++)
                {
                    // The two outermost of a loop are the same moment: half of each.
                    var share = isLoop && reach == half && Math.Abs(j - i) == half ? 0.5 : 1;
                    var (at, facing) = Again(j, round);
                    (place, heading, weight) = (place + (at * share), heading + (facing * share), weight + share);
                }

                (places[i], headings[i]) = (new double3(place.X / weight, 0, place.Z / weight), heading / weight);
            }

            // One that goes on straight nearly the way it faces goes the way it goes: nobody's hips are quite square.
            var gone = places[last] - places[0];
            if (isLoop && round.Turned == 0 && gone.Length() > 0.1 * Seconds && Turned(DetMath.Atan2(gone.X, gone.Z) - headings[0]) is var off && Math.Abs(off) < Ahead)
            {
                for (var i = 0; i < Count; i++)
                {
                    headings[i] += off;
                }
            }

            return (places, headings);
        }

        // When a foot is down, from which look to which; past the last one in a loop that goes on into its next round.
        public List<(int From, int To)> Down(int leg, bool isLoop)
        {
            var round = Round();
            var looks = isLoop ? Count - 1 : Count;
            var first = 3 * leg;
            var lows = new[] { Lows(first), Lows(first + 1), Lows(first + 2) };
            var down = new bool[looks];
            for (var i = 0; i < looks; i++)
            {
                var most = (StillShare * Speed(i, -1)) + Still;
                for (var point = 0; point < lows.Length; point++)
                {
                    down[i] |= Height(i, first + point) - lows[point] < _body.Low && Speed(i, first + point) < most;
                }
            }

            // A loop is gone over from a look at which the foot changes, so that no time on the ground is cut in two.
            var begin = 0;
            for (var i = 0; isLoop && i < looks; i++)
            {
                if (down[i] && !down[(i + looks - 1) % looks])
                {
                    begin = i;
                    break;
                }
            }

            var found = new List<(int From, int To)>();
            for (var i = 0; i < looks; i++)
            {
                if (!down[(begin + i) % looks])
                {
                    continue;
                }

                var from = i;
                while (i + 1 < looks && down[(begin + i + 1) % looks])
                {
                    i++;
                }

                if (found.Count > 0 && from - found[^1].To <= Blink * _body.Fine)
                {
                    found[^1] = (found[^1].From, i + 1);
                }
                else
                {
                    found.Add((from, i + 1));
                }
            }

            // The same across the seam of a loop.
            if (isLoop && found.Count > 1 && looks - found[^1].To + found[0].From <= Blink * _body.Fine)
            {
                found[^1] = (found[^1].From, looks + found[0].To);
                found.RemoveAt(0);
            }

            return [.. found.Where(time => time.To - time.From >= Touch * _body.Fine)
                .Select(time => (From: (begin + time.From) % looks, Long: time.To - time.From)).Select(time => (time.From, isLoop ? time.From + time.Long : Math.Min(time.From + time.Long, Count - 1)))
                .OrderBy(static time => time.From)];

            double Lows(int point) => Percentile([.. Enumerable.Range(0, Count).Select(i => Height(i, point))], 0.05);

            // Of a point, or of the hips for -1, along the ground; the hips' over a quarter of a second.
            double Speed(int at, int point)
            {
                var reach = point < 0 ? Math.Max(1, (int)Math.Round(0.125 / Step)) : 1;
                var (before, after) = (isLoop ? at - reach : Math.Max(0, at - reach), isLoop ? at + reach : Math.Min(Count - 1, at + reach));
                var way = Place(after) - Place(before);
                return Math.Sqrt((way.X * way.X) + (way.Z * way.Z)) / ((after - before) * Step);

                double3 Place(int i)
                {
                    var (moment, more) = isLoop ? (((i % looks) + looks) % looks, (int)Math.Floor((double)i / looks)) : (i, 0);
                    var place = (point < 0 ? _moments[moment].Hips : _moments[moment].Places[point]) + (Ground * (moment * Step));
                    return more == 0 ? place : Carried(place, round, more);
                }
            }
        }

        // The hips over the ground and their facing at a look before the first or after the last, as the loop goes on.
        private (double3 Place, double Facing) Again(int at, (double3 Gone, double Turned) round)
        {
            var looks = Count - 1;
            if (at >= 0 && at <= looks)
            {
                return (Over(at), Facing[at]);
            }

            var more = (int)Math.Floor((double)at / looks);
            var moment = at - (more * looks);
            return (Carried(Over(moment), round, more), Facing[moment] + (more * (Facing[^1] - Facing[0])));
        }

        // A place some rounds later: turned about where the loop began and moved on, once for each round.
        private double3 Carried(double3 place, (double3 Gone, double Turned) round, int rounds)
        {
            var origin = Over(0);
            origin -= new double3(0, origin.Y, 0);
            for (var i = 0; i < Math.Abs(rounds); i++)
            {
                place = rounds > 0
                    ? origin + round.Gone + Turn.About(new double3(0, 1, 0), round.Turned).Apply(place - origin)
                    : origin + Turn.About(new double3(0, 1, 0), -round.Turned).Apply(place - origin - round.Gone);
            }

            return place;
        }

        private double Height(int at, int point) => _moments[at].Places[point].Y - _body.PointsAtRest[point];

        private double Lowest(int at) => Enumerable.Range(0, _body.Points.Length).Min(point => Height(at, point));

        private static double Percentile(List<double> values, double share)
        {
            values.Sort();
            return values[(int)(share * (values.Count - 1))];
        }
    }
}
