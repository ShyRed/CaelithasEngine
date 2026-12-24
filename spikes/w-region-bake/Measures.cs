using System.Diagnostics;
using System.Globalization;
using Brutal.Numerics;

namespace WBakeCost;

/// <summary>Runs R3 and R4: what an edge does to the ground, against the same place in regions whose edges lie
/// elsewhere.</summary>
internal static class Measures
{
    private const double SunSine = 0.4694715627858908; // 28° high, as at the sample's stops
    private const double SunCosine = 0.882947592858927;

    /// <summary>Several regions as one map.</summary>
    internal sealed class Ground
    {
        private readonly Dictionary<int, (RegionResult Region, int At)> _where = [];
        private readonly Lattice _fine;
        private readonly double _radius;

        public Ground(RegionResult[] results, Lattice fine, double radius)
        {
            _fine = fine;
            _radius = radius;
            Results = results;
            foreach (var r in results)
            {
                for (var c = 0; c < r.Cells.Length; c++)
                {
                    _where[r.Cells[c]] = (r, c);
                }
            }
        }

        public RegionResult[] Results { get; }

        public int Beyond(int cell, int slot) => _fine.Neighbour(cell, slot);

        public bool Find(int cell, out RegionResult region, out int at)
        {
            var found = _where.TryGetValue(cell, out var w);
            (region, at) = w;
            return found;
        }

        /// <summary>Brightness under a sun in the east and one in the north, and slope as a tangent.</summary>
        public bool Shade(int cell, out double east, out double north, out double slope)
        {
            east = north = slope = 0;
            Span<double3> p = stackalloc double3[4];
            p.Clear();
            for (var k = 0; k < 4; k++)
            {
                var n = _fine.Neighbour(cell, k);
                if (!Find(n, out var r, out var at))
                {
                    return false;
                }

                p[k] = _fine.Direction(n) * (1 + (r.Height[at] / _radius));
            }

            var up = _fine.Direction(cell);
            var normal = Grid.Cross(p[0] - p[1], p[2] - p[3]);
            normal *= (Grid.Dot(normal, up) < 0 ? -1 : 1) / Math.Sqrt(Grid.Dot(normal, normal));
            var toEast = new double3(-up.Y, up.X, 0);
            var length = Math.Sqrt(Grid.Dot(toEast, toEast));
            toEast = length > 0 ? toEast * (1 / length) : new double3(1, 0, 0);
            var toNorth = Grid.Cross(up, toEast);
            var upright = Grid.Dot(normal, up);
            east = Math.Max(0, (upright * SunSine) + (Grid.Dot(normal, toEast) * SunCosine));
            north = Math.Max(0, (upright * SunSine) + (Grid.Dot(normal, toNorth) * SunCosine));
            slope = Math.Sqrt(Math.Max(0, 1 - (upright * upright))) / Math.Max(1e-9, upright);
            return true;
        }
    }

    /// <summary>Sums over some cells.</summary>
    private struct Sums
    {
        public int Cells, Along;
        public double East, North, Squares, Slope, Height;

        /// <summary>How far brightness strays from its mean: what an eye takes for rough or smooth.</summary>
        public readonly double Contrast => Math.Sqrt(Math.Max(0, (Squares / Cells) - (((East * East) + (North * North)) / ((double)Cells * Cells))));

        public void Add(double east, double north, double slope, double height, bool along)
        {
            Cells++;
            East += east;
            North += north;
            Squares += (east * east) + (north * north);
            Slope += slope;
            Height += height;
            Along += along ? 1 : 0;
        }
    }

    private sealed record EdgeRow(string Place, int A, int B, int Cells, double Bright, double Contrast, double Slope, double Height, double Along, bool Far);

    /// <summary>What is gathered over all places of one shape and way.</summary>
    private sealed class Report
    {
        public List<EdgeRow> Edges { get; } = [];

        public List<double> Difference { get; } = [];

        /// <summary>Rain that runs off, in mm a year, and how far the ground moved.</summary>
        public List<(double Rain, double Off)> ByRain { get; } = [];

        public List<double> Dips { get; } = [];

        public List<double> LakeDepths { get; } = [];

        public List<double> Flows { get; } = [];

        /// <summary>Each crossing's width in metres, beside its flow.</summary>
        public List<(double Width, double Flow)> Crossings { get; } = [];

        public List<(double Off, string What)> Highest { get; } = [];

        public List<double> Valleys { get; } = [];

        public List<double> Apart { get; } = [];

        /// <summary>Each edge's worst four rows in a row: how much rougher or smoother than without an edge, in percent,
        /// near the edge and far inside.</summary>
        public List<(double Off, string What)> Rows { get; } = [];

        public List<double> RowsFar { get; } = [];

        /// <summary>Each edge's step: how much the ground's change from one side to the other differs from the same two
        /// cells without an edge, against how much ground changes there anyway, in percent. The same between two rows far
        /// inside.</summary>
        public List<(double Off, string What)> Steps { get; } = [];

        public List<double> StepsFar { get; } = [];

        public List<double> Hollows { get; } = [];

        public int BlendCells { get; set; }

        public int Valleyed { get; set; }

        public int Alone { get; set; }

        public int BandCells { get; set; }

        public int RiverSides { get; set; }

        public int LowSides { get; set; }

        public int Stranded { get; set; }

        public List<double> Seconds { get; } = [];
    }

