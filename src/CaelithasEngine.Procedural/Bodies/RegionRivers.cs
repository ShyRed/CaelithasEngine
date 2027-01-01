using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A Bake Region's rivers and small lakes, on its finished ground, with some rows around it.</summary>
/// <remarks>
/// <para>
/// <b>What a cell holds follows from the cell alone,</b> whichever region asks: its way and its water are those its own region's solve gives, so they
/// add up, or the steepest way where finished ground doesn't fall that way; a
/// lake has the level it has in the solve of the region that holds the lowest-numbered of its cells. So neighbours read one river
/// where it goes from one into the other: within two rows of their edge every reach has the same bits.
/// </para>
/// <para>
/// <b>While a solve is missing,</b> rivers near the cells that need it may still change: <see cref="IsFinal"/> says where they won't.
/// </para>
/// <para>Large rivers, their lakes and the sea are the body's (<see cref="BodyWaters"/>). A river that reaches them ends there.</para>
/// </remarks>
[Deterministic]
[GameplayOutput]
internal sealed class RegionRivers
{
    /// <summary>The layer of a solve that says where water goes: the slot of <see cref="BodyGrid.Neighbour"/> in the lowest four bits,
    /// <see cref="Ends"/> where it ends, and above them the solve's own number of the lake's first cell, plus one; 0 for none.</summary>
    public const string Ways = "ways";

    /// <summary>The layer of what flows out of a cell, in the units of <see cref="HeldWaters.WaterOf"/>.</summary>
    public const string Flow = "flow";

    /// <summary>In <see cref="Ways"/>: water ends here.</summary>
    public const int Ends = 8;

    /// <summary>Rows looked at around the region.</summary>
    public const int Rows = BakeRegions.FinishedRows;

    /// <summary>Rows around the region whose lakes have a say in its ground (<see cref="LakeField"/>).</summary>
    public const int LakeRows = 2;

    /// <summary>A hollow of fewer cells isn't a lake: a river runs through it at the level of its sill.</summary>
    public const int LeastLake = 4;

    /// <summary>Nor is one that is less deep, in metres on ground of Earth's heights.</summary>
    public const double ShallowestLake = 5;

    // Ground where two solves are mixed may leave a hollow on a river's way, or a lake's outflow higher than the lake. The river cuts through
    // what lies ahead, so many cells far: no longer hollow was found among 7.9 million reaches on six bodies.
    private const int Ahead = 12;

    /// <summary>What two solves disagree about seeps away over this stretch, in cells: where a river comes into the next region, or its way was turned, that
    /// one's solve may know of less water than comes. As many cells as a reach looks around itself for its level, as no region may look farther: its middle
    /// would have to wait for its neighbours' solves (<see cref="Looks"/>).</summary>
    public const int Carried = Below + 1 + Ahead;

    // How many of the next cells say how far one may come down to the hills' foot (HillsFoot), the one after them not at all.
    private const int Below = 2;

    // The most cells on a river's way over a steep volcano. Fewer than Looks has room for, as only which cells are rivers hangs on it.
    private const int AcrossACone = 6;

    // Rows a reach depends on: three nodes down and the branches there, how far each of those comes down, what it cuts through or is held up
    // by, and the ground around it. And one more, as a side river ends where it touches the next one.
    private const int Looks = 3 + 1 + (Below + 1) + Ahead + 1 + 1;

    /// <summary>How many cells from a place the solves count that say which of these rivers are near it: a reach begins up to so many away, and looks
    /// as far around itself.</summary>
    public const int LooksFrom = RiverStretches.Look + Looks;

    // How far beyond its home a lake may reach, in cells: a Node with a cell of it waits for the home's solve then. One that reaches farther is none, or
    // it would come after ground was called exact.
    private const int LakeReach = LooksFrom + BakeRegions.MixedRows - LakeRows;

    private readonly BakeRegions _cut;
    private readonly int _region;
    private readonly BodyGrid _grid;
    private readonly RegionLake[] _lakes;
    private readonly LakeField? _field;
    private readonly bool[] _isFinal;

    // By cell a node from which a river goes on.
    private readonly int[] _nodes;

    private RegionRivers(BakeRegions cut, int region, RiverNetwork rivers, RiverEnds ends, (RegionLake[] All, LakeField? Field) lakes, bool[] isFinal)
    {
        (_cut, _region, _grid, Rivers, RiverEnds, _isFinal) = (cut, region, cut.FinishedGrid(region), rivers, ends, isFinal);
        (_lakes, _field) = lakes;
        _nodes = new int[_grid.Count];
        Array.Fill(_nodes, -1);
        for (var node = 0; node < rivers.Nodes; node++)
        {
            if (rivers.DownOf(node) >= 0 && _grid.IndexOfBody(rivers.CellOf(node)) is >= 0 and var cell)
            {
                _nodes[cell] = node;
            }
        }
    }

    /// <summary>The rivers, also those cells of them that lie in the rows around. At the outermost they are cut.</summary>
    public RiverNetwork Rivers { get; }

    /// <summary>Where they end, once <see cref="RiverEnds.Go"/> has found it: that takes most of the time, so it is done in pieces. The body's own
    /// (<see cref="BodyWaters.Ends"/>) have to be found before.</summary>
    public RiverEnds RiverEnds { get; }

    /// <summary>The cells, by their number on the body, to which more water comes than their own solve knows of (<see cref="Carried"/>): some dozens on a whole
    /// body.</summary>
    public IReadOnlyList<int> Missing { get; private init; } = [];

    /// <summary>What it keeps in memory.</summary>
    public long Bytes => Rivers.Bytes + RiverEnds.Bytes + (_nodes.Length * (long)(sizeof(int) + sizeof(bool))) + (_lakes.Length * 12L);

    /// <summary>The rivers by cell, for the region's ground, once all their ends are found.</summary>
    /// <remarks>Only those of which nothing can change any more, and which the next region has too.</remarks>
    public RiverCells ByCell() => new(RiverEnds, body => IsFinal(body) ? NodeIn(body) : -1, _cut.FineSize, IsFinal, _cut.NodeOf(_region)) { Lakes = _field };

