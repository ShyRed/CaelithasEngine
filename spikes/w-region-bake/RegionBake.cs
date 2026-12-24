using CaelithasEngine.Core.Analysis;

namespace WBakeCost;

/// <summary>Deliberate faults of a region's erosion, for the checks of the checks.</summary>
internal enum BakeFault
{
    None,

    /// <summary>Reads the ground a finished neighbour left at the edge.</summary>
    Peeks,

    /// <summary>Takes the erosion's strength from its own rain rather than the body's.</summary>
    OwnRain,

    /// <summary>Lets the second row from the edge erode a little.</summary>
    LooseRim,

    /// <summary>Way C: a region counts its own solve for a little more than its neighbours do.</summary>
    OwnWeights,

    /// <summary>Way C: no mixing, each region keeps its own solve up to its edge.</summary>
    HardCut,
}

/// <summary>How a region is eroded.</summary>
/// <param name="Steps">Erosion steps.</param>
/// <param name="Band">Rows over which fine changes fade out, inside the two rows that never change.</param>
/// <param name="Margin">Coarse cells solved around the region and thrown away: 0 fades the erosion itself (way B),
/// more fades the result (way A).</param>
/// <param name="Limit">Rivers at least this wide, in metres, keep the coarse map's course.</param>
internal sealed record RegionPlan(int Steps, int Band, int Margin, double Limit)
{
    public double StepYears { get; init; } = 1e6;

    public BakeFault Fault { get; init; }

    /// <summary>Whether a fine cell erodes with at least one coarse cell's water. Without it, ridges grow higher the
    /// smaller cells are, most of all where little rain falls.</summary>
    public bool CoarseSlopes { get; init; }

    /// <summary>Way C: rows on both sides of an edge over which neighbouring solves are mixed. A region's result then
    /// holds its margin too, and <see cref="WBakeCost.Blend"/> finishes it.</summary>
    public int Blend { get; init; }
}

/// <summary>A finished region; arrays hold one entry a fine cell.</summary>
/// <param name="Region">Its number.</param>
/// <param name="Cells">Its fine cells, ascending.</param>
/// <param name="Height">Ground; the level on rivers and the sea.</param>
/// <param name="Water">The water's surface.</param>
/// <param name="Receiver">The fine cell downstream; −1 on outlets.</param>
/// <param name="Upstream">Water from the region's own land and its streams, up to the next outlet.</param>
/// <param name="Row">Rows to the edge, from 1; int.MaxValue when there is none.</param>
/// <param name="Stranded">Pieces of land without any way out, given one.</param>
/// <param name="Base">Ground before erosion, as the coarse tier shows it.</param>
/// <param name="Outlet">Rivers, lakes, the sea and exits.</param>
/// <param name="Added">Water each cell gets from rain and from other regions.</param>
/// <param name="Uplift">Metres a year, faded as in the solve.</param>
/// <param name="Least">The least water a cell erodes with, if any.</param>
internal sealed record RegionResult(int Region, int[] Cells, double[] Height, double[] Water, int[] Receiver, long[] Upstream, int[] Row, int Stranded,
    double[] Base, bool[] Outlet, long[] Added, double[] Uplift, long[]? Least);

