using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Which stretches of rivers can matter to a place, for <see cref="RiverField"/>: of the body's large ones, and of the small ones of the
/// region it lies in.</summary>
/// <remarks>
/// <para>
/// Nothing is kept. What a place needs is laid out where it is asked for, in a <see cref="Desk"/> each thread has of its own, and forgotten
/// again: a body's bends would take more than 100 MB, and a list of what is near where some 4. It has the same bits whenever and wherever it
/// is laid out.
/// </para>
/// <para>
/// A square of two by two fine cells looks for rivers five cells around, as their ways lead them up to 1.6 cells away from their own.
/// </para>
/// <para>
/// How far bends may lie off a stretch is found, not proven: of two million on four Seeds the farthest came to 0.77 of what is allowed.
/// </para>
/// </remarks>
[Deterministic]
[GameplayOutput]
internal sealed class RiverStretches
{
    // Straight stretches a reach is taken as: where its valley follows its bends, and where that follows its course alone. With one place more
    // than stretches they fill lanes of eight.
    private const int Most = 39;
    private const int Fewest = 23;

    // A side arm is a part of a reach only, and no finer than the rest of it.
    private const int OfAnArm = 15;

    // The noise along a valley is taken at each so many places.
    private const int Knots = 6;

    /// <summary>Vectors a group of eight stretches has in <see cref="Desk.RowsOf"/>.</summary>
    public const int Rows = 18;

    /// <summary>Vectors a group of eight pieces has: where a piece begins, its way, 1 / its length squared, the level there and its change, its
    /// length, half the river's width there and its change; how much of its depth is left for that width, so that as much water goes through, and its
    /// change.</summary>
    public const int PieceRows = 14;

    /// <summary>In <see cref="Rows"/>: where it begins, against the tile's middle; how it goes on; 1 / its length squared; what is river
    /// beside it, for the ground around; its length.</summary>
    public const int From = 0, Way = 3, PerSquare = 6, Half = 7, Length = 8;

    /// <summary>In <see cref="Rows"/>: the water's level at its beginning and how it changes; the river's width; its banks' height; how it
    /// turns at its beginning and how that changes; how far its banks may reach beyond <see cref="Half"/>, bends and all; how steep and how wide
    /// its valley is.</summary>
    public const int Level = 9, Falls = 10, Width = 11, Banks = 12, Turn = 13, Turns = 14, Beyond = 15, Steep = 16, Floor = 17;

    // Squares in a row asked for once only, from which on one is taken to be so too.
    private const int AskedOnce = 6;

    // Half the widest river, or a brook's banks with its bends, whichever is more, in metres.
    private const double WidestHalf = 2_000;

    private const int Lanes = 8;
    private const int Groups = (Most + Lanes - 1) / Lanes;
    private const int Line = Groups * Lanes;

    // One line and eight more, to read eight from any stretch on.
    private const int Room = Line + Lanes;
    private const int Corners = 4;

    // Fine cells around a square in which rivers are looked for: a valley reaches one, and a reach begins up to three and a half from where it
    // comes nearest.
    public const int Look = 5;

    // How long a straight piece may be, in widths of the river, before more are laid: twice what one takes of a bend that isn't drawn out. And
    // how often there may be twice as many.
    private const double LongestPiece = 2.5;
    private const int MostTwice = 2;

    // Where there is none, so that it never is the nearest.
    private const float None = -1e6f;

    private readonly RiverCells _large;
    private readonly double _radius;
    private readonly double _size;
    private readonly int _tiles;
    private readonly double _side;
    private readonly double _widestHalf;
    private readonly NoiseKey _steep;
    private readonly NoiseKey _floor;

    // The bodies a thread may turn between without laying everything out again: those in one picture, and one to go to.
    private const int Desks = 3;

    [ThreadStatic]
    private static Desk?[]? _desks;

    private static long _made;

    private readonly long _number = Interlocked.Increment(ref _made);

    /// <param name="large">The body's large rivers.</param>
    /// <param name="radius">The body's radius, in metres.</param>
    /// <param name="size">How large its cells are against Earth's, 1 at most: all is worked out in metres of Earth's size.</param>
    /// <param name="fineSize">Fine cells along a face.</param>
    /// <param name="seed">What its valleys vary by.</param>
    public RiverStretches(RiverCells large, double radius, double size, int fineSize, Seed seed)
    {
        (_large, _radius, _size, _tiles) = (large, radius / size, size, 2 * fineSize);
        _side = _radius * Math.PI / 2 / _tiles;
        _widestHalf = WidestHalf * large.Ends.Rivers.MostSwell;
        (_steep, _floor) = (NoiseKey.From(seed.Derive("valleys-steep")), NoiseKey.From(seed.Derive("valleys-wide")));
    }

    /// <summary>Tiles along a face.</summary>
    public int Tiles => _tiles;

    /// <summary>The calling thread's own room to lay stretches out in.</summary>
    /// <param name="isSparse">Whether only a few places a tile are asked for. It changes the time alone.</param>
    [HotPath]
    public Desk Open(bool isSparse)
    {
        var desk = _desks is [{ } last, ..] && last.Of == _number ? last : Take();
        desk.IsSparse = isSparse;
        return desk;
    }

    // The desk used last comes first. Another body takes over the one unused for longest, buffers and all.
    private Desk Take()
    {
        var desks = _desks ??= new Desk?[Desks];
        var at = 0;
        while (at < Desks - 1 && desks[at] is { } desk && desk.Of != _number)
        {
            at++;
        }

        var taken = desks[at] ??= new Desk();
        if (taken.Of != _number)
        {
            taken.Forget();
            taken.Of = _number;
        }

        desks.AsSpan(0, at).CopyTo(desks.AsSpan(1));
        return desks[0] = taken;
    }

    // How far a tile's middle may lie from what counts in it.
    private double Around => _side * 0.8;

    private static double Hills(double around) => ValleyShape.Reach + around + ValleyShape.Together + (ValleyShape.TogetherShare * ValleyShape.Reach);

    // How far a tile's middle may lie from one of a reach's stretches for that to matter in it, at most.
    private double FarthestOf(Course course)
    {
        var far = 0.0;
        for (var k = 0; k < course.Stretches; k++)
        {
            if (course.Flat[((Half - Way) * Line) + k] is > None and var half)
            {
                far = Math.Max(far, half + Math.Max(Hills(Around), Around + course.Flat[((Beyond - Way) * Line) + k]));
            }
        }

        return far;
    }

    private double3 MiddleOf(int face, int x, int y) => CubeSphere.Direction(face, (x + 0.5) / _tiles, (y + 0.5) / _tiles);

    private static double Distance(double3 place, double3 from, double3 to)
    {
        var way = to - from;
        var off = place - from;
        var square = double3.Dot(way, way);
        off -= way * (square > 0 ? Math.Clamp(double3.Dot(off, way) / square, 0, 1) : 0);
        return Math.Sqrt(double3.Dot(off, off));
    }

