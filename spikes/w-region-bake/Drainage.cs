using System.Diagnostics;
using CaelithasEngine.Core.Analysis;

namespace WBakeCost;

internal enum FloodKind
{
    /// <summary>Priority-Flood over every land cell. Serial.</summary>
    Heap,

    /// <summary>The same surface by way of pit basins: only the graph of basins is flooded serially.</summary>
    Basins,
}

/// <summary>Stages 4 to 7, which every erosion step repeats: flood, routing, order with accumulation, implicit
/// update.</summary>
/// <remarks>
/// <para>
/// The filled level of a cell is the lowest highest point of any path from it to an outlet. That is one number whatever
/// computes it, so both floods give the same bits. Receivers depend on the filled surface and cell indices alone, sums
/// are whole numbers, and a cell's update reads only its receiver: so nothing depends on threads or visiting order.
/// </para>
/// <para>Outlets, called sea here, stand at sea level unless started with levels of their own. Without a sea the lowest
/// cell is the only outlet.</para>
/// </remarks>
[Deterministic]
internal sealed class Drainage
{
    private const int Grain = 1024;

    private readonly Grid _grid;
    private readonly int[] _down;
    private readonly int[] _label;
    private readonly byte[] _dirty;
    private readonly int[] _flatDistance;
    private readonly int[] _group;
    private readonly byte[] _trunk;
    private readonly int[] _order;
    private readonly float[] _receiverInverse;
    private readonly int[] _count;
    private readonly List<int>[] _lists;
    private readonly List<BasinEdge>[] _edgeLists;
    private readonly List<int> _flats = [];
    private readonly List<int> _roots = [];
    private readonly List<int> _trunkCells = [];
    private (Entry[] Items, int Count) _heap = (new Entry[1024], 0);
    private int[] _pits = [];
    private double[] _levels = [];
    private int[] _groupStart = [];
    private int[] _groupSize = [];
    private (int From, int To, int Cells)[] _tasks = [];
    private int _taskCount;
    private bool _cutting;
    private int[] _dug = [];

    public Drainage(Grid grid)
    {
        _grid = grid;
        var n = grid.Cells;
        Height = new double[n];
        Sea = new bool[n];
        Filled = new double[n];
        Receiver = new int[n];
        Upstream = new long[n];
        Water = new double[n];
        Land = [];
        _down = new int[n];
        _label = new int[n];
        _dirty = new byte[n];
        _flatDistance = new int[n];
        _group = new int[n];
        _trunk = new byte[n];
        _order = new int[n];
        _count = new int[n];
        _receiverInverse = new float[n];
        var chunks = (n / Grain) + 1;
        _lists = new List<int>[chunks];
        _edgeLists = new List<BasinEdge>[chunks];
        for (var k = 0; k < chunks; k++)
        {
            _lists[k] = [];
            _edgeLists[k] = [];
        }
    }

    /// <summary>Ground on land; the water's level on outlets.</summary>
    public double[] Height { get; }

    public bool[] Sea { get; }

    public double SeaLevel { get; private set; }

    /// <summary>Land cells, ascending.</summary>
    public int[] Land { get; private set; }

    public double[] Filled { get; }

    /// <summary>The cell each land cell's water goes to; −1 on outlets.</summary>
    public int[] Receiver { get; }

    /// <summary>Runoff of the cell and all above it, whole units.</summary>
    public long[] Upstream { get; }

    /// <summary>The water's surface after the last update: the ground, or the lake's level over it.</summary>
    public double[] Water { get; }

    /// <summary>Inland hollows found by the last basin flood.</summary>
    public int Pits { get; private set; }

    /// <summary>Whether long rivers are cut into independent subtrees; whole catchments when false; null cuts once one
    /// catchment holds over an eighth of the land.</summary>
    public bool? SplitTrunks { get; set; }

    /// <summary>Cells of the largest catchment, when catchments are whole.</summary>
    public int LargestGroup { get; private set; }

