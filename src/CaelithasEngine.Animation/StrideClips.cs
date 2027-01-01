using System.Collections.Immutable;
using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation;

/// <summary>The strides a body goes by, each a cooked clip at a speed of its own: a walk at 1.4 m/s, a run at 3. A <see cref="GaitDriver"/> plays them by the way walked, mixed by how fast it goes.</summary>
/// <remarks>
/// <para>
/// Each clip is a loop of one stride. It is put on this body's own bones first; how far a stride goes, where its feet land and how high its hips are is read off that, so it fits whoever goes by it. A clip whose
/// person was built much like the body looks best: one with other legs makes it crouch.
/// </para>
/// <para>
/// What is mixed between two speeds is how far a leg goes while it stands and how long it is in the air, as with people who go faster: the way on the ground hardly changes. Below the slowest it mixes towards standing.
/// Above the fastest strides get longer, as far as legs reach, and then quicker. A clip is best within a fifth of its own speed; farther off, list another. By a run made
/// for 3 m/s it gets hard from about 3.6 on, and at 5 the hips are thrown up and down with twice their weight.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var strides = new StrideClips(human.Skeleton, human.Names).Add(1.4f, walk).Add(3.0f, run);
/// var driver = new GaitDriver(human.Skeleton, strides);
/// </code>
/// </example>
/// <param name="skeleton">The body.</param>
/// <param name="names">What its bones are called, one for each. Bones that no clip moves go along with what they hang on.</param>
/// <exception cref="ArgumentException">There are more or fewer names than bones.</exception>
public sealed class StrideClips(Skeleton skeleton, BoneNames names)
{
    private readonly BoneNames _names = names?.All.Length == skeleton?.Bones.Length ? names! : throw new ArgumentException("There has to be a name for each bone, empty for one no clip moves.", nameof(names));
    // How much of what a slope takes from one side of the hips' reach feet make up for by standing farther up it. With all of it the hips stay as high as on the level, but somebody who runs downhill has both feet behind them and seems to
    // fall; with a third they step as on the level, and lean by the same share.
    private const float SlopeShare = 0.35f;

    // On more legs the trunk lies along the slope, and its legs with it. With none of it the forelegs landed 9 cm short of ground that falls 12 degrees, and slid; with all of it hooves lag behind as the gait changes.
    private const float SlopeShareOnMore = 0.7f;

    private readonly List<StrideClip> _clips = [];
    private readonly List<Gait> _gaits = [];

    // The bones that any of the clips moves: in one that doesn't, they hang as at rest.
    private readonly bool[] _moves = new bool[skeleton?.Bones.Length ?? 0];

    internal Skeleton Skeleton => skeleton;

    internal bool Moves(int bone) => _moves[bone];

    internal IReadOnlyList<StrideClip> Clips => _clips;

    // What a driver goes by where a clip has nothing to say: numbers read off each clip.
    internal ImmutableArray<Gait> Gaits => [.. _gaits.Select((gait, i) => i + 1 < _gaits.Count ? gait with { Until = (gait.Speed + _gaits[i + 1].Speed) / 2 } : gait)];

    /// <summary>One more stride, for a faster speed than the last.</summary>
    /// <param name="speed">How fast the body goes when it plays this clip alone, in metres a second. The clip's own is best: <see cref="ClipFile.Speed"/> for a body as big as who was recorded, and as much more or less as the root of how much bigger or smaller it is.</param>
    /// <param name="clip">A loop of one stride in which each foot comes down once.</param>
    /// <returns>This list.</returns>
    /// <exception cref="ArgumentException">The clip is no loop, stands still, or a foot of the body doesn't come down once in it.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The speed isn't above the last one's.</exception>
    public StrideClips Add(float speed, ClipFile clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        if (!(speed > (_gaits.Count > 0 ? _gaits[^1].Speed : 0)) || !float.IsFinite(speed))
        {
            throw new ArgumentOutOfRangeException(nameof(speed), speed, "Strides are listed from the slowest to the fastest, each above 0 m/s.");
        }

        var stride = new StrideClip(clip, skeleton, _names);
        var (down, air) = (stride.Duty * stride.Stride / speed, (1 - stride.Duty) * stride.Stride / stride.Speed);
        _clips.Add(stride);
        for (var i = 0; i < _moves.Length; i++)
        {
            _moves[i] |= stride.Moves(i);
        }

        _gaits.Add(new Gait
        {
            Phases = stride.Phases, Duty = down / (down + air), Stride = speed * (down + air), Speed = speed, Trail = stride.Trail, Leans = skeleton.Legs.Length == 2 ? SlopeShare : SlopeShareOnMore, Lift = 0.1f * stride.Stride, Longest = 1.3,
        });
        return this;
    }
}

