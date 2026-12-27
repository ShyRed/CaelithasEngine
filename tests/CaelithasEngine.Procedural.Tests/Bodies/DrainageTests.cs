using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Bodies;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>
/// Where the water goes: from all land to the sea without a loop, over lakes that stand as high as the lowest way out, with
/// no drop lost, whatever way a cell lies on the cube and whatever the grid's own directions are.
/// </summary>
public sealed class DrainageTests
{
    // Real bodies and worse ground: noise in steps, so that heights and sills are equal all over.
    [Theory]
    [InlineData(16, 0.7, 0)]
    [InlineData(32, 0.7, 0)]
    [InlineData(32, 0.3, 0)]
    [InlineData(32, 0, 0)]
    [InlineData(16, 0.98, 0)]
    [InlineData(16, 1, 0)]
    [InlineData(32, 0.7, 400)]
    [InlineData(32, 0, 1500)]
    public void Water_FromAnyLand_ReachesTheSea_OverLakesAsHighAsTheirLowestSill(int size, double ocean, int steps)
    {
        for (var seed = 0UL; seed < 3; seed++)
        {
            // Before rivers wear it: with far more lakes.
            var body = SharedBodies.Through<HeightStage>(new BodyRecipe { Seed = seed, OceanShare = ocean }, size);
            var heights = body.Layer<float>("height").Values.ToArray();
            if (steps > 0)
            {
                heights = Array.ConvertAll(heights, height => MathF.Floor(height / steps) * steps);
            }

            var map = Drain(body.Grid, heights, seed);
            var name = $"Seed {seed}";
            var (grid, downstream, lake) = (map.Grid, map.Layer<byte>("downstream"), map.Layer<int>("lake"));
            var lakes = Lake.Of(map).ToDictionary(one => one.Id);
            var water = Array.ConvertAll(Enumerable.Range(0, grid.Count).ToArray(), cell => lake[cell] < 0 ? heights[cell] : lakes[lake[cell]].Level);
            var outlets = Outlets(grid, heights);

            // The same surface as a flood over every cell gives, visited in any order.
            var flood = Flood(grid, heights, [.. outlets], new Random((int)seed));
            for (var cell = 0; cell < grid.Count; cell++)
            {
                Expect(water[cell] == flood[cell], cell, "water as high as a flood stands");
                Expect(lake[cell] < 0 || heights[cell] < water[cell], cell, "water in the lake");
                Expect(outlets.Contains(cell) == (downstream[cell] == DrainageStage.Ends), cell, "water ends at outlets only");
            }

            // Dry ground looks at the water beside it, not at the floor beneath: it goes about where the surface falls most. The
            // factors against the grid's lines take at most half of a step's slope.
            var places = Array.ConvertAll(Enumerable.Range(0, grid.Count).ToArray(), grid.Direction);
            var surface = Array.ConvertAll(Enumerable.Range(0, grid.Count).ToArray(), cell => outlets.Contains(cell) ? Math.Max(0, water[cell]) : water[cell]);
            for (var cell = 0; cell < grid.Count; cell++)
            {
                if (lake[cell] < 0 && !outlets.Contains(cell))
                {
                    var steepest = Around(grid, cell).Max(other => Slope(cell, other));
                    Expect(Slope(cell, grid.Neighbour(cell, downstream[cell])) >= 0.45 * steepest, cell, "no slope beside it twice as steep");
                }
            }

            // The message is put together only on a failure: once a cell it would take most of the test's time.
            void Expect(bool holds, int cell, string what)
            {
                if (!holds)
                {
                    Assert.Fail($"{name}, cell {cell} at {heights[cell]} m: expected {what}.");
                }
            }

            double Slope(int cell, int other) => (surface[cell] - surface[other]) / double3.Distance(places[cell], places[other]);

            // Downhill on the water's surface all the way.
            for (var start = 0; start < grid.Count; start++)
            {
                var (cell, left) = (start, grid.Count);
                for (; downstream[cell] != DrainageStage.Ends; left--)
                {
                    var next = grid.Neighbour(cell, downstream[cell]);
                    Expect(next >= 0 && surface[next] <= surface[cell] && left > 0, cell, "a way down");
                    cell = next;
                }
            }

            // One lake is one piece with one way out.
            foreach (var group in Enumerable.Range(0, grid.Count).Where(cell => lake[cell] >= 0).GroupBy(cell => lake[cell]))
            {
                var one = lakes[group.Key];
                var cells = group.ToHashSet();
                Assert.Equal((cells.Min(), cells.Count, heights[one.Spill]), (one.Id, one.Cells, one.Level));
                Assert.Equal(cells.Count, Piece(grid, one.Id, cells.Contains).Count);
                Assert.Single(cells.Select(cell => grid.Neighbour(cell, downstream[cell])).Where(next => !cells.Contains(next)).Distinct());
                Assert.DoesNotContain(cells, cell => Around(grid, cell).Any(next => lake[next] >= 0 && lake[next] != one.Id));
            }
        }
    }

