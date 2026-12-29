using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Universe.Surfaces;

/// <summary>
/// The cube-to-sphere mapping every Surface shares: S2's six faces and its quadratic projection, in direction space.
/// </summary>
/// <remarks>
/// <para>
/// Face coordinates <c>(s, t)</c> run from 0 to 1 across a face. The quadratic projection bends them to cube
/// coordinates <c>(u, v)</c> in −1 to 1, S2's face table places those on the cube, and the result is normalised.
/// Nodes of one level differ in area by at most 2.08 times (<c>docs/research/cube-sphere-lod.md</c>). Only
/// <c>+ − × ÷</c> and square roots are used, so every machine gets the same bits (ADR 0006). The formulas are S2's
/// (Apache-2.0), restated; no S2 code is copied.
/// </para>
/// <para>
/// Shared edge and corner vertices come out bit-identical from every Node and face that touches them, by one canonical
/// route: lattice indices become exact binary fractions, the projection is odd about the face centre
/// (<c>u(1 − s) = −u(s)</c> to the bit), the face table only permutes and negates, and the length sums the axes in
/// x, y, z order. Negative zeros are made positive.
/// </para>
/// </remarks>
[Deterministic]
public static class CubeSphere
{
    private const double Third = 1.0 / 3.0;

    /// <summary>
    /// Bounds the first derivative of <see cref="Direction"/> along any unit step in face coordinates: a direction
    /// moves at most this many radians per unit of <c>(s, t)</c>.
    /// </summary>
    /// <remarks>Measured by finite differences at 1.7244, at a face's corners; with the next constant it bounds how
    /// far a Surface's drawn grid bends away from its ground (<see cref="ISurface.LevelError"/>).</remarks>
    public const double FaceStretch = 1.73;

    /// <summary>
    /// Bounds the second derivative of <see cref="Direction"/> along any straight line in face coordinates, per unit of
    /// <c>(s, t)</c> squared, on either side of the face's centre lines, where the projection's curvature jumps.
    /// </summary>
    /// <remarks>Measured by finite differences at 3.343.</remarks>
    public const double FaceBend = 3.4;

    /// <summary>The unit direction at face coordinates <paramref name="s"/>, <paramref name="t"/> (0 to 1) of a face.</summary>
    public static double3 Direction(int face, double s, double t) => FaceToSphere(face, SToU(s), SToU(t));

