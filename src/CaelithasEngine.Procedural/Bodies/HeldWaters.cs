using System.Runtime.InteropServices;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Climate;
using CaelithasEngine.Procedural.Terrain;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>The waters of a body that every Bake Region holds alike: its large rivers, lakes and seas, laid out on fine cells from
/// the coarse map alone (ADR 0032).</summary>
/// <remarks>
/// <para>
/// Made once for a body, so solves only look cells up and can't disagree. Rivers are laid from their mouths upwards: each step
/// from one coarse cell to the next becomes a way over fine cells, the cheapest through both, that ends at the first cell of its
/// own river. So two of them never share a bed before they meet. Then their levels follow: a river cuts through what stands
/// higher ahead of it, and never rises on its way down.
/// </para>
/// <para>
/// <b>Depth.</b> A coarse cell's height is the mean of ground 39 km wide on Earth, and a river lies below that. How far follows
/// from how high the cells around it stand: <c>2.2 · relief^¾</c> metres. Both numbers are fitted to the large rivers of Earth
/// (<c>docs/design/planet-drainage.md</c>). A bed never lies below the lake or the sea it runs to.
/// </para>
/// <para>
/// <b>Lakes</b> of a body whose ground has water in them reach as far as finer ground lets them (<see cref="LakeReach"/>). Elsewhere they keep the level the
/// coarse map gives them, and under water is what lies below it in the lake's own coarse cells.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class HeldWaters
{
    // Metres below the mean for a metre of relief, on ground of Earth's heights.
    private const double DepthPerRelief = 2.2;

    // Metres of climb, on ground of Earth's heights, that cost a river as much as going one more cell.
    private const double Climb = 300;

    // A fine cell costs a river up to so many times more than its way alone, by a number of its own. Where ground is even the
    // cheapest way would be a straight line, and a third of all large rivers ran straight for 50 km and more. With this it is as
    // much as on Earth, a sixth.
    private const double Winding = 2.5;

    // A step over a cell's corner, against one over its edge.
    private const double Diagonal = 1.414_213_562_373_095_1;

    // So far under the lowest cell of dry low ground its level is said to be, on ground of Earth's heights: finer ground dips deeper than a cell's middle.
    private const double UnderAll = 1_000;

    private const int Fineness = BakeRegions.Fineness;
    private const int BlockCells = Fineness * Fineness;

    /// <summary>A step that can't be cut counts as so many coarse cells' ways: some 50 ms, about a piece of its own.</summary>
    public const int StepWays = 4_000;

    // The coarse cells one way may cross: its own and the next, those over the edges of its own, and those around the next. So a way
    // knows at most 224 fine cells.
    private const int MostBlocks = 2 + 4 + BodyGrid.Slots;

    private readonly BodyGrid _coarse;
    private readonly BodyGrid _fine;
    private readonly HeightLimits _limits;
    private readonly Seed _seed;

    // Only while ways are laid: it remembers all it was asked for.
    private FineGround _ground;
    private readonly double _noise;
    private Laying? _laying;

    // How far lakes reach, null for a body whose lakes have no water in the ground, and what is to do once that is known.
    private readonly LakeReach? _reach;
    private Settling? _settling;

    // The water of LakeReach that a coarse cell's lowest wet ground lies in, or for a dry one of a lake the lake's largest; −1 for none.
    private readonly int[]? _waterIn;
    private readonly int[] _next;
    private readonly long[] _water;
    private readonly float[] _surface;
    private readonly bool[] _isLake;

    // The fine cells of a dry basin's bed that lie beside another lake's coarse cell, a bit each; null for a body without a dry basin.
    private readonly ushort[]? _beside;

    // How high rivers end in a dry basin's bed, by coarse cell, and below what height its fine cells are of it; null for a body without one.
    private readonly (float Ends, float Below)[]? _flat;

    // Where a dry basin's water ends: no sea, though nothing goes on from there.
    private readonly bool[] _isDryEnd;

    // Low ground about basins under the sea's level that the land keeps from the sea, and the coarse cells of basins that the sea takes (LowGround); null for
    // a body without such a basin.
    private HashSet<int>? _dryLow;
    private HashSet<int>? _taken;

    // How far the sea reaches into the map's land; null for a body without a sea.
    private readonly SeaReach? _sea;
    private readonly bool[] _isLarge;
    private readonly bool[] _leavesSmall;

    // Metres by which the land falls along a large river, for each radius of the body along it.
    private float[]? _slopes;

    // The rivers' cells, each after the one its water goes to, and where each stands in that list.
    private readonly List<Bed> _beds = [];
    private readonly Dictionary<int, int> _rivers = [];

    /// <param name="map">The body's coarse map, with every layer of its Bake.</param>
    /// <param name="ground">Coarse ground on fine cells.</param>
    /// <param name="limits">How far a river may lie off it.</param>
    /// <param name="seed">Bends the rivers' ways where the ground is even.</param>
    /// <param name="noise">The share of the ground's small hills that noise makes, 0 to 1 (1 − <see cref="RiverField.Share"/>).</param>
    /// <param name="lakes">The body, where its lakes lose water to the air (<see cref="LakeStage"/>); null where every hollow is full.</param>
    /// <param name="sea">How far the sea reaches into the map's land, worked out to its end; null for a body without a sea.</param>
    /// <remarks>Rivers have no way yet: <see cref="Lay(int)"/>.</remarks>
    public HeldWaters(BodyMap map, FineGround ground, HeightLimits limits, Seed seed, double noise, LakeParameters? lakes = null, SeaReach? sea = null)
    {
        (_coarse, _ground, _limits, _seed, _noise, _sea) = (map.Grid, ground, limits, seed, noise, sea);
        _fine = BodyGrid.Whole(_coarse.Size * Fineness);
        (_next, _water, _surface) = (new int[_coarse.Count], new long[_coarse.Count], new float[_coarse.Count]);
        (_isLake, _isLarge, _leavesSmall) = (new bool[_coarse.Count], new bool[_coarse.Count], new bool[_coarse.Count]);
        var (height, downstream) = (map.Layer<float>(HeightStage.Layer), map.Layer<byte>(DrainageStage.Downstream));
        var runoff = map.Layer<float>(RainStage.Runoff);
        for (var cell = 0; cell < _next.Length; cell++)
        {
            _next[cell] = downstream[cell] == DrainageStage.Ends ? Drainage.Outlet : _coarse.Neighbour(cell, downstream[cell]);
            _water[cell] = _next[cell] < 0 ? 0 : (long)(runoff[cell] * Erosion.UnitsPerMetre) * _coarse.Area(cell);
            _surface[cell] = Math.Max(0, height[cell]);
        }

        var isSill = new bool[_coarse.Count];
        var inLake = map.Layer<int>(DrainageStage.Lake);
        var (all, closed) = (Lake.Of(map), new Dictionary<int, List<int>>());
        foreach (var lake in all)
        {
            _surface[lake.Id] = lake.Level;
            if (lake.IsClosed)
            {
                closed.Add(lake.Id, []);
            }
            else
            {
                isSill[lake.Spill] = true;
            }
        }

        _isDryEnd = new bool[_coarse.Count];
        for (var cell = 0; cell < _next.Length; cell++)
        {
            if (inLake[cell] >= 0)
            {
                // A lake's first cell has its number, so its level is there already.
                (_isLake[cell], _surface[cell]) = (true, _surface[inLake[cell]]);
                if (closed.TryGetValue(inLake[cell], out var bed))
                {
                    bed.Add(cell);
                    _isDryEnd[cell] = _next[cell] < 0;
                }
            }
            else
            {
                // One to which nothing comes has no bed.
                _isDryEnd[cell] = lakes is { Lakes.Evaporation: not 0 } && _next[cell] < 0 && height[cell] >= 0;
            }
        }

        // Before any water is added up: what has come to the sea runs no farther.
        if (sea is not null)
        {
            _taken = EndAtTheSea(sea, inLake);
            all = [.. all.Where(lake => !sea.Opens(lake.Id))];
            Array.Clear(isSill);
            foreach (var lake in all)
            {
                if (!lake.IsClosed)
                {
                    isSill[lake.Spill] = true;
                }
            }
        }

        var water = lakes is { Lakes.Evaporation: not 0 } body && all.Length > 0 ? new OpenWater(body, map) : null;
        HasLakes = lakes is { Lakes.HaveWater: true };
        Air = water ?? (lakes is { } own && (HasLakes || own.Lakes.Evaporation != 0) ? new OpenWater(own, map) : null);
        Loses = lakes is { Lakes.Evaporation: not 0 } ? Air : null;
        var loss = water is null ? null : DryBasins.LossOf(map, water, all);
        _beside = closed.Count > 0 ? new ushort[_coarse.Count] : null;
        WetTimes = HasLakes && Loses is not null ? lakes!.Value.Lakes.WetTimes : 1;
        _flat = closed.Count > 0 && WetTimes > 1 ? new (float, float)[_coarse.Count] : null;
        _flat?.AsSpan().Fill((float.NaN, float.NaN));
        foreach (var basin in all)
        {
            foreach (var cell in closed.GetValueOrDefault(basin.Id) ?? [])
            {
                _beside![cell] = BesideOthers(cell, inLake);
            }
        }

        if (HasLakes)
        {
            foreach (var basin in all)
            {
                if (closed.TryGetValue(basin.Id, out var bed))
                {
                    var end = bed.Find(cell => _next[cell] < 0);
                    _water[end] = (long)(runoff[end] * Erosion.UnitsPerMetre) * _coarse.Area(end);
                }
            }

            _waterIn = new int[_coarse.Count];
            _reach = new LakeReach(_coarse, _ground, inLake, all, _next, _isDryEnd, _water, cell => IsSeaAt(cell, _ground.At(cell)), water);
            _settling = new Settling(all, closed, height, inLake, isSill, water);
            return;
        }

        var order = SourcesFirst(_next);
        foreach (var cell in order)
        {
            if (_next[cell] >= 0)
            {
                if (loss is not null && inLake[cell] >= 0 && inLake[_next[cell]] != inLake[cell] && loss.TryGetValue(inLake[cell], out var lost))
                {
                    _water[cell] = Math.Max(0, _water[cell] - lost);
                }

                _water[_next[cell]] += _water[cell];
            }
        }

        foreach (var basin in all)
        {
            if (!closed.TryGetValue(basin.Id, out var bed))
            {
                continue;
            }

            // Dry, or with water on some of its fine cells.
            var end = bed.Find(cell => _next[cell] < 0);
            _water[end] += (long)(runoff[end] * Erosion.UnitsPerMetre) * _coarse.Area(end);
            var (heights, losses) = DryBasins.CellsOf(_coarse, bed, water!, this, _ground);
            var level = (float)DryBasins.LevelOf(heights, losses, _water[end]);
            foreach (var cell in bed)
            {
                (_isLake[cell], _surface[cell]) = float.IsNaN(level) ? (false, Math.Max(0, height[cell])) : (true, level);
            }
        }

        _laying = new Laying(order, height, isSill);
    }

    // How far lakes reach, then what that makes of the coarse cells, and again if the sea takes a basin then. Whether all of it is done.
    private bool Settle(Settling settling, ref int most)
    {
        for (var whole = most; ; settling.Step++)
        {
            if (settling.Step == 0)
            {
                if (!_reach!.Look(ref most))
                {
                    return false;
                }

                continue;
            }

            if (!MayStep(ref most, whole))
            {
                return false;
            }

            if (settling.Step == 1)
            {
                SettleLakes(settling);
            }
            else if (TakesABasin(settling.Height, settling.InLake, _limits))
            {
                settling.Step = -1;
            }
            else
            {
                (_laying, _settling) = (new Laying(_reach!.Order, settling.Height, settling.IsSill), null);
                return true;
            }
        }
    }

    /// <summary>Whether one more step that can't be cut fits into a piece of the work: always as the first of it.</summary>
    /// <param name="most">What is left of the piece, in coarse cells' ways. A step takes <see cref="StepWays"/> of it.</param>
    /// <param name="whole">What there was at first.</param>
    public static bool MayStep(ref int most, int whole)
    {
        if (most <= 0 || (most < whole && most < StepWays))
        {
            return false;
        }

        most = Math.Max(0, most - StepWays);
        return true;
    }

    // Lakes as far as they reach, coarse cell by coarse cell, and the beds of those without a way out.
    private void SettleLakes(Settling settling)
    {
        var (all, closed, height, isSill, water) = (settling.All, settling.Closed, settling.Height, settling.IsSill, settling.Water);
        var (reach, largest) = (_reach!, new Dictionary<int, int>());
        _flat?.AsSpan().Fill((float.NaN, float.NaN));
        for (var block = 0; block < _next.Length; block++)
        {
            (_isLake[block], _surface[block], _waterIn![block]) = (false, IsTaken(block) ? 0 : Math.Max(0, height[block]), -1);
        }

        for (var k = 0; k < reach.Waters.Count; k++)
        {
            if (reach.Waters[k] is { Cells.Count: > 0 } one && (!largest.TryGetValue(one.Lake, out var other) || reach.Waters[other].Cells.Count < one.Cells.Count))
            {
                largest[one.Lake] = k;
            }
        }

        foreach (var lake in all)
        {
            var number = largest.GetValueOrDefault(lake.Id, -1);
            foreach (var block in reach.BlocksOf(lake.Id))
            {
                var hasWater = number >= 0 && !reach.BayBlocks.Contains(block);
                (_isLake[block], _surface[block], _waterIn![block]) = hasWater ? (true, reach.Waters[number].Level, number) : (false, Math.Max(0, height[block]), -1);
            }
        }

        // Where any of its ground is wet, the lowest says of which water.
        var lowest = new Dictionary<int, (float Height, int Cell)>();
        for (var k = 0; k < reach.Waters.Count; k++)
        {
            foreach (var cell in reach.Waters[k].Cells)
            {
                var (block, here) = (BlockOf(cell), (_ground.At(cell), cell));
                if (!lowest.TryGetValue(block, out var before) || here.CompareTo(before) < 0)
                {
                    lowest[block] = here;
                    (_isLake[block], _surface[block], _waterIn![block]) = (true, reach.Waters[k].Level, k);
                }
            }
        }

        for (var block = 0; block < _next.Length; block++)
        {
            if (reach.BayBlocks.Contains(block))
            {
                (_taken ??= []).Add(block);
            }
        }

        // One that runs out elsewhere has no sill on the map.
        Array.Clear(isSill);
        foreach (var lake in all)
        {
            if (!lake.IsClosed)
            {
                isSill[lake.Spill] |= !reach.RunsOver(lake.Id);
            }
            else if (_flat is not null && !reach.RunsOver(lake.Id))
            {
                var bed = closed[lake.Id];
                var (heights, losses) = DryBasins.CellsOf(_coarse, bed, water!, this, _ground);
                var was = DryBasins.LevelOf(heights, losses, _water[bed.Find(cell => _next[cell] < 0)] * WetTimes);
                if (double.IsNaN(was))
                {
                    continue;
                }

                var ends = largest.TryGetValue(lake.Id, out var number) ? reach.Waters[number].Level : Math.Max(0, heights[0]);
                foreach (var cell in bed)
                {
                    _flat[cell] = (ends, (float)Math.Max(ends, Math.Min(was, ends + (DryBasins.Filled * _limits.Scale))));
                }
            }
        }
    }

    // Whether a fine cell of no lake is under the sea.
    private bool IsSeaAt(int cell, float height) => height < 0 && ((IsAtTheSea(BlockOf(cell)) && _sea?.IsOnlyCoarse(cell) != true) || _sea?.Reaches(cell) == true || _reach?.Bay.Contains(cell) == true);

    // The coarse cells of hollows that are part of the sea; null for none.
    private HashSet<int>? EndAtTheSea(SeaReach sea, BodyLayer<int> inLake)
    {
        HashSet<int>? taken = null;
        foreach (var (block, next) in sea.Turned)
        {
            _next[block] = next;
        }

        for (var block = 0; block < _next.Length; block++)
        {
            if (inLake[block] >= 0 && sea.Opens(inLake[block]))
            {
                (taken ??= []).Add(block);
                (_isLake[block], _surface[block], _isDryEnd[block]) = (false, 0, false);
            }

            _next[block] = sea.Ends(block) ? Drainage.Outlet : _next[block];
        }

        return taken;
    }

    // Whether any fine cell of a coarse one lies under the sea's level.
    private bool HasLow(int block)
    {
        Span<int> cells = stackalloc int[BlockCells];
        CellsOf(block, cells);
        foreach (var cell in cells)
        {
            if (_ground.At(cell) < 0)
            {
                return true;
            }
        }

        return false;
    }

    // What the sea takes loses its lake or bed, and then what hangs together may be another: so it is asked again until nothing more is taken.
    private bool TakesABasin(BodyLayer<float> height, BodyLayer<int> inLake, HeightLimits limits)
    {
        var basins = new List<int>();
        for (var block = 0; block < _isLake.Length; block++)
        {
            if ((_isLake[block] && _surface[block] < 0) || (_flat is not null && _flat[block].Ends < 0))
            {
                var first = FirstCellOf(block);
                for (var k = 0; k < BlockCells; k++)
                {
                    var cell = first + (k % Fineness) + (k / Fineness * _fine.Size);
                    if (KindOf(cell) == LowKind.Basin)
                    {
                        basins.Add(cell);
                    }
                }
            }
        }

        if (basins.Count == 0)
        {
            return false;
        }

        var pieces = new LowGround(_fine, KindOf, _ground.PointAt, limits.Scale).PiecesAbout(basins);
        var ids = pieces.Where(piece => piece.IsReached).SelectMany(piece => piece.Cells).Where(cell => KindOf(cell) == LowKind.Basin).Select(LakeOf).ToHashSet();
        if (ids.Count == 0)
        {
            // Under all of its ground, so that none of it is wet.
            var dry = pieces.Select(piece => (piece.Cells.Min(_ground.At) - (UnderAll * limits.Scale), piece.Cells)).ToArray();
            (_dryLow, DryPieces) = ([.. pieces.SelectMany(piece => piece.Cells).Where(cell => KindOf(cell) == LowKind.Low)], dry);
            return false;
        }

        _taken ??= [];
        for (var block = 0; block < _isLake.Length; block++)
        {
            if ((inLake[block] >= 0 && ids.Contains(inLake[block])) || (_waterIn![block] is >= 0 and var number && ids.Contains(_reach!.Waters[number].Lake)))
            {
                // Its rivers end in it as in the sea: in the first of its coarse cells that has any. From there on to the next one no river runs, or a piece
                // of it would lie on the land between two arms of the sea.
                _taken.Add(block);
                _next[block] = HasLow(block) ? Drainage.Outlet : _next[block];
                (_isLake[block], _surface[block], _isDryEnd[block], _waterIn![block]) = (false, 0, false, -1);
                if (_flat is not null)
                {
                    _flat[block] = (float.NaN, float.NaN);
                }
            }
        }

        _reach!.Take(ids);
        return true;

        int LakeOf(int cell) => _reach!.WaterOf.TryGetValue(cell, out var number) ? _reach.Waters[number].Lake : inLake[BlockOf(cell)];

        LowKind KindOf(int cell)
        {
            var (block, ground) = (BlockOf(cell), _ground.At(cell));
            if (IsInLake(cell, block, ground))
            {
                return LevelIn(cell, block) < 0 ? LowKind.Basin : LowKind.Land;
            }

            return IsInBed(cell, ground) ? _flat![block].Ends < 0 ? LowKind.Basin : LowKind.Land
                : ground >= 0 ? LowKind.Land
                : (height[block] < 0 && inLake[block] < 0) || _sea?.Reaches(cell) == true || _reach!.Bay.Contains(cell) ? LowKind.Sea : LowKind.Low;
        }
    }

    /// <summary>The coarse cells of hollows and basins that the sea takes: they have no lake and no bed, and their rivers end in the sea.</summary>
    public IReadOnlyCollection<int> Taken => _taken ?? (IReadOnlyCollection<int>)[];

    /// <summary>Whether a coarse cell of the map's land holds a piece of the sea, in which all of its water ends. The next one gets none of it.</summary>
    public bool EndsAtTheSea(int block) => _sea?.Ends(block) == true;

    /// <summary>The low ground about each basin under the sea's level, and that basin's cells, that the land keeps from the sea, with a level that lies under
    /// all of it.</summary>
    public IReadOnlyList<(double Level, List<int> Cells)> DryPieces { get; private set; } = [];

    /// <summary>The lakes on fine cells, each water by its own; none for a body whose lakes have no water in the ground.</summary>
    public IReadOnlyList<LakeWater> LakeWaters => _reach?.Waters ?? [];

    /// <summary>What coarse cells lose under a lake; null where the body asks for none that lose anything.</summary>
    public OpenWater? Loses { get; }

    /// <summary>The same also where nothing is lost, for how cold a lake is; null for a body that asks for nothing about its lakes.</summary>
    public OpenWater? Air { get; }

    /// <summary>Whether lakes have water in the ground, those of regions too (<see cref="Lakes.HaveWater"/>).</summary>
    public bool HasLakes { get; }

    /// <summary>Whether every river has its way. Before, nothing may be asked for but <see cref="BedOf(BodyLayer{float}, int)"/>.</summary>
    public bool IsLaid => _laying is null && _settling is null;

    /// <summary>Goes on: first how far lakes reach (<see cref="LakeReach.Look"/>), then more rivers, from the mouths upwards.</summary>
    /// <param name="most">How many coarse cells' ways at most, one or more.</param>
    /// <returns><see cref="IsLaid"/>.</returns>
    public bool Lay(int most) => Lay(ref most);

    /// <summary>The same, and what is left of <paramref name="most"/> afterwards.</summary>
    public bool Lay(ref int most)
    {
        if (_settling is { } settling && !Settle(settling, ref most))
        {
            return false;
        }

        if (_laying is not { } laying)
        {
            return true;
        }

        var (bed, isSill) = (laying.Bed, laying.IsSill);
        var large = Erosion.LargeRiver(_coarse.Count);
        for (; laying.Left > 0 && most > 0; laying.Left--)
        {
            var cell = laying.Order[laying.Left - 1];
            var next = _next[cell];
            _isLarge[cell] = _water[cell] >= large && next >= 0;
            bed[cell] = next < 0 || _isLake[cell] || isSill[cell] ? _surface[cell] : BedOf(laying.Height, cell);
            if (_isLarge[cell] && !(IsOneLake(cell, next) && HasWater(cell) && HasWater(next)))
            {
                _isLarge[cell] = TryLay(cell, bed[cell], bed[next]);
                most--;
            }
        }

        if (laying.Left > 0)
        {
            return false;
        }

        for (var cell = 0; cell < _leavesSmall.Length; cell++)
        {
            _leavesSmall[cell] = _isLake[cell] && !_isLarge[cell] && _next[cell] >= 0 && !IsOneLake(cell, _next[cell]) && HasWater(cell);
        }

        Level();
        Fall(laying.Height);
        (_ground, _laying) = (null!, null);
        return true;
    }

    /// <summary>The neighbour of a coarse cell that sends its water there; −1 where that one doesn't.</summary>
    public int DonorOver(int block, int slot) => _coarse.Neighbour(block, slot) is >= 0 and var other && _next[other] == block ? other : -1;

    /// <summary>A coarse cell's first fine one.</summary>
    public int FirstCellOf(int block)
    {
        var (face, x, y) = _coarse.Place(block);
        return BodyGrid.Number(face, x * Fineness, y * Fineness, _fine.Size);
    }

    /// <summary>How many fine cells rivers hold.</summary>
    public int RiverCells => _rivers.Count;

    /// <summary>One of the <see cref="RiverCells"/>, each after the one its water goes to: the fine cell, the coarse one whose river it is,
    /// and the water's surface.</summary>
    public (int Cell, int Block, float Level) RiverAt(int index) => (_beds[index].Cell, _beds[index].Block, _beds[index].Level);

    /// <summary>Where <see cref="RiverAt"/> has a fine cell; −1 for one without a river.</summary>
    public int IndexOf(int cell) => _rivers.TryGetValue(cell, out var river) ? river : -1;

    /// <summary>The coarse cell another one's water goes to; −1 where it ends.</summary>
    public int NextOf(int block) => _next[block];

    /// <summary>The level of the lake in a coarse cell; NaN for one without a lake.</summary>
    public float LakeIn(int block) => _isLake[block] ? _surface[block] : float.NaN;

    /// <summary>As <see cref="Lakes.WetTimes"/>: 1 where no basin has a bed.</summary>
    public double WetTimes { get; }

    /// <summary>How high rivers end in the bed of a coarse cell's dry basin: at the level of its water, or on its lowest ground. NaN for one without a
    /// bed, as where <see cref="Lakes.WetTimes"/> asks for none.</summary>
    public float BedIn(int block) => _flat is null ? float.NaN : _flat[block].Ends;

    /// <summary>Whether a fine cell lies in such a bed: water covered it when there was more. What stands there today does too.</summary>
    /// <param name="cell">The fine cell's number on the body.</param>
    /// <param name="height">Coarse ground there.</param>
    public bool IsInBed(int cell, float height) => _flat is not null && BlockOf(cell) is var block && height < _flat[block].Below && MayBeWet(cell, block) && !IsByOther(cell, block);

    /// <summary>Whether a fine cell can have the water of its coarse cell's lake. One of a dry basin's bed beside another lake can't.</summary>
    /// <remarks>A bed may reach up to a full lake, or to another bed over the divide. The ground there goes down to that one, often below this one's
    /// water, and without a dry cell between them one level would end at the other as a wall.</remarks>
    /// <param name="cell">The fine cell's number on the body.</param>
    /// <param name="block">The coarse one it lies in.</param>
    public bool MayBeWet(int cell, int block)
    {
        if (_beside is null || _beside[block] == 0)
        {
            return true;
        }

        var (_, x, y) = _fine.Place(cell);
        return (_beside[block] >> ((y % Fineness * Fineness) + (x % Fineness)) & 1) == 0;
    }

    private bool IsInLake(int cell, int block, float height) => _reach is null ? _isLake[block] && height < _surface[block] && MayBeWet(cell, block) : _reach.WaterOf.ContainsKey(cell);

    private float LevelIn(int cell, int block) => _reach is not null && _reach.WaterOf.TryGetValue(cell, out var number) ? _reach.Waters[number].Level : _surface[block];

    // Two coarse cells of one lake, between which no river runs.
    private bool IsOneLake(int block, int other) => _isLake[block] && _isLake[other] && (_waterIn is null || _waterIn[block] == _waterIn[other]);

    // Whether a cell of a basin's bed has another lake's water, or lies beside it.
    private bool IsByOther(int cell, int block)
    {
        if (_reach is null)
        {
            return false;
        }

        for (var slot = -1; slot < BodyGrid.Slots; slot++)
        {
            if ((slot < 0 ? cell : _fine.Neighbour(cell, slot)) is >= 0 and var other && _reach.WaterOf.TryGetValue(other, out var number) && !_reach.IsOf(block, _reach.Waters[number].Lake))
            {
                return true;
            }
        }

        return false;
    }

    private ushort BesideOthers(int block, BodyLayer<int> inLake)
    {
        Span<int> cells = stackalloc int[BlockCells];
        CellsOf(block, cells);
        var beside = 0;
        for (var k = 0; k < cells.Length; k++)
        {
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (_fine.Neighbour(cells[k], slot) is >= 0 and var other && inLake[BlockOf(other)] is >= 0 and var lake && lake != inLake[block])
                {
                    beside |= 1 << k;
                }
            }
        }

        return (ushort)beside;
    }

    /// <summary>The level at which a fine cell is held: the water's surface, of a river as of a lake and the sea.</summary>
    /// <param name="cell">The fine cell's number on the body.</param>
    /// <param name="height">Coarse ground there.</param>
    /// <param name="level">Metres above the sea.</param>
    /// <returns>Which of them it is, <see cref="Water.None"/> for land.</returns>
    public Water At(int cell, float height, out float level)
    {
        var block = BlockOf(cell);
        if (IsInLake(cell, block, height))
        {
            level = LevelIn(cell, block);
            return Water.Lake;
        }

        if (_rivers.TryGetValue(cell, out var river))
        {
            level = _beds[river].Level;
            return Water.River;
        }

        level = 0;
        return IsSeaAt(cell, height) && _dryLow?.Contains(cell) != true ? Water.Sea : Water.None;
    }

    /// <summary>The runoff of a coarse cell and all above it, in the units of <see cref="Erosion.Wear"/>.</summary>
    public long WaterOf(int block) => _water[block];

    /// <summary>The fine cell a river's water goes to from another: a river's again, a lake's or the sea's; −1 where it ends on dry
    /// ground and for a cell without a river. It lies beside the first but for ponds in between.</summary>
    public int DownOf(int cell) => _rivers.TryGetValue(cell, out var river) ? _beds[river].Down : -1;

    /// <summary>How far the map's land falls along a large river from a coarse cell on, over some 400 km, metres down a metre. The river's own level can't
    /// say: where one has been low once it stays so, on for as long as the land ahead stands higher.</summary>
    /// <param name="block">The coarse cell.</param>
    /// <param name="radius">The body's radius, in metres.</param>
    public double SlopeOf(int block, double radius) => _slopes is null ? 0 : _slopes[block] / radius;

    /// <summary>Whether a coarse cell has a large river that is held.</summary>
    public bool IsHeld(int block) => _isLarge[block];

    /// <summary>Whether a river too small to be held leaves a coarse cell's lake. The lake is held, so on fine cells all water ends in
    /// it, and what goes on has to be added below.</summary>
    public bool LeavesALake(int block) => _leavesSmall[block];

    /// <summary>The coarse cell a fine cell lies in.</summary>
    public int BlockOf(int cell) => BlockOf(_coarse, _fine, cell);

    /// <summary>The same for any body's cells.</summary>
    public static int BlockOf(BodyGrid coarse, BodyGrid fine, int cell)
    {
        var (face, x, y) = fine.Place(cell);
        return BodyGrid.Number(face, x / Fineness, y / Fineness, coarse.Size);
    }

    /// <summary>The fine cells of a coarse one, of any body.</summary>
    public static void CellsOf(BodyGrid coarse, BodyGrid fine, int block, Span<int> cells)
    {
        var (face, x, y) = coarse.Place(block);
        for (var k = 0; k < cells.Length; k++)
        {
            cells[k] = BodyGrid.Number(face, (x * Fineness) + (k % Fineness), (y * Fineness) + (k / Fineness), fine.Size);
        }
    }

    // How far the cells around one stand above it, on average.
    private static double Relief(BodyGrid coarse, BodyLayer<float> height, int cell)
    {
        var (sum, count) = (0.0, 0);
        for (var slot = 0; slot < BodyGrid.Slots; slot++)
        {
            if (coarse.Neighbour(cell, slot) is >= 0 and var other)
            {
                sum += Math.Max(0, (double)height[other] - height[cell]);
                count++;
            }
        }

        return sum / count;
    }

    /// <summary>How high a large river lies in a coarse cell, or would if there were one, in metres above the sea.</summary>
    /// <param name="height">The coarse map's heights.</param>
    /// <param name="cell">The coarse cell.</param>
    public double BedOf(BodyLayer<float> height, int cell) => BedOf(_coarse, _limits, height, cell);

    /// <summary>The same for a body whose waters aren't made yet.</summary>
    public static double BedOf(BodyGrid coarse, HeightLimits limits, BodyLayer<float> height, int cell) => height[cell] - Depth(limits, Relief(coarse, height, cell));

    private static double Depth(HeightLimits limits, double relief)
    {
        if (relief <= 0 || limits.Scale <= 0)
        {
            return 0;
        }

        var root = Math.Sqrt(relief / limits.Scale);
        return DepthPerRelief * limits.Scale * root * Math.Sqrt(root);
    }

    /// <summary>Every coarse cell after all those above it.</summary>
    /// <param name="downstream">Where each one's water goes, below 0 where it ends.</param>
    public static int[] SourcesFirst(ReadOnlySpan<int> downstream)
    {
        var donors = new int[downstream.Length];
        foreach (var next in downstream)
        {
            if (next >= 0)
            {
                donors[next]++;
            }
        }

        var order = new int[downstream.Length];
        var (done, count) = (0, 0);
        for (var cell = 0; cell < donors.Length; cell++)
        {
            if (donors[cell] == 0)
            {
                order[count++] = cell;
            }
        }

        for (; done < count; done++)
        {
            if (downstream[order[done]] is >= 0 and var next && --donors[next] == 0)
            {
                order[count++] = next;
            }
        }

        return order;
    }

    // Ground below 0 is drawn as sea wherever it lies, but only beside the coarse map's sea does water end there. Elsewhere it is a
    // pond on the way.
    private bool IsAtTheSea(int block)
    {
        if (IsSea(block) || IsTaken(block))
        {
            return true;
        }

        for (var slot = 0; slot < BodyGrid.Slots; slot++)
        {
            // One of the map's land that holds a piece of the sea says nothing of the ground around it.
            if (_coarse.Neighbour(block, slot) is >= 0 and var other && IsSea(other) && !EndsAtTheSea(other) && !IsTaken(other))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsTaken(int block) => _taken?.Contains(block) == true || _reach?.BayBlocks.Contains(block) == true;

    private bool IsSea(int block) => _next[block] < 0 && !_isDryEnd[block];

    private void CellsOf(int block, Span<int> cells) => CellsOf(_coarse, _fine, block, cells);

    // The lowest fine cell of a coarse one that a river can start from or end at; −1 where there is none. In a lake that is one under
    // its surface, elsewhere one that isn't below the sea and no river's yet.
    private int LowestOf(int block)
    {
        Span<int> cells = stackalloc int[BlockCells];
        CellsOf(block, cells);
        var (best, least, isBestWet) = (-1, float.PositiveInfinity, false);
        foreach (var cell in cells)
        {
            var height = _ground.At(cell);
            var isWet = IsInLake(cell, block, height);
            if ((height >= 0 || isWet) && !_rivers.ContainsKey(cell) && ((isWet && !isBestWet) || (isWet == isBestWet && height < least)))
            {
                (best, least, isBestWet) = (cell, height, isWet);
            }
        }

        return best;
    }

    // One step of a river, from a coarse cell's lowest ground to where the next one's river, lake or sea begins.
    // Whether there was a way.
    private bool TryLay(int block, double bed, double nextBed)
    {
        var next = _next[block];
        var start = LowestOf(block);
        if (start < 0)
        {
            return false;
        }

        Span<int> open = stackalloc int[MostBlocks];
        var blocks = 0;
        (open[blocks++], open[blocks++]) = (block, next);
        for (var slot = 0; slot < 4; slot++)
        {
            // A step over a corner may also go round it, on either side.
            if (_coarse.Neighbour(block, slot) is var beside && beside != next && IsBeside(beside, next))
            {
                open[blocks++] = beside;
            }
        }

        // Where noise lifts all of a narrow inlet above the sea, the river goes on to the next water of it.
        for (var slot = 0; slot < BodyGrid.Slots && IsSea(next) && !HasWater(next); slot++)
        {
            if (_coarse.Neighbour(next, slot) is >= 0 and var beside && IsSea(beside))
            {
                open[blocks++] = beside;
            }
        }

        open = open[..blocks];
        if ((Way(start, next, open, mayJoin: false) ?? Way(start, next, open, mayJoin: true)) is not { } way)
        {
            return false;
        }

        var end = way[^1];
        if (At(end, _ground.At(end), out _) == Water.None)
        {
            // Where water ends on dry ground, or the next cell has no ground for a river of its own.
            Add(end, next, -1, Math.Max(0, nextBed));
        }

        for (var (k, down) = (way.Count - 2, end); k >= 0; k--)
        {
            // Over a pond below the sea's level it passes without a bed.
            if (_ground.At(way[k]) >= 0 && At(way[k], _ground.At(way[k]), out _) == Water.None)
            {
                Add(way[k], block, down, nextBed + ((bed - nextBed) * (way.Count - 1 - k) / (way.Count - 1)));
                down = way[k];
            }
        }

        return true;

        void Add(int cell, int owner, int down, double wanted)
        {
            _rivers.Add(cell, _beds.Count);
            _beds.Add(new Bed(cell, owner, down, (float)Math.Min(wanted, _ground.At(cell))));
        }
    }

    // A river cuts through what stands higher ahead of it, as deep as it may, and then nothing rises on the way down: once along
    // each river, once back. Only beside a lake that stands higher than the ground around it by more than ground may be raised
    // the river stays below it.
    private void Level()
    {
        var beds = CollectionsMarshal.AsSpan(_beds);
        for (var k = beds.Length - 1; k >= 0; k--)
        {
            if (_rivers.TryGetValue(beds[k].Down, out var down))
            {
                beds[down].Level = Math.Min(beds[down].Level, beds[k].Level);
            }
        }

        foreach (ref var bed in beds)
        {
            var ground = _ground.At(bed.Cell);
            if (IsInBed(bed.Cell, ground))
            {
                // A dry basin's floor is flat, so a river has come down at its edge. One that only crosses it to a higher one doesn't.
                bed.Level = BedIn(BlockOf(bed.Cell));
                if (bed.Down >= 0 && At(bed.Down, _ground.At(bed.Down), out var next) != Water.None)
                {
                    bed.Level = Math.Max(bed.Level, next);
                }

                continue;
            }

            // As deep as it needs where water makes the hills, as none of them dips below it. Where noise does, only as deep as that lets it. On
            // steep coasts the noise is far stronger than the land is high, and a river has to come down all the same.
            var strength = _noise * Math.Min(_ground.StrengthAt(bed.Cell), _ground.MeanAt(bed.Cell));
            var level = Math.Max(bed.Level, _limits.Lowest(ground, strength));
            if (bed.Down >= 0 && At(bed.Down, _ground.At(bed.Down), out var below) != Water.None)
            {
                level = Math.Max(level, below);
            }

            bed.Level = (float)Math.Min(level, _limits.Highest(ground));
        }
    }

    // By the map's own beds, some ten coarse cells on.
    private void Fall(BodyLayer<float> height)
    {
        const int Ahead = 10;
        _slopes = new float[_coarse.Count];
        for (var block = 0; block < _slopes.Length; block++)
        {
            if (!_isLarge[block])
            {
                continue;
            }

            var (way, at) = (0.0, block);
            for (var step = 0; step < Ahead && _next[at] >= 0; step++)
            {
                way += (_coarse.Direction(_next[at]) - _coarse.Direction(at)).Length();
                at = _next[at];
            }

            _slopes[block] = way > 0 ? (float)(Math.Max(0, Math.Max(0, BedOf(height, block)) - Math.Max(0, BedOf(height, at))) / way) : 0;
        }
    }

    private bool IsBeside(int block, int other)
    {
        for (var slot = 0; slot < 4; slot++)
        {
            if (_coarse.Neighbour(block, slot) == other)
            {
                return true;
            }
        }

        return false;
    }

    // The cheapest way over open cells to the first one where the next coarse cell's water stands: climbing costs, and some cells
    // more than others. Of equal ways the one over lower numbers goes first. Other waters are closed unless it may join them.
    // A very wet body asks for hundreds of thousands of ways, so what is known of the cells lies on the stack. It has room for every
    // cell of the open coarse ones, MostBlocks at most, and a way enters none twice: so none can be longer than there is room for.
    private List<int>? Way(int start, int next, ReadOnlySpan<int> open, bool mayJoin)
    {
        var least = float.PositiveInfinity;
        Span<int> cells = stackalloc int[BlockCells];
        Span<Place> places = stackalloc Place[open.Length * BlockCells];
        for (var k = 0; k < open.Length; k++)
        {
            CellsOf(open[k], cells);
            for (var n = 0; n < cells.Length; n++)
            {
                var ground = _ground.At(cells[n]);
                least = Math.Min(least, ground);
                places[(k * BlockCells) + n] = new Place { Cell = cells[n], Ground = ground, Cost = double.PositiveInfinity, Before = -1 };
            }
        }

        var (goal, block) = (GoalIn(next, open), BlockOf(start));
        var climb = Climb * Math.Max(_limits.Scale, 1e-3);

        // Reached, but not yet gone on from. A step always costs something, so the cheapest of them can't get any cheaper. A cell comes in
        // once, when it is first reached, so there is room for all; only the first count are ever read.
        Span<int> waiting = stackalloc int[places.Length];
        var (count, first) = (1, IndexIn(open, start));
        (waiting[0], places[first].Cost) = (first, 0);
        while (count > 0)
        {
            var best = 0;
            for (var k = 1; k < count; k++)
            {
                best = places[waiting[k]].IsBefore(places[waiting[best]]) ? k : best;
            }

            var at = waiting[best];
            waiting[best] = waiting[--count];
            ref var here = ref places[at];
            if (here.Kind == PlaceKind.End)
            {
                var way = new List<int>();
                for (var back = at; back >= 0; back = places[back].Before)
                {
                    way.Add(places[back].Cell);
                }

                way.Reverse();
                return way;
            }

            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                var other = _fine.Neighbour(here.Cell, slot);
                var index = other < 0 ? -1 : IndexIn(open, other);
                if (index < 0 || index == first)
                {
                    continue;
                }

                ref var there = ref places[index];
                if (there.Kind == PlaceKind.Unknown)
                {
                    there.Kind = IsEnd(other, block, next, goal, mayJoin) ? PlaceKind.End : IsOthers(other, block) ? PlaceKind.Closed : PlaceKind.Open;
                    there.Climbs = 1 + (Math.Max(0, (double)there.Ground - least) / climb);
                    there.Winds = 1 + (Winding * _seed.At((ulong)other).ToUnitDouble());
                }

                var cost = here.Cost + ((slot < 4 ? 1 : Diagonal) * there.Climbs * there.Winds);
                if (there.Kind == PlaceKind.Closed || !(cost < there.Cost) || (slot >= 4 && CrossesARiver(here.Cell, slot)))
                {
                    continue;
                }

                if (double.IsPositiveInfinity(there.Cost))
                {
                    waiting[count++] = index;
                }

                (there.Cost, there.Before) = (cost, at);
            }
        }

        return null;
    }

    // Where a fine cell stands among those of some coarse ones; −1 outside them.
    private int IndexIn(ReadOnlySpan<int> blocks, int cell)
    {
        var (face, x, y) = _fine.Place(cell);
        var at = blocks.IndexOf(BodyGrid.Number(face, x / Fineness, y / Fineness, _coarse.Size));
        return at < 0 ? -1 : (at * BlockCells) + (y % Fineness * Fineness) + (x % Fineness);
    }

    // Where the next coarse cell has no water of its own on any fine cell, the way ends at its lowest ground; or in the sea around,
    // if there is some.
    private int GoalIn(int next, ReadOnlySpan<int> open)
    {
        if (HasWater(next))
        {
            return -1;
        }

        foreach (var block in open)
        {
            if (IsSea(next) && IsSea(block) && HasWater(block))
            {
                return -1;
            }
        }

        return LowestOf(next);
    }

    // Whether a step over a cell's corner goes between two cells of a river that are linked over that corner as well.
    private bool CrossesARiver(int cell, int slot)
    {
        var (one, other) = (_fine.Neighbour(cell, (slot & 1) == 0 ? 0 : 1), _fine.Neighbour(cell, slot < 6 ? 2 : 3));
        return one >= 0 && other >= 0 && (DownOf(one) == other || DownOf(other) == one);
    }

    // Whether a coarse cell's river, lake or sea is on any of its fine cells.
    private bool HasWater(int block)
    {
        Span<int> cells = stackalloc int[BlockCells];
        CellsOf(block, cells);
        foreach (var cell in cells)
        {
            if (IsWaterOf(cell, block))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsEnd(int cell, int start, int next, int goal, bool mayJoin) =>
        cell == goal || IsWaterOf(cell, next) || (IsSea(next) && At(cell, _ground.At(cell), out _) == Water.Sea) || (mayJoin && (IsOthers(cell, start) || At(cell, _ground.At(cell), out _) == Water.Sea));

    // A river, or a lake other than the one the way starts in.
    private bool IsOthers(int cell, int start)
    {
        if (_rivers.ContainsKey(cell))
        {
            return true;
        }

        var block = BlockOf(cell);
        return IsInLake(cell, block, _ground.At(cell)) && !(_isLake[start] && (_reach is null ? _surface[start] == _surface[block] : _waterIn![start] == _reach.WaterOf[cell]));
    }

    private bool IsWaterOf(int cell, int block)
    {
        if (_rivers.TryGetValue(cell, out var river))
        {
            return _beds[river].Block == block;
        }

        return BlockOf(cell) == block && At(cell, _ground.At(cell), out _) != Water.None;
    }

    private enum PlaceKind : byte
    {
        Unknown,
        Open,
        Closed,
        End,
    }

    // A fine cell that a way may go over: what it costs to get there, over which one, and how many times more a step to it costs than
    // its length.
    private struct Place
    {
        public double Cost;
        public double Climbs;
        public double Winds;
        public int Cell;
        public int Before;
        public float Ground;
        public PlaceKind Kind;

        public readonly bool IsBefore(in Place other) => Cost != other.Cost ? Cost < other.Cost : Cell < other.Cell;
    }

    // What it takes to settle the lakes, and how far that has come: how far they reach, the coarse cells, the sea.
    private sealed class Settling(Lake[] all, Dictionary<int, List<int>> closed, BodyLayer<float> height, BodyLayer<int> inLake, bool[] isSill, OpenWater? water)
    {
        public readonly Lake[] All = all;
        public readonly Dictionary<int, List<int>> Closed = closed;
        public readonly BodyLayer<float> Height = height;
        public readonly BodyLayer<int> InLake = inLake;
        public readonly bool[] IsSill = isSill;
        public readonly OpenWater? Water = water;
        public int Step;
    }

    // How far the laying has come: the cells before Left in Order, sources first, are still to do.
    private sealed class Laying(int[] order, BodyLayer<float> height, bool[] isSill)
    {
        public int[] Order => order;

        public BodyLayer<float> Height => height;

        public bool[] IsSill => isSill;

        public double[] Bed { get; } = new double[order.Length];

        public int Left { get; set; } = order.Length;
    }

    /// <summary>A river on one fine cell: the coarse cell whose river it is, and the fine cell its water goes to, −1 where it
    /// ends.</summary>
    private struct Bed(int cell, int block, int down, float level)
    {
        public readonly int Cell = cell;
        public readonly int Block = block;
        public readonly int Down = down;
        public float Level = level;
    }
}

/// <summary>What a fine cell is held as.</summary>
internal enum Water
{
    /// <summary>Land.</summary>
    None,

    /// <summary>A large river's bed.</summary>
    River,

    /// <summary>Under a lake's surface.</summary>
    Lake,

    /// <summary>Under the sea's.</summary>
    Sea,
}

/// <summary>How far a Bake Region's ground may lie off coarse ground, for a body's heights.</summary>
/// <param name="Scale">Against ground of Earth's heights.</param>
[Deterministic]
internal readonly record struct HeightLimits(double Scale)
{
    /// <summary>Metres up at most, on ground of Earth's heights. With it, as many cells stand far above the coarse map as on
    /// Earth, to which it is fitted.</summary>
    public const double Up = 375;

    /// <summary>Metres down at most. On Earth no 10 km cell lies more than 1,729 m below the coarse map.</summary>
    public const double Down = 2_000;

    // No ground inland is cut below this share of the noise's strength: finer noise would draw it as ponds.
    private const double Clear = 0.5;

    // The noise ends at 1% of the radius, and so does this, or a body of some 30 km would get gorges as deep as it has hills.
    private const double LeastRadius = 200_000;

    /// <summary>The limits of a body.</summary>
    public static HeightLimits Of(BodyInput body) => new(Math.Min(HeightStage.ScaleOf(body), body.Recipe.Radius / LeastRadius));

    /// <summary>Ground that rises: the less of it the farther, and never by more than <see cref="Up"/>.</summary>
    /// <param name="ground">Coarse ground there.</param>
    /// <param name="rise">Metres it would rise without a ceiling.</param>
    public double Raised(double ground, double rise)
    {
        // The hyperbolic tangent. On a smooth ball nothing rises.
        var most = Up * Scale;
        return most > 0 ? ground + (most * (1 - (2 / (DetMath.Exp(2 * rise / most) + 1)))) : ground;
    }

    /// <summary>The highest a cell may stand.</summary>
    /// <param name="ground">Coarse ground there.</param>
    public double Highest(double ground) => ground + (Up * Scale);

    /// <summary>The lowest a cell may be cut.</summary>
    /// <param name="ground">Coarse ground there.</param>
    /// <param name="strength">The noise's strength there.</param>
    public double Lowest(double ground, double strength) => Math.Max(ground - (Down * Scale), Math.Min(ground, Clear * strength));
}

/// <summary>Coarse ground at the middle of fine cells, with the noise these can hold: what a Bake Region starts from.</summary>
/// <remarks>Remembers what it was asked for, so it belongs to one thread.</remarks>
[Deterministic]
internal sealed class FineGround(MapShape shape, BodyGrid grid)
{
    private readonly (Noise.Fbm Broad, Noise.Fbm Fine) _noise = shape.Noise(0, RegionHeightStage.Held);
    private readonly (Noise.Fbm Broad, Noise.Fbm Fine) _all = shape.Noise(0, int.MaxValue);
    private readonly Dictionary<int, float> _known = [];

    /// <summary>Metres above the sea.</summary>
    /// <param name="cell">The fine cell's number on the body.</param>
    public float At(int cell)
    {
        if (!_known.TryGetValue(cell, out var height))
        {
            _known.Add(cell, height = At(shape, grid.Direction(cell), _noise.Broad, _noise.Fine));
        }

        return height;
    }

    /// <summary>The ground at any place with all its noise, before rivers and gullies: metres above the sea.</summary>
    /// <param name="direction">A unit direction.</param>
    public double PointAt(double3 direction) => At(shape, direction, _all.Broad, _all.Fine);

    /// <summary>The same at any place.</summary>
    /// <param name="shape">The body's coarse map.</param>
    /// <param name="direction">A unit direction.</param>
    /// <param name="broad">With <paramref name="fine"/> the octaves that fine cells hold.</param>
    /// <param name="fine">As <paramref name="broad"/>.</param>
    public static float At(MapShape shape, double3 direction, in Noise.Fbm broad, in Noise.Fbm fine) =>
        (float)(Mean(shape, direction, out var strength) + (strength * (broad.Sample(direction) + fine.Sample(direction))));

    /// <summary>The ground without noise, in metres above the sea.</summary>
    /// <param name="cell">The fine cell's number on the body.</param>
    public double MeanAt(int cell) => Math.Max(0, Mean(shape, grid.Direction(cell), out _));

    /// <summary>The noise's strength, in metres.</summary>
    /// <param name="cell">The fine cell's number on the body.</param>
    public double StrengthAt(int cell)
    {
        _ = Mean(shape, grid.Direction(cell), out var strength);
        return strength;
    }

    // Without noise, and how strong that is. Steep volcanoes count with their mean over a fine cell: a crater or a gully is no cell's height.
    private static double Mean(MapShape shape, double3 direction, out double strength)
    {
        var height = shape.Map.Sample(direction);
        strength = shape.Strength.Sample(direction);
        if (shape.Steep is { } steep)
        {
            height += steep.MeanAround(direction, shape.FineSide, out var kept);
            strength *= kept;
        }

        // Regions see the sea where islands stand (Archipelagos), so none of their rivers or changes reaches one.
        strength *= shape.Islands?.Kept(direction) ?? 1;
        return height;
    }
}