    /// <summary>The stretches that can matter in a square of half a fine cell.</summary>
    internal sealed class Tile
    {
        /// <summary>Its middle, as a unit direction.</summary>
        public double3 Middle { get; set; }

        /// <summary>Groups of eight stretches.</summary>
        public int Count { get; set; }

        /// <summary>Where its groups lie: <see cref="Desk.RowsOf"/>, <see cref="Desk.WhoseOf"/>.</summary>
        public long At { get; set; }

        /// <summary>For each of its sixteen parts which groups count there, by bits; <see cref="Words"/> 0 while not made.</summary>
        public ulong[] Parts { get; set; } = new ulong[Corners * Corners * 2];

        /// <summary>Words of <see cref="Parts"/> a part has.</summary>
        public int Words { get; set; }
    }

    /// <summary>A reach near a square: a large river's by its node, a small one's by its node as well, less 2³¹. It matters in no tile whose middle is
    /// farther from <paramref name="Middle"/>, in metres of a body of Earth's cells.</summary>
    internal readonly record struct Near(int Node, double3 Middle, double Within);

    // A side arm's number, from one on, stands above its node's: up to 127, and a reach has RiverArms.Most at most. The node's has 24 bits. A body's map has 256
    // cells a face whatever its Recipe says, so no more than 6,291,456 fine cells hold a river, and each of at most 393,216 rivers has a mouth and a source
    // more: 7.1 million nodes of 16.7. Planets have under 100,000.
    private const int ArmShift = 24;

    // What a place's number takes in a key at most: that of an arm's last stretch is the largest, under 2^36. Above it 33 million sets of small rivers can be told
    // apart in one process.
    private const int PlaceBits = 38;

    private static int NodeOf(int near) => near & ((1 << ArmShift) - 1);

    private static int ArmOf(int near) => ((near & int.MaxValue) >> ArmShift) - 1;

    private static RiverReach ReachOf(RiverEnds ends, int near) => ArmOf(near) is >= 0 and var arm ? ends.Rivers.Arm(NodeOf(near), arm) : ends.Reach(NodeOf(near));

    /// <summary>The reaches that can matter in a square of two by two fine cells.</summary>
    internal sealed class Square
    {
        // With room from the start: a square comes into use long after its thread's others, in the middle of a Frame.
        public List<Near> Near { get; } = new(64);
    }

    /// <summary>A stretch with its bends, in pieces.</summary>
    internal sealed class Bend
    {
        public double3 Middle { get; set; }

        public float Half { get; set; }

        public float Banks { get; set; }

        public float Deep { get; set; }

        /// <summary>Which river it is of: two with one number are of the same.</summary>
        public int River { get; set; }

        /// <summary>How many pieces of it a river goes on for until it is drawn as a side river (<see cref="RiverNetwork.TurnsAt"/>), counted from its
        /// first one: under 0 where it is one already, infinity where it never is.</summary>
        public double Turns { get; set; }

        /// <summary>Pieces a metre of the reach's course has, and how far its river may swing from that, in metres: how far before and after
        /// <see cref="Turns"/> it is both.</summary>
        public (double PerMetre, double Swings) Course { get; set; }

        /// <summary>How wide the river is that its own one joins at the end of this reach (<see cref="RiverNetwork.IntoOf"/>); 0 for none.</summary>
        public float Into { get; set; }

        /// <summary>Whether its river begins with its first piece.</summary>
        public bool IsFirst { get; set; }

        /// <summary>The last piece of its river; −1 where it goes on.</summary>
        public int Last { get; set; }

        /// <summary>How far from the water its banks shape the ground.</summary>
        public float Bank { get; set; }

        /// <summary>Where its pieces lie: <see cref="Desk.PiecesOf"/>.</summary>
        public long At { get; set; }

        public int Count { get; set; }

        /// <summary>Which groups are laid out, a bit each.</summary>
        public ulong Laid { get; set; }

        /// <summary>How far the bends lie beyond the stretch's own half width at most; not a number while not all of it is laid out.</summary>
        public float Beyond { get; set; }

        /// <summary>The first eight places, from its beginning to its end.</summary>
        public double3[] Places { get; } = new double3[Lanes];

        /// <summary>How far from the stretch what is laid out of it lies at most, in radii.</summary>
        public double Farthest { get; set; }

        public int Steps { get; set; }

        public double Widest { get; set; }

        /// <summary>How far its water may reach beyond <see cref="Half"/> (<see cref="Course.Strays"/>).</summary>
        public double Strays { get; set; }

        /// <summary>Half of what is laid out of it where it is widest, and no less than <see cref="Half"/>.</summary>
        public double WidestHalf { get; set; }
    }

    /// <summary>What a reach lies in.</summary>
    private sealed class Ball
    {
        public double3 Middle { get; set; }

        public double Radius { get; set; }
    }

    /// <summary>A reach without its bends.</summary>
    internal sealed class Course
    {
        public RiverReach Reach { get; set; }

        /// <summary>Whether its river's water begins with it: nothing is above, or a dry valley.</summary>
        public bool IsSpring { get; set; }

        /// <summary>As <see cref="Bend.River"/>.</summary>
        public int River { get; set; }

        /// <summary>Where on the reach its river goes over to being drawn as a side river (<see cref="RiverNetwork.TurnsAt"/>); infinity for
        /// nowhere.</summary>
        public double Turns { get; set; }

        /// <summary>How long its course is, and how far its river may swing from that, in metres.</summary>
        public (double Metres, double Swings) Size { get; set; }

        /// <summary>How wide the river is that its own one joins at the end of this reach (<see cref="RiverNetwork.IntoOf"/>); 0 for none.</summary>
        public float Into { get; set; }

        /// <summary>How many straight stretches it is taken as.</summary>
        public int Stretches { get; set; }

        public double3 Middle { get; set; }

        /// <summary>No place of it is farther from <see cref="Middle"/>.</summary>
        public double Far { get; set; }

        /// <summary>It matters in no tile whose middle is farther from its nearest stretch.</summary>
        public double Matters { get; set; }

        /// <summary>By stretch how far its water may reach beyond that of an even river, in metres of a body of Earth's cells.</summary>
        public float[] Strays { get; } = new float[Line];

        /// <summary>What was found of its banks last.</summary>
        public ref RiverBanks.Knots Banks => ref _banks;

        private RiverBanks.Knots _banks;

        /// <summary>Where its stretches begin: <see cref="Room"/> x, as many y and as many z, the last one going on.</summary>
        public double[] Begins { get; } = new double[3 * Room];

        public double3[] Places { get; } = new double3[Most + 1];

