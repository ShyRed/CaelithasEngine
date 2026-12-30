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
/// the smaller lakes that show then. Amounts are whole numbers and the order is fixed, so nothing depends on threads.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class LakeBalance
{
    /// <summary>Whole units for a metre of water a year; times <see cref="BodyGrid.Area"/> they are amounts. A whole body with ten metres still fits.</summary>
    public const double UnitsPerMetre = 16_384;

    /// <summary>How often the ground is routed again at most: hollows in hollows were at most seven deep on nine bodies.</summary>
    public const int Rounds = 10;

    private readonly BodyGrid _grid;
    private readonly GenContext _context;
    private readonly Drainage _drainage;
    private readonly ReadOnlyMemory<float> _height;
    private readonly long[] _gives;
    private readonly long[] _loses;
    private readonly float[] _held;
    private readonly long[] _water;
    private readonly int[] _endOf;
    private int[] _order = [];

    /// <param name="grid">A whole body's cells.</param>
    /// <param name="routing">The Seed of its drainage.</param>
    /// <param name="height">Metres above the sea.</param>
    /// <param name="gives">What each cell gives to rivers as land.</param>
    /// <param name="loses">By how much less it gives under a lake: that and what the lake loses there.</param>
    /// <param name="context">The run.</param>
    public LakeBalance(BodyGrid grid, Seed routing, ReadOnlyMemory<float> height, long[] gives, long[] loses, GenContext context)
    {
        (_grid, _context, _height, _gives, _loses) = (grid, context, height, gives, loses);
        _drainage = new Drainage(grid, routing, context);
        _drainage.FindOutlets(height);
        (_held, _water, _endOf) = (new float[grid.Count], new long[grid.Count], new int[grid.Count]);
        var hasSea = false;
        for (var cell = 0; cell < _held.Length; cell++)
        {
            var isEnd = _drainage.IsOutlet(cell);
            _held[cell] = isEnd ? Math.Max(0, height.Span[cell]) : float.NaN;
            hasSea |= isEnd && height.Span[cell] < 0;
            if (isEnd && height.Span[cell] >= 0)
            {
                Ends.Add(cell);
            }
        }

        HasSea = hasSea;
    }

    /// <summary>Whether some water ends in a sea.</summary>
    public bool HasSea { get; }

    /// <summary>The lowest cells of the hollows from which nothing runs over, in the order they were found.</summary>
    public List<int> Ends { get; } = [];

    /// <summary>How often the ground was routed.</summary>
    public int Routed { get; private set; }

    /// <summary>Lakes that lose more than they get and still stand at their sill, as the rounds ran out.</summary>
    public int LeftFull { get; private set; }

    /// <summary>Where each cell's water goes; <see cref="Drainage.Outlet"/> where it ends.</summary>
    public ReadOnlyMemory<int> Receiver => _drainage.Receiver;

    /// <summary>What goes on from a cell, or arrives where water ends.</summary>
    public ReadOnlySpan<long> Water => _water;

    /// <summary>For each cell of a lake that runs over the lowest number of its cells, −1 elsewhere.</summary>
    public int[] Full { get; private set; } = [];

    /// <summary>The surface of land, full lakes and the sea.</summary>
    public ReadOnlyMemory<float> Surface => _drainage.Water;

    /// <summary>Finds the ends and the water.</summary>
    public void Solve()
    {
        for (var round = 0; ; round++)
        {
            _drainage.Route(_height);
            _drainage.Accumulate(_gives);
            Routed++;
            Full = _drainage.Lakes(_height.Span);
            var closed = Judge();
            if (closed.Count == 0 || round == Rounds)
            {
                LeftFull = closed.Count;
                FindEnds();
                return;
            }

            foreach (var end in closed)
            {
                Ends.Add(end);
                _held[end] = _height.Span[end];
            }

            _drainage.HoldOutlets(_held);
        }
    }

    // The water from the sources down, and the lowest cell of each lake that gets less than it loses.
    private List<int> Judge()
    {
        var receiver = _drainage.Receiver.Span;
        var heights = _height.Span;
        var (loss, lowest) = (new long[_grid.Count], new int[_grid.Count]);
        for (var cell = 0; cell < loss.Length; cell++)
        {
            if (Full[cell] is >= 0 and var lake)
            {
                loss[lake] += _loses[cell];
                lowest[lake] = lake == cell || heights[cell] < heights[lowest[lake]] ? cell : lowest[lake];
            }
        }

        var closed = new List<int>();
        _gives.CopyTo(_water, 0);
        _order = SourcesFirst(receiver);
        foreach (var cell in _order)
        {
            var next = receiver[cell];
            if (next == Drainage.Outlet)
            {
                continue;
            }

            if (Full[cell] is >= 0 and var lake && Full[next] != lake)
            {
                // The one way out: all the lake's cells are above it. One that gets nothing is dry, also where the air takes nothing.
                var isDry = _water[cell] == 0;
                _water[cell] -= loss[lake];
                if (isDry || _water[cell] < 0)
                {
                    closed.Add(lowest[lake]);
                    _water[cell] = 0;
                }
            }

            _water[next] += _water[cell];
        }

        closed.Sort();
        return closed;
    }

    // The cell in which each one's water ends, from there up.
    private void FindEnds()
    {
        var receiver = _drainage.Receiver.Span;
        for (var k = _order.Length - 1; k >= 0; k--)
        {
            _endOf[_order[k]] = receiver[_order[k]] is >= 0 and var next ? _endOf[next] : _order[k];
        }
    }

    private int[] SourcesFirst(ReadOnlySpan<int> receiver)
    {
        var (donors, order) = (new int[receiver.Length], new int[receiver.Length]);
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

        return order;
    }

    /// <summary>How far an end's water spreads: from its lowest cell outwards over what lies lowest, as long as the air takes no more than comes.</summary>
    /// <param name="end">One of <see cref="Ends"/>.</param>
    /// <param name="times">So many times the water that comes.</param>
    /// <param name="cells">Takes the cells wholly under water, the end first.</param>
    /// <returns>The level, in metres, and what of the water is left for a part of the next cell: 0 to 1 of that one's loss.</returns>
    public (double Level, double Part) Spread(int end, double times, List<int> cells)
    {
        var surface = _drainage.Water.Span;
        var left = (long)(_water[end] * times);
        var waiting = new PriorityQueue<int, (float Level, int Cell)>();
        var seen = new HashSet<int> { end };
        waiting.Enqueue(end, (surface[end], end));
        double level = surface[end];
        while (left > 0 && waiting.TryDequeue(out var cell, out var at))
        {
            // A lake on the way has lost its share already.
            var loses = Full[cell] >= 0 ? 0 : _loses[cell];
            if (loses > left)
            {
                var part = (double)left / loses;
                return (level + ((at.Level - level) * part), part);
            }

            (left, level) = (left - loses, Math.Max(level, at.Level));
            cells.Add(cell);
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                // Not over the divide: there other water stands lower.
                if (_grid.Neighbour(cell, slot) is >= 0 and var other && seen.Add(other) && _endOf[other] == end)
                {
                    waiting.Enqueue(other, (Math.Max(surface[other], at.Level), other));
                }
            }
        }

        return (level, 0);
    }

    /// <summary>Adds up along the ways found what each cell gives, as <see cref="Drainage.Accumulate"/> does.</summary>
    public ReadOnlyMemory<long> Drained(ReadOnlyMemory<long> amount)
    {
        _drainage.Accumulate(amount);
        return _drainage.Drained;
    }
}
