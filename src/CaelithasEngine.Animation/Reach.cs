using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation;

/// <summary>Which bones of a body reach for something, and with what: a neck and its muzzle, an arm and its palm, a crane and its hook.</summary>
/// <param name="From">The name of the first bone that bends, such as the neck's lowest or the upper arm.</param>
/// <param name="To">The name of the last one, which hangs on the first by itself or over others. The same for something stiff that only points.</param>
/// <param name="Tip">What gets there: a point of the last bone, in metres from its joint, in the body's axes at rest.</param>
public sealed record ReachPlan(string From, string To, Vector3 Tip)
{
    /// <summary>Which way of the last bone <see cref="Reach.Go"/>'s <c>facing</c> means, in the body's axes at rest: a palm's front. Null is from its joint to the tip, as a muzzle points.</summary>
    public Vector3? Front { get; init; }

    /// <summary>Which way the bones between bend out, seen from what the first one hangs on, at rest: an elbow back and down. Null is the way they bend in the pose.</summary>
    public Vector3? Bend { get; init; }
}

/// <summary>Bends a few bones so that their end gets to a place: a muzzle to the grass, a palm to a door, a hook to its load.</summary>
/// <remarks>
/// <para>
/// It goes over a pose after the gait and its <see cref="PoseLayers"/>, and before <see cref="SwingingChains"/>. Several may be on one body, each
/// with bones of its own. All that hangs on its bones comes along; what doesn't stays to the bit, and one that is at rest costs nothing.
/// </para>
/// <para>
/// No bone changes its length. Two bend as an arm does, more share the bend evenly. A place out of reach is pointed at, stretched. Beginning,
/// ending and going elsewhere never jump: place, facing and share each go on from where they are and how fast they go.
/// </para>
/// <para>Owned by one thread. <see cref="Apply"/> allocates nothing.</para>
/// </remarks>
/// <example>
/// <code>
/// var muzzle = new Reach(hind.Skeleton, hind.Names, new ReachPlan("neck", "head", Tip: new Vector3(0, -0.15f, 0.34f)));
/// muzzle.Go(new Vector3(0, 0.1f, 0.8f), facing: -Vector3.UnitY);
///
/// // Each Frame:
/// driver.Advance(ground, motion, seconds);
/// muzzle.Apply(driver.Pose, seconds);
/// </code>
/// </example>
public sealed class Reach
{
    // How often a spring's own time fits into a fade: after it a hundredth of the way is left.
    private const double Springs = 6.6;

    // So little of the way is no way at all: under a millimetre at the end of an arm.
    private const float Rest = 1e-3f;

    // How far two bones fold at most, and how far all of them curl up together, in radians.
    private const float MostFold = 2.7f;
    private const float MostCurl = 4.7f;

    private readonly Skeleton _skeleton;
    private readonly int[] _chain;
    private readonly bool[] _follows;
    private readonly Vector3 _tip;
    private readonly Vector3 _front;
    private readonly Vector3? _bend;

    // Each bone's turn in the pose, seen from the bone it hangs on.
    private readonly Quaternion[] _turns;
    private readonly Quaternion[] _solved;
    private readonly float[] _lengths;
    private readonly Vector3[] _ways;

    private Eased _share;
    private Eased _facingShare;
    private Eased _place;
    private Eased _facing;
    private double _pull = Springs / 0.4;

    /// <summary>A reach that is at rest.</summary>
    /// <param name="skeleton">The body's bones.</param>
    /// <param name="names">What they are called.</param>
    /// <param name="plan">Which of them reach, and with what.</param>
    /// <exception cref="ArgumentException">There isn't one name for each bone; the plan names a bone the body doesn't have, or one that doesn't hang on the other; or the body or a leg would have to reach.</exception>
    public Reach(Skeleton skeleton, BoneNames names, ReachPlan plan)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(plan);
        var bones = skeleton.Bones;
        if (names.All.Length != bones.Length)
        {
            throw new ArgumentException($"The skeleton has {bones.Length} bones, and there are {names.All.Length} names.", nameof(names));
        }

