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
/// A lake is where its water stands, not all of the hollow it could fill: that ends with the map's cells, some 40 km wide.
/// </para>
/// <para>Immutable, allocates nothing on a read, and any thread may ask.</para>
/// </remarks>
[Deterministic]
internal sealed class PlaceClasses
{
    // Of the edges' noise, which goes from -1 to 1: over so much to both sides of a place two rows that fade are mixed.
    private const double Fading = 0.5;

    // The most kinds of ground that one such window is looked through for.
    private const int MostKinds = 4;

    // Degrees to both sides of a row's slope over which its look blends into the next one's, as the terrain's rules by slope do.
    private const double Softness = 5;

    // By how much of itself the edges' noise moves a distance from a river: its bank is wide here and narrow there, as beside real ones.
    private const double RaggedBank = 0.5;

    // How far the same moves borders on a lake's bed. Not its edge, as there the floor begins: past it a lake that is full would get a strip of what lies on
    // dry ones.
    private const double RaggedBed = 0.02;

    // Two weights that differ by less are the same.
    private const double Alike = 1e-9;

    // As far from a river's water, in its widths, as a place with no bank lies: a number, as differences are taken of it.
    private const double NoBank = 1e9;

    // Degrees from which on ground that rises out of the sea is a wall. No beach is as steep, nor most of any other coast.
    private const double Wall = 30;

    // And a cliff, from whose edge a look hangs farther down than a bare rim on top is wide, where it ends half the way between two points.
    private const double CliffCosine = 0.7071;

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

    // And the mean of the ground around them, one for each reach that some table asked for.
    [ThreadStatic]
    private static List<HollowGround>? _around;

    // By how much of a hollow's depth the edges' noise moves its border.
    private const double RaggedHollow = 0.6;

    // So many metres of ground its border takes at least. By the depth alone it would be a sharp, smooth line where the ground slopes.
    private const double HollowEdge = 35;

    // And by so much each point's place in it is moved by chance. A share is kept in 16 steps, few of which show as a mix, and they ran beside each other like the
    // lines of a map.
    private const double Scattered = 0.3;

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

    // The ground nearby that some rows ask for, as the cosine of its slope, or NaN for the sea's, and metres; and a bit for each.
    private readonly (double Cosine, double Reach)[] _rules;
    private readonly ulong _allRules;

    // Which of them ask for a hollow, as a bit for each, and what they ask; null for the others.
    private readonly ulong _hollowRules;
    private readonly SurfaceHollow?[] _hollows;

    // The same for patches; and both, whose share comes of a number that is worked out for each point beforehand.
    private readonly ulong _patchRules;
    private readonly PatchGround?[] _patches;
    private readonly ulong _deepRules;

    // The level of each one's grid, and that of the Nodes things are placed by: found by going through the levels, which is too much for every point.
    private readonly int[] _hollowLevels;
    private readonly int _contact;

    // A bit for each row.
    private readonly ulong _allRows;

    // A bit for each row that fades into others that do.
    private readonly ulong _fading;

    // The noise by which borders run, null for straight ones.
    private readonly RaggedEdge? _ragged;

    // How far past a Node a Bake Region's ground is exact at least, in metres: a cell of it (BodyField.Reach). A rule that reads farther isn't known.
    private readonly double _exactPast;

    // So many metres over a river some row asks for at most; and whether any asks for volcanoes.
    private readonly double _highestOverWater;
    private readonly bool _asksForCones;
    private readonly bool _asksForBeds;

    // Whether its water may be under ice, which only the liquid itself says.
    private readonly bool _hasIce;

    // The rows that are for it, but for what lies on it only in places: more than one where the ice of the sea and of lakes differ.
    private readonly int[] _iceRows = [];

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
        _fading = Enumerable.Range(0, _table.Count).Where(row => _table[row].Fades).Aggregate(0UL, (bits, row) => bits | (1UL << row));
        _edges = [.. _table.SelectMany(row => (double?[])[row.Slope.From, row.Slope.To]).OfType<double>().Distinct().Order()];
        _hasIce = recipe.Ice.Growth > 0;
        if (_hasIce)
        {
            _iceRows = [.. Enumerable.Range(0, _table.Count).Where(row => _table[row].Liquid == SurfaceLiquid.Ice && _table.RulesOf(new SurfaceRows(1UL << row, 0)) == 0)];
        }

        _asksForBeds = _table.Any(row => row.LakeBed is not (null, null));

        // A bed is known by its liquid's level, which on its floor lies under the ground by half a metre and what that is uneven. So levels are also read where
        // none comes that near to the ground; and as far up as a lake shapes land where a row asks for what lies outside the edge.
        var overBed = _table.Any(row => row.LakeBed is not (null, null) and not (>= 0, _)) ? LakeField.ReachOf(1).Over : 1;
        _highestOverWater = _asksForBeds ? Math.Max(_highestOverWater, overBed) : _highestOverWater;
        _rules = [.. _table.Rules.Select(rule => (rule.Steeper is { } steeper ? DetMath.Cos(steeper * (Math.PI / 180)) : double.NaN, rule.Reach))];
        _allRules = _rules.Length == 64 ? ulong.MaxValue : (1UL << _rules.Length) - 1;
        _hollows = [.. _table.Rules.Select(rule => rule.Hollow)];
        _hollowLevels = new int[_hollows.Length];
        _contact = CubeSphere.ContactLevel(recipe.Radius);
        for (var k = 0; k < _hollows.Length; k++)
        {
            if (_hollows[k] is { } hollow)
            {
                (_hollowRules, _hollowLevels[k]) = (_hollowRules | (1UL << k), HollowGround.LevelOf(recipe.Radius, hollow.Reach));
            }
        }

        _patches = new PatchGround?[_rules.Length];
        for (var k = 0; k < _patches.Length; k++)
        {
            if (_table.Rules[k].Patches is { } patches)
            {
                (_patchRules, _patches[k]) = (_patchRules | (1UL << k), new PatchGround(patches, recipe.Seed, recipe.Radius));
            }
        }

        _deepRules = _hollowRules | _patchRules;

