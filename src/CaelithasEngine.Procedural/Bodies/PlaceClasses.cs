using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Which row of a body's <see cref="SurfaceClasses"/> covers a place on its ground (<see cref="ISurface.SampleClass"/>).</summary>
/// <remarks>
/// <para>
/// It asks the same table as <see cref="SurfaceClassStage"/>, with the place's own height and what only ground knows besides: how steep it
/// is, and how far above a river. Climate and age of the ground come from the coarse map, read smoothly, so classes change along lines and
/// not along its cells.
/// </para>
/// <para>
/// A lake covers what lies below its level within its own coarse cells, as for the rivers (<see cref="HeldWaters"/>).
/// </para>
/// <para>Immutable, allocates nothing on a read, and any thread may ask.</para>
/// </remarks>
[Deterministic]
internal sealed class PlaceClasses
{
    // Degrees to both sides of a row's slope over which its look blends into the next one's, as the terrain's rules by slope do.
    private const double Softness = 5;

    // Lines of a Node on which the Climate is read, less one, and the quads between two.
    private const int Lines = 8;
    private const int Apart = SurfaceChunk.Quads / Lines;

    // Metres between two points from which on one alone doesn't say how steep a wall is.
    private const double FarApart = 60;

    // One Node's river levels, once a thread that builds any.
    [ThreadStatic]
    private static LiquidSample[]? _levelsRoom;

    private readonly SurfaceClasses _table;
    private readonly BodyGrid _grid;
    private readonly BodyField _mean;
    private readonly BodyField _cosine;
    private readonly BodyField _sine;
    private readonly BodyField _rain;
    private readonly BodyField? _young;
    private readonly BodyLayer<int> _lake;

    // How high each lake stands, by its number, which is its first cell.
    private readonly Dictionary<int, float> _levels = [];
    private readonly double _lapse;
    private readonly double _pressure;
    private readonly SteepGround? _steep;

    // The slopes at which some row begins or ends, in degrees, each with how far to both sides its look blends.
    private readonly (double At, double Soft)[] _edges;

    // So many metres over a river some row asks for at most; and whether any asks for volcanoes.
    private readonly double _highestOverWater;
    private readonly bool _asksForCones;

    private PlaceClasses(in BodyRecipe recipe, BodyMap map, SteepGround? steep)
    {
        var nature = BodyNature.Of(recipe);
        (_table, _grid, _lapse, _pressure) = (recipe.SurfaceClasses, map.Grid, nature.Lapse, nature.Pressure);
        (_mean, _cosine, _sine, _rain) = (Read(map, ClimateStage.Temperature), Read(map, ClimateStage.Cosine), Read(map, ClimateStage.Sine), Read(map, RainStage.Rain));
        if (map.Find<byte>(Volcanoes.Young) is { } young)
        {
            var share = new float[map.Grid.Count];
            for (var cell = 0; cell < share.Length; cell++)
            {
                share[cell] = young[cell] / 255f;
            }

            _young = Read(new BodyMap(map.Grid, [new BodyLayer<float>(Volcanoes.Young, share)]), Volcanoes.Young);
        }

        _steep = steep;
        _asksForCones = steep is not null && _table.Any(row => row.Cone is not (null, null));
        _highestOverWater = _table.Any(row => row.OverWater is not (null, null)) ? _table.Max(row => Math.Max(row.OverWater.From ?? 0, row.OverWater.To ?? 0)) : double.NegativeInfinity;
        double[] slopes = [.. _table.SelectMany(row => (double?[])[row.Slope.From, row.Slope.To]).OfType<double>().Distinct().Order()];
        _edges = new (double, double)[slopes.Length];
        for (var k = 0; k < slopes.Length; k++)
        {
            // Not past the middle to the next one, so that a point blends over one edge at a time, nor past level or upright ground.
            var below = k > 0 ? (slopes[k] - slopes[k - 1]) / 2 : slopes[k];
            var above = k < slopes.Length - 1 ? (slopes[k + 1] - slopes[k]) / 2 : 90 - slopes[k];
            _edges[k] = (slopes[k], Math.Max(0, Math.Min(Softness, Math.Min(below, above))));
        }

        _lake = map.Layer<int>(DrainageStage.Lake);
        foreach (var lake in Lake.Of(map))
        {
            _levels.Add(lake.Id, lake.Level);
        }
    }

    /// <summary>The rows.</summary>
    public SurfaceClasses Table => _table;

    /// <summary>What it keeps in memory beside the map's own layers.</summary>
    public long Bytes => (_young is null ? 0 : _grid.Count * (long)sizeof(float)) + (_levels.Count * 6L * sizeof(int));

