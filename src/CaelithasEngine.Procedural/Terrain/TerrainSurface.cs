using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Terrain;

/// <summary>
/// A body's rocky ground: an <see cref="ISurface"/> whose heights and normals are pure functions of direction, from two
/// layers of <see cref="Fbm"/> noise.
/// </summary>
/// <remarks>
/// <para>
/// The height below a unit direction <c>d</c> is <see cref="TerrainRecipe.BaseHeight"/> plus the continents and the
/// detail layers, each sampled at <c>d</c> itself: noise in 3D direction space has no seams on the cube-sphere and no
/// poles. The normal comes from the layers' analytic gradient: the gradient's part along the ground, divided by the
/// distance from the centre, tilts the direction (<c>n ∝ d − ∇ₜh / (R + h)</c>). So a vertex shared by two Nodes, which
/// <see cref="CubeSphere.LatticeDirection"/> gives the same bits from both, gets the same height and normal from both.
/// </para>
/// <para>
/// <see cref="Bounds"/> samples each layer once at the Node's centre and bounds the rest of the Node by the noise's
/// curvature (<see cref="Fbm.Range"/>), so it is conservative and shrinks with the Node, at about the cost of one
/// <see cref="Sample"/>. <see cref="LevelError"/> bounds each level's drawn grid from the noise's spectrum, so flat ground
/// refines less than rough ground. The liquid is one sea at one level. Immutable: every member may run on any thread at
/// once, and none allocates.
/// </para>
/// </remarks>
[Deterministic]
[GameplayOutput]
public sealed class TerrainSurface : ISurface, IHeightField
{
    private readonly Fbm _continents;
    private readonly Fbm _detail;
    private readonly double _base;
    private readonly LiquidSample _sea;
    private readonly double[] _errors = new double[NodeId.MaxLevel + 1];

    internal TerrainSurface(in TerrainRecipe recipe)
    {
        Recipe = recipe;
        Radius = recipe.Radius;
        _base = recipe.BaseHeight;

        // Adding 0 makes a negative zero positive: the two share a key.
        _sea = recipe.Liquid is { } liquid ? new LiquidSample(liquid, recipe.SeaLevel + 0.0) : LiquidSample.None;
        _continents = new Fbm(recipe.Seed.Derive("continents"), recipe.ContinentOctaves, recipe.Radius / recipe.ContinentWavelength, recipe.ContinentHeight);
        _detail = new Fbm(recipe.Seed.Derive("detail"), recipe.DetailOctaves, recipe.Radius / recipe.DetailWavelength, recipe.DetailHeight);
        var reach = _continents.Bound + _detail.Bound;
        Relief = new HeightRange(_base - reach, _base + reach);
        for (var level = 0; level < _errors.Length; level++)
        {
            _errors[level] = BoundError(level);
        }
    }

    /// <summary>The Recipe this Surface was made from.</summary>
    public TerrainRecipe Recipe { get; }

    /// <inheritdoc/>
    public double Radius { get; }

    /// <inheritdoc/>
    public bool IsForLookingOnly => false;

    /// <summary>Bounds on every height of the body.</summary>
    public HeightRange Relief { get; }

