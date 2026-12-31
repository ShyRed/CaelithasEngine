using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>What a fine cell is to the sea.</summary>
internal enum LowKind : byte
{
    /// <summary>Not under the sea's level, or under water that stands above it.</summary>
    Land,

    /// <summary>Under the sea's level, but not in a cell of the map's sea.</summary>
    Low,

    /// <summary>The map's sea.</summary>
    Sea,

    /// <summary>In a lake or a dry bed whose own level is under the sea's.</summary>
    Basin,
}

/// <summary>Which basins under the sea's level the sea reaches, and what low ground about the others the land keeps dry.</summary>
/// <remarks>
/// The map has land between a basin and the sea, but its cells are 39 km wide on Earth, and finer ground may dip under the sea's level there. What hangs
/// together under that level has one water: the sea's, if any of it is the sea. So no water stands over dry ground beside it. Only what is about a basin is
/// looked at; a body without one under the sea's level pays nothing.
/// </remarks>
[Deterministic]
internal sealed class LowGround
{
    // So many places are looked at along a cell's side: every 400 m on Earth.
    private const int PointsPerCell = 25;

    // So far over the sea's level, on ground of Earth's heights, a dip counts too: the ground that regions make of this lies lower in places, by up to some
    // 100 m. With 10 m a wall was left in one of 46 squares of 39 km on dry ground, with 80 m the sea took three basins that the land keeps (2026-12-30).
    private const double Dips = 40;

    private readonly BodyGrid _fine;
    private readonly Func<int, LowKind> _kindOf;
    private readonly Func<double3, double> _heightAt;
    private readonly double _dips;
    private readonly Dictionary<int, int> _pieceOf = [];
    private readonly List<(List<int> Cells, bool IsReached)> _pieces = [];
    private readonly Dictionary<int, bool> _leads = [];

    /// <param name="fine">The body's fine cells.</param>
    /// <param name="kindOf">What each is.</param>
    /// <param name="heightAt">The ground at any place, in metres above the sea.</param>
    /// <param name="scale">The body's heights for one of Earth's.</param>
    public LowGround(BodyGrid fine, Func<int, LowKind> kindOf, Func<double3, double> heightAt, double scale) =>
        (_fine, _kindOf, _heightAt, _dips) = (fine, kindOf, heightAt, Dips * scale);

    /// <summary>The pieces of low ground with a basin in them, and whether the sea reaches each. Those it doesn't have the cells of land about them, too, over
    /// which they have to go on to end where no ground is that low.</summary>
    /// <param name="basins">The cells of all basins under the sea's level.</param>
    public IReadOnlyList<(List<int> Cells, bool IsReached)> PiecesAbout(IEnumerable<int> basins)
    {
        foreach (var start in basins)
        {
            if (!_pieceOf.ContainsKey(start))
            {
                Take(start);
            }
        }

        Grow();
        return _pieces;
    }

    private void Take(int start)
    {
        var (piece, cells, isReached) = (_pieces.Count, new List<int> { start }, false);
        _pieceOf.Add(start, piece);
        for (var k = 0; k < cells.Count; k++)
        {
            // Once it is the sea's, only the basins that hang together count.
            if (isReached && _kindOf(cells[k]) != LowKind.Basin)
            {
                continue;
            }

            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (_fine.Neighbour(cells[k], slot) is not (>= 0 and var other))
                {
                    continue;
                }

                if (_pieceOf.TryGetValue(other, out var known))
                {
                    isReached |= known != piece && _pieces[known].IsReached;
                    continue;
                }

                var kind = _kindOf(other);
                isReached |= kind == LowKind.Sea;
                if (kind is LowKind.Low or LowKind.Basin)
                {
                    _pieceOf.Add(other, piece);
                    cells.Add(other);
                }
            }
        }

        _pieces.Add((cells, isReached));
    }

    // What is said of a cell holds to the borders of those around it (LakeField), so the dry pieces end there. Where the ground dips under the sea's level right
    // on such a border a wall would stand, so the piece goes on. Where it comes to the sea like that, the sea gets in.
    private void Grow()
    {
        var (reaches, open) = (new Dictionary<int, int>(), new Queue<int>());
        for (var k = 0; k < _pieces.Count; k++)
        {
            if (!_pieces[k].IsReached)
            {
                foreach (var cell in _pieces[k].Cells)
                {
                    ReachFrom(cell, k);
                }
            }
        }

        while (open.TryDequeue(out var cell))
        {
            var piece = reaches[cell];
            for (var slot = 0; slot < 4 && !_pieces[piece].IsReached; slot++)
            {
                if (_fine.Neighbour(cell, slot) is not (>= 0 and var other) || reaches.ContainsKey(other) || !DipsBetween(cell, other))
                {
                    continue;
                }

                if (IsOpen(other, piece))
                {
                    _pieces[piece] = (_pieces[piece].Cells, true);
                    break;
                }

                // Its reach takes in the one behind the border, which is looked at in its turn.
                _pieces[piece].Cells.Add(cell);
                ReachFrom(cell, piece);
            }
        }

        void ReachFrom(int cell, int piece)
        {
            if (reaches.TryAdd(cell, piece))
            {
                open.Enqueue(cell);
            }

            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (_fine.Neighbour(cell, slot) is >= 0 and var other && reaches.TryAdd(other, piece))
                {
                    open.Enqueue(other);
                }
            }
        }
    }

    // Whether the ground lies under the sea's level, or nearly, anywhere on the border between two cells that touch.
    private bool DipsBetween(int cell, int other)
    {
        // The two corners both have. Beyond a face's edge the other's lie turned, so they are found by how near they are.
        var (face, x, y) = _fine.Place(cell);
        var beside = _fine.Direction(other);
        Span<double3> corners = [CornerAt(face, x, y), CornerAt(face, x + 1, y), CornerAt(face, x, y + 1), CornerAt(face, x + 1, y + 1)];
        corners.Sort((a, b) => double3.Dot(b, beside).CompareTo(double3.Dot(a, beside)));
        for (var k = 0; k <= PointsPerCell; k++)
        {
            if (_heightAt(SphereWays.Unit(corners[0] + ((corners[1] - corners[0]) * ((double)k / PointsPerCell)))) < _dips)
            {
                return true;
            }
        }

        return false;
    }

    private double3 CornerAt(int face, int x, int y) => CubeSphere.Direction(face, (double)x / _fine.Size, (double)y / _fine.Size);

    // Whether a cell that isn't of the piece is the sea or leads there.
    private bool IsOpen(int cell, int piece)
    {
        if (_pieceOf.TryGetValue(cell, out var own))
        {
            return own != piece && _pieces[own].IsReached;
        }

        var kind = _kindOf(cell);
        if (kind != LowKind.Low)
        {
            return kind == LowKind.Sea;
        }

        if (_leads.TryGetValue(cell, out var leads))
        {
            return leads;
        }

        var cells = new List<int> { cell };
        var seen = new HashSet<int> { cell };
        for (var k = 0; k < cells.Count && !leads; k++)
        {
            for (var slot = 0; slot < BodyGrid.Slots && !leads; slot++)
            {
                if (_fine.Neighbour(cells[k], slot) is >= 0 and var other && seen.Add(other))
                {
                    var next = _kindOf(other);
                    leads = next == LowKind.Sea || (_leads.TryGetValue(other, out var known) && known);
                    if (next == LowKind.Low)
                    {
                        cells.Add(other);
                    }
                }
            }
        }

        foreach (var one in cells)
        {
            _leads[one] = leads;
        }

        return leads;
    }
}
