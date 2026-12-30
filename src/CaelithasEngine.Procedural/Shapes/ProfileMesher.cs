using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Physics;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Shapes;

/// <summary>A <see cref="Profile"/> cut into straight pieces: its triangles, its sides and its convex pieces.</summary>
/// <remarks>
/// Points are whole numbers from 0 to 65,536, so whether three turn left, or two lines cross, is exact. Holes are joined to the outline by
/// bridges, then ears are cut off (Eberly, "Triangulation by Ear Clipping"); triangles are joined into convex pieces as Hertel and Mehlhorn do.
/// </remarks>
[Deterministic]
internal sealed class ProfileMesher
{
    private const int Steps = 65_536;

    private readonly List<Profile.Piece> _pieces;
    private readonly List<int> _ends;
    private readonly (double X, double Y) _origin;
    private readonly double _step;
    private readonly (long X, long Y)[] _points;
    private readonly int[] _next;

    private ProfileMesher(List<Profile.Piece> pieces, List<int> ends)
    {
        (_pieces, _ends) = (pieces, ends);
        var (minX, minY, maxX, maxY) = (double.MaxValue, double.MaxValue, double.MinValue, double.MinValue);
        foreach (var piece in pieces)
        {
            (minX, minY, maxX, maxY) = (Math.Min(minX, piece.X), Math.Min(minY, piece.Y), Math.Max(maxX, piece.X), Math.Max(maxY, piece.Y));
        }

        (_origin, _step) = ((minX, minY), Math.Max(maxX - minX, maxY - minY) / Steps);
        _points = new (long, long)[pieces.Count];
        _next = new int[pieces.Count];
        for (int i = 0, k = 0, from = 0; i < pieces.Count; i++)
        {
            _points[i] = Snap(pieces[i].X, pieces[i].Y);
            _next[i] = i + 1 < ends[k] ? i + 1 : from;
            (k, from) = i + 1 < ends[k] ? (k, from) : (k + 1, i + 1);
        }

        Check(_points, "The Profile's lines", "cross or touch");
    }

    /// <summary>A Profile, its curves cut so that no piece lies farther off than an error.</summary>
    /// <exception cref="ArgumentException">Its lines cross, or a hole touches another or the outline, or lies outside.</exception>
    public static ProfileMesher Of(Profile profile, float error)
    {
        var (pieces, ends) = (new List<Profile.Piece>(), new List<int>());
        profile.Flatten(error, pieces, ends);
        return new ProfileMesher(pieces, ends);
    }

    /// <summary>Adds it to a draft with depth. See <see cref="MeshDraft.Extrude"/>.</summary>
    public int Extrude(scoped ref MeshDraft mesh, float depth, float bevel, float error)
    {
        var first = mesh.VertexCount;
        var isBevelled = bevel > error;
        var inset = isBevelled ? Inset(bevel) : _points;
        var triangles = Triangles(inset);
        var half = depth / 2;
        foreach (var side in (ReadOnlySpan<int>)[1, -1])
        {
            var from = mesh.VertexCount;
            foreach (var point in inset)
            {
                var at = Metres(point);
                Add(ref mesh, new Vector3(at, side * half), new Vector3(0, 0, side), new Vector2(side * at.X, -at.Y));
            }

            for (var t = 0; t < triangles.Count; t += 3)
            {
                mesh.AddTriangle(from + triangles[t], from + triangles[side > 0 ? t + 1 : t + 2], from + triangles[side > 0 ? t + 2 : t + 1]);
            }
        }

        var straight = isBevelled ? half - bevel : half;
        Sides(ref mesh, _points, straight, _points, -straight, 0);
        if (isBevelled)
        {
            Sides(ref mesh, inset, half, _points, straight, 1);
            Sides(ref mesh, _points, -straight, inset, -half, -1);
        }

        return first;
    }

