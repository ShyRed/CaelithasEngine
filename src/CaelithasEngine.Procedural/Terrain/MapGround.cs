using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Terrain;

/// <summary>Heights from a body's coarse map: its smooth ground, and noise for all that is finer than its cells.</summary>
/// <remarks>A height is <c>map + strength · noise</c> (<see cref="MapShape"/>). It is all of coarse ground, and what exact
/// ground's changes are added to. With <see cref="Rivers"/> only the noise's broadest octaves stay (<see cref="SmoothOctaves"/>), and the small hills are what
/// rivers make of that and of the change.</remarks>
[Deterministic]
internal sealed class MapGround : IHeightField
{
    // Those rivers leave to the noise, in cells of 78 to 10 km on Earth: whole mountains, broader than a valley's reach. Without the last two
    // a body of high mountains lost over half of its places with 1,000 m of relief.
    internal const int SmoothOctaves = 4;

    // Samples this close, in metres of a body of Earth's cells, make a Node of which nine points tell enough: 2.4 km.
    private const double SmallNode = 40;
    // Metres by which single precision may put a place off, in RiverField.
    private const double Rounding = 2e-4;
    // The noise that shades far ground, in cells of 5 km to 150 m on Earth.
    private const int GrainEnd = SmoothOctaves + 6;

    private const double WideHills = 1 + ValleyShape.WideTall;

    private readonly double[] _smoothErrors;
    private readonly BodyField _map;
    private readonly SteepGround? _steep;
    private readonly IslandGround? _islands;
    private readonly CraterGround? _craters;
    private readonly MapShape _shape;
    private readonly BodyField _strength;
    private readonly Fbm _broad;
    private readonly Fbm _fine;
    private readonly Fbm _smoothBroad;
    private readonly Fbm _smoothFine;
    private readonly Fbm _grainBroad;
    private readonly Fbm _grainFine;

    // Whether rivers count by themselves (ValleyLimits.IsFlat).
    private readonly bool _isFlat;

    /// <param name="shape">What the body's coarse map gives.</param>
    /// <param name="rivers">The body's rivers and hills; null for noise alone.</param>
    /// <param name="smoothErrors">With rivers the Level Errors of the smooth ground they take: the map, the noise's first
    /// <see cref="SmoothOctaves"/> octaves and all changes.</param>
    /// <param name="ice">The ice on its water that is ground; null for none. Ground that isn't for a Surface, such as what the Bake lays rivers on, has none.</param>
    /// <param name="leastFar">As <see cref="BodyList.LeastFarRiver"/>.</param>
    public MapGround(MapShape shape, RiverField? rivers = null, double[]? smoothErrors = null, IceField? ice = null, double leastFar = RiverLines.UsualLeast)
    {
        Ice = ice;
        Lines = rivers?.Large is { } large ? new RiverLines(rivers, large, shape.Radius, leastFar) : null;
        _smoothErrors = smoothErrors ?? [];
        Rivers = rivers;
        _map = shape.Map;
        (_steep, _islands, _craters) = (shape.Steep, shape.Islands, shape.Craters);
        _shape = shape;
        _strength = shape.Strength;
        (_broad, _fine) = shape.Noise(0, int.MaxValue);
        (_smoothBroad, _smoothFine) = shape.Noise(0, SmoothOctaves);
        (_grainBroad, _grainFine) = shape.Noise(SmoothOctaves, GrainEnd);
        _isFlat = rivers is not null && ValleyLimits.IsFlat(rivers.HillsOf(shape.Strongest));
    }

    /// <summary>What rivers make of the ground; null for noise alone.</summary>
    public RiverField? Rivers { get; }

    /// <summary>The ice that <see cref="Height(double3, double, RiverCells?, LakeField?, bool, double, out RiverWater)"/> counts in. Without rivers a Surface lays it
    /// over its changes itself (<see cref="IceField.Over(IHeightField)"/>).</summary>
    public IceField? Ice { get; }

    /// <summary>What far Nodes are told of their rivers; null on a body without any.</summary>
    public RiverLines? Lines { get; }

    /// <summary>As <see cref="ISurface.FitsGrid"/>: where steep volcanoes stand, for their gullies, and where there are craters.</summary>
    public bool FitsGrid => _steep is not null || _craters is not null;