        /// <summary>The rows of <see cref="Desk.RowsOf"/> from <see cref="Way"/> on, each <see cref="Line"/> numbers.</summary>
        public float[] Flat { get; } = new float[(Rows - Way) * Line];
    }

    /// <summary>Room for things of differing lengths, given out in a circle: what lies there longest makes way. So it never grows after its
    /// first days, however different they are.</summary>
    private sealed class Store<T>(int length)
    {
        private T[] _all = new T[length];

        // How much was given out in all: a place is this count at its beginning.
        private long _end;

        /// <summary>Gives out room for so many.</summary>
        public long Take(int count)
        {
            if (count > _all.Length)
            {
                _all = new T[2 * count];
                _end = ((_end / _all.Length) + 2) * _all.Length;
            }

            var left = _all.Length - (int)(_end % _all.Length);
            var at = count > left ? _end + left : _end;
            _end = at + count;
            return at;
        }

        /// <summary>Gives out a place found by a store that goes in step with this one.</summary>
        public void TakeAt(long at, int count)
        {
            if (count > _all.Length)
            {
                _all = new T[2 * count];
            }

            _end = at + count;
        }

        /// <summary>Whether nothing has taken its place yet.</summary>
        public bool Holds(long at) => _end - at <= _all.Length;

        /// <summary>Whether nothing will either while a quarter of the room is given out anew.</summary>
        public bool HoldsOn(long at) => _end - at <= _all.Length - (_all.Length / 4);

        public Span<T> From(long at, int count) => _all.AsSpan((int)(at % _all.Length), count);
    }

    /// <summary>Laid out things in a ring: the oldest makes room for the next. All are made at once: made when first needed, the last of them
    /// would come long after a thread has warmed up.</summary>
    private sealed class Ring<T>(int most)
        where T : class, new()
    {
        private readonly Dictionary<long, int> _at = [];
        private T[] _all = Made(most);
        private long[] _keys = NoKeys(most);
        private int _next;

        /// <param name="key">What was laid out.</param>
        /// <param name="found">It.</param>
        /// <param name="others">So many more may be added while it is in use: one that would make room for them counts as gone.</param>
        public bool TryGet(long key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out T? found, int others = 0)
        {
            found = null;
            if (!_at.TryGetValue(key, out var at))
            {
                return false;
            }

            if ((at - _next + _all.Length) % _all.Length < others)
            {
                _at.Remove(key);
                _keys[at] = -1;
                return false;
            }

            found = _all[at];
            return true;
        }

        /// <summary>Forgets all of it.</summary>
        public void Clear()
        {
            Array.Fill(_keys, -1);
            _at.Clear();
        }

        public T Add(long key)
        {
            if (_keys[_next] >= 0)
            {
                _at.Remove(_keys[_next]);
            }

            var thing = _all[_next];
            (_keys[_next], _at[key]) = (key, _next);
            _next = (_next + 1) % _all.Length;
            return thing;
        }

        /// <summary>Makes sure so many can be there at once.</summary>
        public void Hold(int count)
        {
            if (count > _all.Length)
            {
                (_all, _keys, _next) = (Made(2 * count), NoKeys(2 * count), 0);
                _at.Clear();
            }
        }

        private static T[] Made(int count)
        {
            var all = new T[count];
            foreach (ref var thing in all.AsSpan())
            {
                thing = new T();
            }

            return all;
        }

        private static long[] NoKeys(int count)
        {
            var keys = new long[count];
            Array.Fill(keys, -1);
            return keys;
        }
    }

    /// <summary>What one thread has laid out of late: some three megabytes.</summary>
    internal sealed class Desk
    {
        private const int Measures = 4;

        // More than any place asks for: 74 at most, of 86 million around rivers of the menu's planets.
        private const int BendsAtOnce = 96;

        private readonly Ring<Course> _courses = new(192);
        private readonly Ring<Bend> _bends = new(384);
        private readonly Ring<Ball> _balls = new(1_024);

        // An 80 km Node has 18 tiles in a row and goes through each row four times.
        private readonly Ring<Tile> _made = new(64);
        private readonly Ring<Square> _squares = new(16);

        // The groups of all tiles held, 16 a tile where they are many, and the pieces of all bends, five groups a bend.
        private readonly Store<Vector256<float>> _rows = new(1_024 * Rows);
        private readonly Store<(int Node, int First)> _whose = new(1_024);
        private readonly Store<Vector256<float>> _pieces = new(2_048 * PieceRows);
        private readonly List<Near> _alone = [];
        private readonly List<int> _nodes = [];
        private long _lastSquare = -1;
        private int _askedOnce;

        private int[] _kept = new int[64 * Groups];

        // The reaches near a tile, and for each group of their stretches where it begins, against the tile's middle, and how far it is from there.
        private (int Node, Course Course)[] _near = new (int, Course)[64];
        private Vector256<float>[] _measured = new Vector256<float>[64 * Groups * Measures];

        /// <summary>The number of the body's rivers it holds something of. Not they themselves: a thread would keep a body that is long gone.</summary>
        public long Of { get; set; }

        /// <summary>Forgets what was laid out, as if nothing had been asked for yet: to measure that.</summary>
        public void Forget()
        {
            _courses.Clear();
            _bends.Clear();
            _balls.Clear();
            _made.Clear();
            _squares.Clear();
            (_lastSquare, _askedOnce) = (-1, 0);
        }

        public bool IsSparse { get; set; }

        /// <summary>A tile's groups, each <see cref="RiverStretches.Rows"/> vectors.</summary>
        public ReadOnlySpan<Vector256<float>> RowsOf(Tile tile) => _rows.From(tile.At * Rows, tile.Count * Rows);

        /// <summary>By group the reach, as in <see cref="Near.Node"/>, and which of its stretches is the group's first.</summary>
        public ReadOnlySpan<(int Node, int First)> WhoseOf(Tile tile) => _whose.From(tile.At, tile.Count);

        /// <summary>A bend's groups of pieces, each <see cref="PieceRows"/> vectors, as far as they are laid out.</summary>
        public ReadOnlySpan<Vector256<float>> PiecesOf(Bend bend) => _pieces.From(bend.At, bend.Count * PieceRows);

        /// <summary>By group of the tile asked for last: how far its stretches are, and how far along each the nearest place is.</summary>
        public Vector256<float>[] Away { get; private set; } = new Vector256<float>[64];

        public Vector256<float>[] Along { get; private set; } = new Vector256<float>[64];

        /// <summary>The groups that count at the place asked for last.</summary>
        public int[] Which { get; private set; } = new int[64];

