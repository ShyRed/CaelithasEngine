using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How far a body's lakes reach over its fine cells, how high they stand there, and where their water goes on.</summary>
/// <remarks>
/// <para>
/// The coarse map says where a lake is, about how high it stands, and what comes to it. Its cells are 39 km wide on Earth, so where a shore runs is for finer
/// ground to say: <b>a lake covers all ground lower than its water that hangs together with it,</b> whichever coarse cell that lies in.
/// </para>
/// <para>
/// <b>One that runs over</b> keeps its level. <b>One without a way out</b> keeps its area, by what comes to it and what the air takes: the lowest cells it can
/// reach are filled until as much leaves. So does one that loses more than comes, now that it has its real shore. <b>No lake stands over its lowest way out:</b>
/// to the sea, to water that stands lower, or to land lower than its own floor from which the map's rivers don't come back. It stands at the gap there, and
/// what the air doesn't take goes on through that gap. Where the gap lies under the sea's level the lake is a bay. One whose way down leads into another one's hollow
/// has no water of its own there, and its water goes on into that one.
/// </para>
/// <para>
/// <b>Two waters never touch:</b> a cell beside another one's is never entered, so a dry cell stays between them. Lakes are filled down the rivers from the
/// sources, each once all that comes to it is known, and of equal ones the lower coarse cell goes first. So the order is the map's, and it says who gets a
/// cell that two could have. By their size, the largest first, what comes to them wouldn't be known yet.
/// </para>
/// <para>
/// Worked out in steps (<see cref="Look"/>) by one thread, and then only read. How the steps are cut changes nothing. It isn't one search with
/// <see cref="SeaReach"/>: the sea's level is given, and finished ground says how far it gets; here the level is what is looked for.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class LakeReach
{
    // So many fine cells count as one coarse cell's way of a river, by the time they take.
    private const int CellsPerWay = 24;

    // And so many coarse cells of a round, which only hands on what comes.
    private const int BlocksPerCell = 64;

    // How often lakes are filled again at most because a neighbour that they stopped at got smaller.
    private const int MostAgain = 8;

    private const int BlockCells = BakeRegions.Fineness * BakeRegions.Fineness;

    private readonly BodyGrid _coarse;
    private readonly BodyGrid _fine;
    private readonly FineGround _ground;
    private readonly BodyLayer<int> _inLake;
    private readonly Dictionary<int, Hollow> _hollows = [];
    private readonly List<Hollow> _all = [];
    private readonly int[] _next;
    private readonly bool[] _isEnd;
    private readonly long[] _gives;
    private readonly long[] _water;
    private readonly Func<int, bool> _isSea;
    private readonly OpenWater? _air;
    private readonly Dictionary<int, double> _losses = [];
    private readonly List<LakeWater> _waters = [];
    private readonly Dictionary<int, int> _waterOf = [];
    private readonly List<LakeBed> _beds = [];
    private readonly Dictionary<int, int> _bedOf = [];
    private readonly HashSet<int> _bay = [];
    private readonly HashSet<int> _bayBlocks = [];

    // One round: down the rivers once.
    private int[] _order = [];
    private int _at;
    private readonly bool[] _isLast;
    private Filling? _filling;
    private int _again;

    /// <param name="coarse">The map's cells.</param>
    /// <param name="ground">Coarse ground on fine cells.</param>
    /// <param name="inLake">Layer <c>lake</c>.</param>
    /// <param name="lakes">The map's lakes that the sea hasn't taken.</param>
    /// <param name="next">Where each coarse cell's water goes. Changed where a lake runs out elsewhere than on the map.</param>
    /// <param name="isEnd">Where water ends that is no sea. Changed with it.</param>
    /// <param name="water">What each coarse cell gives. Afterwards what leaves it, or comes to an end.</param>
    /// <param name="isSea">Whether a fine cell is the sea's, but for those under a lake.</param>
    /// <param name="air">What lakes lose; null for nothing.</param>
    public LakeReach(BodyGrid coarse, FineGround ground, BodyLayer<int> inLake, IEnumerable<Lake> lakes, int[] next, bool[] isEnd, long[] water, Func<int, bool> isSea, OpenWater? air)
    {
        (_coarse, _fine, _ground, _inLake) = (coarse, BodyGrid.Whole(coarse.Size * BakeRegions.Fineness), ground, inLake);
        _isLast = new bool[coarse.Count];
        (_next, _isEnd, _water, _gives, _isSea, _air) = (next, isEnd, water, (long[])water.Clone(), isSea, air);
        foreach (var lake in lakes)
        {
            _all.Add(new Hollow(lake));
            _hollows.Add(lake.Id, _all[^1]);
        }

        for (var block = 0; block < coarse.Count; block++)
        {
            if (HollowIn(block) is { } hollow)
            {
                hollow.Blocks.Add(block);
            }
        }

        Begin();
    }

    /// <summary>The waters there are, each with one level. A lake may have several, behind land that stands higher, and one that lost all has none.</summary>
    public IReadOnlyList<LakeWater> Waters => _waters;

    /// <summary>Which of <see cref="Waters"/> each fine cell has that has any.</summary>
    public IReadOnlyDictionary<int, int> WaterOf => _waterOf;

    /// <summary>The beds of dry basins (<see cref="LayBeds"/>).</summary>
    public IReadOnlyList<LakeBed> Beds => _beds;

    /// <summary>The bed a fine cell lies in; null for none.</summary>
    public LakeBed? BedOf(int cell) => _bedOf.TryGetValue(cell, out var bed) ? _beds[bed] : null;

    /// <summary>Fine cells under the sea's level that were a lake's on the map, or lie on its way to the sea: they are the sea's.</summary>
    public IReadOnlySet<int> Bay => _bay;

    /// <summary>The coarse cells with any of <see cref="Bay"/>, in which rivers end.</summary>
    public IReadOnlySet<int> BayBlocks => _bayBlocks;

    /// <summary>The coarse cells of the map's lake with a number.</summary>
    public IReadOnlyList<int> BlocksOf(int lake) => _hollows.GetValueOrDefault(lake)?.Blocks ?? [];

    /// <summary>Whether a lake runs out elsewhere than on the map, or is the sea's.</summary>
    public bool RunsOver(int lake) => _hollows.GetValueOrDefault(lake)?.IsTurned != false;

    /// <summary>Whether a coarse cell belongs to a lake of the map.</summary>
    public bool IsOf(int block, int lake) => _inLake[block] == lake;

    /// <summary>Takes some lakes away: they are the sea's, whoever says so. The search has to go on then (<see cref="Look"/>), as others may reach farther or
    /// get less.</summary>
    public void Take(IReadOnlySet<int> lakes)
    {
        foreach (var hollow in _all)
        {
            if (lakes.Contains(hollow.Lake.Id))
            {
                Empty(hollow);
                _hollows.Remove(hollow.Lake.Id);
            }
        }

        _all.RemoveAll(hollow => lakes.Contains(hollow.Lake.Id));
        Begin();
    }

    /// <summary>All coarse cells, each after those above it.</summary>
    public int[] Order => _order;

    /// <summary>Goes on with the search.</summary>
    /// <param name="most">How much at most, in what <see cref="HeldWaters.Lay(int)"/> counts; what is left of that afterwards.</param>
    /// <returns>Whether it is over.</returns>
    public bool Look(ref int most)
    {
        var left = (long)most * CellsPerWay;
        while (left > 0)
        {
            if (_filling is { } filling)
            {
                if (!Fill(filling, ref left))
                {
                    break;
                }

                _filling = null;
            }

            if (_at == _order.Length)
            {
                if (_again++ >= MostAgain || !FindOpen())
                {
                    _again = 0;
                    if (!Turn())
                    {
                        most = (int)(left / CellsPerWay);
                        return true;
                    }
                }

                Begin();
                left -= _order.Length / BlocksPerCell;
                continue;
            }

            var block = _order[_at];
            if (_isLast[block] && HollowIn(block) is { } hollow)
            {
                // What stood here in the round before holds for as long as as much comes. A bay has several ends, each with a part of that.
                var isBay = hollow.IsFilled && hollow.Bay.Count > 0;
                if (!hollow.IsFilled || hollow.IsOpen || (!isBay && (hollow.IsByArea ? hollow.Comes != _water[block] : hollow.Loses > _water[block])))
                {
                    _filling = new Filling(hollow, isBay ? hollow.Comes : _water[block]);
                    continue;
                }
            }

            Pass(block);
            _at++;
        }

        most = 0;
        return false;
    }

    // Sends on what has come to a coarse cell, less what a lake loses that ends there.
    private void Pass(int block)
    {
        if (_isLast[block] && HollowIn(block) is { } hollow && !(_next[block] < 0 && _isEnd[block]))
        {
            var takes = Math.Min(hollow.ToLose, _water[block]);
            (_water[block], hollow.ToLose) = (_water[block] - takes, hollow.ToLose - takes);
        }

        if (_next[block] >= 0)
        {
            _water[_next[block]] += _water[block];
        }
    }

    // Lakes that ended beside another one's water where there is none any more. Whether there are any.
    private bool FindOpen()
    {
        var isAny = false;
        foreach (var hollow in _all)
        {
            hollow.IsOpen = hollow.Stops.Exists(cell => !_waterOf.ContainsKey(cell));
            isAny |= hollow.IsOpen;
        }

        return isAny;
    }

    private Hollow? HollowIn(int block) => _inLake[block] < 0 ? null : _hollows.GetValueOrDefault(_inLake[block]);

    // Whether a coarse cell of a lake is the last its water passes. A basin's bed may send some out of it and take it in again farther down.
    private bool LeavesAt(int block, Hollow hollow) => _next[block] < 0 || (_inLake[_next[block]] != _inLake[block] && !ComesTo(_next[block], hollow));

    private void Begin()
    {
        _gives.CopyTo(_water, 0);
        (_order, _at) = (HeldWaters.SourcesFirst(_next), 0);
        Array.Clear(_isLast);
        foreach (var hollow in _all)
        {
            hollow.ToLose = hollow.Loses;
            foreach (var block in hollow.Blocks)
            {
                _isLast[block] = LeavesAt(block, hollow);
            }
        }
    }

    // What a fine cell loses under a lake, in the units of the water.
    private double Loses(int cell)
    {
        if (_air is null)
        {
            return 0;
        }

        var block = HeldWaters.BlockOf(_coarse, _fine, cell);
        if (!_losses.TryGetValue(block, out var loss))
        {
            _losses.Add(block, loss = _air.LossIn(block) * Erosion.UnitsPerMetre);
        }

        return loss * _fine.Area(cell);
    }

    private bool IsSea(int cell) => _bay.Contains(cell) || (!IsUnfilled(cell, null, out _) && _isSea(cell));

    // Whether a cell will be a lake's that isn't filled yet, or was one's on the map.
    private bool IsUnfilled(int cell, Hollow? but, out float level)
    {
        level = float.NaN;
        if (HollowIn(HeldWaters.BlockOf(_coarse, _fine, cell)) is not { } hollow || hollow == but || (but is not null && hollow.IsFilled) || !(_ground.At(cell) < hollow.Lake.Level))
        {
            return false;
        }

        level = hollow.Lake.Level;
        return true;
    }

    private bool Fill(Filling filling, ref long left)
    {
        var hollow = filling.Hollow;
        if (filling.Starts is null)
        {
            Empty(hollow);
            filling.Starts = StartsOf(hollow);
            left -= filling.Starts.Count;
        }

        while (filling.Start < filling.Starts.Count || filling.Flood is not null)
        {
            if (filling.Flood is null)
            {
                var start = filling.Starts[filling.Start++];
                left--;
                if (hollow.Lake.IsClosed && (filling.Largest > 0 || filling.IsHeld || filling.Way is not null || hollow.Bay.Count > 0))
                {
                    // One without a way out has one water, in its deepest place that isn't another's.
                    filling.Start = filling.Starts.Count;
                }
                else if (IsSea(start))
                {
                    filling.Way = hollow.Lake.IsClosed ? [start] : filling.Way;
                }
                else if (!filling.Seen.Contains(start))
                {
                    filling.Flood = new Flood(start, _ground.At(start));
                }

                continue;
            }

            if (left <= 0)
            {
                return false;
            }

            left--;
            if (Step(filling, filling.Flood))
            {
                Hold(filling, filling.Flood, ref left);
                filling.Flood = null;
            }
        }

        Settle(filling);
        return true;
    }

    private void Empty(Hollow hollow)
    {
        foreach (var water in hollow.Waters)
        {
            foreach (var cell in water.Cells)
            {
                _waterOf.Remove(cell);
            }

            water.Cells.Clear();
        }

        hollow.Waters.Clear();
        hollow.Stops.Clear();
        hollow.Way = null;
    }

    // A lake's own cells that may be under water, the lowest first.
    private List<int> StartsOf(Hollow hollow)
    {
        var starts = new List<(float Height, int Cell)>();
        Span<int> cells = stackalloc int[BlockCells];
        foreach (var block in hollow.Blocks)
        {
            HeldWaters.CellsOf(_coarse, _fine, block, cells);
            foreach (var cell in cells)
            {
                if ((hollow.Lake.IsClosed || _ground.At(cell) < hollow.Lake.Level) && !_waterOf.ContainsKey(cell) && !_bay.Contains(cell))
                {
                    starts.Add((_ground.At(cell), cell));
                }
            }
        }

        starts.Sort();
        return starts.ConvertAll(start => start.Cell);
    }

    // The next cell over the lowest ground reached. Whether the flood is over.
    private bool Step(Filling filling, Flood flood)
    {
        var hollow = filling.Hollow;
        if (!flood.Waiting.TryDequeue(out var cell, out var place))
        {
            // Shut in by other waters on all sides, it stands as high as the ground that is left.
            flood.IsByArea = !float.IsPositiveInfinity(flood.Enough);
            flood.Level = flood.Cells.Count == 0 ? flood.Floor : float.BitIncrement(flood.Cells.Max(one => one.Way));
            return true;
        }

        var (way, height) = (place.Way, _ground.At(cell));
        if (!hollow.Lake.IsClosed && way >= hollow.Lake.Level)
        {
            flood.Level = hollow.Lake.Level;
            return true;
        }

        // As much leaves as comes, and all that lies behind the same height is known: past a gap in a shore that is more than the next cell.
        if (way > flood.Enough)
        {
            flood.IsByArea = true;
            return true;
        }

        if (IsSea(cell))
        {
            (flood.Level, flood.Out) = (way, cell);
            return true;
        }

        // Beside another water: over into it if that stands lower, and if not a dry cell stays between them.
        var (isBeside, beside) = (false, -1);
        for (var slot = 0; slot < BodyGrid.Slots; slot++)
        {
            if (_fine.Neighbour(cell, slot) is not (>= 0 and var other))
            {
                continue;
            }

            var level = _waterOf.TryGetValue(other, out var water) ? _waters[water].Level : float.NaN;
            var isOwn = water >= 0 && !float.IsNaN(level) && _waters[water].Lake == hollow.Lake.Id;
            if (float.IsNaN(level) && !IsUnfilled(other, hollow, out level))
            {
                continue;
            }

            if (!isOwn && filling.Stops.Add(other))
            {
                hollow.Stops.Add(other);
            }

            if (level < way && (isOwn || !ComesBack(filling, HeldWaters.BlockOf(_coarse, _fine, other))))
            {
                (flood.Level, flood.Out) = (way, other);
                flood.Before.TryAdd(other, cell);
                return true;
            }

            (isBeside, beside) = (true, other);
        }

        if (isBeside)
        {
            if (hollow.Lake.IsClosed && filling.Aside is null && !ComesBack(filling, HeldWaters.BlockOf(_coarse, _fine, beside)))
            {
                flood.Before.TryAdd(beside, cell);
                filling.Aside = WayTo(flood, beside);
            }

            return false;
        }

        if (height < flood.Floor && !ComesBack(filling, HeldWaters.BlockOf(_coarse, _fine, cell)))
        {
            (flood.Level, flood.Out) = (way, cell);
            return true;
        }

        flood.Cells.Add((height, cell, way));
        flood.Loses += hollow.Lake.IsClosed ? Loses(cell) : 0;
        if (flood.Loses > filling.Comes && hollow.Lake.IsClosed)
        {
            flood.Enough = Math.Min(flood.Enough, way);
        }

        for (var slot = 0; slot < BodyGrid.Slots; slot++)
        {
            if (_fine.Neighbour(cell, slot) is >= 0 and var other && flood.Before.TryAdd(other, cell))
            {
                flood.Waiting.Enqueue(other, (Math.Max(way, _ground.At(other)), other));
            }
        }

        return false;
    }

    // The same as ComesTo, asked once for each coarse cell while one lake is filled.
    private bool ComesBack(Filling filling, int block)
    {
        if (!filling.IsBack.TryGetValue(block, out var isBack))
        {
            filling.IsBack.Add(block, isBack = ComesTo(block, filling.Hollow));
        }

        return isBack;
    }

    // Whether a coarse cell's water comes to a lake.
    private bool ComesTo(int block, Hollow hollow)
    {
        for (; block >= 0; block = _next[block])
        {
            if (_inLake[block] == hollow.Lake.Id)
            {
                return true;
            }
        }

        return false;
    }

    // What a flood has found: a water, or a bay where its way out lies under the sea's level.
    private void Hold(Filling filling, Flood flood, ref long left)
    {
        if (flood.Out >= 0 && flood.Level < 0 && IsSea(flood.Out))
        {
            filling.Seen.Add(flood.Start);
            left -= Open(flood, filling.Hollow);
            return;
        }

        // Up to a way out, or its level, all it reached under that hangs together. By its area, the lowest of all it reached.
        var cells = new List<int>();
        if (flood.IsByArea)
        {
            flood.Level = LevelBy(flood.Cells.ConvertAll(one => (one.Height, one.Cell)), filling.Comes);
        }

        foreach (var (height, cell, way) in flood.Cells)
        {
            if (flood.IsByArea ? height < flood.Level : way < flood.Level)
            {
                cells.Add(cell);
            }
        }

        (filling.IsShutIn, filling.IsHeld) = (flood is { Out: < 0, IsByArea: false }, flood.IsByArea);
        filling.Seen.Add(flood.Start);
        filling.Seen.UnionWith(cells);
        var (number, found) = (_waters.Count, new LakeWater(filling.Hollow.Lake.Id, flood.Level, cells));
        if (cells.Count > 0)
        {
            foreach (var cell in cells)
            {
                _waterOf.Add(cell, number);
            }

            _waters.Add(found);
            filling.Hollow.Waters.Add(found);
        }

        // The largest says where the lake runs out; one that has none left, where its water runs on to.
        if (flood.Out >= 0 && cells.Count >= filling.Largest && !(_waterOf.TryGetValue(flood.Out, out var into) && _waters[into].Lake == filling.Hollow.Lake.Id))
        {
            filling.Way = WayTo(flood, flood.Out);
        }
        else if (cells.Count > filling.Largest)
        {
            filling.Way = null;
        }

        filling.Largest = Math.Max(filling.Largest, cells.Count);
    }

    private static List<int> WayTo(Flood flood, int end)
    {
        var way = new List<int> { end };
        for (var cell = end; cell != flood.Start;)
        {
            way.Add(cell = flood.Before[cell]);
        }

        way.Reverse();
        return way;
    }

    // All ground under the sea's level that hangs together with the floor. How many cells were looked at.
    private int Open(Flood flood, Hollow hollow)
    {
        var first = hollow.Bay.Count;
        hollow.Bay.Add(flood.Start);
        _bay.Add(flood.Start);
        for (var k = first; k < hollow.Bay.Count; k++)
        {
            var cell = hollow.Bay[k];
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (_fine.Neighbour(cell, slot) is >= 0 and var other && !_bay.Contains(other) && _ground.At(other) < 0 && !_waterOf.ContainsKey(other)
                    && !IsUnfilled(other, hollow, out _) && !IsSea(other))
                {
                    _bay.Add(other);
                    hollow.Bay.Add(other);
                }
            }
        }

        return hollow.Bay.Count - first;
    }

    /// <summary>Lays the beds of lakes without a way out, once all lakes are filled: as far as so many times the water that comes would reach, by the same rule
    /// (<see cref="Step"/>), the lowest ground that hangs together with its floor first.</summary>
    /// <param name="times">As <see cref="Lakes.WetTimes"/>.</param>
    /// <param name="filled">How far a bed's brim may lie over its floor, in metres.</param>
    public void LayBeds(double times, double filled)
    {
        _beds.Clear();
        _bedOf.Clear();
        foreach (var hollow in _all)
        {
            if (hollow.Lake.IsClosed && !hollow.IsTurned && hollow.Bay.Count == 0 && hollow.Blocks.Count > 0)
            {
                LayBed(hollow, hollow.Comes * times, filled);
            }
        }
    }

    private void LayBed(Hollow hollow, double comes, double filled)
    {
        // From all of its water, which may lie in several hollows, or from its deepest place.
        var water = hollow.Waters.MaxBy(one => one.Cells.Count);
        var starts = water is null ? [.. StartsOf(hollow).Take(1)] : water.Cells.OrderBy(cell => (_ground.At(cell), cell)).ToList();
        if (starts.Count == 0 || comes <= 0 || comes < DryBasins.Least * Loses(starts[0]))
        {
            return;
        }

        var (floor, back) = (_ground.At(starts[0]), new Dictionary<int, bool>());
        var ends = water?.Level ?? Math.Max(0, floor);

        // Of one under the sea's level no higher than that: the land about it keeps the sea out, and would lie under it as a floor.
        var (most, enough, loses, brim) = (ends < 0 ? Math.Min(ends + filled, 0) : ends + filled, float.PositiveInfinity, 0.0, double.PositiveInfinity);
        var (waiting, seen, cells) = (new PriorityQueue<int, (float Way, int Cell)>(), new HashSet<int>(starts), new List<(float Height, int Cell, float Way)>());
        starts.ForEach(cell => waiting.Enqueue(cell, (_ground.At(cell), cell)));
        while (waiting.TryDequeue(out var cell, out var place) && place.Way < most && place.Way <= enough)
        {
            var (way, height) = (place.Way, _ground.At(cell));
            if (IsSea(cell) || (height < floor && !ComesHere(cell)))
            {
                brim = way;
                break;
            }

            // A dry cell stays between it and any other water or bed. Where such water stands lower it would have run out.
            var (isBeside, isOut) = (IsOther(cell, way, out var runs), runs);
            for (var slot = 0; slot < BodyGrid.Slots && !isOut; slot++)
            {
                if (_fine.Neighbour(cell, slot) is >= 0 and var other)
                {
                    isBeside |= IsOther(other, way, out isOut);
                }
            }

            if (isOut)
            {
                brim = way;
                break;
            }

            if (isBeside)
            {
                continue;
            }

            cells.Add((height, cell, way));
            loses += Loses(cell);
            enough = loses > comes ? Math.Min(enough, way) : enough;
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (_fine.Neighbour(cell, slot) is >= 0 and var other && seen.Add(other))
                {
                    waiting.Enqueue(other, (Math.Max(way, _ground.At(other)), other));
                }
            }
        }

        // Up to a way out all that hangs together below that, and by its area the lowest of all it reached, as for lakes (Hold).
        var isOver = !double.IsPositiveInfinity(brim);
        brim = Math.Max(ends, Math.Min(Math.Min(brim, most), loses > comes ? DryBasins.LevelOf([.. cells.Order().Select(one => one.Height)], [.. cells.Order().Select(one => Loses(one.Cell))], comes) : most));
        var bed = new LakeBed(hollow.Lake.Id, ends, (float)brim, [.. cells.Where(one => (isOver ? one.Way : one.Height) < brim).Select(one => one.Cell)]);

        // What stands in it today is of it too.
        bed.Cells.AddRange(water?.Cells.Except(bed.Cells).ToArray() ?? []);
        bed.Cells.ForEach(cell => _bedOf.Add(cell, _beds.Count));
        if (bed.Cells.Count > 0)
        {
            _beds.Add(bed);
        }

        bool ComesHere(int cell)
        {
            var block = HeldWaters.BlockOf(_coarse, _fine, cell);
            if (!back.TryGetValue(block, out var isBack))
            {
                back.Add(block, isBack = ComesTo(block, hollow));
            }

            return isBack;
        }

        // Whether a cell has other water or another bed; and whether that water stands so low that this one would run over into it.
        bool IsOther(int cell, float way, out bool isLower)
        {
            isLower = false;
            if (_waterOf.TryGetValue(cell, out var number) && _waters[number].Lake != hollow.Lake.Id)
            {
                isLower = _waters[number].Level < way && !ComesHere(cell);
                return true;
            }

            return _bedOf.ContainsKey(cell) || IsSea(cell);
        }
    }

    private float LevelBy(List<(float Height, int Cell)> cells, long comes)
    {
        cells.Sort();
        return (float)DryBasins.LevelOf([.. cells.Select(one => one.Height)], [.. cells.Select(one => Loses(one.Cell))], comes);
    }

    private void Settle(Filling filling)
    {
        var hollow = filling.Hollow;
        var loses = hollow.Waters.Sum(water => water.Cells.Sum(Loses));
        hollow.IsByArea = hollow.Lake.IsClosed;
        if (!hollow.Lake.IsClosed && loses > filling.Comes)
        {
            // It doesn't run over any more, and its lowest cells hold what the air takes.
            hollow.IsByArea = true;
            var level = LevelBy([.. hollow.Waters.SelectMany(water => water.Cells).Select(cell => (_ground.At(cell), cell))], filling.Comes);
            foreach (var water in hollow.Waters)
            {
                foreach (var cell in water.Cells)
                {
                    if (!(_ground.At(cell) < level))
                    {
                        _waterOf.Remove(cell);
                    }
                }

                water.Cells.RemoveAll(cell => !_waterOf.ContainsKey(cell));
                water.Level = Math.Min(water.Level, level);
            }

            hollow.Waters.RemoveAll(water => water.Cells.Count == 0);
            loses = hollow.Waters.Sum(water => water.Cells.Sum(Loses));
        }

        (hollow.IsFilled, hollow.IsOpen, hollow.Comes, hollow.Loses) = (true, false, filling.Comes, (long)loses);
        (hollow.ToLose, hollow.Way) = (hollow.Loses, filling.Way);
        if (hollow.Lake.IsClosed && hollow.Way is null && filling.Aside is not null && filling.IsShutIn)
        {
            // What it can't hold goes to the water beside it.
            hollow.Way = filling.Aside;
        }
    }

    // Lets lakes run out where they do on finer ground, each once. Whether any way has changed.
    private bool Turn()
    {
        var isAny = false;
        foreach (var hollow in _all)
        {
            if (!hollow.IsTurned && (hollow.Bay.Count > 0 || hollow.Way is not null))
            {
                hollow.IsTurned = hollow.Bay.Count > 0 ? TurnToBay(hollow) : TurnTo(hollow, hollow.Way!);
                isAny |= hollow.IsTurned;
            }
        }

        return isAny;
    }

    // Rivers end in each coarse cell that has a piece of the bay, and the lake's others send their water to those.
    private bool TurnToBay(Hollow hollow)
    {
        TurnRound(HeldWaters.BlockOf(_coarse, _fine, hollow.Bay[0]), hollow);
        foreach (var cell in hollow.Bay)
        {
            var block = HeldWaters.BlockOf(_coarse, _fine, cell);
            if (_inLake[block] < 0 || _inLake[block] == hollow.Lake.Id)
            {
                (_next[block], _isEnd[block]) = (Drainage.Outlet, false);
                _bayBlocks.Add(block);
            }
        }

        // By the fewest steps.
        var (open, seen) = (new Queue<int>(hollow.Blocks.FindAll(_bayBlocks.Contains)), new HashSet<int>(hollow.Blocks.FindAll(_bayBlocks.Contains)));
        while (open.TryDequeue(out var block))
        {
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (_coarse.Neighbour(block, slot) is >= 0 and var other && _inLake[other] == hollow.Lake.Id && seen.Add(other))
                {
                    (_next[other], _isEnd[other]) = (block, false);
                    open.Enqueue(other);
                }
            }
        }

        return true;
    }

    // From its last coarse cell on the way out on along that, until the map's own ways lead on and not back.
    private bool TurnTo(Hollow hollow, List<int> way)
    {
        var blocks = new List<int>();
        foreach (var cell in way)
        {
            if (HeldWaters.BlockOf(_coarse, _fine, cell) is var block && (blocks.Count == 0 || blocks[^1] != block))
            {
                blocks.Add(block);
            }
        }

        var (at, last) = (blocks.FindLastIndex(block => _inLake[block] == hollow.Lake.Id), blocks[^1]);
        if (at < 0)
        {
            return false;
        }

        if (IsSea(way[^1]) && (at == blocks.Count - 1 || ComesTo(last, hollow)))
        {
            // A piece of the sea in a coarse cell whose water doesn't go there on the map: it does now.
            if (at == blocks.Count - 1)
            {
                TurnRound(last, hollow);
            }

            (_next[last], _isEnd[last]) = (Drainage.Outlet, false);
            _bayBlocks.Add(last);
        }

        if (at == blocks.Count - 1)
        {
            return _next[last] < 0 && !_isEnd[last];
        }

        if (ComesTo(last, hollow))
        {
            return false;
        }

        // Which of them come back is asked before any is changed.
        var isBack = blocks.Distinct().ToDictionary(block => block, block => ComesTo(block, hollow));
        TurnRound(blocks[at], hollow);
        for (var from = blocks[at]; ;)
        {
            var next = blocks[blocks.LastIndexOf(from) + 1];
            (_next[from], _isEnd[from]) = (next, false);
            if (!isBack[next])
            {
                break;
            }

            from = next;
        }

        return true;
    }

    // Turns the ways round from where a lake's water left it, or ended, back to one of its coarse cells. So all of it comes there.
    private void TurnRound(int root, Hollow hollow)
    {
        var way = new List<int> { root };
        while (!LeavesAt(way[^1], hollow))
        {
            way.Add(_next[way[^1]]);
        }

        for (var k = way.Count - 1; k > 0; k--)
        {
            (_next[way[k]], _isEnd[way[k]]) = (way[k - 1], false);
        }
    }

    // A lake of the map, and what it is on fine cells.
    private sealed class Hollow(Lake lake)
    {
        public readonly Lake Lake = lake;
        public readonly List<int> Blocks = [];
        public readonly List<LakeWater> Waters = [];
        public readonly List<int> Bay = [];
        // Other waters' cells it ends beside.
        public readonly List<int> Stops = [];
        public List<int>? Way;
        public bool IsFilled;
        public bool IsTurned;
        public bool IsOpen;

        // Whether its area says how high it stands, so that it depends on what comes.
        public bool IsByArea;
        public long Comes;
        public long Loses;
        public long ToLose;
    }

    private sealed class Filling(Hollow hollow, long comes)
    {
        public readonly Hollow Hollow = hollow;
        public readonly long Comes = comes;
        public readonly HashSet<int> Seen = [];
        public readonly HashSet<int> Stops = [];
        public readonly Dictionary<int, bool> IsBack = [];
        public List<int>? Starts;
        public int Start;
        public Flood? Flood;
        public List<int>? Way;
        public List<int>? Aside;
        public bool IsShutIn;
        public bool IsHeld;
        public int Largest;
    }

    // From a cell always on over the lowest ground reached, each with the highest place on the way there.
    private sealed class Flood
    {
        public readonly int Start;
        public readonly float Floor;
        public readonly PriorityQueue<int, (float Way, int Cell)> Waiting = new();
        public readonly Dictionary<int, int> Before = [];
        public readonly List<(float Height, int Cell, float Way)> Cells = [];
        public float Level = float.PositiveInfinity;
        public float Enough = float.PositiveInfinity;
        public int Out = -1;
        public double Loses;
        public bool IsByArea;

        public Flood(int start, float height)
        {
            (Start, Floor) = (start, height);
            Waiting.Enqueue(start, (height, start));
            Before.Add(start, start);
        }
    }
}

/// <summary>A piece of a lake with one level.</summary>
/// <param name="lake">The number of the map's lake it belongs to.</param>
/// <param name="level">Metres above the sea.</param>
/// <param name="cells">The fine cells under it.</param>
[Deterministic]
internal sealed class LakeWater(int lake, float level, List<int> cells)
{
    /// <summary>The number of the map's lake it belongs to.</summary>
    public int Lake { get; } = lake;

    /// <summary>Metres above the sea.</summary>
    public float Level { get; set; } = level;

    /// <summary>The fine cells under it; none for one that is gone.</summary>
    public List<int> Cells { get; } = cells;
}

/// <summary>The bed of a basin that doesn't run over: what water covered when there was more.</summary>
/// <param name="Lake">The lake's number on the map.</param>
/// <param name="Ends">How high rivers end in it: at today's water, or on its lowest ground.</param>
/// <param name="Brim">How high water stood when there was most.</param>
/// <param name="Cells">Its fine cells, by their numbers on the body.</param>
internal sealed record LakeBed(int Lake, float Ends, float Brim, List<int> Cells);