    /// <inheritdoc/>
    public HeightRange Bounds(NodeId node)
    {
        var centre = RockyGround.Centre(node, out var reach);
        var (continentMin, continentMax) = _continents.Range(centre, reach);
        var (detailMin, detailMax) = _detail.Range(centre, reach);
        return RockyGround.Padded(_base + continentMin + detailMin, _base + continentMax + detailMax);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// <para>
    /// From the Recipe alone, the same for every Node of a level. A drawn point is <c>Σ λᵢ S(θᵢ)</c> over a triangle's
    /// corners and the ground there is <c>S(θ)</c>, with <c>S = (R + h(d)) · d</c> and <c>d</c> the direction at face
    /// coordinates <c>θ</c>. Taylor's bound gives <c>ρ² / 2</c> times the largest second derivative of <c>S</c> along a
    /// line, with <c>ρ</c> the radius of the smallest circle around the triangle in face coordinates: half its
    /// diagonal. <c>S</c> is a sum, <c>(R + BaseHeight) · d</c> plus <c>hₖ · d</c> per noise octave, so the bound is
    /// too. An octave of amplitude <c>Aₖ</c> and <c>Fₖ</c> cells per radian adds the smaller of
    /// <c>ρ² / 2 · Aₖ (MaxCurvature Fₖ² J² + MaxSlope Fₖ (B + 2 J²) + MaxValue B)</c> and <c>2 · MaxValue · Aₖ</c>, the
    /// range of its values, where <c>J</c> and <c>B</c> are <see cref="CubeSphere.FaceStretch"/> and
    /// <see cref="CubeSphere.FaceBend"/>. Octaves much finer than the grid add their whole range, and coarse ones
    /// fall by four each level.
    /// </para>
    /// <para>
    /// Its inputs are estimates: the noise's <c>MaxSlope</c> and <c>MaxCurvature</c> come from a hill-climb, and
    /// <c>J</c> and <c>B</c> from finite differences. It ran 5 to 14 times the largest deviation found near a sampled
    /// point, as the noise rarely reaches its worst slope and curvature together.
    /// </para>
    /// </remarks>
    public double LevelError(int level)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)level, (uint)NodeId.MaxLevel, nameof(level));
        return _errors[level];
    }

    /// <inheritdoc/>
    /// <remarks>The mean of a 3 by 3 grid over the Node: heights, the share under the sea, and albedo by that
    /// share.</remarks>
    public SurfaceEstimate Estimate(NodeId node) => RockyGround.Estimate(this, node, _sea.Level);

    /// <inheritdoc/>
    public void Build(NodeId node, SurfaceChunk chunk) => RockyGround.Build(this, Radius, node, chunk);

    /// <inheritdoc/>
    public SurfaceSample Sample(double3 direction) => RockyGround.Sample(this, Radius, direction);

    /// <inheritdoc/>
    /// <remarks>The sea at <see cref="TerrainRecipe.SeaLevel"/> everywhere, under dry land too.</remarks>
    public LiquidSample SampleLiquid(double3 direction) => _sea;

    /// <inheritdoc/>
    public HeightRange LiquidBounds(NodeId node) => new(_sea.Level, _sea.Level);

    /// <inheritdoc/>
    public void BuildLiquid(NodeId node, Span<LiquidSample> samples) => RockyGround.FillLiquid(_sea, samples);

    double IHeightField.Height(double3 direction) => _base + _continents.Sample(direction) + _detail.Sample(direction);

    double IHeightField.Height(double3 direction, double grid, out double3 gradient)
    {
        var height = _base + _continents.Sample(direction, out var continentGradient) + _detail.Sample(direction, out var detailGradient);
        gradient = continentGradient + detailGradient;
        return height;
    }

    private double BoundError(int level)
    {
        var half = RockyGround.TaylorFactor(level);
        const double Stretch = CubeSphere.FaceStretch * CubeSphere.FaceStretch;
        const double Bend = CubeSphere.FaceBend;
        var error = half * Math.Abs(Radius + _base) * Bend;
        error += OctaveErrors(_continents, half, Stretch, Bend) + OctaveErrors(_detail, half, Stretch, Bend);
        return error;
    }

    private static double OctaveErrors(Fbm layer, double half, double stretch, double bend)
    {
        var error = 0.0;
        for (var k = 0; k < layer.Octaves; k++)
        {
            var cells = layer.Frequency * (1L << k);
            var amplitude = layer.Amplitude / (1L << k);
            var curvature = (GradientNoise.MaxCurvature * cells * cells * stretch)
                + (GradientNoise.MaxSlope * cells * (bend + (2 * stretch)))
                + (GradientNoise.MaxValue * bend);
            error += Math.Min(half * amplitude * curvature, 2 * GradientNoise.MaxValue * amplitude);
        }

        return error;
    }
}
