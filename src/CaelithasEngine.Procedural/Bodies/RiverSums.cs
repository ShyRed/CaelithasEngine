using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Whether a body's rivers add up: each place where less goes on than came, or where a river is there without having come from anywhere.</summary>
/// <remarks>For tests and tools: it makes every region of a body, some seconds to a minute of work. A game never does.</remarks>
internal sealed class RiverSums
{
    // Amounts are whole numbers on large rivers and floats in a solve's layer, so sums are off by less than this.
    private const double Rounding = 1e-5;

    private readonly Dictionary<int, Cell> _cells = [];
    private readonly Dictionary<int, double> _came = [];
    private readonly Dictionary<int, int> _largest = [];
    private readonly Dictionary<int, double> _brought = [];
    private readonly Dictionary<int, int> _largestApart = [];
    private readonly HashSet<int> _even = [];

    private RiverSums()
    {
    }

    /// <summary>Why water doesn't add up.</summary>
    public enum Cause
    {
        /// <summary>Two solves are mixed there, and one sends the water another way.</summary>
        Mixed,

        /// <summary>The same where the river crosses from one region into the next.</summary>
        Edge,

        /// <summary>Finished ground doesn't fall the way the solve went, so the river takes another.</summary>
        Turned,

        /// <summary>On a large river.</summary>
        Large,

        /// <summary>Small rivers bring more than the large one has that they join.</summary>
        Joint,

        /// <summary>The same at a large river's source, or they bring less than it begins with.</summary>
        Source,

        /// <summary>None of these.</summary>
        Other,
    }

    /// <summary>A place where a river's water doesn't add up.</summary>
    /// <param name="Cause">Why.</param>
    /// <param name="Cell">The fine cell's number on the body.</param>
    /// <param name="Came">What comes there, in cubic metres a second.</param>
    /// <param name="Goes">What goes on.</param>
    /// <param name="Widest">The widest that comes, in metres.</param>
    /// <param name="Length">Over how many cells from there on the river has less than came; 0 for a gain.</param>
    /// <param name="IsEven">Whether a river widens evenly to it over its last stretch, so that none is wide at once.</param>
    /// <param name="Most">The most water it had on the last <see cref="RegionRivers.Carried"/> cells, in cubic metres a second; 0 for a gain.</param>
    public readonly record struct Gap(Cause Cause, int Cell, double Came, double Goes, double Widest, int Length, double Most = 0, bool IsEven = false)
    {
        /// <summary>The share of <see cref="Most"/> that is lost there.</summary>
        public double Lost => IsLoss ? (Came - Goes) / Math.Max(Most, Came) : 0;

        /// <summary>How wide the river goes on, in metres.</summary>
        public double Width => RiverShape.WidthOf(Goes);

        /// <summary>Whether water is lost there.</summary>
        public bool IsLoss => Goes < Came;

        /// <summary>How many times as wide it goes on as all that comes would be in one river.</summary>
        public double Wider => Width / Math.Max(RiverShape.WidthOf(Came), 1e-9);
    }

    // IsApart: it ends in a large river that has counted its water elsewhere, or that is the coarse map's while it is the region's.
    private readonly record struct Cell(double Water, int Down, bool IsLarge, bool IsFromLake, bool IsTurned, bool IsApart);

    /// <summary>Where water is lost or comes from nowhere.</summary>
    public List<Gap> Gaps { get; } = [];

    /// <summary>Where a river comes to a cell whose solve doesn't know of all its water (<see cref="RegionRivers.Missing"/>).</summary>
    public List<int> Crossings { get; } = [];

    /// <summary>How many cells have a river, small and large.</summary>
    public (int Small, int Large) Cells { get; private set; }

    /// <summary>Rivers of a region that end on dry ground outside any basin.</summary>
    public int Dry { get; private set; }

    /// <summary>The next cell on a river's way, −1 where it ends; for a picture.</summary>
    public IEnumerable<(int Cell, int Down, double Width, bool IsLarge)> Ways => _cells.Select(cell => (cell.Key, cell.Value.Down, RiverShape.WidthOf(cell.Value.Water), cell.Value.IsLarge));

