using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation.Tests;

// Level ground at the top of a body, seen along Z, then a slope down over a length along itself, then level ground again.
internal sealed class SlopeSurface(double radius, double degrees, double length) : ISurface
{
    private readonly double _falls = Math.Tan(degrees * Math.PI / 180);

    // Where the slope ends, in metres along Z from where it begins.
    public double End => length * Math.Cos(degrees * Math.PI / 180);

    public double Radius => radius;

    public bool IsForLookingOnly => false;

    public HeightRange Bounds(NodeId node) => new(-length, 0);

    public SurfaceEstimate Estimate(NodeId node) => new(0, 0.3f, 0);

    public void Build(NodeId node, SurfaceChunk chunk) => throw new NotSupportedException();

    public SurfaceSample Sample(double3 direction)
    {
        var along = direction.Z / direction.Y * radius;
        var normal = new double3(0, 1, along > 0 && along < End ? _falls : 0);
        return new SurfaceSample(-Math.Clamp(along, 0, End) * _falls, normal / normal.Length());
    }
}
