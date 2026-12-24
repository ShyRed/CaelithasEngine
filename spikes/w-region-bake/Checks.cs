using Brutal.Numerics;

namespace WBakeCost;

/// <summary>Whether each stage does its job, on bodies small enough to check by brute force.</summary>
internal static class Checks
{
    private static int _failed;

    public static int Run()
    {
        _failed = 0;
        using var one = new Team(1, ThreadPriority.Normal);
        using var many = new Team(7, ThreadPriority.Normal);
        foreach (var n in new[] { 8, 16, 32 })
        {
            CheckGrid(new Grid(n, many));
        }

        foreach (var seed in new ulong[] { 1, 2, 3, 4 })
        {
            foreach (var share in new[] { 0, 0.3, 0.7, 0.98, 1 })
            {
                CheckDrainage(new Body(seed, share), 16, many);
                CheckDrainage(new Body(seed, share), 32, many);
            }
        }

        CheckPlateaus(many);
        CheckMixedOutlets(many);
        CheckSteadySlope(one);
        CheckOvertakenDonor(one);
        CheckDrainingLake(one);
        CheckEnergy(one);
        CheckMoisture(many);
        CheckRefine(many);
        CheckDryClimate(many);
        CheckThreads();
        Console.WriteLine(_failed == 0 ? "All checks passed." : $"{_failed} checks FAILED.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Expect(bool ok, string what)
    {
        if (!ok)
        {
            _failed++;
        }

        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    }

    private static void CheckGrid(Grid grid)
    {
        var symmetric = true;
        var missing = 0;
        long area = 0;
        var antisymmetric = true;
        var near = true;
        for (var c = 0; c < grid.Cells; c++)
        {
            area += grid.Area[c];
            var seen = new HashSet<int>();
            for (var k = 0; k < Grid.Slots; k++)
            {
                var n = grid.Neighbour[(c * Grid.Slots) + k];
                if (n < 0)
                {
                    missing++;
                    continue;
                }

                near &= n != c && seen.Add(n) && 1 / grid.InverseDistance[(c * Grid.Slots) + k] < 4.0 / grid.N;
                var back = Array.IndexOf(grid.Neighbour, c, n * Grid.Slots, Grid.Slots);
                symmetric &= back >= 0 && (back - (n * Grid.Slots) < 4) == (k < 4);
                if (k < 4 && back >= 0)
                {
                    var e = (c * 4) + k;
                    var o = (n * 4) + back - (n * Grid.Slots);
                    antisymmetric &= grid.EdgeEast[e] == -grid.EdgeEast[o] && grid.EdgeNorth[e] == -grid.EdgeNorth[o]
                        && grid.EdgeLatitude[e] == grid.EdgeLatitude[o];
                }
            }
        }

        Expect(symmetric && near, $"{grid.N}²: neighbours are mutual, distinct and close");
        Expect(missing == 24, $"{grid.N}²: 24 cells lack a diagonal ({missing})");
        Expect(antisymmetric, $"{grid.N}²: an edge is the exact opposite from its other side");
        Expect(Math.Abs((area / Grid.UnitsPerSphere) - 1) < 1e-6, $"{grid.N}²: areas make a sphere ({area / Grid.UnitsPerSphere:R})");
    }

    private static void CheckDrainage(Body body, int n, Team team)
    {
        var name = $"seed {body.Seed}, sea {body.OceanShare}, {n}²";
        var results = new List<string>();
        foreach (var (flood, split) in new[] { (FloodKind.Heap, false), (FloodKind.Basins, false), (FloodKind.Basins, true) })
        {
            var ok = true;
            var bake = new Bake(body, new Plan([(n, 12)], 1e6, 8, flood, split), team)
            {
                AfterStep = (level, _) => ok &= Sound(level),
            };
            bake.Run();
            if (n == 16)
            {
                var brute = BruteFill(bake.Finest.Drainage, bake.Finest.Grid);
                ok &= bake.Finest.Drainage.Land.All(c => brute[c] == bake.Finest.Drainage.Filled[c]);
            }

            Expect(ok && Sound(bake.Finest), $"{name}, {flood}, split {split}: fill, flow and sums hold after every step");
            results.Add(string.Join(' ', bake.Hashes()));
        }

        Expect(results[0] == results[1] && results[1] == results[2], $"{name}: both floods and both splits give equal bits");
        var sea = 0L;
        var finest = new Bake(body, new Plan([(n, 0)], 1e6, 1, FloodKind.Basins, true), team);
        finest.Run();
        long all = 0;
        for (var c = 0; c < finest.Finest.Grid.Cells; c++)
        {
            all += finest.Finest.Grid.Area[c];
            sea += finest.Finest.Drainage.Sea[c] ? finest.Finest.Grid.Area[c] : 0;
        }

        Expect(Math.Abs(((double)sea / all) - body.OceanShare) < 8.0 / finest.Finest.Grid.Cells, $"{name}: the sea covers what was asked ({(double)sea / all:F4})");
    }

    // Everything that must hold after any step, checked the slow way. Height and Water are newer than Filled after a
    // step, so the brute force only runs when the drainage belongs to the heights: at the end, and it is told by Filled.
    private static bool Sound(Level level)
    {
        var d = level.Drainage;
        var grid = level.Grid;
        long arrived = 0, fell = 0;
        foreach (var c in d.Land)
        {
            fell += level.Runoff[c];
            var steps = 0;
            var at = c;
            while (!d.Sea[at] && steps <= d.Land.Length)
            {
                var r = d.Receiver[at];
                if (r < 0 || d.Filled[r] > d.Filled[at] || d.Water[r] > d.Water[at] || Array.IndexOf(grid.Neighbour, r, at * Grid.Slots, Grid.Slots) < 0)
                {
                    return Fail($"receiver of {at}");
                }

                at = r;
                steps++;
            }

            if (steps > d.Land.Length)
            {
                return Fail($"loop from {c}");
            }

            if (!double.IsFinite(d.Height[c]) || d.Upstream[c] < level.Runoff[c])
            {
                return Fail($"value at {c}");
            }

            arrived += d.Sea[d.Receiver[c]] ? d.Upstream[c] : 0;
        }

        return arrived == fell || Fail($"{arrived} arrived of {fell}");
    }

    private static bool Fail(string what)
    {
        Console.WriteLine("     " + what);
        return false;
    }

    // The lowest highest point of any path to an outlet, by relaxing until nothing changes.
    private static double[] BruteFill(Drainage d, Grid grid)
    {
        var level = new double[grid.Cells];
        for (var c = 0; c < grid.Cells; c++)
        {
            level[c] = d.Sea[c] ? d.Height[c] : double.PositiveInfinity;
        }

        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var c in d.Land)
            {
                for (var k = 0; k < Grid.Slots; k++)
                {
                    var n = grid.Neighbour[(c * Grid.Slots) + k];
                    if (n >= 0 && Math.Max(d.Height[c], level[n]) < level[c])
                    {
                        level[c] = Math.Max(d.Height[c], level[n]);
                        changed = true;
                    }
                }
            }
        }

        return level;
    }

