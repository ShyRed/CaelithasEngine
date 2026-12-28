using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How a body is cut into Bake Regions, which solves a place needs, and how they are mixed (ADR 0032).</summary>
/// <remarks>
/// <para>
/// A region is a square of <see cref="CoarseSide"/> coarse cells, numbered by face, row and column. It is solved with
/// <see cref="MarginRows"/> fine rows around it, from the coarse map alone. Within <see cref="MixedRows"/> rows of an edge
/// the finished ground is the mean of all solves near it: a region's share follows from the rows to its edge, counted in
/// steps over all eight neighbours, falls smoothly from 1 deep inside over ½ at the edge to 0, and is divided by the
/// sum of all shares. It depends on where a cell lies on the body and on nothing else, so whichever region asks, a cell's
/// ground is the same to the bit.
/// </para>
/// <para>The numbers are fixed for every body: changing one moves the ground under every saved place.</para>
/// </remarks>
[Deterministic]
[GameplayOutput]
internal sealed class BakeRegions
{
    /// <summary>Fine cells along a coarse cell's side.</summary>
    public const int Fineness = 4;

    /// <summary>Coarse cells along a region's side.</summary>
    public const int CoarseSide = 32;

    /// <summary>Fine cells along a region's side.</summary>
    public const int Side = CoarseSide * Fineness;

    /// <summary>Fine rows solved around a region: 12 coarse cells.</summary>
    public const int MarginRows = 12 * Fineness;

    /// <summary>Fine rows on either side of an edge in which solves are mixed.</summary>
    public const int MixedRows = 16;

    /// <summary>Finished rows around a region, so that it alone answers for its Nodes, border samples included.</summary>
    public const int FinishedRows = 27;

    /// <summary>The most regions that share in a cell.</summary>
    public const int MostSharing = 4;

    /// <summary>The most regions whose solves a region or a Node needs.</summary>
    public const int MostNeeded = 9;

    private readonly int _log;
    private readonly int _regionLevel;

    /// <summary>The regions of a body whose coarse map has this many cells along a face: a power of two, 32 or more.</summary>
    public BakeRegions(int coarseSize)
    {
        if (coarseSize < CoarseSide || coarseSize > BodyGrid.MaxSize / Fineness || !BitOperations.IsPow2(coarseSize))
        {
            throw new ArgumentOutOfRangeException(nameof(coarseSize), coarseSize, $"Expected a power of two from {CoarseSide} to {BodyGrid.MaxSize / Fineness}: a Bake Region is {CoarseSide} coarse cells wide.");
        }

        FineSize = coarseSize * Fineness;
        Across = coarseSize / CoarseSide;
        _log = BitOperations.Log2((uint)FineSize);
        _regionLevel = BitOperations.Log2((uint)Across);
    }

    /// <summary>Fine cells along a face.</summary>
    public int FineSize { get; }

    /// <summary>How many cells farther than its own reads a Node's ground depends on: none, or as far as small rivers do
    /// (<see cref="RegionRivers.LooksFrom"/>).</summary>
    public int Looks { get; init; }

    /// <summary>Regions along a face.</summary>
    public int Across { get; }

    /// <summary>The body's regions.</summary>
    public int Count => 6 * Across * Across;

    /// <summary>The Node that is exactly a region.</summary>
    public NodeId NodeOf(int region)
    {
        var (face, column, row) = Place(region);
        return new NodeId(face, _regionLevel, column, row);
    }

    /// <summary>The region a Node lies in; −1 for one larger than a region, which is always coarse.</summary>
    public int RegionOf(NodeId node)
    {
        var finer = node.Level - _regionLevel;
        return finer < 0 ? -1 : BodyGrid.Number(node.Face, node.X >> finer, node.Y >> finer, Across);
    }

    /// <summary>The region a fine cell lies in, by the cell's number on the body.</summary>
    [HotPath]
    public int RegionOf(int bodyCell)
    {
        var line = bodyCell / FineSize;
        return BodyGrid.Number(line / FineSize, (bodyCell - (line * FineSize)) / Side, line % FineSize / Side, Across);
    }

    /// <summary>The regions in a Node larger than one, or the one it lies in.</summary>
    public RegionsUnder Under(NodeId node)
    {
        var finer = _regionLevel - node.Level;
        return finer < 0
            ? new RegionsUnder(node.Face, node.X >> -finer, node.Y >> -finer, 1, Across)
            : new RegionsUnder(node.Face, node.X << finer, node.Y << finer, 1 << finer, Across);
    }

    /// <summary>The cells a region is solved on: its own and the margin.</summary>
    public BodyGrid SolveGrid(int region) => Window(region, MarginRows);