    private int NodeIn(int cell) => _grid.IndexOfBody(cell) is >= 0 and var at ? _nodes[at] : -1;

    // The node in a cell from which a river's last reach goes to another cell; -1 for none. Few cells have more than one.
    private int LastAt(int cell, int next)
    {
        var first = NodeIn(cell);
        return first >= 0 && Rivers.CellOf(Rivers.DownOf(first)) == next && Rivers.LastOf(Rivers.RiverOf(first)) == first ? first : -1;
    }

    /// <summary>The lakes with a cell in the region or the rows around, by <see cref="RegionLake.Id"/>.</summary>
    public ReadOnlySpan<RegionLake> Lakes => _lakes;

    /// <summary>Whether the reaches that begin in a cell are as they will always be, and as every other region that says so has them: all
    /// they depend on is in the rows looked at, and every solve that shares in it was there.</summary>
    /// <param name="cell">The cell's number on the body.</param>
    public bool IsFinal(int cell) => _grid.IndexOfBody(cell) is >= 0 and var at && _isFinal[at];

    /// <summary>A region's rivers from the solves there are.</summary>
    /// <param name="cut">How the body is cut.</param>
    /// <param name="region">The region.</param>
    /// <param name="change">Its finished change on <see cref="BakeRegions.FinishedGrid"/>, NaN where a solve is missing.</param>
    /// <param name="solves">As for <see cref="BakeRegions.Finish"/>, with the layers <see cref="Ways"/> and <see cref="Flow"/>.</param>
    /// <param name="shape">What the coarse map gives to all ground.</param>
    /// <param name="waters">The body's waters.</param>
    /// <param name="least">Narrower rivers are left out, in metres.</param>
    /// <param name="wet">Narrower ones have no water, only a valley.</param>
    /// <param name="before">The same region's from fewer solves, with all ends found: what is final there is taken over. Null for none.</param>
    public static RegionRivers Of(
        BakeRegions cut, int region, BodyLayer<float> change, ReadOnlySpan<BodyMap?> solves, MapShape shape, BodyWaters waters, double least, double wet = 0, RegionRivers? before = null)
    {
        var cells = new Cells(cut, region, change, solves, shape, waters);
        var rivers = cells.Rivers(least, wet);
        var (all, field) = cells.Lakes(rivers);
        var isFinal = cells.Final();
        var missing = cells.Missing.ToArray();
        var ends = new RiverEnds(rivers, waters.Shape.Radius, waters.Ends, wet > least ? RiverShape.DischargeOf(wet) : 0, before is null ? null : Known);
        return new RegionRivers(cut, region, rivers, ends, (all, field), isFinal) { Missing = missing };

        (float End, float Level)? Known(int last)
        {
            var (cell, next) = (rivers.CellOf(last), rivers.CellOf(rivers.DownOf(last)));
            return before!.IsFinal(cell) && before.LastAt(cell, next) is >= 0 and var node ? before.RiverEnds.EndOf(node) : null;
        }
    }

    private sealed class Cells
    {
        private readonly BakeRegions _cut;
        private readonly BodyGrid _grid;
        private readonly BodyWaters _waters;
        private readonly Solve?[] _solves;
        private readonly int[] _needs;
        private readonly double _scale;
        private readonly SteepGround? _steep;
        private readonly BodyGrid _whole;

        // Of each cell: how high its water or its ground stands (NaN where a solve is missing), what flows out of it, and where to, −1
        // where the water ends or leaves the rows looked at; which hollow it is in, by the lowest cell's number on the body, whether its water
        // ends there, and whether water is held there.
        private readonly float[] _level;
        private readonly long[] _flow;
        private readonly int[] _down;
        private readonly int[] _hollow;
        private readonly bool[] _isEnd;
        private readonly Water[] _held;
        private readonly SortedDictionary<(int Id, int Region), (RegionLake Lake, bool IsLake)> _hollows = [];

        public List<int> Missing { get; } = [];

        // The region whose solve gave a hollow its level.
        private readonly int[] _home;

        // Where lakes have water in the ground, each as the solve of its home has it, whoever asks: by cell of the body the place in the list. And the
        // cells whose own solve has a lake there of which the home isn't known yet.
        private readonly List<(RegionLake Lake, int Region, bool IsClosed)>? _homes;
        private readonly Dictionary<int, int> _homeOf = [];
        private readonly HashSet<int> _waits = [];

        // The same of its dry basins' beds: where rivers end in each and which lake lies in it, −1 for none. And of each cell the bed, −1 for none, or
        // Large for one of the body's.
        private const int Large = int.MaxValue;
        private readonly List<(float Ends, float Brim, int Lake)> _beds = [];
        private readonly Dictionary<int, int> _bedOf = [];
        private readonly int[] _bed;
        private readonly FineGround _ground;

        // The least water of a river that has any.
        private long _brook;

        public Cells(BakeRegions cut, int region, BodyLayer<float> change, ReadOnlySpan<BodyMap?> solves, MapShape shape, BodyWaters waters)
        {
            (_cut, _grid, _waters, _needs, _scale) = (cut, cut.FinishedGrid(region), waters, cut.Needs(region), waters.Shape.Scale);
            (_steep, _whole) = (shape.Steep, BodyGrid.Whole(cut.FineSize));
            var ground = new FineGround(shape, _whole);
            _solves = new Solve?[solves.Length];
            for (var k = 0; k < solves.Length; k++)
            {
                _solves[k] = solves[k] is { } solve ? new Solve(solve, ground, waters.Held) : null;
            }

            _ground = ground;
            if (waters.Held.HasLakes)
            {
                _homes = [];
                FindHomes();
            }

            var count = _grid.Count;
            (_level, _flow, _down) = (new float[count], new long[count], new int[count]);
            (_hollow, _home, _isEnd, _held, _bed) = (new int[count], new int[count], new bool[count], new Water[count], new int[count]);
            Span<int> who = stackalloc int[BakeRegions.MostSharing];
            Span<double> shares = stackalloc double[BakeRegions.MostSharing];
            for (var cell = 0; cell < count; cell++)
            {
                (_level[cell], _hollow[cell], _down[cell], _bed[cell]) = (float.NaN, -1, -1, -1);
                if (_grid.BodyCell(cell) is >= 0 and var number)
                {
                    Read(cell, number, change[cell], ground.At(number), who, shares);
                }
            }

            for (var cell = 0; cell < count; cell++)
            {
                // Where a solve is missing nobody knows yet whether the ground falls. On a bed's floor it doesn't.
                if (_down[cell] >= 0 && _hollow[cell] < 0 && !(_bed[cell] >= 0 && _bed[_down[cell]] >= 0) && _level[_down[cell]] >= _level[cell])
                {
                    _down[cell] = Steepest(cell) is >= 0 and var lower ? lower : _down[cell];
                }
            }

            CarryOn();
            CutThrough();
            ComeDown(waters.Foot, change);
        }