    public static int Run(Options o)
    {
        using var team = new Team(o.Whole("threads", 8), ThreadPriority.BelowNormal);
        var map = EdgeChecks.Coarse(o, team);
        var ratio = o.Whole("ratio", 4);
        var fine = new Lattice(map.Lattice.N * ratio);
        var most = map.Cells / 384;
        var shifted = Regions.Squares(map, shifted: true);
        Console.WriteLine($"# seed {o.Body.Seed}, sea {o.Body.OceanShare}, {ratio} fine cells a coarse one, peak {map.Highest:F0} m, lakes {o.Text("lakes", "no")}");
        foreach (var way in o.Text("ways", "B8,A16").Split(','))
        {
            // B8: erosion fades over 8 rows. A16: the result fades over 16 rows, solved with a margin of coarse cells.
            // C8: solves of neighbours are mixed over 8 rows on both sides.
            var plan = Blended.PlanOf(o, way);
            foreach (var shape in o.Text("shapes", "squares,watersheds").Split(','))
            {
                var regions = shape == "squares" ? Regions.Squares(map) : Regions.Watersheds(map, most, most / 4);
                RunShape(o, map, fine, regions, shifted, plan, way, team);
            }
        }

        return 0;
    }

    /// <summary>Whether the ground inside regions is still as rough as it should be: with the two calming rules, without
    /// them, and in W0a's fine map of the whole body.</summary>
    public static int Quality(Options o)
    {
        using var team = new Team(8, ThreadPriority.BelowNormal);
        var calm = EdgeChecks.Coarse(o, team);
        var hardness = o.Number("hardness", 3);
        var bake = new Bake(o.Body, o.Plan("64:50,256:100,1024:100") with { Hardness = hardness }, team);
        bake.Run();
        var whole = bake.Finest.Drainage;
        var coarse = new Bake(o.Body, o.Plan("64:50,256:100") with { Hardness = hardness }, team);
        coarse.Run();
        var rough = new CoarseMap(o.Body, coarse, calmDetail: false);
        var fine = new Lattice(calm.Lattice.N * 4);
        var regions = Regions.Squares(calm);
        Console.WriteLine($"# seed {o.Body.Seed}, sea {o.Body.OceanShare}, inside squares, 28 rows and more from an edge; relief is the span of heights within 2 cells");
        foreach (var (name, place) in OrderChecks.Places(calm, regions).Take(5))
        {
            var nine = OrderChecks.Nine(calm, regions, place);
            var plan = new RegionPlan(100, 4, 0, 100) { CoarseSlopes = true };
            var a = Solve(calm, regions, fine, nine, plan, team, []);
            var b = Solve(rough, regions, fine, nine, plan with { CoarseSlopes = false }, team, []);
            var c = Array.ConvertAll(a, r => r with { Height = Array.ConvertAll(r.Cells, k => whole.Height[k]) });
            var slopesOnly = Solve(rough, regions, fine, nine, plan, team, []);
            var detailOnly = Solve(calm, regions, fine, nine, plan with { CoarseSlopes = false }, team, []);
            Ground[] maps = [.. new[] { a, b, c, slopesOnly, detailOnly }.Select(m => new Ground(m, fine, calm.Body.Radius))];
            var sums = new Sums[maps.Length];
            var relief = new double[maps.Length];
            var counted = 0;
            foreach (var r in a)
            {
                for (var k = 0; k < r.Cells.Length; k++)
                {
                    if (r.Row[k] <= 28 || r.Outlet[k] || whole.Sea[r.Cells[k]])
                    {
                        continue;
                    }

                    counted++;
                    for (var m = 0; m < maps.Length; m++)
                    {
                        maps[m].Shade(r.Cells[k], out var east, out var north, out var slope);
                        maps[m].Find(r.Cells[k], out var there, out var at);
                        sums[m].Add(east, north, slope, there.Height[at] - (m == 2 ? whole.SeaLevel : calm.SeaLevel), false);
                        relief[m] += Span(maps[m], r.Cells[k]);
                    }
                }
            }

            string Row(int m) => $"slope {100 * sums[m].Slope / counted:F2}%, relief {relief[m] / counted:F0} m, contrast {100 * sums[m].Contrast:F2}%, height {sums[m].Height / counted:F0} m";
            Console.WriteLine($"  {name} ({counted} cells)\n    both rules on:  {Row(0)}\n    both rules off: {Row(1)}\n    coarse slopes only: {Row(3)}\n    calm detail only: {Row(4)}\n    whole fine map: {Row(2)}");
        }

        return 0;

        static double Span(Ground map, int cell)
        {
            double low = double.PositiveInfinity, high = double.NegativeInfinity;
            for (var a = 0; a < Grid.Slots; a++)
            {
                for (var b = 0; b < Grid.Slots; b++)
                {
                    var n = map.Beyond(cell, a);
                    n = n < 0 ? n : map.Beyond(n, b);
                    if (map.Find(n, out var r, out var at))
                    {
                        low = Math.Min(low, r.Height[at]);
                        high = Math.Max(high, r.Height[at]);
                    }
                }
            }

            return high - low;
        }
    }

