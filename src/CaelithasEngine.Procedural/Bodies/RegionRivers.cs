using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>A Bake Region's rivers and small lakes, on its finished ground, with some rows around it.</summary>
/// <remarks>
/// <para>
/// <b>What a cell holds follows from the cell alone,</b> whichever region asks: its water is the mean of the solves that share in it, as
/// its ground is; its way is the one its own region's solve gives, or the steepest where finished ground doesn't fall that way; a
/// lake has the level it has in the solve of the region that holds the lowest-numbered of its cells. So neighbours read one river
/// where it goes from one into the other.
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

    /// <summary>A hollow of fewer cells isn't a lake: a river runs through it at the level of its sill.</summary>
    public const int LeastLake = 4;

    /// <summary>Nor is one that is less deep, in metres on ground of Earth's heights.</summary>
    public const double ShallowestLake = 5;

    // How many cells down its way a cell's level is held up by what lies ahead. A reach looks three nodes ahead, and all of them have
    // to lie in the rows looked at.
    private const int Ahead = 1;

    private readonly RegionLake[] _lakes;

    private RegionRivers(RiverNetwork rivers, RegionLake[] lakes) => (Rivers, _lakes) = (rivers, lakes);

    /// <summary>The rivers, also those cells of them that lie in the rows around. At the outermost they are cut.</summary>
    public RiverNetwork Rivers { get; }

    /// <summary>The lakes with a cell in the region or the rows around, by <see cref="RegionLake.Id"/>.</summary>
    public ReadOnlySpan<RegionLake> Lakes => _lakes;

    /// <summary>A region's rivers from the solves there are.</summary>
    /// <param name="cut">How the body is cut.</param>
    /// <param name="region">The region.</param>
    /// <param name="change">Its finished change on <see cref="BakeRegions.FinishedGrid"/>, NaN where a solve is missing.</param>
    /// <param name="solves">As for <see cref="BakeRegions.Finish"/>, with the layers <see cref="Ways"/> and <see cref="Flow"/>.</param>
    /// <param name="shape">What the coarse map gives to all ground.</param>
    /// <param name="waters">The body's waters.</param>
    /// <param name="least">Narrower rivers are left out, in metres.</param>
    public static RegionRivers Of(BakeRegions cut, int region, BodyLayer<float> change, ReadOnlySpan<BodyMap?> solves, MapShape shape, BodyWaters waters, double least)
    {
        var cells = new Cells(cut, region, change, solves, shape, waters);
        return new RegionRivers(cells.Rivers(least), cells.Lakes());
    }

    private sealed class Cells
    {
        private readonly BakeRegions _cut;
        private readonly BodyGrid _grid;
        private readonly BodyWaters _waters;
        private readonly Solve?[] _solves;
        private readonly int[] _needs;
        private readonly double _scale;

        // Of each cell: how high its water or its ground stands (NaN where a solve is missing), what flows out of it, and where to, −1
        // where the water ends or leaves the rows looked at; which hollow it is in, by the lowest cell's number on the body, whether its water
        // ends there, and whether water is held there.
        private readonly float[] _level;
        private readonly long[] _flow;
        private readonly int[] _down;
        private readonly int[] _hollow;
        private readonly bool[] _isEnd;
        private readonly Water[] _held;
        private readonly SortedDictionary<int, (RegionLake Lake, bool IsLake)> _hollows = [];

        public Cells(BakeRegions cut, int region, BodyLayer<float> change, ReadOnlySpan<BodyMap?> solves, MapShape shape, BodyWaters waters)
        {
            (_cut, _grid, _waters, _needs, _scale) = (cut, cut.FinishedGrid(region), waters, cut.Needs(region), waters.Shape.Scale);
            var ground = new FineGround(shape, BodyGrid.Whole(cut.FineSize));
            _solves = new Solve?[solves.Length];
            for (var k = 0; k < solves.Length; k++)
            {
                _solves[k] = solves[k] is { } solve ? new Solve(solve, ground, waters.Held) : null;
            }

            var count = _grid.Count;
            (_level, _flow, _down) = (new float[count], new long[count], new int[count]);
            (_hollow, _isEnd, _held) = (new int[count], new bool[count], new Water[count]);
            Span<int> who = stackalloc int[BakeRegions.MostSharing];
            Span<double> shares = stackalloc double[BakeRegions.MostSharing];
            for (var cell = 0; cell < count; cell++)
            {
                (_level[cell], _hollow[cell], _down[cell]) = (float.NaN, -1, -1);
                if (_grid.BodyCell(cell) is >= 0 and var number)
                {
                    Read(cell, number, change[cell], ground.At(number), who, shares);
                }
            }

            for (var cell = 0; cell < count; cell++)
            {
                if (_down[cell] >= 0 && _hollow[cell] < 0 && !(_level[_down[cell]] < _level[cell]))
                {
                    _down[cell] = Steepest(cell) is >= 0 and var lower ? lower : _down[cell];
                }
            }

            // Two solves may differ a little in what a cell stands at.
            var held = _level.AsSpan().ToArray();
            for (var cell = 0; cell < count; cell++)
            {
                for (var (next, k) = (IsInLake(cell) ? -1 : _down[cell], 0); next >= 0 && k < Ahead; (next, k) = (_down[next], k + 1))
                {
                    _level[cell] = held[next] > _level[cell] ? held[next] : _level[cell];
                }
            }
        }

        public RegionLake[] Lakes() => [.. _hollows.Values.Where(hollow => hollow.IsLake).Select(hollow => hollow.Lake)];

        public RiverNetwork Rivers(double least)
        {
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

            // From the ends up, so each comes after the one its water goes to. A circle, should two solves ever make one, has no end.
            var rivers = new List<RiverCell>();
            var place = new int[_grid.Count];
            var order = new List<int>();
            for (var (end, done) = (0, 0); end < isRiver.Length; end++)
            {
                if (isRiver[end] && !(_down[end] >= 0 && isRiver[_down[end]]))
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
            }

            return new RiverNetwork(BodyGrid.Whole(_cut.FineSize), _waters.Shape, 0, rivers, isPiece: true);
        }

        private RiverCell Made(int cell, bool[] isRiver, int[] place, double enough)
        {
            var next = _down[cell];
            var made = new RiverCell(_grid.BodyCell(cell), next >= 0 && isRiver[next] ? place[next] : -1, _flow[cell], _level[cell]);
            if (next >= 0 && !isRiver[next] && !float.IsNaN(_level[next]))
            {
                var node = _held[next] == Water.River ? _waters.NodeIn(_grid.BodyCell(next)) : -1;
                made = made with { Mouth = _grid.BodyCell(next), MouthLevel = _level[next] };
                if (node >= 0 && _waters.Rivers.DownOf(node) >= 0)
                {
                    var joint = _waters.Rivers.JointAt(node, _grid.BodyCell(cell), _flow[cell] * _waters.Shape.CubicMetres);
                    made = made with { MouthLevel = (float)joint.Level, Joint = joint };
                }
            }
            else if (made.Down < 0)
            {
                made = made with { IsCut = !_isEnd[cell] };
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

        private bool IsStream(int cell) => !float.IsNaN(_level[cell]) && _held[cell] == Water.None && !IsInLake(cell);

        private bool IsInLake(int cell) => _hollow[cell] >= 0 && _hollows[_hollow[cell]].IsLake;

        private void Read(int cell, int number, float change, float ground, Span<int> who, Span<double> shares)
        {
            _held[cell] = _waters.Held.At(number, ground, out var level);
            if (_held[cell] != Water.None)
            {
                // The curve may stand a little higher, beside a lake.
                _level[cell] = _held[cell] == Water.River && _waters.NodeIn(number) is >= 0 and var node ? _waters.Rivers.LevelOf(node) : level;
                return;
            }

            var flow = 0.0;
            var count = _cut.Shares(number, who, shares);
            for (var k = 0; k < count; k++)
            {
                if (SolveOf(who[k]) is not { } sharing)
                {
                    return;
                }

                flow += shares[k] * sharing.FlowOf(sharing.Grid.IndexOfBody(number));
            }

            var own = SolveOf(_cut.RegionOf(number))!;
            var way = own.WayOf(own.Grid.IndexOfBody(number));
            _flow[cell] = (long)flow;
            _down[cell] = (way & 15) == Ends ? -1 : _grid.Neighbour(cell, way & 15);
            _isEnd[cell] = (way & 15) == Ends;
            _level[cell] = (float)((double)ground + change);
            if (way >> 4 is > 0 and var first)
            {
                var id = own.Grid.BodyCell(first - 1);
                if (!_hollows.TryGetValue(id, out var hollow))
                {
                    // In the solve of the region it belongs to, if that has it too. Until that solve is there nobody can say.
                    if (SolveOf(_cut.RegionOf(id)) is not { } home)
                    {
                        (_level[cell], _down[cell]) = (float.NaN, -1);
                        return;
                    }

                    var lake = home.HollowAt(home.Grid.IndexOfBody(id)) ?? own.HollowAt(first - 1)!.Value;
                    hollow = (new RegionLake(id, lake.Level, lake.Cells), lake.Cells >= LeastLake && lake.Deep >= ShallowestLake * _scale);
                    _hollows.Add(id, hollow);
                }

                (_hollow[cell], _level[cell]) = (id, hollow.Lake.Level);
            }
        }

        private Solve? SolveOf(int region) => _needs.AsSpan().IndexOf(region) is >= 0 and var at ? _solves[at] : null;

        private int Steepest(int cell)
        {
            var (best, most) = (-1, 0.0);
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (_grid.Neighbour(cell, slot) is >= 0 and var other && (_level[cell] - _level[other]) / (slot < 4 ? 1 : 1.414_213_562_373_095_1) is var fall && fall > most)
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
        private int[]? _wet;

        public BodyGrid Grid => map.Grid;

        /// <summary>A cell's value in layer <see cref="RegionRivers.Ways"/>. A solve that failed has no such layer, as its ground is plain, and then
        /// no water has a way.</summary>
        public int WayOf(int cell) => _ways is null ? Ends : _ways[cell];

        /// <summary>The same for <see cref="RegionRivers.Flow"/>.</summary>
        public float FlowOf(int cell) => _flow is null ? 0 : _flow[cell];

        /// <summary>The hollow whose first cell this is: its level, how many cells it has and how deep it is. Null where none begins.</summary>
        public (float Level, int Cells, double Deep)? HollowAt(int first)
        {
            if (first < 0 || WayOf(first) >> 4 != first + 1)
            {
                return null;
            }

            // The first cell on the way out that isn't in it stands at the level. Beside held water that is higher than the ground it is that
            // water's own.
            var spill = first;
            while (WayOf(spill) >> 4 == first + 1)
            {
                spill = Grid.Neighbour(spill, WayOf(spill) & 15);
            }

            _wet ??= [.. Enumerable.Range(0, Grid.Count).Where(cell => WayOf(cell) >> 4 != 0)];
            var isHeld = held.At(Grid.BodyCell(spill), ground.At(Grid.BodyCell(spill)), out var level) != Water.None;
            level = isHeld ? level : Math.Max(HeightAt(spill), (WayOf(spill) & 15) == Ends ? 0 : float.NegativeInfinity);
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

        private float HeightAt(int cell) => (float)((double)ground.At(Grid.BodyCell(cell)) + _change[cell]);
    }
}

/// <summary>A small lake of a Bake Region.</summary>
/// <param name="Id">The lowest number its cells have on the body.</param>
/// <param name="Level">Metres above the sea.</param>
/// <param name="Cells">How many cells are under water.</param>
internal readonly record struct RegionLake(int Id, float Level, int Cells);
