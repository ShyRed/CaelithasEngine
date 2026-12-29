using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Which row of a body's <see cref="SurfaceClasses"/> covers a place on its ground (<see cref="ISurface.SampleClass"/>).</summary>
/// <remarks>
/// <para>
/// It asks the same table as <see cref="SurfaceClassStage"/>, with the place's own height and what only ground knows besides: how steep it
/// is, how far above a river, and whether steeper ground stands above. Climate and age of the ground come from
/// the coarse map, read smoothly, so classes change along lines and not along its cells.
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

    // The ground above the places a thread asked about last.
    [ThreadStatic]
    private static UphillGround? _uphill;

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

    // The slopes at which some row begins or ends, in degrees, ascending.
    private readonly double[] _edges;

    // The foot of steeper ground some rows ask for, as cosine and metres; whether any does; and the least slope one of those rows lies on.
    private readonly (double Cosine, double Reach)[] _belows;
    private readonly ulong _allBelow;
    private readonly double _leastBelow;

    // How far past a Node a Bake Region's ground is exact at least, in metres: a cell of it (BodyField.Reach). A rule that reads farther isn't known.
    private readonly double _exactPast;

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
        _edges = [.. _table.SelectMany(row => (double?[])[row.Slope.From, row.Slope.To]).OfType<double>().Distinct().Order()];
        _belows = [.. _table.Belows.Select(below => (DetMath.Cos(below.Steeper * (Math.PI / 180)), below.Reach))];
        _allBelow = (1UL << _belows.Length) - 1;
        _leastBelow = _belows.Length == 0 ? double.PositiveInfinity : _table.Where(row => row.Below is not null).Min(row => row.Slope.From ?? 0);

        _exactPast = UphillGround.LeastSide(recipe.Radius, BitOperations.Log2((uint)(map.Grid.Size * BakeRegions.Fineness)));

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
        var place = new SurfacePlace(
            Math.Max(BodyClimate.Least, _mean.Sample(direction) - (_lapse * Math.Max(0, height))),
            Math.Sqrt((cosine * cosine) + (sine * sine)),
            rain,
            height,
            _pressure,
            _young?.Sample(direction) ?? 0,
            IsInLake(direction, height, rain) ? SurfaceLiquid.Lake : sea.DepthAt(height) > 0 ? SurfaceLiquid.Sea : SurfaceLiquid.None,
            slope,
            level > sea.Level ? height - level : double.NaN,
            ConeAt(direction));
        var row = _table.At(place);
        if (_allBelow != 0 && _table.At(place, _allBelow) != row)
        {
            // Where a class covers half of the ground or more.
            var at = SpotNode.Of(direction, CubeSphere.ContactLevel(ground.Radius));
            var above = Above(ground);
            var holds = 0UL;
            for (var k = 0; k < _belows.Length; k++)
            {
                holds |= ShareBelow(above, ground.Radius, k, at) >= 0.5 ? 1UL << k : 0;
            }

            above.Release();
            row = _table.At(place, holds);
        }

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
        var level = _edges.Length > 0 ? DetMath.Cos(Math.Max(0, _edges[0] - Softness) * (Math.PI / 180)) : -2;
        var above = _allBelow != 0 ? Above(ground) : null;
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
                classes[at] = Look(place, slope, above, ground.Radius, chunk.Node, i, j);
            }
        }

        above?.Release();
    }

    // One class, or two where a slope decides and the point lies near its limit, or below steeper ground. More than two are rare, and there the
    // weakest are left out.
    [HotPath]
    private ushort Look(in Spot spot, double slope, UphillGround? above, double radius, NodeId node, int i, int j)
    {
        // The slopes the point stands for, all alike. Level ground stands for itself alone.
        var soft = Math.Min(Softness, Math.Min(slope, 90 - slope));
        var (from, to) = (slope - soft, slope + soft);
        var first = 0;
        while (first < _edges.Length && _edges[first] <= from)
        {
            first++;
        }

        var isBlended = first < _edges.Length && _edges[first] < to;
        var row = RowAt(spot, from);
        if (!isBlended && (to < _leastBelow || RowAt(spot, from, _allBelow) == row))
        {
            return SurfaceChunk.PackClasses(row, row, 0);
        }

        Span<double> weights = stackalloc double[SurfaceChunk.NoClass + 1];
        Span<double> shares = stackalloc double[_belows.Length];
        weights.Clear();
        var isShared = false;
        for (var edge = first; ; edge++)
        {
            // Level ground stands for one slope alone, and has its turn here all the same.
            var end = edge < _edges.Length ? Math.Min(_edges[edge], to) : to;
            var weight = isBlended ? (end - from) / (2 * soft) : 1;
            row = RowAt(spot, from);
            if (to < _leastBelow || RowAt(spot, from, _allBelow) == row)
            {
                weights[row] += weight;
            }
            else
            {
                if (!isShared)
                {
                    var at = SpotNode.Of(node, i, j, CubeSphere.ContactLevel(radius));
                    for (var k = 0; k < shares.Length; k++)
                    {
                        shares[k] = ShareBelow(above!, radius, k, at);
                    }

                    isShared = true;
                }

                // From none of the rules to all of them, as much of each step as the shares lie apart.
                for (var reached = 1.0; reached > 0;)
                {
                    var (next, holds) = (0.0, 0UL);
                    for (var k = 0; k < shares.Length; k++)
                    {
                        holds |= shares[k] >= reached ? 1UL << k : 0;
                        next = shares[k] < reached ? Math.Max(next, shares[k]) : next;
                    }

                    weights[RowAt(spot, from, holds)] += weight * (reached - next);
                    reached = next;
                }
            }

            from = end;
            if (from >= to)
            {
                break;
            }
        }

        return Strongest(weights);
    }

    // The two that show most, in the table's order.
    private static ushort Strongest(ReadOnlySpan<double> weights)
    {
        var (most, second) = (0, -1);
        for (var row = 1; row < weights.Length; row++)
        {
            if (weights[row] > weights[most])
            {
                (most, second) = (row, most);
            }
            else if (weights[row] > 0 && (second < 0 || weights[row] > weights[second]))
            {
                second = row;
            }
        }

        if (second < 0 || !(weights[second] > 0))
        {
            return SurfaceChunk.PackClasses(most, most, 0);
        }

        var (low, high) = (Math.Min(most, second), Math.Max(most, second));
        return SurfaceChunk.PackClasses(low, high, weights[high] / (weights[low] + weights[high]));
    }

    private static UphillGround Above(ISurface ground)
    {
        var above = _uphill ??= new UphillGround();
        above.Use(ground);
        return above;
    }

    // How much of the ground a rule covers, 0 to 1. Not known where points lie as far apart as it reaches, nor where it would read ground of another
    // Bake Region that may not be there yet: a body as small as that has it nowhere, so that no answer depends on which regions are made.
    private double ShareBelow(UphillGround above, double radius, int rule, in SpotNode at)
    {
        var (cosine, reach) = _belows[rule];
        return Math.PI / 2 * radius / ((1L << at.Node.Level) * UphillGround.Quads) < reach && UphillGround.Reads(radius, at.Node.Level, reach) <= _exactPast
            ? above.Share(at.Node, at.X, at.Y, cosine, reach, UphillGround.Rings(radius, at.Node.Level, reach), at.Steps)
            : 0;
    }

    private int RowAt(in Spot spot, double slope, ulong below = 0)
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
            spot.Cone), below);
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

    // Where a point lies in the Node whose grid says how near steeper ground is. Up close that is the Node things are placed by, so that what lies
    // there and what covers the ground agree. From farther off its grid takes the points that are drawn, or their number would grow with the Node.
    private readonly record struct SpotNode(NodeId Node, double X, double Y, int Steps)
    {
        private const int NodeLog = 6;

        public static SpotNode Of(double3 direction, int contact)
        {
            CubeSphere.FaceOf(direction, out var s, out var t);
            var (node, size) = (CubeSphere.NodeAt(direction, contact), 1L << contact);
            return new(node, Math.Clamp((s * size) - node.X, 0, 1), Math.Clamp((t * size) - node.Y, 0, 1), UphillGround.Steps);
        }

        public static SpotNode Of(NodeId node, int i, int j, int contact)
        {
            var level = Math.Min(contact, node.Level + 2);
            var log = node.Level + NodeLog - level;
            var (x, y) = (((long)node.X << NodeLog) + i, ((long)node.Y << NodeLog) + j);

            // A Node's last points are the first ones of the next, which may lie on another face.
            var (column, row) = ((x - (i == SurfaceChunk.Quads ? 1 : 0)) >> log, (y - (j == SurfaceChunk.Quads ? 1 : 0)) >> log);
            var across = (double)(1L << log);
            return new(new NodeId(node.Face, level, (int)column, (int)row), (x - (column << log)) / across, (y - (row << log)) / across, level == contact ? UphillGround.Steps : UphillGround.Quads);
        }
    }
}