        var (from, to) = (Find(plan.From), Find(plan.To));
        var chain = new List<int>();
        for (var bone = to; bone >= 0 && bone != from; bone = bones[bone].Parent)
        {
            chain.Add(bone);
        }

        chain.Add(from);
        chain.Reverse();
        if (chain.Count > 1 && bones[chain[1]].Parent != from)
        {
            throw new ArgumentException($"The bone '{plan.To}' doesn't hang on '{plan.From}': a reach goes from a bone outwards.", nameof(plan));
        }

        _follows = new bool[bones.Length];
        for (var i = from; i < bones.Length; i++)
        {
            _follows[i] = i == from || (i > from && _follows[bones[i].Parent]);
        }

        foreach (var leg in skeleton.Legs)
        {
            if (from == 0 || _follows[leg.Upper] || _follows[leg.Foot])
            {
                throw new ArgumentException($"'{plan.From}' carries a leg or is one, or the body itself: those are the gait's, and feet would leave the ground. Reach with what hangs on the body.", nameof(plan));
            }
        }

        var front = plan.Front ?? plan.Tip;
        if (front.LengthSquared() < 1e-12f)
        {
            front = Vector3.UnitZ;
        }

        (_skeleton, _chain, _tip, _front, _bend) = (skeleton, [.. chain], plan.Tip, Vector3.Normalize(front), plan.Bend);
        (_turns, _solved) = (new Quaternion[bones.Length], new Quaternion[_chain.Length]);
        (_lengths, _ways) = (new float[_chain.Length], new Vector3[_chain.Length]);