        /// <summary>The tile a place lies in, and in <see cref="Which"/> the groups that count there.</summary>
        /// <param name="of">The rivers this desk was opened for.</param>
        /// <param name="small">The small rivers near the place; null for none.</param>
        /// <param name="direction">The place.</param>
        /// <param name="count">How many groups count.</param>
        /// <returns>Null where no river is near.</returns>
        [HotPath]
        public Tile? At(RiverStretches of, RiverCells? small, double3 direction, out int count)
        {
            count = 0;
            var tiles = of._tiles;
            var face = CubeSphere.FaceOf(direction, out var s, out var t);
            var (column, row) = (Math.Clamp((int)(s * tiles * Corners), 0, (tiles * Corners) - 1), Math.Clamp((int)(t * tiles * Corners), 0, (tiles * Corners) - 1));
            var (x, y) = (column / Corners, row / Corners);
            var number = KeyOf(small, ((((long)face * tiles) + y) * tiles) + x);
            if (!_made.TryGet(number, out var tile) || (tile.Count > 0 && !_whose.Holds(tile.At)))
            {
                Make(of, small, tile ??= _made.Add(number), face, x, y);
            }

            if (tile.Count == 0)
            {
                return null;
            }

            if (Which.Length < tile.Count)
            {
                Grow(2 * tile.Count);
            }

            if (IsSparse)
            {
                for (; count < tile.Count; count++)
                {
                    Which[count] = count;
                }

                return tile;
            }

            if (tile.Words == 0)
            {
                Part(of, tile, face, x, y);
            }

            var part = tile.Parts.AsSpan(((row % Corners * Corners) + (column % Corners)) * tile.Words, tile.Words);
            for (var word = 0; word < part.Length; word++)
            {
                for (var bits = part[word]; bits != 0; bits &= bits - 1)
                {
                    Which[count++] = (word * 64) + System.Numerics.BitOperations.TrailingZeroCount(bits);
                }
            }

            return tile;
        }

        // One place holds different things for different small rivers: a region's change with the solves that are there.
        private static long KeyOf(RiverCells? small, long place) => ((small?.Number ?? 0) << PlaceBits) | place;

        private void Grow(int count) => (Away, Along, Which) = (new Vector256<float>[count], new Vector256<float>[count], new int[count]);

        /// <summary>A stretch's bends, as far as they are needed to say whether one can be near a place.</summary>
        /// <param name="of">The rivers this desk was opened for.</param>
        /// <param name="small">The small rivers it may be one of.</param>
        /// <param name="whose">The stretch.</param>
        /// <param name="direction">The place.</param>
        /// <param name="away">How far that is from the stretch, by its <see cref="Half"/>.</param>
        /// <param name="groups">Which groups of its pieces are laid out and can be near, a bit each.</param>
        /// <returns>Null when none is within <see cref="Bend.Bank"/>.</returns>
        [HotPath]
        public Bend? BendAt(RiverStretches of, RiverCells? small, (int Node, int Stretch) whose, double3 direction, float away, out ulong groups)
        {
            var key = KeyOf(whose.Node < 0 ? small : null, ((whose.Node & int.MaxValue) * (long)Most) + whose.Stretch);
            // The nearest one is read again once all others near a place are laid out: none of those may take its room.
            if (!_bends.TryGet(key, out var bend, BendsAtOnce) || !_pieces.HoldsOn(bend.At))
            {
                Begin(of, bend ??= _bends.Add(key), Lay(of, small, whose.Node), whose.Stretch);
            }

            groups = ulong.MaxValue;
            if (float.IsNaN(bend.Beyond))
            {
                groups = NearIn(of, bend, direction);
                if (groups == 0)
                {
                    return null;
                }

                if (IsSparse)
                {
                    // For one place or two only what they need.
                    var course = Lay(of, small, whose.Node);
                    for (var open = groups & ~bend.Laid; open != 0; open &= open - 1)
                    {
                        LayPieces(of, bend, course, whose.Stretch, System.Numerics.BitOperations.TrailingZeroCount(open));
                    }

                    return bend;
                }

                Finish(of, bend, Lay(of, small, whose.Node), whose.Stretch);
            }

            return away <= bend.Bank + bend.Beyond ? bend : null;
        }

        /// <summary>A reach without its bends.</summary>
        /// <param name="of">The rivers this desk was opened for.</param>
        /// <param name="small">The small rivers it may be one of.</param>
        /// <param name="node">Where it begins, as in <see cref="Near.Node"/>.</param>
        /// <param name="others">How many more are laid out while it is in use.</param>
        [HotPath]
        public Course Lay(RiverStretches of, RiverCells? small, int node, int others = 0)
        {
            var key = KeyOf(node < 0 ? small : null, node & int.MaxValue);
            if (_courses.TryGet(key, out var course, others))
            {
                return course;
            }

            course = _courses.Add(key);
            var ends = (node < 0 ? small! : of._large).Ends;
            var (reach, isArm) = (ReachOf(ends, node), ArmOf(node) >= 0);
            var hasWater = ends.HasWater(NodeOf(node));
            var follows = !hasWater ? 0 : Math.Clamp((ValleyShape.FollowsNone - reach.Bends) / (ValleyShape.FollowsNone - ValleyShape.Follows), 0, 1);
            var stretches = course.Stretches = isArm ? OfAnArm : follows > 0 ? Most : Fewest;
            var places = course.Places.AsSpan(0, stretches + 1);
            Span<double> at = stackalloc double[stretches + 1];
            for (var k = 0; k <= stretches; k++)
            {
                at[k] = k / (double)stretches;
            }

            // A wide river's valley winds with it, a brook's only with its course, and so does a dry one.
            reach.LayCourse(at, places);
            if (follows > 0)
            {
                Span<double3> bent = stackalloc double3[stretches + 1];
                reach.Lay(at, bent);
                for (var k = 0; k <= stretches; k++)
                {
                    var place = places[k] + ((bent[k] - places[k]) * follows);
                    places[k] = place * (1 / place.Length());
                }
            }

            var beside = reach.Swings / of._size * ValleyShape.Swung * (1 - follows) * (ValleyShape.Belt + ((1 - ValleyShape.Belt) * follows));
            var width = RiverShape.WidthOf(reach.Most) / of._size;
            (course.Reach, course.Middle, course.Banks) = (reach, places[stretches / 2], default);
            // An arm is drawn as a side river is on its last way, all along: so a place between the two has the numbers of both, and from afar, where the
            // grid is coarser than an arm is wide, each of them stays whole.
            course.River = isArm ? -1 - ends.Rivers.NumberOf(NodeOf(node), ArmOf(node)) : (2 * ends.Rivers.RiverOf(NodeOf(node))) + (node < 0 ? 1 : 0);
            course.Turns = isArm ? double.NegativeInfinity : ends.Rivers.Joins(NodeOf(node)) ? RiverNetwork.TurnsAt(reach.End) : double.PositiveInfinity;
            course.Into = reach.IsLast ? (float)(ends.Rivers.IntoOf(NodeOf(node)) / of._size) : 0;
            course.IsSpring = !isArm && ends.Rivers.AboveOf(NodeOf(node)) is var above && (above < 0 || !ends.HasWater(above));
            Span<double> lengths = stackalloc double[stretches];
            Span<double> turns = stackalloc double[stretches + 1];
            Measure(of, places, lengths, turns);
            var length = 0.0;
            foreach (var stretch in lengths)
            {
                length += stretch * of._radius;
            }

            course.Size = (length, reach.Swings / of._size);
            var far = 0.0;
            for (var k = 0; k <= stretches; k++)
            {
                far = Math.Max(far, (places[k] - course.Middle).Length());
            }

            Span<double> strays = stackalloc double[stretches];
            reach.StraysAt(strays);
            var most = 0.0;
            course.Strays.AsSpan().Clear();
            for (var k = 0; k < stretches; k++)
            {
                course.Strays[k] = (float)(strays[k] / of._size);
                most = Math.Max(most, course.Strays[k]);
            }

            course.Far = (far * of._radius) + beside + (width / 2) + most + 400;
            Fill(of, course, turns, beside, width, follows, hasWater);
            course.Matters = of.FarthestOf(course);
            return course;
        }