    /// <summary>One hull for each convex piece, and the mass.</summary>
    public PhysicsDescription Physics(float depth, double density)
    {
        var (half, hulls) = (depth / 2, new List<HullCollider>());
        Span<Vector3> hull = stackalloc Vector3[PhysicsDescription.MaxHullPoints];
        foreach (var piece in Convex(Triangles(_points)))
        {
            for (var i = 0; i < piece.Count; i++)
            {
                var at = Metres(_points[piece[i]]);
                (hull[2 * i], hull[(2 * i) + 1]) = (new Vector3(at, half), new Vector3(at, -half));
            }

            hulls.Add(new HullCollider(hull[..(2 * piece.Count)]));
        }

        // Twice the area and six times its first moments, in steps: whole numbers up to the last division.
        var (area, mx, my) = (0L, (Int128)0, (Int128)0);
        for (var i = 0; i < _points.Length; i++)
        {
            var (a, b) = (_points[i], _points[_next[i]]);
            var cross = (a.X * b.Y) - (b.X * a.Y);
            area += cross;
            mx += (Int128)(a.X + b.X) * cross;
            my += (Int128)(a.Y + b.Y) * cross;
        }

        var (x, y) = ((double)mx / (3.0 * area), (double)my / (3.0 * area));
        var mass = 0.5 * area * _step * _step * depth * density;
        return new PhysicsDescription((float)mass, new Vector3((float)(_origin.X + (x * _step)), (float)(_origin.Y + (y * _step)), 0), hulls: [.. hulls]);
    }

    // A band between the outline at one depth and at another, seen from outside: across it where slant is 0, else a bevel that looks half along z.
    private void Sides(scoped ref MeshDraft mesh, (long X, long Y)[] ahead, float z0, (long X, long Y)[] behind, float z1, int slant)
    {
        for (int k = 0, from = 0; k < _ends.Count; from = _ends[k++])
        {
            var (along, last) = (0f, -1);
            for (var i = from; i < _ends[k]; i++)
            {
                var piece = _pieces[i];
                var before = _pieces[i > from ? i - 1 : _ends[k] - 1];

                // Where the curve runs on evenly two pieces share their corner, so that it is shaded round; elsewhere it stays sharp.
                var isRound = i > from && (before.ToX * piece.FromX) + (before.ToY * piece.FromY) > 0.9998;
                var one = isRound ? last : Pair(ref mesh, i, piece.FromX, piece.FromY, along);
                along += Vector2.Distance(Metres(_points[i]), Metres(_points[_next[i]]));
                last = Pair(ref mesh, _next[i], piece.ToX, piece.ToY, along);
                mesh.AddTriangle(one, one + 1, last + 1);
                mesh.AddTriangle(one, last + 1, last);
            }
        }

        int Pair(scoped ref MeshDraft mesh, int point, double outX, double outY, float along)
        {
            var normal = slant == 0 ? new Vector3((float)outX, (float)outY, 0) : Vector3.Normalize(new Vector3((float)outX, (float)outY, slant));
            var vertex = Add(ref mesh, new Vector3(Metres(ahead[point]), z0), normal, new Vector2(along, -z0));
            _ = Add(ref mesh, new Vector3(Metres(behind[point]), z1), normal, new Vector2(along, -z1));
            return vertex;
        }
    }

    private static int Add(scoped ref MeshDraft mesh, Vector3 position, Vector3 normal, Vector2 uv)
        => mesh.AddVertex(new MeshFileVertex { Position = position, Normal = normal, TexCoord0 = uv, Color = uint.MaxValue });

