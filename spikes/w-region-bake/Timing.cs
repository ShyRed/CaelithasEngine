using System.Diagnostics;
using System.Runtime;
using System.Runtime.Intrinsics.X86;

namespace WBakeCost;

/// <summary>Runs R6 and R7: what regions cost while the game plays, and what the game's Frames pay.</summary>
internal static class Timing
{
    public static int Run(Options o)
    {
        CoarseMap map;
        double coarseMs;
        using (var team = new Team(8, ThreadPriority.BelowNormal))
        {
            var begin = Stopwatch.GetTimestamp();
            map = EdgeChecks.Coarse(o, team);
            coarseMs = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
        }

        var threads = o.Whole("threads", 4);
        var ratio = o.Whole("ratio", 4);
        var fine = new Lattice(map.Lattice.N * ratio);
        var regions = o.Text("shapes", "squares") == "squares" ? Regions.Squares(map) : Regions.Watersheds(map, map.Cells / 384, map.Cells / 384 / 4);
        var plan = new RegionPlan(o.Whole("steps", 100), o.Whole("band", 4), 0, 100) { CoarseSlopes = o.Text("slopes", "coarse") == "coarse" };

        // The regions with the most land, as they cost most; equal ones by number.
        var which = Enumerable.Range(0, regions.Count).OrderByDescending(r => regions.Cells[r].Count(c => !map.Sea[c])).ThenBy(r => r).Take(8).ToArray();

        // idle: the game's own threads run and the pool has nothing else to do. busy: the pool's other threads work too.
        var load = o.Text("load", "none");
        using var play = load == "none" ? null : new PlayLoad(load == "busy" ? 10 - threads : 0, memory: true, menu: false, game: false);
        Thread.Sleep(3000);
        var alone = play?.TakeFrames() ?? [];
        var seconds = new double[which.Length];
        var allocated = new long[which.Length];
        var land = new int[which.Length];
        var next = -1;
        var all = Stopwatch.GetTimestamp();
        var workers = new Thread[threads];
        for (var t = 0; t < threads; t++)
        {
            workers[t] = new Thread(() =>
            {
                using var one = new Team(1, ThreadPriority.BelowNormal);
                for (var k = Interlocked.Increment(ref next); k < which.Length; k = Interlocked.Increment(ref next))
                {
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    var begin = Stopwatch.GetTimestamp();
                    var r = RegionBake.Run(map, regions, fine, which[k], plan, one);
                    seconds[k] = Stopwatch.GetElapsedTime(begin).TotalSeconds;
                    allocated[k] = GC.GetAllocatedBytesForCurrentThread() - before;
                    land[k] = r.Outlet.Count(w => !w);
                }
            })
            { Priority = ThreadPriority.BelowNormal, IsBackground = true };
            workers[t].Start();
        }

        foreach (var w in workers)
        {
            w.Join();
        }

        var total = Stopwatch.GetElapsedTime(all).TotalSeconds;
        var beside = play?.TakeFrames() ?? [];
        Console.WriteLine($"{{\"runtime\":\"{(JitInfo.GetCompiledMethodCount() > 0 ? "jit" : Avx2.IsSupported ? "aot-v3" : "aot")}\",\"seed\":{o.Body.Seed},\"ocean\":{o.Body.OceanShare},\"slopes\":\"{o.Text("slopes", "coarse")}\",\"shape\":\"{regions.Shape}\",\"ratio\":{ratio},\"threads\":{threads},\"load\":\"{load}\",\"coarseMs\":{coarseMs:F0},\"first\":{seconds[0]:F3},\"slowest\":{seconds.Max():F3},\"mean\":{seconds.Average():F3},\"total\":{total:F3},\"mostLand\":{land.Max()},\"allocatedMB\":{allocated.Max() / 1048576.0:F1},\"frames\":{Commands.Percentiles(beside)},\"framesAlone\":{Commands.Percentiles(alone)}}}");
        return 0;
    }

