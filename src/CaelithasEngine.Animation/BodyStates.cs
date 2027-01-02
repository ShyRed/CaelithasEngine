using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation;

/// <summary>Whether a body changes its state, by what the game knows of it now.</summary>
/// <typeparam name="T">What the game knows of it.</typeparam>
/// <param name="now">What it knows.</param>
public delegate bool StateRule<T>(in T now);

/// <summary>What a whole body does: go by its gait, fall, land, sit, or stand open as a door does. One state at a time, and rules for when it changes.</summary>
/// <remarks>
/// <para>
/// A state has a <see cref="Clip"/> for the whole body, or none: then the pose is whatever it is given, such as a <see cref="GaitDriver"/>'s. The rules of the state it is in are asked each Frame, in the order
/// they were added, and the first that holds changes it. A game that would rather say so itself calls <see cref="Go"/>.
/// </para>
/// <para>
/// No change jumps, but for which way the body faces: that is the game's to ease. Hips, bones and feet go on from where they are and how fast they move, and the difference dies out; feet as places, so that they come down on the ground and not into it. The body's height is
/// carried over, too, where the gait has it on the ground and the game had it in the air. A clip that is a loop begins where its feet are most like the body's.
/// </para>
/// <para>
/// It goes over a pose right after the gait, and before <see cref="PoseLayers"/>. For any skeleton, with or without legs. A state without a clip costs a copy of the bones a Frame. Owned by one thread. Neither
/// <see cref="Advance"/> nor <see cref="Apply"/> allocates.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var states = new BodyStates&lt;Walker&gt;(human.Skeleton, human.Names);
/// var goes = states.Add("goes");
/// var falls = states.Add("falls", fall);
/// var lands = states.Add("lands", land, standsOnGround: true);
/// goes.To(falls, static (in Walker now) =&gt; !now.IsGrounded, fade: 0.15);
/// falls.To(lands, static (in Walker now) =&gt; now.IsGrounded, fade: 0.2);
/// lands.To(goes);   // once the clip has ended
///
/// // Each Frame:
/// states.Advance(walker, seconds);
/// if (states.TakesPose)
/// {
///     if (states.HasChanged)
///     {
///         driver.GoOnFrom(driver.Pose);
///     }
///
///     driver.Advance(ground, motion, seconds);
/// }
/// else
/// {
///     driver.Pose.PutAt(walker.Place, walker.Heading);
/// }
///
/// states.Apply(driver.Pose, ground);
/// </code>
/// </example>
/// <typeparam name="T">What the game knows of the body, for the rules: a struct of its own.</typeparam>
public sealed class BodyStates<T>
{
    // Over how many hip heights a body that is elsewhere at once was put there, and doesn't glide.
    private const float Elsewhere = 2;

    // How many moments of a loop are looked at for the one to begin with.
    private const int MostMoments = 32;

    private readonly Skeleton _skeleton;
    private readonly BoneNames _names;
    private readonly float _height;
    private readonly LegIk _legs;

    // The bones that hang on a leg and aren't the leg, each after the one it hangs on.
    private readonly int[] _onLegs;

    // The last two poses it showed, and where the body was.
    private readonly BoneTransform[][] _shown;
    private readonly double3[] _origins = new double3[2];
    private double _shownSeconds;

    // Whether the last pose was one with nothing under its feet, which moves with the body alone.
    private bool _flew;

    // Whether the last pose was one that is worked out.
    private bool _wasPosed;
    private int _count;

    // What is left of the last change.
    private readonly TurnEase[] _turns;
    private readonly WayEase[] _ways;
    private readonly TurnEase[] _soles;
    private WayEase _hips;
    private double _since;
    private double _fade;
    private bool _starts;
    private bool _keepsWay;
    private Vector3 _goesOn;
    private double _goesFrom;

    // Whether the next pose is the second after a change into a state that is posed, or out of one: only then is it known how fast that goes up or down with the body.
    private bool _isSecond;

    private readonly BoneTransform[] _locals;
    private readonly BoneTransform[] _feet;
    private readonly int[] _playedBones;
    private FeetOnGround? _ground;
    private Clip? _played;
    private bool _playedStands;
    private double _playedFade;
    private double _seconds;
    private BodyState<T>? _now;

