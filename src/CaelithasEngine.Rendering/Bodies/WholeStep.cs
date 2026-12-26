using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Bodies;

// From one ground to a wholly different one on the same radius with the same liquid: a body's first shape to its coarse map,
// or one body to the one that replaces it.
[VisualOutput]
internal sealed class WholeStep : IGroundStep
{
    public WholeStep(ISurface before, ISurface after)
    {
        (Before, After) = (before, after);
        for (var face = 0; face < 6; face++)
        {
            var root = new NodeId(face, 0, 0, 0);
            var (was, now) = (before.Bounds(root), after.Bounds(root));
            Largest = Math.Max(Largest, Math.Max(now.Max - was.Min, was.Max - now.Min));
        }
    }

    public ISurface Before { get; }

    public ISurface After { get; }

    public double Largest { get; }

    public static bool IsPossible(ISurface before, ISurface after)
    {
        var root = new NodeId(0, 0, 0, 0);
        return before.Radius == after.Radius && before.LiquidBounds(root).Equals(after.LiquidBounds(root));
    }

    public bool Differs(NodeId node) => true;

    public bool IsFinal(NodeId node) => false;

    [HotPath]
    public void Build(NodeId node, SurfaceChunk chunk, Span<float> higher, Span<uint> normalsBefore)
    {
        Before.Build(node, chunk);
        chunk.Heights.CopyTo(higher);
        chunk.Normals.CopyTo(normalsBefore);
        After.Build(node, chunk);
        for (var n = 0; n < higher.Length; n++)
        {
            higher[n] = chunk.Heights[n] - higher[n];
        }
    }
}
