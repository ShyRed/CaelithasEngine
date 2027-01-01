using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Lakes in the ground: which are near a place, how far inside or outside it lies, and how ground and rivers go over into them.</summary>
/// <remarks>
/// <para>
/// A lake is a level and the cells it covers, whoever says which: the coarse map's lakes, a region's hollows, a crater's floor. Each counts at a
/// place by the smooth weights of its cells there (<see cref="BodyField.CellsAt"/>), 1 far inside and 0 a cell and a half away. Its shore is where
/// that is <see cref="Shore"/>, so shores run smoothly over the grid.
/// </para>
/// <para>
/// <b>Two lakes never touch:</b> at least one dry cell lies between. A flood finds them so, and <see cref="HeldWaters.MayBeWet"/> keeps beds so. So where one's level holds, no other one has a say,
/// and nothing has to be picked.
/// </para>
/// <para>
/// <b>A dry bed</b> (<see cref="Beds"/>) is laid in the same way: cells and the height rivers come down to. Its ground is a flat floor just above that,
/// and lakes lie in it.
/// </para>
/// <para>Immutable, and any thread may ask. A place far from every lake costs one look at a bit.</para>
/// </remarks>
[Deterministic]
[GameplayOutput]
internal sealed class LakeField
{
    /// <summary>The weight at a lake's shore, but for hills. Under a half, so that cells that touch at a corner only are one water; a cell alone still
    /// has 0.56 in its middle.</summary>
    public const double Shore = 0.42;

    /// <summary>From this weight on a river that comes from the lake or goes there has its level, and all ground but its bed lies above that outside.</summary>
    public const double Holds = 0.34;

    // Where a river that isn't the lake's own comes to its shore so many metres lower or higher, on a body of Earth's cells, the lake gives way: over a
    // gorge it would have run out long ago. And how much a cell counts at such a place to be one of those it gives up.
    private const double Gorge = 5;
    private const double Counts = 0.04;

    // From here on one that only passes, but lower than the lake, is lifted, so that the lake isn't open to it.
    private const double Lifts = 0.24;

    /// <summary>Below this one smooth ground goes back to its own.</summary>
    public const double Free = 0.14;

    // How high smooth ground stands over the level where the hold ends, and how deep below it lies in the middle, in metres of a body of Earth's
    // cells. Outside that is one in sixty.
    private const double Bank = 80;
    private const double Floor = 40;

    // How high a dry bed stands over its water, or over where its rivers end, in the same metres: a lake that rises by as much covers all of it. And how much
    // shallower than others a lake in one is.
    private const double Dry = 0.5;

    // Where the ground would stand so many metres over a bed's lake, the floor has come to its whole height: some hundred metres from the shore.
    private const double Slope = 4;

    // How much the ground's own height counts for where a bed or its lake ends, in metres to each side: against that stand the bank and the floor of all lakes. So
    // the edge follows the ground within a cell of where the cells have it, and hills make islands.
    private const double Own = 50;

    // From this weight on only the cells count. And below the other one the bank stands higher than any ground could lie lower.
    private const double OwnTo = Shore + 0.25;
    private const double OwnFrom = 0.13;
    private const double Shallower = 0.9;

    // How strong the noise may be right at a shore, which makes bays and islands of some metres; and how deep hills reach under the smooth ground
    // for each metre of it, with their gullies.
    private const double AtShore = 17;
    private const double HillsReach = 0.82;

    // By this weight of dry low ground the sea's level has gone under all of it.
    private const double SinksOver = 0.02;

    private const int PageSide = BakeRegions.Fineness;

    private readonly BodyGrid _grid;
    private readonly double[] _levels;
    private readonly float[]? _frozen;
    private readonly double _size;
    private readonly int _pages;

    // Bits for the pages of cells that lie in a lake or beside one, some sixteen for each: two pages may share one, and then a place without a lake
    // costs a full look. So a region's few lakes take no more room than they need. And the lake of each cell in the pages that have any.
    private readonly ulong[] _near;
    private readonly int _shift;
    private readonly Dictionary<int, short[]> _lakes = [];
    private readonly Dictionary<NodeId, (double Lowest, double Highest)> _nodes = [];

    // Cells of its own that hold no water after all.
    private HashSet<int>? _gone;

    // Whether these are beds and not lakes.
    private bool _isDry;
    private LakeField? _beds;

    // The low ground about basins under the sea's level, by a level under all of it.
    private LakeField? _dryLow;

