using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Terrain;

/// <summary>Heights from a Body Map: its smooth ground, and noise for all that is finer than its cells.</summary>
/// <remarks>
/// <para>
/// A height is <c>map + strength · noise</c>. The noise starts at lattice cells of two map cells, where the Bake's stages
/// stop: the map's spline takes away about half of what lies there, so a later start would leave a smooth band, and stronger
/// noise a doubled one (<c>docs/research/coarse-ground.md</c>).
/// </para>
/// <para>
/// The strength is <see cref="StrengthPerStep"/> times how far a cell's height differs from its neighbours', so mountains
/// get rough ground and plains gentle ground. Cells on the other side of the sea's level don't count, or low land beside a
/// trench would be as rough as its slope. It is worked out for each cell and read through a <see cref="BodyField"/> of its own. Read from the map's own slope at each point it would
/// crease the ground along every cell's border, where a quadratic spline's change of slope jumps.
/// </para>
/// <para>
/// <b>Octaves have the same number, and so the same field, at every map size.</b> So hills finer than both maps' cells stay
/// where they are when a finer map takes over.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class MapGround : IHeightField
{
    /// <summary>The noise's first amplitude for each metre a cell differs from its neighbours. 2.3 to 3.0 continues ground
    /// that has the same falloff in the map (<c>docs/research/coarse-ground.md</c>).</summary>
    public const double StrengthPerStep = 2.5;

    /// <summary>The most the noise's first amplitude gets, in metres.</summary>
    public const double MaxStrength = 2_000;

    // The size whose first octave has number 0: the smallest map ground is made from.
    private const int LeastSize = 64;

    // Down to lattice cells of about 5 km, as far as Earth's land was measured, it gets steeper by the same factor with each
    // halving (docs/research/real-land.md). Finer octaves keep the slope, as other ground's do.
    private const double FinestBroadCell = 4_500;
    private const double BroadGain = 0.7;
    private const double FineGain = 0.5;

    // About as fine as a Surface's ground gets elsewhere, in metres.
    private const double FinestCell = 150;

    // BodyField's limits for any values, its slope and its change of slope, for a range of 1 in the cells around and the
    // length of a cell at a cube corner: 1.33 and 7.4 at worst (docs/plans/worlds-results-runtime.md, W2a).
    private const double FieldSlope = 1.5;
    private const double FieldBend = 10;
    private const double CornerCell = 1.257;

    private readonly double _radius;
    private readonly BodyField _map;
    private readonly BodyField _strength;
    private readonly Fbm _broad;
    private readonly Fbm _fine;
    private readonly double _mapReach;
    private readonly double[] _errors = new double[NodeId.MaxLevel + 1];

    /// <param name="recipe">The body.</param>
    /// <param name="map">One of its maps, of the whole body.</param>
    /// <exception cref="ArgumentException">The map isn't of a whole body, has fewer than 64 cells a face or no heights.</exception>
    public MapGround(in BodyRecipe recipe, BodyMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var size = map.Grid.Size;
        if (!map.Grid.IsWhole || size < LeastSize)
        {
            throw new ArgumentException($"Expected a map of a whole body with at least {LeastSize} cells along a face, not {map.Grid}.", nameof(map));
        }

        _radius = recipe.Radius;
        _map = new BodyField(map, HeightStage.Layer);

        // A map cell is a quarter of a great circle over the size, and the first lattice cell two of them.
        var first = 0;
        while (LeastSize << first < size)
        {
            first++;
        }

        var frequency = size / Math.PI;
        var octaves = 1;
        while (_radius / (frequency * (1L << octaves)) >= FinestCell)
        {
            octaves++;
        }

        var broad = 1;
        while (broad < octaves && _radius / (frequency * (1L << broad)) >= FinestBroadCell)
        {
            broad++;
        }

        var seed = recipe.Seed.Derive("ground");
        _broad = new Fbm(seed, broad, frequency, 1, 0, BroadGain, first);
        _fine = new Fbm(seed, octaves - broad, frequency * (1L << broad), _broad.OctaveAt(broad - 1).Amplitude * FineGain, 0, FineGain, first + broad);

        var strengths = Strengths(recipe, map.Grid, map.Layer<float>(HeightStage.Layer), _broad.Bound + _fine.Bound);
        _strength = new BodyField(new BodyMap(map.Grid, new BodyLayer<float>("strength", strengths)), "strength");
        var (lowest, highest) = Extremes(_map);
        var (_, strongest) = Extremes(_strength);
        var reach = strongest * (_broad.Bound + _fine.Bound);
        Relief = new HeightRange(lowest - reach, highest + reach);
        _mapReach = Math.Max(-lowest, highest);

        // Per radian, for the whole body: a level has one error.
        var perCell = size / CornerCell;
        var (mapStep, strengthStep) = (LargestStep(_map, size), LargestStep(_strength, size));
        var mapLimits = new Limits(highest - lowest, FieldSlope * mapStep * perCell, FieldBend * mapStep * perCell * perCell);
        var strengthLimits = new Limits(strongest, FieldSlope * strengthStep * perCell, FieldBend * strengthStep * perCell * perCell);
        for (var level = 0; level < _errors.Length; level++)
        {
            _errors[level] = BoundError(level, mapLimits, strengthLimits);
        }
    }

    /// <summary>Bounds on every height of the body.</summary>
    public HeightRange Relief { get; }

    /// <inheritdoc/>
    public double Height(double3 direction) =>
        _map.Sample(direction) + (_strength.Sample(direction) * (_broad.Sample(direction) + _fine.Sample(direction)));

    /// <inheritdoc/>
    public double Height(double3 direction, out double3 gradient)
    {
        var map = _map.Sample(direction, out var mapGradient);
        var strength = _strength.Sample(direction, out var strengthGradient);
        var noise = _broad.Sample(direction, out var broadGradient) + _fine.Sample(direction, out var fineGradient);
        gradient = mapGradient + (strengthGradient * noise) + ((broadGradient + fineGradient) * strength);
        return map + (strength * noise);
    }

    /// <summary>As <see cref="ISurface.Bounds"/>.</summary>
    public HeightRange Bounds(NodeId node)
    {
        var centre = RockyGround.Centre(node, out var reach);
        var (mapMin, mapMax) = _map.Range(node);
        var (weakest, strongest) = _strength.Range(node);
        var (broadMin, broadMax) = _broad.Range(centre, reach);
        var (fineMin, fineMax) = _fine.Range(centre, reach);
        var (low, high) = (broadMin + fineMin, broadMax + fineMax);
        return RockyGround.Padded(mapMin + (low * (low < 0 ? strongest : weakest)), mapMax + (high * (high > 0 ? strongest : weakest)));
    }

    /// <summary>As <see cref="ISurface.LevelError"/>.</summary>
    public double LevelError(int level)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)level, (uint)NodeId.MaxLevel, nameof(level));
        return _errors[level];
    }

    // How strong the noise is in each cell.
    private static float[] Strengths(in BodyRecipe recipe, BodyGrid grid, BodyLayer<float> heights, double noise)
    {
        var squares = new double[grid.Count];
        var highest = 0.0;
        for (var cell = 0; cell < squares.Length; cell++)
        {
            var height = (double)heights[cell];
            var sum = 0.0;
            for (var slot = 0; slot < 4; slot++)
            {
                // Past the coast only the way to the sea's level counts.
                var near = (double)heights[grid.Neighbour(cell, slot)];
                var step = (height >= 0 ? Math.Max(near, 0) : Math.Min(near, 0)) - height;
                sum += step * step;
            }

            squares[cell] = sum / 4;
            highest = Math.Max(highest, Math.Abs(height));
        }

        // Heights stay below half the radius, as a Surface needs, on a small body too.
        var most = Math.Min(MaxStrength, Math.Max(0, 0.9 * ((recipe.Radius / 2) - highest) / noise));

        // The Bake cuts heights down on small bodies, to 0.45 of the radius at most; so does this, or noise would outgrow them.
        most = Math.Min(most, 0.01 * recipe.Radius);
        var isAllSea = BodyNature.Of(recipe).OceanShare >= 1;
        var strengths = new float[squares.Length];
        for (var cell = 0; cell < strengths.Length; cell++)
        {
            // A crest and a valley's floor are level, but as rugged as the slopes beside them.
            var (sum, count) = (squares[cell], 1);
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (grid.Neighbour(cell, slot) is >= 0 and var near && heights[near] >= 0 == heights[cell] >= 0)
                {
                    sum += squares[near];
                    count++;
                }
            }

            var strength = Math.Min(most, StrengthPerStep * Math.Sqrt(sum / count));

            // A body without land gets none: reads weigh heights and strengths alike, so what holds in every cell holds
            // everywhere.
            strengths[cell] = (float)(isAllSea ? Math.Min(strength, 0.99 * Math.Max(0, -heights[cell]) / noise) : strength);
        }

        return strengths;
    }

    private static (double Min, double Max) Extremes(BodyField field)
    {
        var (min, max) = (double.PositiveInfinity, double.NegativeInfinity);
        for (var face = 0; face < 6; face++)
        {
            var (low, high) = field.Range(new NodeId(face, 0, 0, 0));
            (min, max) = (Math.Min(min, low), Math.Max(max, high));
        }

        return (min, max);
    }

    // The largest range of the cells that reads close together use: of four by four cells and all that is read around them.
    private static double LargestStep(BodyField field, int size)
    {
        var level = 0;
        while (4 << level < size)
        {
            level++;
        }

        var most = 0.0;
        for (var k = 0; k < 6 << (2 * level); k++)
        {
            var (face, y, x) = (k >> (2 * level), (k >> level) & ((1 << level) - 1), k & ((1 << level) - 1));
            var (low, high) = field.Range(new NodeId(face, level, x, y));
            most = Math.Max(most, high - low);
        }

        return most;
    }

    // Taylor's bound for what is drawn of (R + map + strength · noise) · d against the same on the ground, part by part, each
    // no more than the range of its values (TerrainSurface.LevelError has the reasoning). Per radian a part f has f, f' and
    // f''; along a line in face coordinates (f · d)'' is at most f'' J² + f' (B + 2 J²) + f B.
    private double BoundError(int level, in Limits map, in Limits strength)
    {
        var half = RockyGround.TaylorFactor(level);
        var sag = half * CubeSphere.FaceBend;
        var error = (sag * (_radius + _mapReach)) + Math.Min(half * OfDirection(map.Slope, map.Bend), map.Most);
        foreach (var layer in (ReadOnlySpan<Fbm>)[_broad, _fine])
        {
            for (var k = 0; k < layer.Octaves; k++)
            {
                var (cells, amplitude) = layer.OctaveAt(k);
                var (value, slope, bend) = (GradientNoise.MaxValue, GradientNoise.MaxSlope * cells, GradientNoise.MaxCurvature * cells * cells);
                var productSlope = (strength.Most * slope) + (strength.Slope * value);
                var productBend = (strength.Most * bend) + (2 * strength.Slope * slope) + (strength.Bend * value);
                error += amplitude * ((sag * strength.Most * value) + Math.Min(half * OfDirection(productSlope, productBend), 2 * strength.Most * value));
            }
        }

        return error;
    }

    private static double OfDirection(double slope, double bend)
    {
        const double Stretch = CubeSphere.FaceStretch * CubeSphere.FaceStretch;
        return (bend * Stretch) + (slope * (CubeSphere.FaceBend + (2 * Stretch)));
    }

    /// <summary>What bounds a function of direction: the range of its values, its slope and its change of slope.</summary>
    private readonly record struct Limits(double Most, double Slope, double Bend);
}
