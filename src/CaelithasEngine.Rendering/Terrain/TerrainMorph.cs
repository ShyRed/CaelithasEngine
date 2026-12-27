using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

// The CPU mirror of terrain.slang's morph (docs/design/terrain-rendering.md), which tests hold to: each odd vertex of a
// Node's 65 × 65 grid slides in 3D towards the midpoint of the two even vertices the coarser level draws a straight edge
// between. With every quad's diagonal from (i, j) to (i + 1, j + 1), as the shared grid mesh draws it, the fully morphed
// grid is the coarser level's grid exactly: the both-odd vertex lands on its quad's diagonal. A grid of every step-th row
// and column (TerrainGrid) does the same one step wider: those whose index is odd in steps slide, to the midpoint of
// their neighbours a step away, so they end on the coarser level's grid of the same step.
internal static class TerrainMorph
{
    // The morph band ends this share of its width early, as CDLOD's code does, so a level is fully morphed before the
    // coarser level takes over.
    private const double EarlyEnd = 0.01;

    // A Node's morph band in metres from the camera, as selection gave it (SelectedNode.MorphStart, MorphEnd): from where its vertices start
    // to slide to where they reach the coarser grid. Level 0 has nothing coarser, so it never morphs.
    public static float2 Range(double start, double end)
    {
        if (double.IsInfinity(end))
        {
            // Never reached, and finite with a width, so the shader's division stays defined.
            return new float2(float.MaxValue * 0.5f, float.MaxValue);
        }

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

    // The same where some edges end their morph elsewhere (SelectedNode.MixedEdges): both Nodes beside such an edge work its
    // band out from the one end they share, in the same steps, as the shader does. That end is rounded down by up to an
    // eighth (up to 1 m under that), to fit a byte: earlier is safe, as the coarser of the two then finds the edge morphed when it takes over.
    [HotPath]
    public static float EdgeFactor(int i, int j, NodeEdges coarser, NodeEdges finer, NodeEdges mixed, in double4 ends, float2 range, float distance)
    {
        var edge = Edge(i, j);
        if ((mixed & edge) == 0)
        {
            return EdgeFactor(i, j, coarser, finer, Factor(distance, range));
        }

        var end = EdgeEnd(EdgeCode(ends[BitOperations.TrailingZeroCount((uint)edge)]));
        return Math.Clamp(((distance / end) - EdgeStart) / EdgeWidth, 0f, 1f);
    }

    // Where an edge's morph ends, as a byte: 5 bits of exponent and 3 of fraction, from 1 m on.
    public static uint EdgeCode(double end) =>
        Math.Min((BitConverter.SingleToUInt32Bits((float)Math.Clamp(end, 1, 1e12)) - One) >> 20, 255);

    public static float EdgeEnd(uint code) => BitConverter.UInt32BitsToSingle((code << 20) + One);

    // The bits of 1f, and an edge's band in shares of where it ends, as Range has it.
    private const uint One = 0x3F80_0000;
    private const float EdgeStart = 0.75f;
    private const float EdgeWidth = 0.2475f;

    // The two vertices a vertex slides between the midpoint of: itself twice when both indices are even in steps. i and j
    // are multiples of step, 1 or 2.
    [HotPath]
    public static (int2 A, int2 B) Targets(int i, int j, int step)
    {
        var di = i & step;
        var dj = j & step;
        return (new int2(i - di, j - dj), new int2(i + di, j + dj));
    }

    // A vertex of a tile (SurfaceChunk.IndexOf layout) after morphing by factor. A vertex that does not move is v itself,
    // and the targets are summed in the order of their bits, so neighbours facing each other the other way round, across
    // a cube edge, take the same steps (terrain.slang does the same: drivers may reassociate).
    [HotPath]
    public static float3 Position(ReadOnlySpan<float3> vertices, int i, int j, int step, float factor)
    {
        var v = vertices[SurfaceChunk.IndexOf(i, j)];
        if (((i | j) & step) == 0 || factor == 0)
        {
            return v;
        }

        var (a, b) = Targets(i, j, step);
        var ra = vertices[SurfaceChunk.IndexOf(a.X, a.Y)];
        var rb = vertices[SurfaceChunk.IndexOf(b.X, b.Y)];
        var (first, second) = Before(rb, ra) ? (rb, ra) : (ra, rb);
        var middle = (first + second) * 0.5f;
        return v + ((middle - v) * factor);
    }

    // terrain.slang's before: x orders before y by its bits, x first.
    private static bool Before(float3 x, float3 y)
    {
        var (ux, wx) = (BitConverter.SingleToUInt32Bits(x.X), BitConverter.SingleToUInt32Bits(y.X));
        var (uy, wy) = (BitConverter.SingleToUInt32Bits(x.Y), BitConverter.SingleToUInt32Bits(y.Y));
        return ux != wx ? ux < wx : uy != wy ? uy < wy : BitConverter.SingleToUInt32Bits(x.Z) < BitConverter.SingleToUInt32Bits(y.Z);
    }

    // The edge an odd vertex lies on, if any: an odd vertex lies on at most one.
    private static NodeEdges Edge(int i, int j) =>
        i == 0 ? NodeEdges.MinX
        : i == SurfaceChunk.Quads ? NodeEdges.MaxX
        : j == 0 ? NodeEdges.MinY
        : j == SurfaceChunk.Quads ? NodeEdges.MaxY
        : NodeEdges.None;
}
