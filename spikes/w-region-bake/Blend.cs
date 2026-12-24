using System.Diagnostics;
using System.Globalization;
using CaelithasEngine.Core.Analysis;

namespace WBakeCost;

/// <summary>Way C: every region is solved with a margin around it, and finished ground is the mean of all solves near a
/// place, weighted by how far the place lies inside each region.</summary>
/// <remarks>
/// A solve reads the coarse map alone, never another solve, so the order they run in can't matter. Weights depend on
/// where regions lie and nothing else, so whoever asks for a cell gets the same height. One caller at a time.
/// </remarks>
[Deterministic]
internal sealed class Blend(CoarseMap map, Regions regions, Lattice fine, RegionPlan plan)
{
    private readonly BaseGround _ground = new(map, fine);
    private readonly Dictionary<int, Reach> _reaches = [];

    /// <summary>A region's own cells, ascending, with their rows to its edge; rows of the cells around it; and the
    /// regions those belong to, ascending.</summary>
    private sealed record Reach(int[] Cells, int[] Row, Dictionary<int, int> Outside, int[] Near);

    /// <summary>The regions whose solves a region's finished ground needs, itself among them, ascending.</summary>
    public int[] Needs(int region) => Of(region).Near;

    /// <summary>Finished ground of a region from the solves it needs.</summary>
    public RegionResult Finish(int region, IReadOnlyDictionary<int, RegionResult> solves)
    {
        var reach = Of(region);
        var own = solves[region];
        var count = reach.Cells.Length;
        var from = new int[count];
        var height = new double[count];
        for (var c = 0; c < count; c++)
        {
            from[c] = Array.BinarySearch(own.Cells, reach.Cells[c]);
            height[c] = HeightAt(reach.Cells[c], region, solves);
        }

        return new RegionResult(region, reach.Cells, height, (double[])height.Clone(), Pick(own.Receiver), Pick(own.Upstream), reach.Row, own.Stranded,
            Pick(own.Base), Pick(own.Outlet), Pick(own.Added), Pick(own.Uplift), own.Least is null ? null : Pick(own.Least));

        T[] Pick<T>(T[] all)
        {
            var some = new T[count];
            for (var c = 0; c < count; c++)
            {
                some[c] = all[from[c]];
            }

            return some;
        }
    }

    /// <summary>Finished height at one cell. Only a fault may read who asks.</summary>
    public double HeightAt(int cell, int asker, IReadOnlyDictionary<int, RegionResult> solves)
    {
        double sum = 0, all = 0, first = 0;
        var same = true;
        foreach (var region in Of(regions.Of[_ground.CoarseOf(cell)]).Near)
        {
            var weight = WeightAt(region, cell);
            if (weight <= 0)
            {
                continue;
            }

            var solve = solves[region];
            var height = solve.Height[Array.BinarySearch(solve.Cells, cell)];
            weight *= plan.Fault == BakeFault.OwnWeights && region == asker ? 1.01 : 1;
            same &= all == 0 || height == first;
            first = height;
            sum += weight * height;
            all += weight;
        }

        // Rivers and lakes stand at one level in every solve; rounding must not move them.
        return same ? first : sum / all;
    }

    /// <summary>A region's share at a cell before all shares are made to add up to one: 1 deep inside, ½ at the edge,
    /// 0 from <see cref="RegionPlan.Blend"/> rows outside.</summary>
    public double WeightAt(int region, int cell)
    {
        var reach = Of(region);
        var at = Array.BinarySearch(reach.Cells, cell);
        double rows;
        if (at >= 0)
        {
            rows = reach.Row[at] - 0.5;
        }
        else if (reach.Outside.TryGetValue(cell, out var outside))
        {
            rows = 0.5 - outside;
        }
        else
        {
            return 0;
        }

        if (plan.Fault == BakeFault.HardCut)
        {
            return at >= 0 ? 1 : 0;
        }

        var t = Math.Clamp((rows + plan.Blend) / (2.0 * plan.Blend), 0, 1);
        return t * t * (3 - (2 * t));
    }