    // The outline moved in by a bevel, corner by corner, so that both have the same corners.
    private (long X, long Y)[] Inset(float bevel)
    {
        var inset = new (long X, long Y)[_points.Length];
        for (int k = 0, from = 0; k < _ends.Count; from = _ends[k++])
        {
            for (var i = from; i < _ends[k]; i++)
            {
                var before = Out(i > from ? i - 1 : _ends[k] - 1);
                var after = Out(i);
                var far = bevel / (1 + (before.X * after.X) + (before.Y * after.Y));
                var piece = _pieces[i];
                inset[i] = Snap(piece.X - (far * (before.X + after.X)), piece.Y - (far * (before.Y + after.Y)));
            }
        }

        for (var i = 0; i < _points.Length; i++)
        {
            var (a, b, c, d) = (_points[i], _points[_next[i]], inset[i], inset[_next[i]]);
            if (((b.X - a.X) * (d.X - c.X)) + ((b.Y - a.Y) * (d.Y - c.Y)) <= 0)
            {
                throw TooWide(i);
            }
        }

        Check(inset, $"A bevel of {bevel} m is wider than the Profile allows: moved in by it, its lines", "cross or touch");
        return inset;

        (double X, double Y) Out(int i)
        {
            var (a, b) = (_pieces[i], _pieces[_next[i]]);
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var length = Math.Sqrt((dx * dx) + (dy * dy));
            return (dy / length, -dx / length);
        }

        ArgumentException TooWide(int i) => new($"A bevel of {bevel} m is wider than the Profile allows at {Metres(_points[i])}: the line there is too short for it. Make it narrower.");
    }

    // Exact: no two lines share more than the corner between them, and every hole lies inside the outline and in no other hole.
    private void Check((long X, long Y)[] points, string what, string how)
    {
        for (var i = 0; i < points.Length; i++)
        {
            var (a, b) = (points[i], points[_next[i]]);
            if (a == b)
            {
                throw new ArgumentException($"{what} have two corners in one place at {Metres(a)}. Leave one out, or allow a larger error.");
            }

            for (var j = i + 1; j < points.Length; j++)
            {
                var (c, d) = (points[j], points[_next[j]]);
                var isNext = _next[i] == j || _next[j] == i;
                var folds = isNext && Turn(a, b, _next[i] == j ? d : c) == 0 && Dot(_next[i] == j ? b : a, _next[i] == j ? a : b, _next[i] == j ? d : c) > 0;
                if (isNext ? folds : Meet(a, b, c, d))
                {
                    throw new ArgumentException($"{what} {how} near {Metres(a)} and {Metres(c)}.");
                }
            }
        }

        for (int k = 1, from = _ends[0]; k < _ends.Count; from = _ends[k++])
        {
            for (int other = 0, start = 0; other < _ends.Count; start = _ends[other++])
            {
                if (other != k && Holds(points, start, _ends[other], points[from]) != (other == 0))
                {
                    throw new ArgumentException($"{what} have a hole at {Metres(points[from])} that lies {(other == 0 ? "outside" : "inside another hole")}.");
                }
            }
        }
    }

    // Whether an outline runs round a point that isn't on it: how often a line from it to the right is crossed.
    private static bool Holds((long X, long Y)[] points, int from, int end, (long X, long Y) p)
    {
        var isIn = false;
        for (var i = from; i < end; i++)
        {
            var (a, b) = (points[i], points[i + 1 < end ? i + 1 : from]);
            if ((a.Y > p.Y) != (b.Y > p.Y))
            {
                isIn ^= (b.Y > a.Y) == (Turn(a, b, p) > 0);
            }
        }

        return isIn;
    }

    // Three corners a triangle, counter-clockwise, exactly as many as there have to be.
    private List<int> Triangles((long X, long Y)[] points)
    {
        var ring = Bridged(points);
        var triangles = new List<int>(3 * ring.Count);
        while (ring.Count > 3)
        {
            // The ear with the shortest cut: it leaves the fewest slivers.
            var (best, least) = (-1, long.MaxValue);
            for (var i = 0; i < ring.Count; i++)
            {
                var (a, c) = (points[ring[(i + ring.Count - 1) % ring.Count]], points[ring[(i + 1) % ring.Count]]);
                var length = Square(a, c);
                if (length < least && IsEar(points, ring, i))
                {
                    (best, least) = (i, length);
                }
            }

            if (best < 0)
            {
                throw new InvalidOperationException("The Profile has no ear left to cut; this is a bug in ProfileMesher.");
            }

            triangles.Add(ring[(best + ring.Count - 1) % ring.Count]);
            triangles.Add(ring[best]);
            triangles.Add(ring[(best + 1) % ring.Count]);
            ring.RemoveAt(best);
        }

        triangles.AddRange(ring);
        return triangles;
    }

