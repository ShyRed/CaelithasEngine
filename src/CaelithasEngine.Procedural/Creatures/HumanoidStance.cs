using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Creatures;

/// <summary>
/// The stance that cooked clips turn from (<c>ClipFile</c>): upright and facing +Z with +Y up and +X to the left, legs straight down, arms and fingers straight out to the sides, palms down.
/// </summary>
/// <remarks>
/// <para>
/// No body has to stand like that at rest. <see cref="TurnsFrom"/> says how the bones of one are turned to get there, whoever was recorded and whoever plays it. Both ends of a clip ask it, so that a hand faces on
/// any body where it faced as it was recorded.
/// </para>
/// <para>
/// A bone goes on from where the one it hangs on has been turned to, and from there the shortest way: an elbow bent at rest straightens as elbows do, and the forearm doesn't roll about its own length. Which way
/// a palm faces is told by the knuckles of index and middle finger. A forearm's two bones cross as the hand turns over, so it goes half of that way. A hand without knuckles goes on as its forearm does.
/// </para>
/// </remarks>
[Deterministic]
public static class HumanoidStance
{
    // Shorter than this is no way at all, in metres.
    private const double Nowhere = 1e-6;

    private static readonly doubleQuat None = new(0, 0, 0, 1);

    // Which way each bone points in the stance, and the bone it points to; null for the tip of a finger.
    private static readonly Dictionary<string, (double3 Way, string? Next)> Limbs = Find();

    /// <summary>How the bones of a body are turned from where they are at rest into the stance.</summary>
    /// <param name="names">What they are called, by <see cref="HumanoidBones"/>; empty for one without a name.</param>
    /// <param name="parents">Which one each hangs on, less than 0 for none. They may come in any order, but never hang on one another in a ring.</param>
    /// <param name="places">Where they are at rest, on a body that faces +Z with +Y up.</param>
    /// <returns>A turn for each. None for one that stands in the stance as it does at rest: hips, back, neck, head, shoulders, feet, and any bone by another name.</returns>
    /// <exception cref="ArgumentException">There are not as many of each.</exception>
    public static doubleQuat[] TurnsFrom(ReadOnlySpan<string> names, ReadOnlySpan<int> parents, ReadOnlySpan<double3> places)
    {
        if (parents.Length != names.Length || places.Length != names.Length)
        {
            throw new ArgumentException($"There are {names.Length} names, {parents.Length} parents and {places.Length} places: each bone has one of each.", nameof(names));
        }

        var body = new Body(names, parents, places, new doubleQuat?[names.Length]);
        var turns = new doubleQuat[names.Length];
        for (var i = 0; i < turns.Length; i++)
        {
            turns[i] = body.Turn(i);
        }

        return turns;
    }

    // Whether it is where a finger begins, and nothing of that finger follows: then it tells which way the palm faces, and nothing of how the finger is bent.
    internal static bool IsKnuckleOnly(string bone, IEnumerable<string> names) =>
        bone.EndsWith("Proximal", StringComparison.Ordinal) && Limbs.TryGetValue(bone, out var limb) && !names.Contains(limb.Next);

    private static Dictionary<string, (double3, string?)> Find()
    {
        var bones = new Dictionary<string, (double3, string?)>(StringComparer.Ordinal);
        foreach (var (side, sign) in ((string, int)[])[("left", 1), ("right", -1)])
        {
            var outwards = new double3(sign, 0, 0);
            Chain(side, outwards, "UpperArm", "LowerArm", "Hand", "MiddleProximal", "MiddleIntermediate", "MiddleDistal", null);
            Chain(side, outwards, "IndexProximal", "IndexIntermediate", "IndexDistal", null);

            // Thumbs lie ahead of the palm and a little below it.
            Chain(side, new double3(0.8144 * sign, -0.3563, 0.4581), "ThumbMetacarpal", "ThumbProximal", "ThumbDistal", null);
            Chain(side, new double3(0, -1, 0), "UpperLeg", "LowerLeg", "Foot");
        }

        return bones;

        void Chain(string side, double3 way, params ReadOnlySpan<string?> names)
        {
            for (var i = 0; i + 1 < names.Length; i++)
            {
                bones[side + names[i]] = (way, names[i + 1] is { } next ? side + next : null);
            }
        }
    }

    // Straight on from one direction of length 1 to another, the shortest way; half round about whatever lies across.
    private static doubleQuat Between(double3 from, double3 to)
    {
        var dot = double3.Dot(from, to);
        if (dot < -0.9999)
        {
            var across = double3.Cross(from, Math.Abs(from.X) < 0.7 ? new double3(1, 0, 0) : new double3(0, 0, 1));
            return Unit(across.X, across.Y, across.Z, 0);
        }

        var axis = double3.Cross(from, to);
        return Unit(axis.X, axis.Y, axis.Z, 1 + dot);
    }

