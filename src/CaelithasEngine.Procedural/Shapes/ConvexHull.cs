using System.Numerics;
using System.Runtime.InteropServices;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>
/// A convex hull of at most a set number of points: an exact incremental hull on 16-bit integer coordinates, farthest
/// point first, then either grown about its centre until it holds every input point or left on the input points.
/// </summary>
/// <remarks>
/// <para>
/// Points are snapped to a 65,536-step grid over their bounding box, so every orientation test is an exact sign of a
/// 64-bit integer determinant: no tolerance, no merged facets, and the same answer on every machine
/// (docs/research/rock-generators.md, section 6). Coplanar points count as inside. Each step adds the point farthest
/// outside a face, as Quickhull and Melax's vertex-limited hull do, and stops once the hull has the most vertices
/// allowed. A stopped hull leaves points outside. A hull that must hold them is scaled about the mean of its vertices by
/// the least factor that brings every input point inside, plus 10 ppm for rounding; one that need not keeps the input
/// points it chose, so it lies inside the true hull.
/// </para>
/// <para>Working memory comes from the scratch; the result is written into the caller's span.</para>
/// </remarks>
[Deterministic]
internal static class ConvexHull
{
    private const double Steps = 65_535;
    private const double Margin = 1e-5;

    // An owner for a point whose face died while the faces were compacted.
    private const int Orphan = -2;