    /// <summary>The Level Errors of ground with rivers: the smooth ground's, and what hills and valleys add as found.</summary>
    public double[] LevelErrors(double strongest)
    {
        var errors = new double[_smoothErrors.Length];
        for (var level = 0; level < errors.Length; level++)
        {
            errors[level] = Rounding + _smoothErrors[level] + (Rivers!.Size * ValleyLimits.UsuallyOff(Rivers.SpacingOf(level), Rivers.HillsOf(strongest), Rivers.Width));
        }

        return errors;
    }

    /// <summary>The height with a region's change, and the level of a river's water (<see cref="RiverField.Height"/>). Only with
    /// <see cref="Rivers"/>.</summary>
    /// <param name="direction">A unit direction.</param>
    /// <param name="change">The region's change there, in metres.</param>
    /// <param name="small">Its small rivers.</param>
    /// <param name="lakes">Its lakes with water.</param>
    /// <param name="isSparse">As for <see cref="RiverField.Look"/>.</param>
    /// <param name="grid">As for <see cref="IHeightField"/>.</param>
    /// <param name="water">The river's water.</param>
    [HotPath]
    public double Height(double3 direction, double change, RiverCells? small, LakeField? lakes, bool isSparse, double grid, out RiverWater water)
    {
        var height = WithoutIce(direction, change, small, lakes, isSparse, grid, out water);
        return Ice is null ? height : Ice.Over(direction, height, ref water);
    }

    private double WithoutIce(double3 direction, double change, RiverCells? small, LakeField? lakes, bool isSparse, double grid, out RiverWater water)
    {
        Rivers!.Look(direction, small, lakes, isSparse, out var place);
        var strength = _shape.StrengthAt(direction, grid, out var rise);
        change += rise;
        return Rivers.Height(ref place, strength, Smooth(direction, strength) + change, Noise(direction, strength) + change, _shape.YoungAt(direction), out water, grid, rise);
    }

    /// <summary>The same for two changes, with one look at the rivers where those are the same.</summary>
    [HotPath]
    public (double Now, double Before) Heights(double3 direction, double change, double changeBefore, RiverCells? small, RiverCells? smallBefore, LakeField? lakes, LakeField? lakesBefore, bool isSparse, double grid, out RiverWater water)
    {
        Rivers!.Look(direction, smallBefore, lakesBefore, isSparse, out var place);
        var strength = _shape.StrengthAt(direction, grid, out var rise);
        (change, changeBefore) = (change + rise, changeBefore + rise);
        var smooth = Smooth(direction, strength);
        var noise = Noise(direction, strength);
        var young = _shape.YoungAt(direction);
        var before = Rivers.Height(ref place, strength, smooth + changeBefore, noise + changeBefore, young, out var waterBefore, rise: rise);
        if (!ReferenceEquals(small, smallBefore) || !ReferenceEquals(lakes, lakesBefore))
        {
            Rivers.Look(direction, small, lakes, isSparse, out place);
        }

        var now = Rivers.Height(ref place, strength, smooth + change, noise + change, young, out water, grid, rise);
        return Ice is null ? (now, before) : (Ice.Over(direction, now, ref water), Ice.Over(direction, before, ref waterBefore));
    }

    /// <summary>How hills too small for a far Node's grid slope at a direction, per unit of it: for its light only
    /// (<see cref="RiverField.GrainOf"/>). They are the noise's, which are as steep, not the rivers' own.</summary>
    [HotPath]
    public double3 Grain(double3 direction)
    {
        _grainBroad.Sample(direction, out var broad);
        _grainFine.Sample(direction, out var fine);
        var strength = _strength.Sample(direction) * (_steep?.Kept(direction) ?? 1);
        if (_islands is not null)
        {
            _ = _islands.Rise(direction, strength, out var among);
            strength *= among;
        }

        return (broad + fine) * (strength * Rivers!.Share);
    }

