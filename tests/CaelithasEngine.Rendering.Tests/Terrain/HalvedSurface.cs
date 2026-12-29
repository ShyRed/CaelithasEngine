using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Tests.Terrain;

// A Surface with two Surface Classes, "east" and "west" of a place, that meet along its meridian. isTurned: the same with its table the other way round.
internal sealed class HalvedSurface(ISurface ground, double3 place, bool isTurned = false) : ISurface
{
    private readonly double3 _east = double3.Cross(new double3(0, 0, 1), place);

    public double Radius => ground.Radius;

    public bool IsForLookingOnly => ground.IsForLookingOnly;

    public IReadOnlyList<SurfaceClass> Classes { get; } = isTurned ? [new("east"), new("west")] : [new("west"), new("east")];

    public SurfaceClass? SampleClass(double3 direction) => Classes[double3.Dot(direction, _east) > 0 == isTurned ? 0 : 1];

    public HeightRange Bounds(NodeId node) => ground.Bounds(node);

    public double LevelError(int nodeLevel) => ground.LevelError(nodeLevel);

    public double NodeError(NodeId area, int nodeLevel) => ground.NodeError(area, nodeLevel);

    public SurfaceEstimate Estimate(NodeId node) => ground.Estimate(node);

    public void Build(NodeId node, SurfaceChunk chunk) => ground.Build(node, chunk);

    public SurfaceSample Sample(double3 direction) => ground.Sample(direction);

    public LiquidSample SampleLiquid(double3 direction) => ground.SampleLiquid(direction);
}