// One stride on one body: every bone's turn, the hips, and each leg's way seen from the body, by the share of the stride from the first leg's landing on.
internal sealed class StrideClip
{
    // By how much hips are leveled at most, in radians.
    private const float MostTilt = 0.07f;

    private readonly int _keys;
    private readonly int _bones;
    private readonly Quaternion[] _turns;
    private readonly bool[] _moves;
    private readonly Vector3[] _hips;
    private readonly LegWay[] _legs;

    public StrideClip(ClipFile clip, Skeleton skeleton, BoneNames names)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(names);
        if (!clip.IsLoop || skeleton.Legs.IsEmpty)
        {
            throw new ArgumentException("A stride is a loop, for a body with legs.", nameof(clip));
        }

        var rest = skeleton.Bones;
        (_keys, _bones) = (clip.Keys, rest.Length);
        (_turns, _moves, _hips) = (new Quaternion[_keys * _bones], new bool[_bones], new Vector3[_keys]);
        var contacts = new (double Lands, double Duty)[skeleton.Legs.Length];
        for (var i = 0; i < contacts.Length; i++)
        {
            var name = names.All[skeleton.Legs[i].Foot];
            var found = clip.Contacts.Where(contact => clip.Bones[contact.Bone] == name).ToArray();
            contacts[i] = found is [var once]
                ? (once.Lands / clip.Seconds, (once.Lifts - once.Lands) / clip.Seconds)
                : throw new ArgumentException($"'{name}' comes down {found.Length} times in the clip: a stride has each foot of the body down once.", nameof(clip));
        }

        // The clip's turns on this body, then where they put its bones.
        var fitted = Clip.From(clip, "stride", skeleton, names);
        var clipBone = new int[_bones];
        for (var i = 0; i < _bones; i++)
        {
            clipBone[i] = names.All[i].Length > 0 ? fitted.Bones.IndexOf(names.All[i]) : -1;
            _moves[i] = clipBone[i] >= 0;
        }

        var height = skeleton.Legs.Average(leg => rest[leg.Upper].Position.Y);