    /// <param name="grid">The whole body's cells that the lakes are given in.</param>
    /// <param name="levels">Each lake's level, in metres above the sea.</param>
    /// <param name="cells">The cells each covers, by its place in <paramref name="levels"/>.</param>
    /// <param name="size">Metres of the body for one of a body of Earth's cells (<see cref="RiverField.Size"/>).</param>
    /// <param name="frozen">For how much of the year each is frozen, 0 to 1; null for never.</param>
    /// <exception cref="ArgumentException">More lakes than there is room for, or a cell in two of them.</exception>
    public LakeField(BodyGrid grid, double[] levels, IEnumerable<(int Cell, int Lake)> cells, double size, float[]? frozen = null)
    {
        if (levels.Length > short.MaxValue)
        {
            throw new ArgumentException($"Expected at most {short.MaxValue} lakes, but got {levels.Length}. Split them over several fields.", nameof(levels));
        }

        (_grid, _levels, _frozen, _size, _pages) = (grid, levels, frozen, size, grid.Size / PageSide);
        var (near, pages) = (new HashSet<int>(), new List<int>());
        var last = System.Numerics.BitOperations.Log2((uint)grid.Size);
        var nodes = new List<NodeId>();
        foreach (var (cell, lake) in cells)
        {
            var (face, x, y) = grid.Place(cell);
            var page = PageOf(face, x, y, out var at);
            if (!_lakes.TryGetValue(page, out var held))
            {
                _lakes.Add(page, held = new short[PageSide * PageSide]);
            }

            if (held[at] != 0 && held[at] != lake + 1)
            {
                throw new ArgumentException($"Cell {cell} is in lakes {held[at] - 1} and {lake}. A cell has one level.", nameof(cells));
            }

            held[at] = (short)(lake + 1);

            // Over a face's edge the cells beside lie turned, so they are asked for and not worked out. Reads near a cube corner reach a cell more.
            for (var j = -2; j <= 2; j++)
            {
                for (var i = -2; i <= 2; i++)
                {
                    if (BodyGrid.Number(face, x + i, y + j, grid.Size) is >= 0 and var beside)
                    {
                        var (f, u, v) = grid.Place(beside);
                        var other = PageOf(f, u, v, out _);
                        if (near.Add(other))
                        {
                            pages.Add(other);
                        }

                        Join(new NodeId(f, last, u, v), levels[lake], levels[lake]);
                    }
                }
            }
        }

        var bits = Math.Max(6, System.Numerics.BitOperations.Log2((uint)Math.Max(1, pages.Count)) + 5);
        (_near, _shift) = (new ulong[1 << (bits - 6)], 32 - bits);
        foreach (var page in pages)
        {
            var bit = BitOf(page);
            _near[bit / 64] |= 1UL << (bit % 64);
        }

        // Level by level upwards: a Node's own are all there once the first of the next coarser level comes.
        for (var k = 0; k < nodes.Count; k++)
        {
            if (nodes[k].Level > 0)
            {
                var (lowest, highest) = _nodes[nodes[k]];
                Join(nodes[k].Parent, lowest, highest);
            }
        }

        _nodes.TrimExcess();
        _lakes.TrimExcess();

        void Join(NodeId node, double lowest, double highest)
        {
            ref var held = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_nodes, node, out var isThere);
            held = isThere ? (Math.Min(held.Lowest, lowest), Math.Max(held.Highest, highest)) : (lowest, highest);
            if (!isThere)
            {
                nodes.Add(node);
            }
        }
    }

    /// <summary>The lakes every Bake Region holds, on fine cells: where rivers end and begin.</summary>
    /// <param name="map">The body's coarse map.</param>
    /// <param name="waters">Its waters.</param>
    /// <param name="size">As for the constructor.</param>
    /// <param name="lapse">Colder by this with each metre of height.</param>
    public static LakeField Of(BodyMap map, HeldWaters waters, double size, double lapse) => Of(map, waters, BedsOf(waters, BodyGrid.Whole(map.Grid.Size * BakeRegions.Fineness), size), size, lapse);

    /// <summary>The same with <see cref="BedsOf"/> worked out before.</summary>
    public static LakeField Of(BodyMap map, HeldWaters waters, LakeField? beds, double size, double lapse)
    {
        var fine = BodyGrid.Whole(map.Grid.Size * BakeRegions.Fineness);
        var (levels, cells) = (new List<(int Lake, double Level)>(), new List<(int, int)>());
        foreach (var water in waters.LakeWaters)
        {
            foreach (var cell in water.Cells)
            {
                cells.Add((cell, levels.Count));
            }

            if (water.Cells.Count > 0)
            {
                levels.Add((water.Lake, water.Level));
            }
        }

        return new LakeField(fine, [.. levels.Select(one => one.Level)], cells, size, FrozenOf(map, levels, lapse)) { Beds = beds, _dryLow = DryLowOf(fine, waters.DryPieces, size) };
    }

    // For how much of the year the air over each is colder than 0 °C, by the mean of its cells of the map.
    private static float[] FrozenOf(BodyMap map, List<(int Lake, double Level)> levels, double lapse)
    {
        var years = levels.Select(one => one.Lake).Distinct().ToDictionary(lake => lake, _ => (Sum: default(double3), Cells: 0));
        var frozen = new float[levels.Count];
        if (map.Find<float>(Climate.ClimateStage.Temperature) is not { } mean || levels.Count == 0)
        {
            return frozen;
        }

        var (cosine, sine, lakes) = (map.Layer<float>(Climate.ClimateStage.Cosine), map.Layer<float>(Climate.ClimateStage.Sine), map.Layer<int>(DrainageStage.Lake));
        for (var cell = 0; cell < map.Grid.Count; cell++)
        {
            if (lakes[cell] >= 0 && years.TryGetValue(lakes[cell], out var before))
            {
                years[lakes[cell]] = (before.Sum + new double3(mean[cell], cosine[cell], sine[cell]), before.Cells + 1);
            }
        }

        for (var lake = 0; lake < frozen.Length; lake++)
        {
            var (sum, cells) = years[levels[lake].Lake];
            var year = sum * (1.0 / cells);
            frozen[lake] = LakeStage.FrozenShareOf(year.X - Climate.BodyClimate.Freezing - (lapse * Math.Max(0, levels[lake].Level)), year.Y, year.Z);
        }

        return frozen;
    }

    private static LakeField? DryLowOf(BodyGrid fine, IReadOnlyList<(double Level, List<int> Cells)> pieces, double size) => pieces.Count == 0 ? null
        : new(fine, [.. pieces.Select(piece => piece.Level)], pieces.SelectMany((piece, k) => piece.Cells.Select(cell => (cell, k))), size);

    /// <summary>The flat beds of dry basins, as <see cref="HeldWaters.IsInBed"/> has them; null for none.</summary>
    /// <param name="waters">The body's waters.</param>
    /// <param name="fine">Its fine cells.</param>
    /// <param name="size">As for the constructor.</param>
    public static LakeField? BedsOf(HeldWaters waters, BodyGrid fine, double size) => waters.Beds.Count == 0 ? null
        : new(fine, [.. waters.Beds.Select(bed => (double)bed.Ends)], waters.Beds.SelectMany((bed, k) => bed.Cells.Select(cell => (cell, k))), size) { Brims = [.. waters.Beds.Select(bed => (double)bed.Brim)] };

    /// <summary>Its cells along a face.</summary>
    public int Size => _grid.Size;

    /// <summary>The dry basins' beds, laid as lakes are, each by the height rivers end at in it (<see cref="BedsOf"/>); null for none. Its lakes may
    /// lie in them.</summary>
    public LakeField? Beds
    {
        get => _beds;
        init => _beds = value?.AsBeds();
    }

    private LakeField AsBeds()
    {
        var beds = (LakeField)MemberwiseClone();
        beds._isDry = true;
        return beds;
    }

    /// <summary>Of beds how high water stood in each when there was most, no lower than its level; null for as high as today.</summary>
    public double[]? Brims { get; init; }

    /// <summary>Cells of another field's lakes that hold no water where this one counts too; null for none.</summary>
    public HashSet<int>? GoneOfOthers { get; init; }

    /// <summary>The same lakes and beds without some of their cells.</summary>
    /// <remarks>What a lake keeps its bed keeps too: a lake lies in its bed everywhere.</remarks>
    public LakeField Without(HashSet<int> cells, HashSet<int> ofBeds)
    {
        ofBeds.RemoveWhere(cell => LakeOf(cell) >= 0 && !cells.Contains(cell));
        var less = (LakeField)MemberwiseClone();
        (less._gone, less._beds) = (cells, _beds?.Without(ofBeds, []));
        return less;
    }

    /// <summary>The cells that lakes give up to rivers which come to their shores and aren't theirs.</summary>
    /// <remarks>By the lakes as they were for every river, so it doesn't matter which comes first, nor who else asks.</remarks>
    /// <param name="rivers">The rivers. Those that end or begin in a lake have its level at its shore (<see cref="RiverNetwork.MeetLakes"/>).</param>
    /// <param name="lakesAt">The lakes near a place.</param>
    /// <param name="ofBeds">Asks for the beds' cells instead.</param>
    /// <param name="grid">The whole body's fine cells.</param>
    /// <param name="size">As for the constructor.</param>
    /// <param name="isNear">Whether a lake may be near a cell (<see cref="IsNear"/>): only rivers from such a cell or to one are looked at.</param>
    public static HashSet<int> GivenUp(RiverNetwork rivers, Func<double3, Near> lakesAt, BodyGrid grid, double size, Func<int, bool> isNear, bool ofBeds = false)
    {
        // A few places first, and those between two of them only where one comes near enough that they could count.
        const int Few = 8, Between = 16;
        const double Close = Lifts / 3;
        var gone = new HashSet<int>();
        Span<double> parts = stackalloc double[Between];
        Span<double3> places = stackalloc double3[Between];
        Span<double> first = stackalloc double[Few];
        Span<double> near = stackalloc double[Few];
        for (var k = 0; k < Few; k++)
        {
            first[k] = (double)k / (Few - 1);
        }

        Span<int> cells = stackalloc int[BodyField.MostCells];
        Span<double> weights = stackalloc double[BodyField.MostCells];
        for (var node = 0; node < rivers.Nodes; node++)
        {
            if (rivers.DownOf(node) is not (>= 0 and var down) || !(isNear(rivers.CellOf(node)) || isNear(rivers.CellOf(down))))
            {
                continue;
            }

            var reach = rivers.Reach(node);
            reach.Lay(first, places);
            for (var k = 0; k < Few; k++)
            {
                near[k] = lakesAt(places[k]).Of(ofBeds).Weight;
            }

            for (var part = 0; part < Few - 1; part++)
            {
                if (Math.Max(near[part], near[part + 1]) < Close)
                {
                    continue;
                }

                for (var k = 0; k < Between; k++)
                {
                    parts[k] = first[part] + ((first[part + 1] - first[part]) * k / (Between - 1));
                }

                reach.Lay(parts, places);
                for (var k = 0; k < Between; k++)
                {
                    Look(reach, parts[k], places[k], cells, weights);
                }
            }
        }

        return gone;

        void Look(in RiverReach reach, double part, double3 place, Span<int> cells, Span<double> weights)
        {
            var lake = lakesAt(place).Of(ofBeds);
            if (lake.IsNone || lake.Weight < Lifts)
            {
                return;
            }

            var level = reach.LevelAt(part);
            if (level < lake.Nearest - (Gorge * size) || (lake.Weight >= Holds && level > lake.Nearest + (Gorge * size)))
            {
                var count = BodyField.CellsAt(grid, place, cells, weights);
                for (var cell = 0; cell < count; cell++)
                {
                    if (weights[cell] >= Counts)
                    {
                        gone.Add(cells[cell]);
                    }
                }
            }
        }
    }

    /// <summary>Whether one of some cells lies within three of a cell: near enough to change what the lakes are along a river from there.</summary>
    public static bool IsAnyNear(HashSet<int> cells, int cell, BodyGrid grid)
    {
        var (face, x, y) = grid.Place(cell);
        for (var j = -3; j <= 3; j++)
        {
            for (var i = -3; i <= 3; i++)
            {
                if (BodyGrid.Number(face, x + i, y + j, grid.Size) is >= 0 and var beside && cells.Contains(beside))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Whether a lake or a bed can have a say at a place of this cell or beside it, up to half a cell off: one lies within two cells.</summary>
    /// <remarks>Exact, as whoever asks it of all rivers of a body does so to leave nearly all of them out.</remarks>
    public bool IsNear(int cell)
    {
        if (_beds?.IsNear(cell) == true)
        {
            return true;
        }

        var (face, x, y) = _grid.Place(cell);
        var bit = BitOf(PageOf(face, x, y, out _));
        if ((_near[bit / 64] >> (bit % 64) & 1) == 0)
        {
            return false;
        }

        for (var j = -2; j <= 2; j++)
        {
            for (var i = -2; i <= 2; i++)
            {
                if (BodyGrid.Number(face, x + i, y + j, _grid.Size) is >= 0 and var beside && LakeOf(beside) >= 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>What it keeps in memory, about.</summary>
    public long Bytes => (_near.Length * 8L) + (_levels.Length * 8L) + (_lakes.Count * 100L) + (_nodes.Count * 48L) + (_beds?.Bytes ?? 0);

    /// <summary>Between what levels the lakes and beds stand that have a say in a Node; the lowest above the highest where there is none.</summary>
    [HotPath]
    public (double Lowest, double Highest) LevelsIn(NodeId node)
    {
        var finer = node.Level - System.Numerics.BitOperations.Log2((uint)_grid.Size);
        var held = finer <= 0 ? node : new NodeId(node.Face, node.Level - finer, node.X >> finer, node.Y >> finer);
        var own = _nodes.TryGetValue(held, out var levels) ? levels : (Lowest: double.PositiveInfinity, Highest: double.NegativeInfinity);
        return _beds?.LevelsIn(node) is var (lowest, highest) ? (Math.Min(own.Lowest, lowest), Math.Max(own.Highest, highest)) : own;
    }

    /// <summary>The lowest level the sea has in a Node where the land keeps it out (<see cref="Near.Sea"/>); infinity where it has its own.</summary>
    [HotPath]
    public double SeaIn(NodeId node) => _dryLow?.LevelsIn(node).Lowest ?? double.PositiveInfinity;

    /// <summary>How far under the lowest of its lakes' levels a Node's smooth ground and its rivers can lie for them, and how far over the highest.</summary>
    /// <param name="size">As for the constructor.</param>
    public static (double Under, double Over) ReachOf(double size) => (2 * Floor * size, Bank * size);

    /// <summary>How far a grid can lie off what lakes make of smooth ground, beyond what it lies off that itself, in metres.</summary>
    /// <remarks>Their weights are parabolas a cell long, and the steepest of what is eased by them bends by under a hundred times the difference it
    /// leads over, a cell.</remarks>
    /// <param name="spacing">How far apart the grid's points lie, in metres.</param>
    /// <param name="cell">How wide a cell is, in the same.</param>
    /// <param name="differs">How far the ground lies off a level there at most, and a lake's own depth and bank.</param>
    public static double OffOf(double spacing, double cell, double differs) => differs * Math.Min(1, 25 * spacing * spacing / (cell * cell));

    /// <summary>The lakes that have a say at a place.</summary>
    /// <param name="direction">A unit direction.</param>
    [HotPath]
    public Near At(double3 direction)
    {
        var near = default(Near);
        AddTo(ref near, direction);
        return near;
    }

    /// <summary>Adds those that have a say at a place to the ones of another field, whose lakes these never touch.</summary>
    /// <param name="near">Takes them.</param>
    /// <param name="direction">A unit direction.</param>
    /// <param name="others">The field whose <see cref="GoneOfOthers"/> hold no water there; null for none.</param>
    [HotPath]
    public void AddTo(ref Near near, double3 direction, LakeField? others = null)
    {
        _beds?.AddTo(ref near.Beds, direction, others?._beds?.GoneOfOthers);
        _dryLow?.AddTo(ref near.DryLow, direction, gone: null);
        AddTo(ref near.Lakes, direction, others?.GoneOfOthers);
    }

    [HotPath]
    private void AddTo(ref Say near, double3 direction, HashSet<int>? gone)
    {
        var cell = _grid.CellAt(direction);
        var (face, x, y) = _grid.Place(cell);
        var page = PageOf(face, x, y, out _);
        var bit = BitOf(page);
        if ((_near[bit / 64] >> (bit % 64) & 1) == 0)
        {
            return;
        }

        Span<int> cells = stackalloc int[BodyField.MostCells];
        Span<double> weights = stackalloc double[BodyField.MostCells];
        var count = BodyField.CellsAt(_grid, direction, cells, weights);
        for (var k = 0; k < count; k++)
        {
            if (LakeOf(cells[k]) is >= 0 and var lake && _gone?.Contains(cells[k]) != true && gone?.Contains(cells[k]) != true)
            {
                near.Add(this, lake, weights[k]);
            }
        }
    }

    private int LakeOf(int cell)
    {
        var (face, x, y) = _grid.Place(cell);
        return _lakes.TryGetValue(PageOf(face, x, y, out var at), out var held) ? held[at] - 1 : -1;
    }

    private int BitOf(int page) => (int)((uint)page * 2_654_435_769 >> _shift);

    private int PageOf(int face, int x, int y, out int at)
    {
        at = (y % PageSide * PageSide) + (x % PageSide);
        return (((face * _pages) + (y / PageSide)) * _pages) + (x / PageSide);
    }

    private static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - (2 * t));
    }

    // What one lake makes of the ground: from its shore on both sides it goes over into what was there.
    private (double Smooth, double Strength) GroundOf(int lake, double weight, double smooth, double strength, double byRiver)
    {
        var level = _levels[lake];
        if (weight < Shore)
        {
            var rise = _size * Bank * (Shore - weight) / Shore;

            var stands = rise + (Math.Max(0, smooth - level - rise) * OwnAt(weight, byRiver));
            return (level + stands, Math.Min(strength, Math.Max(_size * AtShore, (stands - _size) / HillsReach)));
        }

        // Inside, hills make islands near the shore only.
        var deep = DeepAt(weight);
        deep += Math.Max(0, level - deep - smooth) * Ease((weight - Shore) / 0.3);
        return (level - deep, Math.Min(strength, _size * AtShore * (1 - Ease((weight - Shore) / 0.3))));
    }

    // A bed's ground: how high it is, and how far inside the place lies. inLake: the weight of the water that stands in it today, 0 for none.
    private (double Height, double Inside) FilledOf(int bed, double weight, double height, double byRiver, double inLake, double ripples)
    {
        // Where wetter times had water up to its brim, that much lower water stands today. So the ground within comes down by as much.
        var level = _levels[bed];
        var over = EdgeAt(weight, height - (Brims is { } brims ? brims[bed] : level));
        var inside = -over / (_size * (over > 0 ? Bank : Floor));
        var stands = over + (Math.Max(0, height - level - over) * OwnAt(weight, byRiver));
        var water = inLake > 0 ? EdgeAt(inLake, height - level) : double.PositiveInfinity;

        // No water where the bed's level doesn't hold any more.
        water = weight < Shore ? Math.Max(water, OverAt(weight) - OverAt(Holds)) : water;
        var share = Math.Min(1, water / (_size * Slope));
        var floor = water < 0 ? water * (1 - Shallower) : ((_size * Dry) + ripples) * share;
        return (level + Math.Max(stands, floor), inside);
    }

    // How far a place stands over the edge of a bed or of the lake in it, by both the cells and the ground itself. Farther inside that doesn't count, as in any
    // lake (OwnTo).
    private double EdgeAt(double weight, double over)
    {
        var own = _size * Own * (1 - Ease((weight - Shore) / (OwnTo - Shore)));
        return Math.Clamp(over, -own, own) + OverAt(weight);
    }

    // How much of its own height the ground has outside. Beside a river it keeps that up to the shore, or a river that passes would run on a dam.
    private static double OwnAt(double weight, double byRiver)
    {
        var own = Ease((Shore - weight) / (Shore - Free));
        return own + ((1 - own) * byRiver * Ease((Shore - weight) / (Shore - Holds)));
    }

    // How far a lake's bank stands over its water, or its floor under it, by the cells alone.
    private double OverAt(double weight) => weight < Shore ? _size * Bank * (Shore - weight) / Shore : -DeepAt(weight);

    private double DeepAt(double weight) => _size * Floor * (weight - Shore) / (1 - Shore);

    // How much of its own level a river keeps, and what the lake adds: one that stands higher, and one that stands lower.
    private (double Times, double Plus) RiverOf(int lake, double weight, bool isHigher)
    {
        if (weight > Shore)
        {
            return (0, _levels[lake] - (_isDry ? 0 : 2 * DeepAt(weight)));
        }

        var keeps = isHigher ? Ease((Shore - weight) / (Shore - Holds)) : Ease((Holds - weight) / (Holds - Lifts));
        return (keeps, _levels[lake] * (1 - keeps));
    }

    /// <summary>What lies near a place: lakes, and the beds of dry basins, in which those may lie; <c>default</c> for neither.</summary>
    internal struct Near
    {
        /// <summary>The lakes.</summary>
        public Say Lakes;

        /// <summary>The beds.</summary>
        public Say Beds;

        /// <summary>Low ground about basins under the sea's level that the land keeps from the sea.</summary>
        public Say DryLow;

        /// <summary>What counts there in place of the sea's level: one under all ground where the land keeps the sea out, else null.</summary>
        /// <remarks>It sinks from the sea's own over the first kilometres, 20 m in the first 200 m on Earth. Where a hollow lies right at the edge, deeper
        /// than was known when that was laid (<see cref="LowGround"/>), its water runs out against the slope and doesn't end as a wall.</remarks>
        public readonly double? Sea => DryLow.IsNone ? null : DryLow.Nearest * Math.Min(1, DryLow.Weight / SinksOver);

        /// <summary>Whether neither is near.</summary>
        public readonly bool IsNone => Lakes.IsNone && Beds.IsNone;

        /// <summary>As <see cref="Say.Weight"/>, of the lakes.</summary>
        public readonly double Weight => Lakes.Weight;

        /// <summary>As <see cref="Say.Level"/>, of the lakes.</summary>
        public readonly double Level => Lakes.Level;

        /// <summary>The level of all liquid there but a river's: a lake's, or in a dry bed the one just under its floor, so that a bed below the sea's level is
        /// dry as well. Negative infinity elsewhere.</summary>
        public readonly double Stands => Lakes.Level is var level && double.IsFinite(level) ? level : Beds.Level;

        /// <summary>As <see cref="Say.Nearest"/>, of the lakes.</summary>
        public readonly double Nearest => Lakes.Nearest;

        /// <summary>As <see cref="Say.FrozenShare"/>, of the lakes.</summary>
        public readonly float FrozenShare => Lakes.FrozenShare;

        /// <summary>One of the two.</summary>
        public readonly Say Of(bool beds) => beds ? Beds : Lakes;

        /// <summary>Whether one of them holds a river at a level.</summary>
        public readonly bool HoldsAt(double level) => Lakes.HoldsAt(level) || Beds.HoldsAt(level);

        /// <summary>How far inside a bed or a lake's floor the place lies: 0 at its edge, 1 from a cell and a half inside on, less than 0 outside. Null where
        /// neither is near, and on a lake's islands.</summary>
        /// <param name="height">The ground's, in metres.</param>
        /// <param name="inBed">The same of the bed alone (<see cref="Filled"/>).</param>
        public readonly float? BedAt(double height, double inBed)
        {
            var bed = Beds.IsNone ? double.NegativeInfinity : inBed;
            var floor = Lakes.IsNone || (Lakes.Weight >= Shore && height >= Lakes.Nearest) ? double.NegativeInfinity : (Lakes.Weight - Shore) / (1 - Shore);
            return Math.Max(bed, floor) is var most && double.IsFinite(most) ? (float)most : null;
        }

        /// <summary>A river's level there: its own outside, which is the lake's for one that comes from it or goes there
        /// (<see cref="RiverReach.InLakes"/>), and inside the lake below its floor, so that no bank of it stands out of the water. One that only passes
        /// keeps its own but for the last kilometre to the shore.</summary>
        /// <param name="level">In metres above the sea.</param>
        public readonly double River(double level)
        {
            var way = RiverTakes();
            return Math.Max((level * way.Times) + way.Plus, (level * way.TimesUp) + way.PlusUp);
        }

        /// <summary>The same as factors and what is added to each: the higher of the two counts.</summary>
        /// <remarks>In a bed each of the two goes on through the lake's own. Where a river lies between both levels, which are the same but for a lake over
        /// the divide, that is only nearly the higher of all four.</remarks>
        public readonly (double Times, double Plus, double TimesUp, double PlusUp) RiverTakes()
        {
            var (times, plus, timesUp, plusUp) = Lakes.RiverTakes();
            if (Beds.IsNone)
            {
                return (times, plus, timesUp, plusUp);
            }

            var bed = Beds.RiverTakes();
            return (times * bed.Times, plus + (times * bed.Plus), timesUp * bed.TimesUp, plusUp + (timesUp * bed.PlusUp));
        }

        /// <summary>The ground without its small hills, and how strong the noise may be that makes them.</summary>
        /// <param name="smooth">Its height, in metres.</param>
        /// <param name="strength">The noise's strength, in metres.</param>
        /// <param name="byRiver">How near a river is, 1 beside it.</param>
        public readonly (double Smooth, double Strength) Ground(double smooth, double strength, double byRiver = 0)
        {
            // In a bed the ground keeps its shape, and is filled up at last (Filled).
            if (IsLakeOfBed || (Lakes.IsNone && !Beds.IsNone))
            {
                // Far inside that floor is all there is, so no hill needs to be made.
                var inLake = IsLakeOfBed ? Lakes.Weight : 0;
                return (smooth, Beds.Weight >= OwnTo && inLake is <= OwnFrom or >= OwnTo ? 0 : strength);
            }

            return Lakes.Ground(smooth, strength, byRiver);
        }

        /// <summary>Whether the lake there is what stands in the bed today. Another one may come near its edge.</summary>
        private readonly bool IsLakeOfBed => !Beds.IsNone && !Lakes.IsNone && Math.Abs(Lakes.Nearest - Beds.Nearest) < 0.01;

        /// <summary>The ground in and beside a dry bed. What water left there has filled all that lies lower than its floor, so bed and lake end where the ground
        /// crosses that, with its own bays and islands (<see cref="FilledOf"/>).</summary>
        /// <param name="height">The ground as it is without them, in metres.</param>
        /// <param name="byRiver">How near a river is, 1 beside it.</param>
        /// <param name="ripples">How uneven the floor is, in metres.</param>
        /// <param name="inside">How far inside the bed the place lies, as <see cref="LiquidSample.LakeBed"/>.</param>
        public readonly double Filled(double height, double byRiver, double ripples, out double inside) =>
            Beds.Filled(height, byRiver, IsLakeOfBed ? Lakes.Weight : 0, ripples, out inside);
    }

    /// <summary>The lakes near a place, or the beds, three at most; <c>default</c> for none. All count together, so nothing leaps where one takes over from
    /// another.</summary>
    internal struct Say
    {
        private Three<LakeField> _of;
        private Three<int> _lakes;
        private Three<double> _weights;
        private int _count;

        /// <summary>Whether no lake is near.</summary>
        public readonly bool IsNone => _count == 0;

        /// <summary>How much the nearest one counts: from <see cref="Shore"/> on it is a lake but for islands.</summary>
        public readonly double Weight => IsNone ? 0 : _weights[Main];

        /// <summary>Its level where it has water or holds a river's, negative infinity farther off.</summary>
        public readonly double Level => Weight >= Holds ? Nearest : double.NegativeInfinity;

        /// <summary>As <see cref="LiquidSample.FrozenShare"/>, of the nearest one.</summary>
        public readonly float FrozenShare => IsNone ? 0 : _of[Main]._frozen?[_lakes[Main]] ?? 0;

        /// <summary>The same of the nearest one, however far off. Only where one is near.</summary>
        public readonly double Nearest => _of[Main]._levels[_lakes[Main]];

        private readonly int Main
        {
            get
            {
                var main = 0;
                for (var k = 1; k < _count; k++)
                {
                    main = _weights[k] > _weights[main] ? k : main;
                }

                return main;
            }
        }

        internal void Add(LakeField of, int lake, double weight)
        {
            var k = 0;
            while (k < _count && (_lakes[k] != lake || !ReferenceEquals(_of[k], of)))
            {
                k++;
            }

            // A fourth one around one place would have no more than a corner of a cell there.
            if (k < 3)
            {
                (_of[k], _lakes[k], _weights[k]) = (of, lake, (k < _count ? _weights[k] : 0) + weight);
                _count = Math.Max(_count, k + 1);
            }
        }

        /// <summary>Whether it holds a river at a level.</summary>
        public readonly bool HoldsAt(double level) => Weight >= Holds && Math.Abs(Nearest - level) < 0.01;

        // How much of the word each lake has, together 1, and what is left for the ground's own, 0 to 1. A lake alone has all of it. Where one has
        // water, no other has any: a much lower one near by would draw its shore down under its level. Each one's share comes up from nothing with its
        // weight, so nothing leaps where one more comes near.
        private readonly double Shares(Span<double> shares)
        {
            var (all, free) = (0.0, 1.0);
            for (var k = 0; k < _count; k++)
            {
                var held = Ease(_weights[k] / Free);
                free *= 1 - held;
                for (var other = 0; other < _count; other++)
                {
                    held *= other == k ? 1 : Ease((Holds - _weights[other]) / Holds);
                }

                (shares[k], all) = (held, all + held);
            }

            for (var k = 0; k < _count; k++)
            {
                shares[k] = all > 0 ? shares[k] / all : k == Main ? 1 : 0;
            }

            return free;
        }

        /// <summary>What it makes of a river's level (<see cref="Near.RiverTakes"/>).</summary>
        public readonly (double Times, double Plus, double TimesUp, double PlusUp) RiverTakes()
        {
            if (IsNone)
            {
                return (1, 0, 1, 0);
            }

            Span<double> shares = stackalloc double[3];
            _ = Shares(shares);
            var (times, plus, timesUp, plusUp) = (0.0, 0.0, 0.0, 0.0);
            for (var k = 0; k < _count; k++)
            {
                var (higher, lower) = (_of[k].RiverOf(_lakes[k], _weights[k], isHigher: true), _of[k].RiverOf(_lakes[k], _weights[k], isHigher: false));
                (times, plus) = (times + (shares[k] * higher.Times), plus + (shares[k] * higher.Plus));
                (timesUp, plusUp) = (timesUp + (shares[k] * lower.Times), plusUp + (shares[k] * lower.Plus));
            }

            return (times, plus, timesUp, plusUp);
        }

        /// <summary>As <see cref="Near.Filled"/>, of these beds.</summary>
        internal readonly double Filled(double height, double byRiver, double inLake, double ripples, out double inside)
        {
            Span<double> shares = stackalloc double[3];
            var free = Shares(shares);
            var filled = 0.0;
            inside = 0;
            for (var k = 0; k < _count; k++)
            {
                var (own, within) = _of[k].FilledOf(_lakes[k], _weights[k], height, byRiver, k == Main ? inLake : 0, ripples);
                (filled, inside) = (filled + (shares[k] * own), inside + (shares[k] * within));
            }

            return (height * free) + (filled * (1 - free));
        }

        /// <summary>The ground without its small hills, and how strong the noise may be that makes them.</summary>
        /// <param name="smooth">Its height, in metres.</param>
        /// <param name="strength">The noise's strength, in metres.</param>
        /// <param name="byRiver">How near a river is, 1 beside it.</param>
        public readonly (double Smooth, double Strength) Ground(double smooth, double strength, double byRiver)
        {
            Span<double> shares = stackalloc double[3];
            var free = Shares(shares);
            var (sumSmooth, sumStrength) = (0.0, 0.0);
            for (var k = 0; k < _count; k++)
            {
                var (s, n) = _of[k].GroundOf(_lakes[k], _weights[k], smooth, strength, byRiver);
                (sumSmooth, sumStrength) = (sumSmooth + (shares[k] * s), sumStrength + (shares[k] * n));
            }

            return IsNone ? (smooth, strength) : ((smooth * free) + (sumSmooth * (1 - free)), (strength * free) + (sumStrength * (1 - free)));
        }
    }

    [System.Runtime.CompilerServices.InlineArray(3)]
    private struct Three<T>
    {
        private T _first;
    }
}
