using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace WBakeCost;

/// <summary>Run R5: whether nine regions come out alike in any order, on one thread and on four.</summary>
internal static class OrderChecks
{
    private static int _failed;

    public static int Run(Options o)
    {
        _failed = 0;
        using var team = new Team(o.Whole("threads", 8), ThreadPriority.BelowNormal);
        var map = EdgeChecks.Coarse(o, team);
        var fine = new Lattice(map.Lattice.N * o.Whole("ratio", 4));
        var most = map.Cells / 384;
        if (o.Text("way", "B4") is ['C', ..] way)
        {
            var blended = Blended.PlanOf(o, way);
            var squares = Regions.Squares(map);
            var brief = o.Text("brief", "no") == "yes";
            foreach (var (name, place) in Places(map, squares))
            {
                CheckBlend($"{way}, {name}", map, squares, fine, Nine(map, squares, place), blended, brief);
            }

            if (!brief)
            {
                var nine = Nine(map, squares, Places(map, squares).First().Coarse);
                var full = blended with { Steps = 300 };
                var off = Law(map, fine, Bake(map, squares, fine, nine, full, 4));
                var own = Law(map, fine, Bake(map, squares, fine, nine, full with { Fault = BakeFault.OwnRain }, 4));
                Expect(off < 0.02, $"{way}: settled slopes follow the body's erosion strength in every solve, worst {off:P2} off");
                Expect(own > 0.02, $"fault caught: {way}: solves that take the strength from their own rain are up to {own:P1} off");
            }

            Console.WriteLine(_failed == 0 ? "All checks passed." : $"{_failed} checks FAILED.");
            return _failed == 0 ? 0 : 1;
        }

        foreach (var regions in new[] { Regions.Squares(map), Regions.Watersheds(map, most, most / 4) })
        {
            foreach (var margin in Array.ConvertAll(o.Text("margins", "0").Split(','), int.Parse))
            {
                var plan = new RegionPlan(o.Whole("steps", 10), o.Whole("band", 8), margin, o.Number("limit", 100)) { CoarseSlopes = o.Text("slopes", "coarse") == "coarse" };
                var caughtPeek = false;
                foreach (var (name, place) in Places(map, regions))
                {
                    var nine = Nine(map, regions, place);
                    CheckPlace($"{regions.Shape}, margin {margin}, {name}", map, regions, fine, nine, plan);
                    if (o.Text("brief", "no") == "yes")
                    {
                        continue;
                    }

                    caughtPeek |= Differs(map, regions, fine, nine, plan with { Fault = BakeFault.Peeks });
                    if (margin == 0)
                    {
                        Expect(Edges(regions, fine, Bake(map, regions, fine, nine, plan with { Fault = BakeFault.LooseRim }, 4)) is { Compared: > 0, Broken: > 0 }, $"fault caught: {regions.Shape}, {name}: a rim that erodes a little leaves base ground");
                    }
                }

                if (margin == 0 && o.Text("brief", "no") == "no")
                {
                    // Settled ground obeys one law on the whole body: slope = uplift / (strength √water).
                    var nine = Nine(map, regions, Places(map, regions).First().Coarse);
                    var full = plan with { Steps = 300 };
                    var off = Law(map, fine, Bake(map, regions, fine, nine, full, 4));
                    var own = Law(map, fine, Bake(map, regions, fine, nine, full with { Fault = BakeFault.OwnRain }, 4));
                    Expect(off < 0.02, $"{regions.Shape}: settled slopes follow the body's erosion strength in every region, worst region {off:P2} off");
                    Expect(own > 0.02, $"fault caught: {regions.Shape}: regions that take the strength from their own rain are up to {own:P1} off");
                    Expect(caughtPeek, $"fault caught: {regions.Shape}: a region that peeks at finished neighbours depends on the order");
                }
            }
        }

        Console.WriteLine(_failed == 0 ? "All checks passed." : $"{_failed} checks FAILED.");
        return _failed == 0 ? 0 : 1;

        // Whether the two rows inside every edge are the ground both sides expect there.
        (int Compared, int Broken) Edges(Regions regions, Lattice lattice, RegionResult[] results)
        {
            var crossings = new Crossings(map, lattice, o.Number("limit", 100));
            int compared = 0, broken = 0;
            foreach (var r in results)
            {
                for (var c = 0; c < r.Cells.Length; c++)
                {
                    if (r.Row[c] <= 2)
                    {
                        compared++;
                        var expected = Math.Max(map.SeaLevel, RegionEdge.At(regions, crossings, r.Cells[c]).Height);
                        broken += BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(Math.Max(map.SeaLevel, r.Height[c])) ? 0 : 1;
                    }
                }
            }

            return (compared, broken);
        }

        void CheckPlace(string name, CoarseMap coarse, Regions regions, Lattice lattice, int[] nine, RegionPlan plan)
        {
            var results = Bake(coarse, regions, lattice, nine, plan, 4);
            Expect(!Differs(coarse, regions, lattice, nine, plan), $"{name}: {nine.Length} regions, 6 orders on 4 threads and 2 on 1: equal bits");
            var (compared, broken) = Edges(regions, lattice, results);
            Expect(compared > 0 && broken == 0, $"{name}: the rows at every edge are the ground both sides expect ({compared} cells)");
            Expect(results.All(r => Arrives(r) == Comes(r)), $"{name}: all water that falls on a region's land or enters it reaches an outlet, to the last unit");
            var stranded = results.Sum(r => r.Stranded);
            Console.WriteLine($"     {name}: {results.Sum(r => r.Cells.Length)} fine cells, {stranded} pieces of land had no way out; hash {Hash(results)[..16]}");
            CheckLakes(name, coarse, lattice, results);
        }
    }

