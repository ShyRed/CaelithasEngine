using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Where the water of a body or of a window of it goes: for each cell of land the next one, and how much comes together
/// there.</summary>
/// <remarks>
/// <para>
/// Water goes to a lower neighbour. A cell without one is a pit, and all that runs to it is the pit's basin. Basins fill
/// until they spill: they are flooded from the sea inwards, over the graph of basins and not over cells, so each has one way
/// out, the lowest. There the way from the pit to the sill is turned round, so that water crosses the basin's floor and
/// leaves it (Cordonnier, Bovy and Braun 2019, "carving"). No height changes. Ground beside a lake or the sea looks at the
/// water's surface, not at the floor beneath.
/// </para>
/// <para>
/// Everything is decided by heights and cell numbers, in a total order: of two sills of the same height that lead to ground
/// reached before, the one with the lower number gives way first. A basin joined to a reached one under water is taken before
/// any other sill of that height, so a lake has one way out. Amounts are whole numbers. So nothing depends on threads or on
/// the order of visits.
/// </para>
/// <para>
/// The steepest of eight neighbours would lead along the grid's lines on an even slope. So drops are weighed by factors that
/// the Seed and the cell's number fix, and the mean direction is the slope's (Fairfield and Leymarie 1991, here for cells that
/// aren't square). Water never runs uphill for it.
/// </para>
/// <para>
/// Made once for a grid, then used for any number of heights, as erosion does. Its memory is the run's. In a window the caller
/// says where water ends (<see cref="HoldOutlets"/>), and a cell has the factor it has on the whole body, so inside both route
/// alike. Only of equal heights another may go first where a window reaches over a face's edge.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class Drainage
{
    /// <summary>In <see cref="Receiver"/>: the water ends here.</summary>
    public const int Outlet = -1;

    private const int Pit = -2;
    private const int Grain = 2048;

    // A cell with at least so many above it belongs to a trunk, and the branches beside the trunks are visited in parallel.
    private const int Trunk = 512;

    // The Caspian's share of Earth: an enclosed sea smaller than this is a lake, which may stand higher or dry up.
    private const long LeastSea = (long)(0.01 * (1L << 40));

    private readonly BodyGrid _grid;
    private readonly GenContext _context;
    private readonly Memory<int> _neighbour;
    private readonly Memory<float> _weight;
    private readonly Memory<byte> _isOutlet;
    private readonly Memory<float> _water;
    private readonly Memory<byte> _isShore;
    private readonly Memory<int> _landCells;
    private readonly Memory<int> _receiver;
    private readonly Memory<int> _basin;
    private readonly Memory<int> _donors;
    private readonly Memory<long> _drained;
    private readonly Memory<double3> _place;
    private readonly Memory<int> _above;
    private readonly Memory<int> _trunk;
    private Memory<float> _level;
    private Memory<Link> _exit;
    private Memory<int> _reached;
    private Memory<int> _start;
    private Memory<int> _next;
    private Memory<int> _ends;
    private Memory<Link> _links;
    private Memory<Link> _byBasin;
    private Memory<Sill> _waiting;
    private int _basins;
    private int _land;

    /// <param name="grid">A whole body's cells or a window of them.</param>
    /// <param name="seed">Picks each cell's factor.</param>
    /// <param name="context">The run whose threads and memory it uses.</param>
    public Drainage(BodyGrid grid, Seed seed, GenContext context)
    {
        (_grid, _context) = (grid, context);
        _neighbour = context.Rent<int>(grid.Count * BodyGrid.Slots);
        _weight = context.Rent<float>(grid.Count * BodyGrid.Slots);
        (_isOutlet, _isShore, _water) = (context.Rent<byte>(grid.Count), context.Rent<byte>(grid.Count), context.Rent<float>(grid.Count));
        _receiver = context.Rent<int>(grid.Count);
        _basin = context.Rent<int>(grid.Count);
        _donors = context.Rent<int>(grid.Count);
        _landCells = context.Rent<int>(grid.Count);
        _drained = context.Rent<long>(grid.Count);
        (_above, _trunk) = (context.Rent<int>(grid.Count), context.Rent<int>(grid.Count));
        var directions = _place = context.Rent<double3>(grid.Count);
        context.For(grid.Count, Grain, (from, to) =>
        {
            var place = directions.Span;
            for (var cell = from; cell < to; cell++)
            {
                place[cell] = grid.BodyCell(cell) < 0 ? default : grid.Direction(cell);
            }
        });
        context.For(grid.Count, 512, (from, to) => Join(directions.Span, seed, from, to));
    }

    /// <summary>The cell each cell's water goes to; <see cref="Outlet"/> where it ends.</summary>
    public ReadOnlyMemory<int> Receiver => _receiver;

    /// <summary>What the last <see cref="Accumulate"/> gave: a cell's own amount and all from above it. At an outlet, all that
    /// arrives there.</summary>
    public ReadOnlyMemory<long> Drained => _drained;

    /// <summary>The water's surface after the last <see cref="Route"/>: the ground, a lake's level, or an outlet's, which is 0 at
    /// sea. It never rises on the way down.</summary>
    public ReadOnlyMemory<float> Water => _water;

    /// <summary>The cells of land, in rising order.</summary>
    public ReadOnlyMemory<int> LandCells => _landCells[.._land];

    /// <summary>Whether water ends in a cell.</summary>
    public bool IsOutlet(int cell) => _isOutlet.Span[cell] != 0;

    /// <summary>The way between two cells' middles, straight, on a body of radius 1.</summary>
    public double Distance(int cell, int other)
    {
        var step = _place.Span[other] - _place.Span[cell];
        return Math.Sqrt(Dot(step, step));
    }

    /// <summary>Says where water ends, instead of <see cref="FindOutlets"/>, as a window has no sea of its own to look for: each
    /// cell with a level is an outlet whose water stands there.</summary>
    /// <param name="level">Metres above the sea, NaN for land. A place without a cell counts as an outlet, whatever it says. All
    /// land must have a way to an outlet.</param>
    /// <exception cref="ArgumentException">Not one level a cell, or land and nowhere for its water to end.</exception>
    public void HoldOutlets(ReadOnlySpan<float> level)
    {
        if (level.Length != _grid.Count)
        {
            throw new ArgumentException($"Expected a level for each of {_grid.Count} cells, NaN for land, but got {level.Length}.", nameof(level));
        }

        var held = 0;
        _land = 0;
        for (var cell = 0; cell < level.Length; cell++)
        {
            var isMissing = _grid.BodyCell(cell) < 0;
            var isOutlet = isMissing || !float.IsNaN(level[cell]);
            _isOutlet.Span[cell] = isOutlet ? (byte)1 : (byte)0;
            if (isOutlet)
            {
                (_receiver.Span[cell], _basin.Span[cell], _water.Span[cell]) = (Outlet, 0, isMissing ? 0 : level[cell]);
            }
            else
            {
                _landCells.Span[_land++] = cell;
            }

            held += isOutlet && !isMissing ? 1 : 0;
        }

        if (held == 0 && _land > 0)
        {
            throw new ArgumentException("No cell has a level, so water would have nowhere to end. Give at least the window's rim its water's.", nameof(level));
        }
    }

    /// <summary>Decides where water ends, before the first <see cref="Route"/>: in the largest sea and in every other of some
    /// size. A smaller hole below 0 is a hollow like any other. Without a sea the lowest cell takes all water.</summary>
    /// <param name="height">Metres above the sea.</param>
    public void FindOutlets(ReadOnlyMemory<float> height)
    {
        var heights = height.Span;
        var isOutlet = _isOutlet.Span;
        var isSeen = _isShore.Span;
        var piece = _donors.Span;
        isOutlet.Clear();
        isSeen.Clear();
        var (lowest, small, smallArea, hasSea) = (0, -1, 0L, false);
        for (var start = 0; start < heights.Length; start++)
        {
            lowest = heights[start] < heights[lowest] ? start : lowest;
            if (heights[start] >= 0 || isSeen[start] != 0)
            {
                continue;
            }

            var count = Sea(start, heights, isSeen, piece, out var area);
            if (area >= LeastSea)
            {
                Mark(piece[..count], isOutlet);
                hasSea = true;
            }
            else if (area > smallArea)
            {
                (small, smallArea) = (start, area);
            }
        }

        if (!hasSea && small >= 0)
        {
            isSeen.Clear();
            Mark(piece[..Sea(small, heights, isSeen, piece, out _)], isOutlet);
        }
        else if (!hasSea)
        {
            isOutlet[lowest] = 1;
        }

        // What no route changes. The rest is land, and only that is visited from here on.
        var (receiver, basin, water, land) = (_receiver, _basin, _water, _landCells);
        _land = 0;
        for (var cell = 0; cell < heights.Length; cell++)
        {
            if (isOutlet[cell] == 0)
            {
                land.Span[_land++] = cell;
            }
            else
            {
                (receiver.Span[cell], basin.Span[cell], water.Span[cell]) = (Outlet, 0, Math.Max(0, heights[cell]));
            }
        }

        static void Mark(ReadOnlySpan<int> cells, Span<byte> isOutlet)
        {
            foreach (var cell in cells)
            {
                isOutlet[cell] = 1;
            }
        }
    }

    /// <summary>Finds every cell's receiver. The outlets stay those of <see cref="FindOutlets"/> or
    /// <see cref="HoldOutlets"/>.</summary>
    /// <param name="height">Metres above the sea. What it says of outlets isn't read: their water stands where
    /// <see cref="FindOutlets"/> saw it, at 0 or on the dry body's lowest ground, or where <see cref="HoldOutlets"/> put it.</param>
    public void Route(ReadOnlyMemory<float> height)
    {
        // Until the lakes are known the water's surface is the ground.
        _context.For(_land, Grain, (from, to) =>
        {
            var heights = height.Span;
            var water = _water.Span;
            var isShore = _isShore.Span;
            foreach (var cell in Land(from, to))
            {
                (water[cell], isShore[cell]) = (heights[cell], 0);
            }
        });
        _context.For(_land, Grain, (from, to) =>
        {
            var receiver = _receiver.Span;
            var basin = _basin.Span;
            foreach (var cell in Land(from, to))
            {
                (receiver[cell], basin[cell]) = (Steepest(cell, mayBeLevel: true), -1);
            }
        });
        NumberPits();
        _context.For(_land, Grain, (from, to) => FollowToPits(from, to));
        if (_basins == 0)
        {
            return;
        }

        FloodBasins();
        _context.For(_basins, 64, (from, to) =>
        {
            // From the sill back to the pit, each cell now leads to the one before.
            var receiver = _receiver.Span;
            for (var basin = from + 1; basin <= to; basin++)
            {
                var exit = _exit.Span[basin];
                var (cell, leads) = (exit.Inside, exit.Outside);
                Volatile.Write(ref _isShore.Span[cell], 1);
                while (cell != Pit)
                {
                    var next = receiver[cell];
                    receiver[cell] = leads;
                    (cell, leads) = (next, cell);
                }
            }
        });
        Fill();
        _context.For(_land, Grain, (from, to) =>
        {
            // The ground beside lakes and the cells over which these run out look again, at the water now. Only steps that fall
            // change, so no circle can close; and none falls from a lake, so its one way out stays.
            var isShore = _isShore.Span;
            var receiver = _receiver.Span;
            foreach (var cell in Land(from, to))
            {
                if (isShore[cell] != 0 && Steepest(cell, mayBeLevel: false) is >= 0 and var best)
                {
                    receiver[cell] = best;
                }
            }
        });
    }

    /// <summary>Adds up along the receivers what each cell of land gives. What an outlet itself gives isn't counted.</summary>
    /// <param name="amount">One a cell, in whole units.</param>
    public void Accumulate(ReadOnlyMemory<long> amount)
    {
        _context.For(_grid.Count, Grain, (from, to) =>
        {
            var receiver = _receiver.Span;
            var drained = _drained.Span;
            var above = _above.Span;
            _donors.Span[from..to].Clear();
            for (var cell = from; cell < to; cell++)
            {
                (drained[cell], above[cell]) = receiver[cell] == Outlet ? (0, 0) : (amount.Span[cell], 1);
            }
        });
        _context.For(_land, Grain, (from, to) =>
        {
            var receiver = _receiver.Span;
            var donors = _donors.Span;
            foreach (var cell in Land(from, to))
            {
                Interlocked.Increment(ref donors[receiver[cell]]);
            }
        });

        // A source is marked now: later a count of 0 also means that all donors have been added.
        const int Source = -1;
        _context.For(_land, Grain, (from, to) =>
        {
            var donors = _donors.Span;
            foreach (var cell in Land(from, to))
            {
                donors[cell] = donors[cell] == 0 ? Source : donors[cell];
            }
        });

        // From each source down, as long as this is the last donor to arrive.
        _context.For(_land, Grain, (from, to) =>
        {
            var receiver = _receiver.Span;
            var donors = _donors.Span;
            var drained = _drained.Span;
            var above = _above.Span;
            foreach (var source in Land(from, to))
            {
                if (donors[source] != Source)
                {
                    continue;
                }

                for (var cell = source; receiver[cell] is var next && next != Outlet; cell = next)
                {
                    Interlocked.Add(ref drained[next], drained[cell]);
                    Interlocked.Add(ref above[next], above[cell]);
                    if (Interlocked.Decrement(ref donors[next]) != 0)
                    {
                        break;
                    }
                }
            }
        });
    }

    /// <summary>Visits every cell of land after the one its water goes to, by the ways of the last
    /// <see cref="Accumulate"/>.</summary>
    /// <remarks>A cell has fewer cells above it than its receiver. So the few with many go one after the other, in the order of
    /// that number, and each branch beside them on whatever thread comes by.</remarks>
    /// <param name="visit">Gets a cell. It may write what is the cell's own and read what is its receiver's.</param>
    public void DownstreamFirst(Action<int> visit)
    {
        var count = 0;
        foreach (var cell in Land(0, _land))
        {
            if (_above.Span[cell] >= Trunk)
            {
                _trunk.Span[count++] = cell;
            }
        }

        var trunk = _trunk.Span[..count];
        trunk.Sort(new MostAboveFirst(_above));
        foreach (var cell in trunk)
        {
            visit(cell);
        }

        _context.For(_land, Grain, (from, to) =>
        {
            var above = _above.Span;
            var receiver = _receiver.Span;
            var neighbours = _neighbour.Span;
            Span<int> open = stackalloc int[Trunk];
            foreach (var root in Land(from, to))
            {
                if (above[root] >= Trunk || (receiver[root] is >= 0 and var next && _isOutlet.Span[next] == 0 && above[next] < Trunk))
                {
                    continue;
                }

                // All that waits is above the root, so it fits.
                (open[0], var waiting) = (root, 1);
                while (waiting > 0)
                {
                    var cell = open[--waiting];
                    visit(cell);
                    foreach (var other in neighbours.Slice(cell * BodyGrid.Slots, BodyGrid.Slots))
                    {
                        if (other >= 0 && receiver[other] == cell)
                        {
                            open[waiting++] = other;
                        }
                    }
                }
            }
        });
    }

    /// <summary>The lakes: for each cell under water the lowest number of its lake's cells, −1 for all others.</summary>
    /// <param name="height">As for the last <see cref="Route"/>.</param>
    public int[] Lakes(ReadOnlySpan<float> height)
    {
        var lake = new int[_grid.Count];
        Lakes(height, lake);
        return lake;
    }

    /// <summary>The same into an array there is, for who asks again and again.</summary>
    public void Lakes(ReadOnlySpan<float> height, Span<int> lake)
    {
        var root = Room(ref _next, _basins + 1);
        var first = Room(ref _start, _basins + 1);
        first.Fill(-1);

        // Basins joined under water are one lake. Each hangs from one that was reached before it.
        foreach (var basin in _reached.Span[.._basins])
        {
            var exit = _exit.Span[basin];
            root[basin] = exit.Pass < _level.Span[basin] ? root[exit.From] : basin;
        }

        var water = _water.Span;
        var basins = _basin.Span;
        for (var cell = 0; cell < lake.Length; cell++)
        {
            lake[cell] = -1;
            if (basins[cell] > 0 && height[cell] < water[cell])
            {
                ref var number = ref first[root[basins[cell]]];
                number = number < 0 ? cell : number;
                lake[cell] = number;
            }
        }
    }

    // The factor by which a drop over the diagonal counts against one over the edge, for one of the two sectors beside the
    // diagonal. On an even slope that falls along (1 − u) of the edge's step and u of the diagonal's, both count alike: with u
    // even from 0 to 1 the diagonal is taken as often as the slope's direction asks for. On a square that is 1 / (1 + u).
    private static double Against(double3 edge, double3 diagonal, double u)
    {
        var (a, b, c) = (Dot(edge, edge), Dot(edge, diagonal), Dot(diagonal, diagonal));
        return (((1 - u) * a) + (u * b)) / (((1 - u) * b) + (u * c));
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    // The neighbour with the largest weighed drop on the water's surface, or Pit. Of equal heights only a lower number counts
    // as lower, and the sea always: so level ground has no circles.
    private int Steepest(int cell, bool mayBeLevel)
    {
        var water = _water.Span;
        var weights = _weight.Span.Slice(cell * BodyGrid.Slots, BodyGrid.Slots);
        var neighbours = _neighbour.Span.Slice(cell * BodyGrid.Slots, BodyGrid.Slots);
        var (best, most) = (Pit, -1.0f);
        var here = water[cell];
        for (var slot = 0; slot < neighbours.Length; slot++)
        {
            var other = neighbours[slot];
            if (other < 0)
            {
                continue;
            }

            var drop = here - water[other];
            if (drop < 0 || (drop == 0 && (!mayBeLevel || (other > cell && _isOutlet.Span[other] == 0))))
            {
                continue;
            }

            var steep = drop * weights[slot];
            if (steep > most || (steep == most && other < best))
            {
                (best, most) = (other, steep);
            }
        }

        return best;
    }

    private int Sea(int start, ReadOnlySpan<float> heights, Span<byte> isSeen, Span<int> piece, out long area)
    {
        var neighbours = _neighbour.Span;
        area = 0;
        (piece[0], isSeen[start]) = (start, 1);
        var count = 1;
        for (var at = 0; at < count; at++)
        {
            area += _grid.Area(piece[at]);
            foreach (var other in neighbours.Slice(piece[at] * BodyGrid.Slots, BodyGrid.Slots))
            {
                if (other >= 0 && heights[other] < 0 && isSeen[other] == 0)
                {
                    (piece[count++], isSeen[other]) = (other, 1);
                }
            }
        }

        return count;
    }

    private void Join(ReadOnlySpan<double3> place, Seed seed, int from, int to)
    {
        var neighbours = _neighbour.Span;
        ReadOnlySpan<byte> round = [0, 4, 2, 5, 1, 7, 3, 6];
        Span<double> factor = stackalloc double[BodyGrid.Slots];
        for (var cell = from; cell < to; cell++)
        {
            var mine = neighbours.Slice(cell * BodyGrid.Slots, BodyGrid.Slots);
            for (var slot = 0; slot < mine.Length; slot++)
            {
                mine[slot] = _grid.Neighbour(cell, slot);
            }

            // Round the cell from step to step, each weighed against the one before as their sector asks for. The way round must
            // end where it began, so each of the eight gives up an equal share of what is left over: nothing on cells that are
            // rectangles or rhombi. Where a cube's corner has no diagonal cell the edges beside the gap weigh alike.
            var number = _grid.BodyCell(cell);
            if (number < 0)
            {
                continue;
            }

            var u = seed.At((ulong)number).ToUnitDouble();
            var whole = 1.0;
            for (var k = 0; k < round.Length; k++)
            {
                var (one, two) = (mine[round[k]], mine[round[(k + 1) % round.Length]]);
                factor[k] = one < 0 || two < 0 ? 1
                    : k % 2 == 0 ? Against(place[one] - place[cell], place[two] - place[cell], u)
                    : 1 / Against(place[two] - place[cell], place[one] - place[cell], u);
                whole *= factor[k];
            }

            var share = 1 / Math.Sqrt(Math.Sqrt(Math.Sqrt(whole)));
            var weights = _weight.Span.Slice(cell * BodyGrid.Slots, BodyGrid.Slots);
            var weight = 1.0;
            for (var k = 0; k < round.Length; k++)
            {
                weights[round[k]] = (float)weight;
                weight *= factor[k] * share;
            }
        }
    }

    private void NumberPits()
    {
        _basins = 0;
        var receiver = _receiver.Span;
        var basin = _basin.Span;
        foreach (var cell in Land(0, _land))
        {
            if (receiver[cell] == Pit)
            {
                basin[cell] = ++_basins;
            }
        }
    }

    // Two threads may write a cell's basin, but only its one value.
    private void FollowToPits(int from, int to)
    {
        var receiver = _receiver.Span;
        var basin = _basin.Span;
        foreach (var start in Land(from, to))
        {
            var found = Volatile.Read(ref basin[start]);
            for (var cell = start; found < 0; found = Volatile.Read(ref basin[cell]))
            {
                cell = receiver[cell];
            }

            for (var cell = start; Volatile.Read(ref basin[cell]) < 0; cell = receiver[cell])
            {
                Volatile.Write(ref basin[cell], found);
            }
        }
    }

    // Raises the water in each basin to its level, and marks the ground around.
    private void Fill() => _context.For(_land, Grain, (from, to) =>
    {
        var water = _water.Span;
        var basin = _basin.Span;
        var level = _level.Span;
        var neighbours = _neighbour.Span;
        var isShore = _isShore.Span;
        foreach (var cell in Land(from, to))
        {
            if (water[cell] >= level[basin[cell]])
            {
                continue;
            }

            water[cell] = level[basin[cell]];
            foreach (var other in neighbours.Slice(cell * BodyGrid.Slots, BodyGrid.Slots))
            {
                if (other >= 0)
                {
                    Volatile.Write(ref isShore[other], 1);
                }
            }
        }
    });

    // Fills each basin's level and way out, and lists the basins as they are reached.
    private void FloodBasins()
    {
        var links = Links();
        var start = Room(ref _start, _basins + 2);
        start.Clear();
        foreach (ref readonly var link in links.Span)
        {
            start[link.From + 1]++;
        }

        for (var basin = 0; basin <= _basins; basin++)
        {
            start[basin + 1] += start[basin];
        }

        var next = Room(ref _next, _basins + 1);
        start[..(_basins + 1)].CopyTo(next);
        var byBasin = Room(ref _byBasin, links.Length);
        foreach (ref readonly var link in links.Span)
        {
            byBasin[next[link.From]++] = link;
        }

        var level = Room(ref _level, _basins + 1);
        var exit = Room(ref _exit, _basins + 1);
        var reached = Room(ref _reached, _basins);
        level.Fill(float.PositiveInfinity);
        level[0] = float.NegativeInfinity;
        var waiting = new Heap(Room(ref _waiting, links.Length));
        var count = 0;
        for (var basin = 0; ;)
        {
            for (var k = start[basin]; k < start[basin + 1]; k++)
            {
                if (float.IsPositiveInfinity(level[byBasin[k].To]))
                {
                    waiting.Push(new Sill(Math.Max(level[basin], byBasin[k].Pass), byBasin[k], k));
                }
            }

            do
            {
                if (waiting.Count == 0)
                {
                    return;
                }

                var sill = waiting.Pop();
                basin = byBasin[sill.Link].To;
                if (!float.IsPositiveInfinity(level[basin]))
                {
                    basin = -1;
                    continue;
                }

                (level[basin], exit[basin], reached[count++]) = (sill.Level, byBasin[sill.Link], basin);
            }
            while (basin < 0);
        }
    }

    // Every step from a cell of a pit's basin to one of another basin or of ground that runs to the sea.
    private Memory<Link> Links()
    {
        var chunks = (_land + Grain - 1) / Grain;
        Room(ref _ends, chunks);
        var ends = _ends[..chunks];
        _context.For(_land, Grain, (from, to) => ends.Span[from / Grain] = Visit(from, to, default));
        var total = 0;
        foreach (ref var end in ends.Span)
        {
            total += end;
            end = total;
        }

        Room(ref _links, total);
        var links = _links[..total];
        _context.For(_land, Grain, (from, to) =>
        {
            var chunk = from / Grain;
            var first = chunk == 0 ? 0 : ends.Span[chunk - 1];
            Visit(from, to, links.Span[first..ends.Span[chunk]]);
        });
        return links;

        int Visit(int from, int to, Span<Link> found)
        {
            var ground = _water.Span;
            var basin = _basin.Span;
            var neighbours = _neighbour.Span;
            var count = 0;
            foreach (var cell in Land(from, to))
            {
                var mine = basin[cell];
                if (mine == 0)
                {
                    continue;
                }

                // Of a cell's steps into one and the same basin only the first in the flood's order can matter. They mostly follow
                // each other, so looking back at the last one saves most of the work; it changes nothing else.
                var (last, isFirst) = (default(Link), true);
                foreach (var other in neighbours.Slice(cell * BodyGrid.Slots, BodyGrid.Slots))
                {
                    if (other < 0 || basin[other] == mine)
                    {
                        continue;
                    }

                    var link = new Link(basin[other], mine, cell, other, ground[cell], ground[other]);
                    var isSame = !isFirst && last.From == link.From;
                    if (isSame && last.Before(link))
                    {
                        continue;
                    }

                    (last, isFirst) = (link, false);
                    count += isSame ? 0 : 1;
                    if (!found.IsEmpty)
                    {
                        found[count - 1] = link;
                    }
                }
            }

            return count;
        }
    }

    private ReadOnlySpan<int> Land(int from, int to) => _landCells.Span[from..to];

    // Kept from pass to pass, as lent memory goes back only when the run ends. It holds what the last pass left.
    private Span<T> Room<T>(ref Memory<T> kept, int count)
        where T : unmanaged
    {
        if (kept.Length < count)
        {
            kept = _context.Rent<T>(count + (count / 4));
        }

        return kept.Span[..count];
    }

    private readonly struct MostAboveFirst(ReadOnlyMemory<int> above) : IComparer<int>
    {
        public int Compare(int x, int y)
        {
            var counts = above.Span;
            return counts[x] != counts[y] ? counts[y].CompareTo(counts[x]) : x.CompareTo(y);
        }
    }

    /// <summary>A step by which water can leave basin <see cref="To"/> for <see cref="From"/>, from where the flood comes.</summary>
    private readonly struct Link(int from, int to, int inside, int outside, float insideHeight, float outsideHeight)
    {
        public readonly int From = from;
        public readonly int To = to;
        public readonly int Inside = inside;
        public readonly int Outside = outside;

        /// <summary>How high water must stand to pass.</summary>
        public readonly float Pass = Math.Max(insideHeight, outsideHeight);

        private readonly bool _isInsideHigh = insideHeight > outsideHeight || (insideHeight == outsideHeight && inside < outside);

        /// <summary>The higher of the two cells; of equal ones the lower number.</summary>
        public int High => _isInsideHigh ? Inside : Outside;

        public int Low => _isInsideHigh ? Outside : Inside;

        public bool Before(in Link other) => Pass != other.Pass ? Pass < other.Pass
            : High != other.High ? High < other.High
            : Low < other.Low;
    }

    /// <summary>A link that waits for the flood, in the order in which water finds it.</summary>
    private readonly struct Sill(float level, in Link link, int number)
    {
        public readonly float Level = level;
        public readonly int Link = number;
        private readonly Link _link = link;

        // Passes under water come first: a lake then fills as one.
        public bool Before(in Sill other) => Level != other.Level ? Level < other.Level : _link.Before(other._link);
    }

    private ref struct Heap(Span<Sill> items)
    {
        private readonly Span<Sill> _items = items;

        public int Count { get; private set; }

        public void Push(in Sill sill)
        {
            var at = Count++;
            while (at > 0 && sill.Before(_items[(at - 1) / 2]))
            {
                _items[at] = _items[(at - 1) / 2];
                at = (at - 1) / 2;
            }

            _items[at] = sill;
        }

        public Sill Pop()
        {
            var top = _items[0];
            var last = _items[--Count];
            var at = 0;
            for (var child = 1; child < Count; child = (2 * at) + 1)
            {
                child += child + 1 < Count && _items[child + 1].Before(_items[child]) ? 1 : 0;
                if (!_items[child].Before(last))
                {
                    break;
                }

                _items[at] = _items[child];
                at = child;
            }

            _items[at] = last;
            return top;
        }
    }
}
