using System.Diagnostics;
using Brutal.Numerics;

namespace WBakeCost;

/// <summary>Runs R1 and R2: whether what crosses an edge is sound before any region is eroded, and how regions lie.</summary>
internal static class EdgeChecks
{
    private static int _failed;

    public static int Run(Options o)
    {
        _failed = 0;
        using var team = new Team(o.Whole("threads", 8), ThreadPriority.BelowNormal);
        CheckLattice(team);
        var map = Coarse(o, team);
        var limit = o.Number("limit", 100);
        var ratio = o.Whole("ratio", 4);
        var fine = new Lattice(map.Lattice.N * ratio);
        Console.WriteLine($"seed {o.Body.Seed}, sea {o.Body.OceanShare}, hardness {o.Number("hardness", 3)}, {ratio} fine cells a coarse one, rivers from {limit} m; highest peak {map.Highest:F0} m");
        CheckMap(map);
        var (exact, lost) = Water(map, fine, team);
        Expect(exact, $"each coarse cell's water is shared to the last unit; {lost:P3} falls where the fine map has only sea");

        var sound = Rivers(map, fine, limit, Fault.None, team);
        sound.Print();
        Expect(sound.Blocks > 0 && sound.Broken == 0, $"every course runs from cell to neighbouring cell and ends in the sea ({sound.Cells} cells in {sound.Blocks} coarse cells)");
        Expect(sound.Rises == 0, $"no river rises ({sound.Rises})");
        Expect(sound.LowBanks == 0, $"no ground beside a river lies below its level ({sound.LowBanks})");
        Twin(Rivers(map, fine, limit, Fault.LowExit, team).Rises > 0, "rivers leave a cell too low: some river rises");
        Twin(Rivers(map, fine, limit, Fault.NoBanks, team).LowBanks > 0, "no banks: some ground lies below its river");

        var most = map.Cells / 384;
        foreach (var regions in new[] { Regions.Squares(map), Regions.Watersheds(map, most, most / 4), Regions.Squares(map, shifted: true) })
        {
            CheckRegions(map, regions, most);
            var begin = Stopwatch.GetTimestamp();
            var rows = AllRows(map, fine, regions, limit, Fault.None, team);
            var ms = Stopwatch.GetElapsedTime(begin).TotalMilliseconds * team.Threads / regions.Cells.Count(c => c.Length > 0);
            var (compared, differ) = Compare(rows);
            Expect(compared > 0 && differ == 0, $"{regions.Shape}: both sides of every edge get equal bits ({compared} cells seen by more than one region, {differ} differ)");
            CheckInflow(map, regions, rows);
            Console.WriteLine($"     {regions.Shape}: working out an edge takes about {ms:F1} ms of one thread a region");
            Twin(Compare(AllRows(map, fine, regions, limit, Fault.MovedCrossing, team)).Differ > 0, $"{regions.Shape}: crossings moved by a cell in every other region: sides differ");
            Streams(map, fine, regions, limit);
            Landings(map, regions);
        }

        Console.WriteLine(_failed == 0 ? "All checks passed." : $"{_failed} checks FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    /// <summary>Why rivers lie deep under base ground: each cut in the parts that add up to it.</summary>
    public static int Cuts(Options o)
    {
        using var team = new Team(o.Whole("threads", 8), ThreadPriority.BelowNormal);
        var map = Coarse(o, team);
        var crossings = new Crossings(map, new Lattice(map.Lattice.N * o.Whole("ratio", 4)), o.Number("limit", 100));
        var ground = crossings.Ground;
        var cuts = new List<(double Cut, double Along, double Smooth, double Detail, int Coarse)>();
        for (var c = 0; c < map.Cells; c++)
        {
            for (var k = 0; !map.Sea[c] && crossings.CourseIn(c) is { } course && k < course.Next.Length; k++)
            {
                if (course.Next[k] != -2)
                {
                    var (coarse, detail) = ground.Parts(ground.FineOf(c, k % ground.Ratio, k / ground.Ratio));
                    cuts.Add((crossings.Block(c)[k].Height - course.Level[k], map.Filled[c] - course.Level[k], coarse - map.Filled[c], detail, c));
                }
            }
        }

        cuts.Sort((a, b) => b.Cut.CompareTo(a.Cut));
        Console.WriteLine($"seed {o.Body.Seed}, sea {o.Body.OceanShare}: {cuts.Count} river cells; over 200 m: {cuts.Count(c => c.Cut > 200)}, over 500: {cuts.Count(c => c.Cut > 500)}, over 1000: {cuts.Count(c => c.Cut > 1000)}");
        foreach (var c in cuts.Take(4))
        {
            var around = 0.0;
            for (var k = c.Coarse * Grid.Slots; k < (c.Coarse + 1) * Grid.Slots; k++)
            {
                around = map.Neighbour[k] < 0 ? around : Math.Max(around, map.Filled[map.Neighbour[k]] - map.Filled[c.Coarse]);
            }

            Console.WriteLine($"    cut {c.Cut:F0}: level falls inside the cell {c.Along:F0}, smoothing {c.Smooth:F0}, detail {c.Detail:F0}; highest coarse neighbour {around:F0} above; width {map.Width(c.Coarse):F0} m");
        }

        return 0;
    }

    public static CoarseMap Coarse(Options o, Team team)
    {
        var bake = new Bake(o.Body, o.Plan("64:50,256:100") with { Hardness = o.Number("hardness", 3) }, team);
        bake.Run();
        if (o.Text("lakes", "no") == "yes")
        {
            PlantLakes(bake, o.Body, team);
        }

        return new CoarseMap(o.Body, bake, o.Text("detail", "calm") == "calm");
    }

    // Two bowls, 300 m deep: one 200 km wide on a corner of squares, one 80 km wide on a side, each as far from the sea
    // as such a place can be. The body is drained again, so that levels and rivers belong to the new ground.
    private static void PlantLakes(Bake bake, Body body, Team team)
    {
        var grid = bake.Finest.Grid;
        var d = bake.Finest.Drainage;
        var inland = new int[grid.Cells];
        var queue = new Queue<int>();
        for (var c = 0; c < grid.Cells; c++)
        {
            inland[c] = d.Sea[c] ? 0 : int.MaxValue;
            if (d.Sea[c])
            {
                queue.Enqueue(c);
            }
        }

        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            for (var k = 0; k < Grid.Slots; k++)
            {
                var n = grid.Neighbour[(c * Grid.Slots) + k];
                if (n >= 0 && inland[n] == int.MaxValue)
                {
                    inland[n] = inland[c] + 1;
                    queue.Enqueue(n);
                }
            }
        }

        var side = grid.N / 8;
        foreach (var (width, corner) in new[] { (200_000.0, true), (80_000.0, false) })
        {
            var best = -1;
            for (var c = 0; c < grid.Cells; c++)
            {
                int i = grid.Column(c), j = grid.Row(c);
                var fits = i % side == 0 && i > 0 && (corner ? j % side == 0 && j > 0 : j % side == side / 2);
                best = fits && (best < 0 || inland[c] > inland[best]) ? c : best;
            }

            var reach = width / 2 / body.Radius;
            var low = double.PositiveInfinity;
            var bowl = new List<(int Cell, double Depth)>();
            for (var c = 0; c < grid.Cells; c++)
            {
                var apart = grid.Direction[c] - grid.Direction[best];
                var t = Math.Sqrt(Grid.Dot(apart, apart)) / reach;
                if (t < 1)
                {
                    bowl.Add((c, 300 * (1 - (t * t))));
                    low = Math.Min(low, d.Height[c]);
                }
            }

            foreach (var (c, depth) in bowl)
            {
                d.Height[c] = low - depth;
            }

            Console.WriteLine($"     planted a lake {width / 1000:F0} km wide at coarse cell {best}, {inland[best]} cells from the sea, {bowl.Count} cells");
        }

        d.Flood(team, FloodKind.Basins);
        d.Route(team);
        d.Accumulate(team, bake.Finest.Runoff);
    }

    private static void Expect(bool ok, string what)
    {
        _failed += ok ? 0 : 1;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    }

    private static void Twin(bool caught, string what) => Expect(caught, $"fault caught: {what}");

    private static void CheckLattice(Team team)
    {
        // Two rows in three, so that parts have gaps and cross the cube's edges.
        var grid = new Grid(32, team);
        var lattice = new Lattice(32);
        var some = Enumerable.Range(0, grid.Cells).Where(c => c / 32 % 3 != 1).ToArray();
        var part = new Grid(lattice, some);
        var equal = true;
        for (var c = 0; c < grid.Cells; c++)
        {
            equal &= lattice.CellAt(grid.Direction[c]) == c && lattice.Area(c) == grid.Area[c];
        }

        for (var c = 0; c < some.Length; c++)
        {
            equal &= Same(part.Direction[c], grid.Direction[some[c]]) && part.Area[c] == grid.Area[some[c]];
            for (var k = 0; k < Grid.Slots; k++)
            {
                var whole = grid.Neighbour[(some[c] * Grid.Slots) + k];
                var here = part.Neighbour[(c * Grid.Slots) + k];
                equal &= here < 0
                    ? whole < 0 || Array.BinarySearch(some, whole) < 0
                    : some[here] == whole && part.InverseDistance[(c * Grid.Slots) + k] == grid.InverseDistance[(some[c] * Grid.Slots) + k];
            }
        }

        Expect(equal, "a part of a grid has the cells, neighbours, distances and areas of the whole");
    }

    private static bool Same(double3 a, double3 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;

    private static void CheckMap(CoarseMap map)
    {
        int land = 0, rises = 0, level = 0;
        for (var c = 0; c < map.Cells; c++)
        {
            if (!map.Sea[c])
            {
                land++;
                rises += map.Filled[map.Receiver[c]] > map.Filled[c] ? 1 : 0;
                level += map.Filled[map.Receiver[c]] == map.Filled[c] ? 1 : 0;
            }
        }

        Expect(rises == 0, $"the coarse map's filled levels never rise downstream ({land} land cells, {level} level with the next)");
    }

    private static (bool Exact, double Lost) Water(CoarseMap map, Lattice fine, Team team)
    {
        var gate = new Lock();
        long wrong = 0, lost = 0, all = 0;
        team.For(map.Cells, 512, (from, to) =>
        {
            var crossings = new Crossings(map, fine, double.PositiveInfinity);
            var water = new long[crossings.Ground.Ratio * crossings.Ground.Ratio];
            long myWrong = 0, myLost = 0, myAll = 0;
            for (var c = from; c < to; c++)
            {
                var left = crossings.Ground.ShareWater(c, crossings.Block(c), water);
                myWrong += water.Count(w => w < 0);
                if (!map.Sea[c])
                {
                    myLost += left;
                    myAll += map.Runoff[c];
                    myWrong += left + water.Sum() == map.Runoff[c] ? 0 : 1;
                }
            }

            lock (gate)
            {
                wrong += myWrong;
                lost += myLost;
                all += myAll;
            }
        });
        return (wrong == 0, (double)lost / Math.Max(1, all));
    }

    private sealed class RiverReport
    {
        public int Blocks { get; set; }

        public int Cells { get; set; }

        public int Broken { get; set; }

        public int Rises { get; set; }

        public int LowBanks { get; set; }

        public int Beyond { get; set; }

        public int Ponds { get; set; }

        public List<double> Drops { get; } = [];

        public List<double> Cuts { get; } = [];

        public List<double> Fills { get; } = [];

        public List<double> Raised { get; } = [];

        public List<double> Levee { get; } = [];

        public void Add(RiverReport other)
        {
            Blocks += other.Blocks;
            Cells += other.Cells;
            Broken += other.Broken;
            Rises += other.Rises;
            LowBanks += other.LowBanks;
            Beyond += other.Beyond;
            Ponds += other.Ponds;
            Drops.AddRange(other.Drops);
            Cuts.AddRange(other.Cuts);
            Fills.AddRange(other.Fills);
            Raised.AddRange(other.Raised);
            Levee.AddRange(other.Levee);
        }

        public void Print()
        {
            Console.WriteLine($"     drop where a river enters the next coarse cell: {Spread(Drops)} m");
            Console.WriteLine($"     river level under base ground: {Spread(Cuts)} m; at or over it: {Spread(Fills)} m");
            Console.WriteLine($"     banks raised by: {Spread(Raised)} m");
            Console.WriteLine($"     ground three cells out lies below the river at {(double)Levee.Count / Math.Max(1, Beyond):P1} of places, by {Spread(Levee)} m");
            Console.WriteLine($"     rivers that end in a pond, as the fine map has no sea there: {Ponds}");
        }
    }

    private static string Spread(List<double> values)
    {
        if (values.Count == 0)
        {
            return "none";
        }

        values.Sort();
        double P(double q) => values[(int)Math.Min(values.Count - 1, q * values.Count)];
        return $"median {P(0.5):F1}, 95% {P(0.95):F1}, most {values[^1]:F1} (of {values.Count})";
    }

    private static RiverReport Rivers(CoarseMap map, Lattice fine, double limit, Fault fault, Team team)
    {
        var gate = new Lock();
        var all = new RiverReport();
        team.For(map.Cells, 512, (from, to) =>
        {
            var crossings = new Crossings(map, fine, limit, fault);
            var mine = new RiverReport();
            for (var c = from; c < to; c++)
            {
                if (crossings.CourseIn(c) is { } course)
                {
                    mine.Blocks++;
                    Look(crossings, c, course, mine);
                }
            }

            lock (gate)
            {
                all.Add(mine);
            }
        });
        return all;
    }

    private static void Look(Crossings crossings, int coarse, Course course, RiverReport report)
    {
        var block = crossings.Block(coarse);
        var ratio = crossings.Ground.Ratio;
        for (var k = 0; k < course.Next.Length; k++)
        {
            var next = course.Next[k];
            if (next == -2)
            {
                continue;
            }

            report.Cells++;
            var cell = crossings.Ground.FineOf(coarse, k % ratio, k / ratio);
            var level = course.Level[k];
            if (block[k].Height > level)
            {
                report.Cuts.Add(block[k].Height - level);
            }
            else if (!block[k].Sea)
            {
                report.Fills.Add(level - block[k].Height);
            }

            if (next < 0)
            {
                report.Broken += crossings.Map.Sea[coarse] ? 0 : 1;
                report.Ponds += block[k].Sea ? 0 : 1;
            }
            else
            {
                var below = crossings.RiverAt(next);
                report.Broken += crossings.Fine.SlotOf(cell, next) < 0 || double.IsNaN(below) ? 1 : 0;
                report.Rises += below > level ? 1 : 0;
                if (crossings.Ground.CoarseOf(next) != coarse)
                {
                    report.Drops.Add(level - below);
                }
            }

            LookBeside(crossings, cell, level, report);
        }
    }

    // Straight out in each of the four directions: one cell away, and three.
    private static void LookBeside(Crossings crossings, int cell, double level, RiverReport report)
    {
        for (var slot = 0; slot < 4; slot++)
        {
            var at = cell;
            for (var steps = 1; steps <= 3; steps++)
            {
                at = crossings.Fine.Neighbour(at, slot);
                var ground = crossings.Block(crossings.Ground.CoarseOf(at))[crossings.Place(at)];
                var height = crossings.HeightAt(at, out var river);
                if (river || ground.Sea)
                {
                    break;
                }

                if (steps == 1)
                {
                    report.LowBanks += height < level ? 1 : 0;
                    if (height > ground.Height)
                    {
                        report.Raised.Add(height - ground.Height);
                    }
                }
                else if (steps == 3)
                {
                    report.Beyond++;
                    if (height < level)
                    {
                        report.Levee.Add(level - height);
                    }
                }
            }
        }
    }

    private static void CheckRegions(CoarseMap map, Regions regions, int most)
    {
        var land = new List<double>();
        var over = 0;
        foreach (var cells in regions.Cells)
        {
            var here = cells.Count(c => !map.Sea[c]);
            over += here > most ? 1 : 0;
            if (here > 0)
            {
                land.Add(here);
            }
        }

        Expect(regions.Cells.Sum(c => c.Length) == map.Cells && over == 0, $"{regions.Shape}: every coarse cell has one region, none holds over {most} cells of land");
        Console.WriteLine($"     {regions.Shape}: {land.Count} regions with land, coarse land cells: {Spread(land)}; the largest with its sea: {regions.Cells.Max(c => c.Length)} cells");

        // Pairs of regions that touch on land, and how many have no water crossing between them.
        var touch = new HashSet<(int, int)>();
        var cross = new HashSet<(int, int)>();
        for (var c = 0; c < map.Cells; c++)
        {
            if (map.Sea[c])
            {
                continue;
            }

            for (var k = 0; k < 4; k++)
            {
                var n = map.Neighbour[(c * Grid.Slots) + k];
                if (!map.Sea[n] && regions.Of[n] != regions.Of[c])
                {
                    touch.Add(Pair(c, n));
                }
            }

            if (regions.Of[map.Receiver[c]] != regions.Of[c])
            {
                cross.Add(Pair(c, map.Receiver[c]));
            }
        }

        Console.WriteLine($"     {regions.Shape}: {touch.Count} pairs of regions touch on land, {touch.Count(p => !cross.Contains(p))} of them without any crossing");

        (int, int) Pair(int a, int b) => (Math.Min(regions.Of[a], regions.Of[b]), Math.Max(regions.Of[a], regions.Of[b]));
    }

    private static List<(int Cell, EdgeCell Value)>[] AllRows(CoarseMap map, Lattice fine, Regions regions, double limit, Fault fault, Team team)
    {
        var rows = new List<(int, EdgeCell)>[regions.Count];
        team.For(regions.Count, 1, (from, to) =>
        {
            for (var r = from; r < to; r++)
            {
                rows[r] = RegionEdge.Rows(regions, new Crossings(map, fine, limit, fault, r), r);
            }
        });
        return rows;
    }

    private static (int Compared, int Differ) Compare(List<(int Cell, EdgeCell Value)>[] rows)
    {
        var seen = new Dictionary<int, EdgeCell>();
        int compared = 0, differ = 0;
        foreach (var row in rows)
        {
            foreach (var (cell, value) in row)
            {
                if (seen.TryAdd(cell, value))
                {
                    continue;
                }

                compared++;
                var other = seen[cell];
                differ += BitConverter.DoubleToInt64Bits(other.Height) == BitConverter.DoubleToInt64Bits(value.Height)
                    && other.River == value.River && other.Inflow == value.Inflow && other.Exit == value.Exit ? 0 : 1;
            }
        }

        return (compared, differ);
    }

    // What enters all regions must add up to what the coarse map sends across edges.
    private static void CheckInflow(CoarseMap map, Regions regions, List<(int Cell, EdgeCell Value)>[] rows)
    {
        long sent = 0, entered = 0;
        for (var c = 0; c < map.Cells; c++)
        {
            sent += !map.Sea[c] && regions.Of[map.Receiver[c]] != regions.Of[c] ? map.Upstream[c] : 0;
        }

        var seen = new HashSet<int>();
        foreach (var row in rows)
        {
            foreach (var (cell, value) in row)
            {
                entered += seen.Add(cell) ? value.Inflow : 0;
            }
        }

        Expect(sent == entered, $"{regions.Shape}: all water the coarse map sends across an edge enters the next region ({entered} of {sent})");
    }

    private static void Streams(CoarseMap map, Lattice fine, Regions regions, double limit)
    {
        var crossings = new Crossings(map, fine, limit);
        var streams = 0;
        var climb = new List<double>();
        for (var c = 0; c < map.Cells; c++)
        {
            if (map.Sea[c] || crossings.IsLarge(c) || regions.Of[map.Receiver[c]] == regions.Of[c])
            {
                continue;
            }

            streams++;
            var leaves = crossings.Leaves(c);
            var rise = RegionEdge.At(regions, crossings, leaves.To).Height - RegionEdge.At(regions, crossings, leaves.From).Height;
            if (rise > 0)
            {
                climb.Add(rise);
            }
        }

        Console.WriteLine($"     {regions.Shape}: {streams} streams under {limit} m wide cross an edge; {climb.Count} would climb there, by {Spread(climb)} m");
    }

    private static void Landings(CoarseMap map, Regions regions)
    {
        // Within 20 km of a place on land: the place itself and two rings of 16 points.
        const int Places = 10_000;
        var random = new Random(1);
        var counts = new int[34];
        for (var places = 0; places < Places;)
        {
            var p = new double3((2 * random.NextDouble()) - 1, (2 * random.NextDouble()) - 1, (2 * random.NextDouble()) - 1);
            var square = Grid.Dot(p, p);
            if (square is < 0.01 or > 1)
            {
                continue;
            }

            p *= 1 / Math.Sqrt(square);
            var home = map.Lattice.CellAt(p);
            if (map.Sea[home])
            {
                continue;
            }

            places++;
            var side = Grid.Cross(p, Math.Abs(p.Z) < 0.9 ? new double3(0, 0, 1) : new double3(1, 0, 0));
            side *= 1 / Math.Sqrt(Grid.Dot(side, side));
            var other = Grid.Cross(p, side);
            var touched = new HashSet<int> { regions.Of[home] };
            for (var k = 0; k < 32; k++)
            {
                var angle = 2 * Math.PI * k / 16;
                var reach = (k < 16 ? 10_000 : 20_000) / map.Body.Radius;
                var q = p + (((side * Math.Cos(angle)) + (other * Math.Sin(angle))) * reach);
                touched.Add(regions.Of[map.Lattice.CellAt(q * (1 / Math.Sqrt(Grid.Dot(q, q))))]);
            }

            counts[touched.Count]++;
        }

        var shares = Enumerable.Range(1, counts.Length - 1).Where(k => counts[k] > 0).Select(k => $"{k}: {100.0 * counts[k] / Places:F1}%");
        Console.WriteLine($"     {regions.Shape}: regions within 20 km of a landing place: {string.Join(", ", shares)}");
    }
}
