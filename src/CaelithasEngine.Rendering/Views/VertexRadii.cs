using Brutal.Numerics;

namespace CaelithasEngine.Rendering.Views;

// How thick a mesh is at each vertex: the least radius of curvature along its edges, |change of position| over |change of
// normal|, which round a smooth tube is the tube's own radius, whatever its sides. The Anime outline of a tree goes by it
// (mesh.slang's vertexRadius), so a twig's line is thinner than the trunk's. One byte a vertex, on a log scale.
internal static class VertexRadii
{
    // Flat, or nothing to measure by: no limit.
    public const byte None = byte.MaxValue;

    // Code 0's radius in mesh units, and the codes per doubling: 1 mm to 60 m in steps of 4%.
    public const float Least = 0.001f;
    public const float PerDoubling = 16;

    // A turn of the normal under this, squared, is flat: a thousandth, a few steps of the packed normal.
    private const float Flat = 1e-6f;

    public static byte[] Of(ReadOnlySpan<PackedVertex> vertices, ReadOnlySpan<uint> indices)
    {
        var normals = new float3[vertices.Length];
        var least = new float[vertices.Length];
        for (var i = 0; i < vertices.Length; i++)
        {
            normals[i] = PackedVertex.Decode(vertices[i].Normal);
            least[i] = float.PositiveInfinity;
        }

        for (var i = 0; i < indices.Length; i += 3)
        {
            var (a, b, c) = ((int)indices[i], (int)indices[i + 1], (int)indices[i + 2]);
            Measure(vertices, normals, least, a, b);
            Measure(vertices, normals, least, b, c);
            Measure(vertices, normals, least, c, a);
        }

        var codes = new byte[vertices.Length];
        for (var i = 0; i < codes.Length; i++)
        {
            // Half the log of the square.
            codes[i] = float.IsPositiveInfinity(least[i])
                ? None
                : (byte)Math.Clamp(MathF.Round(PerDoubling * 0.5f * MathF.Log2(least[i] / (Least * Least))), 0, None - 1);
        }

        return codes;
    }

    private static void Measure(ReadOnlySpan<PackedVertex> vertices, float3[] normals, float[] least, int a, int b)
    {
        var turn = Squared(normals[a] - normals[b]);
        if (turn <= Flat)
        {
            return;
        }

        // Two vertices at one place, a hard edge or a seam, say nothing of the thickness.
        var length = Squared(vertices[a].Position - vertices[b].Position);
        if (!(length > 0))
        {
            return;
        }

        var radius = length / turn;
        least[a] = MathF.Min(least[a], radius);
        least[b] = MathF.Min(least[b], radius);
    }

    private static float Squared(float3 v) => (v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z);
}
