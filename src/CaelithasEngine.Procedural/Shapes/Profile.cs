using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>
/// A flat outline with holes, given depth by <see cref="MeshDraft.Extrude"/>: a wall with a window, a board, a plate. Its edges are exact, and a
/// curve stays one: a coarser Detail Level cuts it into fewer pieces.
/// </summary>
/// <remarks>
/// It lies in x and y, +Y up. Every decision about it is made on whole numbers, in 65,536 steps over its longer side, so the same outline gives
/// the same triangles and the same collider on every machine. Immutable.
/// </remarks>
/// <example>
/// <code>
/// var wall = Profile.Rectangle(4, 3).Hole(Profile.Arch(0.9f, 1.4f), new(1.2f, 1)).Hole(Profile.Circle(0.2f), new(-1, 2.2f));
/// mesh.Extrude(wall, depth: 0.4f, bevel: 0.01f);
/// PhysicsDescription solid = wall.Physics(depth: 0.4f, density: 2_200);
/// </code>
/// </example>
[Deterministic]
public sealed class Profile
{
    // The outline first, then each hole; every one with its inside on the left, so a hole is walked the other way when it is used.
    private readonly Corner[][] _outlines;

    private Profile(Corner[][] outlines) => _outlines = outlines;

    /// <summary>A rectangle that stands on y = 0, its middle at x = 0.</summary>
    /// <param name="width">Along x, in metres.</param>
    /// <param name="height">Along y.</param>
    /// <exception cref="ArgumentOutOfRangeException">A size is not above zero.</exception>
    public static Profile Rectangle(float width, float height)
    {
        Above(width, nameof(width));
        Above(height, nameof(height));
        var half = width / 2.0;
        return new([[new(-half, 0), new(half, 0), new(half, height), new(-half, height)]]);
    }

    /// <summary>A circle about (0, 0).</summary>
    /// <param name="radius">In metres.</param>
    /// <exception cref="ArgumentOutOfRangeException">The radius is not above zero.</exception>
    public static Profile Circle(float radius)
    {
        Above(radius, nameof(radius));
        double r = radius;
        const double Quarter = Math.PI / 2;
        return new([[new(r, 0, Quarter, r), new(0, r, Quarter, r), new(-r, 0, Quarter, r), new(0, -r, Quarter, r)]]);
    }