    private static void RunShape(Options o, CoarseMap map, Lattice fine, Regions regions, Regions shifted, RegionPlan plan, string way, Team team)
    {
        var ground = new BaseGround(map, fine);
        var report = new Report();
        foreach (var (name, place) in o.Whole("region", -1) is >= 0 and var asked ? [("asked", regions.Cells[asked][0])] : OrderChecks.Places(map, regions).Take(o.Whole("places", 5)))
        {
            var nine = OrderChecks.Nine(map, regions, place);
            var others = nine.SelectMany(r => regions.Cells[r]).Select(c => shifted.Of[c]).Distinct().Order().ToArray();
            SortedDictionary<int, RegionResult>? solves = null;
            RegionResult[] results;
            if (plan.Blend > 0)
            {
                (results, solves) = Blended.Solve(map, regions, fine, nine, plan, team, report.Seconds);
            }
            else
            {
                results = Solve(map, regions, fine, nine, plan, team, report.Seconds);
            }

            var real = new Ground(results, fine, map.Body.Radius);
            var control = new Ground(Solve(map, shifted, fine, others, plan, team, []), fine, map.Body.Radius);
            Compare(name, regions, fine, ground, real, control, report);
            foreach (var r in real.Results)
            {
                Look(map, regions, fine, ground, r, plan, report, land: true, flows: solves is null);
                if (solves is not null)
                {
                    Look(map, regions, fine, ground, solves[r.Region], plan, report, land: false, flows: true);
                }
            }

            CompareRows(regions, fine, ground, real, control, plan, report);
            if (solves is not null)
            {
                LookAtBlend(map, regions, fine, real, solves, plan, report);
            }

            LookAtValleys(real, report, ground.Ratio);
            if (plan.Limit > 1e8)
            {
                LookApart(map, fine, real, o.Number("limit", 100), report);
            }
        }

        Print(regions.Shape, way, plan, report);
    }

    private static void Print(string shape, string way, RegionPlan plan, Report report)
    {
        Console.WriteLine($"== {shape} {way}, {plan.Steps} steps, rivers from {plan.Limit:G} m, {(plan.CoarseSlopes ? "coarse" : "fine")} slopes: {report.Seconds.Count} regions, {report.Seconds.Average():F2} s each beside 7 others, slowest {report.Seconds.Max():F2} s; {report.Stranded} pieces without a way out");
        foreach (var far in new[] { false, true })
        {
            var some = report.Edges.Where(r => r.Far == far).ToList();
            Console.WriteLine($"  {(far ? "far inside, where chance alone acts" : "at the edge")}, {some.Count} edges:");
            Console.WriteLine($"    brightness {Judge(some.Select(r => r.Bright), 2.5, "%")}");
            Console.WriteLine($"    contrast   {Judge(some.Select(r => r.Contrast), 15, "%")}");
            Console.WriteLine($"    slope      {Judge(some.Select(r => r.Slope), 15, "%")}");
            Console.WriteLine($"    height     {Judge(some.Select(r => r.Height), 100, " m")}");
            Console.WriteLine($"    along edge {Judge(some.Select(r => r.Along), 10, " pp")}");
        }

        Console.WriteLine($"  roughness, the worst four rows at an edge: {Judge(report.Rows.Select(r => r.Off), 15, "%")}");
        Console.WriteLine($"    far inside, as many rows, where chance alone acts: {Judge(report.RowsFar, 15, "%")}");
        Console.WriteLine($"  step across an edge: {Judge(report.Steps.Select(r => r.Off), 15, "%")}");
        Console.WriteLine($"    between rows far inside, where chance alone acts: {Judge(report.StepsFar, 15, "%")}");
        foreach (var (_, what) in report.Steps.OrderByDescending(r => r.Off).Take(report.Rows.Count > 24 ? 3 : 24))
        {
            Console.WriteLine($"    largest step: {what}");
        }

        foreach (var (_, what) in report.Rows.OrderByDescending(r => Math.Abs(r.Off)).Take(report.Rows.Count > 24 ? 4 : 24))
        {
            Console.WriteLine($"    worst: {what}");
        }

        if (plan.Blend > 0)
        {
            var hollow = report.Hollows.Where(h => h > 1).ToList();
            Console.WriteLine($"  hollows where solves mix: {hollow.Count} of {report.BlendCells} cells over 1 m ({(double)hollow.Count / Math.Max(1, report.BlendCells):P2}), m deep: {Spread(hollow)}");
            Console.WriteLine($"  valleys with a river from 30 m where solves mix: {report.Alone} of {report.Valleyed} cells have no such valley within a cell in the other solve ({(double)report.Alone / Math.Max(1, report.Valleyed):P1})");
        }

        Console.WriteLine($"  fine against coarse ground, m: {Spread(report.Difference)}; over 1400 m: {report.Difference.Count(d => d > 1400)}");
        foreach (var (low, high) in new[] { (0.0, 2.5), (2.5, 20), (20, 100), (100, 1e9) })
        {
            var some = report.ByRain.Where(b => b.Rain >= low && b.Rain < high).ToList();
            Console.WriteLine($"    where {low} to {high} mm run off: {(double)some.Count / report.ByRain.Count:P1} of land, {some.Count(b => b.Off > 1400)} cells over 1400 m, {some.Count(b => b.Off > 500)} over 500 m, most {some.Select(b => b.Off).DefaultIfEmpty(0).Max():F0} m");
        }
        Console.WriteLine($"  dry dips in the two outer rows, m: {Spread(report.Dips)}");
        Console.WriteLine($"  lakes in the band: {report.LakeDepths.Count} of {report.BandCells} cells, m deep: {Spread(report.LakeDepths)}");
        Console.WriteLine($"  flow at crossings from 30 m wide, fine over coarse: {Spread(report.Flows)}; within 0.8 to 1.25: {Share(report.Flows, f => f is >= 0.8 and <= 1.25):P1}");
        foreach (var (low, high) in new[] { (30, 60), (60, 100), (100, 300), (300, 100_000) })
        {
            var some = report.Crossings.Where(c => c.Width >= low && c.Width < high).Select(c => c.Flow).ToList();
            Console.WriteLine($"    rivers of {low} to {high} m: {Spread(some)}; within: {Share(some, f => f is >= 0.8 and <= 1.25):P0}");
        }

        foreach (var (_, what) in report.Highest.OrderByDescending(h => h.Off).Take(5))
        {
            Console.WriteLine($"    far off coarse ground: {what}");
        }

        Console.WriteLine($"  valley depth at an edge over further in: {Spread(report.Valleys)}; at least half: {Share(report.Valleys, v => v >= 0.5):P1}");
        Console.WriteLine($"  ground beside a river below its level: {report.LowSides} of {report.RiverSides} ({(double)report.LowSides / Math.Max(1, report.RiverSides):P2})");
        if (report.Apart.Count > 0)
        {
            Console.WriteLine($"  free rivers from the coarse course, km: {Spread(report.Apart)}");
        }

        foreach (var r in report.Edges.Where(r => !r.Far).OrderByDescending(r => Math.Abs(r.Contrast)).Take(3))
        {
            Console.WriteLine($"    worst: {r.Place}, regions {r.A} and {r.B}, {r.Cells} cells: contrast {r.Contrast:+0.0;-0.0}%, slope {r.Slope:+0.0;-0.0}%, height {r.Height:+0;-0} m, along {r.Along:+0.0;-0.0} pp");
        }
    }