    /// <summary>The classes of a body's places; null where it has none: with an empty table, or on a map without a Climate.</summary>
    /// <param name="recipe">The body.</param>
    /// <param name="map">Its map.</param>
    /// <param name="steep">Its steep volcanoes; null for none.</param>
    /// <param name="failure">Why the map's layers can't be read, as a game's own stage may leave them; null where they can. Ground
    /// without classes is better than no ground, so the caller goes on, and says so where it can.</param>
    public static PlaceClasses? Of(in BodyRecipe recipe, BodyMap map, SteepGround? steep, out Exception? failure)
    {
        failure = null;
        try
        {
            return recipe.SurfaceClasses.Count > 0 && map.Find<float>(ClimateStage.Temperature) is not null && map.Find<float>(RainStage.Rain) is not null && map.Find<int>(DrainageStage.Lake) is not null
                ? new PlaceClasses(recipe, map, steep)
                : null;
        }
        catch (Exception unreadable) when (unreadable is not OutOfMemoryException)
        {
            failure = unreadable;
            return null;
        }
    }

    /// <summary>The class at a direction of some ground of this body; null where no row fits.</summary>
    /// <param name="ground">The ground.</param>
    /// <param name="sea">The body's sea.</param>
    /// <param name="direction">A unit direction.</param>
    [HotPath]
    public SurfaceClass? At(ISurface ground, in LiquidSample sea, double3 direction)
    {
        var (sample, level) = (ground.Sample(direction), ground.SampleLiquid(direction).Level);
        var height = sample.Height;
        var up = double3.Dot(sample.Normal, direction);
        var slope = up > 0 ? DetMath.Asin(Math.Sqrt(Math.Max(0, 1 - (up * up)))) * (180 / Math.PI) : 90;
        var (cosine, sine, rain) = (_cosine.Sample(direction), _sine.Sample(direction), _rain.Sample(direction));
        var row = _table.At(new SurfacePlace(
            Math.Max(BodyClimate.Least, _mean.Sample(direction) - (_lapse * Math.Max(0, height))),
            Math.Sqrt((cosine * cosine) + (sine * sine)),
            rain,
            height,
            _pressure,
            _young?.Sample(direction) ?? 0,
            IsInLake(direction, height, rain) ? SurfaceLiquid.Lake : sea.DepthAt(height) > 0 ? SurfaceLiquid.Sea : SurfaceLiquid.None,
            slope,
            level > sea.Level ? height - level : double.NaN,
            ConeAt(direction)));
        return row < 0 ? null : _table[row];
    }

    /// <summary>What covers each point of a Node, for its look (<see cref="ISurface.BuildClasses"/>).</summary>
    /// <param name="ground">The ground the Node is built from.</param>
    /// <param name="sea">The body's sea.</param>
    /// <param name="chunk">The built Node, with its liquid.</param>
    /// <param name="classes">Takes them.</param>
    [HotPath]
    public void Build(ISurface ground, in LiquidSample sea, SurfaceChunk chunk, Span<ushort> classes)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        if (classes.Length < SurfaceChunk.TileLength)
        {
            throw new ArgumentException($"A Node has {SurfaceChunk.TileLength} samples, but the buffer holds {classes.Length}. Make it SurfaceChunk.TileLength long.", nameof(classes));
        }

        ReadOnlySpan<double3> points = chunk.Points;
        ReadOnlySpan<float> heights = chunk.Heights;
        ReadOnlySpan<uint> normals = chunk.Normals;

        // The Climate changes over tens of kilometres, so within a small Node it is read at few points and blended. Its lines run through the
        // Node's edges, so both sides of one blend the same numbers.
        Span<Climate> climate = stackalloc Climate[(Lines + 1) * (Lines + 1)];
        var isSmall = _grid.Size < (1L << chunk.Node.Level) * (Lines / 2);
        for (var k = 0; k < climate.Length && isSmall; k++)
        {
            climate[k] = ClimateAt(SphereWays.Unit(points[SurfaceChunk.IndexOf(k % (Lines + 1) * Apart, k / (Lines + 1) * Apart)]));
        }

        var levels = LevelsOf(ground, sea, chunk);

