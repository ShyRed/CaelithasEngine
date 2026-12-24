using CaelithasEngine.Core.Analysis;

namespace WBakeCost;

/// <summary>Deliberate faults. A check that passes with its fault switched on is worthless.</summary>
internal enum Fault
{
    None,

    /// <summary>Every other region puts its crossings one cell aside.</summary>
    MovedCrossing,

    /// <summary>A river leaves a cell at the level of the cell after the next one.</summary>
    LowExit,

    /// <summary>Ground beside a river stays as low as it was.</summary>
    NoBanks,
}

/// <summary>Where a coarse cell's water enters the next one: a fine cell on each side.</summary>
internal readonly record struct Crossing(int From, int To);

/// <summary>The fine course of rivers through one coarse cell; arrays hold one entry a fine cell, row by row.</summary>
/// <param name="Next">The fine cell downstream; −1 where the river ends, −2 off the course.</param>
/// <param name="Level">The water's level; NaN off the course.</param>
internal sealed record Course(int[] Next, double[] Level);

/// <summary>What the coarse map fixes for every region: crossings, courses, levels and banks.</summary>
/// <remarks>
/// <para>
/// All of it depends on the coarse map and a cell's place. What it works out it keeps, for speed only, so each region
/// makes its own instance and can't see what another one asked for.
/// </para>
/// <para>
/// A river stands at its coarse cell's filled level where it enters furthest from the exit, and leaves at the next
/// cell's filled level. So a course needs no other course, and never rises, as filled levels don't.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class Crossings
{
    private readonly Dictionary<int, Base[]> _blocks = [];
    private readonly Dictionary<int, Course?> _courses = [];
    private readonly Dictionary<int, Crossing> _crossings = [];
    private readonly double _limit;
    private readonly Fault _fault;
    private readonly int _viewer;

    /// <param name="map">The coarse map.</param>
    /// <param name="fine">The fine cells.</param>
    /// <param name="limit">Rivers at least this wide, in metres, get a fixed course.</param>
    /// <param name="fault">For the checks of the checks.</param>
    /// <param name="viewer">The region that asks. Only a fault may read it.</param>
    public Crossings(CoarseMap map, Lattice fine, double limit, Fault fault = Fault.None, int viewer = 0)
    {
        Map = map;
        Fine = fine;
        Ground = new BaseGround(map, fine);
        _limit = limit;
        _fault = fault;
        _viewer = viewer;
    }

    public CoarseMap Map { get; }

    public Lattice Fine { get; }

    public BaseGround Ground { get; }

    private int Ratio => Ground.Ratio;

    public bool IsLarge(int coarse) => !Map.Sea[coarse] && Map.Width(coarse) >= _limit;

    /// <summary>Base ground of a coarse cell's fine cells, row by row.</summary>
    public Base[] Block(int coarse)
    {
        if (!_blocks.TryGetValue(coarse, out var block))
        {
            block = new Base[Ratio * Ratio];
            for (var k = 0; k < block.Length; k++)
            {
                block[k] = Ground.At(Ground.FineOf(coarse, k % Ratio, k / Ratio));
            }

            _blocks[coarse] = block;
        }

        return block;
    }

    /// <summary>Where a land cell's water leaves it: the lowest way over the side it shares with its receiver.</summary>
    public Crossing Leaves(int coarse)
    {
        if (_crossings.TryGetValue(coarse, out var known))
        {
            return known;
        }

        var to = Map.Receiver[coarse];
        var slot = Map.Lattice.SlotOf(coarse, to);
        var ways = slot < 4 ? Ratio : 1;
        Crossing best = default;
        var lowest = double.PositiveInfinity;
        var bestAt = 0;
        for (var t = 0; t < ways; t++)
        {
            var way = Way(coarse, slot, t);
            var height = Math.Max(HeightOf(way.From), HeightOf(way.To));
            if (height < lowest || (height == lowest && way.From < best.From))
            {
                (best, lowest, bestAt) = (way, height, t);
            }
        }

        if (_fault == Fault.MovedCrossing && _viewer % 2 == 1 && ways > 1)
        {
            best = Way(coarse, slot, (bestAt + 1) % ways);
        }

        return _crossings[coarse] = best;
    }

    private Crossing Way(int coarse, int slot, int t)
    {
        var last = Ratio - 1;
        var (x, y) = slot switch
        {
            Grid.East => (last, t),
            Grid.West => (0, t),
            Grid.North => (t, last),
            Grid.South => (t, 0),
            4 => (last, last),
            5 => (0, last),
            6 => (last, 0),
            _ => (0, 0),
        };
        var from = Ground.FineOf(coarse, x, y);
        return new Crossing(from, Fine.Neighbour(from, slot));
    }

    private double HeightOf(int cell) => Block(Ground.CoarseOf(cell))[Place(cell)].Height;

    /// <summary>A fine cell's place in its coarse cell.</summary>
    public int Place(int cell) => ((Fine.Row(cell) % Ratio) * Ratio) + (Fine.Column(cell) % Ratio);

    /// <summary>The large rivers' course through a coarse cell; null where there is none.</summary>
    public Course? CourseIn(int coarse)
    {
        if (!_courses.TryGetValue(coarse, out var course))
        {
            _courses[coarse] = course = MakeCourse(coarse);
        }

        return course;
    }

    private Course? MakeCourse(int coarse)
    {
        var sea = Map.Sea[coarse];
        if (!sea && !IsLarge(coarse))
        {
            return null;
        }

        var entries = new List<int>(Grid.Slots);
        for (var k = coarse * Grid.Slots; k < (coarse + 1) * Grid.Slots; k++)
        {
            var n = Map.Neighbour[k];
            if (n >= 0 && Map.Receiver[n] == coarse && IsLarge(n))
            {
                entries.Add(Place(Leaves(n).To));
            }
        }

        // A body without sea needs its outlet even where only streams reach it.
        if (sea && entries.Count == 0 && !Map.Dry)
        {
            return null;
        }

        // Shortest way from every cell to the exit, where low ground counts as short. In a sea cell, to the nearest sea.
        var ground = Block(coarse);
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        var lowest = 0;
        var anySea = false;
        for (var k = 0; k < ground.Length; k++)
        {
            anySea |= ground[k].Sea;
            lowest = ground[k].Height < ground[lowest].Height ? k : lowest;
            low = Math.Min(low, ground[k].Height);
            high = Math.Max(high, ground[k].Height);
        }

        var cost = new double[ground.Length];
        var toward = new int[ground.Length];
        var done = new bool[ground.Length];
        Array.Fill(cost, double.PositiveInfinity);
        Array.Fill(toward, -1);
        var exit = sea ? default : Leaves(coarse);
        for (var k = 0; k < ground.Length; k++)
        {
            if (sea ? (anySea ? ground[k].Sea : k == lowest) : k == Place(exit.From))
            {
                cost[k] = 0;
            }
        }

        while (true)
        {
            var at = -1;
            for (var k = 0; k < cost.Length; k++)
            {
                if (!done[k] && cost[k] < double.PositiveInfinity && (at < 0 || cost[k] < cost[at]))
                {
                    at = k;
                }
            }

            if (at < 0)
            {
                break;
            }

            done[at] = true;
            for (var y = Math.Max(0, (at / Ratio) - 1); y <= Math.Min(Ratio - 1, (at / Ratio) + 1); y++)
            {
                for (var x = Math.Max(0, (at % Ratio) - 1); x <= Math.Min(Ratio - 1, (at % Ratio) + 1); x++)
                {
                    var k = (y * Ratio) + x;
                    var step = Step(at, k) * (1 + (high > low ? 4 * (ground[k].Height - low) / (high - low) : 0) + (!sea && ground[k].Sea ? 20 : 0));
                    if (!done[k] && cost[at] + step < cost[k])
                    {
                        cost[k] = cost[at] + step;
                        toward[k] = at;
                    }
                }
            }
        }

        // Keep the ways the rivers take, and measure them.
        var next = new int[ground.Length];
        var level = new double[ground.Length];
        var length = new double[ground.Length];
        Array.Fill(next, -2);
        Array.Fill(level, double.NaN);
        if (!sea)
        {
            next[Place(exit.From)] = exit.To;
        }
        else if (!anySea)
        {
            next[lowest] = -1; // a pond at sea level
        }

        var longest = 0.0;
        foreach (var entry in entries)
        {
            for (var k = entry; k >= 0 && next[k] == -2; k = toward[k])
            {
                next[k] = toward[k] < 0 ? -1 : Ground.FineOf(coarse, toward[k] % Ratio, toward[k] / Ratio);
            }

            for (var k = entry; toward[k] >= 0; k = toward[k])
            {
                length[entry] += Step(k, toward[k]);
            }

            longest = Math.Max(longest, length[entry]);
        }

        double top = Map.Filled[coarse], bottom = sea ? top : Map.Filled[Map.Receiver[coarse]];
        if (_fault == Fault.LowExit && !sea && !Map.Sea[Map.Receiver[coarse]])
        {
            bottom = Map.Filled[Map.Receiver[Map.Receiver[coarse]]];
        }

        for (var k = 0; k < next.Length; k++)
        {
            if (next[k] == -2)
            {
                continue;
            }

            var way = 0.0;
            for (var at = k; toward[at] >= 0; at = toward[at])
            {
                way += Step(at, toward[at]);
            }

            // Written so that rounding can't lift it over the top or under the bottom.
            level[k] = longest > 0 ? Math.Min(top, bottom + ((top - bottom) * (way / longest))) : bottom;
        }

        return new Course(next, level);
    }

    private double Step(int a, int b) => a % Ratio != b % Ratio && a / Ratio != b / Ratio ? 1.4142135623730951 : 1;

    /// <summary>The river's level at a fine cell; NaN off every course.</summary>
    public double RiverAt(int cell) => CourseIn(Ground.CoarseOf(cell)) is { } course ? course.Level[Place(cell)] : double.NaN;

    /// <summary>Ground at a fine cell with rivers cut in and banks raised: a river cell holds its water's level.</summary>
    public double HeightAt(int cell, out bool river)
    {
        var coarse = Ground.CoarseOf(cell);
        var here = Block(coarse)[Place(cell)];
        var level = RiverAt(cell);
        river = !double.IsNaN(level);
        if (river)
        {
            return level;
        }

        var lake = LakeAt(coarse, here);
        if (!double.IsNaN(lake))
        {
            river = true;
            return lake;
        }

        if (here.Sea || _fault == Fault.NoBanks || !AnyCourseNear(coarse))
        {
            return here.Height;
        }

        // The highest river within two cells: water must not stand above the ground beside it.
        var height = here.Height;
        for (var a = 0; a < Grid.Slots; a++)
        {
            var n = Fine.Neighbour(cell, a);
            if (n < 0)
            {
                continue;
            }

            height = Raise(height, RiverAt(n));
            for (var b = 0; b < Grid.Slots; b++)
            {
                var m = Fine.Neighbour(n, b);
                height = m < 0 ? height : Raise(height, RiverAt(m));
            }
        }

        return height;
    }

    // A coarse lake covers what lies under its level in its own coarse cells and those around; the lowest number decides
    // between two lakes, so both sides of an edge see one.
    private double LakeAt(int coarse, Base here)
    {
        if (here.Sea)
        {
            return double.NaN;
        }

        if (Map.Lake[coarse])
        {
            return here.Height < Map.Filled[coarse] ? Map.Filled[coarse] : double.NaN;
        }

        var lake = -1;
        for (var k = coarse * Grid.Slots; k < (coarse + 1) * Grid.Slots; k++)
        {
            var n = Map.Neighbour[k];
            lake = n >= 0 && Map.Lake[n] && here.Height < Map.Filled[n] && (lake < 0 || n < lake) ? n : lake;
        }

        return lake < 0 ? double.NaN : Map.Filled[lake];
    }

    private static double Raise(double height, double level) => level > height ? level : height;

    private bool AnyCourseNear(int coarse)
    {
        var any = CourseIn(coarse) is not null;
        for (var k = coarse * Grid.Slots; !any && k < (coarse + 1) * Grid.Slots; k++)
        {
            any = Map.Neighbour[k] >= 0 && CourseIn(Map.Neighbour[k]) is not null;
        }

        return any;
    }
}