    /// <summary>What one landing waits for with way C: every solve that shares in the ground around it, then the mixing.
    /// </summary>
    public static int Land(Options o)
    {
        CoarseMap map;
        using (var team = new Team(8, ThreadPriority.BelowNormal))
        {
            map = EdgeChecks.Coarse(o, team);
        }

        var fine = new Lattice(map.Lattice.N * o.Whole("ratio", 4));
        var regions = Regions.Squares(map);
        var way = o.Text("way", "C8");
        var plan = Blended.PlanOf(o, way);
        var side = map.Lattice.N / 8;

        // The corner whose four squares hold the most land; an edge and a middle beside it.
        int best = -1, most = -1;
        for (var c = 0; c < map.Cells; c++)
        {
            int i = map.Lattice.Column(c), j = map.Lattice.Row(c);
            if (i % side != 0 || j % side != 0 || i == 0 || j == 0)
            {
                continue;
            }

            var land = 0;
            for (var y = -side; y < side; y++)
            {
                for (var x = -side; x < side; x++)
                {
                    land += map.Sea[map.Lattice.Cell(map.Lattice.Face(c), i + x, j + y)] ? 0 : 1;
                }
            }

            (best, most) = land > most ? (c, land) : (best, most);
        }

        var ground = new BaseGround(map, fine);
        var place = o.Text("place", "corner");
        var (dx, dy) = place switch { "corner" => (0, 0), "edge" => (0, side / 2), _ => (side / 2, side / 2) };
        var home = ground.FineOf(map.Lattice.Cell(map.Lattice.Face(best), map.Lattice.Column(best) + dx, map.Lattice.Row(best) + dy), 0, 0);

        // 160 km each way around the landing place.
        var blend = new Blend(map, regions, fine, plan);
        var around = new List<int>();
        for (var y = -16; y < 16; y++)
        {
            for (var x = -16; x < 16; x++)
            {
                around.Add(fine.Cell(fine.Face(home), fine.Column(home) + x, fine.Row(home) + y));
            }
        }

        int[] need = [.. around.SelectMany(c => blend.Needs(regions.Of[ground.CoarseOf(c)]).Where(r => blend.WeightAt(r, c) > 0)).Distinct().Order()];
        var threads = o.Whole("threads", 4);
        var load = o.Text("load", "busy");
        using var play = load == "none" ? null : new PlayLoad(load == "busy" ? 10 - threads : 0, memory: true, menu: false, game: false);
        Thread.Sleep(3000);
        var alone = play?.TakeFrames() ?? [];
        var solves = new RegionResult[need.Length];
        var seconds = new double[need.Length];
        var allocated = new long[need.Length];
        var next = -1;
        var all = Stopwatch.GetTimestamp();
        var workers = new Thread[threads];
        for (var t = 0; t < threads; t++)
        {
            workers[t] = new Thread(() =>
            {
                using var one = new Team(1, ThreadPriority.BelowNormal);
                for (var k = Interlocked.Increment(ref next); k < need.Length; k = Interlocked.Increment(ref next))
                {
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    var begin = Stopwatch.GetTimestamp();
                    solves[k] = RegionBake.Run(map, regions, fine, need[k], plan, one);
                    seconds[k] = Stopwatch.GetElapsedTime(begin).TotalSeconds;
                    allocated[k] = GC.GetAllocatedBytesForCurrentThread() - before;
                }
            })
            { Priority = ThreadPriority.BelowNormal, IsBackground = true };
            workers[t].Start();
        }

        foreach (var w in workers)
        {
            w.Join();
        }

        // A new one, so that working out the weights is timed too.
        var mixing = Stopwatch.GetTimestamp();
        blend = new Blend(map, regions, fine, plan);
        var byRegion = solves.ToDictionary(r => r.Region);
        double sum = 0;
        foreach (var c in around)
        {
            sum += blend.HeightAt(c, 0, byRegion);
        }

        var mixed = Stopwatch.GetElapsedTime(mixing).TotalSeconds;
        var total = Stopwatch.GetElapsedTime(all).TotalSeconds;
        var beside = play?.TakeFrames() ?? [];
        Console.WriteLine($"{{\"runtime\":\"{(JitInfo.GetCompiledMethodCount() > 0 ? "jit" : "aot")}\",\"seed\":{o.Body.Seed},\"ocean\":{o.Body.OceanShare},\"way\":\"{way}\",\"place\":\"{place}\",\"threads\":{threads},\"load\":\"{load}\",\"solves\":{need.Length},\"cells\":{solves[0].Cells.Length},\"slowest\":{seconds.Max():F3},\"mixing\":{mixed:F3},\"total\":{total:F3},\"allocatedMB\":{allocated.Max() / 1048576.0:F1},\"meanHeight\":{sum / around.Count:F0},\"frames\":{Commands.Percentiles(beside)},\"framesAlone\":{Commands.Percentiles(alone)}}}");
        return 0;
    }
}
