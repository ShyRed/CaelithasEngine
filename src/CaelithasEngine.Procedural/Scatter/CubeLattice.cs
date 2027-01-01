using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Scatter;

/// <summary>
/// A face-wide lattice of cells on the cube-sphere, continued past a face's edges onto the faces beside it, and the
/// lattice's stretch on the unit sphere.
/// </summary>
/// <remarks>
/// <para>
/// A face holds <c>size</c> by <c>size</c> cells along its S2 <c>s</c> and <c>t</c> axes. A cell past one edge folds
/// onto the face across that edge as S2 and <c>NodeId.Neighbour</c> do on the integer lattice: the fold turns the strip
/// past the edge about the edge, so it is an isometry of the lattice and maps cells to whole cells. Past two edges lies
/// the gap at a cube corner, where three faces meet instead of four: no cell is there.
/// </para>
/// <para>
/// The stretch is the lattice's metric on the unit sphere per unit of <c>s</c> and <c>t</c>: S2's quadratic projection
/// composed with the gnomonic map. Its smaller singular value is at least 8/9, reached only at the face corners, and
/// changes by at most 2.67 per unit of <c>s</c>; its area element runs from 8√2/9 (S2's minimum cell area) to 2.636. These
/// bounds were measured on a 4001² grid (<c>docs/research/cpu-scatter.md</c>). Only <c>+ − × ÷</c> and square roots are
/// used, so every machine gets the same bits (ADR 0006).
/// </para>
/// </remarks>
[Deterministic]
internal static class CubeLattice
{
    /// <summary>The smallest stretch anywhere on a face, per unit of <c>s</c>.</summary>
    public const double MinStretch = 8.0 / 9.0;

    /// <summary>A bound on how fast the smallest stretch changes, per unit of <c>s</c>, rounded up from 2.67.</summary>
    public const double StretchSlope = 3.0;

    /// <summary>The largest area element anywhere on a face, rounded up from 2.635799: on a face's diagonals, 0.31 from their ends.</summary>
    public const double MaxArea = 2.6358;

    /// <summary>A whole cell in the fixed-point units of a point's offset inside its cell: 2^20.</summary>
    public const int One = 1 << 20;

    /// <summary>Bits of a frame: the cell's own axes are swapped relative to the caller's.</summary>
    public const int Swap = 1;

    /// <summary>Bits of a frame: the caller's <c>x</c> runs against the cell's own axis.</summary>
    public const int FlipX = 2;

    /// <summary>Bits of a frame: the caller's <c>y</c> runs against the cell's own axis.</summary>
    public const int FlipY = 4;

    /// <summary>
    /// Finds cell <c>(x, y)</c> of <paramref name="face"/>'s lattice, which may lie past one edge, on the face it lies on.
    /// </summary>
    /// <param name="face">The face whose lattice <c>x</c> and <c>y</c> count on.</param>
    /// <param name="x">The cell's column, from −size to 2 · size − 1.</param>
    /// <param name="y">The cell's row, from −size to 2 · size − 1.</param>
    /// <param name="size">Cells along a face's side.</param>
    /// <param name="ownFace">The face the cell lies on.</param>
    /// <param name="ownX">The cell's column on its own face.</param>
    /// <param name="ownY">The cell's row on its own face.</param>
    /// <param name="frame">How a point's offset inside the cell turns from the caller's axes into the cell's own:
    /// <see cref="Swap"/>, <see cref="FlipX"/> and <see cref="FlipY"/> bits, 0 on the caller's own face.</param>
    /// <returns>False past two edges: the gap at a cube corner.</returns>
    public static bool Fold(int face, long x, long y, long size, out int ownFace, out long ownX, out long ownY, out int frame)
    {
        var outX = x < 0 || x >= size;
        var outY = y < 0 || y >= size;
        if (!outX && !outY)
        {
            (ownFace, ownX, ownY, frame) = (face, x, y, 0);
            return true;
        }

        if (outX && outY)
        {
            (ownFace, ownX, ownY, frame) = (face, 0, 0, 0);
            return false;
        }

        // Quarter cells: the face spans −2·size to 2·size and a cell's centre sits at 4x + 2 − 2·size, so the centre
        // nudged a quarter cell along x or y is still inside the cell and past the same edge.
        var half = 2 * size;
        var a = (4 * x) + 2 - half;
        var b = (4 * y) + 2 - half;
        FoldPoint(face, a, b, half, out ownFace, out var a0, out var b0);
        FoldPoint(face, a + 1, b, half, out _, out var ax, out var bx);
        FoldPoint(face, a, b + 1, half, out _, out var ay, out var by);
        ownX = (a0 - 2 + half) / 4;
        ownY = (b0 - 2 + half) / 4;

        // The caller's +x becomes one of the own frame's ±x or ±y, and so does +y.
        frame = 0;
        if (ax == a0)
        {
            frame |= Swap;
            frame |= bx - b0 < 0 ? FlipX : 0;
            frame |= ay - a0 < 0 ? FlipY : 0;
        }
        else
        {
            frame |= ax - a0 < 0 ? FlipX : 0;
            frame |= by - b0 < 0 ? FlipY : 0;
        }

        return true;
    }

