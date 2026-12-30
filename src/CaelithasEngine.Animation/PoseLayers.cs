using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;

namespace CaelithasEngine.Animation;

/// <summary>Movements over a pose: an arm that carries a torch while a gait walks, a wave of the hand on top of that.</summary>
/// <remarks>
/// <para>
/// Each layer has the bones it may move and plays one <see cref="Clip"/> at a time. A later layer goes over an earlier one. What no layer
/// moves stays to the bit as the pose had it, and a layer that is still costs nothing.
/// </para>
/// <para>
/// Beginning, ending and changing a clip never jump: a layer goes on from how its bones are turned and how fast they turn, and lets the
/// difference die out. So only the new movement is worked out while it changes.
/// </para>
/// <para>For what hangs on the body: arms, head, tail. Turning the body itself would lift its feet off the ground.</para>
/// <para>Owned by one thread. <see cref="Apply"/> allocates nothing.</para>
/// </remarks>
/// <example>
/// <code>
/// var layers = new PoseLayers(walker.Skeleton, walker.Names);
/// PoseLayer arm = layers.Add(HumanoidBones.RightUpperArm);
/// arm.Play(carryTorch);
///
/// // Each Frame:
/// driver.Advance(ground, motion, seconds);
/// layers.Apply(driver.Pose, seconds);
/// </code>
/// </example>
public sealed class PoseLayers
{
    private readonly Skeleton _skeleton;
    private readonly BoneNames _names;
    private readonly List<PoseLayer> _layers = [];

    // Every bone's turn seen from the bone it hangs on.
    private readonly Quaternion[] _turns;
    private readonly bool[] _moved;

    /// <summary>No layers yet, for poses of one skeleton.</summary>
    /// <param name="skeleton">The skeleton.</param>
    /// <param name="names">What its bones are called.</param>
    /// <exception cref="ArgumentException">There isn't one name for each bone.</exception>
    public PoseLayers(Skeleton skeleton, BoneNames names)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(names);
        if (names.All.Length != skeleton.Bones.Length)
        {
            throw new ArgumentException($"The skeleton has {skeleton.Bones.Length} bones, and there are {names.All.Length} names.", nameof(names));
        }

        (_skeleton, _names) = (skeleton, names);
        _turns = new Quaternion[skeleton.Bones.Length];
        _moved = new bool[skeleton.Bones.Length];
    }

    /// <summary>Puts a layer over those there are, for some bones and all that hangs on them.</summary>
    /// <param name="bones">The names of the bones, such as <see cref="HumanoidBones.RightUpperArm"/> for that arm and its hand. A name the
    /// body doesn't have is left out.</param>
    /// <exception cref="ArgumentException">One of them is the body itself, or a leg's.</exception>
    public PoseLayer Add(params ReadOnlySpan<string> bones)
    {
        var mask = new bool[_skeleton.Bones.Length];
        foreach (var name in bones)
        {
            if (_names.IndexOf(name) is >= 0 and var bone)
            {
                mask[bone] = true;
            }
        }

        for (var i = 1; i < mask.Length; i++)
        {
            mask[i] |= mask[_skeleton.Bones[i].Parent];
        }

        foreach (var leg in _skeleton.Legs)
        {
            if (mask[0] || mask[leg.Upper] || mask[leg.Foot])
            {
                throw new ArgumentException("A layer moves what hangs on the body, such as arms and head. The body and its legs are the gait's: feet would leave the ground.", nameof(bones));
            }
        }

        var layer = new PoseLayer(_names, mask);
        _layers.Add(layer);
        return layer;
    }

    /// <summary>Moves the layers on, and puts them over a pose.</summary>
    /// <param name="pose">The pose, as this Frame's gait left it. It is changed.</param>
    /// <param name="seconds">The time since the last call.</param>
    /// <exception cref="ArgumentException">The pose is another skeleton's.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or not a number.</exception>
    [HotPath]
    public void Apply(Pose pose, double seconds)
    {
        ArgumentNullException.ThrowIfNull(pose);
        if (!ReferenceEquals(pose.Skeleton, _skeleton))
        {
            throw new ArgumentException("This pose is of another skeleton than the layers.", nameof(pose));
        }

        if (!(seconds >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "Time goes on by 0 seconds or more.");
        }

        var moves = false;
        foreach (var layer in _layers)
        {
            moves |= layer.Moves;
        }

        if (!moves)
        {
            return;
        }

        var bones = pose.Writable;
        var rest = _skeleton.Bones;
        for (var i = 1; i < bones.Length; i++)
        {
            _turns[i] = Quaternion.Conjugate(bones[rest[i].Parent].Rotation) * bones[i].Rotation;
        }

        Array.Clear(_moved);
        foreach (var layer in _layers)
        {
            if (layer.Moves)
            {
                layer.Apply(_turns, _moved, seconds);
            }
        }

        for (var i = 1; i < bones.Length; i++)
        {
            var parent = rest[i].Parent;
            if (_moved[i] |= _moved[parent])
            {
                ref readonly var on = ref bones[parent];
                bones[i] = new BoneTransform(
                    on.Position + Vector3.Transform(rest[i].Position - rest[parent].Position, on.Rotation), Quaternion.Normalize(on.Rotation * _turns[i]));
            }
        }
    }
}