    /// <summary>Builds the hull.</summary>
    /// <param name="points">The points; at least four not in one plane.</param>
    /// <param name="hull">Receives the hull's vertices; its length is the most it may have, at least 4.</param>
    /// <param name="scratch">Working memory.</param>
    /// <param name="triangles">
    /// Receives the hull's triangles, counter-clockwise seen from outside, as indices into <paramref name="hull"/>:
    /// three per face, at most <c>3 (2 h − 4)</c> for <c>h</c> vertices. Empty to skip them.
    /// </param>
    /// <param name="hold">
    /// Whether to grow the hull until it holds every point, for a collider; otherwise its vertices are input points.
    /// </param>
    /// <returns>How many vertices and triangle indices were written.</returns>
    /// <exception cref="InvalidOperationException">The points are all in one plane.</exception>
    public static (int Vertices, int Indices) Build(ReadOnlySpan<Vector3> points, Span<Vector3> hull, GenScratch scratch, Span<int> triangles = default, bool hold = true)
    {
        var n = points.Length;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in points)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }

        var extent = Math.Max(max.X - min.X, Math.Max(max.Y - min.Y, max.Z - min.Z));
        if (!(extent > 0))
        {
            throw new InvalidOperationException("A hull needs points that span a volume.");
        }

        var scale = Steps / extent;
        var q = scratch.Take<Long3>(n);
        for (var i = 0; i < n; i++)
        {
            q[i] = new Long3(Snap(points[i].X, min.X, scale), Snap(points[i].Y, min.Y, scale), Snap(points[i].Z, min.Z, scale));
        }

        // Faces live in one growing list. A step adds one face per horizon edge, and the horizon is a cycle through at
        // most every hull vertex. A step can swallow earlier vertices, so the steps are bounded by the points, not the
        // hull: when the list is full, the live faces move to its front in order, which leaves the result unchanged.
        var faces = scratch.Take<Face>(4 + (hull.Length * hull.Length));
        var remap = scratch.Take<int>(faces.Length);
        var owner = scratch.Take<int>(n);
        var distance = scratch.Take<double>(n);
        var visible = scratch.Take<int>(4 * hull.Length);
        var horizon = scratch.Take<(int A, int B)>(6 * hull.Length);
        var seen = scratch.Take<int>(n);
        var faceCount = Simplex(q, faces);

        for (var i = 0; i < n; i++)
        {
            owner[i] = -1;
            Assign(q, faces, 0, faceCount, i, owner, distance);
        }

        var vertices = 4;
        while (vertices < hull.Length)
        {
            var far = -1;
            for (var i = 0; i < n; i++)
            {
                if (owner[i] >= 0 && (far < 0 || distance[i] > distance[far]))
                {
                    far = i;
                }
            }

            if (far < 0)
            {
                break;
            }

            // The faces the point sees, and the edges where they meet faces it does not.
            var seenCount = 0;
            for (var f = 0; f < faceCount; f++)
            {
                if (faces[f].Alive && faces[f].Above(q[far]) > 0)
                {
                    visible[seenCount++] = f;
                }
            }

            var horizonCount = 0;
            for (var v = 0; v < seenCount; v++)
            {
                ref readonly var face = ref faces[visible[v]];
                for (var e = 0; e < 3; e++)
                {
                    var (a, b) = face.Edge(e);
                    if (!Shared(faces, visible[..seenCount], b, a))
                    {
                        horizon[horizonCount++] = (a, b);
                    }
                }
            }

            for (var v = 0; v < seenCount; v++)
            {
                faces[visible[v]].Alive = false;
            }

            if (faceCount + horizonCount > faces.Length)
            {
                faceCount = Compact(faces[..faceCount], owner, remap);
            }

            var firstNew = faceCount;
            for (var h = 0; h < horizonCount; h++)
            {
                faces[faceCount++] = Face.Through(q, horizon[h].A, horizon[h].B, far);
            }

            owner[far] = -1;
            for (var i = 0; i < n; i++)
            {
                if (owner[i] == Orphan || (owner[i] >= 0 && !faces[owner[i]].Alive))
                {
                    owner[i] = -1;
                    Assign(q, faces, firstNew, faceCount, i, owner, distance);
                }
            }

            vertices = Vertices(faces[..faceCount], seen);
        }

        // The hull's vertices in input order, as grid points.
        Vertices(faces[..faceCount], seen);
        var count = 0;
        double cx = 0, cy = 0, cz = 0;
        for (var i = 0; i < n; i++)
        {
            if (seen[i] > 0)
            {
                seen[count++] = i;
                (cx, cy, cz) = (cx + q[i].X, cy + q[i].Y, cz + q[i].Z);
            }
        }

        (cx, cy, cz) = (cx / count, cy / count, cz / count);

        // The least scale about the centre that holds every point, measured on the unsnapped grid coordinates.
        var grow = 1.0;
        for (var f = 0; hold && f < faceCount; f++)
        {
            ref readonly var face = ref faces[f];
            if (!face.Alive)
            {
                continue;
            }

            var (nx, ny, nz) = ((double)face.N.X, (double)face.N.Y, (double)face.N.Z);
            var a = q[face.A];
            var reach = (nx * (a.X - cx)) + (ny * (a.Y - cy)) + (nz * (a.Z - cz));
            for (var i = 0; i < n; i++)
            {
                var (ux, uy, uz) = ((points[i].X - (double)min.X) * scale, (points[i].Y - (double)min.Y) * scale, (points[i].Z - (double)min.Z) * scale);
                var along = (nx * (ux - cx)) + (ny * (uy - cy)) + (nz * (uz - cz));
                grow = Math.Max(grow, along / reach);
            }
        }

        // Each point's place in the hull, for the triangles.
        var indexCount = 0;
        if (!triangles.IsEmpty)
        {
            for (var k = 0; k < count; k++)
            {
                owner[seen[k]] = k;
            }

            for (var f = 0; f < faceCount; f++)
            {
                if (faces[f].Alive)
                {
                    triangles[indexCount++] = owner[faces[f].A];
                    triangles[indexCount++] = owner[faces[f].B];
                    triangles[indexCount++] = owner[faces[f].C];
                }
            }
        }

        if (!hold)
        {
            for (var k = 0; k < count; k++)
            {
                hull[k] = points[seen[k]];
            }

            return (count, indexCount);
        }

        grow *= 1 + Margin;
        for (var k = 0; k < count; k++)
        {
            var p = q[seen[k]];
            hull[k] = new Vector3(
                (float)(min.X + ((cx + ((p.X - cx) * grow)) / scale)),
                (float)(min.Y + ((cy + ((p.Y - cy) * grow)) / scale)),
                (float)(min.Z + ((cz + ((p.Z - cz) * grow)) / scale)));
        }

        return (count, indexCount);
    }

    private static long Snap(float value, float min, double scale) => (long)Math.Clamp(Math.Floor(((value - (double)min) * scale) + 0.5), 0, Steps);

    // The first tetrahedron: the least and greatest points, the point farthest from their line, and the point farthest
    // from that plane, ties to the lowest index. Faces point outwards.
    private static int Simplex(ReadOnlySpan<Long3> q, Span<Face> faces)
    {
        int i0 = 0, i1 = 0;
        for (var i = 1; i < q.Length; i++)
        {
            i0 = Less(q[i], q[i0]) ? i : i0;
            i1 = Less(q[i1], q[i]) ? i : i1;
        }

        var line = q[i1] - q[i0];
        int i2 = -1;
        var best = 0.0;
        for (var i = 0; i < q.Length; i++)
        {
            var c = Long3.Cross(line, q[i] - q[i0]);
            var size = ((double)c.X * c.X) + ((double)c.Y * c.Y) + ((double)c.Z * c.Z);
            if (size > best)
            {
                (best, i2) = (size, i);
            }
        }

        if (i2 < 0)
        {
            throw new InvalidOperationException("A hull needs points that span a volume; these lie on a line.");
        }

        var normal = Long3.Cross(line, q[i2] - q[i0]);
        int i3 = -1;
        long far = 0;
        for (var i = 0; i < q.Length; i++)
        {
            var d = Math.Abs(Long3.Dot(normal, q[i] - q[i0]));
            if (d > far)
            {
                (far, i3) = (d, i);
            }
        }

        if (i3 < 0)
        {
            throw new InvalidOperationException("A hull needs points that span a volume; these lie in a plane.");
        }

        if (Long3.Dot(normal, q[i3] - q[i0]) > 0)
        {
            (i1, i2) = (i2, i1);
        }

        faces[0] = Face.Through(q, i0, i1, i2);
        faces[1] = Face.Through(q, i0, i3, i1);
        faces[2] = Face.Through(q, i1, i3, i2);
        faces[3] = Face.Through(q, i2, i3, i0);
        return 4;
    }

    private static bool Less(Long3 a, Long3 b) => a.X != b.X ? a.X < b.X : a.Y != b.Y ? a.Y < b.Y : a.Z < b.Z;

    // Gives point i to the face among [from, to) it lies farthest outside of, by distance, or to none.
    private static void Assign(ReadOnlySpan<Long3> q, ReadOnlySpan<Face> faces, int from, int to, int i, Span<int> owner, Span<double> distance)
    {
        for (var f = from; f < to; f++)
        {
            var above = faces[f].Above(q[i]);
            if (faces[f].Alive && above > 0)
            {
                var d = above / faces[f].Length;
                if (owner[i] < 0 || d > distance[i])
                {
                    (owner[i], distance[i]) = (f, d);
                }
            }
        }
    }

    private static bool Shared(ReadOnlySpan<Face> faces, ReadOnlySpan<int> visible, int a, int b)
    {
        foreach (var f in visible)
        {
            for (var e = 0; e < 3; e++)
            {
                if (faces[f].Edge(e) == (a, b))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Moves the live faces to the front in order and renumbers the owners; a point whose face died becomes an orphan,
    // to assign to the new faces. Returns the live faces' count.
    private static int Compact(Span<Face> faces, Span<int> owner, Span<int> remap)
    {
        var live = 0;
        for (var f = 0; f < faces.Length; f++)
        {
            remap[f] = faces[f].Alive ? live : Orphan;
            if (faces[f].Alive)
            {
                faces[live++] = faces[f];
            }
        }

        for (var i = 0; i < owner.Length; i++)
        {
            if (owner[i] >= 0)
            {
                owner[i] = remap[owner[i]];
            }
        }

        return live;
    }

    // Marks each live face's vertices in seen (1) and counts them.
    private static int Vertices(ReadOnlySpan<Face> faces, Span<int> seen)
    {
        seen.Clear();
        var count = 0;
        foreach (ref readonly var face in faces)
        {
            if (face.Alive)
            {
                count += Mark(seen, face.A) + Mark(seen, face.B) + Mark(seen, face.C);
            }
        }

        return count;

        static int Mark(Span<int> seen, int v)
        {
            var fresh = seen[v] == 0 ? 1 : 0;
            seen[v] = 1;
            return fresh;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Long3(long X, long Y, long Z)
    {
        public static Long3 operator -(Long3 a, Long3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        // Components of 17-bit differences stay below 2^35; a dot with a third difference below 2^54.
        public static Long3 Cross(Long3 a, Long3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

        public static long Dot(Long3 a, Long3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
    }

    // A triangle counter-clockwise seen from outside, its exact outward normal and plane offset.
    [StructLayout(LayoutKind.Sequential)]
    private record struct Face(int A, int B, int C, Long3 N, long D, double Length, bool Alive)
    {
        public static Face Through(ReadOnlySpan<Long3> q, int a, int b, int c)
        {
            var n = Long3.Cross(q[b] - q[a], q[c] - q[a]);
            var length = Math.Sqrt(((double)n.X * n.X) + ((double)n.Y * n.Y) + ((double)n.Z * n.Z));
            return new Face(a, b, c, n, Long3.Dot(n, q[a]), length, true);
        }

        // Positive when p is outside: exact.
        public readonly long Above(Long3 p) => Long3.Dot(N, p) - D;

        public readonly (int A, int B) Edge(int e) => e switch { 0 => (A, B), 1 => (B, C), _ => (C, A) };
    }
}
