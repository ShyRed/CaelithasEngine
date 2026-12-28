using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Which stretches of a network's rivers can matter to a place, for <see cref="RiverField"/>.</summary>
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
    /// <summary>Straight stretches a reach is taken as.</summary>
    public const int Stretches = 36;

    /// <summary>Vectors a group of eight stretches has in <see cref="Tile.Rows"/>.</summary>
    public const int Rows = 18;

    /// <summary>Vectors a group of eight pieces has in <see cref="Bend.Pieces"/>.</summary>
    public const int PieceRows = 10;

    /// <summary>In <see cref="Rows"/>: where it begins, against the tile's middle; how it goes on; 1 / its length squared; what is river
    /// beside it, for the ground around; its length.</summary>
    public const int From = 0, Way = 3, PerSquare = 6, Half = 7, Length = 8;

    /// <summary>In <see cref="Rows"/>: the water's level at its beginning and how it changes; the river's width; its banks' height; how it
    /// turns at its beginning and how that changes; how far its bends may lie beyond <see cref="Half"/>; how steep and how wide its valley
    /// is.</summary>
    public const int Level = 9, Falls = 10, Width = 11, Banks = 12, Turn = 13, Turns = 14, Beyond = 15, Steep = 16, Floor = 17;

    // Squares in a row asked for once only, from which on one is taken to be so too.
    private const int AskedOnce = 6;

    private const int Lanes = 8;
    private const int Groups = (Stretches + Lanes - 1) / Lanes;
    private const int Line = Groups * Lanes;
    private const int Corners = 4;

    // Fine cells around a square in which rivers are looked for: a valley reaches one, and a reach begins up to three and a half from where it
    // comes nearest.
    private const int Look = 5;

    // How far a straight piece's middle may lie off a river's way, against half the river's width, and how many pieces may lie between two of
    // the eight places a stretch is laid out with first.
    private const double OffWay = 0.15;
    private const int MostBetween = 4;

    // Where there is none, so that it never is the nearest.
    private const float None = -1e6f;

    private readonly RiverEnds _ends;
    private readonly double _radius;
    private readonly double _size;
    private readonly int _tiles;
    private readonly double _side;
    private readonly NoiseKey _steep;
    private readonly NoiseKey _floor;
    private readonly Func<int, int> _nodeIn;

    // Nodes a river goes on from that aren't their cell's first, by cell: some dozens on a body.
    private readonly Dictionary<int, List<int>> _others = [];

    // The bodies a thread may turn between without laying everything out again: those in one picture, and one to go to.
    private const int Desks = 3;

    [ThreadStatic]
    private static Desk?[]? _desks;

    private static long _made;

    private readonly long _number = Interlocked.Increment(ref _made);

    /// <param name="ends">The rivers, with all their ends found.</param>
    /// <param name="nodeIn">Which of their nodes lies in a fine cell of the body; −1 for none.</param>
    /// <param name="radius">The body's radius, in metres.</param>
    /// <param name="size">How large its cells are against Earth's, 1 at most: all is worked out in metres of Earth's size.</param>
    /// <param name="fineSize">Fine cells along a face.</param>
    /// <param name="seed">What its valleys vary by.</param>
    public RiverStretches(RiverEnds ends, Func<int, int> nodeIn, double radius, double size, int fineSize, Seed seed)
    {
        (_ends, _nodeIn, _radius, _size, _tiles) = (ends, nodeIn, radius / size, size, 2 * fineSize);
        _side = _radius * Math.PI / 2 / _tiles;
        for (var node = 0; node < ends.Rivers.Nodes; node++)
        {
            var cell = ends.Rivers.CellOf(node);
            if (ends.Rivers.DownOf(node) >= 0 && nodeIn(cell) != node)
            {
                if (!_others.TryGetValue(cell, out var others))
                {
                    _others.Add(cell, others = []);
                }

                others.Add(node);
            }
        }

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
        for (var k = 0; k < Stretches; k++)
        {
            if (course.Flat[((Half - Way) * Line) + k] is > None and var half)
            {
                far = Math.Max(far, half + Math.Max(Hills(Around), ValleyShape.Bank + Around + course.Flat[((Beyond - Way) * Line) + k]));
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

        /// <summary>By group <see cref="RiverStretches.Rows"/> vectors.</summary>
        public Vector256<float>[] Rows { get; set; } = [];

        /// <summary>By group the reach, and which of its stretches is the group's first.</summary>
        public (int Node, int First)[] Whose { get; set; } = [];

        /// <summary>For each of its sixteen parts which groups count there, by bits; <see cref="Words"/> 0 while not made.</summary>
        public ulong[] Parts { get; set; } = [];

        /// <summary>Words of <see cref="Parts"/> a part has.</summary>
        public int Words { get; set; }
    }

    /// <summary>The reaches that can matter in a square of two by two fine cells, by node.</summary>
    internal sealed class Square
    {
        public List<int> Near { get; } = [];
    }

    /// <summary>A stretch with its bends, in pieces.</summary>
    internal sealed class Bend
    {
        public double3 Middle { get; set; }

        public float Half { get; set; }

        public float Banks { get; set; }

        public float Deep { get; set; }

        /// <summary>By group of eight <see cref="PieceRows"/> vectors: where a piece begins, its way, 1 / its length squared, the level there
        /// and its change, its length.</summary>
        public Vector256<float>[] Pieces { get; set; } = [];

        public int Count { get; set; }

        /// <summary>How far the bends lie beyond the stretch's own half width at most; not a number while only eight places are laid
        /// out.</summary>
        public float Beyond { get; set; }

        public double3[] Places { get; set; } = [];

        public int Steps { get; set; }

        public double Widest { get; set; }
    }

    /// <summary>A reach without its bends.</summary>
    internal sealed class Course
    {
        public RiverReach Reach { get; set; }

        public double3 Middle { get; set; }

        /// <summary>No place of it is farther from <see cref="Middle"/>.</summary>
        public double Far { get; set; }

        /// <summary>It matters in no tile whose middle is farther from its nearest stretch.</summary>
        public double Matters { get; set; }

        /// <summary>Where its stretches begin: eight x, eight y and eight z for each group of them.</summary>
        public double[] Begins { get; } = new double[3 * Line];

        public double3[] Places { get; } = new double3[Stretches + 1];

        /// <summary>The rows of <see cref="Tile.Rows"/> from <see cref="Way"/> on, each <see cref="Line"/> numbers.</summary>
        public float[] Flat { get; } = new float[(Rows - Way) * Line];
    }

    /// <summary>Laid out things in a ring: the oldest makes room for the next.</summary>
    private sealed class Ring<T>(int most)
        where T : class, new()
    {
        private readonly Dictionary<long, int> _at = [];
        private T[] _all = new T[most];
        private long[] _keys = NoKeys(most);
        private int _next;

        /// <param name="key">What was laid out.</param>
        /// <param name="found">It.</param>
        /// <param name="others">So many more may be added while it is in use: one that would make room for them counts as gone.</param>
        public bool TryGet(long key, out T found, int others = 0)
        {
            found = null!;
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

            var thing = _all[_next] ??= new T();
            (_keys[_next], _at[key]) = (key, _next);
            _next = (_next + 1) % _all.Length;
            return thing;
        }

        /// <summary>Makes sure so many can be there at once.</summary>
        public void Hold(int count)
        {
            if (count > _all.Length)
            {
                (_all, _keys, _next) = (new T[2 * count], NoKeys(2 * count), 0);
                _at.Clear();
            }
        }

        private static long[] NoKeys(int count)
        {
            var keys = new long[count];
            Array.Fill(keys, -1);
            return keys;
        }
    }

    /// <summary>What one thread has laid out of late: about a megabyte.</summary>
    internal sealed class Desk
    {
        private const int Measures = 4;

        private readonly Ring<Course> _courses = new(192);
        private readonly Ring<Bend> _bends = new(384);

        // An 80 km Node has 18 tiles in a row and goes through each row four times.
        private readonly Ring<Tile> _made = new(64);
        private readonly Ring<Square> _squares = new(16);
        private readonly List<int> _alone = [];
        private long _lastSquare = -1;
        private int _askedOnce;

        // The reaches near a tile, and for each group of their stretches where it begins, against the tile's middle, and how far it is from there.
        private (int Node, Course Course)[] _near = new (int, Course)[64];
        private Vector256<float>[] _measured = new Vector256<float>[64 * Groups * Measures];

        /// <summary>The number of the rivers it holds something of. Not they themselves: a thread would keep a body that is long gone.</summary>
        public long Of { get; set; }

        /// <summary>Forgets what was laid out, as if nothing had been asked for yet: to measure that.</summary>
        public void Forget()
        {
            _courses.Clear();
            _bends.Clear();
            _made.Clear();
            _squares.Clear();
            (_lastSquare, _askedOnce) = (-1, 0);
        }

        public bool IsSparse { get; set; }

        /// <summary>By group of the tile asked for last: how far its stretches are, and how far along each the nearest place is.</summary>
        public Vector256<float>[] Away { get; private set; } = new Vector256<float>[64];

        public Vector256<float>[] Along { get; private set; } = new Vector256<float>[64];

        /// <summary>The groups that count at the place asked for last.</summary>
        public int[] Which { get; private set; } = new int[64];

        /// <summary>The tile a place lies in, and in <see cref="Which"/> the groups that count there.</summary>
        /// <returns>Null where no river is near.</returns>
        [HotPath]
        public Tile? At(RiverStretches of, double3 direction, out int count)
        {
            count = 0;
            var tiles = of._tiles;
            var face = CubeSphere.FaceOf(direction, out var s, out var t);
            var (column, row) = (Math.Clamp((int)(s * tiles * Corners), 0, (tiles * Corners) - 1), Math.Clamp((int)(t * tiles * Corners), 0, (tiles * Corners) - 1));
            var (x, y) = (column / Corners, row / Corners);
            var number = (((face * (long)tiles) + y) * tiles) + x;
            if (!_made.TryGet(number, out var tile))
            {
                Make(of, tile = _made.Add(number), face, x, y);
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

        private void Grow(int count) => (Away, Along, Which) = (new Vector256<float>[count], new Vector256<float>[count], new int[count]);

        /// <summary>A stretch's bends, as far as they are needed to say whether one can be near a place.</summary>
        /// <param name="of">The rivers this desk was opened for.</param>
        /// <param name="whose">The stretch.</param>
        /// <param name="direction">The place.</param>
        /// <param name="away">How far that is from the stretch, by its <see cref="Half"/>.</param>
        /// <returns>Null when none is within <see cref="ValleyShape.Bank"/>.</returns>
        [HotPath]
        public Bend? BendAt(RiverStretches of, (int Node, int Stretch) whose, double3 direction, float away)
        {
            var key = ((long)whose.Node * Stretches) + whose.Stretch;
            if (!_bends.TryGet(key, out var bend))
            {
                Begin(of, bend = _bends.Add(key), Lay(of, whose.Node), whose.Stretch);
            }

            if (float.IsNaN(bend.Beyond))
            {
                if (!CanBeNear(of, bend, direction))
                {
                    return null;
                }

                Finish(of, bend, Lay(of, whose.Node), whose.Stretch);
            }

            return away <= ValleyShape.Bank + bend.Beyond ? bend : null;
        }

        /// <summary>A reach without its bends.</summary>
        /// <param name="of">The rivers this desk was opened for.</param>
        /// <param name="node">Where it begins.</param>
        /// <param name="others">How many more are laid out while it is in use.</param>
        [HotPath]
        public Course Lay(RiverStretches of, int node, int others = 0)
        {
            if (_courses.TryGet(node, out var course, others))
            {
                return course;
            }

            course = _courses.Add(node);
            var reach = of._ends.Reach(node);
            var places = course.Places;
            Span<double> at = stackalloc double[Stretches + 1];
            for (var k = 0; k <= Stretches; k++)
            {
                at[k] = k / (double)Stretches;
            }

            // A wide river's valley winds with it, a brook's only with its course.
            var beside = reach.LayCourse(at, places) / of._size;
            var follows = Math.Clamp((ValleyShape.FollowsNone - reach.Bends) / (ValleyShape.FollowsNone - ValleyShape.Follows), 0, 1);
            if (follows > 0)
            {
                Span<double3> bent = stackalloc double3[Stretches + 1];
                reach.Lay(at, bent);
                for (var k = 0; k <= Stretches; k++)
                {
                    var place = places[k] + ((bent[k] - places[k]) * follows);
                    places[k] = place * (1 / place.Length());
                }
            }

            beside *= (1 - follows) * (ValleyShape.Belt + ((1 - ValleyShape.Belt) * follows));
            var width = RiverShape.WidthOf(reach.DischargeAt(1)) / of._size;
            (course.Reach, course.Middle) = (reach, places[Stretches / 2]);
            Span<double> lengths = stackalloc double[Stretches];
            Span<double> turns = stackalloc double[Stretches + 1];
            Measure(of, places, lengths, turns);

            var far = 0.0;
            for (var k = 0; k <= Stretches; k++)
            {
                far = Math.Max(far, (places[k] - course.Middle).Length());
            }

            course.Far = (far * of._radius) + beside + (width / 2) + 400;
            Fill(of, course, lengths, turns, beside, width, follows);
            course.Matters = of.FarthestOf(course);
            for (var k = 0; k < Line; k++)
            {
                var (place, slot) = (places[Math.Min(k, Stretches)], (k / Lanes * 3 * Lanes) + (k % Lanes));
                (course.Begins[slot], course.Begins[slot + Lanes], course.Begins[slot + (2 * Lanes)]) = (place.X, place.Y, place.Z);
            }

            return course;
        }

        // How long each stretch is, in metres, and how the way turns at each place, evened out over a few.
        private static void Measure(RiverStretches of, double3[] places, Span<double> lengths, Span<double> turns)
        {
            for (var k = 0; k < Stretches; k++)
            {
                lengths[k] = (places[k + 1] - places[k]).Length();
            }

            turns.Clear();
            for (var k = 1; k < Stretches; k++)
            {
                turns[k] = double3.Dot(double3.Cross(places[k] - places[k - 1], places[k + 1] - places[k]), places[k])
                    / (lengths[k - 1] * lengths[k]) / ((lengths[k - 1] + lengths[k]) / 2 * of._radius);
            }

            Span<double> before = stackalloc double[Stretches + 1];
            for (var pass = 0; pass < 3; pass++)
            {
                turns.CopyTo(before);
                for (var k = 1; k < Stretches; k++)
                {
                    turns[k] = (before[k - 1] + (2 * before[k]) + before[k + 1]) / 4;
                }
            }
        }

        private static void Fill(RiverStretches of, Course course, ReadOnlySpan<double> lengths, ReadOnlySpan<double> turns, double beside, double width, double follows)
        {
            var (reach, places, radius, size) = (course.Reach, course.Places, of._radius, of._size);
            var banks = BanksOf(reach) / size;
            var swings = reach.Swings / size;
            var from = reach.LevelAt(0) / size;
            course.Flat.AsSpan().Clear();
            for (var k = 0; k < Stretches; k++)
            {
                var to = reach.LevelAt((k + 1) / (double)Stretches) / size;
                var way = (places[k + 1] - places[k]) * radius;
                var length = lengths[k] * radius;
                var isThere = k < reach.End * Stretches;
                Put(Way, way.X);
                Put(Way + 1, way.Y);
                Put(Way + 2, way.Z);
                Put(PerSquare, 1 / (length * length));
                Put(Half, isThere ? beside + (width / 2) : None);
                Put(Length, isThere ? length : 1);
                Put(Level, from);
                Put(Falls, to - from);
                Put(Width, width);
                Put(Banks, banks);
                Put(Turn, turns[k]);
                Put(Turns, turns[k + 1] - turns[k]);

                // By the bends' own size, what bending space stretches of it, and how far the way itself lies off its chord.
                var before = k == 0 ? 0 : (places[k] - ((places[k - 1] + places[k + 1]) * 0.5)).Length();
                var after = k == Stretches - 1 ? 0 : (places[k + 1] - ((places[k] + places[k + 2]) * 0.5)).Length();
                Put(Beyond, (swings * (2.2 - (2 * follows))) + 5 - beside + (2 * radius * Math.Max(before, after)));

                var middle = (places[k] + places[k + 1]) * (0.5 * radius);
                Put(Steep, Vary(GradientNoise.Sample(of._steep, middle * (1 / ValleyShape.VaryWay)), ValleyShape.SteepVaries));
                Put(Floor, Vary(GradientNoise.Sample(of._floor, middle * (1 / ValleyShape.FloorVaryWay)), ValleyShape.FloorVaries));
                from = to;

                void Put(int row, double value) => course.Flat[((row - Way) * Line) + k] = (float)value;
            }

            course.Flat.AsSpan(((Half - Way) * Line) + Stretches, Line - Stretches).Fill(None);
            course.Flat.AsSpan(((Length - Way) * Line) + Stretches, Line - Stretches).Fill(1);
        }

        // A tile's stretches: all that can be among the nearest to some place in it, or whose banks can reach into it. They come by whole groups of
        // eight in a row, of which most matter together.
        private void Make(RiverStretches of, Tile tile, int face, int x, int y)
        {
            (tile.Count, tile.Words) = (0, 0);
            var near = NearOf(of, face, x, y);
            if (near.Count == 0)
            {
                return;
            }

            if (_near.Length < near.Count)
            {
                (_near, _measured) = (new (int, Course)[2 * near.Count], new Vector256<float>[2 * near.Count * Groups * Measures]);
            }

            _courses.Hold(2 * near.Count);
            tile.Middle = of.MiddleOf(face, x, y);
            var (count, least) = (0, 1e9f);
            foreach (var node in near)
            {
                var course = Lay(of, node, near.Count);
                if ((course.Middle - tile.Middle).Length() * of._radius <= course.Matters + course.Far)
                {
                    least = Math.Min(least, Measure(of, course, tile.Middle, _measured.AsSpan(count * Groups * Measures, Groups * Measures)));
                    _near[count++] = (node, course);
                }
            }

            var around = of.Around;
            var far = Math.Min(Math.Max(0, least) + around, ValleyShape.Reach);
            var reach = Vector256.Create((float)(far + around + ValleyShape.Together + (ValleyShape.TogetherShare * far)));
            var (bank, isThere) = (Vector256.Create((float)(ValleyShape.Bank + around)), Vector256.Create(-None / 2));
            for (var k = 0; k < count; k++)
            {
                ReadOnlySpan<float> flat = _near[k].Course.Flat;
                for (var group = 0; group < Groups; group++)
                {
                    var measured = _measured.AsSpan(((k * Groups) + group) * Measures, Measures);
                    var away = measured[3];
                    var matters = Vector256.LessThan(away, reach)
                        | (Vector256.LessThan(away, isThere) & Vector256.LessThan(away - Row(flat, Beyond, group), bank));
                    if (matters == Vector256<float>.Zero)
                    {
                        continue;
                    }

                    if (tile.Whose.Length == tile.Count)
                    {
                        var (rows, whose, most) = (tile.Rows, tile.Whose, Math.Max(8, 2 * tile.Count));
                        Array.Resize(ref rows, most * Rows);
                        Array.Resize(ref whose, most);
                        (tile.Rows, tile.Whose) = (rows, whose);
                    }

                    var to = tile.Rows.AsSpan(tile.Count * Rows, Rows);
                    measured[..Way].CopyTo(to);
                    for (var row = Way; row < Rows; row++)
                    {
                        to[row] = Row(flat, row, group);
                    }

                    tile.Whose[tile.Count++] = (_near[k].Node, group * Lanes);
                }
            }
        }

        private static Vector256<float> Row(ReadOnlySpan<float> flat, int row, int group) => Vector256.Create(flat.Slice(((row - Way) * Line) + (group * Lanes), Lanes));

        // The reaches that can matter in a tile. A Node of a thousand kilometres has every sample in another square, and most of a square's
        // rivers matter nowhere near that one sample. So after some squares that were asked for once only, no more are laid out until one is
        // asked for twice in a row.
        private List<int> NearOf(RiverStretches of, int face, int x, int y)
        {
            var side = of._tiles / Corners;
            var key = (((face * (long)side) + (y / Corners)) * side) + (x / Corners);
            if (_squares.TryGet(key, out var square))
            {
                _askedOnce = 0;
                return square.Near;
            }

            _askedOnce = key == _lastSquare ? 0 : _askedOnce + 1;
            _lastSquare = key;
            var isAlone = _askedOnce > AskedOnce;
            var near = isAlone ? _alone : _squares.Add(key).Near;
            Name(of, near, face, x / Corners, y / Corners, isAlone ? (x, y) : null);
            return near;
        }

        // Finds the reaches near a square, or near one tile in it alone.
        private static void Name(RiverStretches of, List<int> near, int face, int x, int y, (int X, int Y)? tile)
        {
            near.Clear();
            var side = of._tiles / Corners;
            const int Cells = Corners / 2;
            var here = tile is { } one ? of.MiddleOf(face, one.X, one.Y) : CubeSphere.Direction(face, (x + 0.5) / side, (y + 0.5) / side);

            // From the square's middle to a tile's, from there to what counts in it, and half the widest river.
            var around = (tile is null ? of._side * Corners * 0.8 : 0) + Hills(of.Around) + 2_000;
            for (var row = (y * Cells) - Look; row < ((y + 1) * Cells) + Look; row++)
            {
                for (var column = (x * Cells) - Look; column < ((x + 1) * Cells) + Look; column++)
                {
                    var cell = BodyGrid.Number(face, column, row, of._tiles / 2);
                    if (cell < 0)
                    {
                        continue;
                    }

                    Take(of._nodeIn(cell));
                    if (of._others.Count > 0 && of._others.TryGetValue(cell, out var others))
                    {
                        foreach (var other in others)
                        {
                            Take(other);
                        }
                    }
                }
            }

            near.Sort();

            bool CanReach(int node)
            {
                var (middle, radius) = of._ends.Rivers.Reach(node).Ball;
                return (middle - here).Length() * of._radius <= (radius / of._size) + around;
            }

            void Take(int node)
            {
                if (node < 0 || of._ends.Rivers.DownOf(node) < 0 || !CanReach(node))
                {
                    return;
                }

                near.Add(node);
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
                var begins = course.Begins.AsSpan(group * 3 * Lanes, 3 * Lanes);
                var x = SpaceBending.Single((Vector512.Create<double>(begins) - fx) * radius);
                var y = SpaceBending.Single((Vector512.Create<double>(begins[Lanes..]) - fy) * radius);
                var z = SpaceBending.Single((Vector512.Create<double>(begins[(2 * Lanes)..]) - fz) * radius);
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
        private static void Part(RiverStretches of, Tile tile, int face, int x, int y)
        {
            tile.Words = (tile.Count + 63) / 64;
            if (tile.Parts.Length < Corners * Corners * tile.Words)
            {
                tile.Parts = new ulong[Corners * Corners * tile.Words];
            }

            tile.Parts.AsSpan().Clear();
            var around = (float)(of._side / Corners * 0.8);
            Span<float> near = stackalloc float[tile.Count];
            Span<float> bank = stackalloc float[tile.Count];
            for (var part = 0; part < Corners * Corners; part++)
            {
                var middle = CubeSphere.Direction(face, (x + (((part % Corners) + 0.5) / Corners)) / of._tiles, (y + (((part / Corners) + 0.5) / Corners)) / of._tiles);
                var least = 1e9f;
                for (var k = 0; k < tile.Count; k++)
                {
                    var away = Distance(tile, k, (middle - tile.Middle) * of._radius, out _);
                    var beyond = away - tile.Rows[(k * Rows) + Beyond];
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
                    if (near[k] <= most || bank[k] <= ValleyShape.Bank + around)
                    {
                        tile.Parts[(part * tile.Words) + (k / 64)] |= 1UL << (k % 64);
                    }
                }
            }
        }

        // Eight places of a stretch first: they turn most places in the ground away. Where they show that a piece from one to the next would cut a
        // bend's corner, as where the bending of space has drawn one out, more come between them.
        private static void Begin(RiverStretches of, Bend bend, Course course, int stretch)
        {
            var reach = course.Reach;
            (bend.Middle, bend.Beyond) = (course.Places[stretch], float.NaN);
            bend.Half = (float)(RiverShape.WidthOf(reach.DischargeAt(1)) / of._size / 2);
            Span<double> at = stackalloc double[Lanes];
            Span<double3> places = stackalloc double3[Lanes];
            for (var k = 0; k < Lanes; k++)
            {
                at[k] = PlaceOf(reach, stretch, k, Lanes - 1);
            }

            reach.Lay(at, places);
            var (widest, off) = (0.0, 0.0);
            for (var k = 1; k < Lanes; k++)
            {
                widest = Math.Max(widest, (places[k] - places[k - 1]).Length());
                off = Math.Max(off, k == Lanes - 1 ? 0 : (places[k] - ((places[k - 1] + places[k + 1]) * 0.5)).Length() / 4);
            }

            // Twice as many leave a quarter of what a piece's middle lies off the way.
            var between = Math.Max(1, (reach.Steps + (Stretches * (Lanes - 1)) - 1) / (Stretches * (Lanes - 1)));
            for (off /= between * between; off * of._radius > OffWay * bend.Half && between < MostBetween; off /= 4)
            {
                between *= 2;
            }

            var steps = between * (Lanes - 1);
            if (bend.Places.Length < steps + 1)
            {
                bend.Places = new double3[steps + 8];
            }

            for (var k = 0; k < Lanes; k++)
            {
                bend.Places[k * between] = places[k];
            }

            (bend.Steps, bend.Widest) = (steps, widest);
        }

        // Between two of the eight none was found farther off than 1.7 of the widest gap.
        private static bool CanBeNear(RiverStretches of, Bend bend, double3 direction)
        {
            var least = double.MaxValue;
            for (var k = 0; k < Lanes; k++)
            {
                var off = bend.Places[k * (bend.Steps / (Lanes - 1))] - direction;
                least = Math.Min(least, double3.Dot(off, off));
            }

            var most = ((ValleyShape.Bank + bend.Half) / of._radius) + (2.5 * bend.Widest);
            return least <= most * most;
        }

        private static void Finish(RiverStretches of, Bend bend, Course course, int stretch)
        {
            var (reach, places, steps, size) = (course.Reach, bend.Places, bend.Steps, of._size);
            Span<double> at = stackalloc double[steps + 1];
            Span<double> open = stackalloc double[steps + 1];
            Span<int> which = stackalloc int[steps + 1];
            var count = 0;
            var between = steps / (Lanes - 1);
            for (var k = 0; k <= steps; k++)
            {
                at[k] = PlaceOf(reach, stretch, k, steps);
                if (k % between != 0)
                {
                    (which[count], open[count]) = (k, at[k]);
                    count++;
                }
            }

            if (count > 0)
            {
                Span<double3> others = stackalloc double3[count];
                reach.Lay(open[..count], others);
                for (var k = 0; k < count; k++)
                {
                    places[which[k]] = others[k];
                }
            }

            bend.Count = (steps + Lanes - 1) / Lanes;
            if (bend.Pieces.Length < bend.Count * PieceRows)
            {
                bend.Pieces = new Vector256<float>[bend.Count * PieceRows];
            }

            var depth = RiverShape.DepthOf(reach.DischargeAt(1)) / size;
            (bend.Banks, bend.Deep) = ((float)(BanksOf(reach) / size), (float)(1.5 * depth));
            var pieces = MemoryMarshal.Cast<Vector256<float>, float>(bend.Pieces.AsSpan(0, bend.Count * PieceRows));
            pieces.Clear();
            var from = reach.LevelAt(at[0]) / size;
            var beyond = 0.0;
            for (var k = 0; k < bend.Count * Lanes; k++)
            {
                var slot = (k / Lanes * PieceRows * Lanes) + (k % Lanes);
                if (k >= steps || at[k] >= reach.End)
                {
                    pieces[slot] = 1e7f;
                    continue;
                }

                var to = reach.LevelAt(at[k + 1]) / size;
                var begin = (places[k] - bend.Middle) * of._radius;
                var way = (places[k + 1] - places[k]) * of._radius;
                var square = double3.Dot(way, way);
                ReadOnlySpan<double> values =
                [
                    begin.X, begin.Y, begin.Z, way.X, way.Y, way.Z, 1 / Math.Max(1e-9, square), from, to - from, Math.Sqrt(square),
                ];
                for (var row = 0; row < values.Length; row++)
                {
                    pieces[slot + (row * Lanes)] = (float)values[row];
                }

                beyond = Math.Max(beyond, Math.Max(
                    Distance(places[k], course.Places[stretch], course.Places[stretch + 1]),
                    Distance(places[k + 1], course.Places[stretch], course.Places[stretch + 1])));
                from = to;
            }

            bend.Beyond = (float)((beyond * of._radius) - (course.Flat[((Half - Way) * Line) + stretch] - bend.Half)) + 1;
        }

        private static double PlaceOf(in RiverReach reach, int stretch, int step, int steps) => Math.Min(reach.End, (stretch + (step / (double)steps)) / Stretches);

        private static double BanksOf(in RiverReach reach) => 0.4 + (0.25 * RiverShape.DepthOf(reach.DischargeAt(1)));

        // From some 1/7 to 7, about 1, evenly to both sides.
        private static double Vary(double noise, double much) => RiverField.Vary(noise, much);

        private static double Distance(double3 place, double3 from, double3 to) => RiverStretches.Distance(place, from, to);

        private static Vector256<float> Distance(Tile tile, int group, double3 place, out Vector256<float> along) => RiverStretches.Distance(tile, group, place, out along);
    }

    /// <summary>How far eight stretches are from a place, by their <see cref="Half"/>, and how far along each the nearest place is.</summary>
    /// <param name="tile">The tile.</param>
    /// <param name="group">Which eight.</param>
    /// <param name="place">Metres from the tile's middle.</param>
    /// <param name="along">0 to 1.</param>
    [HotPath]
    internal static Vector256<float> Distance(Tile tile, int group, double3 place, out Vector256<float> along)
    {
        var rows = tile.Rows.AsSpan(group * Rows, Rows);
        var (x, y, z) = (Vector256.Create((float)place.X) - rows[From], Vector256.Create((float)place.Y) - rows[From + 1], Vector256.Create((float)place.Z) - rows[From + 2]);
        along = Vector256.Min(Vector256<float>.One, Vector256.Max(Vector256<float>.Zero, ((x * rows[Way]) + (y * rows[Way + 1]) + (z * rows[Way + 2])) * rows[PerSquare]));
        (x, y, z) = (x - (rows[Way] * along), y - (rows[Way + 1] * along), z - (rows[Way + 2] * along));
        return Vector256.Sqrt((x * x) + (y * y) + (z * z)) - rows[Half];
    }
}