        // How long each stretch is, in metres, and how the way turns at each place, evened out over a few.
        private static void Measure(RiverStretches of, ReadOnlySpan<double3> places, Span<double> lengths, Span<double> turns)
        {
            for (var k = 0; k < lengths.Length; k++)
            {
                lengths[k] = (places[k + 1] - places[k]).Length();
            }

            turns.Clear();
            for (var k = 1; k < lengths.Length; k++)
            {
                turns[k] = double3.Dot(double3.Cross(places[k] - places[k - 1], places[k + 1] - places[k]), places[k])
                    / (lengths[k - 1] * lengths[k]) / ((lengths[k - 1] + lengths[k]) / 2 * of._radius);
            }

            Span<double> before = stackalloc double[turns.Length];
            for (var pass = 0; pass < 3; pass++)
            {
                turns.CopyTo(before);
                for (var k = 1; k < lengths.Length; k++)
                {
                    turns[k] = (before[k - 1] + (2 * before[k]) + before[k + 1]) / 4;
                }
            }
        }

        // A course's rows, eight stretches at a time: number by number it took longer than all the rest of a course.
        private static void Fill(RiverStretches of, Course course, ReadOnlySpan<double> turns, double beside, double width, double follows, bool hasWater)
        {
            var (reach, places, stretches, radius, size) = (course.Reach, course.Places, course.Stretches, of._radius, of._size);
            Span<float> levels = stackalloc float[Room], turn = stackalloc float[Room], off = stackalloc float[Room], steep = stackalloc float[Room], floor = stackalloc float[Room];
            for (var k = 0; k < Room; k++)
            {
                var at = Math.Min(k, stretches);
                (course.Begins[k], course.Begins[Room + k], course.Begins[(2 * Room) + k]) = (places[at].X, places[at].Y, places[at].Z);
                (levels[k], turn[k]) = (k > stretches ? levels[at] : (float)(reach.LevelAt(at / (double)stretches) / size), (float)turns[at]);
            }

            // How far each place lies off the way between the ones beside it.
            off.Clear();
            for (var k = 1; k < stretches; k += Lanes)
            {
                var (x, y, z) = (Off(0, k), Off(1, k), Off(2, k));
                Vector256.Sqrt((x * x) + (y * y) + (z * z)).CopyTo(off[k..]);
            }

            off[stretches..].Clear();
            // The noise goes straight from each knot to the next.
            steep.Clear();
            floor.Clear();
            (steep[0], floor[0]) = NoiseAt(places[0]);
            for (var (from, to) = (0, Knots); from < stretches; (from, to) = (to, to + Knots))
            {
                to = Math.Min(to, stretches);
                var (steepThere, floorThere) = NoiseAt(places[to]);
                var (steepRises, floorRises) = ((steepThere - steep[from]) / (to - from), (floorThere - floor[from]) / (to - from));
                for (var k = from + 1; k <= to; k++)
                {
                    (steep[k], floor[k]) = (steep[from] + (steepRises * (k - from)), floor[from] + (floorRises * (k - from)));
                }
            }

            // By the bends' own size, what bending space stretches of it, and how far the way itself lies off its chord.
            var bank = hasWater ? ValleyShape.BankOf(width) + (reach.Swings / size * (2.2 - (2 * follows))) + 5 - beside : None;
            var (end, half) = ((float)(reach.End * stretches), Vector256.Create((float)(beside + (width / 2))));
            var (one, wide, banks) = (Vector256<float>.One, Vector256.Create((float)width), Vector256.Create((float)(BanksOf(reach) / size)));
            for (var group = 0; group < Groups; group++)
            {
                var k = group * Lanes;
                var number = Vector256.Create(0f, 1, 2, 3, 4, 5, 6, 7) + Vector256.Create((float)k);
                var isThere = Vector256.LessThan(number, Vector256.Create(Math.Min(end, stretches)));
                var (x, y, z) = (Ahead(0, k), Ahead(1, k), Ahead(2, k));
                var square = (x * x) + (y * y) + (z * z);
                var (level, bend) = (Vector256.Create<float>(levels[k..]), Vector256.Create<float>(turn[k..]));
                Put(Way, x);
                Put(Way + 1, y);
                Put(Way + 2, z);
                Put(PerSquare, one / Vector256.ConditionalSelect(isThere, square, one));
                Put(Half, Vector256.ConditionalSelect(isThere, half, Vector256.Create(None)));
                Put(Length, Vector256.ConditionalSelect(isThere, Vector256.Sqrt(square), one));
                Put(Level, level);
                Put(Falls, Vector256.Create<float>(levels[(k + 1)..]) - level);
                Put(Width, wide);
                Put(Banks, banks);
                Put(Turn, bend);
                Put(Turns, Vector256.Create<float>(turn[(k + 1)..]) - bend);
                Put(Beyond, Vector256.Create((float)bank) + Vector256.Create<float>(course.Strays.AsSpan(k)) + (Vector256.Create(2f) * Vector256.Max(Vector256.Create<float>(off[k..]), Vector256.Create<float>(off[(k + 1)..]))));
                Put(Steep, Varied(steep, k, ValleyShape.SteepVaries));
                Put(Floor, Varied(floor, k, ValleyShape.FloorVaries));

                void Put(int row, Vector256<float> values) => values.CopyTo(course.Flat, ((row - Way) * Line) + k);
            }

            (float Steep, float Floor) NoiseAt(double3 place) => (
                (float)GradientNoise.Sample(of._steep, place * (radius / ValleyShape.VaryWay)),
                (float)GradientNoise.Sample(of._floor, place * (radius / ValleyShape.FloorVaryWay)));

            Vector512<double> At(int axis, int k) => Vector512.Create<double>(course.Begins.AsSpan((axis * Room) + k, Lanes));

            Vector256<float> Ahead(int axis, int k) => SpaceBending.Single((At(axis, k + 1) - At(axis, k)) * radius);

            Vector256<float> Off(int axis, int k) => SpaceBending.Single((At(axis, k) - ((At(axis, k - 1) + At(axis, k + 1)) * 0.5)) * radius);

            // RiverField.Vary, in the middle between two places.
            static Vector256<float> Varied(ReadOnlySpan<float> noise, int k, double much)
            {
                var q = (Vector256.Create<float>(noise[k..]) + Vector256.Create<float>(noise[(k + 1)..])) * (float)(0.5 * much);
                q *= Vector256.Create(0.75f) / Vector256.Sqrt(Vector256.Create(0.5625f) + (q * q));
                return (Vector256<float>.One + q) / (Vector256<float>.One - q);
            }
        }