    /// <summary>The cells a finished region holds.</summary>
    public BodyGrid FinishedGrid(int region) => Window(region, FinishedRows);

    /// <summary>The regions whose solves a whole finished region needs, itself among them, ascending: nine, eight at a cube
    /// corner, five where a region is a whole face.</summary>
    public int[] Needs(int region)
    {
        Span<int> found = stackalloc int[MostNeeded];
        var (face, column, row) = Place(region);
        return found[..Around(face, column, row, -1, 1, -1, 1, found)].ToArray();
    }

    /// <summary><see cref="Needs(NodeId, Span{int})"/> as an array.</summary>
    public int[] Needs(NodeId node)
    {
        Span<int> found = stackalloc int[MostNeeded];
        return found[..Needs(node, found)].ToArray();
    }

    /// <summary>The regions whose solves a Node needs, ascending: every one with a share in a cell that the Node's Surface
    /// Chunk reads, border samples included, or that says where its small rivers run (<see cref="Looks"/>). One to four for a Node that is small
    /// beside its region.</summary>
    /// <param name="node">A Node no larger than a region.</param>
    /// <param name="regions">Room for <see cref="MostNeeded"/>.</param>
    /// <returns>How many.</returns>
    /// <exception cref="ArgumentException">The Node is larger than a region.</exception>
    [HotPath]
    public int Needs(NodeId node, Span<int> regions)
    {
        if (RegionOf(node) < 0)
        {
            throw new ArgumentException($"{node} is larger than a Bake Region: it is always coarse and needs no solve.", nameof(node));
        }

        var (x, y, side) = BodyField.CellsOf(node, _log);
        var reach = BodyField.Reach(side) + Looks;
        var (column, row) = (x / Side, y / Side);
        x -= column * Side;
        y -= row * Side;
        return Around(
            node.Face,
            column,
            row,
            x - reach < MixedRows ? -1 : 0,
            x + side + reach > Side - MixedRows ? 1 : 0,
            y - reach < MixedRows ? -1 : 0,
            y + side + reach > Side - MixedRows ? 1 : 0,
            regions);
    }

    /// <summary>The regions with a share in a cell, ascending, and their shares, which add up to one.</summary>
    /// <param name="bodyCell">The cell's number on the whole body.</param>
    /// <param name="regions">Room for <see cref="MostSharing"/>.</param>
    /// <param name="shares">Room for as many.</param>
    /// <returns>How many share.</returns>
    [HotPath]
    public int Shares(int bodyCell, Span<int> regions, Span<double> shares)
    {
        var line = bodyCell / FineSize;
        var x = bodyCell - (line * FineSize);
        var y = line % FineSize;
        var face = line / FineSize;
        var (column, row) = (x / Side, y / Side);
        x -= column * Side;
        y -= row * Side;

        // Steps to the nearest cell over the nearer edge each way.
        var (stepX, awayX) = x < Side / 2 ? (-1, x + 1) : (1, Side - x);
        var (stepY, awayY) = y < Side / 2 ? (-1, y + 1) : (1, Side - y);
        var count = 0;
        Add(BodyGrid.Number(face, column, row, Across), Share(Math.Min(awayX, awayY) - 0.5), regions, shares, ref count);
        if (awayX <= MixedRows)
        {
            Add(BodyGrid.Number(face, column + stepX, row, Across), Share(0.5 - awayX), regions, shares, ref count);
        }

        if (awayY <= MixedRows)
        {
            Add(BodyGrid.Number(face, column, row + stepY, Across), Share(0.5 - awayY), regions, shares, ref count);
        }

        if (awayX <= MixedRows && awayY <= MixedRows)
        {
            Add(BodyGrid.Number(face, column + stepX, row + stepY, Across), Share(0.5 - Math.Max(awayX, awayY)), regions, shares, ref count);
        }

        var sum = 0.0;
        for (var k = 0; k < count; k++)
        {
            sum += shares[k];
        }

        for (var k = 0; k < count; k++)
        {
            shares[k] /= sum;
        }

        return count;
    }

