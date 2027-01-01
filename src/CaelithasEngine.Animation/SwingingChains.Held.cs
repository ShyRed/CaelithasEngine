using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Animation;

// Chains that are held at their other end too.
public sealed partial class SwingingChains
{
    // So near to its full length a chain counts as taut, and is straight.
    private const float Taut = 0.99995f;

    // How near a held end has to come, as a share of the chain, and in how many rounds at most. Two or three do as it swings, about ten when it is pulled taut at once.
    private const float Near = 3e-6f;
    private const int HoldRounds = 14;

    // How often a step solves the lengths between two held ends, and how much its bones yield while it does.
    private const int EndRounds = 3;
    private const float Yields = 1e-4f;

    // For each chain of the plan: which line it is, -1 for one the body doesn't have.
    private readonly int[] _lineOf;
    private readonly Hold[] _holds;

    /// <summary>Holds a chain's end somewhere: a hand, a ring in a wall. Call it each Frame if that moves, before <see cref="Apply"/>. It takes the place of where the plan holds it, if it does (<see cref="Chain.Hold"/>).</summary>
    /// <remarks>
    /// The chain hangs between its two ends and is straight when they are as far apart as it is long. It never stretches: beyond that its end stays short of the place, by as much as <see cref="Missing"/> says,
    /// for the game to let a hand or a head give way. To hold it somewhere else, far from where it is held now, let go of it first (<see cref="LetGo"/>): a place that moves is followed at once.
    /// </remarks>
    /// <param name="chain">Which one, as <see cref="ChainPlan.Chains"/> lists them, from 0. One whose bones the body doesn't have is passed over.</param>
    /// <param name="place">Where its end is, from the body's centre in the axes of <see cref="Pose.Origin"/>, in metres.</param>
    /// <param name="fade">How long it takes to get there from where its end was before, in seconds.</param>
    /// <exception cref="ArgumentOutOfRangeException">The plan has no such chain, or a number is negative or not finite.</exception>
    /// <exception cref="InvalidOperationException">The chains are linked, or this one has a single bone.</exception>
    [HotPath]
    public void HoldAt(int chain, double3 place, double fade = 0.2)
    {
        if (!double.IsFinite(place.Length()))
        {
            throw new ArgumentOutOfRangeException(nameof(place), place, "A chain is held at a finite place.");
        }

        if (LineOf(chain, fade) is >= 0 and var line)
        {
            ref var hold = ref _holds[line];
            Begin(ref hold, By.Game, fade);
            hold.Place = place;
        }
    }

    /// <summary>Holds a chain's end where its plan does (<see cref="Chain.Hold"/>), as it is from the beginning: a rein that is laid down again. Without such a place it is let go.</summary>
    /// <param name="chain">Which one, as <see cref="ChainPlan.Chains"/> lists them, from 0.</param>
    /// <param name="fade">How long it takes to get there, in seconds.</param>
    /// <exception cref="ArgumentOutOfRangeException">The plan has no such chain, or the fade is negative or not finite.</exception>
    public void HoldByPlan(int chain, double fade = 0.2)
    {
        if (LineOf(chain, fade) is >= 0 and var line)
        {
            Begin(ref _holds[line], _holds[line].Bone >= 0 ? By.Plan : By.None, fade);
        }
    }

    /// <summary>Lets go of a chain's end, which falls.</summary>
    /// <param name="chain">Which one, as <see cref="ChainPlan.Chains"/> lists them, from 0.</param>
    /// <exception cref="ArgumentOutOfRangeException">The plan has no such chain.</exception>
    public void LetGo(int chain)
    {
        if (LineOf(chain, 0) is >= 0 and var line)
        {
            Begin(ref _holds[line], By.None, 0);
        }
    }

    /// <summary>By how much a chain is too short for where it was held at the last <see cref="Apply"/>, in metres; 0 if it isn't, or if nobody holds it.</summary>
    /// <param name="chain">Which one, as <see cref="ChainPlan.Chains"/> lists them, from 0.</param>
    /// <exception cref="ArgumentOutOfRangeException">The plan has no such chain.</exception>
    public float Missing(int chain) => LineOf(chain, 0) is >= 0 and var line ? _holds[line].Missing : 0;

    private int LineOf(int chain, double fade)
    {
        if (chain < 0 || chain >= _lineOf.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(chain), chain, $"The plan has {_lineOf.Length} chains, counted from 0.");
        }

        if (!(fade >= 0 && double.IsFinite(fade)))
        {
            throw new ArgumentOutOfRangeException(nameof(fade), fade, "A fade takes 0 seconds or more.");
        }