        int Find(string name) => names.IndexOf(name) is >= 0 and var bone ? bone
            : throw new ArgumentException($"The body has no bone '{name}'. It has: {string.Join(", ", names.All.Where(static has => has.Length > 0).Select(static has => $"'{has}'"))}.", nameof(plan));
    }

    /// <summary>Whether it moves its bones: it goes, holds or comes back.</summary>
    public bool IsActive => _share.Value.X > 0 || _share.Goal.X > 0;

    /// <summary>Goes for a place, from the pose or from where it is. It may be called each Frame, with a place that moves.</summary>
    /// <param name="place">Where, in the axes and from the origin of the pose (<see cref="Pose.Origin"/>).</param>
    /// <param name="facing">Which way the last bone's front should point there, of any length but 0; null leaves it to how the bones bend.</param>
    /// <param name="share">How much of that turn it takes, 0 to 1. It gets to the place in any case.</param>
    /// <param name="fade">How long the way there takes, in seconds.</param>
    /// <exception cref="ArgumentOutOfRangeException">The share is out of range, or the fade is negative or not finite.</exception>
    [HotPath]
    public void Go(Vector3 place, Vector3? facing = null, float share = 1, double fade = 0.4)
    {
        if (!(share is >= 0 and <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(share), share, "A share is from 0 to 1.");
        }

        SetFade(fade);
        _place.Goal = place;
        _facingShare.Goal = new Vector3(facing is null ? 0 : share, 0, 0);
        _facing.Goal = facing is { } way ? Vector3.Normalize(way) : _facing.Goal;
        if (_share.Value.X == 0)
        {
            // At rest it is nowhere: the way there is all in its share.
            _place.Settle();
            _facing.Settle();
            _facingShare.Settle();
        }
        else if (_facingShare.Value.X == 0)
        {
            _facing.Settle();
        }

        _share.Goal = Vector3.UnitX;
    }

    /// <summary>
    /// The place ahead of the body that its end gets to with the bones before the last one nearly straight, at a height and so far to a side: where a grazing
    /// animal puts its muzzle, whose neck would kink over grass nearer to its feet.
    /// </summary>
    /// <param name="pose">The pose the reach goes over.</param>
    /// <param name="across">How far to its left, from the pose's origin.</param>
    /// <param name="up">How high, from the pose's origin.</param>
    /// <param name="facing">Which way the last bone's front points there, as in <see cref="Go"/>. The more it leans ahead, the farther off the place is.</param>
    /// <param name="stretch">How far apart both ends of those bones are, as a share of their length: 1 for dead straight.</param>
    /// <returns>The place for <see cref="Go"/>. Where nothing so high or low is within reach it is right above or below, and the reach points at it.</returns>
    /// <example>
    /// <code>
    /// var down = new Vector3(0, -1, 0.1f);
    /// muzzle.Go(muzzle.Stretched(driver.Pose, across: 0.1f, up: 0.12f, down), down);
    /// </code>
    /// </example>
    /// <exception cref="ArgumentException">The pose is another skeleton's.</exception>
    [HotPath]
    public Vector3 Stretched(Pose pose, float across, float up, Vector3 facing, float stretch = 0.998f)
    {
        ArgumentNullException.ThrowIfNull(pose);
        if (!ReferenceEquals(pose.Skeleton, _skeleton))
        {
            throw new ArgumentException("This pose is of another skeleton than the reach.", nameof(pose));
        }

        var length = 0f;
        for (var k = 1; k < _chain.Length; k++)
        {
            length += Vector3.Distance(_skeleton.Bones[_chain[k]].Position, _skeleton.Bones[_chain[k - 1]].Position);
        }

        // How the last bone lies there hangs on where that is, unless its front is where its tip is, as a muzzle's: a few rounds settle it.
        var root = pose.Bones[_chain[0]].Position;
        var place = new Vector3(across, up, root.Z + length);
        for (var round = 0; round < 6; round++)
        {
            var tip = Vector3.Transform(_tip, Faced(pose.Bones, place, facing));
            var (x, y) = (across - tip.X - root.X, up - tip.Y - root.Y);
            place.Z = root.Z + tip.Z + MathF.Sqrt(Math.Max((length * length * stretch * stretch) - (x * x) - (y * y), 0));
        }

        return place;
    }

    /// <summary>Gives its bones back to the pose.</summary>
    /// <param name="fade">How long that takes, in seconds.</param>
    /// <exception cref="ArgumentOutOfRangeException">The fade is negative or not finite.</exception>
    public void Stop(double fade = 0.4)
    {
        SetFade(fade);
        _share.Goal = default;
    }

    // Is there by a share of the way, at once, for who eases the way themselves.
    internal void Hold(Vector3 place, Vector3? facing, float share)
    {
        (_place.Goal, _share.Goal, _facingShare.Goal) = (place, new Vector3(share, 0, 0), new Vector3(facing is null ? 0 : 1, 0, 0));
        _facing.Goal = facing is { } way ? Vector3.Normalize(way) : _facing.Goal;
        _place.Settle();
        _share.Settle();
        _facingShare.Settle();
        _facing.Settle();
    }

    /// <summary>Moves the reach on, and puts it over a pose.</summary>
    /// <param name="pose">The pose, as gait and layers left it. It is changed.</param>
    /// <param name="seconds">The time since the last call.</param>
    /// <exception cref="ArgumentException">The pose is another skeleton's.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or not a number.</exception>
    [HotPath]
    public void Apply(Pose pose, double seconds)
    {
        ArgumentNullException.ThrowIfNull(pose);
        if (!ReferenceEquals(pose.Skeleton, _skeleton))
        {
            throw new ArgumentException("This pose is of another skeleton than the reach.", nameof(pose));
        }

        if (!(seconds >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "Time goes on by 0 seconds or more.");
        }

        if (!IsActive)
        {
            return;
        }

        _share.Advance(_pull, seconds);
        _facingShare.Advance(_pull, seconds);
        _place.Advance(_pull, seconds);
        _facing.Advance(_pull, seconds);
        var share = Math.Clamp(_share.Value.X, 0, 1);
        if (share == 0)
        {
            return;
        }

        var bones = pose.Writable;
        var rest = _skeleton.Bones;
        for (var i = _chain[0]; i < bones.Length; i++)
        {
            if (_follows[i])
            {
                _turns[i] = Quaternion.Conjugate(bones[rest[i].Parent].Rotation) * bones[i].Rotation;
            }
        }

        Solve(bones);
        for (var k = 0; k < _chain.Length; k++)
        {
            var on = k == 0 ? bones[rest[_chain[0]].Parent].Rotation : _solved[k - 1];
            _turns[_chain[k]] = Quaternion.Slerp(_turns[_chain[k]], Quaternion.Conjugate(on) * _solved[k], share);
        }

        for (var i = _chain[0]; i < bones.Length; i++)
        {
            if (_follows[i])
            {
                ref readonly var on = ref bones[rest[i].Parent];
                bones[i] = new BoneTransform(
                    i == _chain[0] ? bones[i].Position : on.Position + Vector3.Transform(rest[i].Position - rest[rest[i].Parent].Position, on.Rotation), Quaternion.Normalize(on.Rotation * _turns[i]));
            }
        }
    }

    // How each bone of the chain is turned once the tip is at its place.
    private void Solve(ReadOnlySpan<BoneTransform> bones)
    {
        var last = _chain.Length - 1;
        var place = _place.Value;
        var facing = Math.Clamp(_facingShare.Value.X, 0, 1);
        if (facing < 1)
        {
            Bend(bones, _chain.Length, place);
        }

        if (facing == 0)
        {
            return;
        }

        // The last bone is turned as it should be, and those before it bring its joint to where its tip is then at the place.
        var faced = Faced(bones, place, _facing.Value);
        faced = facing < 1 ? Quaternion.Slerp(_solved[last], faced, facing) : faced;
        if (last > 0)
        {
            Bend(bones, last, place - Vector3.Transform(_tip, faced));
        }

        _solved[last] = faced;
    }

    // How the last bone is turned with its front facing a way: carried along to where the others point then, and from there the shortest way.
    private Quaternion Faced(ReadOnlySpan<BoneTransform> bones, Vector3 place, Vector3 facing)
    {
        var last = _chain.Length - 1;
        var turn = bones[_chain[last]].Rotation;
        var line = bones[_chain[last]].Position - bones[_chain[0]].Position;
        var carried = last > 0 ? Turn(line, place - Vector3.Transform(_tip, turn) - bones[_chain[0]].Position) * turn : turn;
        return Turn(Vector3.Transform(_front, carried), facing) * carried;
    }

    // Bends the first so many bones in an even arc, so that the end of the last one of them gets to a place.
    private void Bend(ReadOnlySpan<BoneTransform> bones, int count, Vector3 place)
    {
        var root = bones[_chain[0]].Position;
        var (end, all) = (root, 0f);
        for (var k = 0; k < count; k++)
        {
            ref readonly var bone = ref bones[_chain[k]];
            var next = k + 1 < _chain.Length ? bones[_chain[k + 1]].Position : bone.Position + Vector3.Transform(_tip, bone.Rotation);
            (_ways[k], end) = (next - bone.Position, next);
            all += _lengths[k] = _ways[k].Length();
        }

        // Out to the side where the joints between are in the pose, brought along to where it points now.
        var aligned = Turn(end - root, place - root);
        var side = default(Vector3);
        if (_bend is { } bend)
        {
            side = Vector3.Transform(bend, bones[_skeleton.Bones[_chain[0]].Parent].Rotation);
        }
        else if (count > 1)
        {
            var (line, at) = (end - root, default(Vector3));
            for (var k = 0; k + 1 < count; k++)
            {
                at += _ways[k];
                side += at - (line * (Vector3.Dot(at, line) / Math.Max(line.LengthSquared(), 1e-12f)));
            }

            side = side.LengthSquared() > 1e-8f * all * all ? Vector3.Transform(side, aligned) : Vector3.UnitY;
        }

        var (along, across, distance) = TwoBoneIk.Towards(root, place, side.LengthSquared() > 0 ? side : Vector3.UnitY);
        var fold = count > 1 ? Fold(count, distance, all) : 0;
        var (x, y) = End(count, fold);
        var lift = MathF.Atan2(y, x);
        for (var k = 0; k < count; k++)
        {
            var (sin, cos) = MathF.SinCos(lift - (k * fold));
            _solved[k] = Turn(Vector3.Transform(_ways[k], aligned), (along * cos) + (across * sin)) * aligned * bones[_chain[k]].Rotation;
        }
    }

    // How far each joint bends for the end to be so far away.
    private float Fold(int count, float distance, float all)
    {
        if (distance >= all)
        {
            return 0;
        }

        if (count == 2)
        {
            var (upper, lower) = (_lengths[0], _lengths[1]);
            var cos = ((distance * distance) - (upper * upper) - (lower * lower)) / (2 * upper * lower);
            return Math.Min(MostFold, MathF.Acos(Math.Clamp(cos, -1, 1)));
        }

        // More bones have no closed form. The further they curl the nearer the end is.
        var (least, most) = (0f, Math.Min(MostFold, MostCurl / (count - 1)));
        for (var i = 0; i < 22; i++)
        {
            var middle = (least + most) / 2;
            var (x, y) = End(count, middle);
            (least, most) = (x * x) + (y * y) > distance * distance ? (middle, most) : (least, middle);
        }

        return (least + most) / 2;
    }

    // The end of so many bones, the first along x and each next one turned down by the fold; turned the other way round it is how far the first
    // has to rise for the end to lie on x.
    private (float X, float Y) End(int count, float fold)
    {
        var (x, y) = (0f, 0f);
        for (var k = 0; k < count; k++)
        {
            var (sin, cos) = MathF.SinCos(k * fold);
            (x, y) = (x + (_lengths[k] * cos), y + (_lengths[k] * sin));
        }

        return (x, y);
    }

    private void SetFade(double fade)
    {
        if (!(fade >= 0 && double.IsFinite(fade)))
        {
            throw new ArgumentOutOfRangeException(nameof(fade), fade, "A way takes 0 seconds or more.");
        }

        _pull = fade > 0 ? Springs / fade : double.PositiveInfinity;
    }

    // The shortest turn from one way to another, each of any length.
    private static Quaternion Turn(Vector3 from, Vector3 to)
    {
        var length = MathF.Sqrt(from.LengthSquared() * to.LengthSquared());
        if (length < 1e-12f)
        {
            return Quaternion.Identity;
        }

        var cos = Vector3.Dot(from, to) / length;
        if (cos < -0.99999f)
        {
            // Right round: about any axis across.
            var other = MathF.Abs(from.X) < 0.7f * from.Length() ? Vector3.UnitX : Vector3.UnitZ;
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(from, other)), MathF.PI);
        }

        return Quaternion.Normalize(new Quaternion(Vector3.Cross(from, to) / length, 1 + cos));
    }

    // A value on its way to another: a spring that never swings past, exact for any length of a Frame.
    private struct Eased
    {
        private Vector3 _speed;

        public Vector3 Value;
        public Vector3 Goal;

        public void Settle() => (Value, _speed) = (Goal, default);

        public void Advance(double pull, double seconds)
        {
            var away = Value - Goal;
            if (away == default && _speed == default)
            {
                return;
            }

            if (double.IsInfinity(pull))
            {
                Settle();
                return;
            }

            var (w, t, left) = ((float)pull, (float)seconds, (float)Math.Exp(-pull * seconds));
            var sum = _speed + (away * w);
            Value = Goal + ((away + (sum * t)) * left);
            _speed = (_speed - (sum * (w * t))) * left;
            if ((Value - Goal).LengthSquared() < Rest * Rest && _speed.LengthSquared() < Rest * Rest * w * w)
            {
                Settle();
            }
        }
    }
}