    /// <summary>Mixes a region's finished ground from the solves there are so far.</summary>
    /// <param name="region">The region.</param>
    /// <param name="layer">The name of the <see langword="float"/> layer to mix.</param>
    /// <param name="solves">The solves of <see cref="Needs(int)"/>, in that order, each on its <see cref="SolveGrid"/>;
    /// null where one is still missing.</param>
    /// <param name="isMissingZero">Whether a missing solve counts as 0 everywhere instead of leaving its cells not final:
    /// for ground that is only drawn.</param>
    /// <returns>A new region. When more solves arrive, make another one.</returns>
    /// <exception cref="ArgumentException">Not one entry a needed region, a solve of another region, or a solve with a value
    /// that isn't finite: it would pass for ground that isn't final.</exception>
    public BakedRegion Finish(int region, string layer, ReadOnlySpan<BodyMap?> solves, bool isMissingZero = false)
    {
        var needs = Needs(region);
        if (solves.Length != needs.Length)
        {
            throw new ArgumentException($"Region {region} needs {needs.Length} solves, those of regions {string.Join(", ", needs)}, but got {solves.Length}. Pass null for a missing one.", nameof(solves));
        }

        var there = 0;
        var values = new float[]?[needs.Length];
        var grids = new BodyGrid[needs.Length];
        for (var k = 0; k < needs.Length; k++)
        {
            grids[k] = SolveGrid(needs[k]);
            if (solves[k] is { } solve)
            {
                there |= 1 << k;
                values[k] = solve.Grid.Equals(grids[k])
                    ? solve.Layer<float>(layer).Floats
                    : throw new ArgumentException($"Solve {k} covers {solve.Grid}, but region {needs[k]} is solved on {grids[k]}. Pass the solves in the order of Needs.", nameof(solves));
            }
        }

        var grid = FinishedGrid(region);
        var mixed = new float[grid.Count];
        Span<int> who = stackalloc int[MostSharing];
        Span<double> shares = stackalloc double[MostSharing];
        for (var cell = 0; cell < mixed.Length; cell++)
        {
            var body = grid.BodyCell(cell);
            mixed[cell] = body < 0 ? 0 : Mix(body, who, shares);
        }

        return new BakedRegion(this, region, needs, there, new BodyMap(grid, [new BodyLayer<float>(layer, mixed)]), layer);

        // Asks what the cell is, never which region is being finished. NaN until every solve with a share is there.
        float Mix(int body, Span<int> who, Span<double> shares)
        {
            var count = Shares(body, who, shares);
            var sum = 0.0;
            var first = 0f;
            var level = true;
            for (var k = 0; k < count; k++)
            {
                var solve = needs.AsSpan().IndexOf(who[k]);
                var ground = values[solve];
                if (ground is null && !isMissingZero)
                {
                    return float.NaN;
                }

                var value = ground is null ? 0 : ground[grids[solve].IndexOfBody(body)];
                if (!float.IsFinite(value))
                {
                    throw new ArgumentException($"The solve of region {who[k]} holds {value} in layer '{layer}' at cell {body} of the body: a stage must give finite values.", nameof(solves));
                }

                first = k == 0 ? value : first;
                level &= value == first;
                sum += shares[k] * value;
            }

            // Rivers, lakes and the sea stand at one level in every solve, and rounding must not move them.
            return level ? first : (float)sum;
        }
    }

    private static double Share(double rowsInside)
    {
        var t = Math.Clamp((rowsInside + MixedRows) / (2.0 * MixedRows), 0, 1);
        return t * t * (3 - (2 * t));
    }

    private static void Add(int region, double share, Span<int> regions, Span<double> shares, ref int count)
    {
        // No region lies diagonally across a cube corner.
        if (region < 0)
        {
            return;
        }

        var at = count++;
        for (; at > 0 && regions[at - 1] > region; at--)
        {
            regions[at] = regions[at - 1];
            shares[at] = shares[at - 1];
        }

        regions[at] = region;
        shares[at] = share;
    }

    // A region and those beside it, by steps from it, ascending.
    private int Around(int face, int column, int row, int left, int right, int bottom, int top, Span<int> regions)
    {
        Span<double> unused = stackalloc double[MostNeeded];
        var count = 0;
        for (var y = bottom; y <= top; y++)
        {
            for (var x = left; x <= right; x++)
            {
                Add(BodyGrid.Number(face, column + x, row + y, Across), 0, regions, unused, ref count);
            }
        }

        return count;
    }

    private (int Face, int Column, int Row) Place(int region)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)region, (uint)Count, nameof(region));
        return (region / (Across * Across), region % Across, region / Across % Across);
    }

    private BodyGrid Window(int region, int rows)
    {
        var (face, column, row) = Place(region);
        return BodyGrid.Window(FineSize, face, column * Side, row * Side, Side, rows);
    }
}

/// <summary>The numbers of a square of Bake Regions, row by row, for <c>foreach</c>.</summary>
internal ref struct RegionsUnder(int face, int left, int bottom, int side, int across)
{
    private int _at = -1;

    public readonly int Current => BodyGrid.Number(face, left + (_at % side), bottom + (_at / side), across);

    public readonly RegionsUnder GetEnumerator() => this;

    public bool MoveNext() => ++_at < side * side;
}