        // A tile's stretches: all that can be among the nearest to some place in it, or whose banks can reach into it. They come by whole groups of
        // eight in a row, of which most matter together.
        private void Make(RiverStretches of, RiverCells? small, Tile tile, int face, int x, int y)
        {
            (tile.Count, tile.Words) = (0, 0);
            var near = NearOf(of, small, face, x, y);
            if (near.Count == 0)
            {
                return;
            }

            if (_near.Length < near.Count)
            {
                (_near, _kept, _measured) = (new (int, Course)[2 * near.Count], new int[2 * near.Count * Groups], new Vector256<float>[2 * near.Count * Groups * Measures]);
            }

            _courses.Hold(2 * near.Count);
            tile.Middle = of.MiddleOf(face, x, y);
            var (count, least) = (0, 1e9f);
            for (var k = 0; k < near.Count; k++)
            {
                // Most of a square's never come near one tile, and laying one takes longer than all else here.
                var (node, middle, within) = near[k];
                if ((middle - tile.Middle).Length() * of._radius > within)
                {
                    continue;
                }

                // From then on by what it really is, not by all it might be.
                var course = Lay(of, small, node, near.Count);
                (middle, within) = (course.Middle, course.Matters + course.Far);
                near[k] = new Near(node, middle, within);
                if ((middle - tile.Middle).Length() * of._radius <= within)
                {
                    least = Math.Min(least, Measure(of, course, tile.Middle, _measured.AsSpan(count * Groups * Measures, Groups * Measures)));
                    _near[count++] = (node, course);
                }
            }

            var around = of.Around;
            var far = Math.Min(Math.Max(0, least) + around, ValleyShape.Reach);
            var reach = Vector256.Create((float)(far + around + ValleyShape.Together + (ValleyShape.TogetherShare * far)));
            var (bank, isThere) = (Vector256.Create((float)around), Vector256.Create(-None / 2));
            var kept = 0;
            for (var k = 0; k < count; k++)
            {
                ReadOnlySpan<float> flat = _near[k].Course.Flat;
                for (var group = 0; group < Groups; group++)
                {
                    var away = _measured[(((k * Groups) + group) * Measures) + 3];
                    var matters = Vector256.LessThan(away, reach)
                        | (Vector256.LessThan(away, isThere) & Vector256.LessThan(away - Row(flat, Beyond, group), bank));
                    if (matters != Vector256<float>.Zero)
                    {
                        _kept[kept++] = (k * Groups) + group;
                    }
                }
            }

            // Both in step, so that one place is good for both.
            (tile.Count, tile.At) = (kept, _whose.Take(kept));
            _rows.TakeAt(tile.At * Rows, kept * Rows);
            var rows = _rows.From(tile.At * Rows, kept * Rows);
            var whose = _whose.From(tile.At, kept);
            for (var k = 0; k < kept; k++)
            {
                var ((node, course), group) = (_near[_kept[k] / Groups], _kept[k] % Groups);
                var to = rows.Slice(k * Rows, Rows);
                _measured.AsSpan(_kept[k] * Measures, Way).CopyTo(to);
                ReadOnlySpan<float> flat = course.Flat;
                for (var row = Way; row < Rows; row++)
                {
                    to[row] = Row(flat, row, group);
                }

                whose[k] = (node, group * Lanes);
            }
        }

        private static Vector256<float> Row(ReadOnlySpan<float> flat, int row, int group) => Vector256.Create(flat.Slice(((row - Way) * Line) + (group * Lanes), Lanes));

        // The reaches that can matter in a tile. A Node of a thousand kilometres has every sample in another square, and most of a square's
        // rivers matter nowhere near that one sample. So after some squares that were asked for once only, no more are laid out until one is
        // asked for twice in a row.
        private List<Near> NearOf(RiverStretches of, RiverCells? small, int face, int x, int y)
        {
            var side = of._tiles / Corners;
            var key = KeyOf(small, ((((long)face * side) + (y / Corners)) * side) + (x / Corners));
            if (_squares.TryGet(key, out var square))
            {
                _askedOnce = 0;
                return square.Near;
            }

            _askedOnce = key == _lastSquare ? 0 : _askedOnce + 1;
            _lastSquare = key;
            var isAlone = _askedOnce > AskedOnce;
            var near = isAlone ? _alone : _squares.Add(key).Near;
            Name(of, small, near, face, x / Corners, y / Corners, isAlone ? (x, y) : null);
            return near;
        }

        // Finds the reaches near a square, or near one tile in it alone.
        private void Name(RiverStretches of, RiverCells? small, List<Near> near, int face, int x, int y, (int X, int Y)? tile)
        {
            near.Clear();
            var side = of._tiles / Corners;
            var here = tile is { } one ? of.MiddleOf(face, one.X, one.Y) : CubeSphere.Direction(face, (x + 0.5) / side, (y + 0.5) / side);

            // From the square's middle to a tile's, from there to what counts in it, and half the widest river.
            var around = (tile is null ? of._side * Corners * 0.8 : 0) + Hills(of.Around) + of._widestHalf;
            TakeFrom(of._large, 0);
            if (small is not null)
            {
                TakeFrom(small, int.MinValue);
            }

            void TakeFrom(RiverCells rivers, int mark)
            {
                const int Cells = Corners / 2;
                _nodes.Clear();
                for (var row = (y * Cells) - Look; row < ((y + 1) * Cells) + Look; row++)
                {
                    for (var column = (x * Cells) - Look; column < ((x + 1) * Cells) + Look; column++)
                    {
                        if (BodyGrid.Number(face, column, row, of._tiles / 2) is >= 0 and var cell)
                        {
                            rivers.AddTo(_nodes, cell);
                        }
                    }
                }

                // By their cells, which are the same for every region that has them, as sums of the same numbers differ by their order.
                rivers.Sort(_nodes);
                foreach (var node in _nodes)
                {
                    Take(node);
                    for (var arm = rivers.Ends.Rivers.ArmsOf(node); arm > 0; arm--)
                    {
                        Take(node | (arm << ArmShift));
                    }
                }

                void Take(int node)
                {
                    // Each of the squares around looks at it.
                    var key = KeyOf(mark < 0 ? rivers : null, node);
                    if (!_balls.TryGet(key, out var ball))
                    {
                        ball = _balls.Add(key);
                        (ball.Middle, ball.Radius) = (ArmOf(node) is >= 0 and var arm ? rivers.Ends.Rivers.Arm(NodeOf(node), arm) : rivers.Ends.Rivers.Reach(node)).Ball;
                        ball.Radius /= of._size;
                    }

                    if ((ball.Middle - here).Length() * of._radius <= ball.Radius + around)
                    {
                        near.Add(new Near(node | mark, ball.Middle, ball.Radius + Hills(of.Around) + of._widestHalf));
                    }
                }
            }
        }