    // A corner that turns left, with a cut inside the ring at both ends and no other corner in it or on it.
    private static bool IsEar((long X, long Y)[] points, List<int> ring, int i)
    {
        var n = ring.Count;
        var (a, b, c) = (points[ring[(i + n - 1) % n]], points[ring[i]], points[ring[(i + 1) % n]]);
        if (Turn(a, b, c) <= 0 || !IsBetween(points[ring[(i + n - 2) % n]], a, b, c) || !IsBetween(b, c, points[ring[(i + 2) % n]], a))
        {
            return false;
        }

        for (var j = 0; j < n; j++)
        {
            var p = points[ring[j]];
            if (p != a && p != b && p != c && Turn(a, b, p) >= 0 && Turn(b, c, p) >= 0 && Turn(c, a, p) >= 0)
            {
                return false;
            }
        }

        return true;
    }

    // One ring through the outline and every hole, there and back over the shortest bridge that crosses nothing.
    private List<int> Bridged((long X, long Y)[] points)
    {
        var ring = new List<int>(points.Length + (2 * _ends.Count));
        for (var i = 0; i < _ends[0]; i++)
        {
            ring.Add(i);
        }

        var isIn = new bool[_ends.Count];
        for (var left = _ends.Count - 1; left > 0; left--)
        {
            var (at, corner, hole, least) = (-1, -1, -1, long.MaxValue);
            for (int k = 1, from = _ends[0]; k < _ends.Count; from = _ends[k++])
            {
                for (var h = from; !isIn[k] && h < _ends[k]; h++)
                {
                    for (var r = 0; r < ring.Count; r++)
                    {
                        var length = Square(points[ring[r]], points[h]);
                        if (length < least && IsBridge(points, ring, r, h, from, _ends[k]))
                        {
                            (at, corner, hole, least) = (r, h, k, length);
                        }
                    }
                }
            }

            if (at < 0)
            {
                throw new InvalidOperationException("A hole can't be reached from the Profile's outline; this is a bug in ProfileMesher.");
            }

            isIn[hole] = true;
            var (first, count) = (_ends[hole - 1], _ends[hole] - _ends[hole - 1]);
            var way = new int[count + 2];
            for (var i = 0; i <= count; i++)
            {
                way[i] = first + ((corner - first + i) % count);
            }

            way[^1] = ring[at];
            ring.InsertRange(at + 1, way);
        }

        return ring;
    }

    private bool IsBridge((long X, long Y)[] points, List<int> ring, int r, int h, int from, int end)
    {
        var (n, p, q) = (ring.Count, points[ring[r]], points[h]);
        if (!IsBetween(points[ring[(r + n - 1) % n]], p, points[ring[(r + 1) % n]], q)
            || !IsBetween(points[h > from ? h - 1 : end - 1], q, points[_next[h]], p))
        {
            return false;
        }

        for (var i = 0; i < points.Length; i++)
        {
            var (a, b) = (points[i], points[_next[i]]);
            if (a != p && b != p && a != q && b != q && Meet(a, b, p, q))
            {
                return false;
            }
        }

        // Nor an earlier bridge.
        for (var i = 0; i < n; i++)
        {
            var (a, b) = (points[ring[i]], points[ring[(i + 1) % n]]);
            if (a != p && b != p && a != q && b != q && Meet(a, b, p, q))
            {
                return false;
            }
        }

        return true;
    }