    /// <summary>A point's offset inside its cell, in 2^-20 of a cell, turned from its own frame into the caller's.</summary>
    /// <remarks>Exact: a flip takes the offset from the cell's far side, <c>2^20 − u</c>.</remarks>
    public static (int U, int V) ToCaller(int frame, int u, int v)
    {
        var (p, q) = (frame & Swap) != 0 ? (v, u) : (u, v);
        return ((frame & FlipX) != 0 ? One - p : p, (frame & FlipY) != 0 ? One - q : q);
    }

    /// <summary>The face that owns a cube corner: the lowest-numbered of the three faces that meet there.</summary>
    /// <param name="face">One of the faces at the corner.</param>
    /// <param name="highX">The corner is at the face's largest <c>s</c>.</param>
    /// <param name="highY">The corner is at the face's largest <c>t</c>.</param>
    public static int CornerOwner(int face, bool highX, bool highY)
    {
        FaceToCube(face, highX ? 1 : -1, highY ? 1 : -1, 1, out var px, out var py, out var pz);
        return Math.Min(Math.Min(px > 0 ? 0 : 3, py > 0 ? 1 : 4), pz > 0 ? 2 : 5);
    }

    /// <summary>
    /// The lattice's stretch at face coordinates <c>(s, t)</c> on the unit sphere: the smaller singular value, the
    /// area element, and the lengths along <c>s</c> and <c>t</c>, each per unit of <c>s</c> and <c>t</c>.
    /// </summary>
    public static void Stretch(double s, double t, out double min, out double area, out double alongS, out double alongT)
    {
        var u = SToU(s);
        var v = SToU(t);
        var du = s >= 0.5 ? 8 * s / 3 : 8 * (1 - s) / 3;
        var dv = t >= 0.5 ? 8 * t / 3 : 8 * (1 - t) / 3;

        // The gnomonic metric is (ρ²I − wwᵀ) / ρ⁴ with w = (u, v); the projection scales it by du and dv.
        var rho2 = 1 + (u * u) + (v * v);
        var inverse = 1 / (rho2 * rho2);
        var g11 = (1 + (v * v)) * inverse * du * du;
        var g12 = -u * v * inverse * du * dv;
        var g22 = (1 + (u * u)) * inverse * dv * dv;
        var halfTrace = 0.5 * (g11 + g22);
        var determinant = (g11 * g22) - (g12 * g12);
        min = Math.Sqrt(Math.Max(halfTrace - Math.Sqrt(Math.Max((halfTrace * halfTrace) - determinant, 0)), 0));
        area = Math.Sqrt(Math.Max(determinant, 0));
        alongS = Math.Sqrt(g11);
        alongT = Math.Sqrt(g22);
    }

    /// <summary>S2's quadratic <c>STtoUV</c>, as <c>CubeSphere</c> has it.</summary>
    private static double SToU(double s) => s >= 0.5
        ? ((4 * s * s) - 1) * (1.0 / 3.0)
        : (1 - (4 * (1 - s) * (1 - s))) * (1.0 / 3.0);

    /// <summary>Folds a point of <paramref name="face"/>'s plane, past exactly one edge, onto the face it lies on.</summary>
    /// <remarks>
    /// Integer units with the face spanning −<paramref name="half"/> to <paramref name="half"/>: place the point on the
    /// cube's plane, then turn the part past the edge about the edge, so its depth past the edge becomes its depth inside
    /// the next face.
    /// </remarks>
    private static void FoldPoint(int face, long a, long b, long half, out int ownFace, out long ownA, out long ownB)
    {
        FaceToCube(face, a, b, half, out var px, out var py, out var pz);
        var crossed = Math.Abs(px) > half ? 0 : Math.Abs(py) > half ? 1 : 2;
        var old = face % 3;
        var oldValue = Get(old, px, py, pz);
        var crossedValue = Get(crossed, px, py, pz);
        var depth = Math.Abs(crossedValue) - half;
        Set(old, oldValue > 0 ? half - depth : depth - half, ref px, ref py, ref pz);
        Set(crossed, crossedValue > 0 ? half : -half, ref px, ref py, ref pz);
        ownFace = crossedValue > 0 ? crossed : crossed + 3;
        CubeToFace(ownFace, px, py, pz, out ownA, out ownB);
    }

    private static long Get(int axis, long x, long y, long z) => axis == 0 ? x : axis == 1 ? y : z;

    private static void Set(int axis, long value, ref long x, ref long y, ref long z)
    {
        if (axis == 0)
        {
            x = value;
        }
        else if (axis == 1)
        {
            y = value;
        }
        else
        {
            z = value;
        }
    }

    /// <summary>S2's <c>FaceUVtoXYZ</c> on the integer lattice, with <paramref name="one"/> standing for 1.</summary>
    private static void FaceToCube(int face, long u, long v, long one, out long x, out long y, out long z)
    {
        (x, y, z) = face switch
        {
            0 => (one, u, v),
            1 => (-u, one, v),
            2 => (-u, -v, one),
            3 => (-one, -v, -u),
            4 => (v, -one, -u),
            _ => (v, u, -one),
        };
    }

    /// <summary>The inverse of <see cref="FaceToCube"/> for a point on the face's plane.</summary>
    private static void CubeToFace(int face, long x, long y, long z, out long u, out long v)
    {
        (u, v) = face switch
        {
            0 => (y, z),
            1 => (-x, z),
            2 => (-x, -y),
            3 => (-z, -y),
            4 => (-z, x),
            _ => (y, x),
        };
    }
}