    private static void CheckPlateaus(Team team)
    {
        // Heights of a few whole numbers only: plateaus, equal sills and level lakes everywhere.
        var grid = new Grid(16, team);
        var random = new Random(5);
        var brute = true;
        var equal = true;
        var sound = true;
        var steepest = true;
        for (var round = 0; round < 60; round++)
        {
            var height = new double[grid.Cells];
            for (var c = 0; c < height.Length; c++)
            {
                height[c] = random.Next(round % 5 == 0 ? 2 : 6) + (round % 7 == 3 ? random.NextDouble() : 0);
            }

            var seaLevel = (round % 3) switch { 0 => double.NegativeInfinity, 1 => 0, _ => 1 };
            var runoff = new long[grid.Cells];
            Array.Fill(runoff, 1);
            int[]? receivers = null;
            foreach (var kind in new[] { FloodKind.Heap, FloodKind.Basins })
            {
                var d = new Drainage(grid) { SplitTrunks = kind == FloodKind.Basins };
                d.Start(height, seaLevel);
                for (var again = 0; again < 2; again++)
                {
                    d.Flood(team, kind);
                    d.Route(team);
                    d.Accumulate(team, runoff);
                }

                var fill = BruteFill(d, grid);
                foreach (var c in d.Land)
                {
                    brute &= fill[c] == d.Filled[c];
                    var best = 0.0;
                    for (var k = 0; k < Grid.Slots; k++)
                    {
                        var n = grid.Neighbour[(c * Grid.Slots) + k];
                        best = n < 0 ? best : Math.Max(best, (d.Filled[c] - d.Filled[n]) * grid.InverseDistance[(c * Grid.Slots) + k]);
                    }

                    var slot = Array.IndexOf(grid.Neighbour, d.Receiver[c], c * Grid.Slots, Grid.Slots);
                    steepest &= slot >= 0 && (d.Filled[c] - d.Filled[d.Receiver[c]]) * grid.InverseDistance[slot] == best;
                }

                long arrived = 0;
                foreach (var c in d.Land)
                {
                    arrived += d.Sea[d.Receiver[c]] ? d.Upstream[c] : 0;
                    var steps = 0;
                    for (var at = c; !d.Sea[at]; at = d.Receiver[at])
                    {
                        if (++steps > grid.Cells)
                        {
                            sound = false;
                            break;
                        }
                    }
                }

                sound &= arrived == d.Land.Length;
                equal &= receivers is null || receivers.AsSpan().SequenceEqual(d.Receiver);
                receivers = (int[])d.Receiver.Clone();
            }
        }

        Expect(brute, "plateaus: the filled surface equals the brute-force one, both floods");
        Expect(steepest, "plateaus: every receiver is the steepest way down");
        Expect(sound, "plateaus: no loops, and all water arrives");
        Expect(equal, "plateaus: both floods route alike over equal sills");
    }

