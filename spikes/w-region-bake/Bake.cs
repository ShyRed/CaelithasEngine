using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using CaelithasEngine.Core.Analysis;

namespace WBakeCost;

/// <summary>How a body is baked: the sizes run in turn, each from the result before it.</summary>
/// <param name="Levels">Cells per face edge (each four times the last) and erosion steps.</param>
/// <param name="StepYears">Years a step.</param>
/// <param name="Sweeps">Moisture sweeps a season.</param>
/// <param name="Flood">Which flood.</param>
/// <param name="SplitTrunks">Subtrees in parallel rather than whole catchments; null for where it pays.</param>
internal sealed record Plan((int N, int Steps)[] Levels, double StepYears, int Sweeps, FloodKind Flood, bool? SplitTrunks)
{
    /// <summary>Digs the first step's hollows again after every step: what floods cost where lakes never go.</summary>
    public bool KeepPits { get; init; }

    /// <summary>One wind everywhere, for tests of the sweep.</summary>
    public double? Wind { get; init; }

    /// <summary>Times the erodibility.</summary>
    public double Hardness { get; init; } = 1;

    /// <summary>Climate is made at no finer size than this, as the design says; finer levels read it.</summary>
    public int ClimateSize { get; init; } = 256;
}

/// <summary>One stage's time over a Bake, in milliseconds.</summary>
internal readonly record struct StageTime(string Name, double Total, double First, double Last);

/// <summary>The stages of one size, with its memory. Made once and reused, as a pooled workspace would be.</summary>
internal sealed class Level
{
    public Level(int n, Team team, int climateSize, double? wind)
    {
        Grid = new Grid(n, team);
        Drainage = new Drainage(Grid);
        Start = new double[Grid.Cells];
        Uplift = new double[Grid.Cells];
        Moisture = n <= climateSize ? new Moisture(Grid) { UniformWind = wind } : null;
        Runoff = Moisture?.Runoff ?? new long[Grid.Cells];
    }

    public Grid Grid { get; }

    public Drainage Drainage { get; }

    public double[] Start { get; }

    public double[] Uplift { get; }

    public Moisture? Moisture { get; }

    public long[] Runoff { get; }

    public EnergyBalance Heat { get; } = new();
}

/// <summary>Runs the stages in order and times each. The caller is one of the team's threads.</summary>
internal sealed class Bake(Body body, Plan plan, Team team)
{
    // Erodibility in 1/year for m = ½, n = 1, against square metres of land with Earth's mean runoff.
    public const double Erodibility = 1e-6;
    public const double MeanRunoff = 270; // mm a year on Earth's land, docs/research/erosion-and-hydrology.md section 5

    private readonly Dictionary<int, Level> _levels = [];
    private readonly Dictionary<string, (double Total, double First, double Last)> _times = [];
    private readonly List<string> _names = [];
    private long _mark;

    /// <summary>Called after each step with the level and the steps done there.</summary>
    public Action<Level, int>? AfterStep { get; init; }

    public Level Finest => _levels[plan.Levels[^1].N];

    public Level At(int n) => _levels[n];

    /// <summary>What turns <see cref="Drainage.Upstream"/> into m³ a second, with Earth's mean runoff on land.</summary>
    public double FlowPerUnit { get; private set; }

    public IEnumerable<StageTime> Times
    {
        get
        {
            foreach (var name in _names)
            {
                var (total, first, last) = _times[name];
                yield return new StageTime(name, total, first, last);
            }
        }
    }

    /// <summary>The whole Bake, from request to the last receiver. Returns milliseconds.</summary>
    public double Run()
    {
        _times.Clear();
        _names.Clear();
        var begin = Stopwatch.GetTimestamp();
        Level? coarse = null;
        foreach (var (n, steps) in plan.Levels)
        {
            coarse = RunLevel(n, steps, coarse);
        }

        return Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
    }

