using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A body's ground as it is drawn: coarse ground with the changes of some solves on top, one of the steps it goes
/// through while more of it is made.</summary>
/// <remarks>
/// <para>
/// It is made from a set of solves and nothing else, so what was drawn before doesn't matter. A solve that isn't in the set
/// counts as no change. Every place's shares add up to one all the same, so the ground is smooth everywhere: where a
/// neighbour is missing, a region's change runs out over the rows in which the two would be mixed, half of them on the
/// neighbour's side.
/// </para>
/// <para>
/// Where all solves with a share are in it, it is exact ground to the bit. Everywhere else it is for looking only, and so it
/// says of all of it. It answers for Nodes larger than a region too, by what is there at each point.
/// </para>
/// </remarks>
[VisualOutput]
internal sealed class DrawnGround : ISurface
{
    private readonly BakeRegions _cut;
    private readonly Field _field;

    // The same for a body without rivers in its ground, with the ice on its sea.
    private readonly IHeightField _heights;
    private readonly LiquidSample _sea;
    private readonly double[] _errors;

    // The solves in it, a bit each by region, and how much each changes at most.
    private readonly ulong[] _solves;
    private readonly float[] _sizes;

    /// <summary>Coarse ground alone.</summary>
    public DrawnGround(BakeRegions cut, MapGround coarse, double[] errors, in LiquidSample sea, double radius)
        : this(cut, new Field(cut, coarse, new BodyField?[cut.Count], new RiverCells?[cut.Count]), new ulong[(cut.Count + 63) / 64], new float[cut.Count], errors, sea, radius)
    {
    }

    private DrawnGround(BakeRegions cut, Field field, ulong[] solves, float[] sizes, double[] errors, in LiquidSample sea, double radius)
    {
        (_cut, _field, _solves, _sizes, _errors, _sea, Radius) = (cut, field, solves, sizes, errors, sea, radius);
        _heights = field.Rivers is null && field.Coarse.Ice is { } ice ? ice.Over(field) : field;
    }

    public double Radius { get; }

    public bool IsForLookingOnly => true;

    /// <inheritdoc/>
    public bool FitsGrid => _field.Coarse.FitsGrid;

    /// <summary>Whether its coarse ground is the body's own: false while its rivers are still laid out and noise stands for their hills.</summary>
    public bool HasItsRivers { get; init; } = true;

    /// <summary>What covers its places; null for nothing.</summary>
    public PlaceClasses? Classes { get; init; }

    /// <summary>In how many regions it differs from coarse ground.</summary>
    public int Changes => _field.Changed;

    /// <summary>Whether it holds a region's solve.</summary>
    public bool Holds(int region) => ((_solves[region / 64] >> (region % 64)) & 1) != 0;

    /// <summary>The step from here to another set of solves. Some milliseconds for each region it changes.</summary>
    /// <param name="solves">By region, null where it isn't in the set.</param>
    /// <param name="small">What makes the regions' small rivers; null for none.</param>
    /// <param name="coarse">Coarse ground from then on, once the body's rivers are known; null for the same as now.</param>
    /// <param name="errors">Its Level Errors then.</param>
    public IGroundStep To(ReadOnlySpan<BodyMap?> solves, SmallRivers? small = null, MapGround? coarse = null, double[]? errors = null)
    {
        var hasItsRivers = coarse is not null || HasItsRivers;
        coarse ??= _field.Coarse;
        var isFirst = !ReferenceEquals(coarse, _field.Coarse);
        var (set, sizes, isChanged, largest) = (new ulong[_solves.Length], new float[_cut.Count], new bool[_cut.Count], 0f);
        for (var number = 0; number < solves.Length; number++)
        {
            if (solves[number] is { } solve)
            {
                set[number / 64] |= 1UL << (number % 64);
                sizes[number] = Holds(number) ? _sizes[number] : Largest(solve.Layer<float>(RegionSolveGenerator.Layer).Values);
            }

            // One that changes nothing comes and goes unseen, but for the rivers it knows of.
            if (Holds(number) != solves[number] is not null)
            {
                var size = Math.Max(sizes[number], _sizes[number]);
                isChanged[number] = size > 0 || small is not null;
                largest = Math.Max(largest, size);
            }
        }

        var changes = new BodyField?[_cut.Count];
        var rivers = new RiverCells?[_cut.Count];
        for (var region = 0; region < changes.Length; region++)
        {
            var needs = _cut.Needs(region);
            if (!Array.Exists(needs, need => isChanged[need] || (isFirst && ((set[need / 64] >> (need % 64)) & 1) != 0)))
            {
                (changes[region], rivers[region]) = (_field.Changes[region], _field.SmallIn[region]);
                continue;
            }

            var maps = new BodyMap?[needs.Length];
            var isLevel = true;
            for (var k = 0; k < needs.Length; k++)
            {
                maps[k] = solves[needs[k]];
                isLevel &= sizes[needs[k]] == 0;
            }

            changes[region] = isLevel ? null : _cut.Finish(region, RegionSolveGenerator.Layer, maps, isMissingZero: true).Field;
            rivers[region] = small?.Of(region, maps);
        }

        var field = new Field(_cut, coarse, changes, rivers);
        var after = new DrawnGround(_cut, field, set, sizes, errors ?? _errors, _sea, Radius) { HasItsRivers = hasItsRivers, Classes = Classes };
        return new Step(this, after, isChanged, isFirst ? HighestChange(this, after) : coarse.Rivers is null ? largest : Math.Max(RiverField.MostOf(largest), HighestBySmall(this, after)));
    }