    public void Start(double[] height, double seaLevel)
    {
        var land = new List<int>(_grid.Cells);
        var lowest = 0;
        for (var c = 0; c < _grid.Cells; c++)
        {
            lowest = height[c] < height[lowest] ? c : lowest;
        }

        var dry = !(height[lowest] <= seaLevel);
        SeaLevel = dry ? height[lowest] : seaLevel;
        for (var c = 0; c < _grid.Cells; c++)
        {
            Sea[c] = dry ? c == lowest : height[c] <= seaLevel;
            Height[c] = Sea[c] ? SeaLevel : height[c];
            Filled[c] = Water[c] = SeaLevel;
            Receiver[c] = -1;
            Upstream[c] = 0;
            _trunk[c] = 0;
            _dirty[c] = 0;
            _flatDistance[c] = 0;
            _count[c] = 0;
            if (!Sea[c])
            {
                land.Add(c);
            }
        }

        Land = [.. land];
        _trunkCells.Clear();
        _cutting = false;
        LargestGroup = 0;
    }

    /// <summary>Starts with outlets that each keep a level of their own: rivers, lakes, the sea and exits.</summary>
    /// <param name="height">Ground, and each outlet's level.</param>
    /// <param name="outlet">Which cells are outlets; at least one.</param>
    public void Start(double[] height, bool[] outlet)
    {
        var lowest = double.PositiveInfinity;
        for (var c = 0; c < _grid.Cells; c++)
        {
            lowest = outlet[c] ? Math.Min(lowest, height[c]) : lowest;
        }

        // Clears everything a run before may have left, then sets what differs.
        Start(height, double.NegativeInfinity);
        SeaLevel = lowest;
        var land = new List<int>(_grid.Cells);
        for (var c = 0; c < _grid.Cells; c++)
        {
            Sea[c] = outlet[c];
            Height[c] = Filled[c] = Water[c] = height[c];
            if (!outlet[c])
            {
                land.Add(c);
            }
        }

        Land = [.. land];
    }

    /// <summary>Times the erosion strength, one a cell; everywhere 1 when null.</summary>
    public double[]? Rate { get; set; }

    /// <summary>The least water each cell erodes with; its own when null.</summary>
    public long[]? Least { get; set; }

    /// <summary>Digs the hollows the first flood found 50 m under their lowest neighbour again.</summary>
    public void DigPits(bool first)
    {
        if (first)
        {
            _dug = _pits.AsSpan(0, Pits).ToArray();
        }

        foreach (var c in _dug)
        {
            for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
            {
                var n = _grid.Neighbour[k];
                Height[c] = n < 0 ? Height[c] : Math.Min(Height[c], Height[n] - 50);
            }
        }
    }

    public void Flood(Team team, FloodKind kind)
    {
        if (kind == FloodKind.Heap)
        {
            FloodByHeap();
        }
        else
        {
            FloodByBasins(team);
        }
    }

    private void FloodByHeap()
    {
        _heap.Count = 0;
        foreach (var c in Land)
        {
            Filled[c] = double.PositiveInfinity;
        }

        // Outlets may stand at different levels, so they take their turn like any cell.
        for (var c = 0; c < _grid.Cells; c++)
        {
            for (var k = c * Grid.Slots; Sea[c] && k < (c + 1) * Grid.Slots; k++)
            {
                var n = _grid.Neighbour[k];
                if (n >= 0 && !Sea[n])
                {
                    Push(new Entry(Height[c], c));
                    break;
                }
            }
        }

        // Cells under a lake's level need no sorting (Barnes et al., the improved variant).
        var under = new Queue<Entry>();
        while (_heap.Count > 0 || under.Count > 0)
        {
            var top = under.Count > 0 ? under.Dequeue() : Pop();
            for (var k = top.Id * Grid.Slots; k < (top.Id + 1) * Grid.Slots; k++)
            {
                var n = _grid.Neighbour[k];
                if (n >= 0 && double.IsPositiveInfinity(Filled[n]))
                {
                    Filled[n] = Math.Max(Height[n], top.Level);
                    if (Height[n] <= top.Level)
                    {
                        under.Enqueue(new Entry(top.Level, n));
                    }
                    else
                    {
                        Push(new Entry(Filled[n], n));
                    }
                }
            }
        }

        // Nothing is known to be unchanged, so routing looks at every cell.
        foreach (var c in Land)
        {
            _dirty[c] = 1;
        }
    }