    // Whole areas, so nothing is lost to rounding: each cell holds its own and its donors'. Four threads give the same bits
    // again and again, and so does memory that other ground was routed in before.
    [Theory]
    [InlineData(0.7)]
    [InlineData(0)]
    public void Areas_AtTheOutlets_AreAllTheLand(double ocean)
    {
        var body = SharedBodies.Ground(new BodyRecipe { Seed = 3, OceanShare = ocean });
        var grid = body.Grid;
        var areas = Array.ConvertAll(Enumerable.Range(0, grid.Count).ToArray(), grid.Area);
        var drainage = new Drainage(grid, 3, new GenContext(new GenScratch(1 << 20)));
        var ground = body.Layer<float>("height").Memory;
        drainage.FindOutlets(ground);
        drainage.Route(ground);
        drainage.Accumulate(areas);

        var receivers = drainage.Receiver.ToArray();
        var expected = Array.ConvertAll(Enumerable.Range(0, grid.Count).ToArray(), cell => receivers[cell] == Drainage.Outlet ? 0 : areas[cell]);
        for (var cell = 0; cell < grid.Count; cell++)
        {
            if (receivers[cell] != Drainage.Outlet)
            {
                expected[receivers[cell]] += drainage.Drained.Span[cell];
            }
        }

        Assert.Equal(expected, drainage.Drained.ToArray());

        // Water takes the sea's surface for what it is, however deep the floor.
        var deeper = Array.ConvertAll(ground.ToArray(), height => height < 0 ? 10 * height : height);
        drainage.FindOutlets(deeper);
        drainage.Route(deeper);
        Assert.All(Enumerable.Range(0, grid.Count).Where(cell => Around(grid, cell).Append(cell).All(at => ground.Span[at] >= 0 || receivers[at] == Drainage.Outlet)), cell => Assert.Equal(receivers[cell], drainage.Receiver.Span[cell]));
        var land = Enumerable.Range(0, grid.Count).Where(cell => receivers[cell] != Drainage.Outlet).Sum(cell => areas[cell]);
        Assert.Equal(land, Enumerable.Range(0, grid.Count).Where(cell => receivers[cell] == Drainage.Outlet).Sum(cell => expected[cell]));

        using var pool = new GenerationPool(new GenerationPoolOptions { Threads = 4, TeamThreads = 4, Priority = ThreadPriority.Normal });
        var again = new RouteAgain(ground, areas);
        using var bakes = new BodyBakes(pool, null, null, null, [again], 16, 64);
        var bake = bakes.Request(new BodyRecipe());
        Eventually.Until(
            () =>
            {
                bakes.Integrate();
                return bake.State != BodyBakeState.Baking;
            },
            "the routing ends");
        Assert.Equal((20, 2), (again.Results.Count, again.Threads));
        Assert.All(again.Results, result => Assert.True(result.Receivers.AsSpan().SequenceEqual(receivers) && result.Drained.AsSpan().SequenceEqual(expected)));
    }

