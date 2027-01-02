using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Noise;

namespace CaelithasEngine.Animation;

/// <summary>Lets the bones of a <see cref="ChainPlan"/> swing: they lag behind what they hang on, fall, take the wind and come back to their pose.</summary>
/// <remarks>
/// <para>
/// It is look alone: no Tick, no Gameplay and no network reads it. It goes over a pose last, after the gait and its <see cref="PoseLayers"/>.
/// What hangs on no body has a <see cref="Skeleton"/> without legs: what carries it as bone 0, and its chains.
/// </para>
/// <para>
/// It moves in steps of <see cref="StepSeconds"/>, and what is drawn lies between the last two, so it swings alike at any rate of Frames. A
/// Frame longer than <see cref="MaxSteps"/> steps loses the rest of its time. No bone ever changes its length.
/// </para>
/// <para>Owned by one thread. <see cref="Apply"/> allocates nothing. See docs/design/swinging-chains.md.</para>
/// </remarks>
/// <example>
/// <code>
/// var swinging = new SwingingChains(hind.Skeleton, hind.Names, tail);
///
/// // Each Frame, last of all; gravity and wind in the axes of the pose's origin:
/// driver.Advance(ground, motion, seconds);
/// swinging.Apply(driver.Pose, gravity, wind, seconds);
/// </code>
/// </example>
public sealed partial class SwingingChains
{
    /// <summary>How long a step is.</summary>
    public const double StepSeconds = 1.0 / 120;

    /// <summary>The most steps a Frame takes.</summary>
    public const int MaxSteps = 8;

    private const float Step = (float)StepSeconds;

    /// <summary>How long chains take to go back to their pose when their body has become small on the screen, and to swing in full again when it has grown.</summary>
    public const double FadeSeconds = 0.8;

    // So much larger than where they stop a body has to be before they start again, or one at just that distance would switch to and fro.
    private const float Regrown = 1.25f;

    // Farther than this since the last Frame, or turned by more than a quarter: a jump, not a movement.
    private const float Jump = 2;

    // Slower than this for so many steps, in air that is still: at rest. A swing is that slow for so long only when it is under a millimetre.
    private const float RestSpeed = 0.001f;
    private const int RestSteps = 30;

    // The unrest in the air moves with it, a little slower as cloth holds it up, and repeats after so many cells.
    private const double Drift = 0.7;
    private const uint Cells = 64;

    // How often a step looks at the threads between linked chains, and how much of what blows along cloth takes it with it.
    private const int Rounds = 6;

    // How much longer than at rest a slanting thread may get: cloth gives a little on the bias.
    private const float Give = 1.02f;
    private const float Skin = 0.04f;

    // The rounds of a step in which bones are pushed out of shapes, one bit each: twice, and each time the threads have a round left to pull even
    // again. Chains that aren't linked have two rounds and are pushed in both. How far off a shape a bone is still looked at, as it moves within the
    // rounds. How near to where its chain hangs, as a share of its length, a first bone gives as hard as there: any nearer, a push would throw it.
    // And how much a shape's skin slows what slides on it, a step.
    private const int ShapeRounds = 0b010010;
    private const int LooseRounds = 2;
    private const float Nearby = 0.02f;
    private const float Held = 0.3f;
    private const float Rub = 0.1f;

    private readonly Skeleton _skeleton;
    private readonly Line[] _lines;
    private readonly Link[] _links;
    private readonly Point[] _points;

    // Bones that hang on a chain's and don't swing themselves, parents first.
    private readonly int[] _carried;

    // Each bone's turn in the pose, seen from the bone it hangs on; and as it was when all came to rest.
    private readonly Quaternion[] _turns;
    private readonly Quaternion[] _restTurns;

    // The same as they hang on what has tilted (ChainJoint.Hangs); the very same array if none does.
    private readonly Quaternion[] _hung;

    // How each bone was turned when it was drawn last. A pose that still has it so was posed by nobody since.
    private readonly Quaternion[] _drawn;

    // For the longest chain: its bones' directions, how their pulls depend on each other, and the pulls.
    private readonly Vector3[] _ways;
    private readonly float[] _shares;
    private readonly float[] _pulls;
    private readonly NoiseKey _noise;
    private readonly bool _isLinked;

    // How close joints of linked chains may come, as a share of the way between them at rest.
    private readonly float _closest;

    // And how far apart.
    private readonly float _farthest;

    // What the chains bump against, and which bones are near which shape in this step.
    private readonly Shape[] _shapes;
    private readonly (int Line, int Link, int Shape, float Keep)[] _near;

    // Where in the shapes those begin that are on no bone, and where each of them is; null for one that is nowhere.
    private readonly int _things;
    private readonly (double3 From, double3 To)?[] _places;

    private double3 _origin;
    private double _left;
    private double _drift;
    private bool _hasPose;

    // Below which height on the screen they stop, whether they are to swing, and how much of it shows: 1 as they swing, 0 as they are posed. Below 0: not known yet.
    private readonly float _stops;
    private bool _isNear = true;
    private double _shown = -1;
    private int _still;
    private Vector3 _pull;
    private Vector3 _wind;

    /// <summary>The chains of one body.</summary>
    /// <param name="skeleton">Its bones.</param>
    /// <param name="names">What they are called.</param>
    /// <param name="plan">Which of them swing, and how.</param>
    /// <param name="seed">Another one for each of several alike, so that they don't flutter in step.</param>
    /// <exception cref="ArgumentException">There isn't one name for each bone, or the plan has bones that can't swing: the message says which.</exception>
    public SwingingChains(Skeleton skeleton, BoneNames names, ChainPlan plan, Seed seed = default)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(plan);
        var bones = skeleton.Bones;
        if (names.All.Length != bones.Length)
        {
            throw new ArgumentException($"The skeleton has {bones.Length} bones, and there are {names.All.Length} names.", nameof(names));
        }

        if (plan.Chains.IsDefaultOrEmpty)
        {
            throw new ArgumentException("A plan needs a chain at least.", nameof(plan));
        }

        if (!(plan.Slack is >= 0 and <= 1))
        {
            throw new ArgumentException($"Linked chains may come closer by a share of 0 to 1, not {plan.Slack}.", nameof(plan));
        }

        if (!(plan.Fullness is >= 0 and <= 1))
        {
            throw new ArgumentException($"Linked chains may go farther apart by a share of 0 to 1, not {plan.Fullness}.", nameof(plan));
        }

        if (!(plan.SwitchScreenHeight is >= 0 and <= 1))
        {
            throw new ArgumentException($"Chains stop to swing below a share of 0 to 1 of the screen's height, not {plan.SwitchScreenHeight}.", nameof(plan));
        }