    private void FloodByBasins(Team team)
    {
        // 1. Everyone points at the steepest lower neighbour. Among equals only a lower index counts as lower.
        team.For(Land.Length, Grain, (from, to) =>
        {
            for (var l = from; l < to; l++)
            {
                var c = Land[l];
                _down[c] = Steepest(c, Height, true, out var slope, out _receiverInverse[c]);
                _dirty[c] = (byte)(slope > 0 ? 0 : 1);
                _label[c] = -1;
            }
        });
        var pits = 0;
        foreach (var c in Land)
        {
            if (_down[c] < 0)
            {
                Grow(ref _pits, pits + 1);
                _pits[pits] = c;
                _label[c] = ++pits;
            }
        }

        Pits = pits;
        if (pits == 0)
        {
            team.For(Land.Length, Grain, (from, to) =>
            {
                for (var l = from; l < to; l++)
                {
                    Filled[Land[l]] = Height[Land[l]];
                }
            });
            return;
        }

        // 2. Follow the pointers to a pit, or to the sea (0). Two threads may write a label twice, but only its one value.
        Chase(team, _down, _label);

        // 3. Where a pit's basin touches another basin or the sea, water may pass at the higher of the two cells.
        var chunks = (Land.Length + Grain - 1) / Grain;
        team.For(Land.Length, Grain, (from, to) =>
        {
            var edges = _edgeLists[from / Grain];
            edges.Clear();
            for (var l = from; l < to; l++)
            {
                var c = Land[l];
                var mine = _label[c];
                if (mine == 0)
                {
                    continue;
                }

                for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
                {
                    var n = _grid.Neighbour[k];
                    if (n >= 0)
                    {
                        var other = Sea[n] ? 0 : _label[n];
                        if (other != mine)
                        {
                            edges.Add(new BasinEdge(other, mine, Math.Max(Height[c], Height[n])));
                        }
                    }
                }
            }
        });
        FloodBasins(pits, chunks);

        // 4. A cell is under water where its basin's level is above it.
        team.For(Land.Length, Grain, (from, to) =>
        {
            for (var l = from; l < to; l++)
            {
                var c = Land[l];
                var level = _levels[_label[c]];
                Filled[c] = Math.Max(Height[c], level);
                if (level > Height[c])
                {
                    // Its own way down and its neighbours' may differ on the filled surface.
                    _dirty[c] = 1;
                    for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
                    {
                        if (_grid.Neighbour[k] >= 0)
                        {
                            _dirty[_grid.Neighbour[k]] = 1;
                        }
                    }
                }
            }
        });
    }

    private void FloodBasins(int pits, int chunks)
    {
        var start = new int[pits + 2];
        var total = 0;
        for (var k = 0; k < chunks; k++)
        {
            foreach (var edge in _edgeLists[k])
            {
                start[edge.From + 1]++;
            }

            total += _edgeLists[k].Count;
        }

        for (var b = 0; b <= pits; b++)
        {
            start[b + 1] += start[b];
        }

        var edges = new BasinEdge[total];
        var next = start.AsSpan(0, pits + 1).ToArray();
        for (var k = 0; k < chunks; k++)
        {
            foreach (var edge in _edgeLists[k])
            {
                edges[next[edge.From]++] = edge;
            }
        }

        Grow(ref _levels, pits + 1);
        Array.Fill(_levels, double.PositiveInfinity, 0, pits + 1);
        _heap.Count = 0;
        Push(new Entry(SeaLevel, 0));
        while (_heap.Count > 0)
        {
            var top = Pop();
            if (!double.IsPositiveInfinity(_levels[top.Id]))
            {
                continue;
            }

            _levels[top.Id] = top.Level;
            for (var e = start[top.Id]; e < start[top.Id + 1]; e++)
            {
                if (double.IsPositiveInfinity(_levels[edges[e].To]))
                {
                    Push(new Entry(Math.Max(top.Level, edges[e].Pass), edges[e].To));
                }
            }
        }
    }

    /// <summary>Each land cell's receiver on the filled surface; on a level lake, towards its outlet.</summary>
    public void Route(Team team)
    {
        team.For(Land.Length, Grain, (from, to) =>
        {
            var flats = _lists[from / Grain];
            flats.Clear();
            for (var l = from; l < to; l++)
            {
                var c = Land[l];
                if (_dirty[c] == 0)
                {
                    Receiver[c] = _down[c];
                    continue;
                }

                _dirty[c] = 0;
                Receiver[c] = Steepest(c, Filled, false, out _, out _receiverInverse[c]);
                if (Receiver[c] < 0)
                {
                    flats.Add(c);
                }
            }
        });

        // Dirty marks may lie on outlets, which are never visited: harmless, and cleared by the next Start.
        _flats.Clear();
        for (var k = 0; k < (Land.Length + Grain - 1) / Grain; k++)
        {
            _flats.AddRange(_lists[k]);
        }

        RouteFlats();
    }