    // Where rivers come, all ground changes: no more than all of it differs.
    private static double HighestChange(DrawnGround before, DrawnGround after)
    {
        var most = 0.0;
        for (var face = 0; face < 6; face++)
        {
            var (was, now) = (before.Bounds(new NodeId(face, 0, 0, 0)), after.Bounds(new NodeId(face, 0, 0, 0)));
            most = Math.Max(most, Math.Max(now.Max - was.Min, was.Max - now.Min));
        }

        return most;
    }

    // The same where only small rivers came or went.
    private static double HighestBySmall(DrawnGround before, DrawnGround after)
    {
        var most = 0.0;
        for (var region = 0; region < before._cut.Count; region++)
        {
            if (!ReferenceEquals(before._field.SmallIn[region], after._field.SmallIn[region]))
            {
                var (was, now) = (before.Bounds(before._cut.NodeOf(region)), after.Bounds(before._cut.NodeOf(region)));
                most = Math.Max(most, Math.Max(now.Max - was.Min, was.Max - now.Min));
            }
        }

        return most;
    }

    private static float Largest(ReadOnlySpan<float> change)
    {
        var largest = 0f;
        foreach (var value in change)
        {
            largest = Math.Max(largest, Math.Abs(value));
        }

        return largest;
    }

    /// <summary>Whether it is a Node's exact ground: it holds every solve the Node needs.</summary>
    [HotPath]
    public bool IsFinal(NodeId node)
    {
        if (_cut.RegionOf(node) < 0)
        {
            return false;
        }

        Span<int> needs = stackalloc int[BakeRegions.MostNeeded];
        if (!HasItsRivers)
        {
            return false;
        }

        foreach (var need in needs[.._cut.Needs(node, needs)])
        {
            if (!Holds(need))
            {
                return false;
            }
        }

        return true;
    }

    public HeightRange Bounds(NodeId node) => _field.Bounds(node);