    // A round bowl 2,200 km wide on a cone of land. It is the same on a face, over an edge and over a corner of the cube.
    [Fact]
    public void Bowl_AnywhereOnTheCube_FillsToItsLowestSill()
    {
        const int Size = 128;
        var grid = BodyGrid.Whole(Size);
        double3[] middles = [new(1, 0, 0), Unit(new(1, 0.13, 0.21)), Unit(new(1, 1, 0.1)), Unit(new(1, 1, 1)), Unit(new(-1, 1, -1))];
        var filled = new List<(double Area, float Level, double Drained)>();
        foreach (var middle in middles)
        {
            var heights = new float[grid.Count];
            for (var cell = 0; cell < heights.Length; cell++)
            {
                // The floor at 200 m, the rim at 1,000 m, down to the sea outside.
                var away = double3.Distance(grid.Direction(cell), middle);
                heights[cell] = (float)(away < 0.17 ? 200 + (800 * away / 0.17) : 1_000 - (4_000 * (away - 0.17)));
            }

            var map = Drain(grid, heights, 1);
            var lake = Assert.Single(Lake.Of(map), one => one.Cells > 20);
            var (lakes, downstream) = (map.Layer<int>("lake"), map.Layer<byte>("downstream"));
            Assert.Equal(lake.Id, lakes[grid.CellAt(middle)]);
            var (area, inside) = (0.0, 0.0);
            for (var start = 0; start < grid.Count; start++)
            {
                var cell = start;
                while (downstream[cell] != DrainageStage.Ends && lakes[cell] != lake.Id)
                {
                    cell = grid.Neighbour(cell, downstream[cell]);
                }

                area += lakes[start] == lake.Id ? grid.Area(start) : 0;
                inside += lakes[cell] == lake.Id ? grid.Area(start) : 0;
            }

            filled.Add((area, lake.Level, inside));
        }

        Assert.InRange(filled.Min(one => one.Level), 850, 1_000);
        Assert.True(filled.Max(one => one.Level) - filled.Min(one => one.Level) < 60);
        Assert.InRange(filled.Min(one => one.Drained) / filled.Max(one => one.Drained), 0.93, 1);
        Assert.InRange(filled.Min(one => one.Area) / filled.Max(one => one.Area), 0.85, 1);
    }

    // A window that is told where water stands at its rim routes its inside as the whole body does, over a corner of the cube too.
    [Fact]
    public void Window_WithTheBodysWaterAtItsRim_RoutesLikeTheBody()
    {
        var body = SharedBodies.Bake(new BodyRecipe { Seed = 3 });
        var (grid, ground, context) = (body.Grid, body.Layer<float>("height"), new GenContext(new GenScratch(1 << 20)));
        var whole = new Drainage(grid, 5, context);
        whole.FindOutlets(ground.Memory);
        whole.Route(ground.Memory);
        var (inside, alike) = (0, 0);
        for (var face = 0; face < 6; face++)
        {
            var window = BodyGrid.Window(64, face, 0, 0, 32, 12);
            var (height, level) = (new float[window.Count], new float[window.Count]);
            for (var cell = 0; cell < height.Length; cell++)
            {
                var number = window.BodyCell(cell);
                height[cell] = number < 0 ? 0 : ground[number];
                var isRim = cell % window.Side is 0 or 55 || cell / window.Side is 0 or 55;
                level[cell] = number < 0 || (!isRim && !whole.IsOutlet(number)) ? float.NaN : whole.Water.Span[number];
            }

            var part = new Drainage(window, 5, context);
            part.HoldOutlets(level);
            part.Route(height);
            foreach (var cell in part.LandCells.Span)
            {
                var number = window.BodyCell(cell);
                (inside, alike) = (inside + 1, alike + (whole.Receiver.Span[number] == window.BodyCell(part.Receiver.Span[cell]) && whole.Water.Span[number] == part.Water.Span[cell] ? 1 : 0));
            }
        }

        // Not in a lake that the rim cuts through: there water ends at the rim.
        Assert.True(inside > 3_000 && alike > 0.99 * inside, $"{alike} of {inside} cells alike.");
    }

