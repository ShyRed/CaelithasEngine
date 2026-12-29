using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

// The CPU mirror of terrain-nodes.slang's morph (docs/design/terrain-morph.md), which tests hold to: each vertex of a
// Node's 65 × 65 grid slides in 3D onto its parent's ground: an even one to the parent's sample at its place, an odd one to
// the midpoint of the two samples the parent draws a straight edge
// between. With every quad's diagonal from (i, j) to (i + 1, j + 1), as the shared grid mesh draws it, the fully morphed
// grid is the parent's grid exactly: the both-odd vertex lands on its quad's diagonal. So a level may hold less than the one below it. A grid of every step-th row
// and column (TerrainGrid) does the same one step wider: those whose index is odd in steps slide to the midpoint of
// their neighbours a step away, so they end on the parent's grid of the same step.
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

    // What a vertex does, two bits for each place it can have on the Node (Place): morph by its distance, or, where the Node shares it with
    // others, as all of them must: fully, where one is coarser; not at all, where one is finer; or by an end of its own.
    private const uint ByDistance = 0;
    private const uint Fully = 1;
    private const uint Stays = 2;
    private const uint ByOwnEnd = 3;

    // The rules of a Node's edges and corners in one word, as its record carries them.
    [HotPath]
    public static uint Rules(in SelectedNode node)
    {
        var rules = 0u;
        for (var n = 0; n < 4; n++)
        {
            var (edge, corner) = ((NodeEdges)(1 << n), (NodeCorners)(1 << n));
            rules |= RuleOf((node.CoarserEdges & edge) != 0, (node.FinerEdges & edge) != 0, (node.MixedEdges & edge) != 0) << (2 << n);
            rules |= RuleOf((node.CoarserCorners & corner) != 0, (node.FinerCorners & corner) != 0, (node.MixedCorners & corner) != 0) << (2 * (int)PlaceOf(corner));
        }

        return rules;

        static uint RuleOf(bool isCoarser, bool isFiner, bool isMixed) => isCoarser ? Fully : isFiner ? Stays : isMixed ? ByOwnEnd : ByDistance;
    }

    // The same for a Node whose morph is pinned off, as a cached shadow needs it: no vertex goes by a distance.
    [HotPath]
    public static uint Pinned(uint rules)
    {
        var own = rules & (rules >> 1) & 0x5555_5555;
        return rules & ~(own * 3);
    }

    // Whether every vertex of a Node has gone all the way, as the nearest of them is this far off: then it is its parent's grid, and those between
    // two of that grid's lie on the straight line there, so it needs none of them. No edge or corner may stay for a finer Node, or end its
    // morph elsewhere; one that goes onto a coarser Node's grid goes all the way too. The range ends early (EarlyEnd), so rounding can't matter.
    [HotPath]
    public static bool IsAllTheWay(in SelectedNode node, double nearest) =>
        nearest >= node.MorphEnd && node.FinerEdges == NodeEdges.None && node.FinerCorners == NodeCorners.None && node.MixedEdges == NodeEdges.None && node.MixedCorners == NodeCorners.None;

    // Where the mixed edges and corners end their morph, a byte each (EdgeCode). A Node ends its morph elsewhere than one beside it only along
    // its parent's edge, so along one edge of each pair at most: that along x in the low byte, that along y in the next.
    [HotPath]
    public static (uint Edges, uint Corners) Ends(in SelectedNode node)
    {
        var (edges, corners) = (0u, 0u);
        for (var n = 0; n < 4; n++)
        {
            edges |= (node.MixedEdges & (NodeEdges)(1 << n)) == 0 ? 0 : EdgeCode(node.EdgeEnds[n]) << (8 * (n >> 1));
            corners |= (node.MixedCorners & (NodeCorners)(1 << n)) == 0 ? 0 : EdgeCode(node.CornerEnds[n]) << (8 * n);
        }

        return (edges, corners);
    }

    // How far a vertex has morphed, 0 to 1, by its distance from the camera and the Node's rules. Of an end of its own only the byte is known, on
    // all sides: it is rounded down by up to an eighth (up to 1 m under that). Earlier is safe, as the coarser Node then finds it morphed when
    // it takes over.
    [HotPath]
    public static float Factor(in SelectedNode node, int i, int j, float distance)
    {
        var place = (int)Place(i, j);
        var rule = (Rules(node) >> (2 * place)) & 3;
        if (rule == ByOwnEnd)
        {
            var (edges, corners) = Ends(node);
            var code = BitOperations.IsPow2(place) ? edges >> (place < 4 ? 0 : 8) : corners >> (8 * (((place >> 1) & 1) | ((place >> 2) & 2)));
            return Math.Clamp(((distance / EdgeEnd(code & 255)) - EdgeStart) / EdgeWidth, 0f, 1f);
        }

        var range = Range(node.MorphStart, node.MorphEnd);
        return rule == ByDistance ? Math.Clamp((distance - range.X) / (range.Y - range.X), 0f, 1f) : rule & 1;
    }

    // Where an edge's morph ends, as a byte: 5 bits of exponent and 3 of fraction, from 1 m on.
    public static uint EdgeCode(double end) =>
        Math.Min((BitConverter.SingleToUInt32Bits((float)Math.Clamp(end, 1, 1e12)) - One) >> 20, 255);

    public static float EdgeEnd(uint code) => BitConverter.UInt32BitsToSingle((code << 20) + One);

    // The bits of 1f, and an edge's band in shares of where it ends, as Range has it.
    private const uint One = 0x3F80_0000;
    private const float EdgeStart = 0.75f;
    private const float EdgeWidth = 0.2475f;

    // The two samples a vertex slides between the midpoint of, by their place on the Node's own grid: the same twice when both indices are even
    // in steps. i and j are multiples of step, 1 or 2.
    [HotPath]
    public static (int2 A, int2 B) Targets(int i, int j, int step)
    {
        var di = i & step;
        var dj = j & step;
        return (new int2(i - di, j - dj), new int2(i + di, j + dj));
    }

    // The index in its parent's tile of a sample both have, i and j even.
    [HotPath]
    public static int IndexInParent(NodeId node, int i, int j) =>
        SurfaceChunk.IndexOf(((node.X & 1) * (SurfaceChunk.Quads / 2)) + (i >> 1), ((node.Y & 1) * (SurfaceChunk.Quads / 2)) + (j >> 1));

    // Where the shader reads the samples a Node morphs into, in one word: the index of its sample (0, 0) in its parent's slot; from bit 1
    // whether that slot has liquid depths; and from bit 0 whether it is a parent's at all, where every second sample of the Node is the
    // next. A Node without one names its own slot and morphs within itself.
    [HotPath]
    public static uint TileCode(NodeId node, int slot, bool isParent, bool hasDepths) =>
        (uint)((slot * TilePool.Samples) + (isParent ? IndexInParent(node, 0, 0) : SurfaceChunk.IndexOf(0, 0))) << 2 | (hasDepths ? 2u : 0) | (isParent ? 1u : 0);

    // A vertex of a tile (SurfaceChunk.IndexOf layout) after morphing by factor into its parent's tile; coarser is the tile itself for a Node
    // without one. A vertex that does not move is v itself, one that is all the way there the midpoint itself,
    // and the targets are summed in the order of their bits, so neighbours facing each other the other way round, across
    // a cube edge, take the same steps (terrain-nodes.slang does the same: drivers may reassociate).
    [HotPath]
    public static float3 Position(NodeId node, ReadOnlySpan<float3> vertices, ReadOnlySpan<float3> coarser, int i, int j, int step, float factor)
    {
        var v = vertices[SurfaceChunk.IndexOf(i, j)];
        if (factor == 0)
        {
            return v;
        }

        var (a, b) = Targets(i, j, step);
        var hasParent = node.Level > 0 && coarser != vertices;
        var ra = coarser[hasParent ? IndexInParent(node, a.X, a.Y) : SurfaceChunk.IndexOf(a.X, a.Y)];
        var rb = coarser[hasParent ? IndexInParent(node, b.X, b.Y) : SurfaceChunk.IndexOf(b.X, b.Y)];
        var (first, second) = Before(rb, ra) ? (rb, ra) : (ra, rb);
        var middle = (first + second) * 0.5f;
        return factor == 1 ? middle : v + ((middle - v) * factor);
    }

    // terrain-nodes.slang's before: x orders before y by its bits, x first.
    private static bool Before(float3 x, float3 y)
    {
        var (ux, wx) = (BitConverter.SingleToUInt32Bits(x.X), BitConverter.SingleToUInt32Bits(y.X));
        var (uy, wy) = (BitConverter.SingleToUInt32Bits(x.Y), BitConverter.SingleToUInt32Bits(y.Y));
        return ux != wx ? ux < wx : uy != wy ? uy < wy : BitConverter.SingleToUInt32Bits(x.Z) < BitConverter.SingleToUInt32Bits(y.Z);
    }

    // Where a vertex lies on the Node: 0 inside, one of NodeEdges' bits on an edge, two of them on a corner.
    private static uint Place(int i, int j) =>
        (i == 0 ? 1u : i == SurfaceChunk.Quads ? 2u : 0) | (j == 0 ? 4u : j == SurfaceChunk.Quads ? 8u : 0);

    private static uint PlaceOf(NodeCorners corner) => corner switch
    {
        NodeCorners.MinXMinY => 5,
        NodeCorners.MaxXMinY => 6,
        NodeCorners.MinXMaxY => 9,
        _ => 10,
    };
}