        // Every foot stands as long as they do on average, about the middle of its own time: when one lands and lifts is known to a hundredth of a second, and one squeezed into less time would lag behind the ground.
        Duty = (float)contacts.Average(static contact => contact.Duty);
        _legs = [.. skeleton.Legs.Select((leg, i) => new LegWay(leg, skeleton, _keys, Wrap(contacts[i].Lands + ((contacts[i].Duty - Duty) / 2)), Duty))];
        Put(Quaternion.Identity);
        if (_legs is [var one, var other] && MathF.Abs(rest[skeleton.Legs[0].Upper].Position.X - rest[skeleton.Legs[1].Upper].Position.X) is var wide && wide > 0.05f * height)
        {
            // Two feet stand equally high, but hips are measured with one side a little higher. Leveled by a few degrees, neither leg is stretched and the other bent all along.
            var tilt = (other.Lies() - one.Lies()) / (rest[skeleton.Legs[0].Upper].Position.X - rest[skeleton.Legs[1].Upper].Position.X);
            Put(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, Math.Clamp(tilt, -MostTilt, MostTilt)));
        }

        void Put(Quaternion level)
        {
            var (now, places) = (new Quaternion[_bones], new Vector3[_bones]);
            for (var key = 0; key < _keys; key++)
            {
                _hips[key] = clip.Roots[key].Hips * height;
                for (var i = 0; i < _bones; i++)
                {
                    var own = _moves[i] ? fitted.TurnAtKey(clipBone[i], key) : Quaternion.Identity;
                    var on = rest[i].Parent;

                    // What hangs on the hips stays as it was turned.
                    own = on < 0 ? own * level : on == 0 ? Quaternion.Conjugate(level) * own : own;
                    (now[i], places[i], _turns[(key * _bones) + i]) = on < 0
                        ? (own, rest[0].Position + _hips[key], own)
                        : (Quaternion.Normalize(now[on] * own), places[on] + Vector3.Transform(rest[i].Position - rest[on].Position, now[on]), own);
                }

                foreach (var leg in _legs)
                {
                    leg.Take(key, places, now);
                }
            }
        }

        // How far the ground goes by is how far this body's own feet go back while they stand. No two bodies have hips, legs and feet in one proportion, so a ratio of heights would let them slide.
        Stride = _legs.Average(static leg => leg.GoesBack());
        if (!(Stride > 0.1f * height))
        {
            throw new ArgumentException("The clip stands still: its feet don't go back under the body.", nameof(clip));
        }

        Stride = StandsStill(Stride);

        // Longer legs swing slower, as a longer pendulum does: a body twice as big takes 1.4 times as long for a stride, and goes 1.4 times as fast.
        Seconds = clip.Seconds * MathF.Sqrt(height / clip.HipHeight);
        Phases = [.. _legs.Select(leg => (float)Wrap(leg.Lands - _legs[0].Lands))];

        // Whoever was recorded wore other shoes, and floats or sinks a little on this body: the feet that stand are on the ground.
        var middle = new Vector3(0, _legs.Average(static leg => leg.Lies()), 0);
        for (var key = 0; key < _keys; key++)
        {
            _hips[key] -= middle;
        }

        foreach (var leg in _legs)
        {
            leg.Move(key => -middle);
            leg.FitFoot();
        }

        Trail = _legs.Average(leg => leg.Trail(Stride));
        foreach (var leg in _legs)
        {
            leg.Stands(Trail, Stride);
        }

        // A body with other proportions than whoever was recorded may be too short in the leg for the stride. It goes with its hips that much lower all along, rather than come down for it at every step.
        var ik = new LegIk(skeleton);
        var crouch = _legs.Select((leg, i) => leg.Lacks(ik.Length(i), Stride)).Max();
        for (var key = 0; key < _keys; key++)
        {
            _hips[key].Y -= crouch;
        }

        foreach (var leg in _legs)
        {
            leg.Crouch(crouch);
        }
    }

    // Nobody goes on quite evenly: a body slows down and speeds up a little within a stride, while a clip's middle and a game's body go on at one speed. So hips sway ahead and back by the difference, and
    // the clip's feet stand still as they stand, or legs would be bent and stretched for it. Gives how far the ground goes by.
    private float StandsStill(float stride)
    {
        const float Even = 0.1f;
        var (round, way) = (_keys - 1, new float[_keys]);
        for (var key = 0; key < round; key++)
        {
            var (goes, weight) = (stride / round * Even, Even);
            foreach (var leg in _legs)
            {
                var (back, stands) = leg.GoesBack(key);
                (goes, weight) = (goes + (back * stands), weight + stands);
            }

            way[key + 1] = way[key] + (goes / weight);
        }

        var whole = way[round];
        for (var key = 0; key < _keys; key++)
        {
            way[key] -= whole * key / round;
        }

        Vector3 Sways(int key) => new(0, 0, way[key % round]);
        for (var key = 0; key < _keys; key++)
        {
            _hips[key] += Sways(key);
        }

        foreach (var leg in _legs)
        {
            leg.Move(Sways);
        }

        return whole;
    }

    public float Stride { get; }

    public float Seconds { get; }

    public float Duty { get; }

    public float Speed => Stride / Seconds;

    public float Trail { get; }

    public ImmutableArray<float> Phases { get; }

    public bool Moves(int bone) => _moves[bone];

    [HotPath]
    public Quaternion Turn(int bone, double phase)
    {
        var at = Around(_legs[0].Lands + phase, _keys);
        var (p, q, r, s) = (_turns[(at.A * _bones) + bone], _turns[(at.B * _bones) + bone], _turns[(at.C * _bones) + bone], _turns[(at.D * _bones) + bone]);
        p = Quaternion.Dot(p, q) < 0 ? -p : p;
        r = Quaternion.Dot(r, q) < 0 ? -r : r;
        s = Quaternion.Dot(s, r) < 0 ? -s : s;
        return Quaternion.Normalize((p * at.W.X) + (q * at.W.Y) + (r * at.W.Z) + (s * at.W.W));
    }

    // How far the hips are from where they are at rest.
    [HotPath]
    public Vector3 Hips(double phase) => At(_hips, Around(_legs[0].Lands + phase, _keys));

    // Where the hip of a leg is, seen from the body.
    [HotPath]
    public Vector3 Hip(int leg, double phase) => _legs[leg].Hip(_legs[0].Lands + phase);

    // A leg by the share of its own stride since it landed, of which it stands for a share that may differ from the clip's.
    [HotPath]
    public LegMoment Leg(int leg, double since, double duty) => _legs[leg].At(since, duty);

    // Where a foot is put down, beside what the gait has for all of them: nobody walks quite evenly.
    public Vector3 Beside(int leg) => _legs[leg].Beside;

    // How fast the clip's ankle leaves the place of a foot that stands as it lands, in metres for each stride, but for the ground's own way.
    public Vector3 Settles(int leg) => _legs[leg].Settles;

    private static double Wrap(double x) => x - Math.Floor(x);

    private static Vector3 At(Vector3[] values, in Keys at) => (values[at.A] * at.W.X) + (values[at.B] * at.W.Y) + (values[at.C] * at.W.Z) + (values[at.D] * at.W.W);

    private static float At(float[] values, in Keys at) => (values[at.A] * at.W.X) + (values[at.B] * at.W.Y) + (values[at.C] * at.W.Z) + (values[at.D] * at.W.W);

    // The two keys around a share of the stride and one more on either side, round the loop, and the weights of a curve through them whose slope never jumps.
    private static Keys Around(double phase, int keys)
    {
        var round = keys - 1;
        var at = Wrap(phase) * round;
        var key = Math.Min((int)at, round - 1);
        var t = (float)(at - key);
        return new Keys(
            (key + round - 1) % round, key, (key + 1) % round, (key + 2) % round,
            new Vector4((((-0.5f * t) + 1) * t * t) - (0.5f * t), (((1.5f * t) - 2.5f) * t * t) + 1, (((-1.5f * t) + 2) * t * t) + (0.5f * t), ((0.5f * t) - 0.5f) * t * t));
    }

    private readonly record struct Keys(int A, int B, int C, int D, Vector4 W);

    // One leg's way, seen from the body.
    private sealed class LegWay(Leg leg, Skeleton skeleton, int keys, double lands, double duty)
    {
        private readonly Vector3[] _ankle = new Vector3[keys];
        private readonly Vector3[] _ball = new Vector3[keys];
        private readonly Vector3[] _knee = new Vector3[keys];
        private readonly float[] _roll = new float[keys];
        private readonly float[] _toes = new float[keys];
        private readonly Vector3[] _hip = new Vector3[keys];
        private readonly FootShape _shape = new(leg, skeleton);
        private readonly float _give = MostGive * (skeleton.Bones[leg.Upper].Position.Y - leg.Sole.Y);
        private float _lies;

        public double Lands => lands;

        public Vector3 Settles { get; private set; }

        public Vector3 Beside { get; private set; }

        // How far to the side it stands, and how much farther ahead it lands than the feet do on average.
        public void Stands(float trail, float stride) =>
            Beside = new Vector3(Enumerable.Range(0, 33).Average(i => Sole(i / 32.0).X) - leg.Sole.X, 0, ComesDown(stride) - leg.Sole.Z - ((0.5f - trail) * (float)duty * stride));

        public void Take(int key, Vector3[] places, Quaternion[] turns)
        {
            (_ankle[key], _hip[key]) = (places[leg.Foot], places[leg.Upper]);
            _roll[key] = Pitch(turns[leg.Foot]);
            _toes[key] = _shape.Toes < 0 ? 0 : Pitch(turns[_shape.Toes]);
            _ball[key] = places[_shape.Toes < 0 ? leg.Foot : _shape.Toes];
            _knee[key] = Vector3.Transform(Vector3.Transform(leg.Pole, turns[leg.Upper]), Quaternion.Conjugate(turns[0]));
        }

        public void Move(Func<int, Vector3> by)
        {
            for (var key = 0; key < keys; key++)
            {
                (_ankle[key], _ball[key], _hip[key]) = (_ankle[key] + by(key), _ball[key] + by(key), _hip[key] + by(key));
            }
        }

        // Whoever was recorded has another heel and other toes. Turned as far as theirs, this body's foot would hold its ankle 1 to 3 cm too high as it lands and lifts, and bend the knee for it.
        public void FitFoot()
        {
            _lies = -Lies();

            // As it lands on its heel the foot turns up by a few degrees less, until the ankle is no higher than the clip's: all of that as it lands, and less towards the middle of its time down, where it lies flat.
            var turns = new float[keys];
            for (var key = 0; key < keys; key++)
            {
                var share = Wrap((key / (double)(keys - 1)) - lands) / duty;
                turns[key] = Fits(_roll[key], _ankle[key].Y) * (float)(share < 1 ? 1 - Eased(1 - Math.Abs((2 * share) - 1)) : 1);
            }

            // In the air it goes over to how it lands. As it lifts nothing is taken away.
            var landed = StrideClip.At(turns, Around(lands, keys));
            for (var key = 0; key < keys; key++)
            {
                var air = (Wrap((key / (double)(keys - 1)) - lands) - duty) / (1 - duty);
                _roll[key] += air <= 0 ? turns[key] : landed * (float)Eased((air - 0.6) / 0.4);
            }

            float Fits(float roll, float height)
            {
                const float Little = 0.01f;
                var (most, turn) = (MathF.Min(MostFit, -roll / 1.5f), 0f);
                if (most < 1e-4f)
                {
                    return 0;
                }

                for (var i = 0; i < 3; i++)
                {
                    turn -= (_shape.Over(roll + turn, 0).Y - height) * 2 * Little / (_shape.Over(roll + turn + Little, 0).Y - _shape.Over(roll + turn - Little, 0).Y);
                    turn = Math.Clamp(turn, 0, most);
                }

                return most * MathF.Tanh(turn / most);
            }
        }

        // How far the ground goes by in a stride, by the ball of the foot while the foot lies on it.
        public float GoesBack()
        {
            var (from, to) = (0.2 * duty, 0.65 * duty);
            return (StrideClip.At(_ball, Around(lands + from, keys)).Z - StrideClip.At(_ball, Around(lands + to, keys)).Z) / (float)(to - from);
        }

        // How far the hips would have to come down on level ground for this leg to reach its foot as long as it stands.
        public float Lacks(float length, float stride)
        {
            var most = 0f;
            for (var i = 0; i <= 32; i++)
            {
                var at = Around(lands + (i / 32.0 * duty), keys);
                var place = new Vector3(leg.Sole.X + Beside.X, 0, ComesDown(stride) - (i / 32f * (float)duty * stride));
                most = MathF.Max(most, LegIk.Missing(StrideClip.At(_hip, at) - place - Over(at), Reaches * length));
            }

            return most;
        }

        public void Crouch(float by)
        {
            for (var key = 0; key < keys; key++)
            {
                _hip[key].Y -= by;
            }
        }

        // How far back the sole goes from a key to the next, and how firmly it stands then: not at all in the air, and little as it lands and lifts.
        public (float Way, float Stands) GoesBack(int key)
        {
            var share = Wrap(((key + 0.5) / (keys - 1)) - lands) / duty;
            return share >= 1 ? default : (SoleAt(key).Z - SoleAt(key + 1).Z, (float)(4 * share * (1 - share)));

            Vector3 SoleAt(int k)
            {
                var at = Around(k / (double)(keys - 1), keys);
                return StrideClip.At(_ankle, at) - Over(at);
            }
        }

        // How high the sole is while the foot lies flat.
        public float Lies() => Enumerable.Range(0, 17).Average(i => Around(lands + ((0.3 + (0.02 * i)) * duty), keys) is var at ? StrideClip.At(_ankle, at).Y - _shape.Over(StrideClip.At(_roll, at), 0).Y : 0);

        // How much farther behind the hips than ahead it stands, as a share of its way on the ground, if it lands where the clip's own does.
        public float Trail(float stride)
        {
            const double Little = 0.04;
            Settles = (Off(Little) - Off(0)) / (float)Little;
            return 0.5f - ((ComesDown(stride) - leg.Sole.Z) / ((float)duty * stride));

            Vector3 Off(double since)
            {
                var at = Around(lands + since, keys);
                return Over(at) - StrideClip.At(_ankle, at);
            }
        }

        public Vector3 Hip(double phase) => StrideClip.At(_hip, Around(phase, keys));

        public LegMoment At(double since, double share)
        {
            var at = Around(lands + Bend(since, share, duty), keys);
            var (ankle, roll, toes) = (StrideClip.At(_ankle, at), StrideClip.At(_roll, at), StrideClip.At(_toes, at));
            var (stands, gives) = Down(ankle.Y, _shape.Rolls(roll), toes);
            return new LegMoment(ankle, roll, toes, stands, gives, StrideClip.At(_knee, at), StrideClip.At(_hip, at));
        }

        // Where along the way it lands. A hoof comes down on its heel and says so only once it lies flat: by where it is through the middle of its stand, and how far the ground has gone by then.
        private float ComesDown(float stride) =>
            _shape.IsHoof ? Enumerable.Range(4, 9).Average(i => Sole(i / 16.0).Z + (i / 16f * (float)duty * stride)) : Sole(0).Z;

        // Where the sole would lie flat under the foot as it is rolled, at a share of its time down.
        private Vector3 Sole(double share)
        {
            var at = Around(lands + (share * duty), keys);
            return StrideClip.At(_ankle, at) - Over(at);
        }

        // Where the ankle of this body's foot is over a sole that stands there, rolled as in the clip.
        private Vector3 Over(in Keys at)
        {
            var roll = _shape.Rolls(StrideClip.At(_roll, at));
            var (stands, gives) = Down(StrideClip.At(_ankle, at).Y, roll, StrideClip.At(_toes, at));
            return _shape.Over(roll, stands) - new Vector3(0, gives, 0);
        }

        // How the toes of a foot are turned that stands, and how far its sole gives, for the ankle to be as high as the clip's: a leg that is nearly straight shows every centimetre.
        private (float Toes, float Gives) Down(float ankle, float roll, float toes)
        {
            // As the heel comes up the toes tip over as far as that takes. By how far the clip's own turn up it would be too much or too little: whoever was recorded has other toes.
            // They begin to softly: a foot that rolls higher than the clip's for a while has no use for it until then.
            if (_shape.IsHoof)
            {
                // A hoof stands as the clip's does: flat, then over its tip. The pastern on it gives of itself.
                return (MathF.Max(0, toes), 0);
            }

            var rise = (ankle + _lies - _shape.Over(roll, 0).Y) / _give;
            var stands = roll > 0 ? _shape.ToesUp(_give * (rise > 20 ? rise : MathF.Log(1 + MathF.Exp(rise))) * (float)Eased(roll / 0.2)) : toes * (float)Eased(-roll / 0.3);

            // Under the weight a heel and a sole give by some millimetres, as they do.
            return (stands, _give * MathF.Tanh(MathF.Max(0, _shape.Over(roll, stands).Y - ankle) / _give));
        }

        private static double Eased(double x) => Math.Clamp(x, 0, 1) is var y ? y * y * (3 - (2 * y)) : 0;

        // When in the clip the leg is where it is now: landing and lifting fall together, and in between the clip never changes its pace at once.
        private static double Bend(double at, double ours, double theirs)
        {
            var (down, air) = (theirs / ours, (1 - theirs) / (1 - ours));
            var knot = 2 * down * air / (down + air);
            var (start, wide, from, slope) = at < ours ? (0.0, ours, 0.0, down) : (ours, 1 - ours, theirs, air);
            var x = Math.Clamp((at - start) / wide, 0, 1);
            return from + (wide * ((slope * x * x * (3 - (2 * x))) + (knot * x * (1 - x) * (1 - (2 * x)))));
        }

        // Above 0 with the heel up: the turn about the foot's own left, however far it points outward.
        private static float Pitch(Quaternion turn)
        {
            var q = Quaternion.Conjugate(Quaternion.Normalize(new Quaternion(0, turn.Y, 0, turn.W))) * turn;
            var up = Math.Clamp(2 * q.X * q.W, -1, 1);
            var ahead = MathF.Sqrt(1 - (up * up));
            return MathF.Atan2(up, q.X * q.X > 0.5f ? -ahead : ahead);
        }

        // By how much a foot turns less than the clip's at most, so that it fits, in radians.
        private const float MostFit = 0.2f;

        // How straight a leg gets for that, as a share of its length.
        private const float Reaches = 0.998f;

        // How far a sole gives at most, as a share of the hips' height: 9 mm for a grown person.
        private const float MostGive = 0.01f;
    }
}

