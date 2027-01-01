using System.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Creatures;

// Gathers the pieces of one Detail Level by material, each vertex with its bones, and the other side of what there is two of.
[VisualOutput]
internal sealed class TackPieces
{
    private readonly List<(MeshFileVertex Vertex, BoneWeights Weights)>[] _points = [[], [], []];
    private readonly List<(int A, int B, int C)>[] _triangles = [[], [], []];

    public int Vertices => _points.Sum(static points => points.Count);

    public int Triangles => _triangles.Sum(static triangles => triangles.Count);

    public void Into(ref MeshDraft mesh)
    {
        for (var slot = 0; slot < _points.Length; slot++)
        {
            if (_triangles[slot].Count == 0)
            {
                continue;
            }

            mesh.StartPart((uint)slot);
            var first = mesh.VertexCount;
            foreach (var (vertex, weights) in _points[slot])
            {
                mesh.Weigh(mesh.AddVertex(vertex), weights);
            }

            foreach (var (a, b, c) in _triangles[slot])
            {
                mesh.AddTriangle(first + a, first + b, first + c);
            }
        }
    }

    // uv: in metres; how often a texture repeats there is its template's.
    public int Point(uint slot, Vector3 at, Vector3 normal, Vector2 uv, Vector3 colour, BoneWeights weights)
    {
        _points[slot].Add((new MeshFileVertex(at, normal, default, uv * (slot == TackGenerator.Iron ? 3.3f : 2), default, AnimalMeshGenerator.Paint.Rgba(colour), 0), weights));
        return _points[slot].Count - 1;
    }

    // A quad of two rows' corners: a and b of the one, c and d of the next, seen from outside anticlockwise as a, b, d, c.
    public void Quad(uint slot, int a, int b, int c, int d)
    {
        _triangles[slot].Add((a, b, c));
        _triangles[slot].Add((b, d, c));
    }

    public void Triangle(uint slot, int a, int b, int c) => _triangles[slot].Add((a, b, c));

    // A band along a way: flat, with its two edges unless it is far off, and an underside where one can see it. ups: away from what it lies on.
    public void Band(uint slot, ReadOnlySpan<Vector3> way, ReadOnlySpan<Vector3> ups, float width, float thickness, Vector3 colour, Func<int, Vector3, BoneWeights> weights, bool hasUnder, bool isMiddleFirst = false, bool isMiddleLast = false, bool hasEdges = true)
    {
        Span<int> last = stackalloc int[8];
        Span<int> now = stackalloc int[8];
        var along = 0f;
        for (var i = 0; i < way.Length; i++)
        {
            along += i > 0 ? Vector3.Distance(way[i], way[i - 1]) : 0;

            // In the middle of the animal it goes straight across, where its other half begins.
            var going = Vector3.Normalize(way[Math.Min(i + 1, way.Length - 1)] - way[Math.Max(i - 1, 0)]);
            going = (i == 0 && isMiddleFirst) || (i == way.Length - 1 && isMiddleLast) ? Vector3.UnitX * MathF.Sign(going.X) : going;
            var up = Vector3.Normalize(ups[i] - (going * Vector3.Dot(ups[i], going)));
            var side = Vector3.Cross(going, up);
            var (half, low, high) = (width / 2, way[i], way[i] + (up * thickness));

            // Each edge goes with what is beneath it: a girth is wide, and its front lies nearer to a leg.
            var (right, left) = (weights(i, low + (side * half)), weights(i, low - (side * half)));

            // The edges are worn round: the face's normals lean out a little, and the edges' lean up.
            var (v, edge) = (along, thickness);
            now[0] = Point(slot, high - (side * half), Vector3.Normalize(up - (0.35f * side)), new(0, v), colour, left);
            now[1] = Point(slot, high + (side * half), Vector3.Normalize(up + (0.35f * side)), new(width, v), colour, right);
            if (hasEdges)
            {
                now[2] = Point(slot, high + (side * half), Vector3.Normalize(side + (0.5f * up)), new(width, v), colour * 0.7f, right);
                now[3] = Point(slot, low + (side * half), side, new(width + edge, v), colour * 0.45f, right);
                now[4] = Point(slot, low - (side * half), -side, new(-edge, v), colour * 0.45f, left);
                now[5] = Point(slot, high - (side * half), Vector3.Normalize((0.5f * up) - side), new(0, v), colour * 0.7f, left);
            }

            if (hasUnder)
            {
                now[6] = Point(slot, low + (side * half), -up, new(0, v), colour * 0.8f, right);
                now[7] = Point(slot, low - (side * half), -up, new(width, v), colour * 0.8f, left);
            }

            if (hasUnder && hasEdges && ((i == 0 && !isMiddleFirst) || (i == way.Length - 1 && !isMiddleLast)))
            {
                // The cut end.
                var out_ = i == 0 ? -going : going;
                var (a, b) = (Point(slot, high - (side * half), out_, default, colour * 0.5f, left), Point(slot, high + (side * half), out_, default, colour * 0.5f, right));
                var (c, d) = (Point(slot, low - (side * half), out_, default, colour * 0.5f, left), Point(slot, low + (side * half), out_, default, colour * 0.5f, right));
                if (i == 0)
                {
                    Quad(slot, a, c, b, d);
                }
                else
                {
                    Quad(slot, b, d, a, c);
                }
            }

            if (i > 0)
            {
                for (var face = 0; face < (hasUnder ? 8 : 6); face += hasEdges ? 2 : 6)
                {
                    Quad(slot, last[face], last[face + 1], now[face], now[face + 1]);
                }
            }

            now.CopyTo(last);
        }
    }