    // Smooth ground that falls one way: over a patch the water runs that way too, on faces, at edges and near corners. The
    // plain steepest neighbour is off by up to half of the 45 degrees between two of them, and more where cells are skewed.
    [Fact]
    public void EvenSlope_AnyDirection_LeadsStraightDown_NotAlongTheGrid()
    {
        const int Size = 128;
        var grid = BodyGrid.Whole(Size);
        var drainage = new Drainage(grid, 7, new GenContext(new GenScratch(1 << 20)));
        double3[] poles = [Unit(new(0.2, 0.3, 1)), Unit(new(1, 0.45, -0.2)), Unit(new(-0.5, 1, 0.7)), Unit(new(0.7, -0.6, 0.1)), Unit(new(0, 0, 1))];
        var (ours, plain, atEdges) = (new List<double>(), new List<double>(), new List<double>());
        var places = Array.ConvertAll(Enumerable.Range(0, grid.Count).ToArray(), grid.Direction);
        drainage.FindOutlets(new float[grid.Count]);
        foreach (var pole in poles)
        {
            var heights = Array.ConvertAll(Enumerable.Range(0, grid.Count).ToArray(), cell => (float)(5_000 * (1 + double3.Dot(places[cell], pole))));
            drainage.Route(heights);
            var patches = new Dictionary<int, (double3 Ours, double3 Plain, double3 Down, int Cells)>();
            var edges = new Dictionary<int, (double3 Ours, double3 Down, int Cells)>();
            for (var cell = 0; cell < grid.Count; cell++)
            {
                var here = places[cell];
                var down = (here * double3.Dot(here, pole)) - pole;
                if (drainage.Receiver.Span[cell] < 0 || double3.Dot(down, down) < 0.1)
                {
                    continue; // too near the poles, where down turns within a patch
                }

                var (column, row) = (cell % Size, cell / Size % Size);
                if (column is 0 or Size - 1 || row is 0 or Size - 1)
                {
                    // Half of a face's edge: the grid's lines bend there, and it must not show.
                    var side = column == 0 ? 0 : column == Size - 1 ? 1 : row == 0 ? 2 : 3;
                    var edge = (cell / (Size * Size) * 8) + (side * 2) + ((side < 2 ? row : column) < Size / 2 ? 0 : 1);
                    var along = edges.GetValueOrDefault(edge);
                    edges[edge] = (along.Ours + (places[drainage.Receiver.Span[cell]] - here), along.Down + down, along.Cells + 1);
                }

                var steepest = Around(grid, cell).MaxBy(other => (heights[cell] - heights[other]) / double3.Distance(here, places[other]));
                var patch = (cell / (Size * Size) * 64) + (cell / Size % Size / 16 * 8) + (cell % Size / 16);
                var sum = patches.GetValueOrDefault(patch);
                patches[patch] = (sum.Ours + (places[drainage.Receiver.Span[cell]] - here), sum.Plain + (places[steepest] - here), sum.Down + down, sum.Cells + 1);
            }

            var whole = patches.Values.Where(patch => patch.Cells == 256).ToArray();
            atEdges.AddRange(edges.Values.Where(edge => edge.Cells >= 60).Select(edge => Degrees(edge.Ours, edge.Down)));
            ours.AddRange(whole.Select(patch => Degrees(patch.Ours, patch.Down)));
            plain.AddRange(whole.Select(patch => Degrees(patch.Plain, patch.Down)));
        }

        // Over a patch's 256 cells chance alone is good for some 1.4 degrees, and for four times that in the worst of 1,500.
        Assert.True(plain.Average() > 8 && plain.Max() > 20, $"The control: {plain.Average():F1} degrees, {plain.Max():F1} at most.");
        Assert.True(atEdges.Average() < 3.2, $"{atEdges.Average():F1} degrees off along the cube's edges.");
        Assert.True(ours.Average() < 1.8 && ours.Max() < 7, $"{ours.Average():F1} degrees off the slope, {ours.Max():F1} at most.");
    }

    private static BodyMap Drain(BodyGrid grid, float[] heights, Seed seed)
    {
        var ground = new BodyMap(grid, [new BodyLayer<float>("height", heights)]);
        var stage = new DrainageStage();
        var recipe = new BodyStageRecipe { Work = stage.For(new BodyInput(new BodyRecipe { Seed = seed })), Size = grid.Size, BeforeKey = 0, CoarserKey = 0, Before = ground };
        return ground.With(new BodyStageGenerator(stage).Generate(recipe, new GenContext(new GenScratch(1 << 20))));
    }