        // Down to the hills' foot, as far as the way ahead lets a river. Each cell by its own wish at most, and by no more than that of each of the
        // next ones and the fall to it; the last one looked at is taken not to come down at all. The conditions of the next cell down are
        // these less the fall to it, but for the last, which is weaker than the one it takes the place of. So no level rises on its way that
        // didn't before, and every region that holds a cell finds the same.
        private void ComeDown(HillsFoot foot, BodyLayer<float> change)
        {
            var wishes = new float[_level.Length];
            for (var cell = 0; cell < wishes.Length; cell++)
            {
                wishes[cell] = IsStream(cell) && _bed[cell] < 0 ? (float)foot.Below(_grid.BodyCell(cell), _level[cell], change[cell]) : 0;
            }

            var levels = _level.AsSpan().ToArray();
            for (var cell = 0; cell < wishes.Length; cell++)
            {
                var down = (double)wishes[cell];
                for (var (next, k) = (_down[cell], 1); next >= 0 && down > 0 && k <= Below + 1; (next, k) = (_down[next], k + 1))
                {
                    // Where nobody knows the ground ahead yet, a river stays where it is, and the cell isn't final. Water it runs into stays too.
                    var fall = float.IsNaN(levels[next]) ? 0 : Math.Max(0, (double)levels[cell] - levels[next]);
                    var isStream = IsStream(next);
                    down = Math.Min(down, fall + (k <= Below && isStream ? wishes[next] : 0));
                    if (!isStream)
                    {
                        break;
                    }
                }

                _level[cell] = (float)(levels[cell] - down);
            }
        }

        // Inside a region way and water are one solve's, so they add up. Where a river crosses into the next one, or its way was turned, less may go on than
        // comes, as the other solve drains some land elsewhere. What is missing goes on with the river until that has as much by itself. What two solves disagree
        // about seeps away evenly over this stretch (Carried).
        private void CarryOn()
        {
            var own = new long[_flow.Length];
            for (var cell = 0; cell < own.Length; cell++)
            {
                own[cell] += _flow[cell];
                if (NextStream(cell) is >= 0 and var next)
                {
                    own[next] -= _flow[cell];
                }
            }

            // Of each cell what it adds itself, which what comes from above may use up; less than nothing where some is missing.
            var (front, comes) = (new SortedDictionary<int, long>(), new SortedDictionary<int, long>());
            for (var cell = 0; cell < own.Length; cell++)
            {
                // A solve keeps floats, whose sums are off by less than a millionth.
                if (own[cell] < -(_flow[cell] >> 20) && IsStream(cell))
                {
                    (front[cell], own[cell]) = (-own[cell], 0);
                    Missing.Add(_grid.BodyCell(cell));
                }
            }

            for (var left = Carried; left > 0 && front.Count > 0; left--)
            {
                comes.Clear();
                foreach (var (cell, more) in front)
                {
                    _flow[cell] += more;
                    if (NextStream(cell) is >= 0 and var next)
                    {
                        comes[next] = comes.GetValueOrDefault(next) + (more / left * (left - 1));
                    }
                }

                front.Clear();
                foreach (var (cell, more) in comes)
                {
                    var used = Math.Min(more, own[cell]);
                    own[cell] -= used;
                    if (more > used)
                    {
                        front[cell] = more - used;
                    }
                }
            }
        }

        private int NextStream(int cell) => IsStream(cell) && _down[cell] is >= 0 and var next && IsStream(next) ? next : -1;

        // No cell on a river's way stands higher than one before it, nor than the lake the river leaves. Only water it runs into can't be cut: that
        // holds it up.
        private void CutThrough()
        {
            var levels = _level.AsSpan().ToArray();
            for (var cell = 0; cell < levels.Length; cell++)
            {
                if (float.IsNaN(levels[cell]) || _held[cell] != Water.None)
                {
                    continue;
                }

                for (var (next, k) = (_down[cell], 0); next >= 0 && k < Ahead && IsStream(next); (next, k) = (_down[next], k + 1))
                {
                    _level[next] = Math.Min(_level[next], levels[cell]);
                }
            }

            for (var cell = 0; cell < levels.Length; cell++)
            {
                var (next, k) = (IsStream(cell) ? _down[cell] : -1, 1);
                for (; next >= 0 && k < Ahead && IsStream(next); (next, k) = (_down[next], k + 1))
                {
                }

                if (next >= 0 && !IsStream(next) && levels[next] > _level[cell])
                {
                    _level[cell] = levels[next];
                }
            }
        }

        // As far from cells nobody knows, and from the last row, as a reach looks.
        public bool[] Final()
        {
            var (side, isFinal) = (_grid.Side, new bool[_grid.Count]);
            var run = new int[_grid.Count];
            for (var cell = 0; cell < run.Length; cell++)
            {
                // The largest square of known cells that ends here. A place past a cube corner has no cell and never will.
                var isKnown = _grid.BodyCell(cell) < 0 || !float.IsNaN(_level[cell]);
                run[cell] = !isKnown ? 0 : cell < side || cell % side == 0 ? 1 : 1 + Math.Min(run[cell - 1], Math.Min(run[cell - side], run[cell - side - 1]));
                if (run[cell] > 2 * Looks)
                {
                    isFinal[cell - (Looks * (side + 1))] = true;
                }
            }

            return isFinal;
        }

