using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.Intrinsics.X86;
using WBakeCost;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
return args is [var verb, ..] ? verb switch
{
    "check" => Checks.Run(),
    "calibrate" => Commands.Calibrate(),
    "bake" => Commands.Bake(new Options(args)),
    "settle" => Commands.Settle(new Options(args)),
    "sweeps" => Commands.Sweeps(new Options(args)),
    "compare" => Commands.Compare(new Options(args)),
    "rivers" => Commands.Rivers(new Options(args)),
    "edges" => EdgeChecks.Run(new Options(args)),
    "cuts" => EdgeChecks.Cuts(new Options(args)),
    "quality" => Measures.Quality(new Options(args)),
    "measure" => Measures.Run(new Options(args)),
    "draw" => Pictures.Run(new Options(args)),
    "land" => Timing.Land(new Options(args)),
    "apart" => Measures.HowApart(new Options(args)),
    "why" => Measures.Why(new Options(args)),
    "time" => Timing.Run(new Options(args)),
    "order" => OrderChecks.Run(new Options(args)),
    _ => Commands.Usage(),
} : Commands.Usage();

internal sealed class Options(string[] args)
{
    public string Text(string name, string otherwise)
    {
        var at = Array.IndexOf(args, "--" + name);
        return at >= 0 ? args[at + 1] : otherwise;
    }