    /// <summary>No states yet, for poses of one skeleton.</summary>
    /// <param name="skeleton">The skeleton, with or without legs.</param>
    /// <param name="names">What its bones are called.</param>
    /// <exception cref="ArgumentException">There isn't one name for each bone.</exception>
    public BodyStates(Skeleton skeleton, BoneNames names)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(names);
        var count = skeleton.Bones.Length;
        if (names.All.Length != count)
        {
            throw new ArgumentException($"The skeleton has {count} bones, and there are {names.All.Length} names.", nameof(names));
        }

        (_skeleton, _names, _legs) = (skeleton, names, new LegIk(skeleton));
        _height = skeleton.Legs.IsEmpty ? 1 : skeleton.Legs.Average(leg => skeleton.Bones[leg.Upper].Position.Y);
        _shown = [new BoneTransform[count], new BoneTransform[count]];
        (_turns, _locals, _playedBones) = (new TurnEase[count], new BoneTransform[count], new int[count]);
        (_ways, _soles, _feet) = (new WayEase[skeleton.Legs.Length], new TurnEase[skeleton.Legs.Length], new BoneTransform[skeleton.Legs.Length]);

        var (isLeg, isOnLeg, onLegs) = (new bool[count], new bool[count], new List<int>());
        foreach (var leg in skeleton.Legs)
        {
            isLeg[leg.Upper] = isLeg[leg.Lower] = isLeg[leg.Foot] = true;
            if (leg.Cannon >= 0)
            {
                isLeg[leg.Cannon] = true;
            }
        }

        for (var i = 1; i < count; i++)
        {
            var on = skeleton.Bones[i].Parent;
            isOnLeg[i] = !isLeg[i] && on >= 0 && (isLeg[on] || isOnLeg[on]);
            if (isOnLeg[i])
            {
                onLegs.Add(i);
            }
        }