        _allRows = (1UL << _table.Count) - 1;
        _ragged = new RaggedEdge(_table.Edges, recipe.Seed) is { Any: true } ragged ? ragged : null;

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
        var (sample, liquid) = (ground.Sample(direction), ground.SampleLiquid(direction));
        var level = liquid.Level;
        var height = sample.Height;
        var up = double3.Dot(sample.Normal, direction);
        var slope = up > 0 ? DetMath.Asin(Math.Sqrt(Math.Max(0, 1 - (up * up)))) * (180 / Math.PI) : 90;
        var (contact, radius, beside) = (_contact, ground.Radius, sea);
        var spot = new Spot(
            ClimateAt(direction),
            height,
            LiquidAt(sea, direction, height, liquid),
            level > sea.Level && liquid.Ice == 0 ? height - level : double.NaN,
            double.IsFinite(sea.Level) ? height - sea.Level : double.NaN,
            ConeAt(direction)) { FromWater = level > sea.Level && liquid.Ice == 0 ? FromWaterOf(liquid) : double.NaN, LakeBed = BedOf(liquid) };
        var any = new Rows(new SurfaceRows(_allRows, 0), _allRules);
        var noise = 0.0;
        if (_ragged is not null && IsNearABorder(spot, slope, any))
        {
            noise = _ragged.At(direction * radius, 0).Value;
            spot = Shifted(spot, noise);
        }

        // The first row that fits if all rules hold, as long as one of its own doesn't. So a rule is only worked out where a row hangs on it, as some read much ground.
        var (holds, known) = (_allRules, 0UL);
        var row = RowAt(spot, slope, any, holds);
        while (row != SurfaceChunk.NoClass && (_table.RulesOf(new SurfaceRows(1UL << row, 0)) & ~known) is not 0 and var asked)
        {
            var rule = BitOperations.TrailingZeroCount(asked);
            known |= 1UL << rule;
            if (!Holds(rule))
            {
                holds &= ~(1UL << rule);
                row = RowAt(spot, slope, any, holds);
            }
        }

        return row == SurfaceChunk.NoClass ? null : _table[row];

        // Where a class covers half of the ground or more.
        bool Holds(int rule)
        {
            if (_patches[rule] is { } patches)
            {
                return patches.Covers(direction, 0) >= 0.5;
            }

            if (_hollows[rule] is { } hollow)
            {
                return CoversHollow(DepthAt(hollow, ground, direction, contact, (float)height, Math.Sqrt(Math.Max(0, 1 - (up * up))) / Math.Max(up, 0.1)), hollow, 1, noise) >= 0.5;
            }

            var near = Near(ground);
            var share = Covers(ShareNear(near, beside, radius, rule, SpotNode.Of(direction, contact)), rule, noise);
            near.Release();
            return share >= 0.5;
        }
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
        var near = _allRules != 0 ? Near(ground) : null;
        var spacing = Math.PI / 2 * ground.Radius / ((1L << chunk.Node.Level) * SurfaceChunk.Quads);

        // How far the noise gets to the next point: usually, and half as much again for where it is steep.
        var change = 1.5 * (_ragged?.Change(spacing) ?? 0);
        var finer = _ragged?.Finer(spacing) ?? 0;
        Span<double> weights = stackalloc double[SurfaceChunk.NoClass + 1];
        Span<double> shares = stackalloc double[_rules.Length];
        // Block by block, as most of the table is out of the question on so little ground, and the edges' noise is too.
        Span<Spot> spots = stackalloc Spot[(Apart + 1) * (Apart + 1)];
        Span<double> slopes = stackalloc double[spots.Length];