    // Of a small Node by nine of its points: between them the ground lies no farther off than from any grid as wide. Of a large one by the ranges
    // of all it is made of: the smooth ground, the hills on it, and the rivers' levels with the hills beside them.
    private HeightRange BoundsWithRivers(NodeId node, double least, double most, BodyField? change, RiverCells? small, in RiverLevels levels, (double Lowest, double Highest) lakes)
    {
        var rivers = Rivers!;
        var (_, strongest) = _strength.Range(node);
        var hills = rivers.HillsOf(strongest);
        if (rivers.SpacingOf(node.Level) <= SmallNode)
        {
            var (lowest, highest) = (double.PositiveInfinity, double.NegativeInfinity);
            for (var k = 0; k < 9; k++)
            {
                var place = CubeSphere.LatticeDirection(node, k % 3, k / 3, 2);
                var height = WithoutIce(place, change?.Sample(place) ?? 0, small, small?.Lakes, isSparse: true, grid: 0, out _);
                (lowest, highest) = (Math.Min(lowest, height), Math.Max(highest, height));
            }

            // Two quads a side, not 64: the grid of five levels up. There is one: samples lie as far apart as on Earth at least, so none so
            // close is above level 12.
            var level = node.Level - 5;
            var off = OwnError(node, level) + YoungError(node, level, isUsual: false) + LakesOff(level, lakes, lowest, highest) + _smoothErrors[level] + (rivers.Size * ValleyLimits.MostOff(rivers.SpacingOf(level), hills, rivers.Width)) + RiverError(level, levels) + 0.05;
            // A wide river may run between the nine, and on low land its bed is most of the relief: no deeper than the deepest, nor than
            // a bank falls over the Node.
            var (deepest, top, deep) = levels;
            var (lakesUnder, lakesOver) = SayOf(lakes);
            if (lakesUnder <= lakesOver)
            {
                (deepest, top) = (Math.Min(deepest, lakesUnder - deep), Math.Max(top, lakesOver));
            }

            var cut = deepest <= top ? Math.Min(deep, SurfaceChunk.Quads * rivers.Size * rivers.SpacingOf(node.Level)) : 0;
            return RockyGround.Padded(Math.Min(lowest - off, Math.Max(deepest, lowest - off - cut)), highest + off);
        }

        var centre = RockyGround.Centre(node, out var reach);
        var (mapMin, mapMax) = _map.Range(node);
        var (broadMin, broadMax) = _smoothBroad.Range(centre, reach);
        var (fineMin, fineMax) = _smoothFine.Range(centre, reach);
        var (sinks, stands) = (0.0, 0.0);
        if (HasOwn)
        {
            var own = OwnRange(node, centre, reach, out _);
            (least, most) = (least + own.Min, most + own.Max);
            (sinks, stands) = (Math.Min(0, own.Min), Math.Max(0, own.Max));
        }

        var (low, high) = (mapMin + Math.Min(0, (broadMin + fineMin) * strongest) + least, mapMax + Math.Max(0, (broadMax + fineMax) * strongest) + most);

        var (under, over) = SayOf(lakes);
        if (under <= over)
        {
            // Smooth ground goes no farther than from its own to so far under a lake's level or over it, and hills only get lower. Rivers' levels
            // go over into the lakes'. What stands on the ground does so on a lake's too.
            (low, high) = (Math.Min(low, under + sinks - (levels.Low <= levels.High ? levels.Deepest : 0)), Math.Max(high, over + stands));
        }

        // The hills' middle lies under the smooth ground, their highest tops 1.92 of their height over their foot; gullies and fine noise more.
        var young = rivers.Size * YoungRanges.Highest(_shape.Young, hills);
        hills *= rivers.Size;
        var rough = Math.Min(45 * rivers.Size, 0.3 * hills) + 1;
        (low, high) = (low - (0.6 * hills), high + (1.4 * WideHills * hills));
        var (bed, water, _) = levels;
        if (bed <= water)
        {
            (low, high) = (Math.Min(low, bed), Math.Max(high, water + (1.95 * WideHills * hills) + (_isFlat ? Math.Max(30, ValleyLimits.OverWater(levels.Deepest, rivers.Size)) : 30)));
        }

        return RockyGround.Padded(low - (1.9 * rough), high + rough + young);
    }

    // Only asked for where it counts.
    private double Noise(double3 direction, double strength) =>
        Rivers!.Share < 1 ? _map.Sample(direction) + (strength * (_broad.Sample(direction) + _fine.Sample(direction))) : 0;

    private double Smooth(double3 direction, double strength) =>
        _map.Sample(direction) + (strength * (_smoothBroad.Sample(direction) + _smoothFine.Sample(direction)));

    /// <inheritdoc/>
    public double Height(double3 direction)
    {
        var strength = _shape.StrengthAt(direction, 0, out var rise);
        var height = _map.Sample(direction) + (strength * (_broad.Sample(direction) + _fine.Sample(direction)));
        return HasOwn ? height + rise : height;
    }