        _stops = plan.SwitchScreenHeight;
        (_closest, _farthest) = (1 - plan.Slack, 1 + plan.Fullness);
        var isLeg = new bool[bones.Length];
        foreach (var leg in skeleton.Legs)
        {
            (isLeg[leg.Upper], isLeg[leg.Lower], isLeg[leg.Foot]) = (true, true, true);
            isLeg[leg.Cannon < 0 ? leg.Foot : leg.Cannon] = isLeg[leg.Hoof < 0 ? leg.Foot : leg.Hoof] = true;
        }

        var swings = new bool[bones.Length];
        var (lines, links, lineOf) = (new List<Line>(), new List<Link>(), new List<int>());
        foreach (var chain in plan.Chains)
        {
            if (chain.Bones.IsDefaultOrEmpty)
            {
                throw new ArgumentException("A chain needs a bone at least.", nameof(plan));
            }

            lineOf.Add(chain.Bones.All(name => names.IndexOf(name) >= 0) ? lines.Count : -1);
            if (lineOf[^1] >= 0)
            {
                Add(chain);
            }
        }

        (_skeleton, _lines, _links) = (skeleton, [.. lines], [.. links]);
        _points = new Point[_links.Length];
        (_lineOf, _holds) = ([.. lineOf], new Hold[_lines.Length]);
        (_turns, _restTurns, _drawn) = (new Quaternion[bones.Length], new Quaternion[bones.Length], new Quaternion[bones.Length]);
        _hung = _lines.Any(static line => line.Hangs) ? new Quaternion[bones.Length] : _turns;
        var most = _lines.Length == 0 ? 0 : _lines.Max(static line => line.Count);
        (_ways, _shares, _pulls) = (new Vector3[most], new float[most], new float[most]);
        _noise = NoiseKey.From(seed.Derive("swinging chains"));
        _shapes = plan.Shapes.IsDefault ? [] : [.. plan.Shapes.Where(shape => names.IndexOf(shape.Bone) >= 0).Select(shape => new Shape { Bone = names.IndexOf(shape.Bone), Is = Fitting(shape) })];
        if (plan.Things is < 0 or > 64)
        {
            throw new ArgumentException($"Chains bump against 0 to 64 things beside their body, not {plan.Things}.", nameof(plan));
        }

        (_things, _places) = (_shapes.Length, new (double3, double3)?[plan.Things]);
        _shapes = [.. _shapes, .. Enumerable.Repeat(new Shape { Bone = -1 }, plan.Things)];
        _near = new (int, int, int, float)[_shapes.Length * _links.Length];
        _isLinked = plan.IsLinked && _lines.Length > 1;
        if (_isLinked)
        {
            Link(plan);
        }

        var carried = new List<int>();
        for (var i = 1; i < bones.Length; i++)
        {
            if (!swings[i] && (swings[bones[i].Parent] || carried.Contains(bones[i].Parent)))
            {
                carried.Add(i);
            }
        }

        _carried = [.. carried];
        foreach (var line in _lines)
        {
            if (swings[line.On] || carried.Contains(line.On))
            {
                throw new ArgumentException($"The chain that begins with '{names.All[_links[line.First].Bone]}' hangs on another chain. Make them one, or hang it on the body.", nameof(plan));
            }
        }

        for (var c = 0; c < _lineOf.Length; c++)
        {
            if (_lineOf[c] >= 0)
            {
                _holds[_lineOf[c]].Bone = HolderOf(plan.Chains[c]);
                (_holds[_lineOf[c]].At, _holds[_lineOf[c]].By) = plan.Chains[c].Hold is { } at ? (at.At, By.Plan) : (default, By.None);
            }
        }

        // The bone its other end is held on, which mustn't swing itself; -1 for none.
        int HolderOf(Chain chain)
        {
            if (chain.Hold is not { } hold)
            {
                return -1;
            }

            var bone = names.IndexOf(hold.Bone);
            return bone < 0 || swings[bone] || carried.Contains(bone) ? throw new ArgumentException($"The chain that begins with '{chain.Bones[0]}' can't be held on '{hold.Bone}': {(bone < 0 ? "the body has no such bone" : "that swings itself")}.", nameof(plan))
                : chain.Bones.Length < 2 ? throw new ArgumentException($"'{chain.Bones[0]}' is a chain of one bone: it can't be held at its other end, as it can't get shorter.", nameof(plan))
                : _isLinked ? throw new ArgumentException($"The chain that begins with '{chain.Bones[0]}' is linked to others: those can't be held at their other end.", nameof(plan))
                : float.IsFinite(hold.At.LengthSquared()) ? bone : throw new ArgumentException($"{hold} is no place.", nameof(plan));
        }

        // How far each joint's end is from the one beside it.
        void Link(ChainPlan plan)
        {
            for (var l = 1; l < _lines.Length; l++)
            {
                var (line, beside) = (_lines[l], _lines[l - 1]);
                if (line.Count != beside.Count)
                {
                    throw new ArgumentException($"Linked chains have as many bones each, not {beside.Count} and {line.Count}.", nameof(plan));
                }

                var between = bones[_links[line.First].Bone].Position - bones[_links[beside.First].Bone].Position;
                for (var i = 0; i < line.Count; i++)
                {
                    var (own, other) = (_links[line.First + i].Rest, _links[beside.First + i].Rest);
                    _links[line.First + i] = _links[line.First + i] with { Slant = (between + own).Length(), SlantBack = (between - other).Length(), Beside = (between + own - other).Length() };
                    between += own - other;
                }
            }
        }

