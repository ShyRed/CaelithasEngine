using CaelithasEngine.Core.Analysis;

namespace WBakeCost;

/// <summary>The finished coarse map: all that a region may read. Nothing here is written after it is made.</summary>
internal sealed class CoarseMap
{
    public CoarseMap(Body body, Bake bake)
    {
        var level = bake.Finest;
        var d = level.Drainage;
        Body = body;
        Lattice = new Lattice(level.Grid.N);
        Neighbour = level.Grid.Neighbour;
        Area = level.Grid.Area;
        SeaLevel = d.SeaLevel;
        Dry = body.OceanShare <= 0;
        Sea = (bool[])d.Sea.Clone();
        Filled = (double[])d.Filled.Clone();
        Receiver = (int[])d.Receiver.Clone();
        Upstream = (long[])d.Upstream.Clone();
        Runoff = (long[])level.Runoff.Clone();
        Strength = bake.LastStrength;
        FlowPerUnit = bake.FlowPerUnit;
        Change = new double[d.Height.Length];
        for (var c = 0; c < Change.Length; c++)
        {
            Change[c] = Sea[c] ? 0 : d.Height[c] - level.Start[c];
            Highest = Math.Max(Highest, d.Height[c] - SeaLevel);
        }
    }

    public Body Body { get; }

    public Lattice Lattice { get; }

    public int Cells => Sea.Length;

    public int[] Neighbour { get; }

    public int[] Area { get; }

    public double SeaLevel { get; }

    /// <summary>No sea: the one outlet is the lowest cell.</summary>
    public bool Dry { get; }

    public bool[] Sea { get; }

    /// <summary>The water's surface that drainage follows: never rises towards the receiver.</summary>
    public double[] Filled { get; }

    public int[] Receiver { get; }

    public long[] Upstream { get; }

    public long[] Runoff { get; }

    /// <summary>What erosion and uplift did to the start heights.</summary>
    public double[] Change { get; }

    public double Strength { get; }

    public double FlowPerUnit { get; }

    /// <summary>The highest peak over the sea, in metres.</summary>
    public double Highest { get; }

    /// <summary>A river's width in metres where it leaves a cell.</summary>
    public double Width(int cell) => Sea[cell] ? 0 : 7.2 * Math.Sqrt(Upstream[cell] * FlowPerUnit);
}

/// <summary>Ground before a region's erosion, at one fine cell.</summary>
internal readonly record struct Base(double Height, double Uplift, bool Sea);

/// <summary>Base ground and rain at any fine cell, from the coarse map and the cell's place alone.</summary>
[Deterministic]
internal sealed class BaseGround
{
    private readonly CoarseMap _map;
    private readonly Lattice _fine;
    private readonly Plates _plates;

    public BaseGround(CoarseMap map, Lattice fine)
    {
        _map = map;
        _fine = fine;
        _plates = new Plates(map.Body, fine.N);
        Ratio = fine.N / map.Lattice.N;
    }

    /// <summary>Fine cells along a coarse cell's side.</summary>
    public int Ratio { get; }

    public int CoarseOf(int cell) => _map.Lattice.Cell(_fine.Face(cell), _fine.Column(cell) / Ratio, _fine.Row(cell) / Ratio);

    public int FineOf(int coarse, int x, int y) =>
        _fine.Cell(_map.Lattice.Face(coarse), (_map.Lattice.Column(coarse) * Ratio) + x, (_map.Lattice.Row(coarse) * Ratio) + y);

    public Base At(int cell)
    {
        Span<double> dots = stackalloc double[Plates.Count];
        dots.Clear();
        var start = _plates.Sample(_fine.Direction(cell), dots, out var uplift);
        if (!_map.Dry && start <= _map.SeaLevel)
        {
            return new Base(start, 0, true);
        }

        // Land may be worn low, never under the sea: the coast stays where the fine start has it.
        var floor = _map.Dry ? _map.SeaLevel : _map.SeaLevel + (0.05 * (start - _map.SeaLevel));
        return new Base(Math.Max(start + Smooth(_map.Change, cell), floor), uplift, false);
    }

    // A quadratic B-spline over the 3 × 3 coarse cells around: smooth in value and slope, so the coarse grid doesn't show.
    private double Smooth(double[] field, int cell)
    {
        var home = CoarseOf(cell);
        var x = (((_fine.Column(cell) % Ratio) + 0.5) / Ratio) - 0.5;
        var y = (((_fine.Row(cell) % Ratio) + 0.5) / Ratio) - 0.5;
        double west = 0.5 * (0.5 - x) * (0.5 - x), east = 0.5 * (0.5 + x) * (0.5 + x), midX = 0.75 - (x * x);
        double south = 0.5 * (0.5 - y) * (0.5 - y), north = 0.5 * (0.5 + y) * (0.5 + y), midY = 0.75 - (y * y);
        var here = field[home];
        double e = Of(Grid.East), w = Of(Grid.West), n = Of(Grid.North), s = Of(Grid.South);
        return (midX * midY * here) + (east * midY * e) + (west * midY * w) + (midX * north * n) + (midX * south * s)
            + (east * north * Corner(4, e, n)) + (west * north * Corner(5, w, n)) + (east * south * Corner(6, e, s)) + (west * south * Corner(7, w, s));

        double Of(int slot) => field[_map.Neighbour[(home * Grid.Slots) + slot]];
        double Corner(int slot, double a, double b)
        {
            var c = _map.Neighbour[(home * Grid.Slots) + slot];
            return c >= 0 ? field[c] : (here + a + b) / 3;
        }
    }

    /// <summary>A coarse cell's yearly water, shared among its fine land cells by area, to the last unit.</summary>
    /// <param name="coarse">The coarse cell.</param>
    /// <param name="ground">Its fine cells, row by row.</param>
    /// <param name="water">One number a fine cell.</param>
    /// <returns>What no land cell could take, as all of them are sea.</returns>
    public long ShareWater(int coarse, ReadOnlySpan<Base> ground, Span<long> water)
    {
        water.Clear();
        long land = 0;
        for (var k = 0; k < ground.Length; k++)
        {
            land += ground[k].Sea ? 0 : _fine.Area(FineOf(coarse, k % Ratio, k / Ratio));
        }

        // Fine land where the coarse map has sea: as wet as the coarse land beside it.
        var total = _map.Sea[coarse] ? DepthBeside(coarse) * land : _map.Runoff[coarse];
        if (land == 0)
        {
            return total;
        }

        long upTo = 0, given = 0;
        for (var k = 0; k < ground.Length; k++)
        {
            if (!ground[k].Sea)
            {
                upTo += _fine.Area(FineOf(coarse, k % Ratio, k / Ratio));

                // Whole and remainder apart, so the product stays far inside 64 bits.
                var until = (total / land * upTo) + (total % land * upTo / land);
                water[k] = until - given;
                given = until;
            }
        }

        return 0;
    }

    private long DepthBeside(int coarse)
    {
        long water = 0, area = 0;
        for (var k = coarse * Grid.Slots; k < (coarse + 1) * Grid.Slots; k++)
        {
            var n = _map.Neighbour[k];
            if (n >= 0 && !_map.Sea[n])
            {
                water += _map.Runoff[n];
                area += _map.Area[n];
            }
        }

        return area == 0 ? 2048 : Math.Max(2048, water / area);
    }
}