    public double LevelError(int level)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)level, (uint)NodeId.MaxLevel, nameof(level));
        return _errors[level];
    }

    /// <inheritdoc/>
    [HotPath]
    public double NodeError(NodeId area, int level) => _field.Coarse.NodeError(area, level, LevelError(level), _field.LakesIn(area), _field.Coarse.AsksForRivers ? _field.LevelsIn(area) : RiverLevels.None);

    public SurfaceEstimate Estimate(NodeId node) => RockyGround.Estimate(_heights, node, _sea.Level);

    public void Build(NodeId node, SurfaceChunk chunk)
    {
        if (_field.Rivers is null)
        {
            RockyGround.Build(_heights, Radius, node, chunk);
        }
        else
        {
            RiverGround.Build(_field, Radius, node, chunk);
        }
    }

    public SurfaceSample Sample(double3 direction) =>
        _field.Rivers is null ? RockyGround.Sample(_heights, Radius, direction) : RiverGround.Sample(_field, Radius, direction);

    public SurfaceClass? SampleClass(double3 direction) => Classes?.At(this, _sea, direction);

    IReadOnlyList<SurfaceClass> ISurface.Classes => Classes?.Table ?? SurfaceClasses.None;

    public void BuildClasses(SurfaceChunk chunk, Span<ushort> classes) => Classes?.Build(this, _sea, chunk, classes);

    public LiquidSample SampleLiquid(double3 direction) => _field.Rivers is null ? _field.Coarse.Ice?.SeaAt(_field, direction) ?? _sea : RiverGround.SampleLiquid(_field, _sea, direction);

    public HeightRange LiquidBounds(NodeId node) =>
        _field.Rivers is null ? RockyGround.LiquidBounds(_field.Coarse.Ice, _sea) : RiverGround.LiquidBounds(_field, _sea, node, Bounds(node));

    public void BuildLiquid(NodeId node, Span<LiquidSample> samples)
    {
        if (_field.Rivers is null)
        {
            RockyGround.FillLiquid(_field, _field.Coarse.Ice, _sea, node, samples);
        }
        else
        {
            RiverGround.FillLiquid(_field, _sea, node, samples);
        }
    }

    /// <summary>Coarse ground and, by the region a direction lies in, the change on top. Regions beside each other have the
    /// same cells where they meet, so either gives a shared point the same bits.</summary>
    private sealed class Field : IHeightField, IRiverGround
    {
        private readonly BakeRegions _cut;
        private readonly int _level;
        private readonly (double Min, double Max)[] _ranges;

        // Of Nodes as large as a region and larger that have any: between what levels their regions' lakes stand.
        private readonly Dictionary<NodeId, (double Lowest, double Highest)> _lakesIn = [];

        public Field(BakeRegions cut, MapGround coarse, BodyField?[] changes, RiverCells?[] small)
        {
            (_cut, Coarse, Changes, SmallIn, _level) = (cut, coarse, changes, small, cut.NodeOf(0).Level);
            _ranges = new (double, double)[changes.Length];
            for (var region = 0; region < changes.Length; region++)
            {
                _ranges[region] = changes[region]?.Range(cut.NodeOf(region)) ?? (0, 0);
                Changed += changes[region] is null ? 0 : 1;
                for (var node = cut.NodeOf(region); small[region]?.Lakes is { } lakes; node = node.Parent)
                {
                    var (one, other) = (lakes.LevelsIn(node), _lakesIn.TryGetValue(node, out var known) ? known : (Lowest: double.PositiveInfinity, Highest: double.NegativeInfinity));
                    _lakesIn[node] = (Math.Min(one.Lowest, other.Lowest), Math.Max(one.Highest, other.Highest));
                    if (node.Level == 0)
                    {
                        break;
                    }
                }
            }
        }

        public MapGround Coarse { get; }

        public BodyField?[] Changes { get; }

        /// <summary>By region its small rivers, where all solves they depend on are there; null for none.</summary>
        public RiverCells?[] SmallIn { get; }

        public int Changed { get; }

        public RiverField? Rivers => Coarse.Rivers;

        public double SinksBy => Coarse.Ice is null ? 0 : IceField.Below;

        public double3 Grain(double3 direction) => Coarse.Grain(direction);

        public double Height(double3 direction) => Rivers is null ? Coarse.Height(direction) + Change(direction) : Height(direction, isSparse: true, hasSmall: true, grid: 0, out _);

        public double Height(double3 direction, bool isSparse, bool hasSmall, double grid, out RiverWater water) 
        {
            var small = Small(direction);
            return Coarse.Height(direction, Change(direction), hasSmall ? small : null, small?.Lakes, isSparse, grid, out water);
        }

        public double Change(double3 direction) => Changes[RegionOf(direction)]?.Sample(direction) ?? 0;

        public RiverCells? Small(double3 direction) => SmallIn[RegionOf(direction)];

        public (double Lowest, double Highest) LakesIn(NodeId node)
        {
            if (_cut.RegionOf(node) is >= 0 and var region)
            {
                return Coarse.LakesIn(node, SmallIn[region]?.Lakes);
            }

            var levels = Coarse.LakesIn(node, null);
            return _lakesIn.TryGetValue(node, out var own) ? (Math.Min(levels.Lowest, own.Lowest), Math.Max(levels.Highest, own.Highest)) : levels;
        }

        public RiverLevels LevelsIn(NodeId node)
        {
            var levels = Rivers?.LevelsIn(node) ?? RiverLevels.None;
            var region = _cut.RegionOf(node);
            if (region >= 0)
            {
                return SmallIn[region] is { } own ? levels.And(own.LevelsIn(node)) : levels;
            }

            foreach (var under in _cut.Under(node))
            {
                levels = SmallIn[under] is { } small ? levels.And(small.LevelsIn(_cut.NodeOf(under))) : levels;
            }

            return levels;
        }

        public double Height(double3 direction, double grid, out double3 gradient)
        {
            var height = Coarse.Height(direction, grid, out gradient);
            var more = Change(direction, out var changeGradient);
            gradient += changeGradient;
            return height + more;
        }

        public double Change(double3 direction, out double3 gradient)
        {
            gradient = default;
            return Changes[RegionOf(direction)]?.Sample(direction, out gradient) ?? 0;
        }

        public HeightRange Bounds(NodeId node)
        {
            var region = _cut.RegionOf(node);
            if (region >= 0)
            {
                var (min, max) = Changes[region]?.Range(node) ?? (0, 0);
                return Coarse.Bounds(node, min, max, Changes[region], SmallIn[region], LevelsIn(node), LakesIn(node));
            }

            var (least, most) = (double.PositiveInfinity, double.NegativeInfinity);
            foreach (var under in _cut.Under(node))
            {
                var (min, max) = _ranges[under];
                (least, most) = (Math.Min(least, min), Math.Max(most, max));
            }

            return Coarse.Bounds(node, least, most, null, null, LevelsIn(node), LakesIn(node));
        }

        private int RegionOf(double3 direction) => _cut.RegionOf(CubeSphere.NodeAt(direction, _level));
    }

    private sealed class Step(DrawnGround before, DrawnGround after, bool[] isChanged, double largest) : IGroundStep
    {
        public ISurface Before => before;

        public ISurface After => after;

        public double Largest => largest;

        private bool HasNewRivers => !ReferenceEquals(before._field.Coarse, after._field.Coarse);

        [HotPath]
        public bool Differs(NodeId node)
        {
            if (HasNewRivers)
            {
                return true;
            }

            Span<int> needs = stackalloc int[BakeRegions.MostNeeded];
            if (before._cut.RegionOf(node) >= 0)
            {
                return AnyChanged(needs[..before._cut.Needs(node, needs)]);
            }

            foreach (var region in before._cut.Under(node))
            {
                if (AnyChanged(needs[..before._cut.Needs(before._cut.NodeOf(region), needs)]))
                {
                    return true;
                }
            }

            return false;
        }

        public bool IsFinal(NodeId node) => after.IsFinal(node);

        [HotPath]
        public void Build(NodeId node, SurfaceChunk chunk, Span<float> higher, Span<uint> normalsBefore)
        {
            ArgumentNullException.ThrowIfNull(chunk);
            if (higher.Length != SurfaceChunk.TileLength || normalsBefore.Length != SurfaceChunk.TileLength)
            {
                throw new ArgumentException($"A Node has {SurfaceChunk.TileLength} samples, but the buffers hold {higher.Length} and {normalsBefore.Length}. Make them SurfaceChunk.TileLength long.", nameof(higher));
            }

            if (!Differs(node))
            {
                after.Build(node, chunk);
                chunk.Normals.CopyTo(normalsBefore);
                higher.Clear();
                return;
            }

            if (HasNewRivers || (after._field.Rivers is null && after._field.Coarse.Ice is not null))
            {
                before.Build(node, chunk);
                chunk.Heights.CopyTo(higher);
                chunk.Normals.CopyTo(normalsBefore);
                after.Build(node, chunk);
                for (var k = 0; k < higher.Length; k++)
                {
                    higher[k] = chunk.Heights[k] - higher[k];
                }

                return;
            }

            if (after._field.Rivers is not null)
            {
                RiverGround.Build(after._field, before._field, after._field.Coarse, after.Radius, node, chunk, higher, normalsBefore);
                return;
            }

            // As RockyGround.Build, to the bit, with coarse ground and its noise worked out once for both.
            chunk.Node = node;
            var heights = chunk.Heights;
            var normals = chunk.Normals;
            var points = chunk.Points;
            var grid = RockyGround.GridOf(node.Level, chunk.GridStep);
            for (var j = -SurfaceChunk.Border; j < SurfaceChunk.Samples + SurfaceChunk.Border; j++)
            {
                for (var i = -SurfaceChunk.Border; i < SurfaceChunk.Samples + SurfaceChunk.Border; i++)
                {
                    var direction = RockyGround.Direction(node, i, j);
                    var coarse = after._field.Coarse.Height(direction, grid, out var gradient);
                    var (now, was) = (after._field.Change(direction, out var nowGradient), before._field.Change(direction, out var wasGradient));
                    var (height, heightBefore) = (coarse + now, coarse + was);
                    var index = SurfaceChunk.IndexOf(i, j);
                    heights[index] = (float)height;
                    normals[index] = SurfaceChunk.EncodeNormal(RockyGround.Normal(direction, gradient + nowGradient, after.Radius + height));
                    points[index] = direction * (after.Radius + height);
                    higher[index] = (float)(now - was);
                    normalsBefore[index] = SurfaceChunk.EncodeNormal(RockyGround.Normal(direction, gradient + wasGradient, after.Radius + heightBefore));
                }
            }
        }

        private bool AnyChanged(ReadOnlySpan<int> regions)
        {
            foreach (var region in regions)
            {
                if (isChanged[region])
                {
                    return true;
                }
            }

            return false;
        }
    }
}