    // Outlets at many levels, some of them above the ground beside them, on parts of a grid with holes in it.
    private static void CheckMixedOutlets(Team team)
    {
        var lattice = new Lattice(16);
        var random = new Random(9);
        bool brute = true, equal = true, sound = true, falls = true;
        var under = 0;
        for (var round = 0; round < 60; round++)
        {
            // The holes are thin, so everything stays connected or holds an outlet of its own.
            var ids = Enumerable.Range(0, lattice.Cells).Where(c => c % 16 % 5 != 2 || c / 16 % 3 == 0).ToArray();
            var grid = new Grid(lattice, ids);
            var height = Array.ConvertAll(ids, _ => (double)random.Next(12) + (round % 2 == 0 ? random.NextDouble() : 0));
            var outlet = Array.ConvertAll(ids, _ => random.Next(30) == 0);
            outlet[0] = true;
            var runoff = new long[ids.Length];
            Array.Fill(runoff, 1);
            int[]? receivers = null;
            foreach (var kind in new[] { FloodKind.Heap, FloodKind.Basins })
            {
                var d = new Drainage(grid) { SplitTrunks = kind == FloodKind.Basins };
                d.Start(Array.ConvertAll(height, h => 20 - h), 5.0); // used memory
                d.Flood(team, kind);
                d.Route(team);
                d.Accumulate(team, runoff);
                d.Start(height, outlet);
                d.Flood(team, kind);
                d.Route(team);
                d.Accumulate(team, runoff);
                var fill = BruteFill(d, grid);
                long arrived = 0;
                foreach (var c in d.Land)
                {
                    brute &= fill[c] == d.Filled[c];
                    falls &= d.Receiver[c] >= 0 && d.Filled[d.Receiver[c]] <= d.Filled[c];
                    under += d.Sea[d.Receiver[c]] && height[d.Receiver[c]] > height[c] ? 1 : 0;
                    arrived += d.Sea[d.Receiver[c]] ? d.Upstream[c] : 0;
                }

                sound &= arrived == d.Land.Length;
                equal &= receivers is null || receivers.AsSpan().SequenceEqual(d.Receiver);
                receivers = (int[])d.Receiver.Clone();
            }
        }

        Expect(brute, "outlets at many levels: the filled surface equals the brute-force one, both floods");
        Expect(falls && sound, $"outlets at many levels: water falls and all of it arrives ({under} cells drowned by a higher outlet)");
        Expect(equal, "outlets at many levels: both floods route alike");
    }