    public double Number(string name, double otherwise) => double.Parse(Text(name, otherwise.ToString("R", CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);

    public int Whole(string name, int otherwise) => (int)Number(name, otherwise);

    public Body Body => new((ulong)Whole("seed", 1), Number("ocean", 0.7));

    /// <summary>--levels 64:50,256:25</summary>
    public (int N, int Steps)[] Levels(string otherwise) =>
        Array.ConvertAll(Text("levels", otherwise).Split(','), l => (int.Parse(l.Split(':')[0], CultureInfo.InvariantCulture), int.Parse(l.Split(':')[1], CultureInfo.InvariantCulture)));

    public Plan Plan(string levels) => new(
        Levels(levels),
        Number("years", 1e6),
        Whole("sweeps", 16),
        Text("flood", "basins") == "heap" ? FloodKind.Heap : FloodKind.Basins,
        Text("split", "auto") switch { "yes" => true, "no" => false, _ => null })
    {
        KeepPits = Text("keep-pits", "no") == "yes",
        Hardness = Number("hardness", 1),
    };
}

internal static class Commands
{
    public static int Usage()
    {
        Console.WriteLine("""
            check                                    every stage on small bodies
            bake   --threads T --load none|play|compute|menu|game --levels N:S,N:S --repeat R [--warm SECONDS]
            settle --levels N:S,N:S --reference S    how the layout settles
            sweeps --n N                             how the moisture sweeps settle
            compare --levels N:S --other N:S,N:S     how far two Bakes' layouts lie apart
            rivers --levels N:S                      cells that hold a river
            edges  --ratio 4|8 --limit METRES        what crosses a region's edge, and how regions lie (hardness 3)
            quality                                  whether ground inside regions is still rough enough
            measure --ways B4,A8,C8,C16 --steps S --places N  an edge against the same place without one (hardness 3)
            cuts   --ratio 4|8                       why rivers lie deep under base ground
            order  --ratio 4|8 --steps S --band B    nine regions in several orders, with deliberate faults (hardness 3)
            land   --way C8 --place middle|edge|corner   what one landing waits for with way C
            apart  --way C16 --edge A,B              whether C and its control are solves of their own
            why    --edge A,B                         what makes the edge between two squares rough
            time   --threads 4|1 --load none|idle|busy --ratio 4|8   the eight regions with the most land (hardness 3)
            draw   --what orbit,fine,dull,rivers,lake,ground --out FOLDER   pictures to judge (hardness 3)
            Common: --seed, --ocean, --years, --sweeps, --flood heap|basins, --split yes|no|auto, --keep-pits yes, --hardness F
            """);
        return 2;
    }

    public static int Calibrate()
    {
        Console.WriteLine($"{PlayLoad.Calibrate():F0} noise samples a millisecond");
        return 0;
    }

    public static int Bake(Options o)
    {
        var threads = o.Whole("threads", 8);
        var load = o.Text("load", "none");
        var plan = o.Plan("256:50");
        using var play = load == "none" ? null : new PlayLoad(load == "menu" ? 0 : Math.Max(0, 10 - threads), load is "play" or "game", load == "menu", load == "game");
        Thread.Sleep((int)(o.Number("warm", 0) * 1000));
        var alone = play?.TakeFrames() ?? [];
        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        using var team = new Team(threads, ThreadPriority.BelowNormal);
        var bake = new Bake(o.Body, plan, team);
        var name = $"{{\"runtime\":\"{(JitInfo.GetCompiledMethodCount() > 0 ? "jit" : Avx2.IsSupported ? "aot-v3" : "aot")}\",\"threads\":{threads},\"load\":\"{load}\",\"levels\":\"{o.Text("levels", "256:50")}\",\"ocean\":{o.Body.OceanShare},\"seed\":{o.Body.Seed},\"flood\":\"{plan.Flood}\",\"split\":\"{o.Text("split", "auto")}\",\"keepPits\":\"{o.Text("keep-pits", "no")}\"";
        for (var r = 0; r < o.Whole("repeat", 1); r++)
        {
            play?.TakeFrames();
            var copied = play?.Copied ?? 0;
            var ms = bake.Run();
            var rate = ((play?.Copied ?? 0) - copied) / ms / 1e6;
            var beside = play?.TakeFrames() ?? [];
            var stages = string.Join(',', bake.Times.Select(t => $"\"{t.Name}\":[{t.Total:F3},{t.First:F3},{t.Last:F3}]"));
            Console.WriteLine($"{name},\"run\":{r},\"ms\":{ms:F2},\"copyGBs\":{rate:F1},\"land\":{bake.Finest.Drainage.Land.Length},\"largest\":{bake.Finest.Drainage.LargestGroup},\"frames\":{Percentiles(beside)},\"framesAlone\":{Percentiles(alone)},\"stages\":{{{stages}}}}}");
        }

        Console.WriteLine($"{name},\"hashes\":{{{string.Join(',', bake.Hashes().Select(h => $"\"{h.Stage}\":\"{h.Hash}\""))}}}}}");
        return 0;
    }

    internal static string Percentiles(double[] values)
    {
        if (values.Length == 0)
        {
            return "null";
        }

        Array.Sort(values);
        double P(double q) => values[(int)Math.Min(values.Length - 1, q * values.Length)];
        return $"[{P(0.5):F2},{P(0.95):F2},{P(0.99):F2},{values[^1]:F2}]";
    }

    public static int Settle(Options o)
    {
        var plan = o.Plan("256:200");
        var n = plan.Levels[^1].N;
        var last = plan.Levels[^1].Steps;
        using var team = new Team(Math.Min(8, Environment.ProcessorCount), ThreadPriority.BelowNormal);
        int[] moments = [1, 5, 10, 15, 20, 25, 35, 50, 75, 100, 150, 200, 300, 400];
        var kept = new Dictionary<int, (int[] Receiver, int[] Mouth, long[] Upstream, bool[] Lake, double[] Height, int Pits)>();
        int[] previous = [];
        var changed = new Dictionary<int, double>();
        var bake = new Bake(o.Body, plan, team)
        {
            AfterStep = (level, step) =>
            {
                if (level.Grid.N != n)
                {
                    return;
                }

                var d = level.Drainage;
                if (previous.Length > 0)
                {
                    var land = d.Land.Count(c => d.Filled[c] == d.Height[c] || d.Water[c] == d.Height[c]);
                    changed[step] = (double)d.Land.Count(c => d.Water[c] == d.Height[c] && previous[c] != d.Receiver[c]) / Math.Max(1, land);
                }

                previous = (int[])d.Receiver.Clone();
                if (moments.Contains(step) || step == last)
                {
                    kept[step] = (previous, Mouths(d), (long[])d.Upstream.Clone(), Array.ConvertAll(Enumerable.Range(0, d.Sea.Length).ToArray(), c => d.Water[c] > d.Height[c]), (double[])d.Height.Clone(), d.Pits);
                }
            },
        };
        bake.Run();
        var end = kept[last];
        var drainage = bake.Finest.Drainage;
        var flow = bake.FlowPerUnit;
        double top;
        foreach (var (step, k) in kept.OrderBy(k => k.Key))
        {
            top = double.NegativeInfinity;
            double cells = 0, cellsOff = 0, water = 0, waterOff = 0, big = 0, bigOff = 0, move = 0;
            foreach (var c in drainage.Land)
            {
                water += bake.Finest.Runoff[c];
                waterOff += k.Mouth[c] != end.Mouth[c] ? bake.Finest.Runoff[c] : 0;
                move += Math.Abs(k.Height[c] - end.Height[c]);
                top = Math.Max(top, k.Height[c]);
                if (k.Lake[c] || end.Lake[c])
                {
                    continue;
                }

                cells++;
                cellsOff += k.Receiver[c] != end.Receiver[c] ? 1 : 0;
                if (7.2 * Math.Sqrt(end.Upstream[c] * flow) >= 100)
                {
                    big++;
                    bigOff += k.Receiver[c] != end.Receiver[c] ? 1 : 0;
                }
            }

            Console.WriteLine($"{{\"seed\":{o.Body.Seed},\"ocean\":{o.Body.OceanShare},\"levels\":\"{o.Text("levels", "256:200")}\",\"years\":{plan.StepYears},\"hardness\":{plan.Hardness},\"step\":{step},\"sinceLast\":{changed.GetValueOrDefault(step, 1):F5},\"receiverOff\":{cellsOff / cells:F4},\"bigRiverOff\":{bigOff / Math.Max(1, big):F4},\"mouthOffByWater\":{waterOff / water:F4},\"meanMove\":{move / drainage.Land.Length:F1},\"top\":{top:F0},\"pits\":{k.Pits},\"lakes\":{drainage.Land.Count(c => k.Lake[c]) / (double)drainage.Land.Length:F4}}}");
        }

        return 0;
    }

    public static int Compare(Options o)
    {
        using var team = new Team(8, ThreadPriority.BelowNormal);
        var plan = o.Plan("256:200");
        var a = new Bake(o.Body, plan, team);
        var b = new Bake(o.Body, plan with { Levels = Array.ConvertAll(o.Text("other", "64:50,256:200").Split(','), l => (int.Parse(l.Split(':')[0], CultureInfo.InvariantCulture), int.Parse(l.Split(':')[1], CultureInfo.InvariantCulture))) }, team);
        a.Run();
        b.Run();
        Drainage da = a.Finest.Drainage, db = b.Finest.Drainage;
        int[] ma = Mouths(da), mb = Mouths(db);
        double water = 0, waterOff = 0, big = 0, bigOff = 0, move = 0;
        foreach (var c in da.Land)
        {
            water += a.Finest.Runoff[c];
            waterOff += ma[c] != mb[c] ? a.Finest.Runoff[c] : 0;
            move += Math.Abs(da.Height[c] - db.Height[c]);
            if (7.2 * Math.Sqrt(da.Upstream[c] * a.FlowPerUnit) >= 100)
            {
                big++;
                bigOff += da.Receiver[c] != db.Receiver[c] ? 1 : 0;
            }
        }

        Console.WriteLine($"{{\"seed\":{o.Body.Seed},\"ocean\":{o.Body.OceanShare},\"levels\":\"{o.Text("levels", "256:200")}\",\"other\":\"{o.Text("other", "64:50,256:200")}\",\"mouthOffByWater\":{waterOff / water:F4},\"bigRiverOff\":{bigOff / Math.Max(1, big):F4},\"meanMove\":{move / da.Land.Length:F1}}}");
        return 0;
    }

    private static int[] Mouths(Drainage d)
    {
        var mouth = new int[d.Sea.Length];
        Array.Fill(mouth, -1);
        foreach (var c in d.Land)
        {
            var at = c;
            while (mouth[at] < 0 && !d.Sea[d.Receiver[at]])
            {
                at = d.Receiver[at];
            }

            var found = mouth[at] < 0 ? at : mouth[at];
            for (at = c; mouth[at] < 0; at = d.Receiver[at])
            {
                mouth[at] = found;
                if (at == found)
                {
                    break;
                }
            }
        }

        return mouth;
    }

    public static int Sweeps(Options o)
    {
        using var team = new Team(8, ThreadPriority.BelowNormal);
        var n = o.Whole("n", 256);
        var grid = new Grid(n, team);
        var height = new double[grid.Cells];
        new Plates(o.Body, n).Run(grid, team, height, new double[grid.Cells]);
        var sea = SeaLevel.Find(grid, height, o.Body.OceanShare);
        var heat = new EnergyBalance();
        var datum = double.IsNegativeInfinity(sea) ? height.Min() - 1 : sea;
        heat.Run(grid, height, datum);

        // As in a Bake: 256² starts from what 64² settled at.
        (Grid, Moisture)? coarse = null;
        double? wind = o.Text("wind", "") is { Length: > 0 } w ? double.Parse(w, CultureInfo.InvariantCulture) : null;
        if (o.Text("from", "64") == "64" && n == 256)
        {
            var small = new Bake(o.Body, o.Plan("64:0") with { Wind = wind }, team);
            small.Run();
            coarse = (small.Finest.Grid, small.Finest.Moisture!);
        }

        double[]? settled = null;
        long[]? runoff = null;
        foreach (var sweeps in new[] { 400, 4, 8, 12, 16, 24, 32, 48, 64 })
        {
            var m = new Moisture(grid) { UniformWind = wind };
            var begin = Stopwatch.GetTimestamp();
            m.Run(team, height, datum, heat, o.Body.Radius, sweeps, true, coarse);
            settled ??= m.Rain;
            runoff ??= m.Runoff;
            double off = 0, all = 0, worst = 0, wet = 0, wetOff = 0, seam = 0, seamSettled = 0, landRain = 0, land = 0;
            for (var c = 0; c < grid.Cells; c++)
            {
                off += Math.Abs(m.Rain[c] - settled[c]) * grid.Area[c];
                all += settled[c] * grid.Area[c];
                worst = Math.Max(worst, Math.Abs(m.Rain[c] - settled[c]));
                wet += runoff[c];
                wetOff += Math.Abs(m.Runoff[c] - runoff[c]);
                if (height[c] > sea)
                {
                    landRain += m.Rain[c] * grid.Area[c];
                    land += grid.Area[c];
                }

                // Steps across tile edges, here and when settled.
                if (grid.Column(c) % (n / 4) == (n / 4) - 1)
                {
                    var beside = grid.Neighbour[(c * Grid.Slots) + Grid.East];
                    seam += Math.Abs(m.Rain[c] - m.Rain[beside]);
                    seamSettled += Math.Abs(settled[c] - settled[beside]);
                }
            }

            Console.WriteLine($"{{\"seed\":{o.Body.Seed},\"ocean\":{o.Body.OceanShare},\"n\":{n},\"sweeps\":{sweeps},\"imbalance\":{m.Imbalance:F6},\"rainOff\":{off / all:F6},\"worstMm\":{worst:F2},\"runoffOff\":{wetOff / Math.Max(1, wet):F6},\"seamRatio\":{seam / seamSettled:F4},\"meanRainMm\":{all / Grid.UnitsPerSphere:F0},\"landRainMm\":{landRain / Math.Max(1, land):F0},\"landRunoffMm\":{runoff.Sum(r => (double)r) / 1024 / Math.Max(1, land):F0},\"ms\":{Stopwatch.GetElapsedTime(begin).TotalMilliseconds:F0}}}");
        }

        return 0;
    }

    public static int Rivers(Options o)
    {
        using var team = new Team(8, ThreadPriority.BelowNormal);
        var plan = o.Plan("256:50");
        var bake = new Bake(o.Body, plan, team);
        bake.Run();
        var d = bake.Finest.Drainage;
        var widths = Array.ConvertAll(d.Land, c => 7.2 * Math.Sqrt(d.Upstream[c] * bake.FlowPerUnit));
        Console.WriteLine($"{{\"seed\":{o.Body.Seed},\"ocean\":{o.Body.OceanShare},\"levels\":\"{o.Text("levels", "256:50")}\",\"land\":{d.Land.Length},\"over10\":{widths.Count(w => w >= 10)},\"over30\":{widths.Count(w => w >= 30)},\"over100\":{widths.Count(w => w >= 100)},\"over1000\":{widths.Count(w => w >= 1000)},\"widest\":{widths.DefaultIfEmpty(0).Max():F0}}}");
        return 0;
    }
}
