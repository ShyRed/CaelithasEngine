using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Tests.Terrain;

/// <summary>A level ball with one straight wall along a great circle, and level ground on top of it.</summary>
/// <param name="radius">In metres.</param>
/// <param name="back">A unit direction, from the wall's foot into it.</param>
/// <param name="slope">How far the wall rises for each metre into it.</param>
/// <param name="top">Its height in metres.</param>
internal sealed class WallSurface(double radius, double3 back, double slope, double top) : ISurface
{
    public double Radius => radius;

    public bool IsForLookingOnly => false;

    public HeightRange Bounds(NodeId node) => new(0, top);

    // So a view takes the finest Nodes it may.
    public double LevelError(int level) => 8_000 >> level;

    public SurfaceEstimate Estimate(NodeId node) => default;

    public SurfaceSample Sample(double3 direction)
    {
        var into = radius * Math.Asin(double3.Dot(direction, back)) * slope;
        var normal = into > 0 && into < top ? direction - (back * slope) : direction;
        return new(Math.Clamp(into, 0, top), normal / normal.Length());
    }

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
                var (height, normal) = Sample(direction);
                (chunk.Heights[index], chunk.Points[index], chunk.Normals[index]) = ((float)height, direction * (radius + height), SurfaceChunk.EncodeNormal(normal));
            }
        }
    }
}
