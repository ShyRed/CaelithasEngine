using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Animation.Tests;

// Round hills of a height and a length, in metres: ground with a slope in every direction and an exact normal.
internal sealed class HillySurface(double radius, double height, double length) : ISurface
{
    public double Radius => radius;

    public bool IsForLookingOnly => false;

    public HeightRange Bounds(NodeId node) => new(-3 * height, 3 * height);

    public SurfaceEstimate Estimate(NodeId node) => new(0, 0.3f, 0);

    public void Build(NodeId node, SurfaceChunk chunk) => throw new NotSupportedException();

    public SurfaceSample Sample(double3 direction)
    {
        var p = direction * (radius * 2 * Math.PI / length);
        var gradient = new double3(Math.Cos(p.X), Math.Cos(p.Y), Math.Cos(p.Z)) * (height * 2 * Math.PI / length);
        gradient -= direction * double3.Dot(gradient, direction);
        var normal = direction - gradient;
        return new SurfaceSample(height * (Math.Sin(p.X) + Math.Sin(p.Y) + Math.Sin(p.Z)), normal / normal.Length());
    }
}