    // The largest piece of sea, and every other larger than the Caspian on Earth; else the lowest cell.
    private static HashSet<int> Outlets(BodyGrid grid, float[] heights)
    {
        var pieces = new List<HashSet<int>>();
        for (var cell = 0; cell < grid.Count; cell++)
        {
            if (heights[cell] < 0 && !pieces.Any(piece => piece.Contains(cell)))
            {
                pieces.Add(Piece(grid, cell, other => heights[other] < 0));
            }
        }

        double Area(HashSet<int> piece) => piece.Sum(cell => grid.Area(cell)) / (double)(1L << 40);
        return pieces.Count == 0 ? [Array.IndexOf(heights, heights.Min())]
            : pieces.Exists(piece => Area(piece) >= 0.01) ? [.. pieces.Where(piece => Area(piece) >= 0.01).SelectMany(piece => piece)]
            : pieces.MaxBy(Area)!;
    }

    // The level water stands at when it rises from the outlets: the plain way, cell by cell.
    private static float[] Flood(BodyGrid grid, float[] heights, int[] outlets, Random random)
    {
        var level = new float[grid.Count];
        Array.Fill(level, float.NaN);
        var open = new PriorityQueue<int, (float, int)>();
        random.Shuffle(outlets);
        foreach (var cell in outlets)
        {
            level[cell] = heights[cell];
            open.Enqueue(cell, (level[cell], random.Next()));
        }

        while (open.TryDequeue(out var cell, out _))
        {
            foreach (var other in Around(grid, cell).Where(other => float.IsNaN(level[other])))
            {
                level[other] = Math.Max(heights[other], level[cell]);
                open.Enqueue(other, (level[other], random.Next()));
            }
        }

        return level;
    }

    private static HashSet<int> Piece(BodyGrid grid, int start, Func<int, bool> belongs)
    {
        var (piece, open) = (new HashSet<int> { start }, new Stack<int>([start]));
        while (open.TryPop(out var cell))
        {
            foreach (var other in Around(grid, cell).Where(other => belongs(other) && piece.Add(other)))
            {
                open.Push(other);
            }
        }

        return piece;
    }

    private static IEnumerable<int> Around(BodyGrid grid, int cell) =>
        Enumerable.Range(0, BodyGrid.Slots).Select(slot => grid.Neighbour(cell, slot)).Where(other => other >= 0);

    private static double3 Unit(double3 v) => v / double3.Distance(v, new double3(0, 0, 0));

    /// <summary>Routes other ground first, then the same again and again, on the pool's threads.</summary>
    private sealed class RouteAgain(ReadOnlyMemory<float> ground, long[] areas) : BodyStage<DrainageParameters>
    {
        public List<(int[] Receivers, long[] Drained)> Results { get; } = [];

        public int Threads { get; private set; }

        public override string Id => "again";

        public override int Version => 1;

        protected override DrainageParameters Read(BodyInput body) => new(3);

        protected override BodyMap Run(DrainageParameters parameters, BodyStageInput input, GenContext context)
        {
            if (input.Grid.Count == areas.Length)
            {
                // Two chunks that wait for each other: without a second thread in the team this never ends.
                using var met = new CountdownEvent(2);
                var threads = new int[2];
                context.For(2, 1, (from, _) =>
                {
                    threads[from] = Environment.CurrentManagedThreadId;
                    met.Signal();
                    met.Wait(TestContext.Current.CancellationToken);
                });
                Threads = threads.Distinct().Count();
                var drainage = new Drainage(input.Grid, parameters.Seed, context);
                var other = Array.ConvertAll(ground.ToArray(), height => -height);
                drainage.FindOutlets(other);
                drainage.Route(other);
                drainage.Accumulate(areas);
                drainage.FindOutlets(ground);
                for (var pass = 0; pass < 20; pass++)
                {
                    drainage.Route(ground);
                    drainage.Accumulate(areas);
                    Results.Add((drainage.Receiver.ToArray(), drainage.Drained.ToArray()));
                }
            }

            return new BodyMap(input.Grid);
        }
    }

    private static double Degrees(double3 a, double3 b) =>
        2 * DetMath.Asin(Math.Min(1, double3.Distance(Unit(a), Unit(b)) / 2)) * 180 / Math.PI;
}