// A leg at one moment of a clip, seen from the body: its ankle, how foot and toes are turned up or down, how the toes are while they stand, how far its sole gives then, where its knee points, and its hip.
internal readonly record struct LegMoment(Vector3 Ankle, float Roll, float Toes, float Stands, float Gives, Vector3 Knee, Vector3 Hip)
{
    public static LegMoment Mix(in LegMoment a, in LegMoment b, float part) => new(
        Vector3.Lerp(a.Ankle, b.Ankle, part), float.Lerp(a.Roll, b.Roll, part), float.Lerp(a.Toes, b.Toes, part), float.Lerp(a.Stands, b.Stands, part), float.Lerp(a.Gives, b.Gives, part), Vector3.Lerp(a.Knee, b.Knee, part), Vector3.Lerp(a.Hip, b.Hip, part));

    // With foot and toes turned by a share of it.
    public LegMoment Partly(float share) => this with { Roll = Roll * share, Toes = Toes * share, Gives = Gives * share };

    // As it is while the foot stands.
    public LegMoment Down => this with { Toes = Stands };
}

// A foot's heel, ankle, ball and tip: where the ankle is over a sole that stands, however the foot is rolled.
internal sealed class FootShape
{
    private readonly Vector3 _ankle;
    private readonly Vector3 _ball;
    private readonly Vector3 _heel;
    private readonly Vector3 _tip;
    private readonly float _highest;
    private readonly bool _isHoof;

