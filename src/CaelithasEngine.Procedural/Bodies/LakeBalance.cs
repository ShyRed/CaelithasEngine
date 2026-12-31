using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Which of a body's lakes run over and which don't: what a lake gets from the land around it against what the air takes from it.</summary>
/// <remarks>
/// <para>
/// A lake rises until as much leaves as comes. Where that is only at its sill or above, it runs over there, less what it lost. Where the air takes
/// all of it before, no water leaves: its lowest cell is an end of rivers, as the sea is, and the water stands as high as its area can lose what
/// comes, <c>area · (evaporation − rain) = runoff</c> (Mifflin and Wheat 1979).
/// </para>
/// <para>
/// Hollows lie inside hollows. So lakes are judged from the sources down, all that don't run over get an end, and the ground is routed again, with
/// the smaller lakes that show then. By then more water may come to an end than its basin can lose up to the lowest way out: that one runs over there
/// after all, and its ways are turned round from its floor to there. Amounts are whole numbers and the order is fixed, so nothing depends on threads. Its memory is the run's.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class LakeBalance
{
    /// <summary>Whole units for a metre of water a year; times <see cref="BodyGrid.Area"/> they are amounts.</summary>
    public const double UnitsPerMetre = 16_384;

    /// <summary>The most metres a year a cell may give or lose. With 40.7 over a whole body an amount would run out of whole numbers.</summary>
    public const double MostMetres = 40;

    /// <summary>How often the ground is routed again at most: hollows in hollows were at most seven deep on nine bodies.</summary>
    public const int Rounds = 10;

    private readonly BodyGrid _grid;
    private readonly GenContext _context;
    private readonly Drainage _drainage;
    private readonly ReadOnlyMemory<float> _height;
    private readonly ReadOnlyMemory<long> _gives;
    private readonly ReadOnlyMemory<long> _loses;
    private readonly Memory<float> _held;
    private readonly Memory<long> _water;
    private readonly Memory<int> _endOf;
    private readonly Memory<long> _loss;
    private readonly Memory<int> _lowest;
    private readonly Memory<int> _donors;
    private readonly Memory<int> _order;

    // As the ground was routed last, or its own copy once a basin runs over after all.
    private ReadOnlyMemory<int> _receiver;
    private ReadOnlyMemory<float> _surface;
    private Memory<int> _ownReceiver;
    private Memory<float> _ownSurface;

    // The cells on ways out of basins whose river passes by from there on.
    private readonly HashSet<int> _sentOn = [];
    private int _ordered;

    /// <param name="grid">A whole body's cells.</param>
    /// <param name="routing">The Seed of its drainage.</param>
    /// <param name="height">Metres above the sea.</param>
    /// <param name="gives">What each cell gives to rivers as land.</param>
    /// <param name="loses">By how much less it gives under a lake: that and what the lake loses there.</param>
    /// <param name="context">The run.</param>
    public LakeBalance(BodyGrid grid, Seed routing, ReadOnlyMemory<float> height, ReadOnlyMemory<long> gives, ReadOnlyMemory<long> loses, GenContext context)
        : this(grid, new Drainage(grid, routing, context), height, gives, loses, context.Rent<float>(grid.Count), context)
    {
        _drainage.FindOutlets(height);
        var held = _held.Span;
        var hasSea = false;
        for (var cell = 0; cell < held.Length; cell++)
        {
            var isEnd = _drainage.IsOutlet(cell);
            held[cell] = isEnd ? Math.Max(0, height.Span[cell]) : float.NaN;
            hasSea |= isEnd && height.Span[cell] < 0;
            if (isEnd && height.Span[cell] >= 0)
            {
                Ends.Add(cell);
            }
        }

        HasSea = hasSea;
    }

    /// <summary>The same for a window of a body, which is told where water ends beside its own hollows.</summary>
    /// <param name="grid">Its cells.</param>
    /// <param name="drainage">Its drainage, with these outlets held (<see cref="Drainage.HoldOutlets"/>). Routed anew.</param>
    /// <param name="height">Metres above the sea.</param>
    /// <param name="gives">What each cell gives, and what comes into it from outside.</param>
    /// <param name="loses">By how much less it gives under a lake.</param>
    /// <param name="held">How high water stands at each outlet, NaN for land. The ends that are found are added.</param>
    /// <param name="context">The run.</param>
    public LakeBalance(BodyGrid grid, Drainage drainage, ReadOnlyMemory<float> height, ReadOnlyMemory<long> gives, ReadOnlyMemory<long> loses, Memory<float> held, GenContext context)
    {
        (_grid, _drainage, _context, _height, _gives, _loses, _held) = (grid, drainage, context, height, gives, loses, held);
        (_water, _endOf) = (context.Rent<long>(grid.Count), context.Rent<int>(grid.Count));
        (_loss, _lowest, _donors, _order) = (context.Rent<long>(grid.Count), context.Rent<int>(grid.Count), context.Rent<int>(grid.Count), context.Rent<int>(grid.Count));
        Full = new int[grid.Count];
    }

    /// <summary>Whether some water ends in a sea.</summary>
    public bool HasSea { get; }

    /// <summary>The lowest cells of the hollows from which nothing runs over, in the order they were found.</summary>
    public List<int> Ends { get; } = [];

    /// <summary>How often the ground was routed.</summary>
    public int Routed { get; private set; }

    /// <summary>Lakes that don't stand where they should, as the rounds ran out: at their sill though they lose more than they get, or at an end that gets
    /// more than it can lose.</summary>
    public int LeftFull { get; private set; }

    /// <summary>Where each cell's water goes; <see cref="Drainage.Outlet"/> where it ends.</summary>
    public ReadOnlyMemory<int> Receiver => _receiver;

    /// <summary>What goes on from a cell, or arrives where water ends.</summary>
    public ReadOnlySpan<long> Water => _water.Span;

    /// <summary>For each cell of a lake that runs over the lowest number of its cells, −1 elsewhere.</summary>
    public int[] Full { get; }

    /// <summary>The surface of land, full lakes and the sea.</summary>
    public ReadOnlyMemory<float> Surface => _surface;

    /// <summary>Finds the ends and the water.</summary>
    public void Solve()
    {
        for (var round = 0; ; round++)
        {
            _drainage.Route(_height);
            _drainage.Accumulate(_gives);
            Routed++;
            _drainage.Lakes(_height.Span, Full);
            (_receiver, _surface) = (_drainage.Receiver, _drainage.Water);
            var closed = Judge();
            if (closed.Count == 0 || round == Rounds)
            {
                LeftFull = closed.Count;
                FindEnds();

                // It ends by itself (RunOver). The bound is there so that a mistake in that would leave a basin too full and not hold a planet up for ever.
                var left = 0;
                for (var most = 2 * Ends.Count; most > 0 && RunOver(out left); most--)
                {
                    // A lake farther down that lived on a river which passes by now.
                    for (closed = Judge(); closed.Count > 0; closed = Judge())
                    {
                        closed.ForEach(Close);
                    }

                    FindEnds();
                }

                LeftFull += left;
                return;
            }

            foreach (var end in closed)
            {
                Ends.Add(end);
                _held.Span[end] = _height.Span[end];
            }

            _drainage.HoldOutlets(_held.Span);
        }
    }

    // Lets basins run over to which more comes than they lose up to their lowest way out. The ground isn't routed again for it: a river that falls into an empty
    // hollow passes by a full one, which would dry up then. Three ways, by the last cell before the way out:
    // - It lies under the water: the lake runs over there, and its ways are turned round from its floor to that cell.
    // - It is dry, so it is the way's highest place, and a river comes over it: that one passes by from now on, and the hollow keeps what else it gets.
    // - Such a river has been sent here from the other side, which is full to the same height: the two are one basin.
    // Whether there was any. A river is sent on once at most, only then may a lake get its end back, and the other two take one away: so this comes to an end.
    // The last basin has no way out. And how many run over that were left for the next look, or for good.
    private bool RunOver(out int left)
    {
        var isAny = false;
        left = 0;
        var (cells, touched) = (new List<int>(), new HashSet<int>());
        for (var k = Ends.Count - 1; k >= 0; k--)
        {
            var end = Ends[k];
            cells.Clear();
            var spread = Spread(end, 1, cells);

            // Of two that would run into each other only one does so, and the next look sees what that makes of the other. Beside water that stands as high
            // there is no dry cell for the way out, so that one stays as it is.
            if (!spread.RunsOver)
            {
                continue;
            }

            if (touched.Contains(end) || touched.Contains(_endOf.Span[spread.Out]) || Math.Max(_height.Span[spread.Last], _height.Span[spread.Out]) < spread.Level)
            {
                left++;
                continue;
            }

            isAny = true;
            Own();
            var ways = _ownReceiver.Span;
            var surface = _ownSurface.Span;
            touched.Add(end);
            touched.Add(_endOf.Span[spread.Out]);
            var isDry = _height.Span[spread.Last] >= spread.Level;
            if (isDry && _sentOn.Add(spread.Last))
            {
                ways[spread.Last] = spread.Out;
                continue;
            }

            Ends.RemoveAt(k);
            if (!isDry)
            {
                // Lakes that stood lower within it are part of it. There are none if its floor is as high as the way out, beside a full lake of that height: then
                // only the ways change.
                var lake = cells.FindAll(cell => _ownSurface.Span[cell] < spread.Level);
                var first = lake.Count > 0 ? lake.Min() : -1;
                foreach (var cell in lake)
                {
                    (Full[cell], surface[cell]) = (first, (float)spread.Level);
                }
            }

            for (var (cell, next) = (spread.Last, spread.Out); cell != Drainage.Outlet;)
            {
                (ways[cell], next, cell) = (next, cell, ways[cell]);
            }
        }

        return isAny;
    }

    // Gives a lake that ran over an end again: its ways, which lead from the floor to the way out, are turned round once more.
    private void Close(int floor)
    {
        var ways = _ownReceiver.Span;
        var surface = _ownSurface.Span;
        var lake = Full[floor];
        for (var (cell, next) = (floor, Drainage.Outlet); cell >= 0 && Full[cell] == lake;)
        {
            (ways[cell], next, cell) = (next, cell, ways[cell]);
        }

        for (var cell = 0; cell < Full.Length; cell++)
        {
            if (Full[cell] == lake)
            {
                (Full[cell], surface[cell]) = (-1, _height.Span[cell]);
            }
        }

        Ends.Add(floor);
    }

    // The ways and the surface to change: the drainage's own belong to whoever routes with it next.
    private void Own()
    {
        if (_ownReceiver.IsEmpty)
        {
            (_ownReceiver, _ownSurface) = (_context.Rent<int>(_grid.Count), _context.Rent<float>(_grid.Count));
            _receiver.CopyTo(_ownReceiver);
            _surface.CopyTo(_ownSurface);
            (_receiver, _surface) = (_ownReceiver, _ownSurface);
        }
    }

    // The water from the sources down, and the lowest cell of each lake that gets less than it loses.
    private List<int> Judge()
    {
        var receiver = _receiver.Span;
        var heights = _height.Span;
        var loss = _loss.Span;
        var lowest = _lowest.Span;
        var loses = _loses.Span;
        var water = _water.Span;
        loss.Clear();
        for (var cell = 0; cell < loss.Length; cell++)
        {
            if (Full[cell] is >= 0 and var lake)
            {
                loss[lake] += loses[cell];
                lowest[lake] = lake == cell || heights[cell] < heights[lowest[lake]] ? cell : lowest[lake];
            }
        }

        var closed = new List<int>();
        _gives.Span.CopyTo(water);
        SortSourcesFirst(receiver);
        foreach (var cell in _order.Span[.._ordered])
        {
            var next = receiver[cell];
            if (next == Drainage.Outlet)
            {
                continue;
            }

            if (Full[cell] is >= 0 and var lake && Full[next] != lake)
            {
                // The one way out: all the lake's cells are above it. One that gets nothing is dry, also where the air takes nothing.
                var isDry = water[cell] == 0;
                water[cell] -= loss[lake];
                if (isDry || water[cell] < 0)
                {
                    closed.Add(lowest[lake]);
                    water[cell] = 0;
                }
            }

            water[next] += water[cell];
        }

        closed.Sort();
        return closed;
    }

    // The cell in which each one's water ends, from there up.
    private void FindEnds()
    {
        var receiver = _receiver.Span;
        var endOf = _endOf.Span;
        var order = _order.Span;
        for (var k = _ordered - 1; k >= 0; k--)
        {
            endOf[order[k]] = receiver[order[k]] is >= 0 and var next ? endOf[next] : order[k];
        }
    }

    private void SortSourcesFirst(ReadOnlySpan<int> receiver)
    {
        var donors = _donors.Span;
        var order = _order.Span;
        donors.Clear();
        foreach (var next in receiver)
        {
            if (next >= 0)
            {
                donors[next]++;
            }
        }

        var count = 0;
        for (var cell = 0; cell < donors.Length; cell++)
        {
            if (donors[cell] == 0)
            {
                order[count++] = cell;
            }
        }

        for (var done = 0; done < count; done++)
        {
            if (receiver[order[done]] is >= 0 and var next && --donors[next] == 0)
            {
                order[count++] = next;
            }
        }

        _ordered = count;
    }

    /// <summary>How far an end's water spreads: from its lowest cell outwards over what lies lowest, as long as the air takes no more than comes.</summary>
    /// <param name="end">One of <see cref="Ends"/>.</param>
    /// <param name="times">So many times the water that comes: 1 for what stands there, more for how far it reached in wetter times.</param>
    /// <param name="cells">Takes the cells wholly under water, the end first.</param>
    /// <returns>The level.</returns>
    public Reach Spread(int end, double times, List<int> cells) =>
        // A bed over the whole body loses less than this, the most that still is a whole number.
        Spread(
            _grid, end, (long)Math.Min(_water.Span[end] * times, 9.2e18), cell => _surface.Span[cell], cell => Full[cell] >= 0 ? 0 : _loses.Span[cell], cell => _endOf.Span[cell], cells, isBed: times > 1);

    /// <summary>The same for who has the ways and no balance.</summary>
    /// <param name="grid">The cells.</param>
    /// <param name="end">Where the water ends.</param>
    /// <param name="left">How much comes.</param>
    /// <param name="surface">Of each cell the ground's height, or the level of the full lake over it.</param>
    /// <param name="loses">What each loses under water, 0 in a lake that runs over.</param>
    /// <param name="endOf">Where each one's water ends.</param>
    /// <param name="cells">Takes the cells wholly under water, the end first.</param>
    /// <param name="isBed">Whether it is asked for a bed, from which finer ground takes its lowest cells: that one needs all the land there is.</param>
    /// <remarks>Water rises no higher than the lowest way over the divide, or it would fill all land from which it comes, up to the highest summit.</remarks>
    public static Reach Spread(
        BodyGrid grid, int end, long left, Func<int, float> surface, Func<int, long> loses, Func<int, int> endOf, List<int> cells, bool isBed = false)
    {
        var waiting = new PriorityQueue<int, (float Level, int Cell)>();
        var seen = new HashSet<int> { end };
        waiting.Enqueue(end, (surface(end), end));
        double level = surface(end);
        var way = new Reach(double.PositiveInfinity, 0, -1, -1);
        while (left > 0 && waiting.TryDequeue(out var cell, out var at))
        {
            if (at.Level > way.Level && !isBed)
            {
                return way;
            }

            // A lake on the way has lost its share already.
            var takes = loses(cell);
            if (takes > left)
            {
                var part = (double)left / takes;
                return new Reach(level + ((at.Level - level) * part), part, -1, -1);
            }

            (left, level) = (left - takes, Math.Max(level, at.Level));
            cells.Add(cell);
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (grid.Neighbour(cell, slot) is not (>= 0 and var other) || grid.BodyCell(other) < 0)
                {
                    continue;
                }

                // Not over the divide: there other water stands lower.
                var rises = Math.Max(surface(other), at.Level);
                if (endOf(other) != end)
                {
                    way = rises < way.Level ? new Reach(rises, 0, cell, other) : way;
                }
                else if (seen.Add(other))
                {
                    waiting.Enqueue(other, (rises, other));
                }
            }
        }

        // A hollow whose rim is all its neighbours' is full to the last cell, and what is left runs over the lowest of that.
        return left > 0 && !isBed && way.RunsOver ? way : new Reach(level, 0, -1, -1);
    }

    /// <summary>Adds up along the ways found what each cell gives, as <see cref="Drainage.Accumulate"/> does.</summary>
    public ReadOnlyMemory<long> Drained(ReadOnlyMemory<long> amount)
    {
        if (_receiver.Equals(_drainage.Receiver))
        {
            _drainage.Accumulate(amount);
            return _drainage.Drained;
        }

        var receiver = _receiver.Span;
        var sums = _context.Rent<long>(_grid.Count);
        for (var cell = 0; cell < receiver.Length; cell++)
        {
            sums.Span[cell] = receiver[cell] == Drainage.Outlet ? 0 : amount.Span[cell];
        }

        foreach (var cell in _order.Span[.._ordered])
        {
            if (receiver[cell] is >= 0 and var next)
            {
                sums.Span[next] += sums.Span[cell];
            }
        }

        return sums;
    }

    /// <summary>How far water spreads.</summary>
    /// <param name="Level">Where it stands, in metres.</param>
    /// <param name="Part">What of it is left for a part of the next cell, 0 to 1 of that one's loss.</param>
    /// <param name="Last">Its last cell before the lowest way out, if more comes than it loses up to there; −1 if not.</param>
    /// <param name="Out">The first cell beyond.</param>
    public readonly record struct Reach(double Level, double Part, int Last, int Out)
    {
        /// <summary>Whether it runs over.</summary>
        public bool RunsOver => Out >= 0;
    }
}