    // One outlet, equal uplift and rain: the slope each cell settles at is uplift / (k √A).
    private static void CheckSteadySlope(Team team)
    {
        var grid = new Grid(16, team);
        var d = new Drainage(grid);
        var height = new double[grid.Cells];
        for (var c = 0; c < height.Length; c++)
        {
            height[c] = 1 + grid.Direction[c].Z + (0.01 * (c % 7));
        }

        d.Start(height, double.NegativeInfinity);
        var runoff = Array.ConvertAll(grid.Area, a => (long)a);
        var uplift = new double[grid.Cells];
        Array.Fill(uplift, 1e-4);
        const double Strength = 1e-9;
        for (var s = 0; s < 4000; s++)
        {
            Step(d, team, runoff, uplift, 1e6, Strength);
        }

        var worst = 0.0;
        foreach (var c in d.Land)
        {
            var slot = Array.IndexOf(grid.Neighbour, d.Receiver[c], c * Grid.Slots, Grid.Slots);
            var slope = (d.Height[c] - d.Height[d.Receiver[c]]) * grid.InverseDistance[slot];
            worst = Math.Max(worst, Math.Abs((slope * Strength * Math.Sqrt(d.Upstream[c]) / 1e-4) - 1));
        }

        Expect(worst < 0.01, $"steady state: slope follows uplift / (k √A), worst error {worst:P3}");
    }

    private static void Step(Drainage d, Team team, long[] runoff, double[] uplift, double years, double strength)
    {
        d.Flood(team, FloodKind.Basins);
        d.Route(team);
        d.Accumulate(team, runoff);
        d.Incise(team, uplift, years, strength);
    }

    // Ground that rises fast downstream of ground that doesn't: the donor must end as a lake, not below its receiver.
    private static void CheckOvertakenDonor(Team team)
    {
        var grid = new Grid(16, team);
        var d = new Drainage(grid);
        var height = Array.ConvertAll(grid.Direction, p => 1000 + (900 * p.Z));
        var uplift = Array.ConvertAll(grid.Direction, p => p.Z is > -0.2 and < 0.2 ? 5e-3 : 0);
        d.Start(height, double.NegativeInfinity);
        var ok = true;
        var lakes = 0;
        for (var s = 0; s < 20; s++)
        {
            Step(d, team, Array.ConvertAll(grid.Area, a => (long)a), uplift, 1e6, 1e-9);
            foreach (var c in d.Land)
            {
                ok &= d.Water[c] >= d.Water[d.Receiver[c]] && d.Water[c] >= d.Height[c];
                lakes += d.Water[c] > d.Height[c] ? 1 : 0;
            }
        }

        Expect(ok && lakes > 0, $"a rising barrier dams its rivers, and no surface lies below its receiver's ({lakes} lake cells over 20 steps)");
    }

    private static void CheckDrainingLake(Team team)
    {
        var grid = new Grid(16, team);
        var d = new Drainage(grid);

        // A bowl around +Z inside a ring of hills; the outlet is at −Z.
        var height = Array.ConvertAll(grid.Direction, p => p.Z > 0.6 ? 500 - (400 * (p.Z - 0.6)) : 300 + (200 * p.Z / 0.6));
        d.Start(height, double.NegativeInfinity);
        var runoff = Array.ConvertAll(grid.Area, a => (long)a);
        var before = 0;
        var levels = new List<double>();
        var top = Array.FindIndex(grid.Direction, p => p.Z > 0.99);
        for (var s = 0; s < 400; s++)
        {
            Step(d, team, runoff, new double[grid.Cells], 1e6, 1e-12);
            levels.Add(d.Water[top]);
            before = s == 0 ? d.Land.Count(c => d.Water[c] > d.Height[c]) : before;
        }

        var after = d.Land.Count(c => d.Water[c] > d.Height[c]);
        var falls = true;
        for (var s = 1; s < levels.Count; s++)
        {
            falls &= levels[s] <= levels[s - 1];
        }

        Expect(before > 10 && after < before && falls, $"a lake's level follows its outlet down and its floor emerges ({before} to {after} cells)");
    }

