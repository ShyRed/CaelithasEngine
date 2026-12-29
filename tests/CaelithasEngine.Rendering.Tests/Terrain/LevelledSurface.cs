using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Tests.Terrain;

// A Surface whose ground lies differently at each level, by up to that level's error and another way at every place: as one that leaves
// out what a level's grid can't hold, only rougher. Two Nodes of a level still agree on what they share.
internal sealed class LevelledSurface(ISurface ground) : ISurface
{
    public double Radius => ground.Radius;

    public bool IsForLookingOnly => ground.IsForLookingOnly;

    // Whether it lies differently again with every second point of it drawn.
    public bool FitsGrid { get; init; } = true;

    public HeightRange Bounds(NodeId node)
    {
        var (range, most) = (ground.Bounds(node), ground.LevelError(node.Level));
        return new HeightRange(range.Min - most, range.Max + most);
    }

    public double LevelError(int nodeLevel) => ground.LevelError(nodeLevel);

    public double NodeError(NodeId area, int nodeLevel) => ground.NodeError(area, nodeLevel);

    public SurfaceEstimate Estimate(NodeId node) => ground.Estimate(node);

    public void Build(NodeId node, SurfaceChunk chunk)
    {
        ground.Build(node, chunk);
        for (var j = 0; j < SurfaceChunk.Samples; j++)
        {
            for (var i = 0; i < SurfaceChunk.Samples; i++)
            {
                var index = SurfaceChunk.IndexOf(i, j);
                var direction = CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads);
                var higher = ground.LevelError(node.Level) * Math.Sin((direction.X * 7.1e6) + (direction.Y * 5.3e6) + (direction.Z * 3.7e6) + node.Level + (FitsGrid ? 0.5 * chunk.GridStep : 0));
                chunk.Heights[index] += (float)higher;
                chunk.Points[index] += direction * higher;
            }
        }
    }

    public SurfaceSample Sample(double3 direction) => ground.Sample(direction);

    public LiquidSample SampleLiquid(double3 direction) => ground.SampleLiquid(direction);
}