    // A coarse lake inside these regions: one level everywhere, and no dry ground beside it that lies lower.
    private static void CheckLakes(string name, CoarseMap map, Lattice fine, RegionResult[] results)
    {
        if (!name.Contains("planted", StringComparison.Ordinal))
        {
            return;
        }

        var ground = new BaseGround(map, fine);
        var crossings = new Crossings(map, fine, 100);
        var all = new Measures.Ground(results, fine, map.Body.Radius);
        var levels = new SortedDictionary<double, (int Cells, SortedSet<int> Regions)>();
        int shore = 0, low = 0;
        var deepest = 0.0;
        foreach (var r in results)
        {
            for (var c = 0; c < r.Cells.Length; c++)
            {
                if (!map.Lake[ground.CoarseOf(r.Cells[c])] || !r.Outlet[c] || r.Height[c] != map.Filled[ground.CoarseOf(r.Cells[c])])
                {
                    continue;
                }

                var level = r.Height[c];
                if (!levels.TryGetValue(level, out var lake))
                {
                    lake = (0, []);
                }

                lake.Regions.Add(r.Region);
                levels[level] = (lake.Cells + 1, lake.Regions);
                deepest = Math.Max(deepest, level - crossings.Block(ground.CoarseOf(r.Cells[c]))[crossings.Place(r.Cells[c])].Height);
                for (var k = 0; k < Grid.Slots; k++)
                {
                    if (all.Find(all.Beyond(r.Cells[c], k), out var there, out var at) && !there.Outlet[at])
                    {
                        shore++;
                        low += there.Height[at] < level ? 1 : 0;
                    }
                }
            }
        }

        Expect(levels.Count > 0 && shore > 0, $"{name}: {string.Join("; ", levels.Select(l => $"a lake of {l.Value.Cells} cells at {l.Key - map.SeaLevel:F1} m in {l.Value.Regions.Count} regions"))}, {deepest:F0} m deep");
        Expect(low == 0, $"{name}: no dry ground beside the lake lies below its level ({low} of {shore})");
    }

    // Land's own rain and streams, and what of it arrives at outlets.
    private static long Comes(RegionResult r) => Enumerable.Range(0, r.Cells.Length).Sum(c => r.Outlet[c] ? 0 : r.Added[c]);

    private static long Arrives(RegionResult r) => Enumerable.Range(0, r.Cells.Length)
        .Sum(c => !r.Outlet[c] && r.Outlet[Array.BinarySearch(r.Cells, r.Receiver[c])] ? r.Upstream[c] : 0);

    // How far the middle cell of a region lies from the law, for the worst region. Only cells that erode in full count.
    private static double Law(CoarseMap map, Lattice fine, RegionResult[] results)
    {
        var worst = 0.0;
        foreach (var r in results)
        {
            var ratios = new List<double>();
            for (var c = 0; c < r.Cells.Length; c++)
            {
                if (r.Outlet[c] || r.Row[c] <= 11)
                {
                    continue;
                }

                var apart = fine.Direction(r.Cells[c]) - fine.Direction(r.Receiver[c]);
                var fall = r.Height[c] - r.Height[Array.BinarySearch(r.Cells, r.Receiver[c])];
                ratios.Add(fall / Math.Sqrt(Grid.Dot(apart, apart)) * map.Strength * Math.Sqrt(Math.Max(r.Upstream[c], r.Least?[c] ?? 0)) / r.Uplift[c]);
            }

            if (ratios.Count > 100)
            {
                ratios.Sort();
                worst = Math.Max(worst, Math.Abs(ratios[ratios.Count / 2] - 1));
            }
        }

        return worst;
    }

    private static void Expect(bool ok, string what)
    {
        _failed += ok ? 0 : 1;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    }

