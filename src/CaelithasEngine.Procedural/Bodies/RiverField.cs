using System.Runtime.Intrinsics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Universe.Surfaces;
using static CaelithasEngine.Procedural.Bodies.HillNoise;
using static CaelithasEngine.Procedural.Bodies.ValleyShape;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>The hills rivers make, and the rivers' beds, banks and water in them: one height for every direction.</summary>
/// <remarks>
/// <para>
/// Hills rise with the distance to the rivers and gullies run down them, so all land falls towards water. Near the water each piece of
/// river counts with the level it has itself, the near ones far more, and in its water it alone. Nothing is ever picked, so nothing leaps:
/// of 90 million ways of 3 m along rivers on four Seeds none led over a step of more than 2 cm that isn't a bank.
/// </para>
/// <para>
/// It knows the ground only by its smooth height, which is given: so a change of that needs no second look at the rivers
/// (<see cref="Look"/>, then <see cref="Height"/>). Its numbers are <see cref="ValleyShape"/>'s.
/// </para>
/// <para>The same place has the same bits on every machine and thread, whatever was asked before.</para>
/// </remarks>
[Deterministic]
[GameplayOutput]
internal sealed class RiverField
{
    // A river turns strongly where its bend's radius is some three of its widths.
    private const double StrongBend = 0.3;

    // Steps of the grid that two corners of a triangle may lie apart along a river, and a little more.
    private const double MostAcross = 2;

    /// <summary>No river is near.</summary>
    public const double Dry = double.NegativeInfinity;

    // In metres, a little less than Earth's own, so that a body of Earth's size counts as one.
    // How far a river's level stays under ground that lies lower than it, in metres.
    private const double UnderGround = 0.2;
    private const double FarUnder = 1_000;

    // How uneven a dry bed is, in metres, over some kilometres: by the noise's two largest sizes, and at most, so that nowhere its water comes through. And how
    // far the same moves what lies on it, in LiquidSample.LakeBed.
    private const double Ripples = 0.3;
    private const double MostRipples = 0.35;

    // Metres of water a year off the land, in the mean, from which on hills are water's alone.
    private const double RunoffInFull = 0.02;

    private const double EarthsCell = 9_772;

    // How far from a river a lake doesn't lower the land yet, in metres of a body of Earth's cells: none of it from 300 m on inwards.
    private const double LandKeeps = 2_000;

    private readonly RiverStretches? _rivers;
    private readonly double _radius;
    private readonly double _size;
    private readonly uint _key;

    private readonly RiverCells? _large;

    // Over so many metres under the sea's level a river's own ground goes over into what is there without it, and by so many metres that it stands over the
    // sea it keeps all of its own: it runs over low land there, and hasn't come to the sea (RiverNetwork.MeetSea).
    private const double SeaDeep = 6;
    private const double OverSea = 0.5;

    // The sea's level, negative infinity on a body without one.
    private readonly double _sea;

    /// <param name="seed">The body's.</param>
    /// <param name="radius">The body's radius, in metres.</param>
    /// <param name="fineSize">Fine cells along a face.</param>
    /// <param name="waters">Its rivers, with all their ends found; null for a body that has none.</param>
    /// <param name="share">How far water has shaped the hills, over 0 to 1 (<see cref="ShareOf"/>).</param>
    /// <param name="lakes">Its lakes with water; null for none.</param>
    /// <param name="hasSea">Whether ground under level zero is sea, but for what lakes say.</param>
    /// <param name="leastFar">As <see cref="BodyList.LeastFarRiver"/>.</param>
    public RiverField(Seed seed, double radius, int fineSize, BodyWaters? waters, double share = 1, LakeField? lakes = null, bool hasSea = true, double leastFar = RiverLines.UsualLeast)
    {
        (Share, Lakes, FineSize, _sea) = (share, lakes, fineSize, hasSea ? 0 : double.NegativeInfinity);
        var own = seed.Derive("valleys");
        _size = SizeOf(radius, fineSize);
        Width = radius * Math.PI / 2 / fineSize / EarthsCell;
        (_radius, _key) = (radius / _size, (uint)own.At(0).Value);
        if (waters is not null)
        {
            _large = new RiverCells(waters.Ends, waters.NodeIn, fineSize);
            _rivers = new RiverStretches(_large, radius, _size, fineSize, own);
            Lines = new RiverLines(_large, radius, _size, fineSize, leastFar);
        }
    }

    /// <summary>What lakes make of rivers' levels at a place (<see cref="LakeField.Near.RiverTakes"/>).</summary>
    internal readonly record struct LakeWay(bool IsAny, float Times, float Plus, float TimesUp, float PlusUp)
    {
        public double Of(double level) => Math.Max((level * Times) + Plus, (level * TimesUp) + PlusUp);
    }

    /// <summary>How far water has shaped the hills; the rest is noise.</summary>
    public double Share { get; }

    /// <summary>How far water has shaped a body's hills: what its Recipe says (<see cref="BodyRecipe.Valleys"/>), else by how much runs off its
    /// land.</summary>
    /// <param name="recipe">What the body is made from.</param>
    /// <param name="map">Its coarse map.</param>
    public static double ShareOf(in BodyRecipe recipe, BodyMap map)
    {
        if (recipe.Valleys is { } asked)
        {
            return asked;
        }

        if (!map.Layers.Any(layer => layer.Name == RainStage.Runoff))
        {
            return 0;
        }

        var (heights, runoff) = (map.Layer<float>(HeightStage.Layer), map.Layer<float>(RainStage.Runoff));
        var (sum, land) = (0.0, 0);
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            if (heights[cell] >= 0)
            {
                (sum, land) = (sum + runoff[cell], land + 1);
            }
        }

