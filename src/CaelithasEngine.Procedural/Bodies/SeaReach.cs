using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>How far the sea reaches into what a body's coarse map calls land, and which of the map's cells and hollows end their water in it.</summary>
/// <remarks>
/// <para>
/// The map's cells are 39 km wide on Earth, and finer ground between two of them may lie under the sea's level: a bay, a strait, a hollow with a gap. What
/// hangs together with the sea under that level is the sea. Low ground alone isn't: between mountains it may lie far below and dry. A coarse cell with a
/// piece of the sea in it sends no water on, or the river in the next one would begin as wide as the one that has ended.
/// </para>
/// <para>
/// Worked out in steps (<see cref="Look"/>) by one thread, and then only read. How the steps are cut changes nothing. It asks finished ground along the sea
/// alone, and nobody makes one for a body without a sea.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class SeaReach
{
    private const int BlockCells = BakeRegions.Fineness * BakeRegions.Fineness;

    private readonly BodyGrid _coarse;
    private readonly BodyGrid _fine;

    // Only until the search is over.
    private FineGround _ground;
    private Func<double3, double> _landAt;
    private readonly BodyLayer<float> _height;
    private readonly BodyLayer<byte> _downstream;
    private readonly BodyLayer<int> _inLake;
    private readonly bool _keepsLakes;
    private readonly Dictionary<int, float> _levels;

    // The sea's cells on the map's land beside it, then those it reaches from there; from each of them the search goes on once.
    private List<int> _found = [];
    private Dictionary<int, bool> _isLow = [];
    private readonly HashSet<int> _reached = [];
    private readonly HashSet<int> _onlyCoarse = [];
    private readonly HashSet<int> _ending = [];
    private readonly HashSet<int> _opened = [];
    private readonly List<(int Block, int Next)> _turned = [];
    private int _block;
    private int _next;
    private bool _isDone;

    /// <param name="map">The body's coarse map.</param>
    /// <param name="ground">Coarse ground on fine cells.</param>
    /// <param name="landAt">The finished ground without any river, in metres above the sea.</param>
    /// <param name="keepsLakes">Whether hollows have water in the ground, so that none of them becomes sea.</param>
    public SeaReach(BodyMap map, FineGround ground, Func<double3, double> landAt, bool keepsLakes)
    {
        (_coarse, _fine, _ground, _landAt, _keepsLakes) = (map.Grid, BodyGrid.Whole(map.Grid.Size * BakeRegions.Fineness), ground, landAt, keepsLakes);
        (_height, _downstream, _inLake) = (map.Layer<float>(HeightStage.Layer), map.Layer<byte>(DrainageStage.Downstream), map.Layer<int>(DrainageStage.Lake));
        _levels = Lake.Of(map).ToDictionary(lake => lake.Id, lake => lake.Level);
    }

    /// <summary>Whether a fine cell of the map's land is the sea's by finished ground, though it doesn't lie beside the map's sea.</summary>
    public bool Reaches(int cell) => _reached.Contains(cell);

    /// <summary>Whether a fine cell beside the map's sea lies under it only by coarse ground: finished, it is land all over, and a river would end there.</summary>
    public bool IsOnlyCoarse(int cell) => _onlyCoarse.Contains(cell);

    /// <summary>Whether a coarse cell of the map's land holds a piece of the sea, in which all of its water ends.</summary>
    public bool Ends(int block) => _ending.Contains(block);

    /// <summary>Whether a hollow of the map, by its lake's number, is part of the sea.</summary>
    public bool Opens(int lake) => _opened.Contains(lake);

    /// <summary>The coarse cells of such hollows that have none of the sea themselves, and where their water goes instead: to those that have, by the fewest
    /// steps, and no more over the hollow's sill.</summary>
    public IReadOnlyList<(int Block, int Next)> Turned => _turned;

    /// <summary>Goes on with the search.</summary>
    /// <param name="most">How many coarse cells on a coast it looks at, at most; what is left of that afterwards. A fine cell from which it goes on counts as
    /// a sixteenth, as it asks for that much less ground.</param>
    /// <returns>Whether it is over.</returns>
    public bool Look(ref int most)
    {
        Span<int> cells = stackalloc int[BlockCells];
        for (; _block < _coarse.Count && most > 0; _block++)
        {
            if (!IsSea(_block) && IsBesideTheSea(_block))
            {
                HeldWaters.CellsOf(_coarse, _fine, _block, cells);
                foreach (var cell in cells)
                {
                    LookAt(cell, _block);
                }

                most--;
            }
        }

        for (; _block == _coarse.Count && _next < _found.Count && most > 0; _next++)
        {
            GoOnFrom(_found[_next]);
            most -= (_next + 1) % BlockCells == 0 ? 1 : 0;
        }

        if (!_isDone && _block == _coarse.Count && _next == _found.Count)
        {
            End();
            (_ground, _landAt, _found, _isLow, _next, _isDone) = (null!, null!, [], [], 0, true);
        }

        return _isDone;
    }

    private bool IsSea(int block) => _downstream[block] == DrainageStage.Ends && _height[block] < 0 && _inLake[block] < 0;

    private bool IsBesideTheSea(int block)
    {
        for (var slot = 0; slot < BodyGrid.Slots; slot++)
        {
            if (_coarse.Neighbour(block, slot) is >= 0 and var other && IsSea(other))
            {
                return true;
            }
        }

        return false;
    }

    private void LookAt(int cell, int block)
    {
        var height = _ground.At(cell);
        if (height >= 0 || (_inLake[block] >= 0 && height < _levels[_inLake[block]]))
        {
            return;
        }

        if (IsAnySeaIn(cell))
        {
            _found.Add(cell);
            _isLow[cell] = false;
        }
        else
        {
            _onlyCoarse.Add(cell);
        }
    }

    // At its middle, or halfway to any cell around it.
    private bool IsAnySeaIn(int cell)
    {
        var here = _fine.Direction(cell);
        var isAny = _landAt(SphereWays.Unit(here)) < RiverNetwork.InTheSea;
        for (var slot = 0; slot < BodyGrid.Slots && !isAny; slot++)
        {
            isAny = _fine.Neighbour(cell, slot) is >= 0 and var other && _landAt(SphereWays.Unit(here + _fine.Direction(other))) < RiverNetwork.InTheSea;
        }

        return isAny;
    }

    private void GoOnFrom(int cell)
    {
        var here = _fine.Direction(cell);
        for (var slot = 0; slot < BodyGrid.Slots; slot++)
        {
            if (_fine.Neighbour(cell, slot) is not (>= 0 and var other))
            {
                continue;
            }

            var there = _fine.Direction(other);
            if (!_isLow.TryGetValue(other, out var isLow))
            {
                isLow = !IsSea(HeldWaters.BlockOf(_coarse, _fine, other)) && _landAt(SphereWays.Unit(there)) < RiverNetwork.InTheSea;
                _isLow.Add(other, isLow);
            }

            if (isLow && _landAt(SphereWays.Unit(here + there)) < 0)
            {
                _isLow[other] = false;
                _reached.Add(other);
                _found.Add(other);
            }
        }
    }

    private void End()
    {
        Open();
        foreach (var cell in _found)
        {
            // Rivers end where coarse ground lies under the sea's level too.
            if (HeldWaters.BlockOf(_coarse, _fine, cell) is var block && _inLake[block] < 0 && _ground.At(cell) < 0)
            {
                _ending.Add(block);
            }
        }

        var waiting = new Queue<int>(Enumerable.Range(0, _coarse.Count).Where(block => _inLake[block] >= 0 && _ending.Contains(block)));
        var seen = new HashSet<int>(waiting);
        while (waiting.TryDequeue(out var block))
        {
            for (var slot = 0; slot < BodyGrid.Slots; slot++)
            {
                if (_coarse.Neighbour(block, slot) is >= 0 and var other && _inLake[other] >= 0 && _opened.Contains(_inLake[other]) && seen.Add(other))
                {
                    _turned.Add((other, block));
                    waiting.Enqueue(other);
                }
            }
        }
    }

    // A hollow without water in the ground is part of the sea where most of its ground under the sea's level hangs together with that, and not if the sea only
    // touches a corner of it. Then all of its low ground is the sea's.
    private void Open()
    {
        var more = new Dictionary<int, int>();
        foreach (var cell in _found)
        {
            if (!_keepsLakes && _reached.Contains(cell) && _inLake[HeldWaters.BlockOf(_coarse, _fine, cell)] is >= 0 and var lake && _ground.At(cell) < 0)
            {
                more[lake] = more.GetValueOrDefault(lake) + 1;
            }
        }

        Span<int> cells = stackalloc int[BlockCells];
        for (var block = 0; block < _coarse.Count && more.Count > 0; block++)
        {
            if (_inLake[block] >= 0 && more.ContainsKey(_inLake[block]))
            {
                HeldWaters.CellsOf(_coarse, _fine, block, cells);
                foreach (var cell in cells)
                {
                    more[_inLake[block]] -= _ground.At(cell) < 0 && !_reached.Contains(cell) ? 1 : 0;
                }
            }
        }

        for (var block = 0; block < _coarse.Count && more.Count > 0; block++)
        {
            if (_inLake[block] >= 0 && more.GetValueOrDefault(_inLake[block]) > 0)
            {
                _opened.Add(_inLake[block]);
                HeldWaters.CellsOf(_coarse, _fine, block, cells);
                foreach (var cell in cells)
                {
                    if (_ground.At(cell) < 0)
                    {
                        _ending.Add(block);
                        break;
                    }
                }
            }
        }
    }
}