/// <summary>One movement at a time for some bones, from <see cref="PoseLayers.Add"/>.</summary>
public sealed class PoseLayer
{
    private readonly BoneNames _names;
    private readonly bool[] _mask;

    // For each bone which of the clip's it is, or −1.
    private readonly int[] _tracks;

    // How each bone was turned in the last two Frames, and what is left of the way from there: about an axis, by an angle, at a speed.
    private readonly Quaternion[] _last;
    private readonly Quaternion[] _before;
    private readonly Ease[] _eases;
    private double _lastSeconds;
    private double _since;
    private double _fade;
    private bool _starts;
    private bool _hasLast;

    internal PoseLayer(BoneNames names, bool[] mask)
    {
        (_names, _mask) = (names, mask);
        _tracks = new int[mask.Length];
        _last = new Quaternion[mask.Length];
        _before = new Quaternion[mask.Length];
        _eases = new Ease[mask.Length];
    }

    /// <summary>What it plays; null for nothing.</summary>
    public Clip? Clip { get; private set; }

    /// <summary>Where in the clip it is, in seconds. Set it to go with something else than time, such as a stride.</summary>
    public double Time { get; set; }

    /// <summary>How fast it plays: 1 as the clip was made, 0 to stand still.</summary>
    public double Speed { get; set; } = 1;

    /// <summary>Whether a clip that isn't a loop has come to its end.</summary>
    public bool HasEnded => Clip is { IsLoop: false } clip && Time >= clip.Seconds;

    internal bool Moves => Clip is not null || _since < _fade || _starts;

    /// <summary>Plays a clip from its beginning, in place of what it plays now.</summary>
    /// <param name="clip">The clip. Bones of it that the body or this layer doesn't have are left out.</param>
    /// <param name="fade">How long the change takes, in seconds.</param>
    /// <exception cref="ArgumentOutOfRangeException">The fade is negative or not finite.</exception>
    public void Play(Clip clip, double fade = 0.25)
    {
        ArgumentNullException.ThrowIfNull(clip);
        Change(clip, fade);
        for (var i = 0; i < _tracks.Length; i++)
        {
            _tracks[i] = _mask[i] ? clip.Bones.IndexOf(_names.All[i]) : -1;
        }
    }

    /// <summary>Gives its bones back to what is below.</summary>
    /// <param name="fade">How long that takes, in seconds.</param>
    /// <exception cref="ArgumentOutOfRangeException">The fade is negative or not finite.</exception>
    public void Stop(double fade = 0.25)
    {
        Change(null, fade);
        Array.Fill(_tracks, -1);
    }

    private void Change(Clip? clip, double fade)
    {
        if (!(fade >= 0 && double.IsFinite(fade)))
        {
            throw new ArgumentOutOfRangeException(nameof(fade), fade, "A change takes 0 seconds or more.");
        }

        (Clip, Time, _fade, _since, _starts) = (clip, 0, fade, 0, true);
    }