    // The rule fixed before the first run: the typical edge keeps the limit, and nine in ten keep twice the limit.
    private static string Judge(IEnumerable<double> signed, double limit, string unit)
    {
        var values = signed.Order().ToList();
        if (values.Count == 0)
        {
            return "none";
        }

        var size = values.Select(Math.Abs).Order().ToList();
        var half = size[size.Count / 2];
        var most = size[(int)Math.Min(size.Count - 1, 0.9 * size.Count)];
        return $"{(half <= limit && most <= 2 * limit ? "pass" : "FAIL")}: half under {half:F1}{unit}, 90% under {most:F1}{unit}; signed middle {values[values.Count / 2]:+0.0;-0.0}{unit}";
    }

    private static double Share(List<double> values, Func<double, bool> good) => values.Count == 0 ? 0 : (double)values.Count(good) / values.Count;

    private static string Spread(List<double> values)
    {
        if (values.Count == 0)
        {
            return "none";
        }

        values.Sort();
        double P(double q) => values[(int)Math.Min(values.Count - 1, q * values.Count)];
        return $"5% {P(0.05):F2}, median {P(0.5):F2}, 95% {P(0.95):F2}, most {values[^1]:F2} (of {values.Count})";
    }

    internal static RegionResult[] Solve(CoarseMap map, Regions regions, Lattice fine, int[] which, RegionPlan plan, Team team, List<double> seconds)
    {
        if (plan.Blend > 0)
        {
            return Blended.Solve(map, regions, fine, which, plan, team, seconds).Finished;
        }

        var results = new RegionResult[which.Length];
        var times = new double[which.Length];
        team.For(which.Length, 1, (from, to) =>
        {
            using var one = new Team(1, ThreadPriority.BelowNormal);
            for (var k = from; k < to; k++)
            {
                var begin = Stopwatch.GetTimestamp();
                results[k] = RegionBake.Run(map, regions, fine, which[k], plan, one);
                times[k] = Stopwatch.GetElapsedTime(begin).TotalSeconds;
            }
        });
        seconds.AddRange(times);
        return results;
    }

    /// <summary>Whether way C and its control are independent: which solves each uses, and how their heights differ.
    /// </summary>
    public static int HowApart(Options o)
    {
        using var team = new Team(8, ThreadPriority.BelowNormal);
        var map = EdgeChecks.Coarse(o, team);
        var fine = new Lattice(map.Lattice.N * 4);
        var ground = new BaseGround(map, fine);
        var regions = Regions.Squares(map);
        var shifted = Regions.Squares(map, shifted: true);
        var pair = Array.ConvertAll(o.Text("edge", "3,4").Split(','), int.Parse);
        var plan = Blended.PlanOf(o, o.Text("way", "C16"));
        var (real, solves) = Blended.Solve(map, regions, fine, pair, plan, team, []);
        int[] around = [.. pair.SelectMany(r => regions.Cells[r]).Select(c => shifted.Of[c]).Distinct().Order()];
        var (control, others) = Blended.Solve(map, shifted, fine, around, plan, team, []);
        Console.WriteLine($"# seed {o.Body.Seed}, edge of squares {pair[0]} and {pair[1]}, {o.Text("way", "C16")}");
        Console.WriteLine($"  C uses solves {string.Join(" ", solves.Keys)} of the squares; the control {string.Join(" ", others.Keys)} of the shifted squares");
        Console.WriteLine($"  equal sets of cells among them: {solves.Values.Sum(a => others.Values.Count(b => a.Cells.AsSpan().SequenceEqual(b.Cells)))}; shared result objects: {solves.Values.Sum(a => others.Values.Count(b => ReferenceEquals(a, b)))}");
        var map2 = new Ground(control, fine, map.Body.Radius);
        var blend = new Blend(map, regions, fine, plan);
        var shiftedBlend = new Blend(map, shifted, fine, plan);
        for (var k = 0; k < 2; k++)
        {
            var beside = Beside(regions, fine, ground, real[k]);
            foreach (var (from, to) in new[] { (1, 4), (5, 16), (17, 40) })
            {
                var apart = new List<double>();
                var solvesApart = new List<double>();
                var used = new SortedSet<int>();
                int same = 0, dry = 0, solvesSame = 0;
                for (var c = 0; c < beside.Length; c++)
                {
                    if (real[k].Row[c] < from || real[k].Row[c] > to || beside[c] != pair[1 - k] || real[k].Outlet[c] || !map2.Find(real[k].Cells[c], out var there, out var at) || there.Row[at] <= plan.Blend)
                    {
                        continue;
                    }

                    dry++;
                    used.Add(there.Region);
                    apart.Add(Math.Abs(real[k].Height[c] - there.Height[at]));
                    same += real[k].Height[c] == there.Height[at] ? 1 : 0;
                    var (a, b) = (solves[pair[0]], solves[pair[1]]);
                    int inA = Array.BinarySearch(a.Cells, real[k].Cells[c]), inB = Array.BinarySearch(b.Cells, real[k].Cells[c]);
                    if (inA >= 0 && inB >= 0)
                    {
                        solvesApart.Add(Math.Abs(a.Height[inA] - b.Height[inB]));
                        solvesSame += a.Height[inA] == b.Height[inB] ? 1 : 0;
                    }
                }

                Console.WriteLine($"  square {pair[k]}, rows {from} to {to}, control from shifted {string.Join(" ", used)}: {dry} dry cells, {same} equal to the bit; apart, m: {Spread(apart)}");
                Console.WriteLine($"    C's own two solves there: {solvesSame} of {solvesApart.Count} equal to the bit; apart, m: {Spread(solvesApart)}");
            }
        }

        return 0;
    }

