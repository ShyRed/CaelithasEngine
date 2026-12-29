using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Tests.Terrain;

/// <summary>A ball with ribs side by side around one place, and smooth elsewhere. As a generated body's ground with hills does, it takes its normals from
/// a Surface Chunk's own points.</summary>
/// <param name="radius">In metres.</param>
/// <param name="middle">A unit direction, the ribs' middle.</param>
/// <param name="reach">How far from it they go, in metres.</param>
/// <param name="width">From one rib to the next, in metres.</param>
/// <param name="slope">How steep they are at most, as a rise over a run.</param>
internal sealed class RibbedSurface(double radius, double3 middle, double reach, double width, double slope) : ISurface
{
    private readonly double3 _across = Unit(double3.Cross(middle, new double3(0, 0, 1)));
    private readonly double _height = slope * width / (2 * Math.PI);

    public double Radius => radius;

    public bool IsForLookingOnly => false;

    // Nodes built so far, by any thread.
    public int Built => _built;

    private int _built;

    public HeightRange Bounds(NodeId node) => new(-_height, _height);

    // Of a smooth ball a hundredth of the points' spacing is plenty.
    public double LevelError(int level) => 0.01 * DetailView.Spacing(radius, level);

    public double NodeError(NodeId area, int level)
    {
        var node = CubeSphere.Bounds(area, radius, Bounds(area));
        return (node.Centre - (middle * radius)).Length() - node.Radius < reach ? Math.Max(Math.Min(_height, DetailView.Spacing(radius, level)), LevelError(level)) : LevelError(level);
    }

    public SurfaceEstimate Estimate(NodeId node) => default;

    public SurfaceSample Sample(double3 direction) => new(Height(direction), direction);

    public void Build(NodeId node, SurfaceChunk chunk)
    {
        Interlocked.Increment(ref _built);
        chunk.Node = node;
        for (var j = -SurfaceChunk.Border; j < SurfaceChunk.Samples + SurfaceChunk.Border; j++)
        {
            for (var i = -SurfaceChunk.Border; i < SurfaceChunk.Samples + SurfaceChunk.Border; i++)
            {
                var index = SurfaceChunk.IndexOf(i, j);
                var point = Point(i, j);
                var normal = Unit(double3.Cross(Point(i + 1, j) - Point(i - 1, j), Point(i, j + 1) - Point(i, j - 1)));
                (chunk.Heights[index], chunk.Points[index], chunk.Normals[index]) = ((float)(point.Length() - radius), point, SurfaceChunk.EncodeNormal(normal));
            }
        }

        double3 Point(int i, int j)
        {
            var scale = 1.0 / ((long)SurfaceChunk.Quads << node.Level);
            var direction = CubeSphere.Direction(node.Face, (((long)node.X * SurfaceChunk.Quads) + i) * scale, (((long)node.Y * SurfaceChunk.Quads) + j) * scale);
            return direction * (radius + Height(direction));
        }
    }

    private double Height(double3 direction)
    {
        var (off, along) = ((direction - middle) * radius, double3.Dot(direction, _across) * radius);
        return off.Length() < reach ? _height * Math.Sin(2 * Math.PI * along / width) : 0;
    }

    private static double3 Unit(double3 v) => v * (1 / v.Length());
}