    [HotPath]
    internal void Apply(Span<Quaternion> turns, Span<bool> moved, double seconds)
    {
        Time += _starts ? 0 : seconds * Speed;
        for (var i = 1; i < turns.Length; i++)
        {
            if (!_mask[i])
            {
                continue;
            }

            var below = turns[i];
            var target = _tracks[i] >= 0 ? Clip!.TurnAt(_tracks[i], Time) : below;
            if (_starts)
            {
                // From what this layer showed last, or, when it showed nothing, from what is below.
                _eases[i] = _hasLast ? Ease.From(_last[i], _before[i], _lastSeconds, target, _fade) : Ease.From(below, below, 0, target, _fade);
            }

            var turn = _eases[i].At(_since) * target;
            turns[i] = turn;
            moved[i] = true;
            (_before[i], _last[i]) = (_hasLast ? _last[i] : turn, turn);
        }

        (_starts, _lastSeconds) = (false, seconds);
        _since += seconds;
        _hasLast = Clip is not null || _since < _fade;
    }

    // What is left of a way that a bone still has to turn, and how it dies out: a curve of the fifth degree that begins at the angle and
    // speed there were and ends with neither (Bollo, "Inertialization", GDC 2018).
    private readonly struct Ease
    {
        private readonly Vector3 _axis;
        private readonly double _angle;
        private readonly double _speed;
        private readonly double _pull;
        private readonly double _seconds;

        private Ease(Vector3 axis, double angle, double speed, double seconds)
        {
            // A speed away from the target would swing past, so it counts as none; one towards it may shorten the time.
            speed = Math.Min(speed, 0);
            seconds = speed < 0 ? Math.Min(seconds, -5 * angle / speed) : seconds;
            (_axis, _angle, _speed, _seconds) = (axis, angle, speed, seconds);
            _pull = seconds > 0 ? Math.Max(((-8 * speed * seconds) - (20 * angle)) / (seconds * seconds), 0) : 0;
        }

        // From the turn there was to the target; before: the turn a Frame earlier, for the speed.
        public static Ease From(Quaternion last, Quaternion before, double seconds, Quaternion target, double fade)
        {
            var back = Quaternion.Conjugate(target);
            var (axis, angle) = Split(last * back);
            if (angle < 1e-6 || fade <= 0)
            {
                return default;
            }

            var past = before * back;
            var earlier = 2 * Math.Atan2(Vector3.Dot(new Vector3(past.X, past.Y, past.Z), axis), past.W);
            earlier = earlier > Math.PI ? earlier - (2 * Math.PI) : earlier < -Math.PI ? earlier + (2 * Math.PI) : earlier;
            return new Ease(axis, angle, seconds > 0 ? (angle - earlier) / seconds : 0, fade);
        }

        public Quaternion At(double t)
        {
            if (!(t < _seconds))
            {
                return Quaternion.Identity;
            }

            var s = _seconds;
            var (s2, s3) = (s * s, s * s * s);
            var a = -((_pull * s2) + (6 * _speed * s) + (12 * _angle)) / (2 * s3 * s2);
            var b = ((3 * _pull * s2) + (16 * _speed * s) + (30 * _angle)) / (2 * s2 * s2);
            var c = -((3 * _pull * s2) + (12 * _speed * s) + (20 * _angle)) / (2 * s3);
            var angle = ((((((((a * t) + b) * t) + c) * t) + (_pull / 2)) * t) + _speed) * t + _angle;
            return Quaternion.CreateFromAxisAngle(_axis, (float)angle);
        }

        private static (Vector3 Axis, double Angle) Split(Quaternion turn)
        {
            turn = turn.W < 0 ? -turn : turn;
            var axis = new Vector3(turn.X, turn.Y, turn.Z);
            var length = axis.Length();
            return length < 1e-7f ? (Vector3.UnitX, 0) : (axis / length, 2 * Math.Atan2(length, turn.W));
        }
    }
}