    /// <summary>What makes one edge rough: its ground taken apart, row by row.</summary>
    public static int Why(Options o)
    {
        using var team = new Team(8, ThreadPriority.BelowNormal);
        var map = EdgeChecks.Coarse(o, team);
        var fine = new Lattice(map.Lattice.N * 4);
        var ground = new BaseGround(map, fine);
        var regions = Regions.Squares(map);
        var shifted = Regions.Squares(map, shifted: true);
        var pair = Array.ConvertAll(o.Text("edge", "14,15").Split(','), int.Parse);
        var plan = new RegionPlan(100, 4, 0, 100) { CoarseSlopes = true };
        var real = Solve(map, regions, fine, pair, plan, team, []);
        var control = Solve(map, shifted, fine, [.. pair.SelectMany(r => regions.Cells[r]).Select(c => shifted.Of[c]).Distinct().Order()], plan, team, []);
        var parts = real.Select(r => r.Cells.Select(ground.Parts).ToArray()).ToArray();
        RegionResult[] With(Func<int, int, double> height) => [.. real.Select((r, k) => r with { Height = [.. Enumerable.Range(0, r.Cells.Length).Select(c => height(k, c))] })];
        var maps = new (string Name, Ground Map)[]
        {
            ("coarse ground, smoothed", new Ground(With((k, c) => parts[k][c].Coarse), fine, map.Body.Radius)),
            ("and fine detail", new Ground(With((k, c) => ground.At(real[k].Cells[c]).Height), fine, map.Body.Radius)),
            ("and rivers with banks", new Ground(With((k, c) => real[k].Base[c]), fine, map.Body.Radius)),
            ("eroded", new Ground(real, fine, map.Body.Radius)),
            ("eroded, no edge here", new Ground(control, fine, map.Body.Radius)),
        };
        Console.WriteLine($"# seed {o.Body.Seed}, sea {o.Body.OceanShare}, squares {pair[0]} and {pair[1]}: contrast and slope in %, dry cells within eight rows of their edge");
        foreach (var (from, to) in new[] { (1, 2), (3, 4), (5, 8) })
        {
            var sums = new Sums[maps.Length];
            int banks = 0, cells = 0;
            double uplift = 0;
            for (var k = 0; k < 2; k++)
            {
                var beside = Beside(regions, fine, ground, real[k]);
                for (var c = 0; c < beside.Length; c++)
                {
                    if (real[k].Row[c] < from || real[k].Row[c] > to || beside[c] != pair[1 - k] || real[k].Outlet[c] || !maps[^1].Map.Find(real[k].Cells[c], out var other, out var at) || other.Row[at] <= 24 || other.Outlet[at])
                    {
                        continue;
                    }

                    cells++;
                    uplift += ground.At(real[k].Cells[c]).Uplift;
                    banks += real[k].Base[c] > ground.At(real[k].Cells[c]).Height ? 1 : 0;
                    for (var m = 0; m < maps.Length; m++)
                    {
                        if (maps[m].Map.Shade(real[k].Cells[c], out var east, out var north, out var slope))
                        {
                            maps[m].Map.Find(real[k].Cells[c], out var there, out var place);
                            sums[m].Add(east, north, slope, there.Height[place] - map.SeaLevel, false);
                        }
                    }
                }
            }

            Console.WriteLine($"  rows {from} to {to}: {cells} cells, {100.0 * banks / Math.Max(1, cells):F0}% raised as banks, uplift {uplift / Math.Max(1, cells):E1} m a year");
            for (var m = 0; m < maps.Length; m++)
            {
                Console.WriteLine($"    {maps[m].Name,-26} contrast {100 * sums[m].Contrast:F3}, slope {100 * sums[m].Slope / Math.Max(1, sums[m].Cells):F3}, height {sums[m].Height / Math.Max(1, sums[m].Cells):F0} m");
            }
        }

        return 0;
    }