    /// <summary>Counts a whole body.</summary>
    /// <param name="recipe">What it is made from.</param>
    /// <param name="map">Its coarse map, with every stage.</param>
    /// <param name="threads">How many regions are made at once.</param>
    public static RiverSums Of(BodyRecipe recipe, BodyMap map, int threads)
    {
        var shape = new MapShape(recipe, map);
        var wear = CoarseWear.Of(recipe, map, shape)!;
        wear.Lay(int.MaxValue);
        wear.BodyWaters.Ends.Go(int.MaxValue);
        var cut = new BakeRegions(map.Grid.Size) { Looks = RegionRivers.LooksFrom };
        var solves = new BodyMap[cut.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = threads };
        Parallel.For(0, cut.Count, options, () => new GenScratch(1 << 20), (region, _, scratch) =>
        {
            scratch.Reset();
            solves[region] = Solve(recipe, map, shape, wear, cut.SolveGrid(region), region, new GenContext(scratch));
            return scratch;
        }, _ => { });

        var (valley, _) = recipe.Narrowest;
        var made = new RegionRivers[cut.Count];
        Parallel.For(0, cut.Count, options, region =>
        {
            var given = Array.ConvertAll(cut.Needs(region), need => (BodyMap?)solves[need]);
            made[region] = RegionRivers.Of(cut, region, cut.Finish(region, RegionSolveGenerator.Layer, given).Cells, given, shape, wear.BodyWaters, valley);
        });

        var sums = new RiverSums();
        sums.AddLarge(wear.BodyWaters);
        for (var region = 0; region < cut.Count; region++)
        {
            sums.AddSmall(cut, region, made[region], wear.BodyWaters, solves[region]);
        }

        sums.Compare(cut, RiverShape.DischargeOf(valley));
        return sums;
    }

    /// <summary>A region's solve, with the layers its rivers need.</summary>
    internal static BodyMap Solve(BodyRecipe recipe, BodyMap map, MapShape shape, CoarseWear wear, BodyGrid grid, int region, GenContext context)
    {
        var body = new BodyInput(recipe);
        var input = new RegionStageInput(grid, region, map, shape, wear, new BodyMap(grid));
        var before = new RegionHeightStage().For(body).Run(input, context);
        var after = new RegionErosionStage().For(body).Run(input with { Before = before }, context);
        var (was, isNow, change) = (before.Layer<float>(HeightStage.Layer), after.Layer<float>(HeightStage.Layer), new float[grid.Count]);
        for (var cell = 0; cell < change.Length; cell++)
        {
            change[cell] = grid.BodyCell(cell) < 0 ? 0 : (float)((double)isNow[cell] - was[cell]);
        }

        return new BodyMap(grid, [new BodyLayer<float>(RegionSolveGenerator.Layer, change), after.Layer<int>(RegionRivers.Ways), after.Layer<float>(RegionRivers.Flow)]);
    }

    private void AddLarge(BodyWaters waters)
    {
        var rivers = waters.Rivers;
        for (var node = 0; node < rivers.Nodes; node++)
        {
            if (waters.NodeIn(rivers.CellOf(node)) == node)
            {
                var down = rivers.DownOf(node);
                _cells[rivers.CellOf(node)] = new Cell(rivers.DischargeOf(node), down < 0 ? -1 : rivers.CellOf(down), true, rivers.IsFromLake(node), false, down >= 0 && down != node - 1 && !rivers.Rivers[rivers.RiverOf(node)].Adds);
            }
        }

        Cells = (0, _cells.Count);
    }

    private void AddSmall(BakeRegions cut, int region, RegionRivers made, BodyWaters waters, BodyMap solve)
    {
        var (rivers, ways) = (made.Rivers, solve.Layer<int>(RegionRivers.Ways));
        Crossings.AddRange(made.Missing.Where(cell => cut.RegionOf(cell) == region));
        for (var node = 0; node < rivers.Nodes; node++)
        {
            var (cell, river) = (rivers.CellOf(node), rivers.Rivers[rivers.RiverOf(node)]);

            // A lake's cell at a river's source and the one of other water it ends in have none of its own.
            var isMouth = node == river.First && (river.End == RiverEnd.Water || rivers.TryGetJoint(node, out _));
            var isSource = node > river.First && rivers.AboveOf(node) < 0 && rivers.IsFromLake(node - 1);
            if (cut.RegionOf(cell) != region || isMouth || waters.NodeIn(cell) >= 0 || _cells.ContainsKey(cell) || isSource)
            {
                continue;
            }

            var (down, at) = (rivers.DownOf(node), solve.Grid.IndexOfBody(cell));
            var to = down < 0 ? -1 : rivers.CellOf(down);
            var way = ways[at] & 15;
            var isTurned = to >= 0 && way != RegionRivers.Ends && solve.Grid.BodyCell(solve.Grid.Neighbour(at, way)) != to;
            _ = rivers.GoesOn(node) && _even.Add(rivers.CellOf(down));
            _cells.Add(cell, new Cell(rivers.DischargeOf(node), to, false, rivers.IsFromLake(node), isTurned, to >= 0 && waters.NodeIn(to) >= 0));
            Dry += node == river.First && river.End == RiverEnd.DryGround && way != RegionRivers.Ends ? 1 : 0;
        }

        Cells = (_cells.Count - Cells.Large, Cells.Large);
    }