        var line = _lineOf[chain];
        return _isLinked ? throw new InvalidOperationException("Linked chains can't be held at their other end: the threads between them would pull them off it.")
            : line >= 0 && _lines[line].Count < 2 ? throw new InvalidOperationException("A chain of one bone can't be held at its other end: it can't get shorter.") : line;
    }

    private void Begin(ref Hold hold, By by, double fade)
    {
        if (hold.By != by)
        {
            (hold.By, hold.IsNew, hold.Fade, hold.Left, hold.Missing, _still) = (by, true, (float)fade, (float)fade, 0, 0);
        }
    }

    // Where each held end is now and was a Frame ago, both counted from the body's place now. After the chains know where they hang.
    [HotPath]
    private void Grip(ReadOnlySpan<BoneTransform> bones, double3 origin, Quaternion axes, Vector3 moved, double seconds, bool isJump)
    {
        for (var l = 0; l < _holds.Length; l++)
        {
            ref var hold = ref _holds[l];
            if (hold.By == By.None)
            {
                continue;
            }

            hold.From = hold.To - moved;
            if (hold.By == By.Plan)
            {
                ref readonly var on = ref bones[hold.Bone];
                hold.To = Vector3.Transform(on.Position + Vector3.Transform(hold.At, on.Rotation), axes);
            }
            else
            {
                hold.To = Single(hold.Place - origin);
            }

            ref readonly var line = ref _lines[l];
            if (hold.IsNew || isJump)
            {
                // Its end goes there from where it is, and not at once.
                hold.From = hold.To;
                hold.Off = _hasPose && !isJump && hold.Left > 0 ? line.FromPlace + _points[line.First + line.Count - 1].Offset - hold.To : default;
                (hold.FromShare, hold.Share, hold.IsNew) = (1, 1, false);
            }

            hold.Left = MathF.Max(hold.Left - (float)seconds, 0);
            hold.FromShare = hold.Share;
            hold.Share = hold.Fade > 0 ? Smooth(hold.Left / hold.Fade) : 0;
            hold.Missing = MathF.Max(Vector3.Distance(line.Place, hold.To + (hold.Off * hold.Share)) - line.Span, 0);
        }

        static float Smooth(float x) => x * x * (3 - (2 * x));
    }

    // Whether no held end has moved since the last Frame.
    [HotPath]
    private bool HoldsStill()
    {
        var isSame = true;
        foreach (ref readonly var hold in _holds.AsSpan())
        {
            isSame &= hold.By == By.None || (Vector3.DistanceSquared(hold.From, hold.To) < 1e-10f && hold.FromShare == hold.Share);
        }

        return isSame;
    }

    // Every bone its length again, `share` of the way through the Frame, and where somebody holds the end, that there. Between two ends all pulls depend on each other as in a chain that hangs free, but for the last
    // point, which nothing moves. So a rope comes to hang as a real one. What is left of the way then, as where it is nearly straight, one pull for all bones takes up to a hundredth of a millimetre.
    [HotPath]
    private void Tighten(int number, float share)
    {
        ref readonly var hold = ref _holds[number];
        ref readonly var line = ref _lines[number];
        if (hold.By == By.None)
        {
            Straighten(line);
            return;
        }

        ReadOnlySpan<Link> links = _links.AsSpan(line.First, line.Count);
        var points = _points.AsSpan(line.First, line.Count);
        var last = line.Count - 1;
        var end = Vector3.Lerp(hold.From, hold.To, share) + (hold.Off * float.Lerp(hold.FromShare, hold.Share, share)) - line.StepPlace;
        points[last].Offset = end;
        for (var round = 0; round < EndRounds && Vector3.Distance(end, line.Went) < line.Span * Taut; round++)
        {
            var (above, lightAbove, wayAbove) = (line.Went, 0f, Vector3.Zero);
            var (shareAbove, pullAbove) = (0f, 0f);
            for (var i = 0; i < links.Length; i++)
            {
                var bone = points[i].Offset - above;
                var length = bone.Length();
                var way = length > 1e-6f ? bone / length : -Vector3.UnitY;
                var light = i < last ? links[i].Lightness : 0;
                var side = lightAbove * Vector3.Dot(way, wayAbove);

                // A little less stiff than it is: of a straight one nobody could say which bone pulls how hard.
                var rest = 1 / (((lightAbove + light) * (1 + Yields)) - (side * shareAbove));
                _ways[i] = way;
                pullAbove = _pulls[i] = (length - links[i].Length + (side * pullAbove)) * rest;
                shareAbove = 0;
                if (i < last)
                {
                    var next = points[i + 1].Offset - points[i].Offset;
                    shareAbove = _shares[i] = light * Vector3.Dot(way, next / MathF.Max(next.Length(), 1e-6f)) * rest;
                }

                (above, lightAbove, wayAbove) = (points[i].Offset, light, way);
            }

            var below = _ways[last] * _pulls[last];
            for (var i = last - 1; i >= 0; i--)
            {
                _pulls[i] += _shares[i] * _pulls[i + 1];
                var pull = _ways[i] * _pulls[i];
                var moves = (pull - below) * links[i].Lightness;

                // No farther than a bone is long, however it was bunched up.
                points[i].Offset -= moves * MathF.Min(links[i].Length / MathF.Max(moves.Length(), 1e-6f), 1);
                below = pull;
            }
        }

        var from = line.Went;
        for (var i = 0; i < points.Length; i++)
        {
            _ways[i] = points[i].Offset - from;
            from = points[i].Offset;
        }

        Bring(line, end - line.Went);
        from = line.Went;
        for (var i = 0; i < points.Length; i++)
        {
            from += _ways[i] * links[i].Length;
            points[i].Offset = from;
        }
    }

    // The same for what is drawn: from where it hangs now to where it is held now. What doesn't show of its swing is the shape its pose has. Returns whether somebody holds it.
    [HotPath]
    private bool BringDrawn(int number, ReadOnlySpan<BoneTransform> bones, Quaternion axes, float shown)
    {
        ref readonly var hold = ref _holds[number];
        if (hold.By == By.None)
        {
            return false;
        }

        ref readonly var line = ref _lines[number];
        var posed = bones[line.On].Rotation;
        for (var i = 0; i < line.Count && shown < 1; i++)
        {
            ref readonly var link = ref _links[line.First + i];
            posed = Quaternion.Normalize(posed * _turns[link.Bone]);
            var (pose, swung) = (Vector3.Transform(Vector3.Transform(link.Rest, posed), axes) / link.Length, _ways[i].Length());
            _ways[i] = shown > 0 && swung > 1e-6f ? Vector3.Lerp(pose, _ways[i] / swung, shown) : pose;
        }

        Bring(line, hold.To + (hold.Off * hold.Share) - line.Place);
        return true;
    }

    private bool HasHolds()
    {
        foreach (ref readonly var hold in _holds.AsSpan())
        {
            if (hold.By != By.None)
            {
                return true;
            }
        }

        return false;
    }

    // On a body too small for its chains to swing those that are held still go where their ends go, without a step. The others stay as they are posed.
    [HotPath]
    private void KeepHolds(Pose pose, double seconds)
    {
        var bones = pose.Writable;
        TakeTurns(bones);
        var axes = Single(pose.Axes);
        var moved = Single(pose.Origin - _origin);
        Hang(bones, axes, moved);
        Grip(bones, pose.Origin, axes, moved, seconds, isJump: true);
        _origin = pose.Origin;
        for (var l = 0; l < _lines.Length; l++)
        {
            if (_holds[l].By != By.None)
            {
                Draw(l, bones, Quaternion.Conjugate(axes), 0);
            }
        }
    }

    // Turns a chain's bones, whose ways are in _ways, so that they lead from where it hangs to `end`, and leaves the ways as directions. What holds an end pulls at every bone alike, so one pull is added to all
    // directions, and it is the one for which they add up to the way from end to end. It is the least of a convex function, so Newton's steps find it. Straight if it is too short.
    [HotPath]
    private void Bring(in Line line, Vector3 end)
    {
        ReadOnlySpan<Link> links = _links.AsSpan(line.First, line.Count);
        var ways = _ways.AsSpan(0, line.Count);
        var far = end.Length();
        if (far >= line.Span * Taut)
        {
            ways.Fill(end / far);
            return;
        }

        var whole = Vector3.Zero;
        for (var i = 0; i < ways.Length; i++)
        {
            var length = ways[i].Length();
            ways[i] = length > 1e-6f ? ways[i] / length : -Vector3.UnitY;
            whole += ways[i] * links[i].Length;
        }

        // How crooked it is, and how crooked it has to be. One pull leaves a straight rope straight, so if its ends come nearer, it is given the sag it then has.
        var (has, needs) = (1 - (whole.LengthSquared() / (line.Span * line.Span)), 1 - (far * far / (line.Span * line.Span)));
        if (has < 0.03f * needs)
        {
            var way = Vector3.Normalize(whole);
            var down = _pull - (way * Vector3.Dot(_pull, way));
            down = down.LengthSquared() > 1e-6f ? Vector3.Normalize(down) : Vector3.Normalize(Vector3.Cross(way, MathF.Abs(way.X) < 0.7f ? Vector3.UnitX : Vector3.UnitZ));
            var most = MathF.Sqrt(3 * needs);
            for (var i = 0; i < ways.Length; i++)
            {
                ways[i] = Vector3.Normalize(ways[i] + (down * (most * (1 - (((2 * i) + 1f) / ways.Length)))));
            }
        }

        var (pull, off) = (Vector3.Zero, Off(Vector3.Zero, links, ways, end));
        for (var round = 0; round < HoldRounds && off.Length() > Near * line.Span; round++)
        {
            // How the end goes with the pull: a symmetric matrix of three rows.
            var (diagonal, aside) = (Vector3.Zero, Vector3.Zero);
            for (var i = 0; i < links.Length; i++)
            {
                var way = ways[i] + pull;
                var length = MathF.Max(way.Length(), 1e-4f);
                way /= length;
                var gives = links[i].Length / length;
                diagonal += gives * (Vector3.One - (way * way));
                aside -= gives * new Vector3(way.Y * way.Z, way.Z * way.X, way.X * way.Y);
            }

            diagonal += new Vector3(1e-6f * (diagonal.X + diagonal.Y + diagonal.Z));
            var step = Solve(diagonal, aside, -off);

            // Where a bone would turn right about, a whole step may go too far.
            var next = Off(pull + step, links, ways, end);
            for (var half = 0; half < 6 && next.LengthSquared() >= off.LengthSquared(); half++)
            {
                step /= 2;
                next = Off(pull + step, links, ways, end);
            }

            (pull, off) = (pull + step, next);
        }

        for (var i = 0; i < ways.Length; i++)
        {
            // One that points right against the pull stays as it is: which way it would go nobody can say.
            var way = ways[i] + pull;
            ways[i] = way.LengthSquared() > 1e-10f ? Vector3.Normalize(way) : ways[i];
        }

        if (off.Length() > 10 * Near * line.Span)
        {
            Fold(links, ways, end, line.Span);
        }
    }

    // How far off its end is, if all bones are pulled so.
    [HotPath]
    private static Vector3 Off(Vector3 pull, ReadOnlySpan<Link> links, ReadOnlySpan<Vector3> ways, Vector3 end)
    {
        var off = -end;
        for (var i = 0; i < links.Length; i++)
        {
            var way = ways[i] + pull;
            off += way * (links[i].Length / MathF.Max(way.Length(), 1e-6f));
        }

        return off;
    }

    // For a chain bunched up so that no pull will do: each bone in turn is turned about its joint, the last one first, so that the end comes as near as it can (cyclic coordinate descent, Wang and Chen 1991).
    [HotPath]
    private static void Fold(ReadOnlySpan<Link> links, Span<Vector3> ways, Vector3 end, float span)
    {
        for (var round = 0; round < HoldRounds; round++)
        {
            var rest = end;
            for (var i = 0; i < links.Length; i++)
            {
                rest -= ways[i] * links[i].Length;
            }

            for (var i = links.Length - 1; i >= 0; i--)
            {
                rest += ways[i] * links[i].Length;
                ways[i] = rest.LengthSquared() > 1e-12f ? Vector3.Normalize(rest) : ways[i];
                rest -= ways[i] * links[i].Length;
            }

            if (rest.Length() <= Near * span)
            {
                return;
            }
        }
    }

    // x of a symmetric matrix times x = right: its diagonal, and what stands beside it, each at the place of the axis it is about.
    [HotPath]
    private static Vector3 Solve(Vector3 diagonal, Vector3 aside, Vector3 right)
    {
        var (first, second, third) = (new Vector3(diagonal.X, aside.Z, aside.Y), new Vector3(aside.Z, diagonal.Y, aside.X), new Vector3(aside.Y, aside.X, diagonal.Z));
        var across = Vector3.Cross(second, third);
        var size = Vector3.Dot(first, across);
        return new Vector3(Vector3.Dot(right, across), Vector3.Dot(first, Vector3.Cross(right, third)), Vector3.Dot(first, Vector3.Cross(second, right))) / size;
    }

    // Who holds an end.
    private enum By : byte
    {
        None,
        Plan,
        Game,
    }

    // Where a chain's end is held. Places are in the axes of the pose's origin and counted from it.
    private struct Hold
    {
        public By By;

        // By the plan: on which bone, -1 for none, and where from its joint. By the game: where from the body's centre.
        public int Bone;
        public Vector3 At;
        public double3 Place;

        // A Frame ago and now.
        public Vector3 From;
        public Vector3 To;

        // How far off that its end was when it was taken, how much of this is left, and for how long.
        public bool IsNew;
        public Vector3 Off;
        public float FromShare;
        public float Share;
        public float Fade;
        public float Left;
        public float Missing;
    }
}