    // Every edge between two of the regions: the same cells once with the edge, once without.
    private static void Compare(string place, Regions regions, Lattice fine, BaseGround ground, Ground real, Ground control, Report report)
    {
        var ratio = ground.Ratio;
        var near = new SortedDictionary<(int, int, bool), (Sums Real, Sums Control)>();
        foreach (var region in real.Results)
        {
            var beside = Beside(regions, fine, ground, region);
            for (var c = 0; c < region.Cells.Length; c++)
            {
                var row = region.Row[c];
                var far = row > 7 * ratio && row <= 9 * ratio;
                if ((row > 2 * ratio && !far) || region.Outlet[c] || beside[c] < 0)
                {
                    continue;
                }

                // The control's own edges cross this place too; stay clear of them.
                var cell = region.Cells[c];
                if (!control.Find(cell, out var other, out var at) || other.Row[at] <= 6 * ratio || other.Outlet[at]
                    || !real.Shade(cell, out var east, out var north, out var slope) || !control.Shade(cell, out var east2, out var north2, out var slope2))
                {
                    continue;
                }

                var key = (Math.Min(region.Region, beside[c]), Math.Max(region.Region, beside[c]), far);
                near.TryGetValue(key, out var sums);
                sums.Real.Add(east, north, slope, region.Height[c], RowOf(region.Receiver[c]) == row);
                sums.Control.Add(east2, north2, slope2, other.Height[at], RowOf(other.Receiver[at]) == row);
                near[key] = sums;
            }
        }

        foreach (var ((a, b, far), (r, k)) in near)
        {
            // Edges with a region outside the nine have only one side here.
            if (r.Cells < 10 * ratio || !real.Results.Any(x => x.Region == a) || !real.Results.Any(x => x.Region == b))
            {
                continue;
            }

            double e = 100 * ((r.East / k.East) - 1), n = 100 * ((r.North / k.North) - 1);
            report.Edges.Add(new EdgeRow(place, a, b, r.Cells, Math.Abs(e) > Math.Abs(n) ? e : n, 100 * ((r.Contrast / Math.Max(1e-9, k.Contrast)) - 1), 100 * ((r.Slope / Math.Max(1e-9, k.Slope)) - 1), (r.Height - k.Height) / r.Cells, 100.0 * (r.Along - k.Along) / r.Cells, far));
        }

        int RowOf(int cell) => real.Find(cell, out var there, out var at) ? there.Row[at] : -1;
    }

    // Roughness row by row: how far cells stand from the mean of the four around them. A mean over the whole band hides a
    // narrow stripe that an eye finds, so this takes the four rows in a row that stray most.
    private static void CompareRows(Regions regions, Lattice fine, BaseGround ground, Ground real, Ground control, RegionPlan plan, Report report)
    {
        const int Rows = 24, Far = 28;
        var clear = Math.Max(24, plan.Blend + 8);
        var steps = new SortedDictionary<(int, int, int), (double Off, double Natural, int Pairs)>();
        var edges = new SortedDictionary<(int, int), (double[] Real, double[] Control, int[] Cells)>();
        foreach (var region in real.Results)
        {
            var beside = Beside(regions, fine, ground, region);
            for (var c = 0; c < region.Cells.Length; c++)
            {
                var row = region.Row[c];
                if (row > Far + Rows || region.Outlet[c] || beside[c] < 0 || !real.Results.Any(r => r.Region == beside[c])
                    || !control.Find(region.Cells[c], out var other, out var at) || other.Row[at] <= clear || other.Outlet[at]
                    || !Bend(real, region.Cells[c], out var a) || !Bend(control, region.Cells[c], out var b))
                {
                    continue;
                }

                var key = (Math.Min(region.Region, beside[c]), Math.Max(region.Region, beside[c]));
                if (!edges.TryGetValue(key, out var sums))
                {
                    edges[key] = sums = (new double[Far + Rows + 1], new double[Far + Rows + 1], new int[Far + Rows + 1]);
                }

                Step(region, c, key, row == 1 ? 0 : row == Far + 1 ? 1 : -1);
                sums.Real[row] += a * a;
                sums.Control[row] += b * b;
                sums.Cells[row]++;
            }
        }

        foreach (var ((a, b, far), sums) in steps)
        {
            if (sums.Pairs < 40)
            {
                continue;
            }

            var off = 100 * Math.Sqrt(sums.Off / Math.Max(1e-9, sums.Natural));
            if (far == 1)
            {
                report.StepsFar.Add(off);
            }
            else
            {
                report.Steps.Add((off, $"regions {a} and {b}: {off:F1}% of a natural step of {Math.Sqrt(sums.Natural / sums.Pairs):F1} m"));
            }
        }

        // From row 1 across the edge, or from the first far row one row further in.
        void Step(RegionResult region, int c, (int A, int B) key, int far)
        {
            for (var k = 0; far >= 0 && k < 4; k++)
            {
                var n = fine.Neighbour(region.Cells[c], k);
                if (!real.Find(n, out var over, out var to) || over.Outlet[to] || !control.Find(n, out var there, out var at) || there.Outlet[at] || there.Row[at] <= clear
                    || (far == 0 ? over.Region == region.Region : over.Region != region.Region || over.Row[to] != Far + 2))
                {
                    continue;
                }

                control.Find(region.Cells[c], out var home, out var here);
                var natural = there.Height[at] - home.Height[here];
                var off = over.Height[to] - region.Height[c] - natural;
                steps.TryGetValue((key.A, key.B, far), out var sums);
                steps[(key.A, key.B, far)] = (sums.Off + (off * off), sums.Natural + (natural * natural), sums.Pairs + 1);
            }
        }

        foreach (var ((a, b), sums) in edges)
        {
            if (Worst(sums, 1) is { Row: > 0 } near)
            {
                report.Rows.Add((near.Off, $"regions {a} and {b}, rows {near.Row} to {near.Row + 3}: {near.Off:+0.0;-0.0}%"));
            }

            if (Worst(sums, Far + 1) is { Row: > 0 } far)
            {
                report.RowsFar.Add(far.Off);
            }
        }

        static (double Off, int Row) Worst((double[] Real, double[] Control, int[] Cells) sums, int from)
        {
            (double Off, int Row) worst = default;
            for (var row = from; row <= from + Rows - 4; row++)
            {
                double real = 0, control = 0;
                var cells = 0;
                for (var k = row; k < row + 4; k++)
                {
                    real += sums.Real[k];
                    control += sums.Control[k];
                    cells += sums.Cells[k];
                }

                var off = 100 * (Math.Sqrt(real / Math.Max(1e-9, control)) - 1);
                worst = cells >= 80 && (worst.Row == 0 || Math.Abs(off) > Math.Abs(worst.Off)) ? (off, row) : worst;
            }

            return worst;
        }

        static bool Bend(Ground map, int cell, out double bend)
        {
            bend = 0;
            map.Find(cell, out var home, out var here);
            for (var k = 0; k < 4; k++)
            {
                if (!map.Find(map.Beyond(cell, k), out var r, out var at))
                {
                    return false;
                }

                bend += r.Height[at] / 4;
            }

            bend -= home.Height[here];
            return true;
        }
    }