    private Level RunLevel(int n, int steps, Level? coarse)
    {
        var tag = n + ".";
        _mark = Stopwatch.GetTimestamp();
        if (!_levels.TryGetValue(n, out var level))
        {
            _levels[n] = level = new Level(n, team, plan.ClimateSize, plan.Wind);
            Lap(tag + "grid");
        }

        var grid = level.Grid;
        var drainage = level.Drainage;
        drainage.SplitTrunks = plan.SplitTrunks;
        new Plates(body, n).Run(grid, team, level.Start, level.Uplift);
        Lap(tag + "plates");
        var seaLevel = SeaLevel.Find(grid, level.Start, body.OceanShare);
        Lap(tag + "sea-level");
        if (level.Moisture is { } moisture)
        {
            // Without a sea, heights count from the lowest ground.
            var datum = double.IsNegativeInfinity(seaLevel) ? level.Start.Min() - 1 : seaLevel;
            level.Heat.Run(grid, level.Start, datum);
            Lap(tag + "energy");
            moisture.Run(team, level.Start, datum, level.Heat, body.Radius, plan.Sweeps, measureImbalance: false, coarse?.Moisture is { } m ? (coarse.Grid, m) : null);
            Lap(tag + "moisture");
        }
        else
        {
            Refine.Runoff(coarse!.Grid, coarse.Runoff, grid, level.Runoff, team);
            Lap(tag + "refine-runoff");
        }

        if (coarse is null)
        {
            drainage.Start(level.Start, seaLevel);
        }
        else
        {
            var warm = new double[grid.Cells];
            Refine.Height(coarse, grid, level.Start, seaLevel, warm, team);
            drainage.Start(warm, seaLevel);
        }

        var strength = Strength(level);
        Lap(tag + "start");
        for (var step = 0; step < steps; step++)
        {
            Drain(level, tag);
            drainage.Incise(team, level.Uplift, plan.StepYears, strength);
            if (plan.KeepPits)
            {
                drainage.DigPits(first: step == 0);
            }

            Lap(tag + "incise");
            if (AfterStep is not null)
            {
                AfterStep(level, step + 1);
                _mark = Stopwatch.GetTimestamp();
            }
        }

        // The layout that belongs to the final heights.
        Drain(level, tag);
        return level;
    }

    private void Drain(Level level, string tag)
    {
        level.Drainage.Flood(team, plan.Flood);
        Lap(tag + "flood");
        level.Drainage.Route(team);
        Lap(tag + "route");
        level.Drainage.Accumulate(team, level.Runoff);
        Lap(tag + "accumulate");
    }

    /// <summary>The finest level's erosion strength, as <see cref="Drainage.Incise"/> takes it.</summary>
    public double LastStrength { get; private set; }

    private double Strength(Level level)
    {
        long water = 0, area = 0;
        foreach (var c in level.Drainage.Land)
        {
            water += level.Runoff[c];
            area += level.Grid.Area[c];
        }

        var squareMetres = 4 * Math.PI * body.Radius * body.Radius / Grid.UnitsPerSphere;
        var mean = area == 0 ? 1 : (double)water / area; // 2^-10 mm
        FlowPerUnit = MeanRunoff / 1000 / mean * squareMetres / (365.25 * 86400);
        return LastStrength = plan.Hardness * Erodibility * Math.Sqrt(squareMetres / mean) / body.Radius;
    }

    private void Lap(string name)
    {
        var now = Stopwatch.GetTimestamp();
        var ms = Stopwatch.GetElapsedTime(_mark, now).TotalMilliseconds;
        _mark = now;
        if (_times.TryGetValue(name, out var t))
        {
            _times[name] = (t.Total + ms, t.First, ms);
        }
        else
        {
            _names.Add(name);
            _times[name] = (ms, ms, ms);
        }
    }

    /// <summary>Hashes of what every stage left behind, each level's in turn.</summary>
    public IEnumerable<(string Stage, string Hash)> Hashes()
    {
        foreach (var (n, _) in plan.Levels)
        {
            var level = _levels[n];
            var tag = n + ".";
            yield return (tag + "grid", Hash<int>(level.Grid.Neighbour, level.Grid.Area));
            yield return (tag + "plates", Hash<double>(level.Start, level.Uplift));
            yield return (tag + "energy", Hash<double>(level.Heat.Mean, level.Heat.Cosine, level.Heat.Sine));
            yield return (tag + "rain", level.Moisture is { } m ? Hash<double>(m.Rain) : "-");
            yield return (tag + "runoff", Hash<long>(level.Runoff));
            yield return (tag + "height", Hash<double>(level.Drainage.Height, level.Drainage.Water));
            yield return (tag + "filled", Hash<double>(level.Drainage.Filled));
            yield return (tag + "receivers", Hash<int>(level.Drainage.Receiver));
            yield return (tag + "upstream", Hash<long>(level.Drainage.Upstream));
        }
    }