    private static bool Differs(CoarseMap map, Regions regions, Lattice fine, int[] nine, RegionPlan plan)
    {
        var random = new Random(3);
        string? first = null;
        var differs = false;
        for (var run = 0; run < 8; run++)
        {
            // Forward and reverse on both thread counts, then four shuffles on four threads.
            var order = (int[])nine.Clone();
            if (run % 4 == 1)
            {
                Array.Reverse(order);
            }
            else if (run is 2 or 3 or 6 or 7)
            {
                random.Shuffle(order);
            }

            var baked = Bake(map, regions, fine, order, plan, run is 4 or 5 ? 1 : 4);
            var hash = Hash(plan.Blend > 0 ? [.. baked, .. Finish(map, regions, fine, baked, plan)] : baked);
            first ??= hash;
            differs |= hash != first;
        }

        return differs;
    }

    /// <summary>Bakes regions in the given order, some at a time, each on one thread. Results are ascending by number.</summary>
    public static RegionResult[] Bake(CoarseMap map, Regions regions, Lattice fine, int[] order, RegionPlan plan, int atOnce)
    {
        var results = new RegionResult[order.Length];
        var finished = new List<RegionResult>();
        var gate = new Lock();
        using var team = new Team(atOnce, ThreadPriority.BelowNormal);
        team.For(order.Length, 1, (from, to) =>
        {
            using var one = new Team(1, ThreadPriority.BelowNormal);
            for (var k = from; k < to; k++)
            {
                RegionResult[] before;
                lock (gate)
                {
                    before = [.. finished];
                }

                results[k] = RegionBake.Run(map, regions, fine, order[k], plan, one, before);
                lock (gate)
                {
                    finished.Add(results[k]);
                }
            }
        });
        Array.Sort(results, (a, b) => a.Region.CompareTo(b.Region));
        return results;
    }

    /// <summary>Way C: the finished ground of those regions whose every needed solve is here.</summary>
    private static RegionResult[] Finish(CoarseMap map, Regions regions, Lattice fine, RegionResult[] solves, RegionPlan plan)
    {
        var blend = new Blend(map, regions, fine, plan);
        var all = solves.ToDictionary(r => r.Region);
        return [.. solves.Where(r => blend.Needs(r.Region).All(all.ContainsKey)).Select(r => blend.Finish(r.Region, all))];
    }

    private static void CheckBlend(string name, CoarseMap map, Regions regions, Lattice fine, int[] nine, RegionPlan plan, bool brief)
    {
        var solves = Bake(map, regions, fine, nine, plan, 4);
        var all = solves.ToDictionary(r => r.Region);
        Expect(!Differs(map, regions, fine, nine, plan), $"{name}: {nine.Length} regions, 6 orders on 4 threads and 2 on 1: equal bits, solves and finished ground");
        Expect(solves.All(r => Arrives(r) == Comes(r)), $"{name}: all water that falls on a solve's land or enters it reaches an outlet, to the last unit");
        var finished = Finish(map, regions, fine, solves, plan);
        Console.WriteLine($"     {name}: {finished.Length} regions finished; hash {Hash([.. solves, .. finished])[..16]}");
        Expect(finished.Length > 0, $"{name}: at least one region has all the solves it needs");
        CheckLakes(name, map, fine, solves);
        CheckLakes(name + ", finished", map, fine, finished);
        var (cells, apart, corners, still, moved) = Askers(plan);
        Expect(cells > 0 && apart == 0, $"{name}: every region near a cell gets the same height there ({cells} cells, {corners} of them where three or more solves mix)");
        Expect(moved == 0, $"{name}: rivers from {plan.Limit} m, lakes and the sea keep their level through the mixing ({still} cells)");
        if (brief)
        {
            return;
        }

        Expect(Askers(plan with { Fault = BakeFault.OwnWeights }).Apart > 0, $"fault caught: {name}: a region that favours its own solve disagrees with its neighbour");
        Expect(Differs(map, regions, fine, nine, plan with { Fault = BakeFault.Peeks }), $"fault caught: {name}: a solve that starts from a finished neighbour depends on the order");

        (int Cells, int Apart, int Corners, int Still, int Moved) Askers(RegionPlan asked)
        {
            var blend = new Blend(map, regions, fine, asked);
            var crossings = new Crossings(map, fine, asked.Limit);
            int count = 0, off = 0, corner = 0, fixedCells = 0, shifted = 0;
            foreach (var f in finished)
            {
                for (var c = 0; c < f.Cells.Length; c++)
                {
                    if (f.Row[c] > asked.Blend)
                    {
                        continue;
                    }

                    var sharing = blend.Needs(f.Region).Where(r => blend.WeightAt(r, f.Cells[c]) > 0).ToArray();
                    if (sharing.Length < 2)
                    {
                        continue;
                    }

                    count++;
                    corner += sharing.Length > 2 ? 1 : 0;
                    off += sharing.Select(r => BitConverter.DoubleToInt64Bits(blend.HeightAt(f.Cells[c], r, all))).Distinct().Count() > 1 ? 1 : 0;
                    var level = crossings.HeightAt(f.Cells[c], out var river);
                    if (river)
                    {
                        fixedCells++;
                        shifted += f.Height[c] == level || level <= map.SeaLevel ? 0 : 1;
                    }
                }
            }

            return (count, off, corner, fixedCells, shifted);
        }
    }