    // A round bar along a way, thicker or thinner by the way if sizes says so: its reach along `across` and at right angles to that.
    public void Bar(uint slot, ReadOnlySpan<Vector3> way, Vector3 across, Func<int, (float Across, float Else)> sizes, int sides, Vector3 colour, Func<int, BoneWeights> weights, bool isClosed)
    {
        var (first, rows, along) = (_points[slot].Count, isClosed ? way.Length + 1 : way.Length, 0f);
        var ends = new List<(Vector3 Out, int Row, int First, bool IsFirst)>();
        for (var r = 0; r < rows; r++)
        {
            var i = r % way.Length;
            var (before, after) = (isClosed ? way[(i + way.Length - 1) % way.Length] : way[Math.Max(i - 1, 0)], isClosed ? way[(i + 1) % way.Length] : way[Math.Min(i + 1, way.Length - 1)]);
            along += r > 0 ? Vector3.Distance(way[i], way[(r - 1) % way.Length]) : 0;
            var going = Vector3.Normalize(after - before);
            var one = Vector3.Normalize(across - (going * Vector3.Dot(across, going)));
            var (other, (wide, high)) = (Vector3.Cross(going, one), sizes(i));
            for (var s = 0; s <= sides; s++)
            {
                var (sin, cos) = MathF.SinCos(MathF.Tau * s / sides);
                var normal = Vector3.Normalize((one * (cos / wide)) + (other * (sin / high)));
                Point(slot, way[i] + (one * (cos * wide)) + (other * (sin * high)), normal, new(s / (float)sides * MathF.Tau * (wide + high) / 2, along), colour, weights(i));
                if (r > 0 && s > 0)
                {
                    var o = first + (r * (sides + 1)) + s;
                    Quad(slot, o - sides - 2, o - sides - 1, o - 1, o);
                }
            }

            if (!isClosed && (r == 0 || r == rows - 1))
            {
                var (o, out_) = (first + (r * (sides + 1)), r == 0 ? -going : going);
                ends.Add((out_, i, o, r == 0));
            }
        }

        // The cut ends, after all rows, whose numbers follow each other.
        foreach (var (out_, i, o, isFirst) in ends)
        {
            var begin = _points[slot].Count;
            for (var s = 0; s < sides; s++)
            {
                Point(slot, _points[slot][o + s].Vertex.Position, out_, default, colour * 0.7f, weights(i));
            }

            for (var s = 1; s + 1 < sides; s++)
            {
                Triangle(slot, begin, begin + (isFirst ? s + 1 : s), begin + (isFirst ? s : s + 1));
            }
        }
    }