        void Add(Chain chain)
        {
            var count = chain.Bones.Length;
            if (!chain.Joints.IsDefaultOrEmpty && chain.Joints.Length != count)
            {
                throw new ArgumentException($"The chain that begins with '{chain.Bones[0]}' has {count} bones and {chain.Joints.Length} joints. Give one for each bone, or none.", nameof(plan));
            }

            var first = links.Count;
            var span = 0f;
            for (var i = 0; i < count; i++)
            {
                var bone = names.IndexOf(chain.Bones[i]);
                if (bone == 0 || isLeg[bone] || swings[bone])
                {
                    throw new ArgumentException($"'{chain.Bones[i]}' can't swing: it is {(bone == 0 ? "what everything else hangs on" : isLeg[bone] ? "a leg's, which the gait moves" : "in a chain already")}.", nameof(plan));
                }

                if (i > 0 && bones[bone].Parent != links[^1].Bone)
                {
                    throw new ArgumentException($"'{chain.Bones[i]}' doesn't hang on '{chain.Bones[i - 1]}'. The bones of a chain follow each other.", nameof(plan));
                }

                swings[bone] = true;
                var rest = i < count - 1 ? bones[names.IndexOf(chain.Bones[i + 1])].Position - bones[bone].Position
                    : chain.Tip != default ? chain.Tip
                    : i > 0 ? bones[bone].Position - bones[bones[bone].Parent].Position : default;
                var length = rest.Length();
                if (!(length > 1e-4f && float.IsFinite(length)))
                {
                    throw new ArgumentException($"'{chain.Bones[i]}' has no length. Say where the last bone of its chain ends with Tip.", nameof(plan));
                }

                span += length;
                links.Add(new Link(bone, rest, length, Checked(chain.Joints.IsDefaultOrEmpty ? plan.Joint : chain.Joints[i], chain.Bones[i]), span));
            }

            // Half of what each bone weighs is at either end of it.
            var hasPullBack = false;
            for (var i = first; i < links.Count; i++)
            {
                var link = links[i];
                var mass = (link.Joint.Mass * link.Length) + (i + 1 < links.Count ? links[i + 1].Joint.Mass * links[i + 1].Length : 0);
                links[i] = link with { Lightness = 2 / mass, Along = link.Along / span };
                hasPullBack |= link.Joint.PullBack > 0;
            }

            var on = bones[links[first].Bone].Parent;
            lines.Add(new Line { First = first, Count = count, On = on, Root = bones[links[first].Bone].Position - bones[on].Position, Span = span, HasPullBack = hasPullBack, Hangs = links.Skip(first).Any(static link => link.Joint.Hangs > 0) });
        }

        ChainShape Fitting(ChainShape shape)
        {
            var isRight = shape.FromRadius >= 0 && shape.ToRadius >= 0 && float.IsFinite(shape.FromRadius + shape.ToRadius) && float.IsFinite((shape.From + shape.To).LengthSquared());
            return !isRight ? throw new ArgumentException($"{shape} has no size: its places are finite, and its radii 0 or more.", nameof(plan))
                : swings[names.IndexOf(shape.Bone)] ? throw new ArgumentException($"A chain can't bump against '{shape.Bone}', which swings itself.", nameof(plan)) : shape;
        }

        static ChainJoint Checked(ChainJoint joint, string bone)
        {
            var isRight = joint.PullBack is >= 0 and <= ChainJoint.MaxPullBack && joint.Drag >= 0 && float.IsFinite(joint.Weight) && joint.Mass > 0 && float.IsFinite(joint.Mass)
                && joint.Air >= 0 && float.IsFinite(joint.Air) && joint.Flutter >= 0 && float.IsFinite(joint.Flutter) && joint.Radius >= 0 && float.IsFinite(joint.Radius) && joint.Hangs is >= 0 and <= 1;
            return isRight ? joint : throw new ArgumentException(
                $"'{bone}' has {joint}. Its mass is above 0, its pull back from 0 to {ChainJoint.MaxPullBack}, it hangs by 0 to 1, and nothing but its weight is below 0.", nameof(plan));
        }
    }

    // Where a thing is that is nowhere, in metres.
    private const float Nowhere = 1e6f;

    /// <summary>Whether all hangs still, so that every Frame gives the same pose.</summary>
    public bool IsAtRest => _still >= RestSteps || (_shown == 0 && !HasHolds());

    /// <summary>
    /// How high the body is on the screen, as a share of the screen's height: its own height ÷ (2 × its distance × the tangent of half the camera's vertical field of view), and the largest of several views.
    /// 1 until it is set. Below the plan's <see cref="ChainPlan.SwitchScreenHeight"/> the chains stop.
    /// </summary>
    /// <remarks>They go over to their pose, and back, within <see cref="FadeSeconds"/>. They start again at 1.25 times the height they stop at.</remarks>
    public float ScreenHeight { get; set; } = 1;

    /// <summary>Lets them hang as the next pose has them, without a swing: for a body that begins anew somewhere else.</summary>
    /// <remarks>A jump of more than 2 m, or by more than a quarter turn, from one Frame to the next is seen without it.</remarks>
    public void Reset() => (_hasPose, _shown) = (false, -1);

    /// <summary>
    /// Says where a thing is that isn't on the body: a capsule, or a few side by side for a plank. It stays there until it is set again, each Frame if it moves. One of many metres' radius right under the ground is a floor.
    /// </summary>
    /// <param name="thing">Which of the plan's <see cref="ChainPlan.Things"/>, from 0.</param>
    /// <param name="from">One end of its middle line, from the body's centre in the axes of <see cref="Pose.Origin"/>, in metres.</param>
    /// <param name="to">The other end; the same for a ball.</param>
    /// <param name="radius">How thick it is, from its middle line, in metres.</param>
    /// <exception cref="ArgumentOutOfRangeException">The plan has no such thing, or a number is negative or not finite.</exception>
    [HotPath]
    public void SetThing(int thing, double3 from, double3 to, float radius)
    {
        CheckThing(thing);
        if (!(radius >= 0 && float.IsFinite(radius) && double.IsFinite((from + to).Length())))
        {
            throw new ArgumentOutOfRangeException(nameof(radius), radius, "A thing is at a finite place, and its radius is 0 metres or more.");
        }

        ref var shape = ref _shapes[_things + thing];
        shape.Is = new ChainShape("", default, default, radius, radius);
        shape.IsNew |= _places[thing] is null;
        _places[thing] = (from, to);
    }

    /// <summary>Takes a thing away.</summary>
    /// <param name="thing">Which one.</param>
    /// <exception cref="ArgumentOutOfRangeException">The plan has no such thing.</exception>
    public void RemoveThing(int thing)
    {
        CheckThing(thing);
        _places[thing] = null;
    }