        // For each group of a reach's stretches where it begins, against a place, and how far it is from there.
        private static float Measure(RiverStretches of, Course course, double3 from, Span<Vector256<float>> measured)
        {
            var (radius, nearest) = (Vector512.Create(of._radius), Vector256.Create(1e9f));
            var (fx, fy, fz) = (Vector512.Create(from.X), Vector512.Create(from.Y), Vector512.Create(from.Z));
            ReadOnlySpan<float> flat = course.Flat;
            for (var group = 0; group < Groups; group++)
            {
                ReadOnlySpan<double> begins = course.Begins;
                var x = SpaceBending.Single((Vector512.Create<double>(begins[(group * Lanes)..]) - fx) * radius);
                var y = SpaceBending.Single((Vector512.Create<double>(begins[(Room + (group * Lanes))..]) - fy) * radius);
                var z = SpaceBending.Single((Vector512.Create<double>(begins[((2 * Room) + (group * Lanes))..]) - fz) * radius);
                var to = measured.Slice(group * Measures, Measures);
                (to[0], to[1], to[2]) = (x, y, z);
                var (wx, wy, wz) = (Row(flat, Way, group), Row(flat, Way + 1, group), Row(flat, Way + 2, group));
                var along = Vector256.Min(Vector256<float>.One, Vector256.Max(Vector256<float>.Zero, -((x * wx) + (y * wy) + (z * wz)) * Row(flat, PerSquare, group)));
                (x, y, z) = (x + (wx * along), y + (wy * along), z + (wz * along));
                to[3] = Vector256.Sqrt((x * x) + (y * y) + (z * z)) - Row(flat, Half, group);
                nearest = Vector256.Min(nearest, to[3]);
            }

            var least = nearest[0];
            for (var lane = 1; lane < Lanes; lane++)
            {
                least = Math.Min(least, nearest[lane]);
            }

            return least;
        }

        // For each of a tile's sixteen parts the groups that count at any place in it.
        private void Part(RiverStretches of, Tile tile, int face, int x, int y)
        {
            tile.Words = (tile.Count + 63) / 64;
            if (tile.Parts.Length < Corners * Corners * tile.Words)
            {
                tile.Parts = new ulong[Corners * Corners * tile.Words];
            }

            tile.Parts.AsSpan().Clear();
            var rows = RowsOf(tile);
            var around = (float)(of._side / Corners * 0.8);
            Span<float> near = stackalloc float[tile.Count];
            Span<float> bank = stackalloc float[tile.Count];
            for (var part = 0; part < Corners * Corners; part++)
            {
                var middle = CubeSphere.Direction(face, (x + (((part % Corners) + 0.5) / Corners)) / of._tiles, (y + (((part / Corners) + 0.5) / Corners)) / of._tiles);
                var least = 1e9f;
                for (var k = 0; k < tile.Count; k++)
                {
                    var away = RiverStretches.Distance(rows, k, (middle - tile.Middle) * of._radius, out _);
                    var beyond = away - rows[(k * Rows) + Beyond];
                    (near[k], bank[k]) = (1e9f, 1e9f);
                    for (var lane = 0; lane < Lanes; lane++)
                    {
                        near[k] = Math.Min(near[k], away[lane]);
                        bank[k] = away[lane] > -None / 2 ? bank[k] : Math.Min(bank[k], beyond[lane]);
                    }

                    least = Math.Min(least, near[k]);
                }

                var far = Math.Max(0, least + around);
                var most = least + around + ValleyShape.Together + (ValleyShape.TogetherShare * far) + around;
                for (var k = 0; k < tile.Count; k++)
                {
                    if (near[k] <= most || bank[k] <= around)
                    {
                        tile.Parts[(part * tile.Words) + (k / 64)] |= 1UL << (k % 64);
                    }
                }
            }
        }

        // Eight places of a stretch first: they turn most places in the ground away. Where they show that a piece from one to the next would cut a
        // bend's corner, as where the bending of space has drawn one out, more come between them.
        private void Begin(RiverStretches of, Bend bend, Course course, int stretch)
        {
            var reach = course.Reach;
            (bend.Middle, bend.Beyond, bend.Strays) = (course.Places[stretch], float.NaN, course.Strays[stretch]);
            bend.Half = (float)(RiverShape.WidthOf(reach.Most) / of._size / 2);
            (bend.Bank, bend.WidestHalf) = ((float)ValleyShape.BankOf(2 * bend.Half), bend.Half);
            Span<double> at = stackalloc double[Lanes];
            Span<double3> places = stackalloc double3[Lanes];
            for (var k = 0; k < Lanes; k++)
            {
                at[k] = PlaceOf(course, stretch, k, Lanes - 1);
            }

            reach.Lay(at, places, ref course.Banks);
            var widest = 0.0;
            for (var k = 1; k < Lanes; k++)
            {
                widest = Math.Max(widest, (places[k] - places[k - 1]).Length());
            }

            var between = Math.Max(1, (reach.Steps + (course.Stretches * (Lanes - 1)) - 1) / (course.Stretches * (Lanes - 1)));
            var most = 2 * bend.Half * LongestPiece / of._radius;
            for (var twice = 0; widest > most * between && twice < MostTwice; twice++)
            {
                between *= 2;
            }

            // As many groups as there are bits for them.
            between = Math.Min(between, 64 * Lanes / (Lanes - 1));
            var steps = between * (Lanes - 1);
            places.CopyTo(bend.Places);

            (bend.Steps, bend.Widest, bend.Laid, bend.Farthest) = (steps, widest, 0, 0);
            (bend.Count, bend.Banks, bend.Deep) = ((steps + Lanes - 1) / Lanes, (float)(BanksOf(reach) / of._size), (float)(1.5 * RiverShape.DepthOf(reach.Most) / of._size));
            (bend.River, bend.Into) = (course.River, course.Into);
            bend.Turns = ((course.Turns * course.Stretches) - stretch) * steps;
            bend.Course = (course.Stretches * steps / course.Size.Metres, course.Size.Swings);
            bend.IsFirst = course.IsSpring && stretch == 0;
            bend.Last = reach.IsLast && at[Lanes - 1] >= reach.End ? Math.Min(steps, (int)Math.Ceiling(((reach.End * course.Stretches) - stretch) * steps)) - 1 : -1;
            bend.At = _pieces.Take(bend.Count * PieceRows);
        }

