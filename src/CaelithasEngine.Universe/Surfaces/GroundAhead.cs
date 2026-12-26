using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>Somebody who needs exact ground: where they are and where they are going. It says which Nodes to ask for, early
/// enough that nobody waits at a border, and whether the ground around them is there.</summary>
/// <remarks>
/// <para>
/// It asks for the near reach first, then for what comes: everything within an eighth of the largest exact Node's side of
/// the way that <see cref="Lead"/> takes at the present speed. On an Earth-size body that is 156 km, over an hour in a
/// glider, and as much again in low orbit. The way is never longer than one side, so a fast ship asks for little more.
/// </para>
/// <para>
/// Everybody who needs ground is one of these: each player, each Zone that simulates, and a landing place once it is chosen,
/// which stands still. Whoever is too high to land soon needs none; leave them out.
/// </para>
/// <para>
/// It decides when ground is asked for, never what it is like, so its own arithmetic may differ between machines. It holds
/// nothing of what was asked before and allocates nothing.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// // Each Tick, in the body-fixed frame:
/// Span&lt;GroundWant&gt; wants = stackalloc GroundWant[2 * GroundAhead.MostWants];
/// var player = new GroundAhead(position) { Velocity = velocity };
/// var landing = new GroundAhead(landingPlace);
/// var count = player.Wants(ground, wants);
/// count += landing.Wants(ground, wants[count..]);
/// ground.Want(wants[..count]);
/// if (landing.ReadinessIn(ground) >= Readiness.Placed) { /* it can be landed on */ }
/// </code>
/// </example>
public readonly record struct GroundAhead
{
    /// <summary>Room that <see cref="Wants"/> always gets by with, for a near reach up to a side of the largest exact
    /// Node.</summary>
    public const int MostWants = 256;

    /// <summary>How long ahead ground is asked for at the present speed.</summary>
    public static readonly TimeSpan Lead = TimeSpan.FromSeconds(20);

    // Nodes asked for ahead: a sixteenth of the largest exact Node's side, so that little is asked for beside the way.
    private const int LevelsBelow = 4;

    // Who stands still may start to walk.
    private const double WalkingPace = 1.4;

    private readonly double3 _position;
    private readonly double3 _velocity;
    private readonly double _nearReach;

    /// <summary>Somebody at a place.</summary>
    /// <param name="position">In the body-fixed frame, in metres, at any height; the ground below it counts.</param>
    /// <exception cref="ArgumentOutOfRangeException">The position isn't finite, or is the body's centre.</exception>
    public GroundAhead(double3 position)
    {
        var length = position.Length();
        if (!(length > 0 && double.IsFinite(length)))
        {
            throw new ArgumentOutOfRangeException(nameof(position), position, "Expected a finite place other than the body's centre.");
        }

        _position = position;
        _nearReach = 2_000;
    }

    /// <summary>Where, in the body-fixed frame, in metres.</summary>
    public double3 Position => _position;

    /// <summary>In the body-fixed frame, in m/s: the body's own turning counts. Zero at first.</summary>
    /// <exception cref="ArgumentOutOfRangeException">It isn't finite.</exception>
    public double3 Velocity
    {
        get => _velocity;
        init => _velocity = double.IsFinite(value.Length()) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "Expected a finite velocity.");
    }

    /// <summary>How far around the place ground must be exact before it counts as Placed, in metres along the ground. 2 km
    /// at first.</summary>
    /// <exception cref="ArgumentOutOfRangeException">It isn't finite, or not above 0.</exception>
    public double NearReach
    {
        get => _nearReach;
        init => _nearReach = value > 0 && double.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "Expected a finite distance above 0.");
    }

    /// <summary>The Nodes to ask for now. The near reach has priority 0 and the rest minus the seconds until somebody could
    /// be there, so that several people's Nodes compare.</summary>
    /// <param name="ground">The body's ground.</param>
    /// <param name="wants">Room for them, such as <see cref="MostWants"/>.</param>
    /// <returns>How many were written.</returns>
    /// <exception cref="ArgumentException">There are more than fit.</exception>
    [HotPath]
    public int Wants(IExactGround ground, Span<GroundWant> wants)
    {
        ArgumentNullException.ThrowIfNull(ground);
        var way = new Way(this, ground);
        Span<NodeId> open = stackalloc NodeId[Walk.Room];
        var count = 0;
        var near = Near(way, open);
        while (near.Next(out var node, out _))
        {
            Add(wants, ref count, new GroundWant(node, 0));
        }

        var pace = Math.Max(way.Speed, WalkingPace);
        var ahead = new Walk(way, way.End, way.Side / 8, Math.Min(ground.CoarsestLevel + LevelsBelow, NodeId.MaxLevel), open);
        while (ahead.Next(out var node, out var distance))
        {
            Add(wants, ref count, new GroundWant(node, (float)(-(_nearReach + distance) / pace)));
        }

        return count;
    }

    /// <summary>Whether the ground of the near reach is there: <see cref="GroundState.Failed"/> if a part of it can't be
    /// made, so that waiting won't help.</summary>
    [HotPath]
    public GroundState StateIn(IExactGround ground)
    {
        ArgumentNullException.ThrowIfNull(ground);
        Span<NodeId> open = stackalloc NodeId[Walk.Room];
        var near = Near(new Way(this, ground), open);
        var all = GroundState.Exact;
        while (near.Next(out var node, out _))
        {
            var state = ground.StateOf(node);
            if (state == GroundState.Failed)
            {
                return state;
            }

            all = state == GroundState.Missing ? state : all;
        }

        return all;
    }

    /// <summary><see cref="Readiness.Placed"/> once all ground of the near reach is exact, else
    /// <see cref="Readiness.None"/>. Ground is never more than Placed: showing it is the terrain's.</summary>
    [HotPath]
    public Readiness ReadinessIn(IExactGround ground) => StateIn(ground) == GroundState.Exact ? Readiness.Placed : Readiness.None;

    private static void Add(Span<GroundWant> wants, ref int count, GroundWant want)
    {
        if (count == wants.Length)
        {
            throw new ArgumentException($"Expected room for more than {wants.Length} Nodes: GroundAhead.MostWants is enough for a near reach up to a side of the largest exact Node.", nameof(wants));
        }

        wants[count++] = want;
    }

    // In Nodes about as large as the reach, so that a border just outside it asks for nothing.
    private Walk Near(in Way way, Span<NodeId> open)
    {
        var level = way.CoarsestLevel;
        for (var side = way.Side; side > 2 * _nearReach && level < NodeId.MaxLevel; side /= 2)
        {
            level++;
        }

        return new Walk(way, way.Up, _nearReach, level, open);
    }

    /// <summary>The way along the ground from below somebody to where they will be.</summary>
    private readonly struct Way
    {
        public Way(in GroundAhead who, IExactGround ground)
        {
            Radius = ground.Radius;
            CoarsestLevel = ground.CoarsestLevel;
            Side = Radius * (Math.PI / 2) / (1L << CoarsestLevel);
            var height = who._position.Length();
            Up = who._position / height;
            var along = who._velocity - (Up * CubeSphere.Dot(who._velocity, Up));
            var pace = along.Length();
            Speed = pace / height * Radius;
            Forward = pace > 0 ? along / pace : default;
            var (sin, cos) = Math.SinCos(Math.Min(Speed * Lead.TotalSeconds, Side) / Radius);
            End = pace > 0 ? (Up * cos) + (Forward * sin) : Up;
        }

        public double Radius { get; }

        public int CoarsestLevel { get; }

        /// <summary>Of the largest exact Node, on average, in metres.</summary>
        public double Side { get; }

        /// <summary>Along the ground, in m/s.</summary>
        public double Speed { get; }

        public double3 Up { get; }

        public double3 Forward { get; }

        public double3 End { get; }
    }

    /// <summary>The Nodes of a level that come within a distance of the way or of its start, by splitting the six faces.
    /// A few that lie just outside are among them.</summary>
    private ref struct Walk
    {
        /// <summary>The faces, and three siblings a level.</summary>
        public const int Room = 6 + (3 * NodeId.MaxLevel);

        private readonly Way _way;
        private readonly double3 _end;
        private readonly double _reach;
        private readonly int _level;
        private readonly Span<NodeId> _open;
        private int _count;

        public Walk(in Way way, double3 end, double reach, int level, Span<NodeId> open)
        {
            (_way, _end, _reach, _level) = (way, end, reach, level);
            _open = open;
            for (_count = 0; _count < 6; _count++)
            {
                open[_count] = new NodeId(5 - _count, 0, 0, 0);
            }
        }

        /// <param name="node">The next one.</param>
        /// <param name="distance">From below somebody to it, in metres.</param>
        public bool Next(out NodeId node, out double distance)
        {
            while (_count > 0)
            {
                node = _open[--_count];
                var bounds = CubeSphere.Bounds(node, _way.Radius, default);
                if (bounds.DistanceTo(Nearest(bounds.Centre) * _way.Radius) > _reach)
                {
                    continue;
                }

                if (node.Level == _level)
                {
                    distance = bounds.DistanceTo(_way.Up * _way.Radius);
                    return true;
                }

                for (var k = 3; k >= 0; k--)
                {
                    _open[_count++] = node.Child(k);
                }
            }

            (node, distance) = (default, 0);
            return false;
        }

        // The way's direction nearest to a point: it runs less than a quarter round the body.
        private readonly double3 Nearest(double3 point)
        {
            var (up, forward) = (CubeSphere.Dot(point, _way.Up), CubeSphere.Dot(point, _way.Forward));
            if (!(forward > 0))
            {
                return _way.Up;
            }

            var isBeyond = (CubeSphere.Dot(_end, _way.Up) * forward) - (CubeSphere.Dot(_end, _way.Forward) * up) >= 0;
            return isBeyond ? _end : ((_way.Up * up) + (_way.Forward * forward)) / Math.Sqrt((up * up) + (forward * forward));
        }
    }
}
