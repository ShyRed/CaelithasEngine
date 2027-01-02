using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Tests.Terrain;

/// <summary>A ball under a liquid at level 0, whose bed is as high as the test says at so many metres to the east and north of a place.</summary>
/// <param name="radius">In metres.</param>
/// <param name="up">The place, a unit direction.</param>
/// <param name="east">A unit direction square to it.</param>
/// <param name="bed">How high the bed lies there, in metres; below 0 under the liquid.</param>
/// <param name="range">The least and the most of that.</param>
/// <param name="kind">The liquid.</param>
internal sealed class BedSurface(double radius, double3 up, double3 east, Func<double, double, double> bed, HeightRange range, LiquidKind kind) : ISurface
{
    private readonly double3 _north = double3.Cross(up, east);

    public double Radius => radius;

    public bool IsForLookingOnly => false;

    public HeightRange Bounds(NodeId node) => range;

    public double LevelError(int level) => 1_000.0 / (1L << level);

    public SurfaceEstimate Estimate(NodeId node) => default;

    public SurfaceSample Sample(double3 direction) => new(Height(direction), direction);

    public LiquidSample SampleLiquid(double3 direction) => new(kind, 0);

    public void Build(NodeId node, SurfaceChunk chunk)
    {
        chunk.Node = node;
        for (var j = -SurfaceChunk.Border; j < SurfaceChunk.Samples + SurfaceChunk.Border; j++)
        {
            for (var i = -SurfaceChunk.Border; i < SurfaceChunk.Samples + SurfaceChunk.Border; i++)
            {
                var index = SurfaceChunk.IndexOf(i, j);
                var scale = 1.0 / ((long)SurfaceChunk.Quads << node.Level);
                var direction = CubeSphere.Direction(node.Face, (((long)node.X * SurfaceChunk.Quads) + i) * scale, (((long)node.Y * SurfaceChunk.Quads) + j) * scale);
                var height = Height(direction);
                (chunk.Heights[index], chunk.Points[index], chunk.Normals[index]) = ((float)height, direction * (radius + height), SurfaceChunk.EncodeNormal(direction));
            }
        }
    }

    private double Height(double3 direction) => bed(radius * Math.Asin(Math.Clamp(double3.Dot(direction, east), -1, 1)), radius * Math.Asin(Math.Clamp(double3.Dot(direction, _north), -1, 1)));
}
