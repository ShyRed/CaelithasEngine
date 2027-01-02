using System.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Humans;

// A closed surface that wears layers: where a layer covers it, the layer's own place for each point takes the surface's, and along its
// edge stands a hem from one to the other. Edges are cut where a layer's cover is exactly 0, right through the triangles. It stays
// closed, whatever covers what. Layer 0 is the surface itself.
//
// Every point is a row of numbers, and a cut makes a new row between two: first its place in each layer, then each layer's cover, then
// whatever the caller has of it.
[VisualOutput]
internal sealed class LayeredSkin
{
    // How near to a corner an edge is cut at most, as a share of it: no triangle gets thinner, and no two points lie in one place.
    private const float Aside = 0.08f;

    // A hem thinner than this, in metres, needs no lip. How high a lip is over what it lies on, as a share of the hem.
    private const float LeastLip = 0.001f;
    private const float LipHeight = 0.1f;

    private readonly int _layers;
    private readonly int _width;
    private readonly List<float> _rows;
    private List<(int A, int B, int C, int Layer)> _triangles;

    // extra: how many numbers of its own the caller has for each point.
    public LayeredSkin(int layers, int points, int extra, IEnumerable<(int A, int B, int C)> triangles)
    {
        (_layers, _width) = (layers, (4 * layers) + extra);
        _rows = [.. new float[points * _width]];
        _triangles = [.. triangles.Select(static t => (t.A, t.B, t.C, 0))];
    }

    // A vertex of the finished surface: which point it is of, and in which layer. One of a lip has the layer's colour and lies in the corner under
    // its hem, just over the layer that ends there or goes on beneath it.
    public readonly record struct Vertex(int Point, int Layer, int LipOver = -1);

    public List<Vertex> Vertices { get; } = [];

    // Three a triangle: the layers first, and from FirstHem on what closes them where one ends over another.
    public List<int> Indices { get; } = [];

    public int FirstHem { get; private set; }

