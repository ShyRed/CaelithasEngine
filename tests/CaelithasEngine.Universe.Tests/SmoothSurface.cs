using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// A bare sphere for selection tests. Its bounds claim relief of 2% of a Node's size, as real terrain's bounds shrink
/// with the Node, so selection meets non-zero height ranges at every level. With a spike, every Node holding the spike's
/// direction claims 50 km more at every level, so neighbours' bounds jump and only balancing keeps their levels close.
/// </summary>
internal sealed class SmoothSurface(double radius, double3? spike = null) : ISurface
{
    public double Radius => radius;

    public HeightRange Bounds(NodeId node)
    {
        var relief = 0.02 * DetailView.NodeError(radius, node.Level) * SurfaceChunk.Quads;
        var peak = spike is { } at && CubeSphere.NodeAt(at, node.Level) == node ? 50_000 : 0;
        return new HeightRange(-relief, relief + peak);
    }

    public SurfaceEstimate Estimate(NodeId node) => new(0, 0.3f, 0);

    public void Build(NodeId node, SurfaceChunk chunk)
    {
        chunk.Node = node;
        chunk.Origin = CubeSphere.LatticeDirection(node, 1, 1, 2) * radius;
        chunk.Heights.Clear();
    }

    public SurfaceSample Sample(double3 direction) => new(0, direction);
}
