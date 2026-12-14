using System.Numerics;
using CaelithasEngine.Procedural.Meshes;

namespace CaelithasEngine.Procedural.Tests.Trees;

/// <summary>
/// The area a Detail Level covers seen straight along an axis: its triangles rasterised orthographically onto a grid,
/// covered cells counted once, so overlapping leaf cards count as the shadow they cast. Seen from −X it is the same
/// as from +X, so three axes cover all six.
/// </summary>
internal static class Silhouette
{
    public const int Cells = 160;

    /// <summary>The covered share of a square grid around <paramref name="min"/>–<paramref name="max"/>, seen along <paramref name="axis"/> (0 X, 1 Y, 2 Z).</summary>
    public static double Coverage(DetailLevel level, int axis, Vector3 min, Vector3 max)
    {
        var (a, b) = axis switch { 0 => (1, 2), 1 => (0, 2), _ => (0, 1) };
        var (minA, minB) = (Get(min, a), Get(min, b));
        var size = Math.Max(Get(max, a) - minA, Get(max, b) - minB) * 1.02f;
        var cell = size / Cells;
        var covered = new bool[Cells * Cells];
        var vertices = level.Vertices;
        var indices = level.Indices;
        for (var t = 0; t < indices.Length; t += 3)
        {
            var p0 = Project(vertices[(int)indices[t]].Position);
            var p1 = Project(vertices[(int)indices[t + 1]].Position);
            var p2 = Project(vertices[(int)indices[t + 2]].Position);
            var area = Edge(p0, p1, p2);
            if (area == 0)
            {
                continue;
            }

            var x0 = Math.Max(0, (int)Math.Floor(Math.Min(p0.X, Math.Min(p1.X, p2.X))));
            var x1 = Math.Min(Cells - 1, (int)Math.Ceiling(Math.Max(p0.X, Math.Max(p1.X, p2.X))));
            var y0 = Math.Max(0, (int)Math.Floor(Math.Min(p0.Y, Math.Min(p1.Y, p2.Y))));
            var y1 = Math.Min(Cells - 1, (int)Math.Ceiling(Math.Max(p0.Y, Math.Max(p1.Y, p2.Y))));
            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    var (w0, w1, w2) = (Edge(p1, p2, p), Edge(p2, p0, p), Edge(p0, p1, p));
                    if (area > 0 ? w0 >= 0 && w1 >= 0 && w2 >= 0 : w0 <= 0 && w1 <= 0 && w2 <= 0)
                    {
                        covered[(y * Cells) + x] = true;
                    }
                }
            }
        }

        return covered.Count(c => c) / (double)(Cells * Cells);

        Vector2 Project(Vector3 v) => new((Get(v, a) - minA) / cell, (Get(v, b) - minB) / cell);
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p) => ((b.X - a.X) * (p.Y - a.Y)) - ((b.Y - a.Y) * (p.X - a.X));

    private static float Get(Vector3 v, int axis) => axis switch { 0 => v.X, 1 => v.Y, _ => v.Z };
}