    public FootShape(Leg leg, Skeleton skeleton)
    {
        Toes = -1;
        for (var i = skeleton.Bones.Length - 1; i > 0; i--)
        {
            Toes = skeleton.Bones[i].Parent == leg.Foot ? i : Toes;
        }

        (_isHoof, Toes) = leg.Hoof >= 0 ? (true, leg.Hoof) : (false, Toes);

        (_ankle, _heel, _tip) = (skeleton.Bones[leg.Foot].Position - leg.Sole, new Vector3(0, 0, -leg.Heel), new Vector3(0, 0, leg.Toe));

        // Without toes the whole foot rolls over its tip.
        _ball = Toes < 0 ? _tip : skeleton.Bones[Toes].Position - leg.Sole;
        Reach = _ball.Z - _ankle.Z;
        _highest = MathF.Atan2(MathF.Max(0.01f, Reach), MathF.Max(0.01f, _ankle.Y - _ball.Y));
    }

    // The bone of the toes, or of a hoof, or -1.
    public int Toes { get; }

    // Whether the foot stands on a hoof: then it turns about the hoof's joint both ways, and goes down behind it as it bears weight, where a person's comes to stand on its heel.
    public bool IsHoof => _isHoof;

    // How far ahead of the ankle the ball is.
    public float Reach { get; }