    private void Compare(BakeRegions cut, double enough)
    {
        foreach (var (from, cell) in _cells)
        {
            if (!_cells.ContainsKey(cell.Down))
            {
                continue;
            }

            if (cell.IsApart && cell.IsLarge)
            {
                if (cell.Water > _cells[cell.Down].Water * (1 + Rounding))
                {
                    Gaps.Add(new Gap(Cause.Large, cell.Down, cell.Water, _cells[cell.Down].Water, RiverShape.WidthOf(cell.Water), LengthFrom(cell.Down, cell.Water)));
                }

                continue;
            }

            var (came, largest) = cell.IsApart ? (_brought, _largestApart) : (_came, _largest);
            came[cell.Down] = came.GetValueOrDefault(cell.Down) + cell.Water;
            if (!largest.TryGetValue(cell.Down, out var other) || _cells[other].Water < cell.Water)
            {
                largest[cell.Down] = from;
            }
        }

        Span<int> who = stackalloc int[BakeRegions.MostSharing];
        Span<double> shares = stackalloc double[BakeRegions.MostSharing];
        foreach (var (at, cell) in _cells)
        {
            var (came, brought) = (_came.GetValueOrDefault(at), _brought.GetValueOrDefault(at));
            var isMixed = cut.Shares(at, who, shares) > 1;
            if (came > cell.Water * (1 + Rounding))
            {
                var from = _largest[at];
                isMixed |= cut.Shares(from, who, shares) > 1;
                var cause = cell.IsLarge ? Cause.Large : _cells[from].IsTurned ? Cause.Turned : cut.RegionOf(from) != cut.RegionOf(at) ? Cause.Edge : isMixed ? Cause.Mixed : Cause.Other;
                Gaps.Add(new Gap(cause, at, came, cell.Water, RiverShape.WidthOf(_cells[from].Water), LengthFrom(at, _cells[from].Water), MostAbove(at)));
            }

            var isSource = cell.IsLarge && !cell.IsFromLake && came == 0;
            if (brought > cell.Water * (1 + Rounding) || (isSource && brought < cell.Water * (1 - Rounding)))
            {
                var widest = brought > 0 ? _cells[_largestApart[at]].Water : 0;
                Gaps.Add(new Gap(isSource ? Cause.Source : Cause.Joint, at, brought, cell.Water, RiverShape.WidthOf(widest), LengthFrom(at, widest), IsEven: _even.Contains(at)));
            }

            // It grows evenly over each coarse cell, whatever comes in beside it there.
            if (cell.IsLarge && came > 0 && RiverShape.WidthOf(cell.Water) > 1.1 * RiverShape.WidthOf(came + brought))
            {
                Gaps.Add(new Gap(Cause.Large, at, came + brought, cell.Water, RiverShape.WidthOf(_cells[_largest[at]].Water), 0));
            }

            // All eight cells around may bring nearly enough for a river each.
            if (!cell.IsFromLake && !cell.IsLarge && cell.Water - came > 10 * enough)
            {
                Gaps.Add(new Gap(isMixed ? Cause.Mixed : Cause.Other, at, came, cell.Water, came > 0 ? RiverShape.WidthOf(_cells[_largest[at]].Water) : 0, 0));
            }
        }
    }

    private double MostAbove(int cell)
    {
        var most = 0.0;
        for (var k = 0; k < RegionRivers.Carried && _largest.TryGetValue(cell, out var above); (cell, k) = (above, k + 1))
        {
            most = Math.Max(most, _came[cell]);
        }

        return most;
    }

    private int LengthFrom(int cell, double came)
    {
        var length = 0;
        for (; length < _cells.Count && _cells.TryGetValue(cell, out var on) && on.Water < came; cell = on.Down)
        {
            length++;
        }

        return length;
    }
}