    private static string Hash<T>(params T[][] arrays)
        where T : unmanaged
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var array in arrays)
        {
            sha.AppendData(MemoryMarshal.AsBytes<T>(array));
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset())[..16];
    }
}

/// <summary>The height that leaves the asked share of the sphere under water.</summary>
[Deterministic]
internal static class SeaLevel
{
    /// <summary>Negative infinity when nothing is to be covered.</summary>
    public static double Find(Grid grid, double[] height, double share)
    {
        if (share <= 0)
        {
            return double.NegativeInfinity;
        }

        long total = 0;
        foreach (var area in grid.Area)
        {
            total += area;
        }

        // Equal heights may swap places, but then the level found is the same number.
        var sorted = (double[])height.Clone();
        var areas = (int[])grid.Area.Clone();
        Array.Sort(sorted, areas);
        var wanted = share * total;
        long covered = 0;
        for (var k = 0; k < sorted.Length; k++)
        {
            covered += areas[k];
            if (covered >= wanted)
            {
                return sorted[k];
            }
        }

        return sorted[^1];
    }
}

/// <summary>From one size to one four times finer.</summary>
[Deterministic]
internal static class Refine
{
    private const int Ratio = 4;

    /// <summary>The coarse result, plus what the fine start holds that the coarse start could not.</summary>
    public static void Height(Level coarse, Grid grid, double[] fineStart, double seaLevel, double[] result, Team team)
    {
        // Under water the coarse heights are sea level, so take the change erosion made, which is zero there.
        var change = new double[coarse.Grid.Cells];
        for (var c = 0; c < change.Length; c++)
        {
            change[c] = coarse.Drainage.Sea[c] ? 0 : coarse.Drainage.Height[c] - coarse.Start[c];
        }

        team.For(grid.Cells, 4096, (from, to) =>
        {
            for (var c = from; c < to; c++)
            {
                // The coast stays where the fine start has it: land may be worn low, never under the sea.
                var h = fineStart[c] + Sample(coarse.Grid, change, grid, c);
                var floor = double.IsNegativeInfinity(seaLevel) ? h : seaLevel + (0.05 * (fineStart[c] - seaLevel));
                result[c] = fineStart[c] <= seaLevel ? fineStart[c] : Math.Max(h, floor);
            }
        });
    }

    public static void Runoff(Grid coarse, long[] coarseRunoff, Grid grid, long[] runoff, Team team)
    {
        var depth = new double[coarse.Cells];
        for (var c = 0; c < depth.Length; c++)
        {
            depth[c] = (double)coarseRunoff[c] / coarse.Area[c];
        }

        // A coast cell beside coarse sea still gets some rain.
        team.For(grid.Cells, 4096, (from, to) =>
        {
            for (var c = from; c < to; c++)
            {
                runoff[c] = (long)Math.Max(2048, Sample(coarse, depth, grid, c)) * grid.Area[c];
            }
        });
    }

    public static void Field(Grid coarse, double[] field, Grid grid, double[] result, Team team) =>
        team.For(grid.Cells, 4096, (from, to) =>
        {
            for (var c = from; c < to; c++)
            {
                result[c] = Sample(coarse, field, grid, c);
            }
        });

    // Between the four nearest coarse cells, across face edges too.
    private static double Sample(Grid coarse, double[] field, Grid grid, int c)
    {
        int i = grid.Column(c), j = grid.Row(c);
        var home = (((grid.Face(c) * coarse.N) + (j / Ratio)) * coarse.N) + (i / Ratio);
        var x = (((i % Ratio) + 0.5) / Ratio) - 0.5;
        var y = (((j % Ratio) + 0.5) / Ratio) - 0.5;
        var a = coarse.Neighbour[(home * Grid.Slots) + (x > 0 ? Grid.East : Grid.West)];
        var b = coarse.Neighbour[(home * Grid.Slots) + (y > 0 ? Grid.North : Grid.South)];
        var d = coarse.Neighbour[(home * Grid.Slots) + (y > 0 ? (x > 0 ? 4 : 5) : (x > 0 ? 6 : 7))];
        var corner = d >= 0 ? field[d] : (field[home] + field[a] + field[b]) / 3;
        x = Math.Abs(x);
        y = Math.Abs(y);
        return ((1 - y) * (((1 - x) * field[home]) + (x * field[a]))) + (y * (((1 - x) * field[b]) + (x * corner)));
    }
}