    /// <inheritdoc/>
    public double Height(double3 direction, double grid, out double3 gradient)
    {
        var map = _map.Sample(direction, out var mapGradient);
        var strength = _strength.Sample(direction, out var strengthGradient);
        var (rise, riseGradient) = (0.0, default(double3));
        if (_steep is not null)
        {
            rise = _steep.Rise(direction, grid, out var kept, out riseGradient, out var keptGradient);
            strengthGradient = (strengthGradient * kept) + (keptGradient * strength);
            strength *= kept;
        }

        if (_islands is not null)
        {
            rise += _islands.Rise(direction, map, mapGradient, strength, strengthGradient, out var kept, out var islandGradient, out var keptGradient);
            riseGradient += islandGradient;
            strengthGradient = (strengthGradient * kept) + (keptGradient * strength);
            strength *= kept;
        }

        if (_craters is not null)
        {
            rise += _craters.Rise(direction, grid, out var craterGradient);
            riseGradient += craterGradient;
        }

        var noise = _broad.Sample(direction, out var broadGradient) + _fine.Sample(direction, out var fineGradient);
        gradient = mapGradient + (strengthGradient * noise) + ((broadGradient + fineGradient) * strength);
        var height = map + (strength * noise);
        if (!HasOwn)
        {
            return height;
        }

        gradient += riseGradient;
        return height + rise;
    }

    /// <summary>As <see cref="ISurface.NodeError"/>: more where a steep volcano, islands or young mountains stand, whose shape a level's
    /// error doesn't know of.</summary>
    /// <param name="area">The part of the body.</param>
    /// <param name="level">The grid's.</param>
    /// <param name="ordinary">That level's error.</param>
    /// <param name="lakes">Between what levels its lakes stand (<see cref="LakesIn"/>).</param>
    /// <param name="levels">Those of its rivers, where <see cref="AsksForRivers"/>.</param>
    [HotPath]
    public double NodeError(NodeId area, int level, double ordinary, (double Lowest, double Highest) lakes, in RiverLevels levels) =>
        Math.Max(ordinary, YoungError(area, level, isUsual: true)) + OwnError(area, level) + LakesError(area, level, lakes) + RiverError(level, levels);

    /// <summary>Whether a Node's rivers count in <see cref="NodeError"/>: on flat land alone, so that others needn't look for them.</summary>
    public bool AsksForRivers => _isFlat;

    // What a level's grid can miss of a river's bed and banks where no hills hide them.
    private double RiverError(int level, in RiverLevels levels) =>
        _isFlat ? ValleyLimits.RiverOff(Rivers!.Size * Rivers.SpacingOf(level), levels.Deepest, Rivers.Size) : 0;

    /// <summary>Between what levels the lakes stand that have a say in a Node: the body's, and a region's own. The lowest above the highest for none.</summary>
    [HotPath]
    public (double Lowest, double Highest) LakesIn(NodeId node, LakeField? own)
    {
        var none = (Lowest: double.PositiveInfinity, Highest: double.NegativeInfinity);
        var (one, other) = (Rivers?.Lakes?.LevelsIn(node) ?? none, own?.LevelsIn(node) ?? none);
        return (Math.Min(one.Lowest, other.Lowest), Math.Max(one.Highest, other.Highest));
    }

    // Of a level's grid on their walls; 0 where there are none.
    private double YoungError(NodeId area, int level, bool isUsual)
    {
        if (_shape.Young == 0 || Rivers is not { } rivers)
        {
            return 0;
        }

        var (_, strongest) = _strength.Range(area);
        return rivers.Size * YoungRanges.Off(rivers.SpacingOf(level), rivers.HillsOf(strongest), _shape.Young, isUsual);
    }

    // Between what heights lakes can have their say in a Node: from as far under the lowest as they bring a river's level to as far over the highest as
    // they bring dry ground. The first above the second for none.
    private (double Lowest, double Highest) SayOf((double Lowest, double Highest) lakes)
    {
        // Without any they are infinite, and stay so.
        var (under, over) = LakeField.ReachOf(Rivers?.Size ?? 1);
        return (lakes.Lowest - under, lakes.Highest + over);
    }

