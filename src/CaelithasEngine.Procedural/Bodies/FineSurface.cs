using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A Bake Region's exact ground: what something may stand on, collide with and be saved on.</summary>
/// <remarks>
/// <para>
/// It is coarse ground and what the region's stages changed, on top. So where they change nothing it is coarse ground to the
/// bit, and its hills stay where they are when it takes that one's place. Every answer has the same bits whichever
/// regions were made before and from whichever region a shared point is asked.
/// </para>
/// <para>
/// It answers for its own region, where the solves that share in a Node were there; elsewhere it throws. Its Level Error is
/// the body's, the same for every region.
/// </para>
/// </remarks>
[Deterministic]
[GameplayOutput]
internal sealed class FineSurface : ISurface
{
    private readonly BakedRegion _region;
    private readonly Changed _ground;
    private readonly LiquidSample _sea;
    private readonly double[] _errors;

    /// <param name="region">The region's change.</param>
    /// <param name="coarse">The body's coarse ground.</param>
    /// <param name="errors">The body's Level Errors for exact ground.</param>
    /// <param name="sea">Its sea.</param>
    /// <param name="radius">Its radius, in metres.</param>
    /// <param name="rivers">The region's rivers and small lakes; null on a map made without erosion.</param>
    public FineSurface(BakedRegion region, MapGround coarse, double[] errors, in LiquidSample sea, double radius, RegionRivers? rivers)
    {
        Rivers = rivers;
        _region = region;
        _ground = new Changed(coarse, region.Field);
        _errors = errors;
        _sea = sea;
        Radius = radius;
    }

    public double Radius { get; }

    /// <summary>The region's rivers and small lakes, beside those of the whole body. Nothing carves them into the ground yet (W5e).</summary>
    public RegionRivers? Rivers { get; }

    public bool IsForLookingOnly => false;

    /// <summary>Whether it answers for a Node.</summary>
    [HotPath]
    public bool Holds(NodeId node) => _region.IsFinal(node);

    public HeightRange Bounds(NodeId node)
    {
        Check(node);
        return _ground.Bounds(node);
    }

    public double LevelError(int level)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)level, (uint)NodeId.MaxLevel, nameof(level));
        return _errors[level];
    }

    public SurfaceEstimate Estimate(NodeId node)
    {
        Check(node);
        return RockyGround.Estimate(_ground, node, _sea.Level);
    }

    public void Build(NodeId node, SurfaceChunk chunk)
    {
        Check(node);
        RockyGround.Build(_ground, Radius, node, chunk);
    }

    public SurfaceSample Sample(double3 direction)
    {
        // Not by the Node it lies in: a Node this holds may end where the next one, not held, begins, and every place whose
        // cells are final is exact, whichever region is asked.
        SurfaceSample sample;
        try
        {
            sample = RockyGround.Sample(_ground, Radius, direction);
        }
        catch (ArgumentException outside)
        {
            throw NoGround($"{direction}", outside);
        }

        return double.IsNaN(sample.Height) ? throw NoGround($"{direction}") : sample;
    }

    public LiquidSample SampleLiquid(double3 direction) => _sea;

    public HeightRange LiquidBounds(NodeId node) => new(_sea.Level, _sea.Level);

    public void BuildLiquid(NodeId node, Span<LiquidSample> samples) => RockyGround.FillLiquid(_sea, samples);

    private void Check(NodeId node)
    {
        if (!Holds(node))
        {
            throw NoGround($"{node}");
        }
    }

    private InvalidOperationException NoGround(string place, Exception? cause = null) =>
        new($"{place} has no exact ground here: this Surface answers for Bake Region {_region.Region} as far as it is made. Ask IExactGround.TryGround for each Node.", cause);

    private sealed class Changed(MapGround coarse, BodyField change) : IHeightField
    {
        public double Height(double3 direction) => coarse.Height(direction) + change.Sample(direction);

        public double Height(double3 direction, out double3 gradient)
        {
            var height = coarse.Height(direction, out gradient);
            var more = change.Sample(direction, out var changeGradient);
            gradient += changeGradient;
            return height + more;
        }

        public HeightRange Bounds(NodeId node)
        {
            var (min, max) = change.Range(node);
            return coarse.Bounds(node, min, max);
        }
    }
}
