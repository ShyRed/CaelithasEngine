using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>For each cell the nearest of some points, such as those on the plates' borders, carried from cell to cell.</summary>
/// <remarks>
/// <para>
/// Cells settle in rings of growing distance. The distance is always the straight chord to the point, never a sum of steps, so
/// it doesn't follow the grid's axes and is the same on either side of a cube face's edge. A cell that turns out nearer than
/// the ring that is open is taken up again in that ring. Ties go to the point listed first.
/// </para>
/// <para>Serial, with a pause point every few thousand cells: about 40 ns a cell. One search after another shares its
/// working memory.</para>
/// </remarks>
/// <param name="grid">The whole body.</param>
/// <param name="directions">Each cell's middle.</param>
/// <param name="context">For the working memory and the pause points.</param>
[Deterministic]
internal sealed class NearestEdge(BodyGrid grid, ReadOnlyMemory<double3> directions, GenContext context)
{
    /// <summary>The chord given when there is no point at all: farther than any place on the sphere.</summary>
    public const float None = 4;

    private const int CellsBetweenPauses = 4096;

    // Rings half a cell wide; a chord is at most 2.
    private readonly Memory<int> _first = context.Rent<int>((4 * grid.Size) + 2);
    private readonly Memory<int> _next = context.Rent<int>(grid.Count);
    private readonly Memory<int> _last = context.Rent<int>(grid.Count);
    private readonly Memory<int> _ring = context.Rent<int>(grid.Count);
    private readonly Memory<double> _squared = context.Rent<double>(grid.Count);

    /// <summary>Fills <paramref name="nearest"/> with each cell's point, −1 for none, and <paramref name="distance"/> with the
    /// chord to it.</summary>
    /// <param name="points">The points, on the unit sphere.</param>
    /// <param name="homes">The cell each point belongs to, in rising order.</param>
    /// <param name="nearest">One a cell.</param>
    /// <param name="distance">One a cell.</param>
    public void Find(ReadOnlyMemory<double3> points, ReadOnlyMemory<int> homes, Memory<int> nearest, Memory<float> distance)
    {
        var rings = new Rings
        {
            Scale = 2 * grid.Size,
            Directions = directions.Span,
            Points = points.Span,
            Nearest = nearest.Span,
            Squared = _squared.Span,
            First = _first.Span,
            Next = _next.Span,
            Last = _last.Span,
            Ring = _ring.Span,
        };
        rings.First.Fill(-1);
        rings.Ring.Fill(-1);
        rings.Nearest.Fill(-1);
        rings.Squared.Fill(double.MaxValue);
        var home = homes.Span;
        for (var point = 0; point < home.Length; point++)
        {
            rings.Offer(home[point], point, 0);
        }

        var settled = 0;
        for (var open = 0; open < rings.First.Length; open++)
        {
            while (rings.First[open] is >= 0 and var cell)
            {
                rings.Take(cell);
                for (var slot = 0; slot < BodyGrid.Slots; slot++)
                {
                    var beside = grid.Neighbour(cell, slot);
                    if (beside >= 0)
                    {
                        rings.Offer(beside, rings.Nearest[cell], open);
                    }
                }

                if (++settled % CellsBetweenPauses == 0)
                {
                    context.PausePoint();
                }
            }
        }

        var chord = distance.Span;
        for (var cell = 0; cell < chord.Length; cell++)
        {
            chord[cell] = rings.Nearest[cell] < 0 ? None : (float)Math.Sqrt(rings.Squared[cell]);
        }
    }

    /// <summary>The cells that wait, by distance. Each waits in one ring only, so the lists need no more room than the
    /// cells.</summary>
    private ref struct Rings
    {
        public double Scale;
        public ReadOnlySpan<double3> Directions;
        public ReadOnlySpan<double3> Points;
        public Span<int> Nearest;
        public Span<double> Squared;
        public Span<int> First;
        public Span<int> Next;
        public Span<int> Last;
        public Span<int> Ring;

        /// <summary>Gives a cell a point if that lies nearer than the one it has.</summary>
        public readonly void Offer(int cell, int point, int open)
        {
            var apart = Directions[cell] - Points[point];
            var square = (apart.X * apart.X) + (apart.Y * apart.Y) + (apart.Z * apart.Z);
            if (square > Squared[cell] || (square == Squared[cell] && point >= Nearest[cell]))
            {
                return;
            }

            (Squared[cell], Nearest[cell]) = (square, point);
            if (Ring[cell] >= 0)
            {
                Take(cell);
            }

            var to = Math.Max(open, Math.Min(First.Length - 1, (int)(Math.Sqrt(square) * Scale)));
            var head = First[to];
            (Ring[cell], Next[cell], Last[cell]) = (to, head, -1);
            if (head >= 0)
            {
                Last[head] = cell;
            }

            First[to] = cell;
        }

        public readonly void Take(int cell)
        {
            var (before, after) = (Last[cell], Next[cell]);
            if (before >= 0)
            {
                Next[before] = after;
            }
            else
            {
                First[Ring[cell]] = after;
            }

            if (after >= 0)
            {
                Last[after] = before;
            }

            Ring[cell] = -1;
        }
    }
}