    public Span<float> Row(int point) => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_rows).Slice(point * _width, _width);

    public Vector3 Place(int point, int layer) => new(Row(point).Slice(3 * layer, 3));

    public Vector3 Place(Vertex vertex) =>
        vertex.LipOver < 0 ? Place(vertex.Point, vertex.Layer) : Vector3.Lerp(Place(vertex.Point, vertex.LipOver), Place(vertex.Point, vertex.Layer), LipHeight);

    public void Place(int point, int layer, Vector3 at) => at.CopyTo(Row(point)[(3 * layer)..]);

    // Above 0 where the layer covers the point.
    public ref float Cover(int point, int layer) => ref Row(point)[(3 * _layers) + layer];

    public Span<float> Extra(int point) => Row(point)[(4 * _layers)..];

    // Later layers go over earlier ones.
    public void Build()
    {
        for (var layer = 1; layer < _layers; layer++)
        {
            Cut(layer);
        }

        Sew();
    }

    private void Cut(int layer)
    {
        var cut = new List<(int A, int B, int C, int Layer)>(_triangles.Count);
        var between = new Dictionary<(int, int), int>();
        foreach (var (a, b, c, below) in _triangles)
        {
            var (inA, inB, inC) = (Cover(a, layer) >= 0, Cover(b, layer) >= 0, Cover(c, layer) >= 0);
            if (inA == inB && inB == inC)
            {
                cut.Add((a, b, c, inA ? layer : below));
                continue;
            }

            // Turned so that the first corner is the one alone on its side.
            var (p, q, r, isIn) = inB == inC ? (a, b, c, inA) : inA == inC ? (b, c, a, inB) : (c, a, b, inC);
            var (pq, pr) = (Between(p, q), Between(p, r));
            var (own, other) = isIn ? (layer, below) : (below, layer);
            cut.Add((p, pq, pr, own));
            cut.Add((pq, q, r, other));
            cut.Add((pq, r, pr, other));
        }

        _triangles = cut;

        int Between(int from, int to)
        {
            var key = (Math.Min(from, to), Math.Max(from, to));
            if (!between.TryGetValue(key, out var point))
            {
                point = _rows.Count / _width;
                var (first, second) = (Cover(key.Item1, layer), Cover(key.Item2, layer));
                var part = Math.Clamp(first / (first - second), Aside, 1 - Aside);
                for (var i = 0; i < _width; i++)
                {
                    var (x, y) = (_rows[(key.Item1 * _width) + i], _rows[(key.Item2 * _width) + i]);
                    _rows.Add(x + ((y - x) * part));
                }

                between.Add(key, point);
            }

            return point;
        }
    }

    // Each vertex' normal. What a hem stands on is lit as if it went on under it, and the hem's own edge is rounded.
    public Vector3[] Normals()
    {
        var normals = new Vector3[Vertices.Count];
        for (var i = 0; i < Indices.Count; i += 3)
        {
            var (a, b, c) = (Indices[i], Indices[i + 1], Indices[i + 2]);
            var at = Place(Vertices[a]);
            var way = Vector3.Cross(Place(Vertices[b]) - at, Place(Vertices[c]) - at);
            var top = i < FirstHem ? -1 : Math.Max(Vertices[a].Layer, Math.Max(Vertices[b].Layer, Vertices[c].Layer));
            foreach (var vertex in (ReadOnlySpan<int>)[a, b, c])
            {
                normals[vertex] += Vertices[vertex].Layer < top ? Vector3.Zero : way;
            }
        }

        return [.. normals.Select(static normal => normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.UnitY)];
    }

    // Gives each triangle its layer's vertices, and closes what lies open between two layers.
    private void Sew()
    {
        var layerAcross = new Dictionary<(int, int), int>(3 * _triangles.Count);
        foreach (var (a, b, c, layer) in _triangles)
        {
            (layerAcross[(a, b)], layerAcross[(b, c)], layerAcross[(c, a)]) = (layer, layer, layer);
        }

        var vertices = new Dictionary<Vertex, int>();
        var corners = new Dictionary<int, List<(int From, int To)>>();
        foreach (var (a, b, c, layer) in _triangles)
        {
            Add(Number(new(a, layer)), Number(new(b, layer)), Number(new(c, layer)));
        }

        FirstHem = Indices.Count;
        foreach (var (a, b, c, layer) in _triangles)
        {
            Hem(a, b, layer);
            Hem(b, c, layer);
            Hem(c, a, layer);
        }

        // Where three layers meet, their hems leave a hole.
        foreach (var all in corners.Values)
        {
            var ways = all.Where(way => !all.Contains((way.To, way.From))).ToList();
            for (var i = 1; ways.Count > 2 && i < ways.Count - 1; i++)
            {
                var next = ways.FindIndex(i, way => way.From == ways[i - 1].To);
                (ways[i], ways[next]) = (ways[next], ways[i]);
                Add(ways[0].From, ways[i].To, ways[i].From);
            }
        }

        void Add(int a, int b, int c)
        {
            Indices.Add(a);
            Indices.Add(b);
            Indices.Add(c);
        }

        int Number(Vertex vertex)
        {
            if (!vertices.TryGetValue(vertex, out var number))
            {
                vertices.Add(vertex, number = Vertices.Count);
                Vertices.Add(vertex);
            }

            return number;
        }

        void Hem(int from, int to, int layer)
        {
            var over = layerAcross[(to, from)];
            if (over <= layer)
            {
                return;
            }

            // Round it from below: along the lower layer's edge, up one end, back along the upper layer's, down the other end.
            var (ends, begins) = (Up(to, layer, over), Up(from, layer, over));
            if (ends.Length == 3 && begins.Length == 3)
            {
                Indices.AddRange([ends[0], begins[0], begins[1], ends[0], begins[1], ends[1], ends[1], begins[1], begins[2], ends[1], begins[2], ends[2]]);
            }
            else
            {
                int[] round = [.. begins, .. ends.Reverse()];
                for (var i = 1; i < round.Length - 1; i++)
                {
                    Add(round[0], round[i], round[i + 1]);
                }
            }

            for (var i = 1; i < begins.Length; i++)
            {
                Corner(from, begins[i - 1], begins[i]);
            }

            for (var i = 1; i < ends.Length; i++)
            {
                Corner(to, ends[i], ends[i - 1]);
            }
        }

        int[] Up(int point, int layer, int over) => Vector3.Distance(Place(point, layer), Place(point, over)) > LeastLip
            ? [Number(new(point, layer)), Number(new(point, over, layer)), Number(new(point, over))]
            : [Number(new(point, layer)), Number(new(point, over))];

        void Corner(int point, int from, int to)
        {
            if (!corners.TryGetValue(point, out var ways))
            {
                corners.Add(point, ways = []);
            }

            ways.Add((from, to));
        }
    }
}