    private static void CheckEnergy(Team team)
    {
        var bake = new Bake(new Body(1, 0.7), new Plan([(32, 0)], 1e6, 1, FloodKind.Basins, true), team);
        bake.Run();
        var heat = bake.Finest.Heat;
        var warmest = heat.Mean.Max();
        var pole = Math.Min(heat.Mean[0], heat.Mean[^1]);
        Expect(warmest is > 22 and < 34 && pole is < -5 and > -60, $"Earth's light gives {warmest:F1} °C at most and {pole:F1} °C at a pole");
        Expect(heat.Sine[150] * heat.Sine[30] < 0, "the hemispheres' seasons are opposite");
    }

    private static void CheckMoisture(Team team)
    {
        // A sea with one long ridge across a steady west wind.
        var grid = new Grid(64, team);
        var heat = new EnergyBalance();
        var height = new double[grid.Cells];
        var windward = new List<int>();
        var lee = new List<int>();
        for (var c = 0; c < grid.Cells; c++)
        {
            var p = grid.Direction[c];
            var land = p.X > 0.7 && Math.Abs(p.Z) < 0.4;
            height[c] = land ? 100 + (3000 * Math.Max(0, 1 - (Math.Abs(p.Y) / 0.15))) : -1000;
            if (land && Math.Abs(p.Z) < 0.2)
            {
                if (p.Y is > -0.15 and < -0.03)
                {
                    windward.Add(c);
                }
                else if (p.Y is > 0.1 and < 0.3)
                {
                    lee.Add(c);
                }
            }
        }

        heat.Run(grid, height, 0);
        var ridge = new Moisture(grid) { UniformWind = 8 };
        ridge.Run(team, height, 0, heat, 6_371_000, 200, true);
        double wet = windward.Average(c => ridge.Rain[c]), dry = lee.Average(c => ridge.Rain[c]);
        Expect(wet > 2 * dry, $"rain shadow: {wet:F0} mm a year before the ridge, {dry:F0} mm behind it");
        Expect(Math.Abs(ridge.Imbalance) < 1e-9, $"settled sweeps conserve water (left over: {ridge.Imbalance:E1})");
    }

    private static void CheckThreads()
    {
        string? first = null;
        var equal = true;
        foreach (var threads in new[] { 1, 3, 4, 8, 15 })
        {
            using var team = new Team(threads, ThreadPriority.Normal);
            var bake = new Bake(new Body(7, 0.7), new Plan([(32, 10), (128, 6)], 1e6, 8, FloodKind.Basins, true), team);
            for (var again = 0; again < 2; again++)
            {
                bake.Run();
                var hashes = string.Join(' ', bake.Hashes());
                first ??= hashes;
                equal &= first == hashes;
            }
        }

        Expect(equal, "1, 3, 4, 8 and 15 threads give equal bits in every stage, on new and on used memory");
    }

    private static void CheckRefine(Team team)
    {
        Grid coarse = new(16, team), fine = new(64, team);
        var result = new double[fine.Cells];
        Refine.Field(coarse, Array.ConvertAll(coarse.Direction, p => (2 * p.X) - p.Y + (3 * p.Z)), fine, result, team);
        var worst = 0.0;
        for (var c = 0; c < fine.Cells; c++)
        {
            var p = fine.Direction[c];
            worst = Math.Max(worst, Math.Abs(result[c] - ((2 * p.X) - p.Y + (3 * p.Z))));
        }

        // A coarse cell spans about 0.1 and the field changes by up to 3.7 a unit: a wrong neighbour is off by 0.3 or more.
        Expect(worst < 0.1, $"refining follows a smooth field over edges and corners, worst {worst:F3} of ±3.7");
    }

    private static void CheckDryClimate(Team team)
    {
        var bake = new Bake(new Body(2, 0), new Plan([(32, 0)], 1e6, 64, FloodKind.Basins, null), team);
        bake.Run();
        var rain = bake.Finest.Moisture!.Rain;
        Expect(rain.All(double.IsFinite) && rain.Max() > 1, $"a body without sea has finite, uneven rain (at most {rain.Max():F0} mm a year)");
    }
}
