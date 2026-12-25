using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>
/// The cells of a Body Map: a whole Orbital Body as six faces of <see cref="Size"/> by <see cref="Size"/> cells, or a
/// square window of them, such as a Bake Region. Holds no values and knows no size in metres.
/// </summary>
/// <remarks>
/// <para>
/// A cell is a square of the cube-sphere's face coordinates (<see cref="CubeSphere"/>). A whole body numbers its cells by
/// face, then row, then column; a window row by row. The same stage can run on both: it visits <see cref="Count"/> cells
/// and asks for their neighbours. Ties are settled by <see cref="BodyCell"/>, which two windows that share a cell agree
/// on, and so are the slots of <see cref="Neighbour"/>, which follow the axes of the face the cell itself lies on.
/// </para>
/// <para>
/// A window that reaches past a face's edge goes on with the cells of the next face. Past a cube corner, where three faces
/// meet instead of four, its square has places without a cell: their <see cref="BodyCell"/> is −1.
/// </para>
/// <para>
/// Nothing is stored for a cell: neighbours and directions are worked out, in a few ns inside a face. A stage that visits
/// all neighbours a hundred times may keep a table of its own. Immutable; every member may run on any thread.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var grid = BodyGrid.Whole(256);
/// var height = new float[grid.Count];
/// for (var cell = 0; cell &lt; height.Length; cell++)
/// {
///     height[cell] = (float)noise.Sample(grid.Direction(cell));
/// }
/// </code>
/// </example>
[Deterministic]
[GameplayOutput]
public sealed class BodyGrid : IEquatable<BodyGrid>
{
    /// <summary>The fewest cells along a face.</summary>
    public const int MinSize = 16;

    /// <summary>The most cells along a face.</summary>
    public const int MaxSize = 8192;

    /// <summary>Neighbours a cell can have: those over its edges first (+column, −column, +row, −row), then the diagonal
    /// ones (+ +, − +, + −, − −).</summary>
    public const int Slots = 8;

    // How a cell of another face lies in the window's own face, continued past its edges.
    private readonly Unfold[] _unfold = [];
    private readonly double _scale;

