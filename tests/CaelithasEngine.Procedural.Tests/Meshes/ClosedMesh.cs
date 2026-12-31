using System.Numerics;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Tests.Meshes;

/// <summary>Whether a level is one or more closed, manifold surfaces that face outwards.</summary>
internal static class ClosedMesh
{
    // Welds by position, as flat-shaded levels split vertices, unless two sheets of skin may touch in a place; then checks every directed edge has exactly one twin and
    // every vertex's triangles form one fan. Returns the volume inside.
    public static double Check(DetailLevel level, string what, bool mayTouch = false)
    {
        var ids = new Dictionary<Vector3, int>();
        var indices = level.Indices;
        var corners = new int[indices.Length];
        for (var k = 0; k < indices.Length; k++)
        {
            if (mayTouch)
            {
                corners[k] = (int)indices[k];
                continue;
            }

            var position = level.Vertices[(int)indices[k]].Position;
            if (!ids.TryGetValue(position, out var id))
            {
                id = ids.Count;
                ids.Add(position, id);
            }

            corners[k] = id;
        }

        var edges = new Dictionary<(int, int), int>();
        var fans = new Dictionary<int, Dictionary<int, int>>();
        var volume = 0.0;
        for (var t = 0; t < corners.Length; t += 3)
        {
            var (a, b, c) = (corners[t], corners[t + 1], corners[t + 2]);
            Assert.True(a != b && b != c && a != c, $"{what}: triangle {t / 3} repeats a vertex");
            foreach (var (from, to, other) in (ReadOnlySpan<(int, int, int)>)[(a, b, c), (b, c, a), (c, a, b)])
            {
                Assert.True(edges.TryAdd((from, to), t), $"{what}: edge {from}-{to} is used twice in one direction");

                // Around vertex `from`, this triangle leads from `to` to `other`.
                if (!fans.TryGetValue(from, out var fan))
                {
                    fans[from] = fan = [];
                }

                Assert.True(fan.TryAdd(to, other), $"{what}: vertex {from} has a non-manifold fan");
            }

            var (pa, pb, pc) = (level.Vertices[(int)indices[t]].Position, level.Vertices[(int)indices[t + 1]].Position, level.Vertices[(int)indices[t + 2]].Position);
            volume += Vector3.Dot(pa, Vector3.Cross(pb, pc));
        }

        foreach (var (from, to) in edges.Keys)
        {
            Assert.True(edges.ContainsKey((to, from)), $"{what}: edge {from}-{to} has no twin, so the surface is open");
        }

        foreach (var (vertex, fan) in fans)
        {
            var start = fan.Keys.First();
            var next = start;
            var steps = 0;
            do
            {
                next = fan[next];
                steps++;
            }
            while (next != start && steps <= fan.Count);
            Assert.True(steps == fan.Count, $"{what}: the triangles around vertex {vertex} form more than one fan");
        }

        Assert.True(volume > 0, $"{what}: the surface faces inwards");
        return volume / 6;
    }

    // The same for a mesh whose vertices are split where two pieces of a texture meet, and whose sheets may touch: nowhere open, as each edge is used as often one way as
    // the other. Whether each sheet is manifold it can't tell. Patches that lie on the skin, by their colour, are left out: they are open.
    public static void CheckSeams(DetailLevel level, string what, uint patches)
    {
        var edges = new Dictionary<(Vector3, Vector3), int>();
        for (var t = 0; t < level.Indices.Length; t += 3)
        {
            for (var k = 0; k < 3 && level.Vertices[(int)level.Indices[t]].Color != patches; k++)
            {
                var (from, to) = (level.Vertices[(int)level.Indices[t + k]].Position, level.Vertices[(int)level.Indices[t + ((k + 1) % 3)]].Position);
                edges[(from, to)] = edges.GetValueOrDefault((from, to)) + 1;
                edges[(to, from)] = edges.GetValueOrDefault((to, from)) - 1;
            }
        }

        Assert.All(edges, edge => Assert.True(edge.Value == 0, $"{what}: the surface is open at {edge.Key.Item1} to {edge.Key.Item2}"));
    }
}