        return land == 0 ? 0 : Math.Clamp(sum / land / RunoffInFull, 0, 1);
    }

    /// <summary>The body's lakes with water in the ground; null for none.</summary>
    public LakeField? Lakes { get; }

    /// <summary>What far Nodes are told of their rivers; null on a body without any.</summary>
    public RiverLines? Lines { get; }

    /// <summary>Puts what a far Node is told of its rivers in place of what a sample of it knows itself (<see cref="RiverLines"/>).</summary>
    /// <param name="lines">The Node's.</param>
    /// <param name="index">The sample's (<see cref="SurfaceChunk.IndexOf"/>).</param>
    /// <param name="height">The ground there, in metres.</param>
    /// <param name="water">The water there.</param>
    [HotPath]
    public void Tell(RiverLines.Desk lines, int index, double height, ref RiverWater water)
    {
        // A sample that happens to lie in a river's bed would show it as a pond, where the river itself is a line or too narrow for one.
        var isInBed = water.Width > 0 && water.Width < 2 * lines.Grid && water.Level > height;
        lines.Tell(index, ref water);
        if (isInBed)
        {
            water = water with { Level = height - UnderGround };
        }
        else if (water.Level == Dry && (water.Width > 0 || water.OtherWidth > 0) && double.IsNegativeInfinity(_sea))
        {
            // Where no sea says how high water stands, a line needs a level to be drawn at all: one that no ground comes near.
            water = water with { Level = height - FarUnder };
        }
    }

    /// <summary>The body's fine cells along a face.</summary>
    public int FineSize { get; }

    /// <summary>What it keeps in memory.</summary>
    public long Bytes => (_large?.Bytes ?? 0) + (Lakes?.Bytes ?? 0);

    /// <summary>The hills' height for a strength of the ground's noise, in metres of a body of Earth's cells.</summary>
    public double HillsOf(double strength) => Hills(strength / _size);

    /// <summary>How far apart a level's samples lie, in the same metres.</summary>
    public double SpacingOf(int level) => _radius * Math.PI / 2 / ((long)SurfaceChunk.Quads << level);

    /// <summary>Whether a level's points lie close enough to show the valleys of small rivers (<see cref="ValleyShape.Holds"/>); large ones are in every
    /// level's ground. By the level and not by the grid that is drawn of it, so that a Node's ground is the same at every Graphics Quality.</summary>
    public bool HoldsSmall(int level) => SpacingOf(level) <= ValleyShape.Holds;

    /// <summary>How much of the slopes its grid is too coarse for a level's normals take from noise (<see cref="Terrain.MapGround.Grain"/>): none up to
    /// 620 m between samples, where valleys begin to show, half at 1.2 km, nearly all from 5 km on. Seen from orbit land would be smooth without it.</summary>
    public double GrainOf(int level) => Math.Max(0, 1 - (620 / SpacingOf(level)));

    /// <summary>How wide the body's cells are, in Earth's. Its rivers lie as much farther apart.</summary>
    public double Width { get; }

    /// <summary>Metres of the body for one of a body of Earth's cells.</summary>
    public double Size => _size;

    /// <summary>The levels of the large rivers that can matter in a Node.</summary>
    [HotPath]
    public RiverLevels LevelsIn(NodeId node) => _large?.LevelsIn(node) ?? RiverLevels.None;

    /// <summary>Whether a level's samples lie so far apart that only a few share what is laid out for them (<see cref="Look"/>).</summary>
    public bool IsSparse(int level) => _rivers is not null && ((long)SurfaceChunk.Quads << level) <= 8L * _rivers.Tiles;

    /// <summary>How large a body's cells are against Earth's, 1 at most. All lengths and heights of hills shrink with them.</summary>
    public static double SizeOf(double radius, int fineSize) => Math.Min(1, radius * Math.PI / 2 / fineSize / EarthsCell);

    /// <summary>How far ground moves at most for a change of its smooth height, in metres: near the sea's level hills grow with that, and gullies
    /// come up from under it.</summary>
    public static double MostOf(double change) => change == 0 ? 0 : (4 * change) + Math.Min(200, 2 * change);

    /// <summary>How a noise makes something vary: from a seventh to seven times, evenly about 1.</summary>
    public static double Vary(double noise, double much)
    {
        var q = noise * much;
        q *= 0.75 / Math.Sqrt(0.5625 + (q * q));
        return (1 + q) / (1 - q);
    }

    /// <summary>Forgets what the calling thread has laid out: to measure a Node that comes first.</summary>
    internal void Forget() => _rivers?.Open(isSparse: true).Forget();

    /// <summary>All about a place that doesn't depend on its ground.</summary>
    /// <param name="direction">A unit direction.</param>
    /// <param name="small">The small rivers of the region it lies in; null for none.</param>
    /// <param name="lakes">That region's lakes with water, also where small rivers are left out; null for none.</param>
    /// <param name="isSparse">Whether neighbouring places asked for lie hundreds of metres apart. It changes the time alone.</param>
    /// <param name="place">What <see cref="Height"/> needs. Good until the same thread looks at another place.</param>
    [HotPath]
    public void Look(double3 direction, RiverCells? small, LakeField? lakes, bool isSparse, out Place place)
    {
        place = default;
        place.Direction = direction;
        place.Small = small;
        place.Least = double.MaxValue;
        (place.Steep, place.Floor) = (1, 1);
        Lakes?.AddTo(ref place.Lakes, direction, lakes);
        lakes?.AddTo(ref place.Lakes, direction);
        if (!place.Lakes.IsNone)
        {
            var (times, plus, timesUp, plusUp) = place.Lakes.RiverTakes();
            place.Way = new LakeWay(true, (float)times, (float)(plus / _size), (float)timesUp, (float)(plusUp / _size));
        }

        if (_rivers is not null)
        {
            var desk = _rivers.Open(isSparse);
            if (desk.At(_rivers, small, direction, out var count) is { } tile)
            {
                LookAtRivers(desk, tile, count, ref place);
            }
        }

        var noise = Eight(direction * _radius, _key, out place.Slopes);
        place.Noise = noise;
    }

    /// <summary>The ground's height at a place, and the water's.</summary>
    /// <param name="place">From <see cref="Look"/>.</param>
    /// <param name="strength">How strong the ground's noise is there, in metres.</param>
    /// <param name="smooth">The ground's height without its small hills, in metres.</param>
    /// <param name="noise">Its height with hills of noise, which count where <see cref="Share"/> is under 1.</param>
    /// <param name="young">How much of <see cref="YoungRanges"/> there is.</param>
    /// <param name="river">The nearest river's water, in metres. It stands there where its level is higher than the ground, and that goes
    /// on under the banks; <see cref="Dry"/> farther off.</param>
    /// <param name="grid">As for <see cref="Terrain.IHeightField"/>: for whose line a place is. 0 for the nearest river's.</param>
    /// <param name="rise">What of <paramref name="smooth"/> stands on the ground whatever that is, such as a steep volcano, in metres: a lake shapes what is
    /// beneath, so it rises out of the water as it is.</param>
    [HotPath]
    public double Height(ref Place place, double strength, double smooth, double noise, in YoungRanges.Here young, out RiverWater river, double grid = 0, double rise = 0)
    {
        var water = Dry;
        river = RiverWater.None;
        var byRiver = 0.0;
        if (!place.Lakes.IsNone)
        {
            // Before the hills are made: what they stand on goes under the lake's level or over it, and near a shore they are low.
            var (own, strong) = (smooth, strength);
            byRiver = place.IsNear ? Ease((LandKeeps - place.Least) / (LandKeeps - 300)) : 0;
            (smooth, strength) = place.Lakes.Ground(smooth - rise, strength, byRiver);
            smooth += rise;
            noise = smooth + (strong > 0 ? (noise - own) * (strength / strong) : 0);
        }

        smooth /= _size;
        if (Share == 0 && !place.IsNear)
        {
            return OnDryHills(place, strength / _size, smooth, noise / _size, young) * _size;
        }

        // A lake's own level counts there and no sea's, and dry low ground has none (LakeField.Near.Sea).
        var sea = place.Lakes.IsNone ? _sea : double.IsFinite(place.Lakes.Stands) ? double.NegativeInfinity : place.Lakes.Sea / _size ?? _sea;
        var hills = new Hill(this, place, strength / _size, smooth, young);
        var height = hills.Height(sea, out var walls, out var inSea);
        if (Share < 1)
        {
            // Beside a river it is water's all the same.
            var own = Math.Max(Share, place.IsNear ? Ease((1_600 - place.Least) / 1_200) : 0);

            // Two kinds of hills that know nothing of each other are only 0.7 times as rough half and half. These weights keep 0.9.
            var share = own * (2 - own);

            // Mountains don't ask what made the hills: they stand in full on any.
            height = smooth + (((noise / _size) - smooth) * ((1 - own) * hills.Kept)) + ((height - smooth) * share) + (walls * (1 - share));
        }

        var inBed = 0.0;
        if (!place.Lakes.Beds.IsNone)
        {
            // Level to a foot or so, whatever hills and valleys would be.
            var ripples = Math.Clamp(Ripples * (place.Noise[0] + place.Noise[1]), -MostRipples, MostRipples) * _size;
            height = (place.Lakes.Filled((height * _size) - rise, byRiver, ripples, out inBed) + rise) / _size;
        }

        if (place.IsNear)
        {
            var shaped = AtWater(ref place, height, ref water, out var nearest, out var isOne);
            height += shaped * (1 - inSea);

            // Beside a river the ground may lie lower than its water, behind a bank: that doesn't fill.
            water = water > height && !place.IsIn ? height - UnderGround : water;

            // In the sea its width goes on to its end, though it has no bank and no level of its own there: from afar samples lie kilometres apart, and a line
            // that stopped at the shore would be drawn up to the last of them on land.
            river = (nearest.Of is null ? default : isOne || grid <= 0 ? AsBoth(LineOf(place.Desk!, nearest, place.Direction, grid * _radius)) : Both(ref place, nearest, grid)) with { Level = water * _size };
        }

        if (!place.Lakes.IsNone)
        {
            river = river with { Lake = double.IsFinite(place.Lakes.Stands) ? place.Lakes.Stands : null, LakeFrozen = place.Lakes.FrozenShare, IsInLake = place.Lakes.Weight >= LakeField.Shore, LakeBed = place.Lakes.BedAt(height * _size, inBed) };
        }

        if (place.Lakes.Sea is { } level)
        {
            river = river with { Sea = level };
        }

        return height * _size;
    }

    // Where water made nothing, mountains stand on hills of noise.
    private double OnDryHills(in Place place, double strength, double smooth, double noise, in YoungRanges.Here young)
    {
        var tall = Tall(strength, smooth);
        return !young.IsAny || smooth <= 0 || tall <= YoungRanges.From ? noise
            : smooth + ((noise - smooth) * YoungRanges.HillsKept(tall, young))
                + YoungRanges.Height(place.Direction, place.Direction * _radius, young, tall, double.MaxValue, 0, default, _key);
    }

    // How far the rivers are and what they are like, all near stretches together, nearer ones more: so nothing jumps where two are equally near.
    private void LookAtRivers(RiverStretches.Desk desk, RiverStretches.Tile tile, int count, ref Place place)
    {
        var (zero, one) = (Vector256<float>.Zero, Vector256<float>.One);
        var at = (place.Direction - tile.Middle) * _radius;
        var nearest = Vector256.Create(1e9f);
        var groups = desk.RowsOf(tile);
        for (var k = 0; k < count; k++)
        {
            var group = desk.Which[k];
            var away = RiverStretches.Distance(groups, group, at, out var along);
            (desk.Away[group], desk.Along[group]) = (away, along);
            nearest = Vector256.Min(nearest, away);
        }

        var first = 1e9f;
        for (var lane = 0; lane < 8; lane++)
        {
            first = Math.Min(first, nearest[lane]);
        }

        place.Least = Math.Max(0, first);
        if (place.Least >= Reach)
        {
            return;
        }

        (place.IsNear, place.Desk, place.Tile, place.Count) = (true, desk, tile, count);
        var together = Vector256.Create((float)(1 / (Together + (TogetherShare * place.Least))));
        var beside = Vector256.Create(1 / 90f);
        var least = Vector256.Create(first);
        var (ux, uy, uz) = (Vector256.Create((float)place.Direction.X), Vector256.Create((float)place.Direction.Y), Vector256.Create((float)place.Direction.Z));
        var (px, py, pz) = (Vector256.Create((float)at.X), Vector256.Create((float)at.Y), Vector256.Create((float)at.Z));
        var (all, levels, widths, banks, turns, aways) = (zero, zero, zero, zero, zero, zero);
        var (sx, sy, sz, own, ownLevels, steeps, floors) = (zero, zero, zero, zero, zero, zero, zero);
        for (var k = 0; k < count; k++)
        {
            var group = desk.Which[k];
            var away = desk.Away[group];
            var beyond = away - least;
            var weight = Vector256.Max(zero, one - (beyond * together));
            if (weight == zero)
            {
                continue;
            }

            var rows = groups.Slice(group * RiverStretches.Rows, RiverStretches.Rows);
            weight *= weight;
            weight *= weight;
            weight *= rows[RiverStretches.Length];
            var along = desk.Along[group];
            var level = rows[RiverStretches.Level] + (rows[RiverStretches.Falls] * along);
            var close = Vector256.Max(zero, one - (beyond * beside));
            close *= close * rows[RiverStretches.Length];
            own += close;
            ownLevels += close * level;

            var (wx, wy, wz) = (rows[RiverStretches.Way], rows[RiverStretches.Way + 1], rows[RiverStretches.Way + 2]);
            var (x, y, z) = (px - rows[0] - (wx * along), py - rows[1] - (wy * along), pz - rows[2] - (wz * along));
            var unit = one / (away + rows[RiverStretches.Half] + Vector256.Create(0.01f));
            var side = (x * ((uy * wz) - (uz * wy))) + (y * ((uz * wx) - (ux * wz))) + (z * ((ux * wy) - (uy * wx)));
            var turn = side * unit * (rows[RiverStretches.Turn] + (rows[RiverStretches.Turns] * along)) / rows[RiverStretches.Length];
            all += weight;
            levels += weight * level;
            widths += weight * rows[RiverStretches.Width];
            banks += weight * rows[RiverStretches.Banks];
            steeps += weight * rows[RiverStretches.Steep];
            floors += weight * rows[RiverStretches.Floor];
            turns += weight * turn;
            aways += weight * Vector256.Max(zero, away);
            unit *= weight;
            sx += x * unit;
            sy += y * unit;
            sz += z * unit;
        }

        var sums = Sums(all, levels, widths, banks, turns, aways, sx, sy);
        var more = Sums(sz, ownLevels, own, steeps, floors, zero, zero, zero);
        var per = 1.0 / sums[0];
        (place.Level, place.Width, place.Banks) = (sums[1] * per, sums[2] * per, sums[3] * per);
        (place.Turn, place.Mean) = (sums[4] * per, sums[5] * per);
        place.Away = new double3(sums[6] * per, sums[7] * per, more[0] * per);
        place.OwnLevel = (double)more[1] / more[2];
        if (!place.Lakes.IsNone)
        {
            (place.Level, place.OwnLevel) = (place.Way.Of(place.Level), place.Way.Of(place.OwnLevel));
        }

        (place.Steep, place.Floor) = (more[3] * per, more[4] * per);
    }

    // How much higher or lower the rivers' beds and banks make a place.
    private double AtWater(ref Place place, double height, ref double water, out Nearest nearest, out bool isOne)
    {
        nearest = new Nearest(null, 0, float.MaxValue);
        isOne = true;
        var (desk, tile) = (place.Desk!, place.Tile!);
        var rows = desk.RowsOf(tile);
        var whose = desk.WhoseOf(tile);
        var (heavy, sum) = (Vector256.CreateScalar(0.01f), Vector256<float>.Zero);
        var (within, own, levels) = (Vector256<float>.Zero, Vector256<float>.Zero, Vector256<float>.Zero);
        for (var k = 0; k < place.Count; k++)
        {
            var group = desk.Which[k];
            var away = desk.Away[group];
            for (var lanes = Vector256.LessThanOrEqual(away, rows[(group * RiverStretches.Rows) + RiverStretches.Beyond]).ExtractMostSignificantBits(); lanes != 0; lanes &= lanes - 1)
            {
                var lane = System.Numerics.BitOperations.TrailingZeroCount(lanes);
                if (desk.BendAt(_rivers!, place.Small, (whose[group].Node, whose[group].First + lane), place.Direction, away[lane], out var groups) is { } bend)
                {
                    // By what counts here, and not by what this thread happens to have laid out.
                    var before = nearest.Of;
                    var counts = AtPieces(bend, desk.PiecesOf(bend), groups, (place.Direction - bend.Middle) * _radius, (float)height, place.Way, ref heavy, ref sum, ref within, ref own, ref levels, ref nearest);
                    isOne &= !counts || before is null || before.River == bend.River;
                }
            }
        }

        // Where two rivers' waters or two bends of one lie over each other, the level goes over from one to the other: no water has a step.
        var (weight, inWater) = (Sum(heavy), Sum(within));
        place.IsIn = inWater > 0;
        if (place.IsIn)
        {
            water = height + (Sum(own) / inWater);
        }
        else if (weight > 0.02f)
        {
            water = height + (Sum(levels) / (weight - 0.01f));
        }

        return (double)Sum(sum) / weight;
    }

    // Whether any of them counts.
    private static bool AtPieces(
        RiverStretches.Bend bend, ReadOnlySpan<Vector256<float>> pieces, ulong groups, double3 at, float height, LakeWay lake, ref Vector256<float> heavy, ref Vector256<float> sum, ref Vector256<float> within, ref Vector256<float> own, ref Vector256<float> levels, ref Nearest nearest)
    {
        var (zero, one) = (Vector256<float>.Zero, Vector256<float>.One);
        var (px, py, pz) = (Vector256.Create((float)at.X), Vector256.Create((float)at.Y), Vector256.Create((float)at.Z));
        var (banks, deep, ground) = (Vector256.Create(bend.Banks), Vector256.Create(bend.Deep / bend.Half), Vector256.Create(height));
        var (fades, fadesOver) = (Vector256.Create(bend.Bank), Vector256.Create((float)(1 / ((1 - ValleyShape.BankWhole) * bend.Bank))));
        var counts = false;
        for (var k = 0; k < bend.Count; k++)
        {
            if ((groups & (1ul << k)) == 0)
            {
                continue;
            }

            var v = pieces.Slice(k * RiverStretches.PieceRows, RiverStretches.PieceRows);
            var (x, y, z) = (px - v[0], py - v[1], pz - v[2]);
            var along = Vector256.Min(one, Vector256.Max(zero, ((x * v[3]) + (y * v[4]) + (z * v[5])) * v[6]));
            (x, y, z) = (x - (v[3] * along), y - (v[4] * along), z - (v[5] * along));
            var far = Vector256.Sqrt((x * x) + (y * y) + (z * z));
            var half = v[10] + (v[11] * along);
            var off = far - half;
            if (Vector256.GreaterThanAll(off, fades))
            {
                continue;
            }

            counts = true;
            if (Vector256.LessThanAny(off, Vector256.Create(nearest.Off)))
            {
                for (var lane = 0; lane < 8; lane++)
                {
                    nearest = off[lane] < nearest.Off ? new Nearest(bend, (k * 8) + lane, off[lane]) : nearest;
                }
            }

            // Metres over the ground as it was. The bed is a parabola, as much shallower as it is wider than usual; a bank leads from the water to that ground, no steeper than earth holds.
            var level = v[7] + (v[8] * along);
            level = (lake.IsAny ? Vector256.Max((level * lake.Times) + Vector256.Create(lake.Plus), (level * lake.TimesUp) + Vector256.Create(lake.PlusUp)) : level) - ground;
            var isIn = Vector256.LessThan(off, zero);
            var beside = Vector256.Max(off, zero);
            var share = far / half;
            var bed = level - (deep * half * (v[12] + (v[13] * along)) * (one - (share * share)));
            var low = level + (Vector256.Min(beside, Vector256.Create(2f)) * 0.1f) - (Vector256.Max(zero, beside - Vector256.Create(25f)) * 0.4f);
            var high = level + (banks * 1.3f) + (Vector256.Max(zero, beside - Vector256.Create(4f)) * 0.6f);
            var dry = Vector256.Min(high, Vector256.Max(low, level - (level * Eased(beside / (banks * 5f)))));

            var inside = one - (Vector256.Min(off, zero) / 0.3f);
            var outside = beside + Vector256.Create(0.3f);
            var weight = v[9] * Vector256.ConditionalSelect(isIn, inside * inside / 0.09f, Eased((fades - beside) * fadesOver) / (outside * outside));
            sum += weight * Vector256.ConditionalSelect(isIn, bed, dry);
            heavy += weight;

            // From nothing at its water's edge.
            var inWater = isIn & (v[9] * ((off * off) + Vector256.Create(1e-4f)));
            within += inWater;
            own += inWater * level;
            levels += weight * level;
        }

        return counts;
    }

    // How a place that is drawn on a grid lies to the rivers near it: to one of each kind, so that two which join are both whole, each right into the
    // other's water. The one is on its last way into another river there and the other isn't (LiquidSample.IsJoining), which every reach says by
    // itself. Two of one kind near each other can't both be: the places drawn between would take turns to go by the one and the other. So a place goes
    // by the wider one as far from it as such places may lie apart over half a square, the root of 2 of their grid: the wider river stays whole, and
    // the other one's line ends there. Most triangles with numbers of both are steeper than a river's own then, and show no water (water.slang).
    private RiverWater Both(ref Place place, in Nearest nearest, double grid)
    {
        var (desk, tile, own, step) = (place.Desk!, place.Tile!, nearest.Of!, grid * _radius);
        var most = Math.Sqrt(2) * step * _size;
        var rows = desk.RowsOf(tile);
        var whose = desk.WhoseOf(tile);
        var line = LineOf(desk, nearest, place.Direction, step);
        var (through, joining) = (default(Kind), default(Kind));
        Add(line, own.River);
        for (var k = 0; k < place.Count; k++)
        {
            var group = desk.Which[k];
            var away = desk.Away[group];
            for (var lanes = Vector256.LessThanOrEqual(away, rows[(group * RiverStretches.Rows) + RiverStretches.Beyond]).ExtractMostSignificantBits(); lanes != 0; lanes &= lanes - 1)
            {
                var lane = System.Numerics.BitOperations.TrailingZeroCount(lanes);
                if (desk.BendAt(_rivers!, place.Small, (whose[group].Node, whose[group].First + lane), place.Direction, away[lane], out var groups) is not { } bend
                    || bend.River == own.River)
                {
                    continue;
                }

                // As near as its banks reach: what lies farther off this thread knows only if it has laid it out for another place.
                var near = NearestOf(bend, desk.PiecesOf(bend), groups, (place.Direction - bend.Middle) * _radius);
                if (near.Off <= bend.Bank)
                {
                    Add(LineOf(desk, near, place.Direction, step), bend.River);
                }
            }
        }

        var (one, two) = line.IsJoining ? (joining, through) : (through, joining);
        return one.Line with
        {
            IsJoining = line.IsJoining,
            OtherAcross = two.Line.Across,
            OtherWidth = two.Line.Width,
            OtherInside = two.Line.Inside,
            Narrow = one.Narrow.Side,
            OtherNarrow = two.Narrow.Side,
            IsCrowded = one.IsCrowded,
            IsOtherCrowded = two.IsCrowded,
        };

        void Add(in RiverWater found, int river)
        {
            if (found.IsJoining || found.IsBoth)
            {
                joining.Add(found, river, most);
            }

            if (!found.IsJoining || found.IsBoth)
            {
                through.Add(found, river, most);
            }
        }
    }

    // A single river where it goes over from one kind to the other: there it is of both.
    private static RiverWater AsBoth(in RiverWater line) =>
        line.IsBoth ? line with { OtherAcross = line.Across, OtherWidth = line.Width, OtherInside = line.Inside } : line;

    // The rivers of one kind near a place.
    private struct Kind
    {
        // The one the place goes by.
        public RiverWater Line;
        public Ranked Narrow;
        public bool IsCrowded;

        public void Add(in RiverWater found, int river, double most)
        {
            IsCrowded |= Narrow.IsRiver && Narrow.River != river;
            Narrow = Narrow.OrNarrower(found, river);
            if (Line.Width == 0 || IsWiderNear(found, Line, most) || (!IsWiderNear(Line, found, most) && Beside(found) < Beside(Line)))
            {
                Line = found;
            }
        }

        private static bool IsWiderNear(in RiverWater one, in RiverWater two, double most) => one.Width > two.Width && Math.Abs(one.Across) <= most;

        private static double Beside(in RiverWater river) => Math.Abs(river.Across) - (river.Width / 2);
    }

    // The narrowest river of one kind so far. Of a river's bends the one that lies nearest; of two as narrow the same one at every place.
    private readonly record struct Ranked(RiverWater Line, int River)
    {
        public bool IsRiver => Line.Width != 0;

        public RiverSide Side => new(Line.Across, Line.Width);

        public Ranked OrNarrower(in RiverWater other, int river)
        {
            var isBetter = !IsRiver || (river == River ? Math.Abs(other.Across) - (other.Width / 2) < Math.Abs(Line.Across) - (Line.Width / 2) : (other.Full, river).CompareTo((Line.Full, River)) < 0);
            return isBetter ? new Ranked(other, river) : this;
        }
    }

    // The piece of a stretch whose water is nearest, by the same numbers as in AtPieces.
    private static Nearest NearestOf(RiverStretches.Bend bend, ReadOnlySpan<Vector256<float>> pieces, ulong groups, double3 at)
    {
        var nearest = new Nearest(bend, 0, float.MaxValue);
        var (px, py, pz) = (Vector256.Create((float)at.X), Vector256.Create((float)at.Y), Vector256.Create((float)at.Z));
        for (var k = 0; k < bend.Count; k++)
        {
            if ((groups & (1ul << k)) == 0)
            {
                continue;
            }

            var v = pieces.Slice(k * RiverStretches.PieceRows, RiverStretches.PieceRows);
            var (x, y, z) = (px - v[0], py - v[1], pz - v[2]);
            var along = Vector256.Min(Vector256<float>.One, Vector256.Max(Vector256<float>.Zero, ((x * v[3]) + (y * v[4]) + (z * v[5])) * v[6]));
            (x, y, z) = (x - (v[3] * along), y - (v[4] * along), z - (v[5] * along));
            var off = Vector256.Sqrt((x * x) + (y * y) + (z * z)) - (v[10] + (v[11] * along));
            for (var lane = 0; lane < 8; lane++)
            {
                nearest = off[lane] < nearest.Off ? new Nearest(bend, (k * 8) + lane, off[lane]) : nearest;
            }
        }

        return nearest;
    }

    // How a place lies to the piece of river whose water is nearest. Past the river's first or last place its width runs out at both sides'
    // pace, so that nothing drawn between points on either side goes on there. Into another river it goes straight on first, for as many of the
    // grid's places as a triangle may reach and no farther than that one is wide: else its line would end before it is there.
    private RiverWater LineOf(RiverStretches.Desk desk, in Nearest nearest, double3 direction, double step)
    {
        var bend = nearest.Of!;
        var pieces = System.Runtime.InteropServices.MemoryMarshal.Cast<Vector256<float>, float>(desk.PiecesOf(bend).Slice((nearest.Piece / 8) * RiverStretches.PieceRows, RiverStretches.PieceRows));
        var lane = nearest.Piece % 8;
        var way = new double3(pieces[(3 * 8) + lane], pieces[(4 * 8) + lane], pieces[(5 * 8) + lane]);
        var off = ((direction - bend.Middle) * _radius) - new double3(pieces[lane], pieces[8 + lane], pieces[(2 * 8) + lane]);
        var along = double3.Dot(off, way) * pieces[(6 * 8) + lane];
        var past = along < 0 && bend.IsFirst && nearest.Piece == 0 ? -along : along > 1 && nearest.Piece == bend.Last ? along - 1 : 0;
        var on = past > 0 && along > 1 && bend.Into > 0 ? Math.Min(past, Math.Min(1.5 * step, bend.Into) / way.Length()) : 0;
        past -= on;
        off -= way * (Math.Clamp(along, 0, 1) + on);
        var side = double3.Dot(double3.Cross(way, off), direction);
        var last = bend.Last >= 0 ? bend.Last : bend.Steps - 1;
        var width = (2 * (pieces[(10 * 8) + lane] + (pieces[(11 * 8) + lane] * Math.Clamp(along, 0, 1)))) - (2 * past * way.Length());

        // Where it goes over to the other kind it is of both, for as far as a triangle may reach, twice as wide a grid's too, and its bends beside.
        var turns = nearest.Piece + Math.Clamp(along, 0, 1) - bend.Turns;
        return new RiverWater(Dry, (float)(Math.CopySign(off.Length(), side) * _size), (float)(width * _size), turns > 0)
        {
            IsBoth = Math.Abs(turns) <= ((MostAcross * step) + (2 * bend.Course.Swings)) * bend.Course.PerMetre,
            Full = bend.Half,
            Inside = (float)Math.Clamp(TurnAt(pieces, lane, Math.Min(7, last - (nearest.Piece - lane)), Math.Clamp(along, 0, 1), direction) * Math.Sign(side) * width / StrongBend, -1, 1),
        };
    }

    // By how much the river turns there for each metre of its way, more than 0 to the left: from the pieces before and after, as far as they are of the
    // same eight, which are laid out together.
    private static double TurnAt(ReadOnlySpan<float> pieces, int lane, int last, double along, double3 up)
    {
        var (before, after) = (lane > 0 ? Turn(pieces, lane - 1, up) : double.NaN, lane < last ? Turn(pieces, lane, up) : double.NaN);
        return double.IsNaN(before) ? (double.IsNaN(after) ? 0 : after) : double.IsNaN(after) ? before : before + ((after - before) * along);

        static double Turn(ReadOnlySpan<float> pieces, int at, double3 up)
        {
            // Over the length of both.
            var over = Math.Sqrt(pieces[(6 * 8) + at] * pieces[(6 * 8) + at + 1]);
            return double3.Dot(double3.Cross(WayOf(pieces, at), WayOf(pieces, at + 1)), up) * over * Math.Sqrt(over);
        }

        static double3 WayOf(ReadOnlySpan<float> pieces, int at) => new(pieces[(3 * 8) + at], pieces[(4 * 8) + at], pieces[(5 * 8) + at]);
    }

    private static Vector256<float> Eased(Vector256<float> t)
    {
        t = Vector256.Min(Vector256<float>.One, Vector256.Max(Vector256<float>.Zero, t));
        return t * t * (Vector256.Create(3f) - t - t);
    }

    // The piece of river whose water's edge is nearest, and how far that is; 0 at the edge, less in the water.
    private readonly record struct Nearest(RiverStretches.Bend? Of, int Piece, float Off);

    /// <summary>What <see cref="Look"/> found. In metres of a body of Earth's cells.</summary>
    internal struct Place
    {
        internal double3 Direction;

        // To the nearest river, 0 in it; the mean of the near ones; and the mean unit way from them.
        internal double Least;
        internal double Mean;
        internal double3 Away;
        internal bool IsNear;

        // Whether it lies in a river's water.
        internal bool IsIn;

        // The near rivers' level, and the nearest one's own.
        internal double Level;
        internal double OwnLevel;
        internal double Width;
        internal double Banks;
        internal double Turn;
        internal double Steep;
        internal double Floor;
        internal Vector256<float> Noise;
        internal (double3 First, double3 Second) Slopes;
        // The lakes near, and what they make of a river's level: so many times it and so much more.
        internal LakeField.Near Lakes;
        internal LakeWay Way;
        internal RiverCells? Small;
        internal RiverStretches.Desk? Desk;
        internal RiverStretches.Tile? Tile;
        internal int Count;
    }

    // The ground before the rivers' own banks.
    private readonly ref struct Hill
    {
        private readonly RiverField _of;
        private readonly ref readonly Place _place;
        private readonly double _smooth;

        // The hills' height here, less where the smooth ground lies near the sea's level; and how rugged they are, 0 to 1.
        private readonly double _tall;
        private readonly double _rough;

        // How high they were before mountains took their place, and how much of those there is: none unless they stand here.
        private readonly double _hills;
        private readonly YoungRanges.Here _young;

        // How high the noise makes a hill, about 1, and how that rises.
        private readonly double _top;
        private readonly double3 _topRises;

        public Hill(RiverField of, in Place place, double strength, double smooth, in YoungRanges.Here young)
        {
            (_of, _smooth) = (of, smooth);
            _place = ref place;
            _tall = Tall(strength, smooth);
            if (young.IsAny && smooth > 0 && _tall > YoungRanges.From)
            {
                (_hills, _young) = (_tall, young);
                _tall *= Kept;
            }

            _rough = Math.Clamp(_tall / 160, 0.06, 1);

            // Round tops, and dry valleys where the noise passes nought.
            double first = place.Noise[0], second = place.Noise[1];
            var (a, b) = (Math.Sqrt((first * first) + RoundBroad), Math.Sqrt((second * second) + RoundNear));
            _top = (TopBroad * a) + (TopNear * b) - TopLess;
            _topRises = (place.Slopes.First * (TopBroad * first / a)) + (place.Slopes.Second * (TopNear * second / b));
        }

        /// <summary>How much of the hills is left where mountains stand.</summary>
        public double Kept => _young.IsAny ? YoungRanges.HillsKept(_hills, _young) : 1;

        /// <summary>The ground, how much of its height are <see cref="YoungRanges"/>, and how far it is the sea's floor, 0 to 1.</summary>
        /// <remarks>Beside a river the ground is no lower than that, out to its valley's end. Where without the river there would be sea that made a tongue of
        /// land around it, and it ended in the middle of its tip (#678). So where it has the sea's level the ground is what it is without a river.</remarks>
        public double Height(double sea, out double walls, out double inSea)
        {
            walls = 0;
            ref readonly var place = ref _place;
            var open = Foot(_smooth, _tall) + (_tall * (Base + Crest + (Own * _top)));

            // Over into open land by the mean way to the rivers near, which is Reach too where the nearest is so far off. By the nearest alone it
            // would turn over halfway between two rivers, and valleys may lie hundreds of metres under open land there: a knife's edge.
            inSea = place.IsNear ? Ease((sea - open) / SeaDeep) * (1 - Ease((place.OwnLevel - sea) / OverSea)) : 0;
            var leaves = place.IsNear ? Math.Max(Ease((place.Mean - Reach + Ends) / Ends), inSea) : 1;
            var (height, rise, stands) = (open, 1.0, _tall * (Base + Crest + (Own * _top)));
            var up = _topRises * (_tall * Own);
            var push = FirstGullies(leaves, out var along, out var sideways);
            if (place.IsNear)
            {
                var valley = Valley(push * along);
                height = valley.Height + ((open - valley.Height) * leaves);
                var slope = ((place.Away + (sideways * push)) * valley.Slope) + (_topRises * (_tall * valley.Rise * Own));
                up = slope + ((up - slope) * leaves);
                stands = valley.Stands + ((stands - valley.Stands) * leaves);
                rise = valley.Rise + ((1 - valley.Rise) * leaves);
            }

            if (_young.IsAny)
            {
                var at = place.Direction * _of._radius;
                walls = YoungRanges.Height(
                    place.Direction, at, _young, _hills, place.IsNear ? place.Least : double.MaxValue, 0.5 * place.Width, place.Away, _of._key);
                height += walls;
            }

            // Walls have ribs of their own, down to as fine ones.
            var gullies = _young.IsAny ? 1 - YoungRanges.Taken(_hills, _young) : 1;
            height += gullies <= 0 ? 0 : gullies * Gullies(up, stands);
            double fine = (Fine118 * place.Noise[4]) + (Fine57 * place.Noise[5]) + (Fine27 * place.Noise[6]) + (Fine13 * place.Noise[7]);
            return height + (Math.Min(_tall * FineOfHills, FineHills) * fine * (FineOnFloor + (FineOnSlope * rise)));
        }

        // How many metres the first gullies push the hills' foot to and fro, so that spurs reach into the floor.
        private double FirstGullies(double leaves, out double along, out double3 rises)
        {
            ref readonly var place = ref _place;
            (along, rises) = (0, default);
            var lead = (_topRises * (_tall * 0.25)) + (place.Away * (0.5 * (1 - leaves)));
            lead -= place.Direction * double3.Dot(lead, place.Direction);
            var length = lead.Length();
            if (length > 1e-6)
            {
                along = Stripes(place.Direction * _of._radius, double3.Cross(place.Direction, lead * (1 / length)), FirstGully, 1, _of._key, out rises);
            }

            var between = place.IsNear ? Math.Max(Ease(place.Away.Length() * 1.4), leaves) : 1;
            return _rough * Push * Ease(length * 6) * Ease(place.Least / 160) * between;
        }

        // Beside a river: its floor, the slope up from it, and crests farther off.
        private (double Height, double Rise, double Stands, double Slope) Valley(double pushed)
        {
            ref readonly var place = ref _place;
            double broad = place.Noise[2], near = place.Noise[3];

            // Close to a river its own distance counts, farther off the mean one.
            var far = Ease((place.Least - 120) / 500);
            var from = Math.Max(0, place.Least + ((place.Mean - (Added + (AddedShare * place.Least)) - place.Least) * far));
            var width = place.Width;
            var turn = Math.Clamp(place.Turn * 900, -1, 1) * Ease(1 - (from / 1500));

            var calm = 1 / (1 + (_tall / Calm));
            var wide = Ease(width / Wide) * Ease(_tall / WideHills);
            var steep = (1 + ((place.Steep - 1) * calm)) * Vary(place.Noise[0], SideVaries * calm) * Steep * (1 + (WideSteep * wide));
            var plain = (FloorShare * width) + ValleyShape.Floor;
            var floor = plain * Math.Max(0.08, 1 + (EdgeBroad * broad) + (EdgeNear * near) + (EdgeTurn * turn)) * place.Floor;
            var span = Math.Max(Span + (SpanShare * width), _tall * SpanOfHills) * Math.Max(0.45, 1 + (0.7 * broad) + (0.4 * turn));
            var edge = EdgeFine * _rough * ((90 * near) + (45 * place.Noise[4]) + (25 * place.Noise[5])) * Ease(from / 80);
            var x = Math.Max(0, from + pushed + edge - floor);

            var begins = x / (x + Begins);
            var up = x * begins;
            var rise = 1 - DetMath.Exp(-(up * steep / span));
            var slope = steep / span * (1 - rise) * (begins * (2 - begins));

            // The floor: the bank, a low step, and a little higher towards the hills.
            var flat = place.OwnLevel + ((place.Level - place.OwnLevel) * far) + (place.Banks * (1 + (0.6 * Ease(from / (40 + width)))))
                + ((1 + (0.01 * width)) * Ease((from - (plain * (0.75 + (0.5 * broad)))) / (45 + (0.3 * width)))) + (0.004 * Math.Min(from, 1500));

            // Between two rivers close to each other nothing rises.
            var thin = 1 - ((1 - Ease((place.Away.Length() - 0.4) * 2)) * (1 - Ease((place.Least - Thin) / ThinWay)));
            // A deep cut takes as long a way up as it is deep, or it would have walls.
            var over = Math.Max(Foot(_smooth, _tall), flat) - flat;
            var lift = Ease(x / Math.Max(Math.Max(LeastLift, Lift / Math.Sqrt(steep)), Math.Min(over * LiftOfDepth, Reach))) * thin;
            var crest = x * steep;
            var falls = DetMath.Exp(-(crest * crest) / (CrestWay * CrestWay));
            var stands = (1 + (WideTall * wide)) * _tall * ((rise * (Base + (Own * _top))) + (Crest * (1 - falls))) * thin;
            var ridged = Crest * 2 * crest * steep / (CrestWay * CrestWay) * falls;

            // Beside a river that lies higher than the hills' foot they would stand over all the land around, like a rim.
            var full = _tall * (Base + Crest + (Own * _top));
            var left = (Foot(_smooth, _tall) + full - flat) / Math.Max(1, full);
            left = 0.5 * (left + LeastStands + Math.Sqrt(((left - LeastStands) * (left - LeastStands)) + StandsRound));
            left = 0.5 * (left + 1 - Math.Sqrt(((left - 1) * (left - 1)) + StandsRoundTop));
            stands *= left;
            return (flat + (over * lift) + stands, rise, stands, _tall * left * ((slope * (Base + (Own * _top))) + ridged));
        }

        // Finer gullies run down whatever slope the coarser ones left, so they branch off them.
        private double Gullies(double3 up, double stands)
        {
            var direction = _place.Direction;
            var at = direction * _of._radius;
            var (width, deep, height) = (Gully, GullyDeep, 0.0);
            up -= direction * double3.Dot(up, direction);

            // None under the sea.
            var dry = Ease((_smooth + 260) / 220);
            for (var k = 0u; k < 3; k++)
            {
                var slope = up.Length();
                if (slope < 1e-4)
                {
                    break;
                }

                var stripes = Stripes(at, double3.Cross(direction, up * (1 / slope)), width, 2 + k, _of._key, out var rises);
                var size = deep * (0.45 + (0.55 * _rough)) * width / (2 * Math.PI) * slope * (slope / (slope + 0.03)) / (1 + (0.8 * slope));
                stands = Math.Max(stands * dry, 0.01);
                size *= stands / (stands + (2.5 * size));
                height += size * (stripes - 0.3);
                up += rises * (size * 0.5);
                up -= direction * double3.Dot(up, direction);
                (width, deep) = (width * GullyNarrower, deep * GullyLess);
            }

            return height;
        }
    }
}

