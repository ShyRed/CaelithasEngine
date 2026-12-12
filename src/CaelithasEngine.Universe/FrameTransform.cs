using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Universe;

/// <summary>Takes points from one Reference Frame to another, in double.</summary>
/// <remarks>
/// <para>
/// Get one from <see cref="ReferenceFrames.Between"/> once per Tick and apply it to every entity: a point is turned
/// into the frames' common ancestor's axes, moved by the offset between the two frames there, and turned into the
/// target's axes: two 3 × 3 rotations and an add, about 3 ns. Keeping the offset in the ancestor's axes makes the way
/// back retrace the way there step for step.
/// </para>
/// <para>
/// It is a value, so a worker thread may use a copy. Any Sectors between the frames are folded into the offset, which
/// is exact below Galaxy scale; use <see cref="ReferenceFrames.Convert"/> to keep whole Sectors.
/// </para>
/// </remarks>
[Deterministic]
public readonly struct FrameTransform
{
    private readonly Rotation3 _up;
    private readonly double3 _shift;
    private readonly Rotation3 _down;

    internal FrameTransform(in Rotation3 up, double3 shift, in Rotation3 down)
    {
        _up = up;
        _shift = shift;
        _down = down;
    }

    /// <summary>The transform that leaves every point where it is.</summary>
    public static FrameTransform Identity => new(Rotation3.Identity, default, Rotation3.Identity);

    /// <summary>The point in the target frame, for a point in the source frame.</summary>
    [HotPath]
    public double3 Apply(double3 point) => _down.Apply(_up.Apply(point, _shift), default);

    /// <summary>The direction in the target frame, for a direction in the source frame: rotated, not moved.</summary>
    [HotPath]
    public double3 ApplyDirection(double3 direction) => _down.Apply(_up.Apply(direction, default), default);

    /// <summary>The transform back from the target frame to the source frame.</summary>
    public FrameTransform Inverse() => new(_down.Transpose(), -_shift, _up.Transpose());
}

/// <summary>A 3 × 3 rotation matrix in rows, applied to column vectors. Written out so no step fuses or reorders.</summary>
internal readonly struct Rotation3(double3 row0, double3 row1, double3 row2)
{
    public static Rotation3 Identity => new(double3.UnitX, double3.UnitY, double3.UnitZ);

    public double3 Row0 { get; } = row0;

    public double3 Row1 { get; } = row1;

    public double3 Row2 { get; } = row2;

    /// <summary>The matrix of a quaternion, of any length.</summary>
    /// <remarks>
    /// Each entry is a sum of products over the squared length, worked in twice the precision and rounded once, so the
    /// matrix is orthogonal to about an ulp. Round trips through rotated frames 1e9 m out lost up to 1.2 µm with entries
    /// rounded the plain way, and lose at most 0.34 µm so. The matrix of the conjugate is exactly the transpose.
    /// </remarks>
    public static Rotation3 From(doubleQuat q)
    {
        double w = q.W, x = q.X, y = q.Y, z = q.Z;
        var n = Sum4(w, w, x, x, y, y, z, z, out var nTail);
        return new Rotation3(
            new double3(Over(Sum4(w, w, x, x, -y, y, -z, z, out var t00), t00, n, nTail), Twice(x, y, -w, z, n, nTail), Twice(x, z, w, y, n, nTail)),
            new double3(Twice(x, y, w, z, n, nTail), Over(Sum4(w, w, -x, x, y, y, -z, z, out var t11), t11, n, nTail), Twice(y, z, -w, x, n, nTail)),
            new double3(Twice(x, z, -w, y, n, nTail), Twice(y, z, w, x, n, nTail), Over(Sum4(w, w, -x, x, -y, y, z, z, out var t22), t22, n, nTail)));
    }

    /// <summary><c>this · v + add</c>.</summary>
    public double3 Apply(double3 v, double3 add) => new(Dot(Row0, v, add.X), Dot(Row1, v, add.Y), Dot(Row2, v, add.Z));

    public Rotation3 Transpose() => new(
        new double3(Row0.X, Row1.X, Row2.X),
        new double3(Row0.Y, Row1.Y, Row2.Y),
        new double3(Row0.Z, Row1.Z, Row2.Z));

    // a · b + c in a fixed order, with plain + and *, so every machine gets the same bits. Orthogonal matrices matter
    // more than these roundings: a compensated dot product cost 12 times as much and gained under 0.1 µm at 1e9 m.
    private static double Dot(double3 a, double3 b, double c) => (((a.X * b.X) + (a.Y * b.Y)) + (a.Z * b.Z)) + c;

    // Entries are worked as double-doubles: Dekker's exact products and Knuth's exact sums, plain + and * in a fixed
    // order (no FMA, whose C runtime fallback is wrong on one platform).

    // 2(ab + cd) / n, from a double-double sum.
    private static double Twice(double a, double b, double c, double d, double n, double nTail)
    {
        var head = Sum(Product(a, b, out var e0), Product(c, d, out var e1), out var q);
        return Over(2 * head, 2 * (q + (e0 + e1)), n, nTail);
    }

    // ab + cd + ef + gh as a head and a tail.
    private static double Sum4(double a, double b, double c, double d, double e, double f, double g, double h, out double tail)
    {
        var p0 = Product(a, b, out var e0);
        var p1 = Product(c, d, out var e1);
        var p2 = Product(e, f, out var e2);
        var p3 = Product(g, h, out var e3);
        var s = Sum(p0, p1, out var q1);
        s = Sum(s, p2, out var q2);
        s = Sum(s, p3, out var q3);
        var t = (((e0 + e1) + (e2 + e3)) + ((q1 + q2) + q3));
        var head = Sum(s, t, out tail);
        return head;
    }

    // (head + tail) / (n + nTail), rounded about once.
    private static double Over(double head, double tail, double n, double nTail)
    {
        var quotient = head / n;
        var back = Product(quotient, n, out var backError);
        var remainder = (((head - back) - backError) + tail) - (quotient * nTail);
        return quotient + (remainder / n);
    }

    private static double Product(double a, double b, out double error)
    {
        const double Splitter = 134_217_729; // 2^27 + 1
        var product = a * b;
        var ca = Splitter * a;
        var aHigh = ca - (ca - a);
        var aLow = a - aHigh;
        var cb = Splitter * b;
        var bHigh = cb - (cb - b);
        var bLow = b - bHigh;
        error = (((aHigh * bHigh) - product) + (aHigh * bLow) + (aLow * bHigh)) + (aLow * bLow);
        return product;
    }

    private static double Sum(double a, double b, out double error)
    {
        var sum = a + b;
        var bVirtual = sum - a;
        error = (a - (sum - bVirtual)) + (b - bVirtual);
        return sum;
    }
}