    // Triangles joined over a common line as long as what comes out is convex and fits a hull; corners on a straight line are left out.
    private List<List<int>> Convex(List<int> triangles)
    {
        var pieces = new List<List<int>>();
        for (var t = 0; t < triangles.Count; t += 3)
        {
            pieces.Add([triangles[t], triangles[t + 1], triangles[t + 2]]);
        }

        for (var one = 0; one < pieces.Count; one++)
        {
            for (var other = one + 1; other < pieces.Count; other++)
            {
                if (Joined(pieces[one], pieces[other]) is { } joined)
                {
                    pieces[one] = joined;
                    pieces.RemoveAt(other);
                    other = one;
                }
            }
        }

        foreach (var piece in pieces)
        {
            for (var i = piece.Count - 1; i >= 0; i--)
            {
                if (Turn(_points[piece[(i + piece.Count - 1) % piece.Count]], _points[piece[i]], _points[piece[(i + 1) % piece.Count]]) == 0)
                {
                    piece.RemoveAt(i);
                }
            }
        }

        return pieces;
    }

    private List<int>? Joined(List<int> one, List<int> other)
    {
        if (one.Count + other.Count - 2 > PhysicsDescription.MaxHullPoints / 2)
        {
            return null;
        }

        for (var i = 0; i < one.Count; i++)
        {
            var (a, b) = (one[i], one[(i + 1) % one.Count]);
            for (var j = 0; j < other.Count; j++)
            {
                if (other[j] != b || other[(j + 1) % other.Count] != a)
                {
                    continue;
                }

                // From b round the first to a, then on round the second to b.
                var (n, m) = (one.Count, other.Count);
                if (Turn(_points[one[(i + n - 1) % n]], _points[a], _points[other[(j + 2) % m]]) < 0
                    || Turn(_points[other[(j + m - 1) % m]], _points[b], _points[one[(i + 2) % n]]) < 0)
                {
                    return null;
                }

                var joined = new List<int>(n + m - 2);
                for (var k = 1; k <= n; k++)
                {
                    joined.Add(one[(i + k) % n]);
                }

                for (var k = 2; k < m; k++)
                {
                    joined.Add(other[(j + k) % m]);
                }

                return joined;
            }
        }

        return null;
    }

    private (long X, long Y) Snap(double x, double y)
        => ((long)Math.Floor(((x - _origin.X) / _step) + 0.5), (long)Math.Floor(((y - _origin.Y) / _step) + 0.5));

    private Vector2 Metres((long X, long Y) point) => new((float)(_origin.X + (point.X * _step)), (float)(_origin.Y + (point.Y * _step)));

    // Above 0 if a to b to c turns left, 0 if they lie on one line.
    private static long Turn((long X, long Y) a, (long X, long Y) b, (long X, long Y) c) => ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));

    private static long Square((long X, long Y) a, (long X, long Y) b) => ((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y));

    // Above 0 if b and c lie the same way from a.
    private static long Dot((long X, long Y) a, (long X, long Y) b, (long X, long Y) c) => ((b.X - a.X) * (c.X - a.X)) + ((b.Y - a.Y) * (c.Y - a.Y));

    // Whether the way from a corner to p sets out on the inner side, to the left of the lines before and after it.
    private static bool IsBetween((long X, long Y) before, (long X, long Y) corner, (long X, long Y) after, (long X, long Y) p)
        => Turn(before, corner, after) > 0
            ? Turn(corner, p, before) > 0 && Turn(corner, p, after) < 0
            : !(Turn(corner, p, after) >= 0 && Turn(corner, p, before) <= 0);

    // Whether two lines have a place in common, their ends included.
    private static bool Meet((long X, long Y) a, (long X, long Y) b, (long X, long Y) c, (long X, long Y) d)
    {
        var (s, t, u, v) = (Math.Sign(Turn(a, b, c)), Math.Sign(Turn(a, b, d)), Math.Sign(Turn(c, d, a)), Math.Sign(Turn(c, d, b)));
        return (s != t && u != v) || (s == 0 && IsWithin(a, b, c)) || (t == 0 && IsWithin(a, b, d)) || (u == 0 && IsWithin(c, d, a)) || (v == 0 && IsWithin(c, d, b));

        static bool IsWithin((long X, long Y) a, (long X, long Y) b, (long X, long Y) p)
            => Math.Min(a.X, b.X) <= p.X && p.X <= Math.Max(a.X, b.X) && Math.Min(a.Y, b.Y) <= p.Y && p.Y <= Math.Max(a.Y, b.Y);
    }
}