/// <summary>A river's water at a place, in metres.</summary>
/// <param name="Level">As high as it stands, above the sea; <see cref="RiverField.Dry"/> where no river is near.</param>
/// <param name="Across">How far the place lies from the middle of the nearest river, above 0 on its left.</param>
/// <param name="Width">That river's, from bank to bank: 0 where none is near. Past its first or last place it runs out, on to below 0.</param>
/// <param name="IsJoining">As <see cref="LiquidSample.IsJoining"/>.</param>
/// <param name="OtherAcross">As <see cref="LiquidSample.OtherAcross"/>.</param>
/// <param name="OtherWidth">As <see cref="LiquidSample.OtherWidth"/>.</param>
internal readonly record struct RiverWater(double Level, float Across, float Width, bool IsJoining = false, float OtherAcross = 0, float OtherWidth = 0)
{
    /// <summary>The narrowest of this river's kind near, and of the other kind (<see cref="LiquidSample.Narrowest"/>).</summary>
    public RiverSide Narrow { get; init; }

    public RiverSide OtherNarrow { get; init; }

    /// <summary><see cref="LiquidSample.Inside"/>, of both.</summary>
    public float Inside { get; init; }

    public float OtherInside { get; init; }

    /// <summary>Whether it is so near to where the river goes over from one kind to the other that it counts as both.</summary>
    public bool IsBoth { get; init; }

    /// <summary>Whether more than one is near of each.</summary>
    public bool IsCrowded { get; init; }

    public bool IsOtherCrowded { get; init; }

    /// <summary>Half the width of the piece it was read from at its widest, in the field's own metres: to tell the narrower one, as the width runs out
    /// at an end.</summary>
    public float Full { get; init; }

    /// <summary>How high a lake stands that has a say there, with water or under its shore, or where it would in a dry bed; null for none.</summary>
    public double? Lake { get; init; }

    /// <summary>As <see cref="LiquidSample.FrozenShare"/>, of that lake.</summary>
    public float LakeFrozen { get; init; }

    /// <summary>Whether the place lies in that lake but for islands, not on its shore.</summary>
    public bool IsInLake { get; init; }

    /// <summary>As <see cref="LiquidSample.LakeBed"/>.</summary>
    public float? LakeBed { get; init; }

    /// <summary>What counts in place of the sea's level where the land keeps the sea from low ground (<see cref="LakeField.Near.Sea"/>); null elsewhere.</summary>
    public double? Sea { get; init; }

    /// <summary>The level of all liquid there: the lake's where there is one, also one that lies below the sea's level, else the higher of the river's and
    /// the sea's.</summary>
    /// <param name="sea">The sea's.</param>
    public double Highest(double sea) => Lake ?? Math.Max(Level, Sea ?? sea);

    /// <summary>No river is near.</summary>
    public static RiverWater None => new(RiverField.Dry, 0, 0);
}