        // Where points stand far apart the slope between two of them comes and goes along a wall, so it is read over its neighbours too. By the
        // level alone, as Nodes side by side differ in size.
        var isWide = Math.PI / 2 * ground.Radius / ((1L << chunk.Node.Level) * SurfaceChunk.Quads) > FarApart;
        var level = _edges.Length > 0 ? DetMath.Cos((_edges[0].At - _edges[0].Soft) * (Math.PI / 180)) : -2;
        for (var j = 0; j < SurfaceChunk.Samples; j++)
        {
            for (var i = 0; i < SurfaceChunk.Samples; i++)
            {
                var at = SurfaceChunk.IndexOf(i, j);
                var (up, height) = (SphereWays.Unit(points[at]), (double)heights[at]);
                var here = isSmall ? Blend(climate, i, j) : ClimateAt(up);
                var normal = SurfaceChunk.DecodeNormal(normals[at]);
                if (isWide)
                {
                    normal = SphereWays.Unit((normal * 2) + SurfaceChunk.DecodeNormal(normals[at - 1]) + SurfaceChunk.DecodeNormal(normals[at + 1])
                        + SurfaceChunk.DecodeNormal(normals[at - SurfaceChunk.Stride]) + SurfaceChunk.DecodeNormal(normals[at + SurfaceChunk.Stride]));
                }

                // Ground more level than any row asks about is as good as level.
                var cosine = double3.Dot(normal, up);
                var slope = cosine >= level ? 0 : cosine > 0 ? DetMath.Asin(Math.Sqrt(Math.Max(0, 1 - (cosine * cosine)))) * (180 / Math.PI) : 90;
                var water = levels.IsEmpty ? double.NegativeInfinity : levels[at].Level;
                var place = new Spot(
                    here,
                    height,
                    IsInLake(up, height, here.Rain) ? SurfaceLiquid.Lake : sea.DepthAt(height) > 0 ? SurfaceLiquid.Sea : SurfaceLiquid.None,
                    water > sea.Level ? height - water : double.NaN,
                    _asksForCones ? ConeAt(up) : 0);
                classes[at] = Look(place, slope);
            }
        }
    }

    // One class, or two where a slope decides and the point lies near its limit.
    private ushort Look(in Spot spot, double slope)
    {
        foreach (var (at, soft) in _edges)
        {
            if (Math.Abs(slope - at) < soft)
            {
                var (below, above) = (RowAt(spot, Math.BitDecrement(at)), RowAt(spot, at));
                return SurfaceChunk.PackClasses(below, above, below == above ? 0 : (slope - at + soft) / (2 * soft));
            }
        }

        var row = RowAt(spot, slope);
        return SurfaceChunk.PackClasses(row, row, 0);
    }

    private int RowAt(in Spot spot, double slope)
    {
        var row = _table.At(new SurfacePlace(
            Math.Max(BodyClimate.Least, spot.Climate.Mean - (_lapse * Math.Max(0, spot.Height))),
            Math.Sqrt((spot.Climate.Cosine * spot.Climate.Cosine) + (spot.Climate.Sine * spot.Climate.Sine)),
            spot.Climate.Rain,
            spot.Height,
            _pressure,
            spot.Climate.Young,
            spot.Liquid,
            slope,
            spot.OverWater,
            spot.Cone));
        return row < 0 ? SurfaceChunk.NoClass : row;
    }

    // The levels of a river near the Node's ground; empty where none is.
    private ReadOnlySpan<LiquidSample> LevelsOf(ISurface ground, in LiquidSample sea, SurfaceChunk chunk)
    {
        var highest = ground.LiquidBounds(chunk.Node).Max;
        if (!(highest > sea.Level && highest + _highestOverWater > ground.Bounds(chunk.Node).Min))
        {
            return [];
        }

        var levels = _levelsRoom ??= new LiquidSample[SurfaceChunk.TileLength];
        ground.BuildLiquid(chunk.Node, levels);
        return levels;
    }

    private Climate ClimateAt(double3 direction) =>
        new(_mean.Sample(direction), _cosine.Sample(direction), _sine.Sample(direction), _rain.Sample(direction), _young?.Sample(direction) ?? 0);

    private static Climate Blend(ReadOnlySpan<Climate> climate, int i, int j)
    {
        var (a, b) = (Math.Min(i / Apart, Lines - 1), Math.Min(j / Apart, Lines - 1));
        var (x, y) = ((i - (a * Apart)) / (double)Apart, (j - (b * Apart)) / (double)Apart);
        var at = (b * (Lines + 1)) + a;
        return Climate.Lerp(Climate.Lerp(climate[at], climate[at + 1], x), Climate.Lerp(climate[at + Lines + 1], climate[at + Lines + 2], x), y);
    }

    // On the upper flank a tenth of the land's own detail stays, which counts as all of the cone.
    private double ConeAt(double3 direction) => _steep is null ? 0 : (1 - _steep.Kept(direction)) / 0.9;

    private bool IsInLake(double3 direction, double height, double rain) =>
        _lake[_grid.CellAt(direction)] is >= 0 and var lake && height < _levels[lake] && rain > 0;

    private static BodyField Read(BodyMap map, string layer) => new(map, layer, unfinished: false, isForSamples: true);

    private readonly record struct Climate(double Mean, double Cosine, double Sine, double Rain, double Young)
    {
        public static Climate Lerp(in Climate a, in Climate b, double t) => new(
            a.Mean + ((b.Mean - a.Mean) * t), a.Cosine + ((b.Cosine - a.Cosine) * t), a.Sine + ((b.Sine - a.Sine) * t), a.Rain + ((b.Rain - a.Rain) * t), a.Young + ((b.Young - a.Young) * t));
    }

    private readonly record struct Spot(Climate Climate, double Height, SurfaceLiquid Liquid, double OverWater, double Cone);
}