        // Of two lakes that touch, as two solves or the body and a solve have them, a cell of a small one beside the other holds no water: their levels
        // differ, and a dry cell has to lie between.
        private bool TouchesAnother(int cell, int number)
        {
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (_whole.Neighbour(number, slot) is >= 0 and var other
                    && (_waters.Held.At(other, _ground.At(other), out _) == Water.Lake
                        || (_homeOf.TryGetValue(other, out var lake) && _homes![lake].Lake.Id != _hollow[cell])))
                {
                    return true;
                }
            }

            return false;
        }

        // The same for a cell of a dry basin's bed: beside another lake, or another bed over the divide, it isn't flat.
        private bool TouchesAnotherBed(int cell, int number)
        {
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (_whole.Neighbour(number, slot) is >= 0 and var other
                    && (_waters.Held.At(other, _ground.At(other), out _) == Water.Lake || _waters.Held.IsInBed(other)
                        || (_bedOf.TryGetValue(other, out var bed) && bed != _bed[cell]) || (_homeOf.TryGetValue(other, out var lake) && _homes![lake].Lake.Id != _beds[_bed[cell]].Lake)))
                {
                    return true;
                }
            }

            return false;
        }

        // The lakes, and those cells of them that have a say in the region's ground: what is the same in every region that knows them.
        // And the same of all cells there are, for rivers, which reach farther.
        public (RegionLake[] All, LakeField? Field) Lakes(RiverNetwork rivers)
        {
            var (all, cells, others, numbers) = (new List<RegionLake>(), new List<(int, int)>(), new List<(int, int)>(), new Dictionary<(int, int), int>());
            var (flat, flats) = (new List<(int, int)>(), new List<(int, int)>());
            foreach (var (key, (lake, isLake)) in _hollows)
            {
                if (isLake)
                {
                    numbers.Add(key, all.Count);
                    all.Add(lake);
                }
            }

            var (from, to) = (BakeRegions.FinishedRows - LakeRows, BakeRegions.FinishedRows + BakeRegions.Side + LakeRows);
            for (var cell = 0; cell < _hollow.Length; cell++)
            {
                var (x, y) = (cell % _grid.Side, cell / _grid.Side);
                var isInside = x >= from && x < to && y >= from && y < to;
                var (home, isLake) = (-1, _hollow[cell] >= 0 && _homes is not null && !TouchesAnother(cell, _grid.BodyCell(cell)));
                isLake = isLake && numbers.TryGetValue((_hollow[cell], _home[cell]), out home);
                if (_bed[cell] is >= 0 and < Large and var bed && ((isLake && _beds[bed].Lake == _hollow[cell]) || !TouchesAnotherBed(cell, _grid.BodyCell(cell))))
                {
                    flats.Add((_grid.BodyCell(cell), bed));
                    if (isInside)
                    {
                        flat.Add((_grid.BodyCell(cell), bed));
                    }
                }

                if (isLake)
                {
                    others.Add((_grid.BodyCell(cell), home));
                    if (isInside)
                    {
                        cells.Add((_grid.BodyCell(cell), home));
                    }
                }
            }

            if (_homes is null)
            {
                return ([.. all], null);
            }

            // Frozen as the air over its first cell is.
            var held = _waters.Held;
            var frozen = all.ConvertAll(lake => held.Air!.FrozenShareIn(held.BlockOf(lake.Id), lake.Level));
            var size = RiverField.SizeOf(_waters.Shape.Radius, _cut.FineSize);
            var whole = Of(others, [], flats, []);

            // As the body's own rivers and lakes did (BodyWaters). Its large rivers pass by small lakes too.
            rivers.MeetLakes(place => At(whole, place), IsNear);
            var gone = LakeField.GivenUp(rivers, place => At(whole, place), _whole, size, IsNear);
            gone.UnionWith(LakeField.GivenUp(_waters.Rivers, whole.At, _whole, size, whole.IsNear));
            var ofBeds = new HashSet<int>();
            if (flats.Count > 0 || _waters.Lakes?.Beds is not null)
            {
                ofBeds = LakeField.GivenUp(rivers, place => At(whole, place), _whole, size, IsNear, ofBeds: true);
                ofBeds.UnionWith(LakeField.GivenUp(_waters.Rivers, whole.At, _whole, size, whole.IsNear, ofBeds: true));

                // What a lake keeps its bed keeps too (LakeField.Without).
                ofBeds.ExceptWith(others.Select(cell => cell.Item1).Where(cell => !gone.Contains(cell)));
            }

            var left = Of([.. others.Where(cell => !gone.Contains(cell.Item1))], gone, [.. flats.Where(cell => !ofBeds.Contains(cell.Item1))], ofBeds);
            rivers.MeetLakes(place => At(left, place), cell => IsNear(cell) && (LakeField.IsAnyNear(gone, cell, _whole) || LakeField.IsAnyNear(ofBeds, cell, _whole)));
            cells.RemoveAll(cell => gone.Contains(cell.Item1));
            flat.RemoveAll(cell => ofBeds.Contains(cell.Item1));
            return ([.. all], cells.Count + gone.Count + flat.Count + ofBeds.Count == 0 ? null : Of(cells, gone, flat, ofBeds));

            bool IsNear(int cell) => whole.IsNear(cell) || _waters.Lakes?.IsNear(cell) == true;

            LakeField Of(List<(int, int)> of, HashSet<int> without, List<(int, int)> flat, HashSet<int> withoutBeds) => new(_whole, [.. all.Select(lake => (double)lake.Level)], of, size, [.. frozen])
            {
                GoneOfOthers = without.Count == 0 ? null : without,
                Beds = flat.Count + withoutBeds.Count == 0 ? null
                    : new(_whole, [.. _beds.Select(bed => (double)bed.Ends)], flat, size) { Brims = [.. _beds.Select(bed => (double)Math.Max(bed.Ends, bed.Brim))], GoneOfOthers = withoutBeds.Count == 0 ? null : withoutBeds },
            };

            LakeField.Near At(LakeField own, double3 place)
            {
                var near = default(LakeField.Near);
                _waters.Lakes?.AddTo(ref near, place, own);
                own.AddTo(ref near, place);
                return near;
            }
        }

        public RiverNetwork Rivers(double least, double wet)
        {
            _brook = (long)Math.Ceiling(RiverShape.DischargeOf(Math.Max(least, wet)) / _waters.Shape.CubicMetres);

            // Wide enough, or what one that is runs to: that takes no look farther than one cell.
            var enough = RiverShape.DischargeOf(least) / _waters.Shape.CubicMetres;
            var isRiver = new bool[_grid.Count];
            for (var cell = 0; cell < isRiver.Length; cell++)
            {
                if (IsStream(cell) && _flow[cell] >= enough)
                {
                    isRiver[cell] = true;
                    if (_down[cell] is >= 0 and var next && IsStream(next))
                    {
                        isRiver[next] = true;
                    }
                }
            }

            // And what goes on as a large river, however little that is.
            for (var cell = 0; cell < isRiver.Length; cell++)
            {
                isRiver[cell] |= GoesOnAsLarge(cell);
            }

            if (_steep is not null)
            {
                BeginAtTheFoot(isRiver);
            }

            // From the ends up, so each comes after the one its water goes to. A circle, should two solves ever make one, has no end.
            var rivers = new List<RiverCell>();
            var place = new int[_grid.Count];
            Array.Fill(place, -1);
            var order = new List<int>();
            for (var (end, done) = (0, 0); end < isRiver.Length; end++)
            {
                if (isRiver[end] && place[end] < 0 && !(_down[end] >= 0 && isRiver[_down[end]]))
                {
                    order.Add(end);
                }

                for (; done < order.Count; done++)
                {
                    var cell = order[done];
                    place[cell] = done;
                    rivers.Add(Made(cell, isRiver, place, enough));
                    for (var slot = 0; slot < BodyGrid.Slots; slot++)
                    {
                        if (_grid.Neighbour(cell, slot) is >= 0 and var above && isRiver[above] && _down[above] == cell)
                        {
                            order.Add(above);
                        }
                    }
                }

                // Two solves may have made a circle, over ground that their mean leaves without a way out. It ends at the lowest number.
                if (end == isRiver.Length - 1 && NextCircle(isRiver, place, order.Count) is >= 0 and var circle)
                {
                    (_down[circle], _isEnd[circle], end) = (-1, true, circle - 1);
                }
            }

            var network = new RiverNetwork(_whole, _waters.Shape, 0, rivers, isPiece: true, _waters.Rivers);
            network.MeetSea(_waters.LandAt, _waters.IsSea);
            return network;
        }

        // Whether a cell's river goes on as a large one, from that one's spring: the one with most water of all that come there. A large river has all its water
        // from its spring on, and mostly more than small ones bring. So this one widens to it evenly on its last stretch, from a brook where next to nothing
        // comes: a large river that begins as wide as it is would stand there out of nowhere.
        private bool GoesOnAsLarge(int cell)
        {
            if (!IsStream(cell) || _down[cell] is not (>= 0 and var spring) || _held[spring] != Water.River
                || _waters.NodeIn(_grid.BodyCell(spring)) is not (>= 0 and var node) || _waters.Rivers.AboveOf(node) >= 0)
            {
                return false;
            }

            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (_grid.Neighbour(spring, slot) is >= 0 and var other && other != cell && IsStream(other) && _down[other] == spring
                    && (_flow[other], _grid.BodyCell(other)).CompareTo((_flow[cell], _grid.BodyCell(cell))) > 0)
                {
                    return false;
                }
            }

            return true;
        }

        // A steep volcano has gullies of its own, and a river's valley would take the place of its flank. So none begins on one: rain sinks into it
        // and comes out at its foot. One that comes from beyond goes on over it.
        private void BeginAtTheFoot(bool[] isRiver)
        {
            var begin = new List<int>();
            for (var cell = 0; cell < isRiver.Length; cell++)
            {
                if (isRiver[cell] && IsOnCone(cell) && !ComesFromBeyond(cell, isRiver, AcrossACone))
                {
                    begin.Add(cell);
                }
            }

            foreach (var cell in begin)
            {
                isRiver[cell] = false;
            }
        }

        private bool IsOnCone(int cell) => _grid.BodyCell(cell) is >= 0 and var number && _steep!.Kept(_whole.Direction(number)) < 1;

        // Whether a river cell on a volcano has water from a river cell that lies on none.
        private bool ComesFromBeyond(int cell, bool[] isRiver, int steps)
        {
            for (var slot = 0; steps > 0 && slot < BodyGrid.Slots; slot++)
            {
                if (_grid.Neighbour(cell, slot) is >= 0 and var above && isRiver[above] && _down[above] == cell && (!IsOnCone(above) || ComesFromBeyond(above, isRiver, steps - 1)))
                {
                    return true;
                }
            }

            return false;
        }

        private RiverCell Made(int cell, bool[] isRiver, int[] place, double enough)
        {
            var next = _down[cell];
            var goesOn = GoesOnAsLarge(cell);
            var water = goesOn ? Math.Max(_flow[cell], Math.Min(_brook, _waters.Rivers.WaterOf(_waters.NodeIn(_grid.BodyCell(next))))) : _flow[cell];
            var made = new RiverCell(_grid.BodyCell(cell), next >= 0 && isRiver[next] ? place[next] : -1, water, _level[cell]) { GoesOn = goesOn };
            if (next >= 0 && (_held[next] != Water.None || IsInLake(next)))
            {
                var node = _held[next] == Water.River ? _waters.NodeIn(_grid.BodyCell(next)) : -1;
                made = made with { Mouth = _grid.BodyCell(next), MouthLevel = _level[next] };
                if (node >= 0)
                {
                    var joint = _waters.Rivers.JointAt(node, _whole.Direction(_grid.BodyCell(cell)), goesOn ? double.PositiveInfinity : _flow[cell] * _waters.Shape.CubicMetres);
                    made = made with { MouthLevel = (float)joint.Level, Joint = joint };
                }
            }
            else if (made.Down < 0)
            {
                made = made with { IsCut = next < 0 ? !_isEnd[cell] : float.IsNaN(_level[next]) };
            }

            // Out of a lake of the region's own, or out of one every region holds: that has no way into the solve's drainage, which takes its
            // water in beside it.
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (_grid.Neighbour(cell, slot) is >= 0 and var beside
                    && ((_down[beside] == cell && IsInLake(beside) && _flow[beside] >= enough) || (_held[beside] == Water.Lake && _level[beside] >= _level[cell] && IsLetOut(cell, _level[beside]))))
                {
                    made = made with { Source = _grid.BodyCell(beside), SourceLevel = _level[beside] };
                }
            }

            return made;
        }

        // Whether a small river comes to a cell's coarse cell from the held lake that stands at a level.
        private bool IsLetOut(int cell, float level)
        {
            var (held, block) = (_waters.Held, _waters.Held.BlockOf(_grid.BodyCell(cell)));
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (held.DonorOver(block, slot) is >= 0 and var donor && held.LeavesALake(donor) && held.LakeIn(donor) == level)
                {
                    return true;
                }
            }

            return false;
        }

        // The lowest number on the body in a circle of river cells that have no place yet; −1 when all have one.
        private int NextCircle(bool[] isRiver, int[] place, int placed)
        {
            for (var start = 0; start < isRiver.Length; start++)
            {
                if (!isRiver[start] || place[start] >= 0)
                {
                    continue;
                }

                // However long the way to it is, after as many steps as there are cells one is in it.
                var cell = start;
                for (var k = 0; k <= isRiver.Length - placed; k++)
                {
                    cell = _down[cell];
                }

                var lowest = cell;
                for (var next = _down[cell]; next != cell; next = _down[next])
                {
                    lowest = _grid.BodyCell(next) < _grid.BodyCell(lowest) ? next : lowest;
                }

                return lowest;
            }

            return -1;
        }

        private bool IsStream(int cell) => !float.IsNaN(_level[cell]) && _held[cell] == Water.None && !IsInLake(cell);

        private bool IsInLake(int cell) => _hollow[cell] >= 0 && _hollows[(_hollow[cell], _home[cell])].IsLake;

        private void Read(int cell, int number, float change, float ground, Span<int> who, Span<double> shares)
        {
            _held[cell] = _waters.Held.At(number, ground, out var level);
            if (_held[cell] != Water.None)
            {
                // The curve may stand higher, where water ahead is held up.
                _level[cell] = _held[cell] == Water.River && _waters.NodeIn(number) is >= 0 and var node ? _waters.Rivers.LevelOf(node) : level;
                return;
            }

            // Its finished ground is known once all are there that share in it.
            var count = _cut.Shares(number, who, shares);
            for (var k = 0; k < count; k++)
            {
                if (SolveOf(who[k]) is null)
                {
                    return;
                }
            }

            var own = SolveOf(_cut.RegionOf(number))!;
            var way = own.WayOf(own.Grid.IndexOfBody(number));
            _flow[cell] = (long)own.FlowOf(own.Grid.IndexOfBody(number));
            _down[cell] = (way & 15) == Ends ? -1 : _grid.Neighbour(cell, way & 15);
            _isEnd[cell] = (way & 15) == Ends;
            _level[cell] = (float)((double)ground + change);
            if (_homes is not null)
            {
                if (_waits.Contains(number))
                {
                    (_level[cell], _down[cell], _isEnd[cell]) = (float.NaN, -1, false);
                    return;
                }

                if (_homeOf.TryGetValue(number, out var at))
                {
                    var (lake, from, isClosed) = _homes[at];
                    _ = _hollows.TryAdd((lake.Id, from), (lake, true));
                    (_hollow[cell], _home[cell], _level[cell]) = (lake.Id, from, lake.Level);
                    (_down[cell], _isEnd[cell]) = isClosed ? (-1, true) : (_down[cell], _isEnd[cell]);
                    _bed[cell] = _bedOf.GetValueOrDefault(number, -1);
                    return;
                }

                // On a floor all rivers are down, whatever the solve's ground was there.
                var isLarge = _waters.Held.IsInBed(number);
                if (isLarge || _bedOf.ContainsKey(number))
                {
                    _bed[cell] = isLarge ? Large : _bedOf[number];
                    _level[cell] = isLarge ? _waters.Held.BedIn(number) : _beds[_bed[cell]].Ends;
                    return;
                }
            }

            if ((way & 15) != Ends && way >> 4 is > 0 and var first)
            {
                var id = own.Grid.BodyCell(first - 1);

                // As the solve of the region it belongs to has it, or as the cell's own if that one has no such hollow. Until the first is there
                // nobody can say.
                var region = _cut.RegionOf(id);
                if (SolveOf(region) is not { } home)
                {
                    (_level[cell], _down[cell], _isEnd[cell]) = (float.NaN, -1, false);
                    return;
                }

                var isHome = home.BeginsAt(home.Grid.IndexOfBody(id));
                region = isHome ? region : _cut.RegionOf(number);
                if (!_hollows.TryGetValue((id, region), out var hollow))
                {
                    var (surface, cells, deep) = isHome ? home.HollowAt(home.Grid.IndexOfBody(id)) : own.HollowAt(first - 1);
                    hollow = (new RegionLake(id, surface, cells), _homes is null && cells >= LeastLake && deep >= ShallowestLake * _scale);
                    _hollows.Add((id, region), hollow);
                }

                (_hollow[cell], _home[cell], _level[cell]) = (id, region, hollow.Lake.Level);
            }
        }

        private void FindHomes()
        {
            for (var k = 0; k < _solves.Length; k++)
            {
                foreach (var (first, lake, cells, isClosed, bed, ends, brim) in _solves[k]?.AllLakes(ShallowestLake * _scale, _waters.Held.WetTimes, DryBasins.Filled * _scale, number => IsWanted(k, _cut.RegionOf(number))) ?? [])
                {
                    var grid = _solves[k]!.Grid;
                    var region = _cut.RegionOf(grid.BodyCell(first));
                    if (bed.Count > 0 && IsNear(region, bed, grid))
                    {
                        Take(k, grid, region, bed, _bedOf, _beds.Count);
                        if (region == _needs[k])
                        {
                            _beds.Add((ends, brim, cells.Count > 0 && IsNear(region, cells, grid) ? lake.Id : -1));
                        }
                    }

                    if (cells.Count == 0 || !IsNear(region, cells, grid))
                    {
                        continue;
                    }

                    Take(k, grid, region, cells, _homeOf, _homes!.Count);
                    if (region == _needs[k])
                    {
                        _homes.Add((lake, region, isClosed));
                    }
                }
            }
        }

        // Which cells are of a lake or a bed, once its home is there; until then those of the asking solve's own region wait.
        private void Take(int k, BodyGrid grid, int region, List<int> cells, Dictionary<int, int> of, int place)
        {
            var isMissing = _needs.AsSpan().IndexOf(region) is >= 0 and var at && _solves[at] is null;
            foreach (var cell in cells)
            {
                var number = grid.BodyCell(cell);
                if (region == _needs[k])
                {
                    _ = of.TryAdd(number, place);
                }
                else if (isMissing && _cut.RegionOf(number) == _needs[k])
                {
                    _waits.Add(number);
                }
            }
        }

        // Of a lake whose home is there, that one's solve says all.
        private bool IsWanted(int asked, int home) => home == _needs[asked] || (_needs.AsSpan().IndexOf(home) is >= 0 and var at && _solves[at] is null);

        private bool IsNear(int home, List<int> cells, BodyGrid grid)
        {
            var around = _cut.SolveGrid(home);
            var (from, to) = (BakeRegions.MarginRows - LakeReach, BakeRegions.MarginRows + BakeRegions.Side + LakeReach);
            foreach (var cell in cells)
            {
                var at = around.IndexOfBody(grid.BodyCell(cell));
                if (at < 0 || at % around.Side < from || at % around.Side >= to || at / around.Side < from || at / around.Side >= to)
                {
                    return false;
                }
            }

            return true;
        }

        private Solve? SolveOf(int region) => _needs.AsSpan().IndexOf(region) is >= 0 and var at ? _solves[at] : null;

        private int Steepest(int cell)
        {
            var (best, most) = (-1, 0.0);
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (_grid.Neighbour(cell, slot) is >= 0 and var other && (_level[cell] - (double)_level[other]) / (slot < 4 ? 1 : 1.414_213_562_373_095_1) is var fall && fall > most)
                {
                    (best, most) = (other, fall);
                }
            }

            return best;
        }
    }

    /// <summary>One solve's layers, and its hollows once they are asked for.</summary>
    private sealed class Solve(BodyMap map, FineGround ground, HeldWaters held)
    {
        private readonly BodyLayer<float> _change = map.Layer<float>(RegionSolveGenerator.Layer);
        private readonly BodyLayer<int>? _ways = map.Layers.Any(layer => layer.Name == RegionRivers.Ways) ? map.Layer<int>(RegionRivers.Ways) : null;
        private readonly BodyLayer<float>? _flow = map.Layers.Any(layer => layer.Name == RegionRivers.Flow) ? map.Layer<float>(RegionRivers.Flow) : null;
        private readonly Dictionary<int, float> _levels = [];
        private int[]? _wet;

        public BodyGrid Grid => map.Grid;

        /// <summary>A cell's value in layer <see cref="RegionRivers.Ways"/>. A solve that failed has no such layer, as its ground is plain, and then
        /// no water has a way.</summary>
        public int WayOf(int cell) => _ways is null ? Ends : _ways[cell];

        /// <summary>The same for <see cref="RegionRivers.Flow"/>.</summary>
        public float FlowOf(int cell) => _flow is null ? 0 : _flow[cell];

        /// <summary>Whether a cell is the first of a hollow.</summary>
        public bool BeginsAt(int cell) => cell >= 0 && WayOf(cell) >> 4 == cell + 1;

        /// <summary>The hollow whose first cell this is: its level, how many cells it has and how deep it is.</summary>
        public (float Level, int Cells, double Deep) HollowAt(int first)
        {
            var level = LevelOf(first);
            _wet ??= [.. Enumerable.Range(0, Grid.Count).Where(cell => WayOf(cell) >> 4 != 0)];
            var (count, lowest) = (0, float.PositiveInfinity);
            foreach (var cell in _wet)
            {
                if (WayOf(cell) >> 4 == first + 1)
                {
                    (count, lowest) = (count + 1, Math.Min(lowest, HeightAt(cell)));
                }
            }

            return (level, count, (double)level - lowest);
        }

        // A hollow's level by its first cell.
        private float LevelOf(int first)
        {
            if (_levels.TryGetValue(first, out var known))
            {
                return known;
            }

            // The first cell on the way out that isn't in it stands at the level. Beside held water that is higher than the ground it is that
            // water's own.
            var spill = first;
            while (WayOf(spill) >> 4 == first + 1)
            {
                spill = Grid.Neighbour(spill, WayOf(spill) & 15);
            }

            var isHeld = held.At(Grid.BodyCell(spill), ground.At(Grid.BodyCell(spill)), out var level) != Water.None;
            level = isHeld ? level : Math.Max(HeightAt(spill), (WayOf(spill) & 15) == Ends ? 0 : float.NegativeInfinity);
            _levels.Add(first, level);
            return level;
        }

        /// <summary>A lake, or a dry basin with or without one.</summary>
        /// <param name="First">The cell that says where its home is.</param>
        /// <param name="Lake">The lake; nothing without cells.</param>
        /// <param name="Cells">Those under water.</param>
        /// <param name="IsClosed">Whether nothing runs over.</param>
        /// <param name="Bed">The cells of a dry basin's bed, those under water too.</param>
        /// <param name="Ends">How high rivers end in it.</param>
        /// <param name="Brim">How high water stood in the bed when there was most.</param>
        public readonly record struct Basin(int First, RegionLake Lake, List<int> Cells, bool IsClosed, List<int> Bed, float Ends, float Brim);

        /// <summary>All its lakes, wherever their homes are: those that run over, and those from which nothing does, as far as their water covers whole
        /// cells, with their beds. None that lies in the bed of one of the body's basins, whose floor is flat.</summary>
        /// <param name="shallowest">How deep one that runs over is at least.</param>
        /// <param name="wetTimes">So many times the water covered a bed (<see cref="Lakes.WetTimes"/>).</param>
        /// <param name="filled">So far over its water a bed reaches at most (<see cref="DryBasins.Filled"/>).</param>
        /// <param name="isWanted">Whether one is asked for whose first cell or end has this number on the body.</param>
        public IEnumerable<Basin> AllLakes(double shallowest, double wetTimes, double filled, Func<int, bool> isWanted)
        {
            var (count, open, ends) = (Grid.Count, new SortedDictionary<int, List<int>>(), new List<int>());
            for (var cell = 0; cell < count; cell++)
            {
                if (WayOf(cell) >> 4 is > 0 and var first)
                {
                    if ((WayOf(cell) & 15) == Ends)
                    {
                        ends.Add(cell);
                    }
                    else if (open.TryGetValue(first - 1, out var others))
                    {
                        others.Add(cell);
                    }
                    else
                    {
                        open.Add(first - 1, [cell]);
                    }
                }
            }

            // Ground is dear, so only what is asked for is worked out: the few cells about each end.
            var isTaken = new HashSet<int>();
            var found = new List<Basin>();
            foreach (var (first, cells) in open)
            {
                if (isWanted(Grid.BodyCell(first)) && IsLake(first, cells))
                {
                    found.Add(new Basin(first, new RegionLake(Grid.BodyCell(first), LevelOf(first), cells.Count), cells, false, [], 0, 0));
                }
            }

            if (ends.Count > 0 && held.Loses is { } water)
            {
                var endOf = EndsOf();
                foreach (var end in ends)
                {
                    if (IsInBed(end))
                    {
                        continue;
                    }

                    var (level, cells) = Spread(end, 1);
                    var isLake = cells.Count >= LeastLake;
                    if (isLake)
                    {
                        isTaken.UnionWith(cells);
                    }

                    if (!isWanted(Grid.BodyCell(end)))
                    {
                        continue;
                    }

                    // Full lakes that only its bed would reach stay.
                    var highest = (isLake ? level : HeightAt(end)) + filled;
                    var bed = wetTimes > 1 ? Spread(end, wetTimes).Cells.FindAll(cell => HeightAt(cell) < highest && !IsInBed(cell) && (!IsInHollow(cell) || cells.Contains(cell) || !IsLake((WayOf(cell) >> 4) - 1, open[(WayOf(cell) >> 4) - 1]))) : [];
                    bed = bed.Count >= LeastLake ? bed : [];
                    if (isLake || bed.Count > 0)
                    {
                        found.Add(new Basin(end, isLake ? new RegionLake(cells.Min(Grid.BodyCell), level, cells.Count) : default, isLake ? cells : [], true, bed, isLake ? level : HeightAt(end), (float)(bed.Count == 0 ? highest : Math.Min(highest, bed.Max(HeightAt)))));
                    }
                }

                (float Level, List<int> Cells) Spread(int end, double times)
                {
                    var cells = new List<int>();
                    var level = LakeBalance.Spread(
                        Grid,
                        end,
                        (long)Math.Min(FlowOf(end) * times, 9.2e18),
                        cell => IsInHollow(cell) ? LevelOf((WayOf(cell) >> 4) - 1) : HeightAt(cell),
                        cell => IsInHollow(cell) ? 0 : water.UnitsIn(held.BlockOf(Grid.BodyCell(cell))) * Grid.Area(cell),
                        cell => endOf[cell],
                        cells,
                        isBed: times > 1).Level;
                    return ((float)level, cells);
                }
            }

            // A full lake that a dry basin's water has reached is part of that.
            return found.Where(lake => lake.IsClosed || !isTaken.Contains(lake.Cells[0]));

            bool IsInHollow(int cell) => WayOf(cell) >> 4 != 0 && (WayOf(cell) & 15) != Ends;

            bool IsInBed(int cell) => held.IsInBed(Grid.BodyCell(cell));

            bool IsLake(int first, List<int> cells) => cells.Count >= LeastLake && (double)LevelOf(first) - cells.Min(HeightAt) >= shallowest && !cells.Exists(IsInBed);
        }

        // Where each cell's water ends.
        private int[] EndsOf()
        {
            var (endOf, way) = (new int[Grid.Count], new Stack<int>());
            Array.Fill(endOf, -1);
            for (var start = 0; start < endOf.Length; start++)
            {
                var cell = start;
                while (endOf[cell] < 0 && (WayOf(cell) & 15) != Ends)
                {
                    way.Push(cell);
                    cell = Grid.Neighbour(cell, WayOf(cell) & 15);
                }

                var end = endOf[cell] < 0 ? endOf[cell] = cell : endOf[cell];
                while (way.TryPop(out var above))
                {
                    endOf[above] = end;
                }
            }

            return endOf;
        }

        private float HeightAt(int cell) => (float)((double)ground.At(Grid.BodyCell(cell)) + _change[cell]);
    }
}

/// <summary>A small lake of a Bake Region.</summary>
/// <param name="Id">The lowest number its cells have on the body.</param>
/// <param name="Level">Metres above the sea.</param>
/// <param name="Cells">How many cells are under water.</param>
internal readonly record struct RegionLake(int Id, float Level, int Cells);
