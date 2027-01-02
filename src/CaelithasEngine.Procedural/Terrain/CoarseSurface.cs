using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Terrain;

/// <summary>A generated body's ground as soon as one of its maps exists, for looking only: the map gives the large form and
/// noise the rest.</summary>
/// <remarks>
/// <para>
/// Make one from <see cref="BodyBake.Shape"/> to see the body at once, and another from <see cref="BodyBake.Coarse"/> when
/// that arrives. Each is a Surface of its own with its own bounds, Level Error and estimates; the two differ by hundreds of
/// metres in places.
/// </para>
/// <para>
/// <b>Draw it, and nothing else.</b> Finer ground will take its place where someone goes, so nothing may stand on it, be
/// placed on it, collide with it or be saved with a height from it. <see cref="ISurface.IsForLookingOnly"/> says so, placing
/// refuses it. It is Visual Output (ADR 0029), though it holds heights, because nothing may decide by them.
/// </para>
/// <para>
/// The sea stands at 0 where the body has one: everywhere for any share of ocean above 0, whether
/// <see cref="BodyRecipe.OceanShare"/> sets it or the orbit gives it. The same Recipe and map give the same bits on every
/// machine. Making one takes some tens of milliseconds for the coarse map, so do it on a worker where a Frame counts.
/// Immutable: every member may run on any thread at once, and none allocates.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// if (bake.Shape is { } shape)
/// {
///     var ground = renderer.AddTerrain(new CoarseSurface(bake.Recipe, shape), centre);
/// }
/// </code>
/// </example>
[VisualOutput]
public sealed class CoarseSurface : ISurface
{
    private readonly MapGround _ground;
    private readonly IHeightField _heights;
    private readonly LiquidSample _sea;
    private readonly double[] _errors;
    private readonly PlaceClasses? _classes;

    /// <summary>The ground of one of a body's maps.</summary>
    /// <param name="recipe">What the map was made from, such as <see cref="BodyBake.Recipe"/>.</param>
    /// <param name="map">The whole body's map, at least 64 cells along a face.</param>
    /// <exception cref="ArgumentNullException"><paramref name="map"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A value of the Recipe without a nearest one, such as NaN.</exception>
    /// <exception cref="ArgumentException">The map is a part of a body, is smaller or has no layer <c>height</c>.</exception>
    public CoarseSurface(in BodyRecipe recipe, BodyMap map)
    {
        var made = recipe.Nearest(nameof(recipe));
        var shape = new MapShape(made, map);
        _errors = shape.LevelErrors();
        Relief = shape.Relief;
        _sea = BodyNature.Of(made).OceanShare is 0 ? LiquidSample.None : new LiquidSample(LiquidKind.Water, 0);
        _ground = new MapGround(shape, ice: IceField.Of(made, map, _sea));
        _heights = _ground.Ice?.Over(_ground) ?? _ground;
        _classes = PlaceClasses.Of(made, map, shape.Steep, out _);
        Radius = made.Radius;
    }

    /// <inheritdoc/>
    public double Radius { get; }

    /// <summary>Bounds on every height of the body.</summary>
    public HeightRange Relief { get; }

    /// <inheritdoc/>
    /// <remarks>Always true.</remarks>
    public bool IsForLookingOnly => true;

    /// <inheritdoc/>
    public bool FitsGrid => _ground.FitsGrid;

    /// <inheritdoc/>
    public HeightRange Bounds(NodeId node) => _ground.Bounds(node);

    /// <inheritdoc/>
    /// <remarks>From the map's steepest place and its noise there, the same for every Node of a level.</remarks>
    public double LevelError(int level)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)level, (uint)NodeId.MaxLevel, nameof(level));
        return _errors[level];
    }

    /// <inheritdoc/>
    [HotPath]
    public double NodeError(NodeId area, int level) => _ground.NodeError(area, level, LevelError(level), _ground.LakesIn(area, null), RiverLevels.None);

    /// <inheritdoc/>
    public SurfaceEstimate Estimate(NodeId node) => RockyGround.Estimate(_heights, node, _sea.Level);

    /// <inheritdoc/>
    public void Build(NodeId node, SurfaceChunk chunk) => RockyGround.Build(_heights, Radius, node, chunk);

    /// <inheritdoc/>
    public SurfaceSample Sample(double3 direction) => RockyGround.Sample(_heights, Radius, direction);

    /// <inheritdoc/>
    public SurfaceClass? SampleClass(double3 direction) => _classes?.At(this, _sea, direction);

    /// <inheritdoc/>
    public IReadOnlyList<SurfaceClass> Classes => _classes?.Table ?? SurfaceClasses.None;

    /// <inheritdoc/>
    public void BuildClasses(SurfaceChunk chunk, Span<ushort> classes) => _classes?.Build(this, _sea, chunk, classes);

    /// <inheritdoc/>
    public LiquidSample SampleLiquid(double3 direction) => _ground.Ice?.SeaAt(_ground, direction) ?? _sea;

    /// <inheritdoc/>
    public HeightRange LiquidBounds(NodeId node) => RockyGround.LiquidBounds(_ground.Ice, _sea);

    /// <inheritdoc/>
    public void BuildLiquid(NodeId node, Span<LiquidSample> samples) => RockyGround.FillLiquid(_ground, _ground.Ice, _sea, node, samples);
}
