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
}