    // How far the toes turn over their tip for the ball to come up that far.
    public float ToesUp(float rise)
    {
        // Toes that point outward turn about the foot's left all the same.
        var length = new Vector2(_ball.Y, _ball.Z - _tip.Z).Length();
        return length < 1e-3f || rise <= 0 ? 0 : MathF.Asin(MathF.Min(0.95f, (_ball.Y + rise) / length)) - MathF.Asin(_ball.Y / length);
    }

    // How far a foot that stands rolls for a roll of the clip's: softly no farther than to where its ankle is right over its ball and highest. A short foot under a high ankle, as a stone's, gets there soon.
    [HotPath]
    public float Rolls(float roll)
    {
        // A pastern goes as far as the clip's: what comes off the ground with it is the hoof, which has its own turn.
        if (_isHoof)
        {
            return roll;
        }

        var easy = 0.7f * _highest;
        return roll <= easy ? roll : easy + ((_highest - easy) * MathF.Tanh((roll - easy) / (_highest - easy)));
    }

    // An ankle whose heel came up by about that much: turned about the ball, which stays where it is.
    [HotPath]
    public BoneTransform HeelUp(in BoneTransform ankle, float rise)
    {
        var lever = _ankle - _ball;
        var turn = Quaternion.Normalize(ankle.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitX, rise / MathF.Max(0.02f, Reach)));
        return new BoneTransform(ankle.Position - Vector3.Transform(lever, ankle.Rotation) + Vector3.Transform(lever, turn), turn);
    }

    // Where the ball is with the toes turned over their tip.
    [HotPath]
    public Vector3 Ball(float toes) => _tip + Vector3.Transform(_ball - _tip, Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.Max(0, toes)));

    [HotPath]
    public Vector3 Over(float roll, float toes) => roll < 0 && !_isHoof
        ? _heel + Vector3.Transform(_ankle - _heel, Quaternion.CreateFromAxisAngle(Vector3.UnitX, roll))
        : Ball(toes) + Vector3.Transform(_ankle - _ball, Quaternion.CreateFromAxisAngle(Vector3.UnitX, roll));
}
