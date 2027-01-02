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

    // The same for a body without rivers in its ground, with the ice on its sea.
    private readonly IHeightField _heights;
    private readonly LiquidSample _sea;
    private readonly double[] _errors;
    private readonly PlaceClasses? _classes;

    /// <param name="region">The region's change.</param>
    /// <param name="coarse">The body's coarse ground.</param>
    /// <param name="small">The region's small rivers, with all their ends found; null for none.</param>
    /// <param name="errors">The body's Level Errors for exact ground.</param>
    /// <param name="sea">Its sea.</param>
    /// <param name="radius">Its radius, in metres.</param>
    /// <param name="classes">What covers its places; null for nothing.</param>
    public FineSurface(BakedRegion region, MapGround coarse, RiverCells? small, double[] errors, in LiquidSample sea, double radius, PlaceClasses? classes)
    {
        _region = region;
        _ground = new Changed(coarse, region.Field, small);
        _heights = _ground.Rivers is null && coarse.Ice is { } ice ? ice.Over(_ground) : _ground;
        _errors = errors;
        _sea = sea;
        _classes = classes;
        Radius = radius;
    }

    public double Radius { get; }

    public bool IsForLookingOnly => false;

    /// <inheritdoc/>
    public bool FitsGrid => _ground.Coarse.FitsGrid;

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

    /// <inheritdoc/>
    [HotPath]
    public double NodeError(NodeId area, int level) => _ground.Coarse.NodeError(area, level, LevelError(level), _ground.LakesIn(area), _ground.Coarse.AsksForRivers ? _ground.LevelsIn(area) : RiverLevels.None);

    public SurfaceEstimate Estimate(NodeId node)
    {
        Check(node);
        return RockyGround.Estimate(_heights, node, _sea.Level);
    }

    public void Build(NodeId node, SurfaceChunk chunk)
    {
        Check(node);
        if (_ground.Rivers is null)
        {
            RockyGround.Build(_heights, Radius, node, chunk);
        }
        else
        {
            RiverGround.Build(_ground, Radius, node, chunk);
        }
    }

    public SurfaceSample Sample(double3 direction)
    {
        // Not by the Node it lies in: a Node this holds may end where the next one, not held, begins, and that edge is exact. Farther from
        // every Node it holds a place may have its ground and lack a small river, as that needs solves from farther away and nothing here says
        // that one is missing: ask only for places in such a Node.
        SurfaceSample sample;
        try
        {
            sample = _ground.Rivers is null ? RockyGround.Sample(_heights, Radius, direction) : RiverGround.Sample(_ground, Radius, direction);
        }
        catch (ArgumentException outside)
        {
            throw NoGround($"{direction}", outside);
        }

        return double.IsNaN(sample.Height) ? throw NoGround($"{direction}") : sample;
    }

    /// <summary>The ground's height and the level of the liquid there, negative infinity for none: what <see cref="Sample"/> and
    /// <see cref="SampleLiquid"/> say, in a sixth of the time, as nobody asks how the ground slopes. NaN where it has no ground.</summary>
    [HotPath]
    internal double Height(double3 direction, out double level)
    {
        if (_ground.Rivers is null)
        {
            level = SampleLiquid(direction).Level;
            return _heights.Height(direction);
        }

        var height = _ground.Height(direction, isSparse: true, hasSmall: true, grid: 0, out var water);
        level = water.Highest(_sea.Level);
        return height;
    }

    public SurfaceClass? SampleClass(double3 direction) => _classes?.At(this, _sea, direction);

    public IReadOnlyList<SurfaceClass> Classes => _classes?.Table ?? SurfaceClasses.None;

    public void BuildClasses(SurfaceChunk chunk, Span<ushort> classes) => _classes?.Build(this, _sea, chunk, classes);

    public LiquidSample SampleLiquid(double3 direction) => _ground.Rivers is null ? _ground.Coarse.Ice?.SeaAt(_ground, direction) ?? _sea : RiverGround.SampleLiquid(_ground, _sea, direction);

    public HeightRange LiquidBounds(NodeId node) => _ground.Rivers is null ? RockyGround.LiquidBounds(_ground.Coarse.Ice, _sea) : RiverGround.LiquidBounds(_ground, _sea, node, Bounds(node));

    public void BuildLiquid(NodeId node, Span<LiquidSample> samples)
    {
        if (_ground.Rivers is null)
        {
            RockyGround.FillLiquid(_ground, _ground.Coarse.Ice, _sea, node, samples);
        }
        else
        {
            RiverGround.FillLiquid(_ground, _sea, node, samples);
        }
    }

    private void Check(NodeId node)
    {
        if (!Holds(node))
        {
            throw NoGround($"{node}");
        }
    }

    private InvalidOperationException NoGround(string place, Exception? cause = null) =>
        new($"{place} has no exact ground here: this Surface answers for Bake Region {_region.Region} as far as it is made. Ask IExactGround.TryGround for each Node.", cause);

    private sealed class Changed(MapGround coarse, BodyField change, RiverCells? small) : IHeightField, IRiverGround
    {
        public RiverField? Rivers => coarse.Rivers;

        public MapGround Coarse => coarse;

        public double SinksBy => coarse.Ice is null ? 0 : IceField.Below;

        public double3 Grain(double3 direction) => coarse.Grain(direction);

        public double Height(double3 direction) =>
            Rivers is null ? coarse.Height(direction) + change.Sample(direction) : Height(direction, isSparse: true, hasSmall: true, grid: 0, out _);

        public double Height(double3 direction, bool isSparse, bool hasSmall, double grid, out RiverWater water) => coarse.Height(direction, Change(direction), hasSmall ? small : null, small?.Lakes, isSparse, grid, out water);

        public double Change(double3 direction) => change.Sample(direction);

        public RiverCells? Small(double3 direction) => small;

        public (double Lowest, double Highest) LakesIn(NodeId node) => coarse.LakesIn(node, small?.Lakes);

        public RiverLevels LevelsIn(NodeId node)
        {
            var levels = Rivers?.LevelsIn(node) ?? RiverLevels.None;
            return small is null ? levels : levels.And(small.LevelsIn(node));
        }

        public double Height(double3 direction, double grid, out double3 gradient)
        {
            var height = coarse.Height(direction, grid, out gradient);
            var more = change.Sample(direction, out var changeGradient);
            gradient += changeGradient;
            return height + more;
        }

        public HeightRange Bounds(NodeId node)
        {
            var (min, max) = change.Range(node);
            return coarse.Bounds(node, min, max, change, small, LevelsIn(node), LakesIn(node));
        }
    }
}
