using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

// The CPU mirror of terrain.slang's morph (docs/design/terrain-rendering.md), which tests hold to: each odd vertex of a
// Node's 65 × 65 grid slides in 3D towards the midpoint of the two even vertices the coarser level draws a straight edge
// between. With every quad's diagonal from (i, j) to (i + 1, j + 1), as the shared grid mesh draws it, the fully morphed
// grid is the coarser level's grid exactly: the both-odd vertex lands on its quad's diagonal.
internal static class TerrainMorph
{
    // The morph band ends this share of its width early, as CDLOD's code does, so a level is fully morphed before the
    // coarser level takes over.
    private const double EarlyEnd = 0.01;

    // A level's morph band in metres from the camera: from where its vertices start to slide to where they reach the
    // coarser grid. Level 0 has nothing coarser, so it never morphs.
    public static float2 Range(in DetailView view, double radius, int level)
    {
        if (level == 0)
        {
            // Never reached, and finite with a width, so the shader's division stays defined.
            return new float2(float.MaxValue * 0.5f, float.MaxValue);
        }

        var start = view.MorphStart(radius, level);
        var end = view.MorphEnd(radius, level);
        return new float2((float)start, (float)(end - ((end - start) * EarlyEnd)));
    }

    // The morph factor at a vertex's distance from the camera, 0 to 1.
    [HotPath]
    public static float Factor(float distance, float2 range) => Math.Clamp((distance - range.X) / (range.Y - range.X), 0f, 1f);

    // The factor a vertex uses: odd vertices on an edge facing a coarser Node snap fully onto its grid, and those on an
    // edge facing finer Nodes stay put, so neighbours of any level meet; elsewhere the distance's factor.
    [HotPath]
    public static float EdgeFactor(int i, int j, NodeEdges coarser, NodeEdges finer, float factor)
    {
        var edge = Edge(i, j);
        return (coarser & edge) != 0 ? 1f : (finer & edge) != 0 ? 0f : factor;
    }

    // The two vertices a vertex slides between the midpoint of: itself twice when both indices are even.
    [HotPath]
    public static (int2 A, int2 B) Targets(int i, int j)
    {
        var di = i & 1;
        var dj = j & 1;
        return (new int2(i - di, j - dj), new int2(i + di, j + dj));
    }

    // A vertex of a tile (SurfaceChunk.IndexOf layout) after morphing by factor.
    [HotPath]
    public static float3 Position(ReadOnlySpan<float3> vertices, int i, int j, float factor)
    {
        var (a, b) = Targets(i, j);
        var v = vertices[SurfaceChunk.IndexOf(i, j)];
        var middle = (vertices[SurfaceChunk.IndexOf(a.X, a.Y)] + vertices[SurfaceChunk.IndexOf(b.X, b.Y)]) * 0.5f;
        return v + ((middle - v) * factor);
    }

    // The edge an odd vertex lies on, if any: an odd vertex lies on at most one.
    private static NodeEdges Edge(int i, int j) =>
        i == 0 ? NodeEdges.MinX
        : i == SurfaceChunk.Quads ? NodeEdges.MaxX
        : j == 0 ? NodeEdges.MinY
        : j == SurfaceChunk.Quads ? NodeEdges.MaxY
        : NodeEdges.None;
}
