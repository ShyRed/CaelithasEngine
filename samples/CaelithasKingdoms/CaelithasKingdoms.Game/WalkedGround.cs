using Brutal.Numerics;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Game;

// Another world's exact ground as one Surface, for feet: it asks for the Node below each place, as a step may lead into the next one.
// drawn: answers where the exact ground isn't made yet. That is beyond where the player can walk, so at most one foot is off for a while.
internal sealed class WalkedGround(IExactGround ground, ISurface drawn) : ISurface
{
    private readonly int _level = Math.Max(CubeSphere.ContactLevel(ground.Radius), ground.CoarsestLevel);

    public double Radius => ground.Radius;

    public bool IsForLookingOnly => false;

    public bool IsOf(IExactGround other) => ReferenceEquals(ground, other);

    public SurfaceSample Sample(double3 direction) => At(CubeSphere.NodeAt(direction, _level)).Sample(direction);

    public LiquidSample SampleLiquid(double3 direction) => At(CubeSphere.NodeAt(direction, _level)).SampleLiquid(direction);

    public HeightRange Bounds(NodeId node) => At(node).Bounds(node);

    public SurfaceEstimate Estimate(NodeId node) => At(node).Estimate(node);

    public void Build(NodeId node, SurfaceChunk chunk) => At(node).Build(node, chunk);

    private ISurface At(NodeId node) => ground.TryGround(node, out var exact) ? exact : drawn;
}
