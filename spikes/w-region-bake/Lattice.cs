using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace WBakeCost;

/// <summary>The cells of a whole body, 6 × N², as arithmetic only: nothing is stored a cell, so any N costs nothing.
/// Cell numbers, neighbour slots and areas are those of <see cref="Grid"/>.</summary>
[Deterministic]
internal sealed class Lattice
{
    private static readonly int[] StepI = [1, -1, 0, 0, 1, -1, 1, -1];
    private static readonly int[] StepJ = [0, 0, 1, -1, 1, 1, -1, -1];

    // Across a face's edge (indexed face * 4 + slot): the neighbouring face, its edge, and whether the edge runs the
    // other way there.
    private readonly (int Face, int Slot, bool Flipped)[] _across = new (int, int, bool)[24];

    public Lattice(int n)
    {
        N = n;
        JoinFaces();
    }

    public int N { get; }

    public int Cells => 6 * N * N;

    public int Face(int cell) => cell / (N * N);

    public int Column(int cell) => cell % N;

    public int Row(int cell) => cell / N % N;

    public int Cell(int face, int i, int j) => (((face * N) + j) * N) + i;

    /// <summary>The neighbour in a slot; −1 where a cube's corner has no diagonal cell.</summary>
    public int Neighbour(int cell, int slot) => Find(Face(cell), Column(cell) + StepI[slot], Row(cell) + StepJ[slot]);

    /// <summary>The slot in which <paramref name="cell"/> has <paramref name="other"/>; −1 if they don't touch.</summary>
    public int SlotOf(int cell, int other)
    {
        for (var k = 0; k < Grid.Slots; k++)
        {
            if (Neighbour(cell, k) == other)
            {
                return k;
            }
        }

        return -1;
    }

    public double3 Direction(int cell) => CubeSphere.Direction(Face(cell), (Column(cell) + 0.5) / N, (Row(cell) + 0.5) / N);

    public int CellAt(double3 direction)
    {
        var face = CubeSphere.FaceOf(direction, out var s, out var t);
        return Cell(face, Math.Clamp((int)(s * N), 0, N - 1), Math.Clamp((int)(t * N), 0, N - 1));
    }

    /// <summary>Solid angle in whole units of 4π / 2^36.</summary>
    public int Area(int cell)
    {
        int face = Face(cell), i = Column(cell), j = Row(cell);
        var sw = CubeSphere.Direction(face, (double)i / N, (double)j / N);
        var se = CubeSphere.Direction(face, (i + 1.0) / N, (double)j / N);
        var nw = CubeSphere.Direction(face, (double)i / N, (j + 1.0) / N);
        var ne = CubeSphere.Direction(face, (i + 1.0) / N, (j + 1.0) / N);
        return (int)Math.Floor(((Grid.SolidAngle(sw, se, ne) + Grid.SolidAngle(sw, ne, nw)) / (4 * Math.PI) * Grid.UnitsPerSphere) + 0.5);
    }

    private void JoinFaces()
    {
        for (var a = 0; a < 24; a++)
        {
            var (from, to) = Ends(a / 4, a % 4);
            for (var b = 0; b < 24; b++)
            {
                var (otherFrom, otherTo) = Ends(b / 4, b % 4);
                if (a / 4 != b / 4 && ((Same(from, otherFrom) && Same(to, otherTo)) || (Same(from, otherTo) && Same(to, otherFrom))))
                {
                    _across[a] = (b / 4, b % 4, Same(from, otherTo));
                }
            }
        }
    }

    // CubeSphere gives a shared corner the same bits from every face, so equality is exact.
    private static bool Same(double3 a, double3 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;

    private static (double3 From, double3 To) Ends(int face, int slot) => slot switch
    {
        Grid.East => (CubeSphere.Direction(face, 1, 0), CubeSphere.Direction(face, 1, 1)),
        Grid.West => (CubeSphere.Direction(face, 0, 0), CubeSphere.Direction(face, 0, 1)),
        Grid.North => (CubeSphere.Direction(face, 0, 1), CubeSphere.Direction(face, 1, 1)),
        _ => (CubeSphere.Direction(face, 0, 0), CubeSphere.Direction(face, 1, 0)),
    };

    private int Find(int face, int i, int j)
    {
        var insideI = (uint)i < (uint)N;
        var insideJ = (uint)j < (uint)N;
        if (insideI && insideJ)
        {
            return Cell(face, i, j);
        }

        if (!insideI && !insideJ)
        {
            return -1;
        }

        var slot = insideJ ? (i < 0 ? Grid.West : Grid.East) : (j < 0 ? Grid.South : Grid.North);
        var along = insideJ ? j : i;
        var (other, edge, flipped) = _across[(face * 4) + slot];
        along = flipped ? N - 1 - along : along;
        return edge switch
        {
            Grid.East => Cell(other, N - 1, along),
            Grid.West => Cell(other, 0, along),
            Grid.North => Cell(other, along, N - 1),
            _ => Cell(other, along, 0),
        };
    }
}
