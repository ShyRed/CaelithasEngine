using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Terrain;

/// <summary>What a body's coarse map gives to all ground made from it, coarse and exact: the large form, how strong the noise
/// is in each place, the noise's octaves, and how far a drawn grid can lie off.</summary>
/// <remarks>
/// <para>
/// The noise starts at lattice cells of two map cells, where the Bake's stages stop: the map's spline takes away about half
/// of what lies there, so a later start would leave a smooth band, and stronger noise a doubled one
/// (<c>docs/research/coarse-ground.md</c>).
/// </para>
/// <para>
/// The strength is <see cref="StrengthPerStep"/> times how far a cell's height differs from its neighbours', so mountains
/// get rough ground and plains gentle ground. Cells on the other side of the sea's level don't count, or low land beside a
/// trench would be as rough as its slope. It is worked out for each cell and read through a <see cref="BodyField"/> of its
/// own. Read from the map's own slope at each point it would crease the ground along every cell's border, where a quadratic
/// spline's change of slope jumps.
/// </para>
/// <para>
/// <b>Octaves have the same number, and so the same field, at every map size.</b> So hills finer than both maps' cells
/// stay where they are when a finer map takes over.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class MapShape
{
    /// <summary>The noise's first amplitude for each metre a cell differs from its neighbours. 2.3 to 3.0 continues ground
    /// that has the same falloff in the map (<c>docs/research/coarse-ground.md</c>).</summary>
    public const double StrengthPerStep = 2.5;

    /// <summary>The most the noise's first amplitude gets, in metres.</summary>
    public const double MaxStrength = 2_000;

    /// <summary>Inland no more than this for each metre the cell stands above the sea's level: all ground below it is drawn as
    /// sea, and valley floors beside high ground would be full of ponds. At the sea nothing holds it back, or coasts would lose
    /// their inlets and islets. A hollow inland that lies under the sea's level isn't the sea: beside one low land would dip under it, and a river that crosses
    /// such a dip would stand on a dam.</summary>
    public const double StrengthPerHeight = 0.7;

    // The share of the noise that ground on a volcano which still grows lacks.
    private const float Smooth = 0.6f;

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

    private readonly Seed _seed;
    private readonly double _frequency;
    private readonly double[] _amplitudes;
    private readonly int _first;
    private readonly int _broad;
    private readonly double _radius;
    private readonly double _mapReach;
    private readonly Limits _mapLimits;
    private readonly Limits _strengthLimits;

    // Where worn ranges and young lava lie, 0 to 1, which keep their own shape; null for none.
    private readonly BodyField? _own;

    /// <param name="recipe">The body.</param>
    /// <param name="map">One of its maps, of the whole body.</param>
    /// <exception cref="ArgumentException">The map isn't of a whole body, has fewer than 64 cells a face or no heights.</exception>
    public MapShape(in BodyRecipe recipe, BodyMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        var size = map.Grid.Size;
        if (!map.Grid.IsWhole || size < LeastSize)
        {
            throw new ArgumentException($"Expected a map of a whole body with at least {LeastSize} cells along a face, not {map.Grid}.", nameof(map));
        }

        _radius = recipe.Radius;
        FineSide = Math.PI / 2 / (size * BakeRegions.Fineness);
        Steep = SteepGround.Of(recipe, map);
        var heights = Steep is null ? map.Layer<float>(HeightStage.Layer) : new BodyLayer<float>(HeightStage.Layer, Steep.Without(map.Layer<float>(HeightStage.Layer)));
        Map = Steep is null ? new BodyField(map, HeightStage.Layer) : new BodyField(new BodyMap(map.Grid, heights), HeightStage.Layer);

        Islands = IslandGround.Of(recipe, map, Map);
        Craters = CraterGround.Of(recipe);

        // A map cell is a quarter of a great circle over the size, and the first lattice cell two of them.
        while (LeastSize << _first < size)
        {
            _first++;
        }

        _frequency = size / Math.PI;
        var octaves = 1;
        while (_radius / (_frequency * (1L << octaves)) >= FinestCell)
        {
            octaves++;
        }

        _broad = 1;
        while (_broad < octaves && _radius / (_frequency * (1L << _broad)) >= FinestBroadCell)
        {
            _broad++;
        }

        _seed = recipe.Seed.Derive("ground");
        _amplitudes = new double[octaves];
        for (var k = 0; k < octaves; k++)
        {
            _amplitudes[k] = k == 0 ? 1 : _amplitudes[k - 1] * (k < _broad ? BroadGain : FineGain);
        }

        var (broad, fine) = Noise(0, octaves);
        var bound = broad.Bound + fine.Bound;
        var strengths = Strengths(recipe, map, heights, bound);
        if (map.Find<byte>(Volcanoes.Young) is { } young)
        {
            // Lava that has just run is smooth, however steep it lies.
            for (var cell = 0; cell < strengths.Length; cell++)
            {
                strengths[cell] *= 1 - (Smooth * (young[cell] / 255f));
            }
        }

        Islands?.Strengthen(strengths);
        Strength = new BodyField(new BodyMap(map.Grid, new BodyLayer<float>("strength", strengths)), "strength");
        Young = LandformParameters.AmountsOf(new BodyInput(recipe)).YoungRanges!.Value;
        var (core, lava) = (map.Find<byte>(OldRanges.Core), map.Find<byte>(Volcanoes.Young));
        if (Young > 0 && (core is not null || lava is not null))
        {
            var own = new float[strengths.Length];
            for (var cell = 0; cell < own.Length; cell++)
            {
                own[cell] = Math.Max((core?[cell] ?? 0) / (float)OldRanges.Hardest, (lava?[cell] ?? 0) / 255f);
            }

            _own = new BodyField(new BodyMap(map.Grid, new BodyLayer<float>("own", own)), "own");
        }

        var (lowest, highest) = Extremes(Map);
        var (_, strongest) = Extremes(Strength);
        var reach = strongest * bound;
        var steep = Steep is null ? default : Steep.All;
        var small = RiverField.SizeOf(_radius, size * BakeRegions.Fineness);
        var walls = small * YoungRanges.Highest(Young, ValleyShape.Hills(strongest / small));
        var islands = Islands is null ? default : Islands.All;
        var craters = Craters is null ? default : Craters.All;
        Relief = new HeightRange(Math.Min(lowest, islands.Min) - reach + steep.Min + craters.Min, Math.Max(highest, islands.Max) + reach + steep.Max + craters.Max + walls);
        _mapReach = Math.Max(-lowest, highest) + steep.Max + craters.Max - craters.Min;

        // Per radian, for the whole body: a level has one error.
        var perCell = size / CornerCell;
        var (mapStep, strengthStep) = (LargestStep(Map, size), LargestStep(Strength, size));
        _mapLimits = new Limits(highest - lowest, FieldSlope * mapStep * perCell, FieldBend * mapStep * perCell * perCell);
        _strengthLimits = new Limits(strongest, FieldSlope * strengthStep * perCell, FieldBend * strengthStep * perCell * perCell);
    }

    /// <summary>The side of a region's fine cell, as a chord.</summary>
    public double FineSide { get; }

    /// <summary>The body's radius, in metres.</summary>
    public double Radius => _radius;

    /// <summary>The coarse map's own smooth ground, without <see cref="Steep"/>.</summary>
    public BodyField Map { get; }

    /// <summary>The steep volcanoes that stand on it; null for none.</summary>
    public SteepGround? Steep { get; }

    /// <summary>The islands in its seas; null for none.</summary>
    public IslandGround? Islands { get; }

    /// <summary>The craters in it; null for none.</summary>
    public CraterGround? Craters { get; }

    /// <summary>The noise's amplitude in each place, in metres, before <see cref="Steep"/> and <see cref="Islands"/> weaken it (<see cref="StrengthAt"/>).</summary>
    public BodyField Strength { get; }

    /// <summary>The noise's amplitude at a place, in metres: less on a steep volcano, down to a tenth, and in an archipelago only the islands' own.</summary>
    /// <param name="direction">A unit direction.</param>
    /// <param name="grid">Between the points of the grid it is for, as a chord; 0 for the ground itself.</param>
    /// <param name="rise">What the volcano, the islands or craters add there, which belongs to the smooth ground; 0 beside them.</param>
    [HotPath]
    public double StrengthAt(double3 direction, double grid, out double rise)
    {
        var strength = Strength.Sample(direction);
        rise = 0;
        if (Steep is not null)
        {
            rise = Steep.Rise(direction, grid, out var kept);
            strength *= kept;
        }

        if (Islands is not null)
        {
            rise += Islands.Rise(direction, strength, out var kept);
            strength *= kept;
        }

        if (Craters is not null)
        {
            rise += Craters.Rise(direction, grid, out _);
        }

        return strength;
    }

    /// <summary>How much of <see cref="YoungRanges"/> the body has; 0 for none.</summary>
    public double Young { get; }

    /// <summary>How much of them there is at a place: none in worn ranges, on young lava and on the flanks of steep volcanoes, which have a shape of their own.</summary>
    [HotPath]
    public YoungRanges.Here YoungAt(double3 direction)
    {
        if (Young == 0)
        {
            return default;
        }

        var share = _own is null ? 1 : Math.Clamp(1 - _own.Sample(direction), 0, 1);

        // A steep one keeps a tenth of the noise.
        return new YoungRanges.Here(Young, Steep is null ? share : share * Math.Clamp((Steep.Kept(direction) - 0.1) / 0.9, 0, 1));
    }

    /// <summary>The largest of <see cref="Strength"/>.</summary>
    public double Strongest => _strengthLimits.Most;

    /// <summary>Bounds on every height of the body.</summary>
    public HeightRange Relief { get; }

    /// <summary>Some of the noise's octaves, for an amplitude of 1, as the two sums it is made of.</summary>
    /// <param name="from">The first, 0 for the coarsest.</param>
    /// <param name="to">The one after the last; those there aren't are left out.</param>
    public (Fbm Broad, Fbm Fine) Noise(int from, int to)
    {
        to = Math.Min(to, _amplitudes.Length);
        return (Sum(from, Math.Min(to, _broad), BroadGain), Sum(Math.Max(from, _broad), to, FineGain));

        Fbm Sum(int first, int end, double gain) => first < end
            ? new Fbm(_seed, end - first, _frequency * (1L << first), _amplitudes[first], 0, gain, _first + first)
            : new Fbm(_seed, 0, 1, 1);
    }

    /// <summary><see cref="ISurface.LevelError"/> for every level.</summary>
    /// <param name="octaves">Of how many of the noise's octaves: what comes in place of the others has its own.</param>
    public double[] LevelErrors(int octaves = int.MaxValue)
    {
        var (broad, fine) = Noise(0, _amplitudes.Length);
        var errors = new double[NodeId.MaxLevel + 1];
        for (var level = 0; level < errors.Length; level++)
        {
            errors[level] = BoundError(level, broad, fine, octaves);
            if (Craters is not null)
            {
                // Where hills are missed most is seldom where craters are.
                var craters = Craters.ErrorOn(level);
                errors[level] = Math.Sqrt((errors[level] * errors[level]) + (craters * craters));
            }
        }

        return errors;
    }

    /// <summary>The same for this ground with a change on top, held in cells of its own.</summary>
    /// <param name="size">Cells along a face of the change's map.</param>
    /// <param name="near">The most its cells differ where a read uses them together.</param>
    /// <param name="most">The most it is, up or down.</param>
    /// <param name="octaves">Of how many of the noise's octaves.</param>
    public double[] LevelErrors(int size, double near, double most, int octaves = int.MaxValue)
    {
        var errors = LevelErrors(octaves);
        var perCell = size / CornerCell;
        var bend = OfDirection(FieldSlope * near * perCell, FieldBend * near * perCell * perCell);
        for (var level = 0; level < errors.Length; level++)
        {
            var half = RockyGround.TaylorFactor(level);
            errors[level] += (half * CubeSphere.FaceBend * most) + Math.Min(half * bend, 2 * most);
        }

        return errors;
    }

    // How strong the noise is in each cell.
    private static float[] Strengths(in BodyRecipe recipe, BodyMap map, BodyLayer<float> heights, double noise)
    {
        var grid = map.Grid;

        // Where water ends on ground under the sea's level, but for a dry basin's floor. A map without its drainage calls all such ground sea. One whose
        // lakes can't be read has ground all the same.
        var downstream = map.Layers.FirstOrDefault(layer => layer.Name == DrainageStage.Downstream) as BodyLayer<byte>;
        var lake = map.Layers.FirstOrDefault(layer => layer.Name == DrainageStage.Lake) as BodyLayer<int>;
        bool IsSea(int cell) => heights[cell] < 0 && (downstream is null || (downstream[cell] == DrainageStage.Ends && !(lake?[cell] >= 0)));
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
            var (sum, count, isAtTheSea) = (squares[cell], 1, false);
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (grid.Neighbour(cell, slot) is not (>= 0 and var near))
                {
                    continue;
                }

                if (heights[near] >= 0 == heights[cell] >= 0)
                {
                    sum += squares[near];
                    count++;
                }
                else
                {
                    isAtTheSea |= IsSea(near);
                }
            }

            var strength = Math.Min(most, StrengthPerStep * Math.Sqrt(sum / count));

            // A body without land gets none: reads weigh heights and strengths alike, so what holds in every cell holds
            // everywhere.
            strengths[cell] = (float)(isAllSea ? Math.Min(strength, 0.95 * Math.Max(0, -heights[cell]) / noise)
                : heights[cell] >= 0 && !isAtTheSea ? Math.Min(strength, StrengthPerHeight * heights[cell])
                : strength);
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
    private double BoundError(int level, Fbm broad, Fbm fine, int octaves)
    {
        var half = RockyGround.TaylorFactor(level);
        var sag = half * CubeSphere.FaceBend;
        var error = (sag * (_radius + _mapReach)) + Math.Min(half * OfDirection(_mapLimits.Slope, _mapLimits.Bend), _mapLimits.Most);
        for (var k = 0; k < Math.Min(octaves, _amplitudes.Length); k++)
        {
            var (cells, amplitude) = k < broad.Octaves ? broad.OctaveAt(k) : fine.OctaveAt(k - broad.Octaves);
            var (value, slope, bend) = (GradientNoise.MaxValue, GradientNoise.MaxSlope * cells, GradientNoise.MaxCurvature * cells * cells);
            var productSlope = (_strengthLimits.Most * slope) + (_strengthLimits.Slope * value);
            var productBend = (_strengthLimits.Most * bend) + (2 * _strengthLimits.Slope * slope) + (_strengthLimits.Bend * value);
            error += amplitude * ((sag * _strengthLimits.Most * value) + Math.Min(half * OfDirection(productSlope, productBend), 2 * _strengthLimits.Most * value));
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
