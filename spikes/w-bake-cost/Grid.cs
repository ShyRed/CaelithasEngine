using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe.Surfaces;

namespace WBakeCost;

/// <summary>The cells of a whole body, 6 × N², and what depends on N alone: made once per process and size.</summary>
[Deterministic]
internal sealed class Grid
{
    /// <summary>Neighbour slots: the four edge neighbours first, then the four diagonal ones.</summary>
    public const int East = 0, West = 1, North = 2, South = 3, Slots = 8;

    /// <summary>The whole sphere in area units.</summary>
    public const double UnitsPerSphere = 1L << 36;

    private static readonly int[] StepI = [1, -1, 0, 0, 1, -1, 1, -1];
    private static readonly int[] StepJ = [0, 0, 1, -1, 1, 1, -1, -1];

    // Across a face's edge (indexed face * 4 + slot): the neighbouring face, its edge, and whether the edge runs the
    // other way there.
    private readonly (int Face, int Slot, bool Flipped)[] _across = new (int, int, bool)[24];

    public Grid(int n, Team team)
    {
        N = n;
        Cells = 6 * n * n;
        Direction = new double3[Cells];
        Neighbour = new int[Cells * Slots];
        InverseDistance = new float[Cells * Slots];
        Area = new int[Cells];
        EdgeEast = new float[Cells * 4];
        EdgeNorth = new float[Cells * 4];
        EdgeLatitude = new float[Cells * 4];
        Latitude = new float[Cells];
        JoinFaces();
        team.For(Cells, 2048, (from, to) =>
        {
            for (var c = from; c < to; c++)
            {
                Direction[c] = CubeSphere.Direction(Face(c), (Column(c) + 0.5) / N, (Row(c) + 0.5) / N);
            }
        });
        team.For(Cells, 1024, (from, to) =>
        {
            for (var c = from; c < to; c++)
            {
                Fill(c);
            }
        });
    }

    public int N { get; }

    public int Cells { get; }

    public double3[] Direction { get; }

    /// <summary>Eight cell indices a cell; −1 where a cube's corner has no diagonal cell.</summary>
    public int[] Neighbour { get; }

    /// <summary>One over the straight distance to each neighbour, on a unit sphere.</summary>
    public float[] InverseDistance { get; }

    /// <summary>Solid angle in whole units of 4π / 2^36, so areas add without rounding, in any order.</summary>
    public int[] Area { get; }

    /// <summary>Each of the four edges' outward normal times its length, along the local east. A neighbour holds the
    /// exact negative, so whatever flows out of one cell flows into the other.</summary>
    public float[] EdgeEast { get; }

    /// <summary>The same along the local north.</summary>
    public float[] EdgeNorth { get; }

    /// <summary>The latitude at each edge's middle, in degrees.</summary>
    public float[] EdgeLatitude { get; }

    /// <summary>The latitude at each cell's centre, in degrees.</summary>
    public float[] Latitude { get; }

    public int Face(int cell) => cell / (N * N);

    public int Column(int cell) => cell % N;

    public int Row(int cell) => cell / N % N;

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
        East => (CubeSphere.Direction(face, 1, 0), CubeSphere.Direction(face, 1, 1)),
        West => (CubeSphere.Direction(face, 0, 0), CubeSphere.Direction(face, 0, 1)),
        North => (CubeSphere.Direction(face, 0, 1), CubeSphere.Direction(face, 1, 1)),
        _ => (CubeSphere.Direction(face, 0, 0), CubeSphere.Direction(face, 1, 0)),
    };

    private int Find(int face, int i, int j)
    {
        var insideI = (uint)i < (uint)N;
        var insideJ = (uint)j < (uint)N;
        if (insideI && insideJ)
        {
            return (((face * N) + j) * N) + i;
        }

        if (!insideI && !insideJ)
        {
            return -1;
        }

        var slot = insideJ ? (i < 0 ? West : East) : (j < 0 ? South : North);
        var along = insideJ ? j : i;
        var (other, edge, flipped) = _across[(face * 4) + slot];
        along = flipped ? N - 1 - along : along;
        return edge switch
        {
            East => Find(other, N - 1, along),
            West => Find(other, 0, along),
            North => Find(other, along, N - 1),
            _ => Find(other, along, 0),
        };
    }

    private void Fill(int c)
    {
        var face = Face(c);
        var i = Column(c);
        var j = Row(c);
        var here = Direction[c];
        Latitude[c] = (float)Degrees(here.Z);
        for (var k = 0; k < Slots; k++)
        {
            var n = Find(face, i + StepI[k], j + StepJ[k]);
            Neighbour[(c * Slots) + k] = n;
            if (n >= 0)
            {
                var d = Direction[n] - here;
                InverseDistance[(c * Slots) + k] = (float)(1 / Math.Sqrt(Dot(d, d)));
            }
        }

        var sw = CubeSphere.Direction(face, (double)i / N, (double)j / N);
        var se = CubeSphere.Direction(face, (i + 1.0) / N, (double)j / N);
        var nw = CubeSphere.Direction(face, (double)i / N, (j + 1.0) / N);
        var ne = CubeSphere.Direction(face, (i + 1.0) / N, (j + 1.0) / N);
        Area[c] = (int)Math.Floor(((SolidAngle(sw, se, ne) + SolidAngle(sw, ne, nw)) / (4 * Math.PI) * UnitsPerSphere) + 0.5);

        Edge(c, East, se, ne, here);
        Edge(c, West, nw, sw, here);
        Edge(c, North, ne, nw, here);
        Edge(c, South, sw, se, here);
    }

    private void Edge(int c, int slot, double3 a, double3 b, double3 centre)
    {
        // Both cells of an edge see the same two corners, in swapped order at most, so the terms agree to the bit.
        var normal = Cross(a, b);
        if (Dot(normal, centre) > 0)
        {
            normal = new double3(-normal.X, -normal.Y, -normal.Z);
        }

        var middle = a + b;
        var length = Math.Sqrt(Dot(middle, middle));
        var x = middle.X / length;
        var y = middle.Y / length;
        var z = middle.Z / length;
        var ring = Math.Sqrt((x * x) + (y * y));
        var east = ring > 0 ? ((normal.Y * x) - (normal.X * y)) / ring : 0;
        var north = ring > 0 ? (normal.Z * ring) - (((normal.X * x) + (normal.Y * y)) * z / ring) : 0;
        EdgeEast[(c * 4) + slot] = (float)east;
        EdgeNorth[(c * 4) + slot] = (float)north;
        EdgeLatitude[(c * 4) + slot] = (float)Degrees(z);
    }

    private static double Degrees(double sine) => DetMath.Asin(Math.Min(1, Math.Max(-1, sine))) * (180 / Math.PI);

    // Van Oosterom and Strackee's solid angle of a triangle of unit vectors.
    private static double SolidAngle(double3 a, double3 b, double3 c)
    {
        var volume = Math.Abs(Dot(a, Cross(b, c)));
        return 2 * DetMath.Atan2(volume, 1 + Dot(a, b) + Dot(b, c) + Dot(c, a));
    }

    internal static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    internal static double3 Cross(double3 a, double3 b) =>
        new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));
}