    /// <summary>A doorway's form: straight up from y = 0, with half a circle on top, its middle at x = 0.</summary>
    /// <param name="width">Along x, in metres.</param>
    /// <param name="height">Up to the crown; half the width at least.</param>
    /// <exception cref="ArgumentOutOfRangeException">A size is not above zero, or it is lower than its half circle.</exception>
    public static Profile Arch(float width, float height)
    {
        Above(width, nameof(width));
        var half = width / 2.0;
        if (!(height > half) || !float.IsFinite(height))
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, $"An arch {width} m wide has half a circle of {half} m on top; make it higher than that.");
        }

        return new([[new(-half, 0), new(half, 0), new(half, height - half, Math.PI / 2, half), new(0, height, Math.PI / 2, half), new(-half, height - half)]]);
    }

    /// <summary>An outline of straight lines through these points, closed from the last to the first.</summary>
    /// <param name="points">Three or more, either way round.</param>
    /// <exception cref="ArgumentException">There are fewer than three, one isn't finite, or they enclose nothing.</exception>
    public static Profile Polygon(params ReadOnlySpan<Vector2> points)
    {
        if (points.Length < 3)
        {
            throw new ArgumentException($"An outline has three points at least, not {points.Length}.", nameof(points));
        }

        var corners = new Corner[points.Length];
        var area = 0.0;
        for (var i = 0; i < points.Length; i++)
        {
            var (a, b) = (points[i], points[(i + 1) % points.Length]);
            if (!float.IsFinite(a.X + a.Y))
            {
                throw new ArgumentException($"Point {i} is {a}.", nameof(points));
            }

            corners[i] = new(a.X, a.Y);
            area += ((double)a.X * b.Y) - ((double)b.X * a.Y);
        }

        if (area == 0)
        {
            throw new ArgumentException("The points enclose nothing.", nameof(points));
        }

        if (area < 0)
        {
            Array.Reverse(corners);
        }

        return new([corners]);
    }

    /// <summary>The same with a hole.</summary>
    /// <param name="hole">Its outline.</param>
    /// <param name="at">Where the hole's own (0, 0) comes to lie.</param>
    /// <exception cref="ArgumentException">The hole has holes itself.</exception>
    public Profile Hole(Profile hole, Vector2 at)
    {
        ArgumentNullException.ThrowIfNull(hole);
        if (hole._outlines.Length > 1)
        {
            throw new ArgumentException("A hole has no holes of its own; what stands in it is a Profile for itself.", nameof(hole));
        }

        var moved = new Corner[hole._outlines[0].Length];
        for (var i = 0; i < moved.Length; i++)
        {
            var corner = hole._outlines[0][i];
            moved[i] = corner with { X = corner.X + at.X, Y = corner.Y + at.Y };
        }

        return new([.. _outlines, moved]);
    }

    /// <summary>The most vertices <see cref="MeshDraft.Extrude"/> makes of it.</summary>
    /// <param name="error">As there.</param>
    public int MaxVertices(float error) => 14 * Pieces(error);

    /// <summary>The most triangles.</summary>
    /// <param name="error">As there.</param>
    public int MaxTriangles(float error) => (8 * Pieces(error)) + (4 * _outlines.Length);

    /// <summary>Its colliders and its mass when it is given depth: one convex hull for each of the few convex pieces it falls into.</summary>
    /// <remarks>The same bits on every machine. The mesh and this lie in the same place: the middle of the depth at z = 0.</remarks>
    /// <param name="depth">How deep it is, along z, in metres.</param>
    /// <param name="density">Kilograms per cubic metre; 0 for a thing that never moves.</param>
    /// <param name="error">How far a curve's pieces may lie off it, in metres.</param>
    /// <exception cref="ArgumentException">Its lines cross, or a hole touches another or the outline.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The depth is not above zero, or the density or the error is negative.</exception>
    public PhysicsDescription Physics(float depth, double density, float error = 0.01f)
    {
        Above(depth, nameof(depth));
        if (!(density >= 0) || !double.IsFinite(density))
        {
            throw new ArgumentOutOfRangeException(nameof(density), density, "Density is kilograms per cubic metre, finite and not negative.");
        }

        return ProfileMesher.Of(this, error).Physics(depth, density);
    }

    // How many straight pieces all of its outlines have at an error.
    private int Pieces(float error)
    {
        Error(error);
        var pieces = 0;
        foreach (var outline in _outlines)
        {
            foreach (var corner in outline)
            {
                pieces += corner.Pieces(error);
            }
        }

        return pieces;
    }

    /// <summary>
    /// Its outlines as straight pieces, one after the other: the outer one to the left of the way, holes to the right. A hole no larger than
    /// twice the error is left out.
    /// </summary>
    internal void Flatten(float error, List<Piece> pieces, List<int> ends)
    {
        Error(error);
        for (var k = 0; k < _outlines.Length; k++)
        {
            var outline = _outlines[k];
            var (from, isHole) = (pieces.Count, k > 0);
            var (minX, minY, maxX, maxY) = (double.MaxValue, double.MaxValue, double.MinValue, double.MinValue);
            for (var i = 0; i < outline.Length; i++)
            {
                var corner = outline[i];
                var next = outline[(i + 1) % outline.Length];
                var count = corner.Pieces(error);
                var (cx, cy) = corner.Centre(next);
                for (var j = 0; j < count; j++)
                {
                    var (x, y, nx, ny) = corner.At(next, cx, cy, j / (double)count);
                    var (_, _, mx, my) = corner.At(next, cx, cy, (j + 1) / (double)count);
                    pieces.Add(new Piece(x, y, nx, ny, mx, my));
                    (minX, minY, maxX, maxY) = (Math.Min(minX, x), Math.Min(minY, y), Math.Max(maxX, x), Math.Max(maxY, y));
                }
            }

            if (isHole && Math.Max(maxX - minX, maxY - minY) <= 2.0 * error)
            {
                pieces.RemoveRange(from, pieces.Count - from);
                continue;
            }

            if (isHole)
            {
                Turn(pieces, from);
            }

            ends.Add(pieces.Count);
        }
    }

    // The same outline the other way round; what was outside is inside.
    private static void Turn(List<Piece> pieces, int from)
    {
        var count = pieces.Count - from;
        var turned = new Piece[count];
        for (var i = 0; i < count; i++)
        {
            // The piece that ran from i to the next now begins at the next.
            var piece = pieces[from + count - 1 - i];
            var next = pieces[from + ((count - i) % count)];
            turned[i] = new Piece(next.X, next.Y, -piece.ToX, -piece.ToY, -piece.FromX, -piece.FromY);
        }

        for (var i = 0; i < count; i++)
        {
            pieces[from + i] = turned[i];
        }
    }

    private static void Above(float size, string name)
    {
        if (!(size > 0) || !float.IsFinite(size))
        {
            throw new ArgumentOutOfRangeException(name, size, "A size is above zero, in metres.");
        }
    }

    private static void Error(float error)
    {
        if (!(error >= 1e-5f) || !float.IsFinite(error))
        {
            throw new ArgumentOutOfRangeException(nameof(error), error, "How far a curve's pieces may lie off it is a hundredth of a millimetre at least, in metres.");
        }
    }

    /// <summary>A straight piece of an outline: where it begins, and which way is out at its beginning and its end, as the curve it is cut from has it.</summary>
    internal readonly record struct Piece(double X, double Y, double FromX, double FromY, double ToX, double ToY);

    // A corner, and how the line runs on from it: straight, or round by an angle to the left.
    private readonly record struct Corner(double X, double Y, double Sweep = 0, double Radius = 0)
    {
        public (double X, double Y) Centre(Corner next)
        {
            if (Sweep == 0)
            {
                return (0, 0);
            }

            // Half the chord over the tangent of half the angle is how far to the left of its middle the centre lies.
            var (dx, dy) = ((next.X - X) / 2, (next.Y - Y) / 2);
            var far = DetMath.Cos(Sweep / 2) / DetMath.Sin(Sweep / 2);
            return (X + dx - (dy * far), Y + dy + (dx * far));
        }

        // An arc's middle lies r θ² / 8 off its chord.
        public int Pieces(float error) => Sweep == 0 ? 1 : Math.Max(1, (int)Math.Ceiling(Sweep / Math.Sqrt(8 * error / Radius)));

        // Where a share of the way lies, and which way is out there.
        public (double X, double Y, double OutX, double OutY) At(Corner next, double cx, double cy, double share)
        {
            if (Sweep == 0)
            {
                var (dx, dy) = (next.X - X, next.Y - Y);
                var length = Math.Sqrt((dx * dx) + (dy * dy));
                return (X + (share * dx), Y + (share * dy), dy / length, -dx / length);
            }

            var (rx, ry) = (X - cx, Y - cy);
            var (cos, sin) = (DetMath.Cos(share * Sweep), DetMath.Sin(share * Sweep));
            var (px, py) = ((rx * cos) - (ry * sin), (rx * sin) + (ry * cos));
            var radius = Math.Sqrt((rx * rx) + (ry * ry));
            return (cx + px, cy + py, px / radius, py / radius);
        }
    }
}