    /// <summary>
    /// The unit direction of vertex <c>(i, j)</c> of a Node's grid of <paramref name="quads"/> by
    /// <paramref name="quads"/> quads; <c>i</c> and <c>j</c> run from 0 to <paramref name="quads"/>.
    /// </summary>
    /// <remarks>Neighbouring Nodes, at any level and on any face, get the same bits for the vertices they share.</remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="quads"/> is not a power of two up to 2^20, or a
    /// vertex is outside the grid.</exception>
    public static double3 LatticeDirection(NodeId node, int i, int j, int quads)
    {
        if (quads <= 0 || quads > 1 << 20 || (quads & (quads - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(quads), quads, "Expected a power of two up to 2^20.");
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)i, (uint)quads, nameof(i));
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)j, (uint)quads, nameof(j));

        return Lattice(node, i, j, quads);
    }

    /// <summary>The face a direction falls on, and its face coordinates there.</summary>
    /// <remarks>The face is the largest axis, as in S2. An exact tie goes to the lower axis, unlike S2; only
    /// directions exactly on a face edge tie.</remarks>
    public static int FaceOf(double3 direction, out double s, out double t)
    {
        var ax = Math.Abs(direction.X);
        var ay = Math.Abs(direction.Y);
        var az = Math.Abs(direction.Z);
        int face;
        double u;
        double v;
        if (ax >= ay && ax >= az)
        {
            face = direction.X >= 0 ? 0 : 3;
            (u, v) = face == 0 ? (direction.Y / ax, direction.Z / ax) : (-direction.Z / ax, -direction.Y / ax);
        }
        else if (ay >= az)
        {
            face = direction.Y >= 0 ? 1 : 4;
            (u, v) = face == 1 ? (-direction.X / ay, direction.Z / ay) : (-direction.Z / ay, direction.X / ay);
        }
        else
        {
            face = direction.Z >= 0 ? 2 : 5;
            (u, v) = face == 2 ? (-direction.X / az, -direction.Y / az) : (direction.Y / az, direction.X / az);
        }

        s = UToS(u);
        t = UToS(v);
        return face;
    }

    /// <summary>The Node of a level that contains a direction.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="level"/> is outside 0 to
    /// <see cref="NodeId.MaxLevel"/>.</exception>
    public static NodeId NodeAt(double3 direction, int level)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)level, (uint)NodeId.MaxLevel, nameof(level));
        var face = FaceOf(direction, out var s, out var t);
        var size = 1L << level;
        return new NodeId(face, level, Column(s, size), Column(t, size));
    }

    /// <summary>The mean Node side of the level that things stand on is at most this, in metres.</summary>
    public const double ContactNodeSide = 128;

    /// <summary>The Node level that things stand on, on a body of <paramref name="radius"/> metres: the coarsest, from 1,
    /// whose mean Node side is at most <see cref="ContactNodeSide"/>. Level 17, 76 m, on an Earth-sized body.</summary>
    /// <remarks>Whoever places things on the ground, collides with it or draws it under them uses this one level, or feet
    /// and trunks part from the ground that is seen. It never depends on the Graphics Quality.</remarks>
    public static int ContactLevel(double radius)
    {
        var level = 1;
        while (level < NodeId.MaxLevel && Math.PI / 2 * radius / (1L << level) > ContactNodeSide)
        {
            level++;
        }

        return level;
    }

    /// <summary>A conservative bounding sphere around a Node's ground on a body of <paramref name="radius"/> metres.</summary>
    /// <remarks>
    /// A Node's edges are great-circle arcs, so the direction farthest from any direction inside it is a corner. The
    /// sphere's centre sits on the mean of the corner directions, halfway along the ground's extent there.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The height range is empty, or its lowest ground is not above the
    /// body's centre.</exception>
    public static NodeBounds Bounds(NodeId node, double radius, HeightRange heights)
    {
        CheckHeights(heights, radius);
        var (centre, radiusSquared) = Sphere(
            Lattice(node, 0, 0, 1),
            Lattice(node, 1, 0, 1),
            Lattice(node, 0, 1, 1),
            Lattice(node, 1, 1, 1),
            radius + heights.Min,
            radius + heights.Max);
        return new NodeBounds(centre, Math.Sqrt(radiusSquared));
    }

    /// <summary>
    /// The centre and squared radius of the bounding sphere around the ground between radii <paramref name="near"/> and
    /// <paramref name="far"/> in the Node with these corner directions.
    /// </summary>
    internal static (double3 Centre, double RadiusSquared) Sphere(double3 c0, double3 c1, double3 c2, double3 c3, double near, double far)
    {
        var sum = c0 + c1 + c2 + c3;
        var axis = sum * (1 / Math.Sqrt(Dot(sum, sum)));
        var minDot = Math.Min(Math.Min(Dot(axis, c0), Dot(axis, c1)), Math.Min(Dot(axis, c2), Dot(axis, c3)));

        // From a point at `along` on the axis, ground at radius r and angle a lies at squared distance
        // r² + along² − 2·r·along·cos a: largest at the widest angle and at the nearest or farthest radius.
        var along = 0.5 * ((near * minDot) + far);
        var toNear = (near * near) + (along * along) - (2 * near * along * minDot);
        var toFar = (far * far) + (along * along) - (2 * far * along * minDot);
        return (axis * along, Math.Max(0, Math.Max(toNear, toFar)));
    }

    /// <summary>Throws unless <paramref name="heights"/> is a range whose lowest ground is above the body's centre.</summary>
    internal static void CheckHeights(HeightRange heights, double radius)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(heights.Max, heights.Min, nameof(heights));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radius + heights.Min, nameof(heights));
    }

    internal static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    /// <summary><see cref="LatticeDirection"/> without its checks.</summary>
    internal static double3 Lattice(NodeId node, int i, int j, int quads)
    {
        // Numerators and the power-of-two scale are exact, so s and t are exact binary fractions.
        var scale = 1.0 / ((long)quads << node.Level);
        var s = (((long)node.X * quads) + i) * scale;
        var t = (((long)node.Y * quads) + j) * scale;
        return Direction(node.Face, s, t);
    }

    private static int Column(double s, long size) => (int)Math.Clamp((long)Math.Floor(s * size), 0, size - 1);

    /// <summary>S2's quadratic <c>STtoUV</c>, odd about <c>s = 0.5</c> to the bit for exact <paramref name="s"/>.</summary>
    private static double SToU(double s) => s >= 0.5
        ? ((4 * s * s) - 1) * Third
        : (1 - (4 * (1 - s) * (1 - s))) * Third;

    /// <summary>S2's quadratic <c>UVtoST</c>.</summary>
    private static double UToS(double u) => u >= 0
        ? 0.5 * Math.Sqrt(1 + (3 * u))
        : 1 - (0.5 * Math.Sqrt(1 - (3 * u)));

    /// <summary>S2's <c>FaceUVtoXYZ</c>, normalised in x, y, z order.</summary>
    private static double3 FaceToSphere(int face, double u, double v)
    {
        var (x, y, z) = face switch
        {
            0 => (1.0, u, v),
            1 => (-u, 1.0, v),
            2 => (-u, -v, 1.0),
            3 => (-1.0, -v, -u),
            4 => (v, -1.0, -u),
            _ => (v, u, -1.0),
        };

        var scale = 1 / Math.Sqrt((x * x) + (y * y) + (z * z));

        // Adding +0.0 turns a negative zero positive, so a vertex on a zero plane has one bit pattern from every face.
        return new double3((x * scale) + 0.0, (y * scale) + 0.0, (z * scale) + 0.0);
    }
}