    // What mixing two solves may spoil: hollows no water leaves, and valleys that lie apart in the two.
    private static void LookAtBlend(CoarseMap map, Regions regions, Lattice fine, Ground real, SortedDictionary<int, RegionResult> solves, RegionPlan plan, Report report)
    {
        var blend = new Blend(map, regions, fine, plan);
        int[] cells = [.. real.Results.SelectMany(r => r.Cells).Order()];
        var grid = new Grid(fine, cells);
        var drainage = new Drainage(grid);
        var height = new double[cells.Length];
        var outlet = new bool[cells.Length];
        for (var c = 0; c < cells.Length; c++)
        {
            real.Find(cells[c], out var r, out var at);
            height[c] = r.Height[at];
            outlet[c] = r.Outlet[at];
            for (var k = 0; k < Grid.Slots; k++)
            {
                outlet[c] |= grid.Neighbour[(c * Grid.Slots) + k] < 0 && grid.IsCell(cells[c], k);
            }
        }

        using var one = new Team(1, ThreadPriority.BelowNormal);
        drainage.Start(height, outlet);
        drainage.Flood(one, FloodKind.Basins);
        foreach (var r in real.Results)
        {
            foreach (var other in blend.Needs(r.Region))
            {
                for (var c = 0; other != r.Region && c < r.Cells.Length; c++)
                {
                    if (r.Row[c] > plan.Blend || blend.WeightAt(other, r.Cells[c]) <= 0)
                    {
                        continue;
                    }

                    Lone(solves[r.Region], solves[other], r.Cells[c]);
                    Lone(solves[other], solves[r.Region], r.Cells[c]);
                }
            }

            for (var c = 0; c < r.Cells.Length; c++)
            {
                if (r.Row[c] <= plan.Blend && !r.Outlet[c])
                {
                    var at = Array.BinarySearch(cells, r.Cells[c]);
                    report.BlendCells++;
                    report.Hollows.Add(drainage.Filled[at] - drainage.Height[at]);
                }
            }
        }

        void Lone(RegionResult a, RegionResult b, int cell)
        {
            var at = Array.BinarySearch(a.Cells, cell);
            if (a.Outlet[at] || 7.2 * Math.Sqrt(a.Upstream[at] * map.FlowPerUnit) < 30)
            {
                return;
            }

            report.Valleyed++;
            var found = Carries(cell);
            for (var k = 0; !found && k < Grid.Slots; k++)
            {
                found = Carries(fine.Neighbour(cell, k));
            }

            report.Alone += found ? 0 : 1;

            bool Carries(int n)
            {
                var there = Array.BinarySearch(b.Cells, n);
                return there >= 0 && (b.Outlet[there] || b.Upstream[there] * 2 >= a.Upstream[at]);
            }
        }
    }

    // The region across the nearest edge, for every cell.
    private static int[] Beside(Regions regions, Lattice fine, BaseGround ground, RegionResult region)
    {
        var beside = new int[region.Cells.Length];
        Array.Fill(beside, -1);
        var queue = new Queue<int>();
        for (var c = 0; c < beside.Length; c++)
        {
            for (var k = 0; region.Row[c] == 1 && k < Grid.Slots; k++)
            {
                var n = fine.Neighbour(region.Cells[c], k);
                var of = n < 0 ? region.Region : regions.Of[ground.CoarseOf(n)];
                if (of != region.Region && (beside[c] < 0 || of < beside[c]))
                {
                    beside[c] = of;
                }
            }

            if (beside[c] >= 0)
            {
                queue.Enqueue(c);
            }
        }

        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            for (var k = 0; k < Grid.Slots; k++)
            {
                var n = Array.BinarySearch(region.Cells, fine.Neighbour(region.Cells[c], k));
                if (n >= 0 && beside[n] < 0)
                {
                    beside[n] = beside[c];
                    queue.Enqueue(n);
                }
            }
        }