/// <summary>Erodes one region from the coarse map and its number. One thread; memory of its own.</summary>
[Deterministic]
internal static class RegionBake
{
    /// <param name="map">The coarse map.</param>
    /// <param name="regions">How the body is cut.</param>
    /// <param name="fine">The fine cells.</param>
    /// <param name="region">Which region.</param>
    /// <param name="plan">How.</param>
    /// <param name="one">A team of one thread.</param>
    /// <param name="finished">Regions done before. Only a fault may read it.</param>
    public static RegionResult Run(CoarseMap map, Regions regions, Lattice fine, int region, RegionPlan plan, Team one, IReadOnlyList<RegionResult>? finished = null)
    {
        var crossings = new Crossings(map, fine, plan.Limit);
        var own = regions.Cells[region];
        if (plan.Margin == 0)
        {
            var piece = Piece.Make(crossings, regions, own, open: false);
            piece.Peek(plan.Fault == BakeFault.Peeks ? finished : null);
            var rate = new double[piece.Cells.Length];
            for (var c = 0; c < rate.Length; c++)
            {
                rate[c] = plan.Fault == BakeFault.LooseRim && piece.Row[c] == 2 ? 0.05 : Fade(piece.Row[c], plan.Band);
            }

            piece.FillHollows(one, plan.Band + 2);
            piece.Erode(one, plan, rate);
            return piece.Result(one, region);
        }

        if (plan.Blend > 0)
        {
            var all = Piece.Make(crossings, regions, Widen(map, own, plan.Margin), open: true);
            all.PeekInside(plan.Fault == BakeFault.Peeks ? finished : null);
            all.Erode(one, plan, null);
            return all.Result(one, region);
        }

        // Way A: solve more than the region with open sides, keep the middle, and mix it into base ground at the edge.
        var wide = Piece.Make(crossings, regions, Widen(map, own, plan.Margin), open: true);
        wide.Erode(one, plan, null);
        var kept = Piece.Make(crossings, regions, own, open: false);
        kept.Mix(wide, plan.Band);
        return kept.Result(one, region);
    }

    /// <summary>0 in the two rows at the edge, 1 past the band, smooth between.</summary>
    public static double Fade(int row, int band)
    {
        if (row <= 2)
        {
            return 0;
        }

        var t = Math.Min(1, (row - 2.0) / (band + 1));
        return t * t * (3 - (2 * t));
    }

    private static int[] Widen(CoarseMap map, int[] own, int margin)
    {
        var inside = new bool[map.Cells];
        var all = new List<int>(own);
        foreach (var c in own)
        {
            inside[c] = true;
        }

        var from = 0;
        for (var ring = 0; ring < margin; ring++)
        {
            var until = all.Count;
            for (; from < until; from++)
            {
                for (var k = all[from] * Grid.Slots; k < (all[from] + 1) * Grid.Slots; k++)
                {
                    var n = map.Neighbour[k];
                    if (n >= 0 && !inside[n])
                    {
                        inside[n] = true;
                        all.Add(n);
                    }
                }
            }
        }

        all.Sort();
        return [.. all];
    }

    /// <summary>Some coarse cells as fine ground, ready to erode.</summary>
    private sealed class Piece
    {
        private readonly CoarseMap _map;
        private readonly Grid _grid;
        private readonly Drainage _drainage;
        private readonly double[] _height;
        private readonly double[] _uplift;
        private readonly bool[] _outlet;
        private readonly long[] _water;
        private readonly bool[] _still;
        private readonly double[] _base;
        private readonly long[] _least;
        private long[]? _erodeAs;
        private int _stranded;

        private Piece(CoarseMap map, Lattice fine, int[] cells)
        {
            _map = map;
            Cells = cells;
            _grid = new Grid(fine, cells);
            _drainage = new Drainage(_grid);
            _height = new double[cells.Length];
            _uplift = new double[cells.Length];
            _outlet = new bool[cells.Length];
            _water = new long[cells.Length];
            _still = new bool[cells.Length];
            _base = new double[cells.Length];
            _least = new long[cells.Length];
            Row = new int[cells.Length];
        }

        public int[] Cells { get; }

        public int[] Row { get; }