        // How deep each point of a block lies in each of the hollows and patches that are asked for.
        var hollows = BitOperations.PopCount(_deepRules);
        Span<double> depths = hollows > 0 ? stackalloc double[spots.Length * hollows] : [];
        for (var block = 0; block < Lines * Lines; block++)
        {
            var (left, top) = (block % Lines * Apart, block / Lines * Apart);
            var (width, height) = (left + Apart == SurfaceChunk.Quads ? Apart + 1 : Apart, top + Apart == SurfaceChunk.Quads ? Apart + 1 : Apart);
            var isDry = true;
            for (var k = 0; k < width * height; k++)
            {
                var (i, j) = (left + (k % width), top + (k / width));
                var at = SurfaceChunk.IndexOf(i, j);
                var (up, high) = (SphereWays.Unit(points[at]), (double)heights[at]);
                var here = isSmall ? Blend(climate, i, j) : ClimateAt(up);
                var normal = SurfaceChunk.DecodeNormal(normals[at]);
                if (isWide)
                {
                    normal = SphereWays.Unit((normal * 2) + SurfaceChunk.DecodeNormal(normals[at - 1]) + SurfaceChunk.DecodeNormal(normals[at + 1])
                        + SurfaceChunk.DecodeNormal(normals[at - SurfaceChunk.Stride]) + SurfaceChunk.DecodeNormal(normals[at + SurfaceChunk.Stride]));
                }

                // Ground more level than any row asks about is as good as level.
                var cosine = double3.Dot(normal, up);
                slopes[k] = cosine >= level ? 0 : cosine > 0 ? DetMath.Asin(Math.Sqrt(Math.Max(0, 1 - (cosine * cosine)))) * (180 / Math.PI) : 90;
                // Ice has no banks: it is no river any more.
                var water = levels.IsEmpty || levels[at].Ice > 0 ? double.NegativeInfinity : levels[at].Level;
                var rise = spacing * Math.Sqrt(Math.Max(0, 1 - (cosine * cosine))) / Math.Max(cosine, 0.1);
                if (_iceRows.Length > 1 && !levels.IsEmpty && levels[at].Ice > 0)
                {
                    // Its height tells whose ice it is, and ice is level whatever rises beside it: else the sea's would be a lake's under a steep shore.
                    rise = 0;
                }

                isDry &= !(water > sea.Level);

                // At the foot of a steep wall in the water the next point drawn stands high over it, and the sea's floor would climb the wall half the way.
                var wall = high < sea.Level && (levels.IsEmpty || !IsDryUnder(sea, high, levels[at])) ? WallAbove(heights, i, j, chunk.GridStep, spacing, high, sea.Level) : 0;
                slopes[k] = Math.Max(slopes[k], wall);
                if (chunk.GridStep > 1 && slopes[k] > 0)
                {
                    // With every second point alone drawn, each stands for a cliff beside it too. Else plants from on top would hang down it.
                    var steepest = SteepestAround(points, normals, i, j);
                    slopes[k] = steepest < CliffCosine ? Math.Max(slopes[k], DetMath.Atan2(Math.Sqrt(Math.Max(0, 1 - (steepest * steepest))), Math.Max(steepest, 0)) * (180 / Math.PI)) : slopes[k];
                }

                // Points farther apart than a river is wide would draw what lies beside it much too wide. So it counts as farther from the water there, until
                // from some six widths on nothing of it is left, where the water itself is thinner than a pixel.
                var step = water > sea.Level && levels[at].RiverWidth > 0 ? spacing / levels[at].RiverWidth : 0;
                spots[k] = new Spot(
                    here,
                    high,
                    wall > 0 ? SurfaceLiquid.None : LiquidAt(sea, up, high, levels.IsEmpty ? LiquidSample.None : levels[at]),
                    water > sea.Level ? high - water : double.NaN,
                    double.IsFinite(sea.Level) ? high - sea.Level : double.NaN,
                    _asksForCones ? ConeAt(up) : 0)
                {
                    Rise = rise,
                    FromWater = water > sea.Level ? FromWaterOf(levels[at]) + (step * step / 8) : double.NaN,
                    Step = step,
                    LakeBed = levels.IsEmpty ? double.NaN : BedOf(levels[at]),
                };
            }

            var among = Among(spots[..(width * height)], slopes);
            if (IsAllOn(spots[..(width * height)], out var liquid))
            {
                among = _table.On(liquid, among);
            }

            var rows = new Rows(among, _table.RulesOf(among));
            if ((rows.Rules & _deepRules) != 0)
            {
                // A block that lies on a back, or beside every patch, pays for no more noise.
                var none = NotDeep(ground, chunk, spots[..(width * height)], left, top, width, spacing, rows.Rules, depths);
                among = none != 0 ? _table.Without(among, none) : among;
                rows = new Rows(among, _table.RulesOf(among));
            }

            if (BitOperations.IsPow2(among.Possible) && among.Sure == among.Possible && _table.TakesAll(BitOperations.TrailingZeroCount(among.Possible)))
            {
                var one = BitOperations.TrailingZeroCount(among.Possible);
                for (var j = 0; j < height; j++)
                {
                    classes.Slice(SurfaceChunk.IndexOf(left, top + j), width).Fill(SurfaceChunk.PackClasses(one, one, 0));
                }

                continue;
            }

            // Where the climate leaves no row open and no river is near, the noise moves nothing but the ground nearby, and shifted a place is what it was.
            var isSettled = among.Sure == among.Possible && isDry;
            for (var k = 0; k < width * height; k++)
            {
                var (i, j) = (left + (k % width), top + (k / width));
                var at = SurfaceChunk.IndexOf(i, j);
                var slope = slopes[k];
                var point = new Point(near, sea, ground.Radius, chunk.Node, i, j);
                var deep = depths.IsEmpty ? default : depths.Slice(k * hollows, hollows);
                if (!IsNearABorder(spots[k], slope, rows))
                {
                    classes[at] = Look(spots[k], slope, 0, rows, point, deep, weights, shares);
                    continue;
                }

                if (isSettled && finer < 0.05)
                {
                    var moved = _ragged is null || IsPastNoise(rows.Rules, deep) ? 0 : _ragged.At(SphereWays.Unit(points[at]) * ground.Radius, spacing).Value;
                    classes[at] = BitOperations.IsPow2(rows.Rules) && (rows.Rules & _deepRules) != 0 && !HasEdgeNear(slope)
                        ? InDeep(spots[k], slope, moved, rows, chunk.Node.Level, deep)
                        : Look(spots[k], slope, moved, rows, point, deep, weights, shares);
                    continue;
                }

                var (noise, rest) = _ragged?.At(SphereWays.Unit(points[at]) * ground.Radius, spacing) ?? (0, 0);
                if (Fade(spots[k], slope, noise, rows, out var mix))
                {
                    weights.Clear();
                    shares.Fill(double.NaN);
                    Weigh(Shifted(spots[k], mix.First), slope, noise, mix.Share, rows, point, deep, weights, shares);
                    Weigh(Shifted(spots[k], mix.Second), slope, noise, 1 - mix.Share, rows, point, deep, weights, shares);
                    classes[at] = Strongest(weights);
                    continue;
                }

                if (rest < 0.05)
                {
                    // One class at each point would draw the border in steps, along the grid. So a point near one is of both.
                    var (low, high) = (Math.Clamp(noise - change, -1, 1), Math.Clamp(noise + change, -1, 1));
                    var (from, to) = (Shifted(spots[k], low, -1), Shifted(spots[k], high, 1));
                    if (RowAt(from, slope, rows) == RowAt(to, slope, rows) && (rows.Rules == 0 || RowAt(from, slope, rows, _allRules) == RowAt(to, slope, rows, _allRules)))
                    {
                        classes[at] = Look(Shifted(spots[k], noise), slope, noise, rows, point, deep, weights, shares);
                        continue;
                    }
                }

                // The classes of four places on its way to the next points, and what the noise finer than the points would lead to there, a quarter each.
                weights.Clear();
                shares.Fill(double.NaN);
                for (var tap = -3; tap <= 3; tap += 2)
                {
                    var one = Math.Clamp(noise + (tap * ((rest * 0.2) + (change * 0.25))), -1, 1);
                    Weigh(Shifted(spots[k], one, tap * 0.25), slope, one, 0.25, rows, point, deep, weights, shares);
                }

                classes[at] = Strongest(weights);
            }
        }

        if (_iceRows.Length > 0 && !levels.IsEmpty)
        {
            DrawIcyShores(points, heights, normals, levels, sea.Level, classes);
        }