        _onLegs = [.. onLegs];
    }

    /// <summary>The state it is in; the first one added to begin with.</summary>
    /// <exception cref="InvalidOperationException">There is none yet.</exception>
    public BodyState<T> Now => _now ?? throw new InvalidOperationException("This body has no states yet. Add one first.");

    /// <summary>Whether the pose is to come from elsewhere now, such as a gait: its state has no clip and isn't posed (<see cref="AddPosed"/>), and none is played.</summary>
    public bool TakesPose => Shows is null && _now is not { IsPosed: true };

    /// <summary>Whether the last <see cref="Advance"/> changed what the body does: a gait that takes over goes on from the pose there is (<see cref="GaitDriver.GoOnFrom"/>).</summary>
    public bool HasChanged { get; private set; }

    /// <summary>Where in its clip it is, in seconds. Set it to go with something else than time, such as how far a door is open.</summary>
    public double Time { get; set; }

    /// <summary>How fast its clip plays: 1 as it was made, 0 to stand still.</summary>
    public double Speed { get; set; } = 1;

    /// <summary>Whether a clip that isn't a loop has come to its end.</summary>
    public bool HasEnded => Shows is { IsLoop: false } clip && Time >= clip.Seconds;

    // The clip it shows.
    private Clip? Shows => _played ?? _now?.Clip;

    // Whether it shows a clip whose feet stand on nothing.
    private bool Flies => _played is not null ? !_playedStands : _now is { IsGaits: false, IsCarried: false };

    private bool IsPosed => _played is null && _now is { IsPosed: true };

    /// <summary>Adds a state. The body is in the first one.</summary>
    /// <param name="name">What to call it.</param>
    /// <param name="clip">What the body does in it, all of it; bones the clip lacks are as at rest. Null for a pose that comes from elsewhere.</param>
    /// <param name="standsOnGround">Whether its feet stand, as of somebody who lands or sits: then they are put on the ground that is there (<see cref="FeetOnGround"/>).</param>
    public BodyState<T> Add(string name, Clip? clip = null, bool standsOnGround = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var bones = new int[_skeleton.Bones.Length];
        Find(clip, bones);
        var state = new BodyState<T>(this, name, clip, standsOnGround && !_skeleton.Legs.IsEmpty, bones, isPosed: false);
        _ground ??= state.StandsOnGround ? new FeetOnGround(_skeleton) : null;
        _now ??= state;
        return state;
    }

    /// <summary>Adds a state whose pose is worked out each Frame, such as a <see cref="SlideStance"/>'s, in place of a clip. The body is in the first state added.</summary>
    /// <remarks>While it is the one the body is in, whoever makes its pose writes all the bones and where the body is, and then <see cref="Apply"/> only carries a change over into it. A gait's own state has no clip either, but goes from one Frame to
    /// the next by itself (<see cref="Add"/>).</remarks>
    /// <param name="name">What to call it.</param>
    /// <param name="isCarried">Whether ground, a wall or a board carries the body, whatever it touches that with: a fall ends there. Not in a leap or a liquid. Whoever makes the pose puts feet and hands where they belong.</param>
    public BodyState<T> AddPosed(string name, bool isCarried = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var state = new BodyState<T>(this, name, null, standsOnGround: false, new int[_skeleton.Bones.Length], isPosed: true) { IsCarried = isCarried };
        _now ??= state;
        return state;
    }

    /// <summary>Changes the state, whatever its rules say.</summary>
    /// <param name="state">The new one. The one it is in begins anew.</param>
    /// <param name="fade">How long the change takes at most, in seconds.</param>
    /// <exception cref="ArgumentException">The state is another body's.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The fade is negative or not finite.</exception>
    public void Go(BodyState<T> state, double fade = 0.25)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!ReferenceEquals(state.Of, this))
        {
            throw new ArgumentException($"'{state.Name}' is a state of another body.", nameof(state));
        }

        CheckFade(fade);
        var wasGaits = TakesPose;
        (_now, _played) = (state, null);
        if (!wasGaits || !TakesPose)
        {
            Begin(fade);
        }
    }

    /// <summary>Plays a clip once with the whole body, such as somebody who bows, over the state it is in. It ends with the clip, or with a change of state.</summary>
    /// <param name="clip">The clip. A loop goes on until the state changes.</param>
    /// <param name="standsOnGround">Whether its feet stand on the ground.</param>
    /// <param name="fade">How long the way there and back takes at most, in seconds.</param>
    /// <exception cref="ArgumentOutOfRangeException">The fade is negative or not finite.</exception>
    public void Play(Clip clip, bool standsOnGround = true, double fade = 0.25)
    {
        ArgumentNullException.ThrowIfNull(clip);
        CheckFade(fade);
        _ = Now;
        (_played, _playedStands, _playedFade) = (clip, standsOnGround && !_skeleton.Legs.IsEmpty, fade);
        _ground ??= _playedStands ? new FeetOnGround(_skeleton) : null;
        Find(clip, _playedBones);
        Begin(fade);
    }

    /// <summary>The next pose is a new beginning, as after a jump to another place: nothing goes over from the last one.</summary>
    public void Reset()
    {
        (_count, _starts, _since, _fade) = (0, false, 0, 0);
        _ground?.Reset();
    }

    /// <summary>Moves its clip on, and asks the rules whether the state changes.</summary>
    /// <param name="now">What the game knows of the body now.</param>
    /// <param name="seconds">The time since the last call.</param>
    /// <returns>The state it is in now.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative or not a number.</exception>
    /// <exception cref="InvalidOperationException">There is no state.</exception>
    [HotPath]
    public BodyState<T> Advance(in T now, double seconds)
    {
        if (!(seconds >= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "Time goes on by 0 seconds or more.");
        }

        var state = Now;
        HasChanged = _starts;
        _seconds = seconds;
        Time += _starts ? 0 : seconds * Speed;
        var hasEnded = _played is null && HasEnded;
        foreach (var way in state.Ways)
        {
            if (way.When is null ? hasEnded : way.When(now))
            {
                Go(way.Next, way.Fade);
                HasChanged = _starts;
                return Now;
            }
        }

        if (_played is not null && HasEnded)
        {
            _played = null;
            Begin(_playedFade);
            HasChanged = true;
        }

        return state;
    }

    /// <summary>Poses the body as its state has it.</summary>
    /// <param name="pose">With <see cref="TakesPose"/> as this Frame's gait left it, and in a state that is posed as its maker did. Else all its bones are written, and the game says where the body is (<see cref="Pose.PutAt"/>).</param>
    /// <param name="ground">The ground, exact, for a state whose feet stand; null for a level floor.</param>
    /// <exception cref="ArgumentException">The pose is another skeleton's.</exception>
    [HotPath]
    public void Apply(Pose pose, ISurface? ground = null)
    {
        ArgumentNullException.ThrowIfNull(pose);
        if (!ReferenceEquals(pose.Skeleton, _skeleton))
        {
            throw new ArgumentException("This pose is of another skeleton than the states.", nameof(pose));
        }

        var bones = pose.Writable;
        if (Shows is { } clip)
        {
            Put(clip, _played is null ? Now.Bones : _playedBones, Time, bones);
            if (ground is not null && (_played is null ? Now.StandsOnGround : _playedStands))
            {
                if (_starts)
                {
                    _ground!.Reset();
                }

                _ground!.Apply(pose, ground, _seconds);
            }
        }

        if (_starts)
        {
            Start(pose);
        }
        else
        {
            var goesFrom = _since;
            _since += _seconds;
            if (_isSecond && _since < _fade && _seconds > 0 && _shownSeconds > 0 && (pose.Origin - _origins[0]).Length() < Elsewhere * _height)
            {
                // The hips go on up or down as fast as they were seen to, whatever the new pose does with the body and however much of that the way over could take along.
                var up = Up(pose.Axes);
                var last = _shown[0][0].Position.Y + double3.Dot(_origins[0] - pose.Origin, up);
                var before = _shown[1][0].Position.Y + double3.Dot(_origins[1] - pose.Origin, up);
                var goes = last + ((last - before) * _seconds / _shownSeconds) - bones[0].Position.Y - _hips.At(_since).Y;
                (_goesOn, _goesFrom) = (new Vector3(0, (float)(goes / _seconds), 0), goesFrom);
            }

            _isSecond = false;
        }

        if (_since < _fade)
        {
            GoOver(bones);
        }

        (_shown[0], _shown[1]) = (_shown[1], _shown[0]);
        bones.CopyTo(_shown[0]);
        (_origins[1], _origins[0]) = (_origins[0], pose.Origin);
        (_shownSeconds, _count, _flew, _wasPosed) = (_seconds, Math.Min(2, _count + 1), Flies, IsPosed);
    }

    internal static void CheckFade(double fade)
    {
        if (!(fade >= 0 && double.IsFinite(fade)))
        {
            throw new ArgumentOutOfRangeException(nameof(fade), fade, "A change takes 0 seconds or more.");
        }
    }

    // Which of a clip's bones each of the body's is, or −1.
    private void Find(Clip? clip, int[] bones)
    {
        for (var i = 0; i < bones.Length; i++)
        {
            bones[i] = clip is not null && _names.All[i].Length > 0 ? clip.Bones.IndexOf(_names.All[i]) : -1;
        }
    }

    // The next pose goes on from the last one, whatever either is. keepsWay: the hips also go on the way they went, a little, where that isn't towards the new pose: of who is thrown off in the middle of a movement.
    internal void Begin(double fade, bool keepsWay = false)
    {
        (Time, _fade, _starts, _keepsWay, _goesOn, _goesFrom, _isSecond) = (0, fade, true, keepsWay, default, 0, false);
        if (Shows is { IsLoop: true } loop && _count > 0 && !_skeleton.Legs.IsEmpty)
        {
            Time = MostAlike(loop, _played is null ? Now.Bones : _playedBones);
        }
    }

    // When in a loop its feet are most like the body's now, seen from the hips.
    private double MostAlike(Clip loop, int[] tracks)
    {
        var moments = Math.Min(MostMoments, Math.Max(1, (int)(loop.Seconds * Clip.KeysPerSecond)));
        var (best, least) = (0.0, float.PositiveInfinity);
        for (var moment = 0; moment < moments; moment++)
        {
            var (at, apart) = (moment * loop.Seconds / moments, 0f);
            Put(loop, tracks, at, _locals);
            foreach (var leg in _skeleton.Legs)
            {
                apart += (_locals[leg.Foot].Position - _locals[0].Position - (_shown[0][leg.Foot].Position - _shown[0][0].Position)).LengthSquared();
            }

            (best, least) = apart < least ? (at, apart) : (best, least);
        }

        return best;
    }

    [HotPath]
    private void Put(Clip clip, int[] tracks, double at, Span<BoneTransform> bones)
    {
        var rest = _skeleton.Bones;
        for (var i = 0; i < bones.Length; i++)
        {
            var turn = tracks[i] < 0 ? Quaternion.Identity : clip.TurnAt(tracks[i], at);
            var parent = rest[i].Parent;
            bones[i] = parent < 0
                ? new BoneTransform(rest[i].Position + (clip.HipsAt(at) * _height), turn)
                : new BoneTransform(bones[parent].Position + Vector3.Transform(rest[i].Position - rest[parent].Position, bones[parent].Rotation), Quaternion.Normalize(bones[parent].Rotation * turn));
        }
    }

    // How far the body still has to go from what it showed last to what it is to show.
    [HotPath]
    private void Start(Pose pose)
    {
        _starts = false;

        // The last pose is a Frame old.
        _since = _seconds;
        if (_count == 0)
        {
            _fade = 0;
            return;
        }

        // The old and the new pose go on with the body, up and down too, and only what its height jumps by is carried over. But who comes down stops: then the new pose stands on the ground, and the old one falls towards it.
        var up = Up(pose.Axes);
        var (last, before) = (_shown[0], _count > 1 ? _shown[1] : _shown[0]);
        var fell = _count > 1 ? (float)double3.Dot(_origins[0] - _origins[1], up) : 0;
        var isLanding = _flew && !Flies;
        var goesOn = !isLanding && _shownSeconds > 0 ? (float)(fell * _seconds / _shownSeconds) : 0;
        var rise = new Vector3(0, (float)double3.Dot(_origins[0] - pose.Origin, up) + goesOn, 0);
        var riseBefore = isLanding ? rise - new Vector3(0, fell, 0) : rise;
        _isSecond = !isLanding && !_keepsWay && _count > 1 && (_wasPosed || IsPosed);
        if ((_origins[0] - pose.Origin).Length() > Elsewhere * _height)
        {
            _fade = 0;
            return;
        }

        var bones = pose.Bones;
        var rest = _skeleton.Bones;
        _hips = WayEase.From(last[0].Position + rise, before[0].Position + riseBefore, _shownSeconds, bones[0].Position, _fade);
        if (_keepsWay && _shownSeconds > 0)
        {
            var speed = (last[0].Position + rise - before[0].Position - riseBefore) / (float)_shownSeconds;
            var way = last[0].Position + rise - bones[0].Position;
            _goesOn = way.LengthSquared() > 1e-10f ? speed - (way * (MathF.Min(Vector3.Dot(speed, way), 0) / way.LengthSquared())) : speed;
        }

        for (var i = 0; i < bones.Length; i++)
        {
            var on = rest[i].Parent;
            _turns[i] = TurnEase.From(Local(last, i, on), Local(before, i, on), _shownSeconds, Local(bones, i, on), _fade);
        }

        for (var i = 0; i < _ways.Length; i++)
        {
            var foot = _skeleton.Legs[i].Foot;
            _ways[i] = WayEase.From(last[foot].Position + rise, before[foot].Position + riseBefore, _shownSeconds, bones[foot].Position, _fade);
            _soles[i] = TurnEase.From(last[foot].Rotation, before[foot].Rotation, _shownSeconds, bones[foot].Rotation, _fade);
        }
    }

    // The pose there is, and over it what is left of the way from the last one.
    [HotPath]
    private void GoOver(Span<BoneTransform> bones)
    {
        var rest = _skeleton.Bones;
        for (var i = 0; i < bones.Length; i++)
        {
            // Where a joint is on the bone it hangs on is the pose's to say: a shoulder blade may have moved it.
            var on = rest[i].Parent;
            var turn = _turns[i].At(_since) * Local(bones, i, on);
            _locals[i] = new BoneTransform(on < 0 ? bones[i].Position : Vector3.Transform(bones[i].Position - bones[on].Position, Quaternion.Conjugate(bones[on].Rotation)), turn);
        }

        for (var i = 0; i < _feet.Length; i++)
        {
            ref readonly var foot = ref bones[_skeleton.Legs[i].Foot];
            _feet[i] = new BoneTransform(foot.Position + _ways[i].At(_since), Quaternion.Normalize(_soles[i].At(_since) * foot.Rotation));
        }

        for (var i = 0; i < bones.Length; i++)
        {
            Hang(bones, i, _locals[i]);
        }

        for (var i = 0; i < _feet.Length; i++)
        {
            // The knee goes on pointing where the thigh has it.
            var leg = _skeleton.Legs[i];
            _legs.BendOn(i, bones, _feet[i], Vector3.Transform(leg.Pole, bones[leg.Upper].Rotation));
        }

        foreach (var i in _onLegs)
        {
            Hang(bones, i, _locals[i]);
        }
    }

    private void Hang(Span<BoneTransform> bones, int bone, in BoneTransform local)
    {
        var on = _skeleton.Bones[bone].Parent;
        var left = (float)(1 - (_since / _fade));
        bones[bone] = on < 0
            ? new BoneTransform(local.Position + _hips.At(_since) + (_goesOn * ((float)(_since - _goesFrom) * left * left * left)), Quaternion.Normalize(local.Rotation))
            : new BoneTransform(bones[on].Position + Vector3.Transform(local.Position, bones[on].Rotation), Quaternion.Normalize(bones[on].Rotation * local.Rotation));
    }

    private static Quaternion Local(ReadOnlySpan<BoneTransform> bones, int bone, int on) =>
        on < 0 ? bones[bone].Rotation : Quaternion.Conjugate(bones[on].Rotation) * bones[bone].Rotation;

    // The body's own up, in the body-fixed frame.
    private static double3 Up(doubleQuat q) => new(2 * ((q.X * q.Y) - (q.W * q.Z)), 1 - (2 * ((q.X * q.X) + (q.Z * q.Z))), 2 * ((q.Y * q.Z) + (q.W * q.X)));
}