        // Between two of the eight none was found farther off than 1.7 of the widest gap.
        private static ulong NearIn(RiverStretches of, Bend bend, double3 direction)
        {
            var (between, near) = (bend.Steps / (Lanes - 1), 0ul);
            var most = ((bend.Bank + bend.Half + bend.Strays) / of._radius) + (2.5 * bend.Widest);
            for (var k = 0; k < Lanes; k++)
            {
                var off = bend.Places[k] - direction;
                if (double3.Dot(off, off) <= most * most)
                {
                    // The pieces from the one of the eight before it to the one after it.
                    var (first, last) = (Math.Max(0, (k - 1) * between) / Lanes, (Math.Min(bend.Steps, (k + 1) * between) - 1) / Lanes);
                    near |= (2ul << last) - (1ul << first);
                }
            }

            return near;
        }

        // Eight pieces, and as many of their places as aren't there yet.
        private void LayPieces(RiverStretches of, Bend bend, Course course, int stretch, int group)
        {
            var (reach, steps, between, size) = (course.Reach, bend.Steps, bend.Steps / (Lanes - 1), of._size);
            var (first, last) = (group * Lanes, Math.Min((group + 1) * Lanes, steps));
            Span<double3> places = stackalloc double3[Lanes + 1], others = stackalloc double3[Lanes + 1];
            Span<double> open = stackalloc double[Lanes + 1];
            Span<int> which = stackalloc int[Lanes + 1];
            var count = 0;
            for (var k = first; k <= last; k++)
            {
                if (k % between == 0)
                {
                    places[k - first] = bend.Places[k / between];
                    continue;
                }

                (which[count], open[count]) = (k - first, PlaceOf(course, stretch, k, steps));
                count++;
            }

            reach.Lay(open[..count], others, ref course.Banks);
            for (var k = 0; k < count; k++)
            {
                places[which[k]] = others[k];
            }

            for (var k = first; k <= last; k++)
            {
                bend.Farthest = Math.Max(bend.Farthest, Distance(places[k - first], course.Places[stretch], course.Places[stretch + 1]));
            }

            var pieces = MemoryMarshal.Cast<Vector256<float>, float>(_pieces.From(bend.At + (group * PieceRows), PieceRows));
            pieces.Clear();
            var from = reach.LevelAt(PlaceOf(course, stretch, first, steps)) / size;
            Span<double> all = stackalloc double[Lanes + 1], swells = stackalloc double[Lanes + 1];
            for (var k = 0; k <= Lanes; k++)
            {
                all[k] = PlaceOf(course, stretch, Math.Min(first + k, steps), steps);
            }

            reach.Swell(all, swells, ref course.Banks);
            var half = HalfAt(reach, all[0]) / size * swells[0];
            var kept = 1 / (swells[0] * swells[0]);
            for (var k = first; k < first + Lanes; k++)
            {
                var slot = k - first;
                if (k >= steps || PlaceOf(course, stretch, k, steps) >= reach.End)
                {
                    pieces[slot] = 1e7f;
                    continue;
                }

                var to = reach.LevelAt(PlaceOf(course, stretch, k + 1, steps)) / size;
                var halfTo = HalfAt(reach, all[slot + 1]) / size * swells[slot + 1];
                var keptTo = 1 / (swells[slot + 1] * swells[slot + 1]);
                var begin = (places[slot] - bend.Middle) * of._radius;
                var way = (places[slot + 1] - places[slot]) * of._radius;
                var square = double3.Dot(way, way);
                ReadOnlySpan<double> values =
                [
                    begin.X, begin.Y, begin.Z, way.X, way.Y, way.Z, 1 / Math.Max(1e-9, square), from, to - from, Math.Sqrt(square), half, halfTo - half, kept, keptTo - kept,
                ];
                for (var row = 0; row < values.Length; row++)
                {
                    pieces[slot + (row * Lanes)] = (float)values[row];
                }

                bend.WidestHalf = Math.Max(bend.WidestHalf, Math.Max(half, halfTo));
                (from, half, kept) = (to, halfTo, keptTo);
            }

            bend.Laid |= 1ul << group;
        }

        private void Finish(RiverStretches of, Bend bend, Course course, int stretch)
        {
            for (var group = 0; group < bend.Count; group++)
            {
                if ((bend.Laid & (1ul << group)) == 0)
                {
                    LayPieces(of, bend, course, stretch, group);
                }
            }

            bend.Beyond = (float)((bend.Farthest * of._radius) - (course.Flat[((Half - Way) * Line) + stretch] - bend.WidestHalf)) + 1;
        }

        private static double PlaceOf(Course course, int stretch, int step, int steps) => Math.Min(course.Reach.End, (stretch + (step / (double)steps)) / course.Stretches);

        private static double HalfAt(in RiverReach reach, double t) => RiverShape.WidthOf(reach.DischargeAt(t)) / 2;

        private static double BanksOf(in RiverReach reach) => RiverShape.BanksOf(RiverShape.DepthOf(reach.Most));

        private static double Distance(double3 place, double3 from, double3 to) => RiverStretches.Distance(place, from, to);

    }

    /// <summary>How far eight stretches are from a place, by their <see cref="Half"/>, and how far along each the nearest place is.</summary>
    /// <param name="all">A tile's groups (<see cref="Desk.RowsOf"/>).</param>
    /// <param name="group">Which eight.</param>
    /// <param name="place">Metres from the tile's middle.</param>
    /// <param name="along">0 to 1.</param>
    [HotPath]
    internal static Vector256<float> Distance(ReadOnlySpan<Vector256<float>> all, int group, double3 place, out Vector256<float> along)
    {
        var rows = all.Slice(group * Rows, Rows);
        var (x, y, z) = (Vector256.Create((float)place.X) - rows[From], Vector256.Create((float)place.Y) - rows[From + 1], Vector256.Create((float)place.Z) - rows[From + 2]);
        along = Vector256.Min(Vector256<float>.One, Vector256.Max(Vector256<float>.Zero, ((x * rows[Way]) + (y * rows[Way + 1]) + (z * rows[Way + 2])) * rows[PerSquare]));
        (x, y, z) = (x - (rows[Way] * along), y - (rows[Way + 1] * along), z - (rows[Way + 2] * along));
        return Vector256.Sqrt((x * x) + (y * y) + (z * z)) - rows[Half];
    }
}
