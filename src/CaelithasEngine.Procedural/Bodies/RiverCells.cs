using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A network's rivers by the fine cell they come from, for <see cref="RiverField"/>: a body's large ones, or those of one of its
/// regions (<see cref="RegionRivers"/>).</summary>
/// <remarks>Immutable, for any thread, once its ends are found.</remarks>
[Deterministic]
[GameplayOutput]
internal sealed class RiverCells
{
    // Squares of 256 a face, 39 km on Earth.
    private const int SquareLevel = 8;

    private static long _made;

    private readonly Func<int, int> _nodeIn;

    // Nodes a river goes on from that aren't their cell's first, by cell: some dozens on a body.
    private readonly Dictionary<int, List<int>> _others = [];

    // By square the lowest bed, the highest water and the deepest of the rivers that can come into it; none is higher than lowest. The squares are those of
    // a whole body, or of one Node.
    private readonly (float Low, float High, float Deepest)[] _levels;
    private readonly NodeId? _only;
    private readonly Comparison<int> _order;

    /// <param name="ends">The rivers, with all their ends found.</param>
    /// <param name="nodeIn">One of their nodes in a fine cell of the body; −1 for none.</param>
    /// <param name="fineSize">Fine cells along a face.</param>
    /// <param name="counts">Whether rivers from a cell count at all; null for all.</param>
    /// <param name="only">The Node whose ground they are asked for, no smaller than a square; null for all of the body.</param>
    public RiverCells(RiverEnds ends, Func<int, int> nodeIn, int fineSize, Func<int, bool>? counts = null, NodeId? only = null)
    {
        (Ends, _nodeIn, _only) = (ends, nodeIn, only);
        var rivers = ends.Rivers;
        _order = (one, two) => (rivers.CellOf(one), rivers.CellOf(rivers.DownOf(one))).CompareTo((rivers.CellOf(two), rivers.CellOf(rivers.DownOf(two))));
        for (var node = 0; node < rivers.Nodes; node++)
        {
            var cell = rivers.CellOf(node);
            if (rivers.DownOf(node) >= 0 && nodeIn(cell) != node && counts?.Invoke(cell) != false)
            {
                if (!_others.TryGetValue(cell, out var others))
                {
                    _others.Add(cell, others = []);
                }

                others.Add(node);
            }
        }

        _levels = new (float Low, float High, float Deepest)[only is { } one ? 1 << (2 * (SquareLevel - one.Level)) : 6 << (2 * SquareLevel)];
        Level(fineSize, counts);
    }

    /// <summary>The rivers.</summary>
    public RiverEnds Ends { get; }

    /// <summary>What nothing else in this process is called by: a thread keeps what it has laid out under it, and not the rivers
    /// themselves.</summary>
    public long Number { get; } = Interlocked.Increment(ref _made);

    /// <summary>The region's lakes with water in the ground; null for none.</summary>
    public LakeField? Lakes { get; init; }

    /// <summary>What it keeps in memory, without the rivers.</summary>
    public long Bytes => (3L * sizeof(float) * _levels.Length) + (Lakes?.Bytes ?? 0);

    /// <summary>Puts nodes in an order that follows from the cells they and the next ones stand in.</summary>
    public void Sort(List<int> nodes) => nodes.Sort(_order);

    /// <summary>Adds the nodes in a fine cell from which a river goes on.</summary>
    [HotPath]
    public void AddTo(List<int> nodes, int cell)
    {
        if (_nodeIn(cell) is >= 0 and var node && Ends.Rivers.DownOf(node) >= 0)
        {
            nodes.Add(node);
        }

        if (_others.Count > 0 && _others.TryGetValue(cell, out var others))
        {
            foreach (var other in others)
            {
                nodes.Add(other);
            }
        }
    }

    /// <summary>The levels of the rivers that can matter in a Node.</summary>
    [HotPath]
    public RiverLevels LevelsIn(NodeId node)
    {
        var (low, high, deepest) = (float.PositiveInfinity, float.NegativeInfinity, 0f);
        var up = Math.Max(0, node.Level - SquareLevel);
        var (down, side) = (Math.Max(0, SquareLevel - node.Level), 1 << Math.Max(0, SquareLevel - node.Level));
        var (column, row) = ((node.X >> up) << down, (node.Y >> up) << down);
        for (var y = row; y < row + side; y++)
        {
            for (var x = column; x < column + side; x++)
            {
                if (SquareOf(node.Face, x, y) is >= 0 and var square)
                {
                    ref readonly var its = ref _levels[square];
                    (low, high, deepest) = (Math.Min(low, its.Low), Math.Max(high, its.High), Math.Max(deepest, its.Deepest));
                }
            }
        }

        return new RiverLevels(low, high, deepest);
    }

    // Where a square's levels are kept; −1 for one outside.
    private int SquareOf(int face, int x, int y)
    {
        if (_only is not { } only)
        {
            return (((face << SquareLevel) + y) << SquareLevel) + x;
        }

        var side = SquareLevel - only.Level;
        return face == only.Face && x >> side == only.X && y >> side == only.Y ? ((y - (only.Y << side)) << side) + x - (only.X << side) : -1;
    }

    private void Level(int fineSize, Func<int, bool>? counts)
    {
        Array.Fill(_levels, (float.PositiveInfinity, float.NegativeInfinity, 0));
        var rivers = Ends.Rivers;
        var cells = Math.Max(1, fineSize >> SquareLevel);

        // A reach stays within so many cells of the one it begins in, and its valley ends one farther.
        var around = (RiverStretches.Look + cells - 1) / cells;
        for (var node = 0; node < rivers.Nodes; node++)
        {
            if (rivers.DownOf(node) is not (>= 0 and var down) || counts?.Invoke(rivers.CellOf(node)) == false)
            {
                continue;
            }

            var deep = rivers.DeepestOf(node);
            var (low, high) = ((float)(rivers.LevelOf(down) - deep - 1), (float)(rivers.LevelOf(node) + 1));
            var cell = rivers.CellOf(node);
            var line = cell / fineSize;
            var (face, x, y) = (line / fineSize, (cell - (line * fineSize)) / cells, line % fineSize / cells);
            for (var row = y - around; row <= y + around; row++)
            {
                for (var column = x - around; column <= x + around; column++)
                {
                    if (BodyGrid.Number(face, column, row, 1 << SquareLevel) is >= 0 and var number
                        && SquareOf(number >> (2 * SquareLevel), number & ((1 << SquareLevel) - 1), (number >> SquareLevel) & ((1 << SquareLevel) - 1)) is >= 0 and var square)
                    {
                        _levels[square] = (Math.Min(_levels[square].Low, low), Math.Max(_levels[square].High, high), Math.Max(_levels[square].Deepest, (float)deep + 1e-3f));
                    }
                }
            }
        }
    }
}

/// <summary>Between what levels rivers lie, in metres.</summary>
/// <param name="Low">The lowest bed.</param>
/// <param name="High">The highest water; lower than <paramref name="Low"/> where there is no river.</param>
/// <param name="Deepest">How deep the deepest of them is; 0 for none.</param>
internal readonly record struct RiverLevels(double Low, double High, double Deepest)
{
    /// <summary>Without any river.</summary>
    public static RiverLevels None => new(double.PositiveInfinity, double.NegativeInfinity, 0);

    /// <summary>Of these rivers and others.</summary>
    public RiverLevels And(in RiverLevels others) => new(Math.Min(Low, others.Low), Math.Max(High, others.High), Math.Max(Deepest, others.Deepest));
}