    // A curved plate, such as a flap: its upper side by rows and columns, each from 0 to 1, and an edge down to what it lies on where it ends. Rows run ahead and columns down the left side.
    // at: where the upper side is, and where what it lies on is.
    public void Plate(uint slot, int rows, int columns, Func<float, float, (Vector3 Top, Vector3 Under)> at, Vector3 colour, Func<Vector3, BoneWeights> weights, bool hasFirstColumnEdge)
    {
        const float Step = 0.004f;
        var first = _points[slot].Count;
        for (var r = 0; r <= rows; r++)
        {
            for (var c = 0; c <= columns; c++)
            {
                var (u, v) = (c / (float)columns, r / (float)rows);
                var (top, under) = at(u, v);
                var normal = Vector3.Cross(at(u, Math.Min(v + Step, 1)).Top - at(u, Math.Max(v - Step, 0)).Top, at(Math.Min(u + Step, 1), v).Top - at(Math.Max(u - Step, 0), v).Top);
                Point(slot, top, normal.LengthSquared() > 1e-16f ? Vector3.Normalize(normal) : Vector3.UnitY, new(Vector3.Distance(at(0, v).Top, top), Vector3.Distance(at(u, 0).Top, top)), colour, weights(under));
                if (r > 0 && c > 0)
                {
                    var o = first + (r * (columns + 1)) + c;
                    Quad(slot, o - columns - 1, o - columns - 2, o, o - 1);
                }
            }
        }

        // Anticlockwise round it, as seen from above.
        Edge(columns, static (i, n) => (1 - (i / (float)n), 0));
        Edge(rows, static (i, n) => (1, 1 - (i / (float)n)));
        Edge(columns, static (i, n) => (i / (float)n, 1));
        if (hasFirstColumnEdge)
        {
            Edge(rows, static (i, n) => (0, i / (float)n));
        }

        void Edge(int count, Func<int, int, (float U, float V)> way)
        {
            var begin = _points[slot].Count;
            for (var i = 0; i <= count; i++)
            {
                var (u, v) = way(i, count);
                var (next, before) = (way(Math.Min(i + 1, count), count), way(Math.Max(i - 1, 0), count));
                var (top, under) = at(u, v);
                var out_ = Vector3.Cross(at(next.U, next.V).Top - at(before.U, before.V).Top, top - under);
                out_ = out_.LengthSquared() > 1e-16f ? Vector3.Normalize(out_) : Vector3.UnitY;
                var (held, along) = (weights(under), i * 0.03f);
                Point(slot, top, Vector3.Normalize(out_ + Vector3.Normalize(top - under)), new(along, 0), colour * 0.8f, held);
                Point(slot, under, out_, new(along, Vector3.Distance(top, under)), colour * 0.45f, held);
                if (i > 0)
                {
                    var o = begin + (2 * i);
                    Quad(slot, o - 1, o + 1, o - 2, o);
                }
            }
        }
    }

    // Everything added since a mark once more on the other side, by the bones of that side.
    public int[] Mark() => [_points[0].Count, _points[1].Count, _points[2].Count, _triangles[0].Count, _triangles[1].Count, _triangles[2].Count];

    public void Mirror(int[] mark, Func<int, int> other)
    {
        Span<(int Bone, float Weight)> held = stackalloc (int, float)[BoneWeights.MaxBones];
        for (var slot = 0; slot < _points.Length; slot++)
        {
            var (from, to, shift) = (mark[slot], _points[slot].Count, _points[slot].Count - mark[slot]);
            for (var i = from; i < to; i++)
            {
                var (vertex, weights) = _points[slot][i];
                var count = 0;
                for (var b = 0; b < BoneWeights.MaxBones; b++)
                {
                    if (weights[b].Share > 0)
                    {
                        held[count++] = (other(weights[b].Bone), weights[b].Share);
                    }
                }

                _points[slot].Add((vertex with { Position = vertex.Position * new Vector3(-1, 1, 1), Normal = vertex.Normal * new Vector3(-1, 1, 1) }, BoneWeights.Of(held[..count])));
            }

            var last = _triangles[slot].Count;
            for (var t = mark[3 + slot]; t < last; t++)
            {
                var (a, b, c) = _triangles[slot][t];
                _triangles[slot].Add((a + shift, c + shift, b + shift));
            }
        }
    }
}