    private Reach Of(int region)
    {
        if (_reaches.TryGetValue(region, out var known))
        {
            return known;
        }

        var coarse = regions.Cells[region];
        var ratio = _ground.Ratio;
        var block = ratio * ratio;
        var cells = new int[coarse.Length * block];
        for (var c = 0; c < cells.Length; c++)
        {
            cells[c] = _ground.FineOf(coarse[c / block], c % block % ratio, c % block / ratio);
        }

        Array.Sort(cells);
        var row = new int[cells.Length];
        var outside = new Dictionary<int, int>();
        var near = new SortedSet<int> { region };
        var inward = new Queue<int>();
        var outward = new Queue<int>();
        for (var c = 0; c < cells.Length; c++)
        {
            for (var k = 0; k < Grid.Slots; k++)
            {
                var n = fine.Neighbour(cells[c], k);
                if (n < 0 || regions.Of[_ground.CoarseOf(n)] == region)
                {
                    continue;
                }

                if (row[c] == 0)
                {
                    row[c] = 1;
                    inward.Enqueue(c);
                }

                if (outside.TryAdd(n, 1))
                {
                    outward.Enqueue(n);
                }
            }
        }

        while (inward.Count > 0)
        {
            var c = inward.Dequeue();
            for (var k = 0; k < Grid.Slots; k++)
            {
                var n = Array.BinarySearch(cells, fine.Neighbour(cells[c], k));
                if (n >= 0 && row[n] == 0)
                {
                    row[n] = row[c] + 1;
                    inward.Enqueue(n);
                }
            }
        }

        while (outward.Count > 0)
        {
            var cell = outward.Dequeue();
            var far = outside[cell];
            near.Add(regions.Of[_ground.CoarseOf(cell)]);
            for (var k = 0; far < plan.Blend && k < Grid.Slots; k++)
            {
                var n = fine.Neighbour(cell, k);
                if (n >= 0 && regions.Of[_ground.CoarseOf(n)] != region && outside.TryAdd(n, far + 1))
                {
                    outward.Enqueue(n);
                }
            }
        }

        return _reaches[region] = new Reach(cells, row, outside, [.. near]);
    }
}

/// <summary>Runs way C for several regions at once.</summary>
internal static class Blended
{
    /// <summary>All solves these regions need, then their finished ground.</summary>
    public static (RegionResult[] Finished, SortedDictionary<int, RegionResult> Solves) Solve(CoarseMap map, Regions regions, Lattice fine, int[] which, RegionPlan plan, Team team, List<double> seconds)
    {
        var blend = new Blend(map, regions, fine, plan);
        int[] need = [.. which.SelectMany(blend.Needs).Distinct().Order()];
        var wide = new RegionResult[need.Length];
        var times = new double[need.Length];
        team.For(need.Length, 1, (from, to) =>
        {
            using var one = new Team(1, ThreadPriority.BelowNormal);
            for (var k = from; k < to; k++)
            {
                var begin = Stopwatch.GetTimestamp();
                wide[k] = RegionBake.Run(map, regions, fine, need[k], plan, one);
                times[k] = Stopwatch.GetElapsedTime(begin).TotalSeconds;
            }
        });
        seconds.AddRange(times);
        var solves = new SortedDictionary<int, RegionResult>(wide.ToDictionary(r => r.Region));
        var finished = new RegionResult[which.Length];
        team.For(which.Length, 1, (from, to) =>
        {
            var mine = new Blend(map, regions, fine, plan);
            for (var k = from; k < to; k++)
            {
                finished[k] = mine.Finish(which[k], solves);
            }
        });
        return (finished, solves);
    }

    /// <summary>B4 or A8 as before; C8 blends over 8 rows on both sides of an edge, C16 over 16. Margins keep a solve's
    /// own rim at least 28 rows from all it gives to finished ground.</summary>
    public static RegionPlan PlanOf(Options o, string way)
    {
        var rows = int.Parse(way[1..], CultureInfo.InvariantCulture);
        var margin = way[0] switch { 'A' => o.Whole("margin", 8), 'C' => o.Whole("margin", rows <= 8 ? 9 : 12), _ => 0 };
        return new RegionPlan(o.Whole("steps", 100), rows, margin, o.Text("free", "no") == "yes" ? 1e9 : o.Number("limit", 100))
        {
            CoarseSlopes = o.Text("slopes", way[0] == 'C' ? "fine" : "coarse") == "coarse",
            Blend = way[0] == 'C' ? rows : 0,
            Fault = o.Text("cut", "no") == "yes" ? BakeFault.HardCut : BakeFault.None,
        };
    }
}