    // What a level's grid can miss of the ground's way down to a lake, by how far its own height lies from the level.
    private double LakesOff(int level, (double Lowest, double Highest) lakes, double low, double high)
    {
        var (lowest, highest) = SayOf(lakes);
        if (lowest > highest)
        {
            return 0;
        }

        var metres = Rivers!.Size * Rivers.SpacingOf(0);
        return LakeField.OffOf(Rivers.Size * Rivers.SpacingOf(level), metres * SurfaceChunk.Quads / Rivers.FineSize, Math.Max(highest - low, high - lowest));
    }

    private double LakesError(NodeId area, int level, (double Lowest, double Highest) lakes)
    {
        if (lakes.Lowest > lakes.Highest)
        {
            return 0;
        }

        var (low, high) = _map.Range(area);
        return LakesOff(level, lakes, low, high);
    }

    private double OwnError(NodeId area, int level) => (_steep?.ErrorIn(area, level) ?? 0) + (_islands?.ErrorIn(area, level) ?? 0);

    // Whether anything stands in the ground beyond the map and the noise.
    private bool HasOwn => _steep is not null || _islands is not null || _craters is not null;

    // What steep volcanoes, islands and craters add in a Node, and how much they leave of the noise, 0 to 1.
    private HeightRange OwnRange(NodeId node, double3 centre, double reach, out (double Low, double High) kept)
    {
        kept = (1, 1);
        var (steep, islands) = (_steep?.Range(node, centre, reach, out kept) ?? default, _islands?.Range(node, centre, reach) ?? default);
        kept = _islands?.Reaches(node) ?? false ? (0, kept.High) : kept;
        var craters = _craters?.Range(node, centre, reach) ?? default;
        return new HeightRange(steep.Min + islands.Min + craters.Min, steep.Max + islands.Max + craters.Max);
    }

    /// <summary>As <see cref="ISurface.Bounds"/>.</summary>
    public HeightRange Bounds(NodeId node) => Bounds(node, 0, 0, null, null, Rivers?.LevelsIn(node) ?? RiverLevels.None, LakesIn(node, null));

    /// <summary>Bounds on this ground with a change on top that lies in a range of its own.</summary>
    /// <param name="node">The Node.</param>
    /// <param name="least">The change's least value in it.</param>
    /// <param name="most">Its largest.</param>
    /// <param name="change">The change; null for none, or for a Node of several regions.</param>
    /// <param name="small">The same of small rivers.</param>
    /// <param name="levels">Those of all rivers in it.</param>
    /// <param name="lakes">As for <see cref="NodeError"/>.</param>
    [HotPath]
    public HeightRange Bounds(NodeId node, double least, double most, BodyField? change, RiverCells? small, in RiverLevels levels, (double Lowest, double Highest) lakes)
    {
        var bounds = BoundsWithoutIce(node, least, most, change, small, levels, lakes);
        if (Ice is null)
        {
            return bounds;
        }

        // Up to any water that may be under ice, as RiverGround.LiquidBounds has it. At the ice's edge the ground goes down to the water's floor.
        var top = Math.Max(Math.Max(Ice.Sea, lakes.Highest), Math.Min(levels.High, bounds.Max + levels.Deepest)) + Ice.Highest;
        return top > bounds.Max ? RockyGround.Padded(bounds.Min, top) : bounds;
    }

    private HeightRange BoundsWithoutIce(NodeId node, double least, double most, BodyField? change, RiverCells? small, in RiverLevels levels, (double Lowest, double Highest) lakes)
    {
        if (Rivers is not null)
        {
            return BoundsWithRivers(node, least, most, change, small, levels, lakes);
        }

        var centre = RockyGround.Centre(node, out var reach);
        var (mapMin, mapMax) = _map.Range(node);
        var (weakest, strongest) = _strength.Range(node);
        var (broadMin, broadMax) = _broad.Range(centre, reach);
        var (fineMin, fineMax) = _fine.Range(centre, reach);
        var (low, high) = (broadMin + fineMin, broadMax + fineMax);
        if (HasOwn)
        {
            // On a volcano or an island the noise is weaker than any cell says, but only as much as there: were it none, a small Node on a hill would
            // go down to the hill's foot.
            var own = OwnRange(node, centre, reach, out var kept);
            (least, most) = (least + own.Min, most + own.Max);
            (weakest, strongest) = (weakest * kept.Low, strongest * kept.High);
        }

        return RockyGround.Padded(mapMin + (low * (low < 0 ? strongest : weakest)) + least, mapMax + (high * (high > 0 ? strongest : weakest)) + most);
    }
}
