using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Tests.Terrain;

// A Surface's ground under a sea of water at a level of the test's choice, in metres above the radius: none at negative
// infinity. The rest is the seam's own defaults, as for a game's own Surface that writes SampleLiquid alone.
internal sealed class SeaSurface(ISurface ground, double level, double3 lowest = default, double grade = 0) : ISurface
{
    private readonly LiquidSample _sea = double.IsNegativeInfinity(level) ? LiquidSample.None : new LiquidSample(LiquidKind.Water, level);

    public double Radius => ground.Radius;

    public bool IsForLookingOnly => ground.IsForLookingOnly;

    public HeightRange Bounds(NodeId node) => ground.Bounds(node);

    public double LevelError(int nodeLevel) => ground.LevelError(nodeLevel);

    public double NodeError(NodeId area, int nodeLevel) => ground.NodeError(area, nodeLevel);

    public SurfaceEstimate Estimate(NodeId node) => ground.Estimate(node);

    public void Build(NodeId node, SurfaceChunk chunk) => ground.Build(node, chunk);

    public SurfaceSample Sample(double3 direction) => ground.Sample(direction);

    // With a grade, the level rises by it in every direction away from the lowest point, as a river's does upstream.
    public LiquidSample SampleLiquid(double3 direction) => grade == 0
        ? _sea
        : new LiquidSample(LiquidKind.Water, level + (grade * Radius * Math.Sqrt(Math.Max(1 - Math.Pow(double3.Dot(direction, lowest), 2), 0))));
}
