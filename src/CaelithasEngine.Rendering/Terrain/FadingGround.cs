using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Rendering.Terrain;

// The ground a terrain draws while it goes from one Surface to the next (TerrainStreamer): between the two at every point, by
// one weight for all of it. For standing a camera on and selecting Nodes by, for looking only. Nothing is built from it:
// what is built for a step holds both grounds (SurfaceChunk.BuildStep).
[VisualOutput]
internal sealed class FadingGround(IGroundStep step) : ISurface
{
    // 0 for the ground before the step, 1 for the one after it.
    public double Weight { get; set; }

    public double Radius => step.After.Radius;

    public bool IsForLookingOnly => true;

    public bool FitsGrid => step.Before.FitsGrid || step.After.FitsGrid;

    public HeightRange Bounds(NodeId node)
    {
        var (before, after) = (step.Before.Bounds(node), step.After.Bounds(node));
        return new HeightRange(double.Lerp(before.Min, after.Min, Weight), double.Lerp(before.Max, after.Max, Weight));
    }

    // The ground before's until the step ends, as Nodes are selected by it (TerrainStreamer._judged).
    public double LevelError(int level) => step.Before.LevelError(level);

    // The larger, as they are judged: ground that gets rougher is fine enough before any of that shows.
    public double NodeError(NodeId area, int level) => Math.Max(step.Before.NodeError(area, level), step.After.NodeError(area, level));

    public SurfaceEstimate Estimate(NodeId node) => (Weight < 0.5 ? step.Before : step.After).Estimate(node);

    public SurfaceSample Sample(double3 direction)
    {
        var (before, after) = (step.Before.Sample(direction), step.After.Sample(direction));
        var normal = before.Normal + ((after.Normal - before.Normal) * Weight);
        return new SurfaceSample(double.Lerp(before.Height, after.Height, Weight), normal / normal.Length());
    }

    public SurfaceClass? SampleClass(double3 direction) => step.After.SampleClass(direction);

    public IReadOnlyList<SurfaceClass> Classes => step.After.Classes;

    public void BuildClasses(SurfaceChunk chunk, Span<ushort> classes) => step.After.BuildClasses(chunk, classes);

    public LiquidSample SampleLiquid(double3 direction) => step.After.SampleLiquid(direction);

    public HeightRange LiquidBounds(NodeId node) => step.After.LiquidBounds(node);

    public void BuildLiquid(NodeId node, Span<LiquidSample> samples) => step.After.BuildLiquid(node, samples);

    public void Build(NodeId node, SurfaceChunk chunk) =>
        throw new InvalidOperationException("This ground is on its way from one Surface to the next: build Nodes from exact ground, or once TerrainInstance.IsChanging is false.");
}