        near?.Release();
        for (var k = 0; k < _hollows.Length; k++)
        {
            if (_hollows[k] is { } hollow)
            {
                AroundOf(hollow.Reach).Release();
            }
        }
    }

    // By a shore each point is of ice or of land, and the line between them ran in steps along the grid. But it is known where between two points the water's depth is 0: there the two are to be
    // alike. So the one that is nearer to it, by less than half the way, is of the other too. Each keeps its own class as the first.
    // The ice tells how deep the water is only close to land. Where the next point lies farther out, how steeply the land goes down says it.
    [HotPath]
    private void DrawIcyShores(ReadOnlySpan<double3> points, ReadOnlySpan<float> heights, ReadOnlySpan<uint> normals, ReadOnlySpan<LiquidSample> levels, double sea, Span<ushort> classes)
    {
        for (var j = 0; j < SurfaceChunk.Samples; j++)
        {
            for (var i = 0; i < SurfaceChunk.Samples; i++)
            {
                var at = SurfaceChunk.IndexOf(i, j);
                var isIce = levels[at].Ice > 0;
                var (most, other) = (0.0, SurfaceChunk.NoClass);
                for (var side = 0; side < 4; side++)
                {
                    var (x, y) = side switch { 0 => (-1, 0), 1 => (1, 0), 2 => (0, -1), _ => (0, 1) };
                    var beside = SurfaceChunk.IndexOf(i + x, j + y);

                    // What covers the land past the Node's edge isn't known here.
                    if (levels[beside].Ice > 0 == isIce || (isIce && (i + x is < 0 or > SurfaceChunk.Quads || j + y is < 0 or > SurfaceChunk.Quads)))
                    {
                        continue;
                    }

                    var (ice, land) = isIce ? (at, beside) : (beside, at);
                    var level = levels[ice].Level;
                    var (over, stands) = (heights[ice] - level, IceField.StandsOver(levels[ice].Ice));
                    var (depth, rise) = (IceField.DepthBelow(over), heights[land] - level);
                    if (over > 0.95 * stands)
                    {
                        // Its level counts as lower there, so how far it stands out says where that really is.
                        rise = heights[land] - (heights[ice] - stands);
                        var (up, way) = (SphereWays.Unit(points[land]), points[ice] - points[land]);
                        var normal = SurfaceChunk.DecodeNormal(normals[land]);
                        way -= up * double3.Dot(way, up);
                        depth = Math.Max(IceField.DepthBelow(stands), (double3.Dot(normal, way) / Math.Max(0.1, double3.Dot(normal, up))) - rise);
                    }

                    if (depth < 0 || rise < 0 || !(depth + rise > 0))
                    {
                        // Open water beside it, whose own line is drawn.
                        continue;
                    }

                    var part = (isIce ? depth : rise) / (depth + rise);
                    var share = part < 0.5 ? (0.5 - part) / (1 - part) : 0;
                    (most, other) = share > most ? (share, isIce ? SurfaceChunk.UnpackClasses(classes[beside]).First : IceRowAt(heights[ice] - sea)) : (most, other);
                }

                var own = SurfaceChunk.UnpackClasses(classes[at]).First;
                if (most > 0 && other != own)
                {
                    classes[at] = SurfaceChunk.PackClasses(own, other, most);
                }
            }
        }
    }

    // The row of ice so high over the sea, which alone tells the sea's from a lake's here: the first, where none asks for that.
    private int IceRowAt(double overSea)
    {
        foreach (var row in _iceRows)
        {
            if (!(overSea < _table[row].OverSea.From) && !(overSea >= _table[row].OverSea.To))
            {
                return row;
            }
        }

        return _iceRows[0];
    }

    // Whether the same lies on all of some places: nothing, the sea, a lake or ice.
    private static bool IsAllOn(ReadOnlySpan<Spot> spots, out SurfaceLiquid liquid)
    {
        liquid = spots[0].Liquid;
        foreach (ref readonly var spot in spots)
        {
            if (spot.Liquid != liquid)
            {
                return false;
            }
        }

        return true;
    }

    // Whether hollows and patches are all that is asked of the ground nearby, and a place lies so deep in each hollow or so far out that no noise changes what covers it. It never
    // changes a patch.
    private bool IsPastNoise(ulong asked, ReadOnlySpan<double> depths)
    {
        for (var rules = asked & _hollowRules; rules != 0; rules &= rules - 1)
        {
            // By CoversHollow, and a little more for the last digits.
            if (Math.Abs(depths[DeepOf(BitOperations.TrailingZeroCount(rules))] - 1) < 0.5 + RaggedHollow + 1e-9)
            {
                return false;
            }
        }

        return (asked & ~_deepRules) == 0;
    }

    // Where a hollow's or patch's rule stands among all of them.
    private int DeepOf(int rule) => BitOperations.PopCount(_deepRules & ((1UL << rule) - 1));

    // How much of the ground such a rule covers at a point that lies so deep.
    private double CoversDeep(int rule, double depth, int level, double noise) =>
        _patches[rule] is not null ? depth : CoversHollow(depth, _hollows[rule]!.Value, HollowGround.Shown(_hollowLevels[rule], level), noise);

    // How deep some points of a Node lie in the hollows (DepthOf) and how much of each is a patch (PatchGround.Covers), as rows ask for, and the rules by which none of them lies in one.
    [HotPath]
    private ulong NotDeep(ISurface ground, SurfaceChunk chunk, ReadOnlySpan<Spot> spots, int left, int top, int width, double spacing, ulong asked, Span<double> depths)
    {
        var none = 0UL;
        double across = (1L << chunk.Node.Level) * SurfaceChunk.Quads;
        var hollows = BitOperations.PopCount(_deepRules);
        for (var rules = asked & _patchRules; rules != 0; rules &= rules - 1)
        {
            var rule = BitOperations.TrailingZeroCount(rules);
            var patches = _patches[rule]!;
            ReadOnlySpan<double3> points = chunk.Points;
            var most = 0.0;
            for (var k = 0; k < spots.Length; k++)
            {
                var covered = patches.Covers(SphereWays.Unit(points[SurfaceChunk.IndexOf(left + (k % width), top + (k / width))]), spacing);
                depths[(k * hollows) + DeepOf(rule)] = covered;
                most = Math.Max(most, covered);
            }

            none |= most > 0 ? 0 : 1UL << rule;
        }

        for (var rules = asked & _hollowRules; rules != 0; rules &= rules - 1)
        {
            var rule = BitOperations.TrailingZeroCount(rules);
            var hollow = _hollows[rule]!.Value;
            var isKnown = IsKnown(hollow, ground.Radius);
            var shown = HollowGround.Shown(_hollowLevels[rule], chunk.Node.Level);
            var around = AroundOf(hollow.Reach);
            ReadOnlySpan<double3> points = chunk.Points;
            if (isKnown && shown > 0)
            {
                around.Use(ground, chunk.Node, chunk);
            }

            var most = NoHollow;
            for (var k = 0; k < spots.Length; k++)
            {
                var depth = !isKnown ? NoHollow : shown <= 0 ? 0
                    : DepthOf(hollow, around.Mean((((double)chunk.Node.X * SurfaceChunk.Quads) + left + (k % width)) / across, (((double)chunk.Node.Y * SurfaceChunk.Quads) + top + (k / width)) / across), spots[k].Height, spots[k].Rise / spacing)
                        + (_ragged is null ? 0 : Scattered * (ChanceAt(points[SurfaceChunk.IndexOf(left + (k % width), top + (k / width))]) - 0.5));
                depths[(k * hollows) + DeepOf(rule)] = depth;
                most = Math.Max(most, depth);
            }

            none |= !isKnown || (shown >= 1 && most <= 0.5 - (_ragged is null ? 0 : RaggedHollow)) ? 1UL << rule : 0;
        }

        return none;
    }

    // How steep, in degrees, a wall goes from a point under water up to the highest of the points beside it that are drawn; 0 without one that rises out of the
    // sea. At a Node's edge it asks for the very next ones, which the Node on the other side has too.
    [HotPath]
    private static double WallAbove(ReadOnlySpan<float> heights, int i, int j, int step, double spacing, double height, double sea)
    {
        var (x, y) = (i is 0 or SurfaceChunk.Quads ? 1 : step, j is 0 or SurfaceChunk.Quads ? 1 : step);
        var steepest = 0.0;
        for (var way = 0; way < 9; way++)
        {
            var (across, up) = (((way % 3) - 1) * x, ((way / 3) - 1) * y);
            if (i + across is < -SurfaceChunk.Border or > SurfaceChunk.Quads + SurfaceChunk.Border || j + up is < -SurfaceChunk.Border or > SurfaceChunk.Quads + SurfaceChunk.Border)
            {
                continue;
            }

            var top = (double)heights[SurfaceChunk.IndexOf(i + across, j + up)];
            steepest = top > sea ? Math.Max(steepest, (top - height) / (spacing * Math.Sqrt((across * across) + (up * up)))) : steepest;
        }

        var degrees = steepest > 0 ? DetMath.Atan2(steepest, 1) * (180 / Math.PI) : 0;
        return degrees > Wall ? degrees : 0;
    }

    // The least cosine of the ground's slope at a point and the eight right beside it.
    [HotPath]
    private static double SteepestAround(ReadOnlySpan<double3> points, ReadOnlySpan<uint> normals, int i, int j)
    {
        var least = 1.0;
        for (var y = j - 1; y <= j + 1; y++)
        {
            for (var x = i - 1; x <= i + 1; x++)
            {
                var at = SurfaceChunk.IndexOf(x, y);
                least = Math.Min(least, double3.Dot(SurfaceChunk.DecodeNormal(normals[at]), SphereWays.Unit(points[at])));
            }
        }

        return least;
    }

    // Where a point of a Node lies, for what it asks of the ground nearby.
    private readonly record struct Point(UphillGround? Near, LiquidSample Sea, double Radius, NodeId Node, int I, int J);

    // One class, or two where a slope decides and the point lies near its limit, or by the ground nearby. More than two are rare, and there the
    // weakest are left out.
    [HotPath]
    private ushort Look(in Spot spot, double slope, double noise, in Rows rows, in Point point, ReadOnlySpan<double> depths, Span<double> weights, Span<double> shares)
    {
        var soft = SoftOf(slope);
        var (from, to) = (slope - soft, slope + soft);
        var first = FirstEdge(from);
        var row = RowAt(spot, from, rows);
        if (!(first < _edges.Length && _edges[first] < to) && (rows.Rules == 0 || RowAt(spot, from, rows, _allRules) == row))
        {
            return SurfaceChunk.PackClasses(row, row, 0);
        }

        weights.Clear();
        shares.Fill(double.NaN);
        Weigh(spot, slope, noise, 1, rows, point, depths, weights, shares);
        return Strongest(weights);
    }

    // What Look comes to where one hollow or patch alone decides between two classes, which is most of a desert: without weighing every row.
    [HotPath]
    private ushort InDeep(in Spot spot, double slope, double noise, in Rows rows, int level, ReadOnlySpan<double> depths)
    {
        var rule = BitOperations.TrailingZeroCount(rows.Rules);
        var share = CoversDeep(rule, depths[DeepOf(rule)], level, noise);
        var (without, within) = (RowAt(spot, slope, rows), RowAt(spot, slope, rows, rows.Rules));
        return !(share > 0) ? SurfaceChunk.PackClasses(without, without, 0)
            : !(share < 1) ? SurfaceChunk.PackClasses(within, within, 0)
            : without < within ? SurfaceChunk.PackClasses(without, within, share / (1 - share + share))
            : SurfaceChunk.PackClasses(within, without, (1 - share) / (share + (1 - share)));
    }

    // Whether a row begins or ends among the slopes a point stands for.
    private bool HasEdgeNear(double slope)
    {
        var soft = SoftOf(slope);
        var first = FirstEdge(slope - soft);
        return first < _edges.Length && _edges[first] < slope + soft;
    }

    // The slopes a point stands for, all alike, reach so far to both sides. Level ground stands for itself alone.
    private static double SoftOf(double slope) => Math.Min(Softness, Math.Min(slope, 90 - slope));

    private int FirstEdge(double from)
    {
        var first = 0;
        while (first < _edges.Length && _edges[first] <= from)
        {
            first++;
        }

        return first;
    }

    // Adds how much of each class a point is of, all in one so much.
    [HotPath]
    private void Weigh(in Spot spot, double slope, double noise, double all, in Rows rows, in Point point, ReadOnlySpan<double> depths, Span<double> weights, Span<double> shares)
    {
        var soft = SoftOf(slope);
        var (from, to) = (slope - soft, slope + soft);
        for (var edge = FirstEdge(from); ; edge++)
        {
            // Level ground stands for one slope alone, and has its turn here all the same.
            var end = edge < _edges.Length ? Math.Min(_edges[edge], to) : to;
            var weight = soft > 0 ? all * (end - from) / (2 * soft) : all;
            var row = RowAt(spot, from, rows);
            if (rows.Rules == 0 || RowAt(spot, from, rows, _allRules) == row)
            {
                weights[row] += weight;
            }
            else
            {
                if (double.IsNaN(shares[0]))
                {
                    var at = SpotNode.Of(point.Node, point.I, point.J, _contact);
                    for (var k = 0; k < shares.Length; k++)
                    {
                        shares[k] = (rows.Rules & (1UL << k)) == 0 ? 0 : (_deepRules & (1UL << k)) == 0 ? ShareNear(point.Near!, point.Sea, point.Radius, k, at) : depths[DeepOf(k)];
                    }
                }

                // From none of the rules to all of them, as much of each step as the shares lie apart.
                for (var reached = 1.0; reached > 0;)
                {
                    var (next, holds) = (0.0, 0UL);
                    for (var k = 0; k < shares.Length; k++)
                    {
                        var share = (rows.Rules & (1UL << k)) == 0 ? 0
                            : (_deepRules & (1UL << k)) != 0 ? CoversDeep(k, shares[k], point.Node.Level, noise)
                            : Covers(shares[k], k, noise);
                        holds |= share >= reached ? 1UL << k : 0;
                        next = share < reached ? Math.Max(next, share) : next;
                    }

                    weights[RowAt(spot, from, rows, holds)] += weight * (reached - next);
                    reached = next;
                }
            }

            from = end;
            if (from >= to)
            {
                break;
            }
        }
    }

    // The two that show most, in the table's order; of two alike the first. Two often are, as weights come in quarters. Each block adds them up in
    // portions of its own, so the last digits may not decide, or Nodes side by side would differ.
    private static ushort Strongest(ReadOnlySpan<double> weights)
    {
        var (most, second) = (0, -1);
        for (var row = 1; row < weights.Length; row++)
        {
            if (weights[row] > weights[most] + Alike)
            {
                (most, second) = (row, most);
            }
            else if (weights[row] > 0 && (second < 0 || weights[row] > weights[second] + Alike))
            {
                second = row;
            }
        }

        if (second < 0 || !(weights[second] > 0))
        {
            return SurfaceChunk.PackClasses(most, most, 0);
        }

        var (low, high) = (Math.Min(most, second), Math.Max(most, second));
        return SurfaceChunk.PackClasses(low, high, (weights[high] / (weights[low] + weights[high])) + Alike);
    }

    private static UphillGround Near(ISurface ground)
    {
        var near = _uphill ??= new UphillGround();
        near.Use(ground);
        return near;
    }

    private static HollowGround AroundOf(double reach)
    {
        var all = _around ??= [];
        foreach (var one in all)
        {
            if (one.Reach == reach)
            {
                return one;
            }
        }

        var added = new HollowGround(reach);
        all.Add(added);
        return added;
    }

    // Not where it would read ground of another Bake Region that may not be there yet, as for ShareNear, nor on a body of a few cells.
    private bool IsKnown(in SurfaceHollow hollow, double radius) => HollowGround.Reads(radius, hollow.Reach) <= _exactPast && HollowGround.LevelOf(radius, hollow.Reach) >= 6;

    // A number from 0 to 1 of a point's own, whichever Node or face has it.
    private static double ChanceAt(double3 point)
    {
        var up = SphereWays.Unit(point) * (1 << 26);
        var hash = ((ulong)(long)Math.Round(up.X) * 0x9E3779B97F4A7C15) ^ ((ulong)(long)Math.Round(up.Y) * 0xC2B2AE3D27D4EB4F) ^ ((ulong)(long)Math.Round(up.Z) * 0x165667B19E3779F9);
        hash = (hash ^ (hash >> 29)) * 0xBF58476D1CE4E5B9;
        return (hash >> 32) / 4294967296.0;
    }

    // How deep a place lies in a hollow: 1 at the depth asked for, less towards its rim, and by 1 more or less over the width of its border. From none, however
    // the edges' noise moves it, to all. rise: metres the ground rises in one.
    private const double NoHollow = -1;
    private static double DepthOf(in SurfaceHollow hollow, double around, double height, double rise)
    {
        var (under, depth) = hollow.Depth < 0 ? (height - around, -hollow.Depth) : (around - height, hollow.Depth);
        return Math.Clamp(1 + ((under - depth) / Math.Max(depth, HollowEdge * rise)), NoHollow, 3);
    }

    // How much of the ground a hollow's row covers there: from half of its depth on, and all at one and a half times that. Where the points of a Node show hollows
    // only in part, as much of it is the usual share, so that they grow in as one comes nearer.
    private static double CoversHollow(double depth, in SurfaceHollow hollow, double shown, double noise) =>
        depth <= NoHollow && shown >= 1 ? 0 : (shown * Math.Clamp(depth - 0.5 + (noise * RaggedHollow), 0, 1)) + ((1 - shown) * hollow.Usual);

    private double DepthAt(in SurfaceHollow hollow, ISurface ground, double3 direction, int contact, double height, double rise)
    {
        if (!IsKnown(hollow, ground.Radius))
        {
            return NoHollow;
        }

        CubeSphere.FaceOf(direction, out var s, out var t);
        var around = AroundOf(hollow.Reach);
        around.Use(ground, CubeSphere.NodeAt(direction, Math.Max(contact, HollowGround.LevelOf(ground.Radius, hollow.Reach))));
        var depth = DepthOf(hollow, around.Mean(s, t), height, rise);
        around.Release();
        return depth;
    }

    // How near the ground a rule asks for is, 1 at it and 0 at the rule's reach. Not known where points lie as far apart as it reaches, nor where it
    // would read ground of another Bake Region that may not be there yet: a body as small as that has it nowhere, so that no answer depends on
    // which regions are made.
    private double ShareNear(UphillGround near, in LiquidSample sea, double radius, int rule, in SpotNode at)
    {
        var (cosine, reach) = _rules[rule];
        return Math.PI / 2 * radius / ((1L << at.Node.Level) * UphillGround.Quads) < reach && UphillGround.Reads(radius, at.Node.Level, reach) <= _exactPast
            ? near.Share(at.Node, at.X, at.Y, double.IsNaN(cosine) ? 0 : cosine, reach, UphillGround.Rings(radius, at.Node.Level, reach), at.Steps, double.IsNaN(cosine) ? sea.Level : double.NaN)
            : 0;
    }

    // How much of the ground a rule covers there: as much as it is near to steeper ground, and by the sea all of it up to a ragged edge, which ends
    // within a twentieth of the reach.
    private double Covers(double share, int rule, double noise) =>
        !double.IsNaN(_rules[rule].Cosine) ? share : share > 0 ? Math.Clamp((((share - 0.15) + (noise * 0.14)) * 20) + 0.5, 0, 1) : 0;

    // Only where water stands at the lake's level. A river's at its last cell counts too, whether or not the lake has water.
    private SurfaceLiquid LiquidAt(in LiquidSample sea, double3 direction, double height, in LiquidSample liquid) =>
        liquid.Ice > 0 ? SurfaceLiquid.Ice
        : liquid.IsLake && liquid.Level > height ? SurfaceLiquid.Lake
        : liquid.LakeBed is null && liquid.Level is var water && water > height && _lake[_grid.CellAt(direction)] is >= 0 and var lake && water > _levels[lake] - 0.5 && !(_levels[lake] < sea.Level) ? SurfaceLiquid.Lake
        : sea.DepthAt(height) > 0 && !IsDryUnder(sea, height, liquid) ? SurfaceLiquid.Sea
        : SurfaceLiquid.None;

    // A dry basin's bed or a lake's bank may lie under the sea's level, as around the Dead Sea. The liquid's own level there is lower than the sea's.
    private static bool IsDryUnder(in LiquidSample sea, double height, in LiquidSample liquid) =>
        double.IsFinite(liquid.Level) && liquid.Level < sea.Level && liquid.Level <= height;

    // Only for a table that asks, so that for the others all places are alike.
    private double BedOf(in LiquidSample liquid) => _asksForBeds && liquid.LakeBed is { } bed ? bed : double.NaN;

    // How far from a river's water, in its widths (SurfaceClass.FromWater): of those near the one it is nearest to so. 0 beside a lake, which has no width.
    // Past a river's first or last place that is under 0, and there it has no banks, though its level goes on around its spring.
    private static double FromWaterOf(in LiquidSample water)
    {
        return water.RiverWidth == 0 && water.OtherWidth == 0 ? 0
            : Math.Min(From(water.Across, water.RiverWidth, water.Inside), From(water.OtherAcross, water.OtherWidth, water.OtherInside));

        static double From(double across, double width, double inside)
        {
            var from = width > 0 ? (Math.Abs(across) / width) - 0.5 : NoBank;
            // Two to the power of twice the bend.
            return from > 0 && inside != 0 ? from * DetMath.Exp(-1.3862943611198906 * inside) : from;
        }
    }

    // The two kinds of ground that fade into each other at a place, each as a noise at which it is of that kind, and how much it is of the first; false where it is of
    // one alone. Every kind counts by its length in a window of the noise around the place's own. A point holds two, so where three meet the third is taken off
    // the other two: the second is gone when the third takes its place, and no mix jumps.
    [HotPath]
    private bool Fade(in Spot spot, double slope, double noise, in Rows rows, out (double First, double Second, double Share) mix)
    {
        mix = default;
        if (BitOperations.PopCount(rows.Known.Possible & _fading) < 2)
        {
            return false;
        }

        // On the steepest ground the place stands for, and with all that lies below steeper ground: there such rows are.
        var steep = slope + SoftOf(slope);
        var own = RowAt(Shifted(spot, noise), steep, rows, _allRules);
        if (!DoesFade(own))
        {
            return false;
        }

        // From the place's own kind to both ends, from border to border. What doesn't fade ends the way, and its part goes to the kind before it.
        Span<(double At, double Length)> kinds = stackalloc (double, double)[MostKinds];
        kinds[0] = (noise, 0);
        var count = 1;
        for (var side = -1; side <= 1; side += 2)
        {
            var end = Math.Clamp(noise + (side * Fading), -1, 1);
            var (kind, row, from) = (0, own, noise);
            while (count < MostKinds && RowAt(Shifted(spot, end), steep, rows, _allRules) != row)
            {
                var (near, far) = (from, end);
                for (var step = 0; step < 8; step++)
                {
                    var middle = (near + far) / 2;
                    (near, far) = RowAt(Shifted(spot, middle), steep, rows, _allRules) == row ? (middle, far) : (near, middle);
                }

                var next = RowAt(Shifted(spot, far), steep, rows, _allRules);
                if (!DoesFade(next))
                {
                    break;
                }

                var border = (near + far) / 2;
                kinds[kind] = (kind == 0 ? near : kinds[kind].At, kinds[kind].Length + Math.Abs(border - from));
                kinds[count] = (far, 0);
                (kind, row, from) = (count, next, border);
                count++;
            }

            kinds[kind].Length += Math.Abs(end - from);
        }

        if (count == 1)
        {
            return false;
        }

        // The longest first, by hand, as there are four at most.
        for (var k = 1; k < count; k++)
        {
            for (var at = k; at > 0 && kinds[at].Length > kinds[at - 1].Length; at--)
            {
                (kinds[at], kinds[at - 1]) = (kinds[at - 1], kinds[at]);
            }
        }

        var third = count > 2 ? kinds[2].Length : 0;
        var (first, second) = (kinds[0].Length - third, kinds[1].Length - third);
        mix = (kinds[0].At, kinds[1].At, first + second > 1e-9 ? first / (first + second) : 0.5);
        return true;
    }

    private bool DoesFade(int row) => row < SurfaceClasses.Most && (_fading & (1UL << row)) != 0;

    // Whether the edges' noise could lead to another class.
    [HotPath]
    private bool IsNearABorder(in Spot spot, double slope, in Rows rows)
    {
        // Where the climate leaves no row open only the way to a river's water does. That is asked of the place and not of its block, or the Node beside
        // this one, whose block holds other ground, would answer otherwise at a point of both.
        if (rows.Known.Sure == rows.Known.Possible && double.IsNaN(spot.OverWater))
        {
            return rows.Rules != 0 && RowAt(spot, slope, rows) != RowAt(spot, slope, rows, _allRules);
        }

        var row = RowAt(spot, slope, rows, _allRules);
        return RowAt(Shifted(spot, 1, 1), slope, rows, _allRules) != row || RowAt(Shifted(spot, -1, -1), slope, rows, _allRules) != row || (rows.Rules != 0 && RowAt(spot, slope, rows) != row);
    }

    // The rows that could be some places' first, however the edges' noise shifts them.
    [HotPath]
    private SurfaceRows Among(ReadOnlySpan<Spot> spots, ReadOnlySpan<double> slopes)
    {
        var rise = 0.0;
        var (mean, swing, rain, young, high, sea, river, cone, slope) = (Between.None, Between.None, Between.None, Between.None, Between.None, Between.None, Between.None, Between.None, Between.None);
        var (dry, from, step) = (0, Between.None, 0.0);
        var (without, bed) = (0, Between.None);
        for (var k = 0; k < spots.Length; k++)
        {
            ref readonly var spot = ref spots[k];
            mean = mean.With(MeanAt(spot));
            swing = swing.With(SwingOf(spot.Climate));
            rain = rain.With(spot.Climate.Rain);
            young = young.With(spot.Climate.Young);
            high = high.With(spot.Height);
            sea = sea.With(spot.OverSea);
            cone = cone.With(spot.Cone);
            slope = slope.With(slopes[k]);
            rise = Math.Max(rise, spot.Rise);
            if (double.IsNaN(spot.LakeBed))
            {
                without++;
            }
            else
            {
                bed = bed.With(spot.LakeBed);
            }

            if (double.IsNaN(spot.OverWater))
            {
                dry++;
            }
            else
            {
                river = river.With(spot.OverWater);
                from = from.With(spot.FromWater);
                step = Math.Max(step, spot.Step);
            }
        }

        var edges = _ragged?.Edges ?? ClassEdges.None;
        var higher = _lapse > 0 ? edges.Degrees / _lapse : 0;

        // And a little more, for the last digits.
        var warmer = edges.Degrees + (_lapse * rise) + 1e-9;
        var metres = edges.Metres + rise;
        return _table.Among(new SurfacePlaces(
            new SurfacePlace(mean.Least - warmer, swing.Least, rain.Most * (1 + edges.Rain), 0, _pressure, 0, SurfaceLiquid.None),
            new SurfacePlace(mean.Most + warmer, swing.Most, rain.Least * (1 - edges.Rain), 0, _pressure, 0, SurfaceLiquid.None),
            (swing.Least, swing.Most))
        {
            Height = (high.Least - higher - rise - 1e-6, high.Most + higher + rise + 1e-6),
            Young = Shared(young, edges.Share),
            Cone = Shared(cone, edges.Share),
            OverSea = (Math.Min(sea.Least - rise, sea.Least > edges.Metres ? sea.Least - metres : 0), sea.Most + metres),
            Slope = (slope.Least - Softness, slope.Most + Softness),
            LakeBed = without == spots.Length ? (double.NaN, double.NaN) : without > 0 ? (double.NegativeInfinity, double.PositiveInfinity) : (bed.Least - RaggedBed, bed.Most + RaggedBed),
            OverWater = dry == spots.Length ? (double.NaN, double.NaN) : dry > 0 ? (double.NegativeInfinity, double.PositiveInfinity) : (river.Least - rise, river.Most + rise),
            FromWater = dry == spots.Length ? (double.NaN, double.NaN) : dry > 0 ? (double.NegativeInfinity, double.PositiveInfinity)
                : (from.Least - Math.Abs(from.Least * RaggedBank) - step, from.Most + Math.Abs(from.Most * RaggedBank) + step),
        });

        // Neither all nor nothing is shifted.
        static (double Least, double Most) Shared(Between range, double share) =>
            range.Most <= 0 || range.Least >= 1 ? (range.Least, range.Most) : (Math.Max(0, range.Least - share), Math.Min(1, range.Most + share));
    }

    // What a place counts as by the edges' noise: warmer and drier, or colder and wetter. Under water and on level zero it stays what it is.
    // next: so much of the way to the next point it lies higher.
    private Spot Shifted(in Spot spot, double noise, double next = 0)
    {
        var edges = _ragged?.Edges ?? ClassEdges.None;
        var (climate, rise) = (spot.Climate, next * spot.Rise);
        return spot with
        {
            Climate = climate with
            {
                Mean = climate.Mean + (noise * edges.Degrees) - (spot.Height > 0 ? _lapse * rise : 0),
                Rain = climate.Rain * (1 - (noise * edges.Rain)),
                Young = climate.Young is > 0 and < 1 ? Math.Clamp(climate.Young + (noise * edges.Share), 0, 1) : climate.Young,
            },
            Higher = (_lapse > 0 ? -noise * edges.Degrees / _lapse : 0) + rise,
            OverWater = spot.OverWater + rise,
            FromWater = (spot.FromWater > 0 && _ragged is not null ? spot.FromWater * (1 + (noise * RaggedBank)) : spot.FromWater) + (next * spot.Step),
            OverSea = spot.OverSea >= 0 ? Math.Max(0, (spot.OverSea > edges.Metres ? spot.OverSea + (noise * edges.Metres) : spot.OverSea) + rise) : Math.Min(-1e-6, spot.OverSea + rise),
            LakeBed = _ragged is null ? spot.LakeBed : spot.LakeBed >= 0 ? Math.Max(0, spot.LakeBed + (noise * RaggedBed)) : Math.Min(-1e-6, spot.LakeBed + (noise * RaggedBed)),
            Cone = spot.Cone is > 0 and < 1 ? Math.Clamp(spot.Cone + (noise * edges.Share), 0, 1) : spot.Cone,
        };
    }

    // The first of these rows that fits.
    [HotPath]
    private int RowAt(in Spot spot, double slope, in Rows rows, ulong near = 0)
    {
        var (place, isKnown) = (default(SurfacePlace), false);
        for (var left = rows.Known.Possible; left != 0; left &= left - 1)
        {
            var row = BitOperations.TrailingZeroCount(left);
            if (!_table.FitsGround(row, spot.Liquid, slope, spot.OverWater, spot.FromWater, near))
            {
                continue;
            }

            if ((rows.Known.Sure & (1UL << row)) != 0)
            {
                return row;
            }

            if (!isKnown)
            {
                (place, isKnown) = (PlaceOf(spot), true);
            }

            if (_table.FitsClimate(row, place))
            {
                return row;
            }
        }

        return SurfaceChunk.NoClass;
    }

    private SurfacePlace PlaceOf(in Spot spot) => new(
        MeanAt(spot), SwingOf(spot.Climate), spot.Climate.Rain, spot.Height + spot.Higher, _pressure, spot.Climate.Young, spot.Liquid, cone: spot.Cone, overSea: spot.OverSea, lakeBed: spot.LakeBed);

    private double MeanAt(in Spot spot) => Math.Max(BodyClimate.Least, spot.Climate.Mean - (_lapse * Math.Max(0, spot.Height)));

    private static double SwingOf(in Climate climate) => Math.Sqrt((climate.Cosine * climate.Cosine) + (climate.Sine * climate.Sine));

    // The levels of a river near the Node's ground; empty where none is.
    private ReadOnlySpan<LiquidSample> LevelsOf(ISurface ground, in LiquidSample sea, SurfaceChunk chunk)
    {
        var (lowest, highest) = ground.LiquidBounds(chunk.Node);
        if (!(_hasIce || lowest < sea.Level || (highest > sea.Level && highest + _highestOverWater > ground.Bounds(chunk.Node).Min)))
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

    private static BodyField Read(BodyMap map, string layer) => new(map, layer, unfinished: false, isForSamples: true);

    // The rows that come into question somewhere, and a bit for each rule they ask for.
    private readonly record struct Rows(SurfaceRows Known, ulong Rules);

    private readonly record struct Between(double Least, double Most)
    {
        public static Between None => new(double.PositiveInfinity, double.NegativeInfinity);

        public Between With(double value) => new(Math.Min(Least, value), Math.Max(Most, value));
    }

    private readonly record struct Climate(double Mean, double Cosine, double Sine, double Rain, double Young)
    {
        public static Climate Lerp(in Climate a, in Climate b, double t) => new(
            a.Mean + ((b.Mean - a.Mean) * t), a.Cosine + ((b.Cosine - a.Cosine) * t), a.Sine + ((b.Sine - a.Sine) * t), a.Rain + ((b.Rain - a.Rain) * t), a.Young + ((b.Young - a.Young) * t));
    }

    private readonly record struct Spot(Climate Climate, double Height, SurfaceLiquid Liquid, double OverWater, double OverSea, double Cone)
    {
        // By how much it counts as higher for a row that asks for its height. The mean at its height has the edges' warmth already.
        public double Higher { get; init; }

        // SurfaceClass.FromWater, and as much from here to the next point.
        public double FromWater { get; init; }

        public double Step { get; init; }

        // SurfaceClass.LakeBed.
        public double LakeBed { get; init; }

        // Metres from it to a point of the Node beside it, up or down.
        public double Rise { get; init; }
    }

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
