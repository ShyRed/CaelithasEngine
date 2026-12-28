using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Tests.Terrain;

/// <summary>A ball with one river along a great circle, in a bed that a coarse grid misses.</summary>
/// <param name="radius">In metres.</param>
/// <param name="left">A unit direction square to the river, to its left.</param>
/// <param name="width">From bank to bank, in metres.</param>
internal sealed class RiverSurface(double radius, double3 left, double width) : ISurface
{
    private const double Banks = 3;
    private const double Reach = 800;

    public double Radius => radius;

    public bool IsForLookingOnly => false;

    public HeightRange Bounds(NodeId node) => new(-1, Banks);

    // So a view takes the finest Nodes it may.
    public double LevelError(int level) => 8_000 >> level;

    public SurfaceEstimate Estimate(NodeId node) => default;

    public SurfaceSample Sample(double3 direction) => new(Height(direction), direction);

    public void Build(NodeId node, SurfaceChunk chunk)
    {
        chunk.Node = node;
        var scale = 1.0 / ((long)SurfaceChunk.Quads << node.Level);
        for (var j = -SurfaceChunk.Border; j < SurfaceChunk.Samples + SurfaceChunk.Border; j++)
        {
            for (var i = -SurfaceChunk.Border; i < SurfaceChunk.Samples + SurfaceChunk.Border; i++)
            {
                var index = SurfaceChunk.IndexOf(i, j);
                var direction = CubeSphere.Direction(node.Face, (((long)node.X * SurfaceChunk.Quads) + i) * scale, (((long)node.Y * SurfaceChunk.Quads) + j) * scale);
                var height = Height(direction);
                (chunk.Heights[index], chunk.Points[index], chunk.Normals[index]) = ((float)height, direction * (radius + height), SurfaceChunk.EncodeNormal(direction));
            }
        }
    }

    public LiquidSample SampleLiquid(double3 direction) =>
        new(LiquidKind.Water, 0) { Across = (float)Across(direction), RiverWidth = Math.Abs(Across(direction)) < Reach ? (float)width : 0, IsRiver = true };

    private double Across(double3 direction) => radius * Math.Asin(double3.Dot(direction, left));

    private double Height(double3 direction) => Math.Clamp(Math.Abs(Across(direction)) - (width / 2), -1, Banks);
}