    private void CheckThing(int thing)
    {
        if (thing < 0 || thing >= _places.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(thing), thing, $"The plan has {_places.Length} things beside the body, counted from 0: see {nameof(ChainPlan)}.{nameof(ChainPlan.Things)}.");
        }
    }

    /// <summary>Moves the chains on, and puts them over a pose.</summary>
    /// <param name="pose">The pose, as this Frame's gait and layers left it. The chains' bones, and what hangs on them, are changed.</param>
    /// <param name="pull">What they fall by, in m/s²: 9.81 downwards on Earth. In the axes of <see cref="Pose.Origin"/>, as is the wind.</param>
    /// <param name="wind">The air about them, in m/s.</param>
    /// <param name="seconds">The time since the last call; 0 while the game is paused.</param>
    /// <exception cref="ArgumentException">The pose is another skeleton's.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is negative, or something isn't a number.</exception>
    [HotPath]
    public void Apply(Pose pose, double3 pull, double3 wind, double seconds)
    {
        ArgumentNullException.ThrowIfNull(pose);
        if (!ReferenceEquals(pose.Skeleton, _skeleton))
        {
            throw new ArgumentException("This pose is of another skeleton than the chains.", nameof(pose));
        }

        if (!(seconds >= 0 && double.IsFinite(seconds)))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "Time goes on by 0 seconds or more.");
        }

        var (fall, air) = (Single(pull), Single(wind));
        if (!float.IsFinite(fall.LengthSquared()) || !float.IsFinite(air.LengthSquared()))
        {
            throw new ArgumentOutOfRangeException(nameof(wind), "The pull and the wind are finite.");
        }

        if (!IsShown(seconds))
        {
            if (HasHolds())
            {
                _pull = fall;
                KeepHolds(pose, seconds);
            }

            if (_hung != _turns)
            {
                KeepHanging(pose.Writable, Single(pose.Axes), fall);
            }

            return;
        }

        var bones = pose.Writable;
        TakeTurns(bones);
        var axes = Single(pose.Axes);
        if (_hung != _turns)
        {
            Level(bones, axes, fall);
        }

        var moved = Single(pose.Origin - _origin);
        var isJump = Hang(bones, axes, moved);
        Place(bones, pose.Origin, axes, moved, isNew: isJump || !_hasPose);
        Grip(bones, pose.Origin, axes, moved, seconds, isJump || !_hasPose);
        _origin = pose.Origin;
        if (!_hasPose)
        {
            Begin();
        }
        else if (isJump)
        {
            Carry();
        }
        else
        {
            Move(fall, air, seconds);
        }

        Draw(bones, Quaternion.Conjugate(axes));
    }

    // Whether anything of their swing shows, after so much more time. Once nothing does they begin anew when it does again.
    [HotPath]
    private bool IsShown(double seconds)
    {
        _isNear = ScreenHeight >= (_isNear ? _stops : Math.Min(_stops * Regrown, 1));
        if (_shown == 0 && !_isNear)
        {
            return false;
        }

        // At first it is as it should be, without a way there.
        _hasPose &= _shown != 0;
        _shown = _shown < 0 ? (_isNear ? 1 : 0) : Math.Clamp(_shown + ((_isNear ? seconds : -seconds) / FadeSeconds), 0, 1);

        // The Frame in which nothing shows any more still puts them at their pose: nobody else may.
        return true;
    }

    // How the pose turns the chains' bones and what hangs on them, each seen from the bone before it. A rope or a banner that nobody poses keeps
    // the turns it had at first: what it was last drawn as is no pose to come back to.
    [HotPath]
    private void TakeTurns(ReadOnlySpan<BoneTransform> bones)
    {
        foreach (ref readonly var link in _links.AsSpan())
        {
            Take(link.Bone, bones);
        }

        foreach (var bone in _carried)
        {
            Take(bone, bones);
        }

        void Take(int bone, ReadOnlySpan<BoneTransform> bones)
        {
            if (bones[bone].Rotation != _drawn[bone])
            {
                _turns[bone] = Quaternion.Conjugate(bones[_skeleton.Bones[bone].Parent].Rotation) * bones[bone].Rotation;
            }
        }
    }

    // How each chain's bones are turned in the pose once they hang downwards on what has tilted, by as much as each of them does.
    [HotPath]
    private void Level(ReadOnlySpan<BoneTransform> bones, Quaternion axes, Vector3 pull)
    {
        var size = pull.Length();
        var down = size > 1e-4f ? Vector3.Transform(pull / size, Quaternion.Conjugate(axes)) : default;
        foreach (ref readonly var line in _lines.AsSpan())
        {
            // At rest down is down, for a body at rest stands.
            var on = bones[line.On].Rotation;
            var tilt = size > 1e-4f ? Between(Vector3.Transform(-Vector3.UnitY, on), down) : Quaternion.Identity;
            var (stiff, above) = (on, on);
            foreach (ref readonly var link in _links.AsSpan(line.First, line.Count))
            {
                stiff *= _turns[link.Bone];
                var hangs = link.Joint.Hangs > 0 ? Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, tilt, link.Joint.Hangs) * stiff) : stiff;
                _hung[link.Bone] = Quaternion.Normalize(Quaternion.Conjugate(above) * hangs);
                above = hangs;
            }
        }
    }

    // A body too small on the screen to swing: its hair hangs all the same, or a far horse that grazes would have its mane stand off its neck.
    [HotPath]
    private void KeepHanging(Span<BoneTransform> bones, Quaternion axes, Vector3 pull)
    {
        TakeTurns(bones);
        Level(bones, axes, pull);
        foreach (ref readonly var line in _lines.AsSpan())
        {
            if (!line.Hangs)
            {
                continue;
            }

            var on = bones[line.On];
            var (place, turn) = (on.Position + Vector3.Transform(line.Root, on.Rotation), on.Rotation);
            foreach (ref readonly var link in _links.AsSpan(line.First, line.Count))
            {
                turn = Quaternion.Normalize(turn * _hung[link.Bone]);
                bones[link.Bone] = new BoneTransform(place, turn);
                _drawn[link.Bone] = turn;
                place += Vector3.Transform(link.Rest, turn);
            }
        }
    }

    // Where each chain hangs now, counted from the body's place now, and all else counted from there too. moved: how far that went.
    // Returns whether one of them jumped.
    [HotPath]
    private bool Hang(ReadOnlySpan<BoneTransform> bones, Quaternion axes, Vector3 moved)
    {
        var isJump = false;
        foreach (ref var line in _lines.AsSpan())
        {
            ref readonly var on = ref bones[line.On];
            (line.FromPlace, line.FromTurn) = (line.Place - moved, line.Turn);
            line.StepPlace -= moved;
            line.Place = Vector3.Transform(on.Position + Vector3.Transform(line.Root, on.Rotation), axes);
            line.Turn = Quaternion.Normalize(axes * on.Rotation);

            // Half a turn's cosine: under that of 45° it is more than a quarter turn. Written so that what isn't a number is a jump.
            isJump |= !(Vector3.DistanceSquared(line.FromPlace, line.Place) <= Jump * Jump && MathF.Abs(Quaternion.Dot(line.FromTurn, line.Turn)) >= 0.70710678f);
        }

        return isJump;
    }

    // Where the shapes are now and where they were a Frame ago, both counted from the body's place now.
    [HotPath]
    private void Place(ReadOnlySpan<BoneTransform> bones, double3 origin, Quaternion axes, Vector3 moved, bool isNew)
    {
        for (var i = 0; i < _places.Length; i++)
        {
            // One that is nowhere is far off, where no box of a chain meets its own.
            ref var shape = ref _shapes[_things + i];
            var starts = isNew || shape.IsNew || _places[i] is null;
            var (from, to) = (shape.To - moved, shape.ToEnd - moved);
            (shape.To, shape.ToEnd) = _places[i] is { } at ? (Single(at.From - origin), Single(at.To - origin)) : (new Vector3(Nowhere), new Vector3(Nowhere));
            (shape.From, shape.FromEnd) = starts ? (shape.To, shape.ToEnd) : (from, to);
            (shape.At, shape.End) = starts ? (shape.To, shape.ToEnd) : (shape.At - moved, shape.End - moved);
            shape.IsNew = false;
        }

        foreach (ref var shape in _shapes.AsSpan(0, _things))
        {
            ref readonly var on = ref bones[shape.Bone];
            var (from, to) = (shape.To - moved, shape.ToEnd - moved);
            shape.To = Vector3.Transform(on.Position + Vector3.Transform(shape.Is.From, on.Rotation), axes);
            shape.ToEnd = Vector3.Transform(on.Position + Vector3.Transform(shape.Is.To, on.Rotation), axes);
            (shape.From, shape.FromEnd) = isNew ? (shape.To, shape.ToEnd) : (from, to);
            (shape.At, shape.End) = isNew ? (shape.To, shape.ToEnd) : (shape.At - moved, shape.End - moved);
        }
    }

    // Everything as the pose has it, without speed.
    [HotPath]
    private void Begin()
    {
        foreach (ref var line in _lines.AsSpan())
        {
            line.StepPlace = line.Place;
            Aim(line);
            foreach (ref var point in _points.AsSpan(line.First, line.Count))
            {
                point.Offset = point.Before = Vector3.Transform(point.Aim, line.Turn);
                point.Speed = default;
            }
        }

        (_hasPose, _left, _still) = (true, 0, 0);
    }

    // Where the pose has each point of a chain, in the axes of the bone it hangs on.
    [HotPath]
    private void Aim(in Line line)
    {
        var (turn, offset) = (Quaternion.Identity, Vector3.Zero);
        for (var i = line.First; i < line.First + line.Count; i++)
        {
            turn *= _hung[_links[i].Bone];
            offset += Vector3.Transform(_links[i].Rest, turn);
            _points[i].Aim = offset;
        }
    }

    // Everything goes along with what it hangs on as if it were stiff, its speed too.
    [HotPath]
    private void Carry()
    {
        foreach (ref var line in _lines.AsSpan())
        {
            line.StepPlace = line.Place;
            var turn = Quaternion.Normalize(line.Turn * Quaternion.Conjugate(line.FromTurn));
            foreach (ref var point in _points.AsSpan(line.First, line.Count))
            {
                point.Offset = Vector3.Transform(point.Offset, turn);
                point.Before = Vector3.Transform(point.Before, turn);
                point.Speed = Vector3.Transform(point.Speed, turn);
            }
        }

        _still = 0;
    }

    // As many steps as the time is good for, with what they hang on moved along evenly in between.
    [HotPath]
    private void Move(Vector3 pull, Vector3 wind, double seconds)
    {
        if (seconds <= 0)
        {
            return;
        }

        if (IsAtRest && IsAsItWas(pull, wind))
        {
            // What it hangs on and lies on may creep, too slowly to wake it: the first step after its rest starts from here, not from where it fell asleep.
            foreach (ref var line in _lines.AsSpan())
            {
                line.StepPlace = line.Place;
            }

            foreach (ref var shape in _shapes.AsSpan())
            {
                (shape.At, shape.End) = (shape.To, shape.ToEnd);
            }

            return;
        }

        (_pull, _wind) = (pull, wind);
        _hung.CopyTo(_restTurns, 0);
        foreach (ref readonly var line in _lines.AsSpan())
        {
            if (line.HasPullBack)
            {
                Aim(line);
            }
        }

        // The slack is for times that are a whole number of steps but for their rounding.
        var due = _left + seconds;
        var count = (int)Math.Min((due / StepSeconds) + 1e-6, int.MaxValue);
        var left = Math.Clamp(due - (count * StepSeconds), 0, StepSeconds);
        var (from, each) = count <= MaxSteps ? (-_left / seconds, StepSeconds / seconds) : (0, 1.0 / MaxSteps);
        count = Math.Min(count, MaxSteps);
        var speed = wind.Length();
        for (var i = 1; i <= count; i++)
        {
            var share = (float)Math.Clamp(from + (i * each), 0, 1);
            _drift += speed * Drift * StepSeconds;
            foreach (ref var point in _points.AsSpan())
            {
                point.Before = point.Offset;
            }

            for (var l = 0; l < _lines.Length; l++)
            {
                Push(l, share, pull, wind, speed);
            }

            // Threads and lengths pull at each other, so by turns; the lengths have the last word.
            var near = _shapes.Length > 0 ? Look(share, (float)each) : 0;
            for (var round = _isLinked ? 0 : near > 0 ? Rounds - LooseRounds : Rounds; round < Rounds; round++)
            {
                if (_isLinked)
                {
                    Tie(isBackwards: (round & 1) == 1);
                }

                if (near > 0 && (!_isLinked || ((ShapeRounds >> round) & 1) == 1))
                {
                    PushOut(_near.AsSpan(0, near));
                }

                for (var l = 0; l < _lines.Length; l++)
                {
                    Tighten(l, share);
                }
            }

            var most = 0f;
            foreach (ref var line in _lines.AsSpan())
            {
                most = MathF.Max(most, Settle(ref line));
            }

            _still = most < RestSpeed * RestSpeed ? Math.Min(_still + 1, RestSteps) : 0;
        }

        _left = left;
    }

    // Whether nothing has changed since all came to rest that could move it.
    [HotPath]
    private bool IsAsItWas(Vector3 pull, Vector3 wind)
    {
        var isSame = pull == _pull && wind == _wind && HoldsStill();
        foreach (ref readonly var line in _lines.AsSpan())
        {
            isSame &= Vector3.DistanceSquared(line.FromPlace, line.Place) < 1e-10f && line.FromTurn == line.Turn;
        }

        foreach (ref readonly var link in _links.AsSpan())
        {
            isSame &= _hung[link.Bone] == _restTurns[link.Bone];
        }

        foreach (ref readonly var shape in _shapes.AsSpan())
        {
            isSame &= Vector3.DistanceSquared(shape.From, shape.To) < 1e-10f && Vector3.DistanceSquared(shape.FromEnd, shape.ToEnd) < 1e-10f;
        }

        _still = isSame ? _still : 0;
        return isSame;
    }

    // A step of one chain, which hangs `share` of the way from where it hung a Frame ago to where it hangs now: what moves it, and its lengths.
    [HotPath]
    private void Push(int number, float share, Vector3 pull, Vector3 wind, float windSpeed)
    {
        ref var line = ref _lines[number];
        var links = _links.AsSpan(line.First, line.Count);
        var points = _points.AsSpan(line.First, line.Count);
        var turn = Quaternion.Lerp(line.FromTurn, line.Turn, share);

        // How far what it hangs on went since the last step. Offsets are counted from where it hung then, until the end of this step.
        line.Went = Vector3.Lerp(line.FromPlace, line.Place, share) - line.StepPlace;
        var carried = line.Went / Step;
        var windWay = windSpeed > 1e-4f ? wind / windSpeed : default;
        var above = Vector3.Zero;
        for (var i = 0; i < links.Length; i++)
        {
            ref readonly var link = ref links[i];
            ref var point = ref points[i];
            var joint = link.Joint;
            var speed = point.Speed + (pull * (joint.Weight * Step));
            var way = (point.Before - above) / link.Length;
            if (line.HasPullBack)
            {
                // Each to its own place. From how the bone before it hangs, the pull would have no counterpart, and long chains crumple.
                speed += (Vector3.Transform(point.Aim, turn) - point.Before) * link.Spring;
            }

            if (joint.Air > 0)
            {
                var air = wind;
                if (joint.Flutter > 0 && windSpeed > 1e-4f)
                {
                    air += Unrest(line, point.Before, link.Along, way, windWay) * (joint.Flutter * windSpeed);
                }

                // By the square of what blows across it, and never further than to the air's own speed. Cloth is pushed squarely, and what blows
                // along it hardly takes it along.
                var across = air - speed;
                if (_isLinked)
                {
                    var facing = Vector3.Cross(way, Beside(number, i));
                    var size = facing.LengthSquared();
                    var square = size > 1e-12f ? facing * (Vector3.Dot(across, facing) / size) : default;
                    across = square + ((across - square) * Skin);
                }
                else
                {
                    across -= way * Vector3.Dot(across, way);
                }

                var push = joint.Air * Step * across.Length();
                speed += across * (push / (1 + push));
            }

            speed = carried + ((speed - carried) * link.Kept);
            above = point.Before;
            point.Offset = point.Before + (speed * Step);
        }

        Tighten(number, share);
    }

    // The way from a joint of one of the linked chains' neighbours to the other's, or to its own at an edge, as they hung at the last step.
    [HotPath]
    private Vector3 Beside(int number, int joint)
    {
        ref readonly var left = ref _lines[Math.Max(number - 1, 0)];
        ref readonly var right = ref _lines[Math.Min(number + 1, _lines.Length - 1)];
        return right.StepPlace - left.StepPlace + _points[right.First + joint].Before - _points[left.First + joint].Before;
    }

    // The threads between linked chains, each brought back by both its ends to no longer than at rest and what its folds give: straight across from joint to joint, and
    // slanting to the joint above the one beside, or to where that chain hangs, without which cloth would lean over like a rack of loose slats.
    [HotPath]
    private void Tie(bool isBackwards)
    {
        for (var n = 1; n < _lines.Length; n++)
        {
            var l = isBackwards ? _lines.Length - n : n;
            ref readonly var beside = ref _lines[l - 1];
            ref readonly var line = ref _lines[l];
            var between = line.StepPlace - beside.StepPlace;
            var (besideAbove, lineAbove) = (beside.Went, line.Went);
            var (besideLight, lineLight) = (0f, 0f);
            for (var i = 0; i < line.Count; i++)
            {
                ref readonly var link = ref _links[line.First + i];
                var (first, second) = (_links[beside.First + i].Lightness, link.Lightness);
                ref var one = ref _points[beside.First + i].Offset;
                ref var other = ref _points[line.First + i].Offset;
                Pull(ref one, first, ref other, second, between, link.Beside * _closest, link.Beside * _farthest);
                Pull(ref besideAbove, besideLight, ref other, second, between, 0, link.Slant * Give * _farthest);
                Pull(ref one, first, ref lineAbove, lineLight, between, 0, link.SlantBack * Give * _farthest);
                if (i > 0)
                {
                    (_points[beside.First + i - 1].Offset, _points[line.First + i - 1].Offset) = (besideAbove, lineAbove);
                }

                (besideAbove, lineAbove, besideLight, lineLight) = (one, other, first, second);
            }
        }
    }

    // One thread: its ends, how light they are, 0 for one that can't move, and the way from what the one is counted from to what the other is.
    [HotPath]
    private static void Pull(ref Vector3 one, float first, ref Vector3 other, float second, Vector3 between, float least, float most)
    {
        var thread = between + other - one;
        var length = thread.Length();
        var wanted = Math.Clamp(length, least, most);
        if (length > 1e-6f && length != wanted)
        {
            var move = thread * ((length - wanted) / (length * (first + second)));
            one += move * first;
            other -= move * second;
        }
    }

    // Which bones are near a shape: boxes about whole chains first, then about single bones. Returns how many there are. The chains are drawn as they
    // were a step ago, from where they hang now, on a body as it is now. So they meet the shapes as they will be a step on, seen from where each will
    // hang then: a runner's knee goes by 5 cm in one, and in a turn a shoulder by 1 cm more than the body. each: a step's share of the Frame.
    [HotPath]
    private int Look(float share, float each)
    {
        var then = share + each;
        foreach (ref var shape in _shapes.AsSpan())
        {
            var (at, end) = (Vector3.Lerp(shape.From, shape.To, then), Vector3.Lerp(shape.FromEnd, shape.ToEnd, then));
            (shape.Went, shape.EndWent, shape.At, shape.End) = (at - shape.At, end - shape.End, at, end);
            var room = new Vector3(MathF.Max(shape.Is.FromRadius, shape.Is.ToRadius) + Nearby);
            (shape.Low, shape.High) = (Vector3.Min(shape.At, shape.End) - room, Vector3.Max(shape.At, shape.End) + room);
        }

        var count = 0;
        for (var l = 0; l < _lines.Length; l++)
        {
            ref var line = ref _lines[l];
            line.Ahead = line.StepPlace + ((line.Place - line.FromPlace) * each);
            var root = line.Ahead + line.Went;
            var (low, high, thick) = (root, root, 0f);
            for (var i = line.First; i < line.First + line.Count; i++)
            {
                var end = line.Ahead + _points[i].Offset;
                (low, high, thick) = (Vector3.Min(low, end), Vector3.Max(high, end), MathF.Max(thick, _links[i].Joint.Radius));
            }

            (low, high) = (low - new Vector3(thick), high + new Vector3(thick));
            for (var s = 0; s < _shapes.Length; s++)
            {
                ref readonly var shape = ref _shapes[s];
                if (!Meets(low, high, shape.Low, shape.High))
                {
                    continue;
                }

                var begin = root;
                for (var i = line.First; i < line.First + line.Count; i++)
                {
                    var end = line.Ahead + _points[i].Offset;
                    var around = new Vector3(_links[i].Joint.Radius);
                    if (Meets(Vector3.Min(begin, end) - around, Vector3.Max(begin, end) + around, shape.Low, shape.High))
                    {
                        // Where a chain hangs nearer to a shape than its joints keep, its first bone keeps only as far as it hangs, or it would be
                        // thrown to and fro.
                        var keep = _links[i].Joint.Radius;
                        _near[count++] = (l, i, s, i == line.First ? MathF.Min(keep, Room(root, shape)) : keep);
                    }

                    begin = end;
                }
            }
        }

        return count;

        static float Room(Vector3 at, in Shape shape)
        {
            var way = shape.End - shape.At;
            var share = way.LengthSquared() is var size and > 1e-10f ? Math.Clamp(Vector3.Dot(at - shape.At, way) / size, 0, 1) : 0;
            return Vector3.Distance(at, shape.At + (way * share)) - float.Lerp(shape.Is.FromRadius, shape.Is.ToRadius, share);
        }

        static bool Meets(Vector3 low, Vector3 high, Vector3 otherLow, Vector3 otherHigh) => Vector3.LessThanOrEqualAll(low, otherHigh) && Vector3.LessThanOrEqualAll(otherLow, high);
    }

    // Pushes each of these bones out of its shape where the two are nearest, both its ends by their share.
    [HotPath]
    private void PushOut(ReadOnlySpan<(int Line, int Link, int Shape, float Keep)> near)
    {
        foreach (var (l, i, s, keep) in near)
        {
            ref readonly var line = ref _lines[l];
            ref readonly var shape = ref _shapes[s];
            var isFirst = i == line.First;
            var (begin, end) = (line.Ahead + (isFirst ? line.Went : _points[i - 1].Offset), line.Ahead + _points[i].Offset);
            var (along, across) = Nearest(begin, end, shape.At, shape.End);
            var gap = Vector3.Lerp(begin, end, along) - Vector3.Lerp(shape.At, shape.End, across);
            var (distance, wanted) = (gap.Length(), keep + float.Lerp(shape.Is.FromRadius, shape.Is.ToRadius, across));
            if (distance >= wanted || distance < 1e-6f)
            {
                continue;
            }

            // Where it hangs nothing gives way, so the nearer to there, the less a push may do.
            var (first, second) = (isFirst ? 0 : _links[i - 1].Lightness, _links[i].Lightness);
            var gives = isFirst ? second * MathF.Max(along * along, Held * Held) : (first * (1 - along) * (1 - along)) + (second * along * along);
            var push = gap * ((wanted - distance) / (distance * gives));
            _points[i].Offset += push * (second * along);
            var touch = new Touch(gap / distance, Vector3.Lerp(shape.Went, shape.EndWent, across), Is: true);
            _points[i].Touch = touch;
            if (!isFirst)
            {
                _points[i - 1].Offset += push * (first * (1 - along));
                _points[i - 1].Touch = touch;
            }
        }
    }

    // Where two stretches are nearest to each other, as shares of their ways (Ericson, Real-Time Collision Detection, 2005, 5.1.9).
    [HotPath]
    private static (float First, float Second) Nearest(Vector3 begin, Vector3 end, Vector3 otherBegin, Vector3 otherEnd)
    {
        var (way, other, apart) = (end - begin, otherEnd - otherBegin, begin - otherBegin);
        var (size, otherSize, toBegin) = (way.LengthSquared(), other.LengthSquared(), Vector3.Dot(way, apart));
        if (otherSize < 1e-10f)
        {
            return (Math.Clamp(-toBegin / size, 0, 1), 0);
        }

        var (both, fromOther) = (Vector3.Dot(way, other), Vector3.Dot(other, apart));
        var under = (size * otherSize) - (both * both);
        var first = under > 1e-6f * size * otherSize ? Math.Clamp(((both * fromOther) - (toBegin * otherSize)) / under, 0, 1) : 0.5f;
        var second = ((both * first) + fromOther) / otherSize;
        return second < 0 ? (Math.Clamp(-toBegin / size, 0, 1), 0) : second > 1 ? (Math.Clamp((both - toBegin) / size, 0, 1), 1) : (first, second);
    }

    // The end of a step: how fast each point went, and all counted from where the chain hangs now. Returns the square of the fastest one's speed.
    [HotPath]
    private float Settle(ref Line line)
    {
        var most = 0f;
        foreach (ref var point in _points.AsSpan(line.First, line.Count))
        {
            point.Speed = (point.Offset - point.Before) / Step;
            if (point.Touch.Is)
            {
                // It goes along with the shape, slides on it, and keeps no speed off it from the push, or it would hop.
                var slides = point.Offset - point.Before - point.Touch.Went;
                slides -= point.Touch.Off * MathF.Max(Vector3.Dot(slides, point.Touch.Off), 0);
                point.Speed = (point.Touch.Went + (slides * (1 - Rub))) / Step;
                point.Touch = default;
            }

            point.Offset -= line.Went;
            most = MathF.Max(most, point.Speed.LengthSquared());
        }

        line.StepPlace += line.Went;
        return most;
    }

    // Every bone its length again. How hard each bone pulls depends on its two neighbours alone, so all pulls of a chain come out at once, in
    // one sweep down and one up, however heavy its end is.
    [HotPath]
    private void Straighten(in Line chain)
    {
        ReadOnlySpan<Link> links = _links.AsSpan(chain.First, chain.Count);
        var points = _points.AsSpan(chain.First, chain.Count);
        var root = chain.Went;
        for (var round = 0; round < 2; round++)
        {
            var (above, lightAbove, wayAbove) = (root, 0f, Vector3.Zero);
            var (shareAbove, pullAbove) = (0f, 0f);
            for (var i = 0; i < links.Length; i++)
            {
                var line = points[i].Offset - above;
                var length = line.Length();
                var way = length > 1e-6f ? line / length : -Vector3.UnitY;
                var light = links[i].Lightness;

                // Row i: −side · pull[i − 1] + (lightAbove + light) · pull[i] − next · pull[i + 1] = length − wanted.
                var side = lightAbove * Vector3.Dot(way, wayAbove);
                var rest = 1 / (lightAbove + light - (side * shareAbove));
                _ways[i] = way;
                pullAbove = _pulls[i] = (length - links[i].Length + (side * pullAbove)) * rest;
                shareAbove = 0;
                if (i + 1 < links.Length)
                {
                    var next = points[i + 1].Offset - points[i].Offset;
                    shareAbove = _shares[i] = light * Vector3.Dot(way, next / MathF.Max(next.Length(), 1e-6f)) * rest;
                }

                (above, lightAbove, wayAbove) = (points[i].Offset, light, way);
            }

            var below = Vector3.Zero;
            for (var i = links.Length - 1; i >= 0; i--)
            {
                if (i + 1 < links.Length)
                {
                    _pulls[i] += _shares[i] * _pulls[i + 1];
                }

                var pull = _ways[i] * _pulls[i];
                ref var point = ref points[i];
                point.Offset -= (pull - below) * links[i].Lightness;
                below = pull;
            }
        }

        // What is left is rounding; from the top down it goes.
        var end = root;
        for (var i = 0; i < links.Length; i++)
        {
            ref var point = ref points[i];
            var line = point.Offset - end;
            end += line * (links[i].Length / MathF.Max(line.Length(), 1e-6f));
            point.Offset = end;
        }
    }

    // How the air at a point differs from the wind, as a share of it: along it, and to the side of wind and bone. It drifts along with the wind,
    // in cells as long as the chain, so a chain shows about one wave.
    [HotPath]
    private Vector3 Unrest(in Line line, Vector3 offset, float along, Vector3 way, Vector3 windWay)
    {
        var place = line.Place + offset;
        var level = place - (windWay * Vector3.Dot(place, windWay));
        var at = new float3(
            (float)(((Vector3.Dot(place, windWay) - _drift) / line.Span) % Cells), (level.X + level.Y + level.Z) / line.Span, along);
        var value = FloatNoise.Gradient(_noise, at, new uint3(Cells, Cells, Cells), out var slope);
        var side = Vector3.Cross(windWay, way);
        return (side * (2 * value)) + (windWay * (0.5f * slope.Y));
    }

    // The pose with every chain as it hangs between its last two steps, counted from what it hangs on now, and what hangs on the chains.
    [HotPath]
    private void Draw(Span<BoneTransform> bones, Quaternion toBody)
    {
        var share = (float)(_left / StepSeconds);

        // Slowly at both ends of the way to the pose and back.
        var shown = (float)(_shown * _shown * (3 - (2 * _shown)));
        for (var l = 0; l < _lines.Length; l++)
        {
            ref readonly var line = ref _lines[l];
            var above = Vector3.Zero;
            for (var i = 0; i < line.Count; i++)
            {
                var end = Vector3.Lerp(_points[line.First + i].Before, _points[line.First + i].Offset, share);
                _ways[i] = end - above;
                above = end;
            }

            Draw(l, bones, toBody, shown);
        }

        var rest = _skeleton.Bones;
        foreach (var bone in _carried)
        {
            var parent = rest[bone].Parent;
            ref readonly var on = ref bones[parent];
            bones[bone] = new BoneTransform(on.Position + Vector3.Transform(rest[bone].Position - rest[parent].Position, on.Rotation), Quaternion.Normalize(on.Rotation * _turns[bone]));
            _drawn[bone] = bones[bone].Rotation;
        }
    }

    // One chain, whose bones' ways are in _ways. shown: how much of its swing shows, the rest is its pose. One that is held has both its ends where they are now, whatever shows.
    [HotPath]
    private void Draw(int number, Span<BoneTransform> bones, Quaternion toBody, float shown)
    {
        ref readonly var line = ref _lines[number];
        var isHeld = BringDrawn(number, bones, Quaternion.Conjugate(toBody), shown);
        var on = bones[line.On];
        var place = on.Position + Vector3.Transform(line.Root, on.Rotation);
        var (turn, posed) = (on.Rotation, on.Rotation);
        for (var i = line.First; i < line.First + line.Count; i++)
        {
            ref readonly var link = ref _links[i];
            var way = Vector3.Transform(_ways[i - line.First], toBody);
            var length = way.Length();
            turn *= _hung[link.Bone];
            var aim = Vector3.Transform(link.Rest, turn) / link.Length;
            turn = Quaternion.Normalize((length > 1e-6f ? Between(aim, way / length) : Quaternion.Identity) * turn);
            var drawn = turn;
            if (shown < 1 && !isHeld)
            {
                posed = Quaternion.Normalize(posed * _hung[link.Bone]);
                drawn = shown > 0 ? Quaternion.Slerp(posed, turn, shown) : posed;
            }

            bones[link.Bone] = new BoneTransform(place, drawn);
            _drawn[link.Bone] = drawn;
            place += Vector3.Transform(link.Rest, drawn);
        }
    }

    // The shortest turn from one direction to another; about any axis across them where they are opposite.
    [HotPath]
    private static Quaternion Between(Vector3 from, Vector3 to)
    {
        var real = 1 + Vector3.Dot(from, to);
        if (real > 1e-5f)
        {
            return Quaternion.Normalize(new Quaternion(Vector3.Cross(from, to), real));
        }

        var axis = Vector3.Cross(from, MathF.Abs(from.X) < 0.7f ? Vector3.UnitX : Vector3.UnitZ);
        return new Quaternion(Vector3.Normalize(axis), 0);
    }

    private static Vector3 Single(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    private static Quaternion Single(doubleQuat q) => new((float)q.X, (float)q.Y, (float)q.Z, (float)q.W);

    // A chain. Places are in the axes of the pose's origin and counted from it.
    private struct Line
    {
        public int First;
        public int Count;

        // The bone it hangs on, where from that one's joint, at rest, and how long it is.
        public int On;
        public Vector3 Root;
        public float Span;
        public bool HasPullBack;

        // Whether one of its joints hangs on what tilts.
        public bool Hangs;

        // Where it hangs and how that is turned: now, and a Frame ago.
        public Vector3 Place;
        public Quaternion Turn;
        public Vector3 FromPlace;
        public Quaternion FromTurn;

        // Where it hung at the last step.
        public Vector3 StepPlace;

        // The same as its shapes meet it: a step on.
        public Vector3 Ahead;

        // How far that goes in this step.
        public Vector3 Went;
    }

    // A bone of a chain: what stays the same.
    private readonly record struct Link(int Bone, Vector3 Rest, float Length, ChainJoint Joint, float Along)
    {
        // 1 over the mass at its end.
        public float Lightness { get; init; }

        // How far its end is at rest from the one beside it in the linked chain before.
        public float Beside { get; init; }

        // From its end to where the bone beside it begins, and from that one's end to where this one begins.
        public float Slant { get; init; }

        public float SlantBack { get; init; }

        // What a metre off its place in the pose adds to its speed in a step, and what drag leaves of a swing's.
        public float Spring { get; } = MathF.Tau * MathF.Tau * Joint.PullBack * Joint.PullBack * Step;

        public float Kept { get; } = MathF.Exp(-Joint.Drag * Step);
    }

    // The end of a bone, from where its chain hangs: at the last step and the one before; and its speed.
    private struct Point
    {
        public Vector3 Offset;
        public Vector3 Before;
        public Vector3 Speed;

        // Where the pose has it, in the axes of the bone its chain hangs on.
        public Vector3 Aim;

        // The last shape that pushed it in this step.
        public Touch Touch;
    }

    // A shape that pushed a point: which way off it is, and how far it went there in this step.
    private readonly record struct Touch(Vector3 Off, Vector3 Went, bool Is);

    // A capsule on a bone. Places are in the axes of the pose's origin and counted from it.
    private struct Shape
    {
        public int Bone;
        public ChainShape Is;

        // Whether a thing was nowhere until now: it comes without a push.
        public bool IsNew;

        // Both its ends a Frame ago and now, and at this step.
        public Vector3 From;
        public Vector3 FromEnd;
        public Vector3 To;
        public Vector3 ToEnd;
        public Vector3 At;
        public Vector3 End;

        // How far they went in this step.
        public Vector3 Went;
        public Vector3 EndWent;

        // The box about it at this step.
        public Vector3 Low;
        public Vector3 High;
    }
}