/// <summary>One thing a whole body does, from <see cref="BodyStates{T}.Add"/>.</summary>
/// <typeparam name="T">What the game knows of the body.</typeparam>
public sealed class BodyState<T>
{
    private readonly List<(BodyState<T> Next, StateRule<T>? When, double Fade)> _ways = [];

    internal BodyState(BodyStates<T> of, string name, Clip? clip, bool standsOnGround, int[] bones, bool isPosed) => (Of, Name, Clip, StandsOnGround, Bones, IsPosed) = (of, name, clip, standsOnGround, bones, isPosed);

    /// <summary>What it is called.</summary>
    public string Name { get; }

    /// <summary>What the body does in it; null for a pose from elsewhere.</summary>
    public Clip? Clip { get; }

    /// <summary>Whether its pose is worked out each Frame (<see cref="BodyStates{T}.AddPosed"/>).</summary>
    public bool IsPosed { get; }

    /// <summary>Whether its feet are put on the ground (<see cref="FeetOnGround"/>).</summary>
    public bool StandsOnGround { get; }

    /// <summary>Whether something carries the body in it: then a fall ends there.</summary>
    public bool IsCarried { get => field || StandsOnGround || IsGaits; internal init; }

    internal bool IsGaits => Clip is null && !IsPosed;