    public static string Hash(RegionResult[] results)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var r in results)
        {
            sha.AppendData(MemoryMarshal.AsBytes<int>(r.Cells));
            sha.AppendData(MemoryMarshal.AsBytes<double>(r.Height));
            sha.AppendData(MemoryMarshal.AsBytes<double>(r.Water));
            sha.AppendData(MemoryMarshal.AsBytes<int>(r.Receiver));
            sha.AppendData(MemoryMarshal.AsBytes<long>(r.Upstream));
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    /// <summary>Places found by rule, so nobody picks a kind one.</summary>
    public static IEnumerable<(string Name, int Coarse)> Places(CoarseMap map, Regions regions)
    {
        int river = -1, steep = -1, coast = -1, face = -1;
        double steepest = -1;
        for (var c = 0; c < map.Cells; c++)
        {
            if (map.Sea[c])
            {
                continue;
            }

            var to = map.Receiver[c];
            var crosses = regions.Of[to] != regions.Of[c];
            river = crosses && !map.Sea[to] && (river < 0 || map.Upstream[c] > map.Upstream[river]) ? c : river;
            coast = map.Sea[to] && (coast < 0 || map.Upstream[c] > map.Upstream[coast]) ? c : coast;
            face = map.Lattice.Face(to) != map.Lattice.Face(c) && (face < 0 || map.Upstream[c] > map.Upstream[face]) ? c : face;
            for (var k = c * Grid.Slots; k < (c * Grid.Slots) + 4; k++)
            {
                var n = map.Neighbour[k];
                if (!map.Sea[n] && regions.Of[n] != regions.Of[c] && Math.Abs(map.Filled[n] - map.Filled[c]) > steepest)
                {
                    steepest = Math.Abs(map.Filled[n] - map.Filled[c]);
                    steep = c;
                }
            }
        }

        // The cube's corner with the most land within four cells.
        int corner = -1, mostLand = 0;
        var n1 = map.Lattice.N;
        for (var k = 0; k < 24; k++)
        {
            int i = k % 2 == 0 ? 0 : n1 - 1, j = k / 2 % 2 == 0 ? 0 : n1 - 1;
            var land = 0;
            for (var y = 0; y < 4; y++)
            {
                for (var x = 0; x < 4; x++)
                {
                    land += map.Sea[map.Lattice.Cell(k / 4, i == 0 ? x : i - x, j == 0 ? y : j - y)] ? 0 : 1;
                }
            }

            if (land > mostLand)
            {
                (corner, mostLand) = (map.Lattice.Cell(k / 4, i, j), land);
            }
        }

        // Planted lakes, by the lowest number among each one's cells.
        var seen = new bool[map.Cells];
        for (var c = 0; c < map.Cells; c++)
        {
            if (!map.Lake[c] || seen[c])
            {
                continue;
            }

            var queue = new Queue<int>([c]);
            seen[c] = true;
            var cells = 0;
            while (queue.Count > 0)
            {
                var at = queue.Dequeue();
                cells++;
                for (var k = at * Grid.Slots; k < (at + 1) * Grid.Slots; k++)
                {
                    var n = map.Neighbour[k];
                    if (n >= 0 && map.Lake[n] && !seen[n])
                    {
                        seen[n] = true;
                        queue.Enqueue(n);
                    }
                }
            }

            yield return ($"planted lake of {cells} coarse cells", c);
        }

        foreach (var (name, cell) in new[] { ("largest river", river), ("steepest edge", steep), ("largest mouth", coast), ("cube edge", face), ("cube corner", corner) })
        {
            if (cell >= 0)
            {
                yield return (name, cell);
            }
        }
    }

    /// <summary>The region at a place and the eight that touch it most.</summary>
    public static int[] Nine(CoarseMap map, Regions regions, int place)
    {
        var home = regions.Of[place];
        var touch = new SortedDictionary<int, int>();
        foreach (var c in regions.Cells[home])
        {
            for (var k = c * Grid.Slots; k < (c + 1) * Grid.Slots; k++)
            {
                var n = map.Neighbour[k];
                if (n >= 0 && regions.Of[n] != home)
                {
                    touch[regions.Of[n]] = touch.GetValueOrDefault(regions.Of[n]) + 1;
                }
            }
        }

        return [home, .. touch.OrderByDescending(t => t.Value).ThenBy(t => t.Key).Take(8).Select(t => t.Key)];
    }
}