    private void RouteFlats()
    {
        foreach (var c in _flats)
        {
            _flatDistance[c] = int.MaxValue;
        }

        // Breadth first from the cells beside a way out: the distance is unique, so the receiver is too.
        var queue = new Queue<int>();
        foreach (var c in _flats)
        {
            if (NearestOut(c, 0) >= 0)
            {
                queue.Enqueue(c);
            }
        }

        foreach (var c in queue)
        {
            _flatDistance[c] = 1;
        }

        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            Receiver[c] = NearestOut(c, _flatDistance[c] - 1);
            for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
            {
                var n = _grid.Neighbour[k];
                if (n >= 0 && _flatDistance[n] == int.MaxValue && Filled[n] == Filled[c])
                {
                    _flatDistance[n] = _flatDistance[c] + 1;
                    queue.Enqueue(n);
                }
            }
        }

        foreach (var c in _flats)
        {
            _flatDistance[c] = 0;
        }
    }

    private int NearestOut(int c, int distance)
    {
        var best = -1;
        var bestInverse = 0f;
        for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
        {
            var n = _grid.Neighbour[k];
            if (n >= 0 && _flatDistance[n] == distance && Filled[n] == Filled[c])
            {
                var inverse = _grid.InverseDistance[k];
                if (best < 0 || inverse > bestInverse || (inverse == bestInverse && n < best))
                {
                    best = n;
                    bestInverse = inverse;
                }
            }
        }

        if (best >= 0)
        {
            _receiverInverse[c] = bestInverse;
        }

        return best;
    }

    private int Steepest(int c, double[] surface, bool equalByIndex, out double slope, out float inverse)
    {
        var best = -1;
        slope = -1;
        inverse = 0;
        var here = surface[c];
        for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
        {
            var n = _grid.Neighbour[k];
            if (n < 0)
            {
                continue;
            }

            var drop = here - surface[n];
            if (drop < 0 || (drop == 0 && (!equalByIndex || (n > c && !Sea[n]))))
            {
                continue;
            }

            var s = drop * _grid.InverseDistance[k];
            if (s > slope || (s == slope && n < best))
            {
                best = n;
                slope = s;
                inverse = _grid.InverseDistance[k];
            }
        }

        return best;
    }

    /// <summary>Sorts cells downstream first within independent groups, and adds up the runoff.</summary>
    public void Accumulate(Team team, long[] runoff)
    {
        _taskCount = 0;
        if (Land.Length == 0)
        {
            return; // nothing but sea
        }

        MarkTrunks();
        _roots.Clear();

        // A group hangs from the sea or from a trunk cell.
        team.For(Land.Length, Grain, (from, to) =>
        {
            var roots = _lists[from / Grain];
            roots.Clear();
            for (var l = from; l < to; l++)
            {
                var c = Land[l];
                var r = Receiver[c];
                _group[c] = -1;
                if (_trunk[c] == 0 && (Sea[r] || _trunk[r] != 0))
                {
                    roots.Add(c);
                }
            }
        });
        for (var k = 0; k < (Land.Length + Grain - 1) / Grain; k++)
        {
            _roots.AddRange(_lists[k]);
        }

        for (var g = 0; g < _roots.Count; g++)
        {
            _group[_roots[g]] = g;
        }

        foreach (var c in _trunkCells)
        {
            _group[c] = -2;
        }

        ChaseGroups(team);
        MakeTasks();
        team.For(_taskCount, 1, (from, to) =>
        {
            for (var t = from; t < to; t++)
            {
                for (var g = _tasks[t].From; g < _tasks[t].To; g++)
                {
                    AccumulateGroup(g, runoff);
                }
            }
        });

        // Then the trunks, from the sources of the trunk down.
        foreach (var c in _trunkCells)
        {
            Upstream[c] = runoff[c];
            _count[c] = 1;
        }

        foreach (var c in _roots)
        {
            var r = Receiver[c];
            if (!Sea[r])
            {
                Upstream[r] += Upstream[c];
                _count[r] += _count[c];
            }
        }

        for (var t = _trunkCells.Count - 1; t >= 0; t--)
        {
            var c = _trunkCells[t];
            var r = Receiver[c];
            if (!Sea[r])
            {
                Upstream[r] += Upstream[c];
                _count[r] += _count[c];
            }
        }
    }

    // The trunk is a guess from the step before: any set of cells closed downstream gives the same sums.
    private void MarkTrunks()
    {
        var threshold = Math.Max(64, Land.Length / 256);
        foreach (var c in _trunkCells)
        {
            _trunk[c] = 0;
        }

        var old = _trunkCells.ToArray();
        _trunkCells.Clear();
        _cutting |= LargestGroup > Land.Length / 8;
        if (!(SplitTrunks ?? _cutting))
        {
            return;
        }

        if (old.Length == 0)
        {
            old = _count[Land[0]] == 0 ? [] : Array.FindAll(Land, c => _count[c] >= threshold);
        }

        // Close it downstream under today's receivers, then list it downstream first.
        var marked = new List<int>();
        foreach (var start in old)
        {
            if (_count[start] < threshold)
            {
                continue;
            }

            for (var c = start; !Sea[c] && _trunk[c] == 0; c = Receiver[c])
            {
                _trunk[c] = 1;
                marked.Add(c);
            }
        }

        // Cells that grew into a trunk in the last step join at the rim of the old one.
        for (var m = 0; m < marked.Count; m++)
        {
            var c = marked[m];
            for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
            {
                var n = _grid.Neighbour[k];
                if (n >= 0 && !Sea[n] && _trunk[n] == 0 && Receiver[n] == c && _count[n] >= threshold)
                {
                    _trunk[n] = 1;
                    marked.Add(n);
                }
            }
        }

        foreach (var c in marked)
        {
            if (Sea[Receiver[c]])
            {
                _trunkCells.Add(c);
            }
        }

        for (var t = 0; t < _trunkCells.Count; t++)
        {
            AddDonors(_trunkCells[t], _trunkCells);
        }
    }

    private void AddDonors(int c, List<int> list)
    {
        for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
        {
            var n = _grid.Neighbour[k];
            if (n >= 0 && _trunk[n] != 0 && Receiver[n] == c)
            {
                list.Add(n);
            }
        }
    }

    private void ChaseGroups(Team team) => team.For(Land.Length, Grain, (from, to) =>
    {
        for (var l = from; l < to; l++)
        {
            Follow(Land[l], Receiver, _group);
        }
    });

    private void Chase(Team team, int[] next, int[] label) => team.For(Land.Length, Grain, (from, to) =>
    {
        for (var l = from; l < to; l++)
        {
            Follow(Land[l], next, label);
        }
    });

    private void Follow(int start, int[] next, int[] label)
    {
        if (Volatile.Read(ref label[start]) != -1)
        {
            return;
        }

        var c = start;
        var found = -1;
        while (found == -1)
        {
            c = next[c];
            found = Sea[c] ? 0 : Volatile.Read(ref label[c]);
        }

        for (c = start; !Sea[c] && Volatile.Read(ref label[c]) == -1; c = next[c])
        {
            Volatile.Write(ref label[c], found);
        }
    }

    private void MakeTasks()
    {
        var groups = _roots.Count;
        Grow(ref _groupStart, groups + 1);
        Grow(ref _groupSize, groups + 1);
        Array.Clear(_groupSize, 0, groups);
        foreach (var c in Land)
        {
            if (_group[c] >= 0)
            {
                _groupSize[_group[c]]++;
            }
        }

        if (_tasks.Length < groups)
        {
            _tasks = new (int, int, int)[groups * 2];
        }

        _taskCount = 0;
        LargestGroup = 0;
        int at = 0, first = 0, cells = 0;
        var enough = Math.Max(256, Land.Length / 256);
        for (var g = 0; g < groups; g++)
        {
            _groupStart[g] = at;
            at += _groupSize[g];
            cells += _groupSize[g];
            LargestGroup = Math.Max(LargestGroup, _groupSize[g]);
            if (cells >= enough || g == groups - 1)
            {
                _tasks[_taskCount++] = (first, g + 1, cells);
                first = g + 1;
                cells = 0;
            }
        }

        // The largest first, so none starts last.
        Array.Sort(_tasks, 0, _taskCount, LargestFirst.Instance);
    }

    private void AccumulateGroup(int g, long[] runoff)
    {
        int start = _groupStart[g], end = start + 1;
        _order[start] = _roots[g];
        for (var at = start; at < end; at++)
        {
            var c = _order[at];
            Upstream[c] = runoff[c];
            _count[c] = 1;
            for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
            {
                var n = _grid.Neighbour[k];
                if (n >= 0 && Receiver[n] == c && _trunk[n] == 0)
                {
                    _order[end++] = n;
                }
            }
        }

        Debug.Assert(end - start == _groupSize[g]);
        for (var at = end - 1; at > start; at--)
        {
            var c = _order[at];
            Upstream[Receiver[c]] += Upstream[c];
            _count[Receiver[c]] += _count[c];
        }
    }

    /// <summary>One implicit step of stream-power incision, m = ½ and n = 1, downstream first.</summary>
    /// <param name="team">The threads.</param>
    /// <param name="uplift">Metres a year.</param>
    /// <param name="years">The step.</param>
    /// <param name="strength">Erodibility times √(m² of mean-runoff land an <see cref="Upstream"/> unit stands for),
    /// over the body's radius: what times √Upstream, years and the inverse distance is the update's factor.</param>
    public void Incise(Team team, double[] uplift, double years, double strength)
    {
        foreach (var c in _trunkCells)
        {
            InciseCell(c, uplift, years, strength);
        }

        team.For(_taskCount, 1, (from, to) =>
        {
            for (var t = from; t < to; t++)
            {
                for (var g = _tasks[t].From; g < _tasks[t].To; g++)
                {
                    for (var at = _groupStart[g]; at < _groupStart[g] + _groupSize[g]; at++)
                    {
                        InciseCell(_order[at], uplift, years, strength);
                    }
                }
            }
        });
    }

    private void InciseCell(int c, double[] uplift, double years, double strength)
    {
        var below = Water[Receiver[c]];
        var raised = Height[c] + (uplift[c] * years);
        if (raised > below)
        {
            var f = strength * years * Math.Sqrt(Least is null ? Upstream[c] : Math.Max(Upstream[c], Least[c])) * _receiverInverse[c];
            f = Rate is null ? f : f * Rate[c];

            // A mean of the two, which rounding may put an ulp under the lower one.
            Height[c] = Water[c] = Math.Max(below, (raised + (f * below)) / (1 + f));
        }
        else
        {
            // Under water: no river cuts here, and the surface is the receiver's.
            Height[c] = raised;
            Water[c] = below;
        }
    }

    private void Push(Entry entry)
    {
        if (_heap.Count == _heap.Items.Length)
        {
            Array.Resize(ref _heap.Items, _heap.Items.Length * 2);
        }

        var items = _heap.Items;
        var at = _heap.Count++;
        while (at > 0)
        {
            var parent = (at - 1) / 2;
            if (!entry.Before(items[parent]))
            {
                break;
            }

            items[at] = items[parent];
            at = parent;
        }

        items[at] = entry;
    }

    private Entry Pop()
    {
        var items = _heap.Items;
        var top = items[0];
        var last = items[--_heap.Count];
        var count = _heap.Count;
        var at = 0;
        while (true)
        {
            var child = (2 * at) + 1;
            if (child >= count)
            {
                break;
            }

            if (child + 1 < count && items[child + 1].Before(items[child]))
            {
                child++;
            }

            if (!items[child].Before(last))
            {
                break;
            }

            items[at] = items[child];
            at = child;
        }

        items[at] = last;
        return top;
    }

    private static void Grow<T>(ref T[] array, int count)
    {
        if (array.Length < count)
        {
            Array.Resize(ref array, Math.Max(count, array.Length * 2));
        }
    }

    // Ordered by level, then cell: a total order, so equal sills always give way in the same order.
    private readonly record struct Entry(double Level, int Id)
    {
        public bool Before(in Entry other) => Level < other.Level || (Level == other.Level && Id < other.Id);
    }

    private readonly record struct BasinEdge(int From, int To, double Pass);

    private sealed class LargestFirst : IComparer<(int From, int To, int Cells)>
    {
        public static readonly LargestFirst Instance = new();

        public int Compare((int From, int To, int Cells) x, (int From, int To, int Cells) y) =>
            x.Cells != y.Cells ? y.Cells.CompareTo(x.Cells) : x.From.CompareTo(y.From);
    }
}