        /// <param name="crossings">What the coarse map fixes.</param>
        /// <param name="regions">How the body is cut.</param>
        /// <param name="coarse">The coarse cells, ascending.</param>
        /// <param name="open">Whether water may leave over all its sides, as for a margin that is thrown away, rather than
        /// at the crossings only.</param>
        public static Piece Make(Crossings crossings, Regions regions, int[] coarse, bool open)
        {
            var map = crossings.Map;
            var ground = crossings.Ground;
            var block = ground.Ratio * ground.Ratio;
            var cells = new int[coarse.Length * block];
            for (var b = 0; b < coarse.Length; b++)
            {
                for (var k = 0; k < block; k++)
                {
                    cells[(b * block) + k] = ground.FineOf(coarse[b], k % ground.Ratio, k / ground.Ratio);
                }
            }

            Array.Sort(cells);
            var piece = new Piece(map, crossings.Fine, cells);
            var share = new long[block];
            foreach (var home in coarse)
            {
                ground.ShareWater(home, crossings.Block(home), share);
                var least = ground.WaterOf(home);
                for (var k = 0; k < block; k++)
                {
                    var at = piece.At(ground.FineOf(home, k % ground.Ratio, k / ground.Ratio));
                    piece._water[at] = share[k];
                    piece._least[at] = least;
                }
            }

            piece.FindRows();
            for (var c = 0; c < cells.Length; c++)
            {
                var home = ground.CoarseOf(cells[c]);
                var here = crossings.Block(home)[crossings.Place(cells[c])];
                piece._uplift[c] = here.Uplift;
                piece._height[c] = crossings.HeightAt(cells[c], out var river);
                piece._outlet[c] = river || here.Sea;
                if (!open && piece.Row[c] <= 2)
                {
                    var edge = RegionEdge.At(regions, crossings, cells[c]);
                    piece._height[c] = edge.Height;
                    piece._outlet[c] |= edge.Exit;
                }

                if (here.Sea && !river)
                {
                    piece._height[c] = map.SeaLevel;
                }

                piece._outlet[c] |= open && piece.Row[c] == 1;
                piece._still[c] = piece._outlet[c];
                piece._base[c] = piece._height[c];
            }

            // Streams that come in from outside these cells.
            foreach (var home in coarse)
            {
                for (var k = home * Grid.Slots; k < (home + 1) * Grid.Slots; k++)
                {
                    var from = map.Neighbour[k];
                    if (from >= 0 && map.Receiver[from] == home && Array.BinarySearch(coarse, from) < 0)
                    {
                        piece._water[piece.At(crossings.Leaves(from).To)] += map.Upstream[from];
                    }
                }
            }

            piece.OpenStranded();
            return piece;
        }

        private int At(int cell) => Array.BinarySearch(Cells, cell);

        // Rows are counted from the cells that miss a neighbour the whole body has.
        private void FindRows()
        {
            Array.Fill(Row, int.MaxValue);
            var queue = new Queue<int>();
            for (var c = 0; c < Row.Length; c++)
            {
                for (var k = 0; k < Grid.Slots; k++)
                {
                    if (_grid.Neighbour[(c * Grid.Slots) + k] < 0 && _grid.IsCell(Cells[c], k))
                    {
                        Row[c] = 1;
                        queue.Enqueue(c);
                        break;
                    }
                }
            }

            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
                {
                    var n = _grid.Neighbour[k];
                    if (n >= 0 && Row[n] == int.MaxValue)
                    {
                        Row[n] = Row[c] + 1;
                        queue.Enqueue(n);
                    }
                }
            }
        }

        // Land no outlet can be reached from gets its lowest cell as one, so that every solve ends.
        private void OpenStranded()
        {
            var seen = new bool[Cells.Length];
            var queue = new Queue<int>();
            for (var c = 0; c < seen.Length; c++)
            {
                if (_outlet[c])
                {
                    seen[c] = true;
                    queue.Enqueue(c);
                }
            }

            Spread(seen, queue);
            for (var c = 0; c < seen.Length; c++)
            {
                if (seen[c])
                {
                    continue;
                }

                seen[c] = true;
                queue.Enqueue(c);
                var lowest = Spread(seen, queue);
                _outlet[lowest] = true;
                _stranded++;
            }
        }

        // Marks all that touches the queue, and returns the lowest cell among it.
        private int Spread(bool[] seen, Queue<int> queue)
        {
            var lowest = -1;
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                lowest = lowest < 0 || _height[c] < _height[lowest] || (_height[c] == _height[lowest] && c < lowest) ? c : lowest;
                for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
                {
                    var n = _grid.Neighbour[k];
                    if (n >= 0 && !seen[n])
                    {
                        seen[n] = true;
                        queue.Enqueue(n);
                    }
                }
            }