    internal BodyStates<T> Of { get; }

    internal int[] Bones { get; }

    internal List<(BodyState<T> Next, StateRule<T>? When, double Fade)> Ways => _ways;

    /// <summary>From here it goes to another state as soon as a rule holds. Of several the one added first comes first.</summary>
    /// <param name="next">The other state.</param>
    /// <param name="when">The rule, best a static lambda; null for when this state's clip has ended.</param>
    /// <param name="fade">How long the change takes at most, in seconds.</param>
    /// <returns>This state, for its next rule.</returns>
    /// <exception cref="ArgumentException">The other state is another body's or this one, or there is no rule and this state's clip never ends.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The fade is negative or not finite.</exception>
    public BodyState<T> To(BodyState<T> next, StateRule<T>? when = null, double fade = 0.25)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (!ReferenceEquals(next.Of, Of) || ReferenceEquals(next, this))
        {
            throw new ArgumentException($"'{Name}' goes to another state of the same body, and '{next.Name}' is none.", nameof(next));
        }

        if (when is null && Clip is not { IsLoop: false })
        {
            throw new ArgumentException($"'{Name}' never ends by itself: say when it goes to '{next.Name}'.", nameof(when));
        }

        BodyStates<T>.CheckFade(fade);
        _ways.Add((next, when, fade));
        return this;
    }
}