        return beside;
    }

    private static void Look(CoarseMap map, Regions regions, Lattice fine, BaseGround ground, RegionResult r, RegionPlan plan, Report report, bool land, bool flows)
    {
        report.Stranded += r.Stranded;
        var crossings = new Crossings(map, fine, plan.Limit);
        var flow = new long[r.Cells.Length];
        var next = new int[r.Cells.Length];
        var waiting = new int[r.Cells.Length];
        for (var c = 0; c < r.Cells.Length; c++)
        {
            next[c] = -1;
            if (!r.Outlet[c] && !land)
            {
                var into = Array.BinarySearch(r.Cells, r.Receiver[c]);
                flow[into] += r.Outlet[into] ? r.Upstream[c] : 0;
                continue;
            }

            if (!r.Outlet[c])
            {
                LookAtLand(r, c, plan, report);
                var off = r.Height[c] - r.Base[c];
                var place = ground.CoarseOf(r.Cells[c]);
                report.ByRain.Add(((double)ground.WaterOf(place) / map.Area[place] / 1024, Math.Abs(off)));
                if (Math.Abs(off) > 1000)
                {
                    var home = ground.CoarseOf(r.Cells[c]);
                    report.Highest.Add((Math.Abs(off), $"{off:F0} m from {r.Base[c] - map.SeaLevel:F0} m, row {(r.Row[c] == int.MaxValue ? -1 : r.Row[c])}, uplift {r.Uplift[c]:E1}, coarse {(map.Sea[home] ? "sea" : "land")} at {map.Filled[home] - map.SeaLevel:F0} m, runoff {(double)map.Runoff[home] / map.Area[home] / 1024:F0} mm, own water {(double)r.Upstream[c] / Math.Max(1, map.Runoff[home]):F2} coarse cells"));
                }

                var to = flows ? Array.BinarySearch(r.Cells, r.Receiver[c]) : c;
                flow[to] += r.Outlet[to] ? r.Upstream[c] : 0;
                continue;
            }

            // Rivers: what this region's land and other regions add, to be summed down the course.
            flow[c] += r.Added[c];
            if (crossings.CourseIn(ground.CoarseOf(r.Cells[c])) is not { } course || course.Next[crossings.Place(r.Cells[c])] is not (var down and not -2))
            {
                continue;
            }

            next[c] = down < 0 ? -1 : Math.Max(-1, Array.BinarySearch(r.Cells, down));
            if (next[c] >= 0)
            {
                waiting[next[c]]++;
            }

            for (var k = 0; land && k < 4; k++)
            {
                var n = Array.BinarySearch(r.Cells, fine.Neighbour(r.Cells[c], k));
                if (n >= 0 && !r.Outlet[n])
                {
                    report.RiverSides++;
                    report.LowSides += r.Height[n] < r.Height[c] ? 1 : 0;
                }
            }
        }

        var ready = new Queue<int>(Enumerable.Range(0, next.Length).Where(c => r.Outlet[c] && waiting[c] == 0));
        while (ready.Count > 0)
        {
            var c = ready.Dequeue();
            if (next[c] >= 0)
            {
                flow[next[c]] += flow[c];
                if (--waiting[next[c]] == 0)
                {
                    ready.Enqueue(next[c]);
                }
            }
        }

        // Way C fixes no crossing for smaller rivers: each solve lets them run where its ground sends them.
        foreach (var coarse in regions.Cells[r.Region])
        {
            if (flows && (plan.Blend == 0 || crossings.IsLarge(coarse)) && !map.Sea[coarse] && regions.Of[map.Receiver[coarse]] != r.Region && map.Width(coarse) >= 30)
            {
                var share = (double)flow[Array.BinarySearch(r.Cells, crossings.Leaves(coarse).From)] / map.Upstream[coarse];
                report.Flows.Add(share);
                report.Crossings.Add((map.Width(coarse), share));
            }
        }
    }

    private static void LookAtLand(RegionResult r, int c, RegionPlan plan, Report report)
    {
        report.Difference.Add(Math.Abs(r.Height[c] - r.Base[c]));
        var under = r.Water[c] - r.Height[c];
        if (r.Row[c] <= 2)
        {
            if (under > 0)
            {
                report.Dips.Add(under);
            }
        }
        else if (r.Row[c] <= plan.Band + 2)
        {
            report.BandCells++;
            if (under > 0)
            {
                report.LakeDepths.Add(under);
            }
        }
    }

    // How far the ground three cells away stands over a river, in the outer rows against further in, region by region.
    private static void LookAtValleys(Ground real, Report report, int ratio)
    {
        foreach (var r in real.Results)
        {
            double edge = 0, inner = 0;
            int edges = 0, inners = 0;
            for (var c = 0; c < r.Cells.Length; c++)
            {
                var row = r.Row[c];
                if (!r.Outlet[c] || (row > 2 && (row <= 2 * ratio || row > 4 * ratio)))
                {
                    continue;
                }

                double sum = 0;
                var count = 0;
                for (var slot = 0; slot < 4; slot++)
                {
                    var at = r.Cells[c];
                    for (var s = 0; s < 3; s++)
                    {
                        at = real.Beyond(at, slot);
                    }

                    if (real.Find(at, out var there, out var k) && !there.Outlet[k])
                    {
                        sum += there.Height[k] - r.Height[c];
                        count++;
                    }
                }

                if (count == 0)
                {
                    continue;
                }

                if (row <= 2)
                {
                    edge += sum / count;
                    edges++;
                }
                else
                {
                    inner += sum / count;
                    inners++;
                }
            }

            if (edges >= 5 && inners >= 5 && inner > 0)
            {
                report.Valleys.Add(edge / edges / (inner / inners));
            }
        }
    }

    // Where a region finds its own way: how far its rivers run from the course the coarse map would give.
    private static void LookApart(CoarseMap map, Lattice fine, Ground real, double limit, Report report)
    {
        var courses = new Crossings(map, fine, limit);
        var away = new Dictionary<int, int>();
        var queue = new Queue<int>();
        foreach (var cell in real.Results.SelectMany(r => r.Cells).Where(c => !double.IsNaN(courses.RiverAt(c))))
        {
            away[cell] = 0;
            queue.Enqueue(cell);
        }

        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            for (var k = 0; k < Grid.Slots; k++)
            {
                var n = fine.Neighbour(c, k);
                if (n >= 0 && real.Find(n, out _, out _) && away.TryAdd(n, away[c] + 1))
                {
                    queue.Enqueue(n);
                }
            }
        }

        var cellKm = map.Body.Radius / 1000 * Math.PI / 2 / fine.N;
        foreach (var r in real.Results)
        {
            for (var c = 0; c < r.Cells.Length; c++)
            {
                if (!r.Outlet[c] && 7.2 * Math.Sqrt(r.Upstream[c] * map.FlowPerUnit) >= limit && away.TryGetValue(r.Cells[c], out var cells))
                {
                    report.Apart.Add(cells * cellKm);
                }
            }
        }
    }
}