            return lowest;
        }

        /// <summary>The fault: ground at the edge as a neighbour finished before happens to have it.</summary>
        public void Peek(IReadOnlyList<RegionResult>? finished)
        {
            if (finished is null)
            {
                return;
            }

            for (var c = 0; c < Cells.Length; c++)
            {
                for (var k = 0; Row[c] == 1 && k < Grid.Slots; k++)
                {
                    var outside = _grid.Whole.Neighbour(Cells[c], k);
                    for (var f = 0; !_outlet[c] && outside >= 0 && f < finished.Count; f++)
                    {
                        var there = Array.BinarySearch(finished[f].Cells, outside);
                        _height[c] = there < 0 ? _height[c] : (_height[c] + finished[f].Height[there]) / 2;
                    }
                }
            }
        }

        /// <summary>The fault for way C: starts from ground a neighbour happens to have finished in the shared margin.</summary>
        public void PeekInside(IReadOnlyList<RegionResult>? finished)
        {
            for (var f = 0; finished is not null && f < finished.Count; f++)
            {
                for (var c = 0; c < Cells.Length; c++)
                {
                    var there = _outlet[c] ? -1 : Array.BinarySearch(finished[f].Cells, Cells[c]);
                    _height[c] = there < 0 ? _height[c] : (_height[c] + finished[f].Height[there]) / 2;
                }
            }
        }

        /// <summary>Raises hollows to their brim where erosion will be too weak to open them. The two rows at the edge stay.
        /// </summary>
        public void FillHollows(Team one, int rows)
        {
            _drainage.Start(_height, _outlet);
            _drainage.Flood(one, FloodKind.Basins);
            for (var c = 0; c < Cells.Length; c++)
            {
                if (!_outlet[c] && Row[c] > 2 && Row[c] <= rows)
                {
                    _height[c] = _drainage.Filled[c];
                }
            }
        }

        public void Erode(Team one, RegionPlan plan, double[]? rate)
        {
            for (var c = 0; rate is not null && c < rate.Length; c++)
            {
                _uplift[c] *= rate[c];
            }

            var strength = _map.Strength;
            if (plan.Fault == BakeFault.OwnRain)
            {
                strength *= Math.Sqrt(MeanRain(_map.Runoff, _map.Area, _map.Sea) / MeanRain(_water, _grid.Area, _outlet));
            }

            _drainage.Start(_height, _outlet);
            _drainage.Rate = rate;
            _drainage.Least = _erodeAs = plan.CoarseSlopes ? _least : null;
            for (var step = 0; step < plan.Steps; step++)
            {
                Drain(one);
                _drainage.Incise(one, _uplift, plan.StepYears, strength);
            }

            _drainage.Height.AsSpan().CopyTo(_height);
        }

        private static double MeanRain(long[] water, int[] area, bool[] outlet)
        {
            long sum = 0, land = 0;
            for (var c = 0; c < water.Length; c++)
            {
                sum += outlet[c] ? 0 : water[c];
                land += outlet[c] ? 0 : area[c];
            }

            return (double)Math.Max(1, sum) / Math.Max(1, land);
        }

        /// <summary>Takes a wider solve's ground, fading to this one's base ground at the edge.</summary>
        public void Mix(Piece wide, int band)
        {
            for (var c = 0; c < Cells.Length; c++)
            {
                if (!_still[c])
                {
                    _height[c] += Fade(Row[c], band) * (wide._height[wide.At(Cells[c])] - _height[c]);
                }
            }
        }

        private void Drain(Team one)
        {
            _drainage.Flood(one, FloodKind.Basins);
            _drainage.Route(one);
            _drainage.Accumulate(one, _water);
        }

        /// <summary>The drainage that belongs to the final ground, with the region's own cells.</summary>
        public RegionResult Result(Team one, int region)
        {
            _drainage.Start(_height, _outlet);
            Drain(one);
            var receiver = Array.ConvertAll(_drainage.Receiver, r => r < 0 ? -1 : Cells[r]);
            return new RegionResult(region, Cells, (double[])_height.Clone(), (double[])_drainage.Filled.Clone(), receiver, (long[])_drainage.Upstream.Clone(), Row, _stranded, _base, _outlet, _water, _uplift, _erodeAs);
        }
    }
}