    private static doubleQuat Unit(double x, double y, double z, double w)
    {
        var length = Math.Sqrt((x * x) + (y * y) + (z * z) + (w * w));
        return length > 1e-9 ? new doubleQuat(x / length, y / length, z / length, w / length) : None;
    }

    // The second first, then the first.
    private static doubleQuat Times(doubleQuat a, doubleQuat b) => Unit(
        (a.W * b.X) + (a.X * b.W) + (a.Y * b.Z) - (a.Z * b.Y),
        (a.W * b.Y) - (a.X * b.Z) + (a.Y * b.W) + (a.Z * b.X),
        (a.W * b.Z) + (a.X * b.Y) - (a.Y * b.X) + (a.Z * b.W),
        (a.W * b.W) - (a.X * b.X) - (a.Y * b.Y) - (a.Z * b.Z));

    private static double3 Apply(doubleQuat turn, double3 v)
    {
        var axis = new double3(turn.X, turn.Y, turn.Z);
        var twice = double3.Cross(axis, v) * 2;
        return v + (twice * turn.W) + double3.Cross(axis, twice);
    }

    private readonly ref struct Body(ReadOnlySpan<string> names, ReadOnlySpan<int> parents, ReadOnlySpan<double3> places, Span<doubleQuat?> known)
    {
        private readonly ReadOnlySpan<string> _names = names;
        private readonly ReadOnlySpan<int> _parents = parents;
        private readonly ReadOnlySpan<double3> _places = places;
        private readonly Span<doubleQuat?> _known = known;

        public doubleQuat Turn(int bone)
        {
            if (_known[bone] is { } turn)
            {
                return turn;
            }

            turn = None;
            if (Limbs.ContainsKey(_names[bone]))
            {
                // A bone by another name between two of ours, such as one that spreads a twist, is passed by.
                var on = _parents[bone];
                while (on >= 0 && !Limbs.ContainsKey(_names[on]))
                {
                    on = _parents[on];
                }

                turn = Onto(bone, on < 0 ? None : Turn(on));
                if (Hand(bone) is >= 0 and var hand)
                {
                    turn = hand == bone ? Times(Roll(hand, turn, isHalf: false), turn) : Times(Roll(hand, Onto(hand, turn), isHalf: true), turn);
                }
            }

            _known[bone] = turn;
            return turn;
        }

        // A bone turned as another already is, and then the shortest way to where it points in the stance.
        private doubleQuat Onto(int bone, doubleQuat from)
        {
            var (stands, next) = Limbs[_names[bone]];
            var end = next is null ? -1 : _names.IndexOf(next);
            var way = end < 0 ? default : _places[end] - _places[bone];
            var length = way.Length();
            return length > Nowhere ? Times(Between(Apply(from, way / length), stands), from) : from;
        }

        // The hand that says how far a bone rolls: a hand itself, or the one at the end of a forearm.
        private int Hand(int bone) =>
            _names[bone].EndsWith("Hand", StringComparison.Ordinal) ? bone : _names[bone].EndsWith("LowerArm", StringComparison.Ordinal) ? _names.IndexOf(Limbs[_names[bone]].Next!) : -1;

        // From where a hand turned like this has its knuckles, the index finger's before the middle one's, as they are with the palm down: about its length, all of that way or half of it.
        private doubleQuat Roll(int hand, doubleQuat turn, bool isHalf)
        {
            var side = _names[hand][..^"Hand".Length];
            var (index, middle) = (_names.IndexOf(side + "IndexProximal"), _names.IndexOf(side + "MiddleProximal"));
            if (index < 0 || middle < 0)
            {
                return None;
            }

            var along = Limbs[_names[hand]].Way;
            var across = Apply(turn, _places[index] - _places[middle]);
            across -= along * double3.Dot(across, along);
            var length = across.Length();
            if (!(length > Nowhere))
            {
                return None;
            }

            // The sine and cosine of the way to +Z, then of half of it, and once more for the half of that.
            var (sin, cos) = (double3.Dot(double3.Cross(across, new double3(0, 0, 1)), along) / length, across.Z / length);
            var roll = 1 + cos > 1e-6 ? Unit(0, 0, sin, 1 + cos) : new doubleQuat(0, 0, 1, 0);
            roll = isHalf ? Unit(0, 0, roll.Z, 1 + roll.W) : roll;
            return new doubleQuat(along.X * roll.Z, along.Y * roll.Z, along.Z * roll.Z, roll.W);
        }
    }
}