    private BodyGrid(int size, int face, int left, int bottom, int side, int rows)
    {
        if (size < MinSize || size > MaxSize || !BitOperations.IsPow2(size))
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, $"Expected a power of two from {MinSize} to {MaxSize} cells along a face.");
        }

        Size = size;
        Face = face;
        Left = left;
        Bottom = bottom;
        Side = side;
        Rows = rows;
        _scale = 1.0 / size;
        Count = side == 0 ? 6 * size * size : side * side;
        if (side != 0)
        {
            _unfold = new Unfold[6];
            Join(-1, 0, 0, 1);
            Join(size, 0, 0, 1);
            Join(0, -1, 1, 0);
            Join(0, size, 1, 0);
        }
    }

    /// <summary>Cells along a whole face's side, a window's too: the map's resolution.</summary>
    public int Size { get; }

    /// <summary>The cells to visit. In a window this counts the places past a cube corner, which hold no cell.</summary>
    public int Count { get; }

    /// <summary>Whether these are all cells of a body rather than a window.</summary>
    public bool IsWhole => Side == 0;

    /// <summary>A window's face.</summary>
    internal int Face { get; }

    /// <summary>The column of a window's first cell on its face; below 0 past the face's edge.</summary>
    internal int Left { get; }

    /// <summary>The row of a window's first cell on its face.</summary>
    internal int Bottom { get; }

    /// <summary>Cells along a window's side; 0 for a whole body.</summary>
    internal int Side { get; }

    /// <summary>Rows of a window around the square it is about.</summary>
    internal int Rows { get; }

    /// <summary>All cells of a body.</summary>
    /// <param name="size">Cells along a face's side, a power of two from <see cref="MinSize"/> to <see cref="MaxSize"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">Another <paramref name="size"/>.</exception>
    public static BodyGrid Whole(int size) => new(size, 0, 0, 0, 0, 0);

    /// <summary>A square of a face, <paramref name="side"/> by <paramref name="side"/> cells from
    /// <paramref name="column"/> and <paramref name="row"/>, with <paramref name="rows"/> more all around it.</summary>
    internal static BodyGrid Window(int size, int face, int column, int row, int side, int rows)
    {
        // The rows may pass an edge but not the next face, and the square itself lies on its face, so a cell can't be
        // reached over two edges.
        if ((uint)face > 5 || side < 1 || rows < 0 || rows > size || column < 0 || row < 0 || column > size - side || row > size - side)
        {
            throw new ArgumentOutOfRangeException(nameof(side), side, $"The square at column {column}, row {row} with {rows} rows around it doesn't lie on face {face} of {size} by {size} cells.");
        }

        return new BodyGrid(size, face, column - rows, row - rows, side + (2 * rows), rows);
    }

    /// <summary>The cell's number on the whole body, the same in every grid of this <see cref="Size"/>; −1 for a place in a
    /// window past a cube corner.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="cell"/> is outside 0 to <see cref="Count"/> − 1.</exception>
    public int BodyCell(int cell)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)cell, (uint)Count, nameof(cell));
        return IsWhole ? cell : Number(Face, Left + (cell % Side), Bottom + (cell / Side), Size);
    }

    /// <summary>The unit direction from the body's centre to the cell's middle, in the body-fixed frame.</summary>
    /// <exception cref="ArgumentException">There is no cell at that place, past a cube corner.</exception>
    public double3 Direction(int cell)
    {
        var body = BodyCell(cell);
        if (body < 0)
        {
            throw new ArgumentException($"Place {cell} of this window lies past a cube corner, where no cell is. Skip it when BodyCell gives −1.", nameof(cell));
        }

        var (face, x, y) = Place(body);
        return CubeSphere.Direction(face, (x + 0.5) * _scale, (y + 0.5) * _scale);
    }

    /// <summary>The cell's area on the unit sphere, in units of 2⁻⁴⁰ sr: whole numbers, so that a sum over cells has the same
    /// bits in any order.</summary>
    /// <exception cref="ArgumentException">There is no cell at that place, past a cube corner.</exception>
    internal long Area(int cell)
    {
        var body = BodyCell(cell);
        if (body < 0)
        {
            throw new ArgumentException($"Place {cell} of this window lies past a cube corner, where no cell is. Skip it when BodyCell gives −1.", nameof(cell));
        }

        // The cube's square du · dv seen from the middle, at the cell's own middle; u is CubeSphere's projection.
        var (_, x, y) = Place(body);
        var (u, across) = Project((x + 0.5) * _scale);
        var (v, along) = Project((y + 0.5) * _scale);
        var square = 1 + (u * u) + (v * v);
        return (long)(across * along * _scale * _scale / (square * Math.Sqrt(square)) * (1L << 40));

        static (double Value, double Slope) Project(double s) => s >= 0.5
            ? (((4 * s * s) - 1) / 3, 8 * s / 3)
            : ((1 - (4 * (1 - s) * (1 - s))) / 3, 8 * (1 - s) / 3);
    }

    /// <summary>The cell that holds a direction; −1 when a window doesn't reach there.</summary>
    /// <param name="direction">A unit direction in the body-fixed frame. On a face's edge <see cref="CubeSphere.FaceOf"/>
    /// picks the face.</param>
    [HotPath]
    public int CellAt(double3 direction)
    {
        var face = CubeSphere.FaceOf(direction, out var s, out var t);
        return IndexOf(face, Math.Clamp((int)(s * Size), 0, Size - 1), Math.Clamp((int)(t * Size), 0, Size - 1));
    }

    /// <summary>The cell beside another, on this face or the next.</summary>
    /// <param name="cell">The cell.</param>
    /// <param name="slot">Which side, 0 to <see cref="Slots"/> − 1: the four over an edge first.</param>
    /// <returns>−1 where a cube corner has no diagonal cell, where a window ends, and for a place without a cell.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A cell or slot that doesn't exist.</exception>
    [HotPath]
    public int Neighbour(int cell, int slot)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)slot, (uint)Slots, nameof(slot));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)cell, (uint)Count, nameof(cell));
        var dx = slot < 4 ? (slot == 0 ? 1 : slot == 1 ? -1 : 0) : ((slot & 1) == 0 ? 1 : -1);
        var dy = slot < 4 ? (slot == 2 ? 1 : slot == 3 ? -1 : 0) : (slot < 6 ? 1 : -1);
        var stride = IsWhole ? Size : Side;
        var column = cell % stride;
        var line = cell / stride;
        var x = IsWhole ? column : Left + column;
        var y = IsWhole ? line % Size : Bottom + line;
        var last = Size - 1;
        if (x > 0 && x < last && y > 0 && y < last && (IsWhole || (column > 0 && column < Side - 1 && line > 0 && line < Side - 1)))
        {
            return cell + dx + (dy * stride);
        }

        var body = BodyCell(cell);
        if (body < 0)
        {
            return -1;
        }

        // The slot counts on the cell's own face, not on the window's.
        var (face, ownX, ownY) = Place(body);
        var other = Number(face, ownX + dx, ownY + dy, Size);
        return other < 0 || IsWhole ? other : IndexOfBody(other);
    }

    /// <summary>Whether both hold the same cells in the same order, a window also with the same number of them counted as rows
    /// around its square.</summary>
    public bool Equals(BodyGrid? other) => other is not null && Size == other.Size && Face == other.Face && Left == other.Left
        && Bottom == other.Bottom && Side == other.Side && Rows == other.Rows;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as BodyGrid);

    /// <inheritdoc/>
    public override int GetHashCode() => unchecked((((((((((Size * 31) + Face) * 31) + Left) * 31) + Bottom) * 31) + Side) * 31) + Rows);

    /// <inheritdoc/>
    public override string ToString() => IsWhole
        ? $"6 × {Size} × {Size} cells"
        : $"{Side} × {Side} cells of face {Face} from column {Left}, row {Bottom}, at {Size} a face";

    /// <summary>The number on a whole body of the cell at a place of a face, which may lie past one edge; −1 past two.</summary>
    internal static int Number(int face, int x, int y, int size)
    {
        if ((uint)x < (uint)size && (uint)y < (uint)size)
        {
            return (((face * size) + y) * size) + x;
        }

        return CubeLattice.Fold(face, x, y, size, out var own, out var ownX, out var ownY, out _)
            ? (int)((((own * size) + ownY) * size) + ownX)
            : -1;
    }

    /// <summary>The face, column and row of a cell of the whole body.</summary>
    internal (int Face, int X, int Y) Place(int bodyCell)
    {
        var line = bodyCell / Size;
        return (line / Size, bodyCell - (line * Size), line % Size);
    }

    /// <summary>This grid's index of a cell of the whole body; −1 outside a window.</summary>
    internal int IndexOfBody(int bodyCell)
    {
        var (face, x, y) = Place(bodyCell);
        return IndexOf(face, x, y);
    }

    /// <summary>This grid's index of a cell by its own face, column and row; −1 outside a window.</summary>
    internal int IndexOf(int face, int x, int y)
    {
        if (IsWhole)
        {
            return (((face * Size) + y) * Size) + x;
        }

        if (face != Face)
        {
            ref readonly var unfold = ref _unfold[face];
            if (!unfold.Exists)
            {
                return -1;
            }

            (x, y) = unfold.Turn(x, y);
        }

        x -= Left;
        y -= Bottom;
        return (uint)x < (uint)Side && (uint)y < (uint)Side ? (y * Side) + x : -1;
    }

    // Finds how the face past one edge lies in this one's plane: the fold keeps lengths, so one cell and the next one along
    // each axis fix it.
    private void Join(int x, int y, int alongX, int alongY)
    {
        var (acrossX, acrossY) = (alongY * (x < 0 ? -1 : 1), alongX * (y < 0 ? -1 : 1));
        var (face, x0, y0) = Place(Number(Face, x, y, Size));
        var (_, x1, y1) = Place(Number(Face, x + alongX, y + alongY, Size));
        var (_, x2, y2) = Place(Number(Face, x + acrossX, y + acrossY, Size));
        var (ax, ay, bx, by) = (x1 - x0, y1 - y0, x2 - x0, y2 - y0);

        // (x, y) + along · (step along) + across · (step across), with the steps read off the other face's axes.
        var xx = (alongX * ax) + (acrossX * bx);
        var xy = (alongX * ay) + (acrossX * by);
        var yx = (alongY * ax) + (acrossY * bx);
        var yy = (alongY * ay) + (acrossY * by);
        _unfold[face] = new Unfold(true, xx, xy, x - (xx * x0) - (xy * y0), yx, yy, y - (yx * x0) - (yy * y0));
    }

    private readonly record struct Unfold(bool Exists, int Xx, int Xy, int X, int Yx, int Yy, int Y)
    {
        public (int X, int Y) Turn(int x, int y) => ((Xx * x) + (Xy * y) + X, (Yx * x) + (Yy * y) + Y);
    }
}
