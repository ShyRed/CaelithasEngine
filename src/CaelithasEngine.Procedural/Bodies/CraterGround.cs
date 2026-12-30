using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Noise;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A body's craters on its ground (<see cref="CraterField"/>).</summary>
/// <remarks>
/// <para>
/// Craters add to the ground, and a younger one clears away what older ones of its size and smaller had made there. Of a much larger one it
/// takes nothing: it lies on that one's floor or wall. So nothing has to know how high the ground stood when one fell.
/// </para>
/// <para>
/// Who asks about a place looks at those of a small block of ground around it, and each thread keeps the blocks it used last. A block's list comes from that
/// of the block two levels above it, and only the kinds too narrow for that one are looked for anew. The lists only save time: whichever block a
/// place is asked in, it finds the same craters in the same order.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class CraterGround
{
    // A block of a level lists all wider than this share of it. So a block of eight steps lists all that such a grid shows.
    private const double Listed = 3.0 / 8;

    // A grid this fine shows them as they are, in metres: that of the level things are placed on.
    private const double Fine = SurfaceScatter.MaxNodeSide / SurfaceChunk.Quads;

    // Waves of the noises that break a crater's rim, its terraces and its peaks, on the way to its rim.
    private const double Bays = 2;
    private const double Blocks = 5;
    internal const double Crags = 7;
    private const double UsualCrag = 0.25;

    // Where in the one noise the finer two are read.
    private static readonly double3 Beside = new(17, 5, 11);
    private static readonly double3 Beyond = new(3, 29, 8);

    // The least error said, in metres: a young rim is sharper than any grid, by a millimetre or so where the points lie some cm apart.
    private const double Least = 0.002;

    // How many lie over each other at a place at most; what is more is left out, the narrowest first. There are some five.
    private const int MostAtPlace = 64;

    private static long _made;

    [ThreadStatic]
    private static Room? _room;

    private readonly CraterField _field;
    private readonly NoiseKey _noise;
    private readonly CraterRoughness? _rough;
    private readonly double _radius;

    // The first kind each level's blocks list, and the first level whose blocks list all.
    private readonly int[] _firsts = new int[NodeId.MaxLevel + 1];
    private readonly int _finest;
    private readonly long _number = Interlocked.Increment(ref _made);

    /// <param name="asked">What there is to be.</param>
    /// <param name="seed">The body's.</param>
    public CraterGround(in CraterParameters asked, Seed seed)
    {
        (_field, _radius, _noise) = (new CraterField(asked, seed), asked.Radius, NoiseKey.From(seed.Derive("craters").Derive("broken")));
        _rough = asked.Shape.Roughness > 0 ? new CraterRoughness(asked, seed.Derive("craters").Derive("rough")) : null;
        _finest = -1;
        for (var level = 0; level < _firsts.Length; level++)
        {
            _firsts[level] = _field.FirstOver(Listed * SideOf(level));
            _finest = _finest < 0 && _firsts[level] == 0 ? level : _finest;
        }

        All = new HeightRange(_field.MostPinned.Low - _field.Deepest[^1], _field.MostPinned.High + _field.Highest[^1]);
    }

    /// <summary>Bounds on what they add anywhere, in metres.</summary>
    public HeightRange All { get; }

    /// <summary>Those of a body; null where it asks for none.</summary>
    public static CraterGround? Of(in BodyRecipe recipe) => ParametersOf(new BodyInput(recipe)) is { } asked ? new CraterGround(asked, recipe.Seed) : null;

    /// <summary>What a body asks for, with what it leaves open worked out; null for none.</summary>
    public static CraterParameters? ParametersOf(BodyInput body)
    {
        var asked = body.Recipe.Landforms;
        var (age, shape) = (asked.ResurfacingAge ?? OwnAge(body), asked.Craters);
        if (((age <= 0 || shape.Amount <= 0) && !HasPin(asked)) || IsWet(body))
        {
            return null;
        }

        // Air breaks up what would dig a hole of some 20 m for each bar.
        var largest = shape.Largest ?? (CraterField.MostShare * body.Recipe.Radius);
        var smallest = Math.Min(largest, shape.Smallest ?? Math.Max(CraterShape.LeastSmallest, 20 * body.Nature.Pressure));
        return new CraterParameters(
            age, shape, asked.Pins, CraterWear.Of(body.Nature, shape), body.Recipe.Radius, body.Nature.Gravity * 9.82, smallest, largest);
    }

    /// <summary>Whether a body asks for craters that it can't have.</summary>
    public static bool LeavesOut(BodyInput body) => IsWet(body) && (body.Recipe.Landforms.ResurfacingAge > 0 || HasPin(body.Recipe.Landforms));

    private static bool HasPin(in Landforms asked)
    {
        foreach (var pin in asked.Pins)
        {
            if (pin.Kind == LandformKind.Crater)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>How deep all of a body's craters can go together at most, in metres, so that hills and craters stay within half the radius.</summary>
    public static double RoomOf(BodyInput body) => ParametersOf(body) is { Age: > 0 } asked ? 0.5 * asked.Largest : 0;

    /// <summary>How old a body's ground is by itself, in millions of years: plates make it new, thin air wears it, a small dead one keeps all.</summary>
    public static double OwnAge(BodyInput body) =>
        IsWet(body) ? 0 : body.Recipe.Tectonics.Style != TectonicStyle.None ? 500 : body.Nature.Pressure > 0 ? 3_700 : 4_000;

    /// <summary>Whether a body has a sea or rain. Then it has no craters for now: its rivers and shores know nothing of them, and would run
    /// through them.</summary>
    public static bool IsWet(BodyInput body) =>
        body.Nature.OceanShare > 0 || (body.Recipe is { Rainfall: > 0, RainFactor: > 0 } && body.Nature.Pressure >= BodyNature.TriplePoint);

    /// <summary>How far a level's grid can miss the craters, in metres: about one point in 10,000 lies farther off.</summary>
    /// <param name="level">The level.</param>
    public double ErrorOn(int level)
    {
        // Measured on bodies of 300 and 1,737 km. A rim lies between two points, and a grid that shows all as it is meets it as sharp as it is.
        var step = SideOf(level) / SurfaceChunk.Quads;
        var coarse = Math.Max(0, step - Fine);
        var off = coarse > 0 ? 0.2 * step : step * Math.Min(0.12, 0.085 * step);
        return Math.Max(Least, Math.Max(off, _field.MostHidden(coarse)));
    }

    /// <summary>All from a width on, pinned ones too: some 5,000 of 20 km and more on a body like the Moon. For a search, never for a Frame.</summary>
    /// <param name="width">In metres.</param>
    public IEnumerable<Crater> From(double width)
    {
        var (all, count) = (new Crater[256], 0);
        _field.GatherPins(new double3(0, 0, 1), 2, ref all, ref count);
        _field.Gather(new double3(0, 0, 1), 2, _field.FirstOver(width), _field.Kinds, ref all, ref count);
        return all.Take(count).Where(crater => crater.Width >= width);
    }

    /// <summary>What they add at a place, in metres.</summary>
    /// <param name="place">A unit direction.</param>
    /// <param name="grid">Between the points of the grid it is for, as a chord; 0 for the ground itself.</param>
    /// <param name="slope">How that changes, per unit of direction.</param>
    [HotPath]
    [SkipLocalsInit]
    public double Rise(double3 place, double grid, out double3 slope)
    {
        var room = _room ?? Take();
        var coarse = Math.Max(0, (grid * _radius) - Fine);
        ref var block = ref BlockAt(room, place, coarse);
        ReadOnlySpan<Crater> near = block.Craters;
        var (count, clearing) = (0, 0);
        CraterRoughness.Found found = default;
        var isFound = false;
        Span<Part> parts = stackalloc Part[MostAtPlace];
        Span<int> clear = stackalloc int[MostAtPlace];
        ReadOnlySpan<Spot> spots = block.Spots.AsSpan(0, block.Count);
        for (var k = 0; k < spots.Length; k++)
        {
            ref readonly var spot = ref spots[k];
            var away = place - spot.At;
            var square = SphereWays.Square(away);
            if (square >= spot.Square || count == MostAtPlace)
            {
                continue;
            }

            ref readonly var crater = ref near[k];
            var shown = Crater.ShownOn(crater.Width, coarse);
            if (shown <= 0)
            {
                continue;
            }

            var far = Math.Sqrt(square);
            ref var part = ref parts[count];
            (part.Crater, part.Shown, part.Far, part.Away) = (k, shown, far, away);

            // Per chord; the way out from its middle.
            var x = far * crater.PerWay;
            if (x < Crater.ClearsTo)
            {
                part.Cleared = shown * Crater.Cleared(x, out var clears);
                part.ClearedSlope = far > 0 ? away * (shown * crater.PerWay / far) * clears : default;
                clear[clearing++] = count;
            }

            count++;
        }

        // Of the few that clear anything here, the younger ones thin out what each other one adds.
        var sum = 0.0;
        slope = default;
        for (var i = 0; i < count; i++)
        {
            ref readonly var own = ref parts[i];
            var (left, lost) = (1.0, default(double3));
            foreach (var k in clear[..clearing])
            {
                ref readonly var other = ref parts[k];
                if (near[other.Crater].Over(near[own.Crater]) is not (> 0 and var over))
                {
                    continue;
                }

                var stays = 1 - (other.Cleared * over);
                lost = (lost * stays) - (other.ClearedSlope * (over * left));
                left *= stays;
            }

            // Wiped out by something younger: nothing is left to work out.
            if (left == 0 && lost == default)
            {
                continue;
            }

            var rise = RiseOf(room, near[own.Crater], own, place, coarse, ref found, ref isFound, out var riseSlope);
            sum += rise * left;
            slope += (riseSlope * left) + (lost * rise);
        }

        return sum;
    }

    // What one adds at a place, whatever lies over it.
    private double RiseOf(Room room, in Crater crater, in Part part, double3 place, double coarse, ref CraterRoughness.Found found, ref bool isFound, out double3 slope)
    {
        var (x, shown) = (part.Far * crater.PerWay, part.Shown);
        var outward = part.Far > 0 ? part.Away * (shown * crater.PerWay / part.Far) : default;
        if (x >= Crater.BrokenTo || crater.BrokenOn(coarse) is not (> 0 and var broken))
        {
            var round = shown * crater.Rise(x, coarse, out var rises);
            slope = outward * rises;
            return round;
        }

        var (wide, narrow) = (Bays * crater.PerWay, Blocks * crater.PerWay);
        var bay = GradientNoise.Sample(_noise, place * wide, out var bayBy);
        var (shift, shiftBy) = (0.0, default(double3));
        if (crater.HasBlocksAt(x, coarse))
        {
            shift = GradientNoise.Sample(_noise, (place * narrow) + Beside, out shiftBy);
        }

        var (thin, crag, melted, cragBy) = (Crags * crater.PerWay, 0.0, 0.0, default(double3));
        if (crater.HasPeaksAt(x))
        {
            crag = GradientNoise.Sample(_noise, (place * thin) + Beyond, out cragBy);
            var held = Crater.ShownOn(0.5 * crater.Width / Crags, coarse);
            (crag, cragBy, melted) = (crag * held, cragBy * held, (1 - held) * UsualCrag * UsualCrag);
        }

        var rise = shown * crater.Rise(x, coarse, broken, bay, shift, crag, melted, out var along, out var byBay, out var byBlock, out var byCrag);
        slope = (outward * along) + (bayBy * (shown * wide * byBay)) + (shiftBy * (shown * narrow * byBlock)) + (cragBy * (shown * thin * byCrag));
        if (_rough is null || !crater.IsRough || shown * crater.RoughAt(x, broken, bay, shift, crag, melted, out along, out byBay, out byBlock, out byCrag) is not (> 0 and var rough))
        {
            return rise;
        }

        ref var shares = ref room.SharesOf(part.Crater);
        if (shares.Number != _number || shares.Coarse != coarse || shares.Width != crater.Width || shares.Age != crater.Age)
        {
            (shares.Number, shares.Coarse, shares.Width, shares.Age) = (_number, coarse, crater.Width, crater.Age);
            shares.IsAny = _rough.Shares(crater, coarse, out shares.Heights, out shares.Rounds);
        }

        if (!shares.IsAny)
        {
            return rise;
        }

        if (!isFound)
        {
            (found, isFound) = (_rough.At(place), true);
        }

        var ridges = _rough.Rise(found, shares.Heights, shares.Rounds, out var ridgesBy);
        slope += (ridgesBy * rough) + (((outward * along) + (bayBy * (shown * wide * byBay)) + (shiftBy * (shown * narrow * byBlock)) + (cragBy * (shown * thin * byCrag))) * ridges);
        return rise + (rough * ridges);
    }

    /// <summary>Bounds on what they add in a Node: those as wide as it one by one, and room for all that are narrower.</summary>
    /// <param name="node">The Node.</param>
    /// <param name="centre">Its middle.</param>
    /// <param name="reach">From there to its farthest place, as a chord.</param>
    [HotPath]
    [SkipLocalsInit]
    public HeightRange Range(NodeId node, double3 centre, double reach)
    {
        var room = _room ?? Take();
        ref var block = ref BlockOf(room, HomeOf(node));
        ReadOnlySpan<Crater> near = block.Craters.AsSpan(0, block.Count);
        var first = _field.FirstOver(SideOf(node.Level));

        // Of the half grid, the coarser of the two that are drawn.
        var coarse = Math.Max(0, (2 * SideOf(node.Level) / SurfaceChunk.Quads) - Fine);
        var (low, high) = (-_field.Deepest[first], _field.Highest[first]);
        CraterRoughness.Found found = default;
        var isFound = false;
        Span<Bound> bounds = stackalloc Bound[MostAtPlace];
        var count = 0;
        for (var k = 0; k < near.Length; k++)
        {
            ref readonly var crater = ref near[k];
            if (crater.Kind < first)
            {
                continue;
            }

            var far = Math.Sqrt(SphereWays.Square(centre - crater.At));
            if (far >= crater.Reach + reach)
            {
                continue;
            }

            var (from, to) = (Math.Max(0, far - reach) * crater.PerWay, (far + reach) * crater.PerWay);
            var (least, most) = crater.IsBroken && from < Crater.BrokenTo ? RangeOf(crater, centre, reach, from, to, coarse) : crater.Range(from, to, coarse);
            if (_rough is not null && crater.IsRough && crater.IsBroken && from < Crater.BrokenTo)
            {
                if (!isFound)
                {
                    (found, isFound) = (_rough.At(centre), true);
                }

                var (rough, off) = RoughOf(crater, centre, reach, 0.5 * (from + to), 0.5 * (to - from), coarse);
                var (down, up) = _rough.Range(found, reach, crater, coarse);
                var (smooth, roughest) = (Math.Max(0, rough - off), Math.Min(crater.Roughest, rough + off));
                (least, most) = (least + (down * (down < 0 ? roughest : smooth)), most + (up * (up > 0 ? roughest : smooth)));
            }

            if (count == MostAtPlace)
            {
                (low, high) = (low + Math.Min(0, least), high + Math.Max(0, most));
                continue;
            }

            ref var bound = ref bounds[count++];
            (bound.Crater, bound.Low, bound.High) = (k, least, most);
            (bound.MostCleared, bound.LeastCleared) = (Crater.Cleared(from, out _), Crater.Cleared(to, out _));
        }

        bounds = bounds[..count];
        for (var i = 0; i < bounds.Length; i++)
        {
            ref readonly var own = ref bounds[i];
            var (least, most) = (1.0, 1.0);
            for (var k = 0; k < bounds.Length; k++)
            {
                ref readonly var other = ref bounds[k];
                if (other.MostCleared > 0 && near[other.Crater].Over(near[own.Crater]) is > 0 and var over)
                {
                    (least, most) = (least * (1 - (over * other.MostCleared)), most * (1 - (over * other.LeastCleared)));
                }
            }

            low += Math.Min(own.Low * least, own.Low * most);
            high += Math.Max(own.High * least, own.High * most);
        }

        return new HeightRange(low, high);
    }

    // Once for each thread.
    private static Room Take() => _room = new Room();

    // How rough it is at a Node's middle, and how much that can change within.
    private (double Rough, double Off) RoughOf(in Crater crater, double3 centre, double reach, double x, double way, double coarse)
    {
        // Any roughness may lie in a Node that is a good part of the crater, and on a grid that shows less of its terraces it lies elsewhere.
        if (way > 0.05 || crater.BrokenOn(coarse) < crater.BrokenOn(0))
        {
            return (0, double.PositiveInfinity);
        }

        var per = crater.PerWay;
        var hasPeaks = crater.HasPeaksAt(x - way);
        var bay = GradientNoise.Sample(_noise, centre * (Bays * per));
        var block = GradientNoise.Sample(_noise, (centre * (Blocks * per)) + Beside);
        var crag = hasPeaks ? GradientNoise.Sample(_noise, (centre * (Crags * per)) + Beyond) : 0;
        var changes = GradientNoise.MaxSlope * per * reach;
        return (crater.RoughAt(x, crater.BrokenOn(0), bay, block, crag, 0, out _, out _, out _, out _), crater.RoughChange(x - way, way, Bays * changes, Blocks * changes, Crags * changes));
    }

    // Of one with terraces: their noises at the middle, and how far they can change from there.
    private (double Low, double High) RangeOf(in Crater crater, double3 centre, double reach, double from, double to, double coarse)
    {
        var way = crater.PerWay;
        return crater.Range(from, to, coarse, Near(Bays * way, default), Near(Blocks * way, Beside), crater.HasPeaksAt(from) ? Near(Crags * way, Beyond) : default);

        (double Low, double High) Near(double waves, double3 offset)
        {
            var (value, off) = (GradientNoise.Sample(_noise, (centre * waves) + offset), GradientNoise.MaxSlope * waves * reach);
            return (Math.Max(-GradientNoise.MaxValue, value - off), Math.Min(GradientNoise.MaxValue, value + off));
        }
    }

    private double SideOf(int level) => Math.PI / 2 * _radius / (1L << level);

    // The block above a Node's own: its list has all as wide as the Node, and serves all four parts of it.
    private NodeId HomeOf(NodeId node)
    {
        var up = Math.Max(Math.Min(node.Level, 1), node.Level - _finest);
        return new NodeId(node.Face, node.Level - up, node.X >> up, node.Y >> up);
    }

    // The block used last does for all within its ball, whichever block they lie in: to find that takes as long as half of all else.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref Block BlockAt(Room room, double3 place, double coarse)
    {
        ref var last = ref room.Last;
        if (last.Number == _number && last.Node.Level == LevelFor(room, coarse) && SphereWays.Square(place - last.Centre) < last.Within)
        {
            return ref last;
        }

        var node = CubeSphere.NodeAt(place, LevelFor(room, coarse));
        ref var block = ref BlockOf(room, node);
        room.Use(node);
        return ref block;
    }

    // The coarsest blocks that list all a grid shows.
    private int LevelFor(Room room, double coarse)
    {
        if (room.Number == _number && room.Coarse == coarse)
        {
            return room.Level;
        }

        var level = 0;
        if (coarse <= 0)
        {
            level = _finest;
        }
        else
        {
            var first = _field.FirstOver(Crater.NarrowestOn(coarse));
            while (level < _finest && _firsts[level] > first)
            {
                level++;
            }
        }

        (room.Number, room.Coarse, room.Level) = (_number, coarse, level);
        return level;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref Block BlockOf(Room room, NodeId node)
    {
        ref var block = ref room.BlockOf(node);
        if (block.Number != _number || block.Node != node)
        {
            Fill(room, node, ref block);
        }

        return ref block;
    }

    // The blocks above lie in rows of their own, so filling them never takes this one's place.
    private void Fill(Room room, NodeId node, ref Block block)
    {
        var centre = RockyGround.Centre(node, out var reach);
        (block.Centre, block.Within) = (centre, reach * reach);
        reach *= 1.000_001;
        block.Number = 0;
        block.Count = 0;
        block.Craters ??= new Crater[16];
        var to = _field.Kinds;
        if (node.Level >= 2)
        {
            ref var above = ref BlockOf(room, node.Parent.Parent);
            foreach (ref readonly var crater in above.Craters.AsSpan(0, above.Count))
            {
                var limit = crater.Reach + reach;
                if (SphereWays.Square(crater.At - centre) < limit * limit)
                {
                    if (block.Count == block.Craters.Length)
                    {
                        Array.Resize(ref block.Craters, 2 * block.Count);
                    }

                    block.Craters[block.Count++] = crater;
                }
            }

            to = _firsts[node.Level - 2];
        }
        else
        {
            _field.GatherPins(centre, reach, ref block.Craters, ref block.Count);
        }

        _field.Gather(centre, reach, _firsts[node.Level], to, ref block.Craters, ref block.Count);
        if (block.Spots is null || block.Spots.Length < block.Count)
        {
            block.Spots = new Spot[block.Craters.Length];
        }

        for (var k = 0; k < block.Count; k++)
        {
            ref readonly var crater = ref block.Craters[k];
            block.Spots[k] = new Spot { At = crater.At, Square = crater.Reach * crater.Reach };
        }

        (block.Number, block.Node) = (_number, node);
    }

    private struct Part
    {
        public int Crater;
        public double Shown;
        public double Far;
        public double3 Away;
        public double Cleared;
        public double3 ClearedSlope;
    }

    private struct Share
    {
        // All that they depend on: a slot may have been another crater's.
        public long Number;
        public double Coarse;
        public float Width;
        public float Age;

        public bool IsAny;
        public Vector512<double> Heights;
        public Vector512<double> Rounds;
    }

    private struct Bound
    {
        public int Crater;
        public double Low;
        public double High;
        public double MostCleared;
        public double LeastCleared;
    }

    // Where one lies and how far it reaches, squared: all that a place needs to pass by it.
    private struct Spot
    {
        public double3 At;
        public double Square;
    }

    private struct Block
    {
        public long Number;
        public NodeId Node;

        // All within this of its middle, squared, may use its list.
        public double3 Centre;
        public double Within;
        public Crater[] Craters;
        public Spot[] Spots;
        public int Count;
    }

    // What one thread keeps, also when the body is gone: for each level the last blocks it used, 16 beside each other along a face and 2 rows of
    // them. A Surface Chunk is made row by row, so its own never push each other out.
    private sealed class Room
    {
        private const int Along = 16;
        private const int Rows = 2;

        private readonly Block[] _blocks = new Block[(NodeId.MaxLevel + 1) * Rows * Along];

        // How high each ridge stands in the craters asked last, on the grid asked for: the same for all places of a Surface Chunk.
        private readonly Share[] _shares = new Share[8];

        // The grid asked for last, and its blocks' level.
        public long Number;
        public double Coarse;
        public int Level;

        private int _last;

        // The block a place was asked in last; another may have taken its room since.
        public ref Block Last => ref _blocks[_last];

        public ref Block BlockOf(NodeId node) => ref _blocks[IndexOf(node)];

        public ref Share SharesOf(int crater) => ref _shares[crater & 7];

        public void Use(NodeId node) => _last = IndexOf(node);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int IndexOf(NodeId node) => (((node.Level * Rows) + (node.Y & (Rows - 1))) * Along) + (node.X & (Along - 1));
    }
}
