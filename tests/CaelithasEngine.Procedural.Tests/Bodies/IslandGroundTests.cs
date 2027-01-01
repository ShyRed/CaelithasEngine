using Brutal.Numerics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>An archipelago as it is seen and stood on: as much land as asked for, as high as asked for, in the sea and nowhere else, and honest
/// to who draws it.</summary>
public sealed class IslandGroundTests
{
    // Whatever is set besides, the share of land is the one asked for. Light follows the heights, Bounds hold for every sample, and a grid misses
    // no more than is said, or an island would be left out or drawn as a lump.
    [Theory]
    [InlineData("even", 6_371_000, false)]
    [InlineData("high among low", 6_371_000, false, Traits = ["Category", "Slow"])]
    [InlineData("clumps", 1_000_000, false)]
    [InlineData("high among low", 6_371_000, true)]
    [InlineData("skerries", 6_371_000, true, Traits = ["Category", "Slow"])]
    public void Archipelago_OfAnyShape_HasTheLandAskedFor_WithinWhatIsSaid(string name, double radius, bool hasRivers)
    {
        var shape = name switch { "even" => IslandShape.Even, "clumps" => IslandShape.Clumps with { Land = 0.35 }, "skerries" => IslandShape.Skerries, _ => IslandShape.HighAmongLow };
        var size = radius / 6_371_000;
        var plain = new BodyRecipe { Seed = 5, Radius = radius, MeanTemperature = 288, Valleys = hasRivers ? 1 : 0 };
        var pin = InOpenSea(SharedBodies.Bake(plain)) with { Width = 1_200_000 * size };
        var recipe = plain with { Landforms = new Landforms { Pins = [pin], Islands = shape } };
        var middle = PlaceOf(pin);
        using var launch = new BodyRegionsTests.Launch();
        var (surface, bare) = (Ground(recipe, 0), Ground(plain, 12));

        // Over some hundred kilometres, where the archipelago is whole.
        var heights = Enumerable.Range(0, 20_000).Select(k => surface(NodeAt(12)).Sample(Beside(k * 2.399963, 120_000 * size * Math.Sqrt(k / 20_000.0))).Height).ToArray();
        var before = Enumerable.Range(0, 400).Max(k => bare(NodeAt(12)).Sample(Beside(k * 2.399963, 120_000 * size * Math.Sqrt(k / 400.0))).Height);
        var (land, top) = (heights.Count(height => height > 0) / 20_000.0, heights.Max());
        TestContext.Current.TestOutputHelper?.WriteLine($"{name}: {land:P1} of it is land, up to {top:F0} m, where the sea was {-before:F0} m deep or more.");
        Assert.True(before < 0, $"Land up to {before:F0} m stood there before.");
        Assert.InRange(land, shape.Land - 0.07, shape.Land + 0.07);
        // The map calls all of it sea. Who stands on an island stands on land all the same.
        for (var k = 0; k < 200; k++)
        {
            var place = Beside(k * 2.399963, 120_000 * size * Math.Sqrt(k / 200.0));
            var (height, covered) = (surface(NodeAt(12)).Sample(place).Height, surface(NodeAt(12)).SampleClass(place)!);
            Assert.True(height < 0 == (covered.Liquid == SurfaceLiquid.Sea), $"{covered.Name} at {height:F1} m.");
        }

        var usual = 350 * size * shape.Height;
        Assert.InRange(top, 0.5 * usual, 2.2 * usual);

        var random = new Random(3);
        var chunk = new SurfaceChunk();
        var (over, crooked, all, straight, walls, climbs, edges, hangs) = (0, 0, 0, 0, 0, 0, 0, 0);
        for (var n = 0; n < 48; n++)
        {
            var node = CubeSphere.NodeAt(Beside(random.NextDouble() * 6.28, 120_000 * size * Math.Sqrt(random.NextDouble())), hasRivers ? 6 + (n % 12) : n % 18);
            var ground = surface(node);
            ground.Build(node, chunk);
            var (bounds, error) = (ground.Bounds(node), ground.NodeError(node, node.Level));
            Assert.All(chunk.Heights.ToArray(), height => Assert.InRange(height, bounds.Min, bounds.Max));
            NodeBoundsLimit.Holds(node, radius, bounds);
            for (var m = 0; m < 100; m++)
            {
                var (i, j) = (random.Next(SurfaceChunk.Quads), random.Next(SurfaceChunk.Quads));
                var drawn = (chunk.Points[SurfaceChunk.IndexOf(i, j)] + chunk.Points[SurfaceChunk.IndexOf(i + 1, j + 1)]) * 0.5;
                var direction = CubeSphere.LatticeDirection(node, (2 * i) + 1, (2 * j) + 1, 2 * SurfaceChunk.Quads);
                over += double3.Distance(drawn, direction * (radius + ground.Sample(direction).Height)) <= error ? 0 : 1;
                all++;
                if (node.Level > 13)
                {
                    crooked += Tilt(ground, direction) < 0.03 ? 0 : 1;
                    straight++;
                }
            }
        }

        // Cliffs are what a grid misses most of, and only a few Nodes at a shore show it.
        var shores = Enumerable.Range(0, heights.Length).Where(k => heights[k] is > 0 and < 12).ToArray();
        for (var n = 0; n < 60; n++)
        {
            var k = shores[n * shores.Length / 60];
            Look(CubeSphere.NodeAt(Beside(k * 2.399963, 120_000 * size * Math.Sqrt(k / 20_000.0)), 14 + (n % 3)));

            // Nor does the look of the sea's floor climb them: where the next point stands high over the water, one under it is of the wall's class.
            chunk.BuildLiquid(surface(chunk.Node));
            chunk.BuildClasses(surface(chunk.Node));
            for (var at = 0; at < SurfaceChunk.Quads * SurfaceChunk.Quads; at++)
            {
                var (i, j) = (at % SurfaceChunk.Quads, at / SurfaceChunk.Quads);
                var (low, high) = (chunk.Heights[SurfaceChunk.IndexOf(i, j)], chunk.Heights[SurfaceChunk.IndexOf(i + 1, j)]);
                if (low < 0 && high > 10)
                {
                    var (first, second, share) = SurfaceChunk.UnpackClasses(chunk.Classes[SurfaceChunk.IndexOf(i, j)]);
                    walls++;
                    climbs += surface(chunk.Node).Classes[share < 0.5 ? first : second].Liquid == SurfaceLiquid.Sea ? 1 : 0;
                }
            }

            // Nor do plants hang down over their edges where every second point alone is drawn: one with a cliff beside it is of the cliff's class.
            chunk.GridStep = 2;
            surface(chunk.Node).Build(chunk.Node, chunk);
            chunk.BuildLiquid(surface(chunk.Node));
            chunk.BuildClasses(surface(chunk.Node));
            for (var at = 0; at < 31 * 32; at++)
            {
                var (i, j) = (2 * (at % 31), 2 * (at / 31));
                var (high, low) = (chunk.Heights[SurfaceChunk.IndexOf(i, j)], chunk.Heights[SurfaceChunk.IndexOf(i + 2, j)]);
                if (low > 5 && high - low > 4 * DetailView.Spacing(surface(chunk.Node).Radius, chunk.Node.Level))
                {
                    var (first, second, share) = SurfaceChunk.UnpackClasses(chunk.Classes[SurfaceChunk.IndexOf(i, j)]);
                    edges++;
                    hangs += surface(chunk.Node).Classes[share < 0.5 ? first : second].Name is var cover && (cover == "river bed" || cover.EndsWith("rock", StringComparison.Ordinal)) ? 0 : 1;
                }
            }

            chunk.GridStep = 1;
        }

        Assert.True(climbs == 0, $"The sea's floor climbs {climbs} of {walls} walls.");
        Assert.True(hangs == 0, $"Plants hang over {hangs} of {edges} edges.");

        // And at its rim its floor falls to the deep sea's.
        for (var n = 0; n < 120 && !hasRivers; n++)
        {
            Look(CubeSphere.NodeAt(Beside(n * 2.399963, (420_000 + (3_000 * n)) * size), 7 + (n % 5)));
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"Of {all} points {over} lie farther off than said, and {crooked} of {straight} have another slope than their heights.");
        Assert.True(over <= all / 1_000, $"{over} of {all} points lie farther off than their Node's error.");
        Assert.True(crooked <= straight / 100, $"{crooked} of {straight} points have a normal that isn't their heights'.");

        NodeId NodeAt(int level) => CubeSphere.NodeAt(middle, level);

        double3 Beside(double angle, double away)
        {
            var east = Unit(double3.Cross(new double3(0, 0, 1), middle));
            return Unit(middle + (((east * Math.Cos(angle)) + (double3.Cross(middle, east) * Math.Sin(angle))) * (away / radius)));
        }

        // All of a Node: the ground between the points of its grid lies no farther off than it says.
        void Look(NodeId node)
        {
            var ground = surface(node);
            ground.Build(node, chunk);
            var worst = 0.0;
            for (var m = 0; m < SurfaceChunk.Quads * SurfaceChunk.Quads; m += 2)
            {
                var (i, j) = ((m + (m / SurfaceChunk.Quads % 2)) % SurfaceChunk.Quads, m / SurfaceChunk.Quads);
                var drawn = (chunk.Points[SurfaceChunk.IndexOf(i, j)] + chunk.Points[SurfaceChunk.IndexOf(i + 1, j + 1)]) * 0.5;
                var direction = CubeSphere.LatticeDirection(node, (2 * i) + 1, (2 * j) + 1, 2 * SurfaceChunk.Quads);
                worst = Math.Max(worst, double3.Distance(drawn, direction * (radius + ground.Sample(direction).Height)));
            }

            var said = ground.NodeError(node, node.Level);
            Assert.True(worst <= said, $"{node} is off by {worst:F3} m, and says {said:F3}.");
        }

        // How far the normal leans from that of the heights a metre to each side, and less on a small body, whose clefts are as much narrower.
        double Tilt(ISurface ground, double3 place)
        {
            var east = Unit(double3.Cross(new double3(0, 0, 1), place)) * (size / radius);
            var north = double3.Cross(place, east);
            var normal = Unit(double3.Cross(At(place + east) - At(place - east), At(place + north) - At(place - north)));
            return double3.Distance(normal, ground.Sample(place).Normal);

            double3 At(double3 at) => Unit(at) * (radius + ground.Sample(Unit(at)).Height);
        }

        // least: the largest Node that is asked for, as a small one needs fewer of the regions around.
        Func<NodeId, ISurface> Ground(BodyRecipe body, int least)
        {
            var map = SharedBodies.Bake(body);
            if (!hasRivers)
            {
                var coarse = new CoarseSurface(body, map);
                return _ => coarse;
            }

            var regions = launch.Regions.Of(body, map, 1);
            var home = regions.Cut.NodeOf(regions.Cut.RegionOf(NodeAt(12)));
            launch.UntilExact(regions, least > home.Level ? NodeAt(least) : home);
            return node => regions.TryGround(node.Level < home.Level ? home : node, out var exact) ? exact : throw new InvalidOperationException($"{node} has no ground.");
        }
    }

    /// <summary>An archipelago pinned where all sea within some 600 km on a body like Earth is deepest at its shallowest.</summary>
    internal static LandformPin InOpenSea(BodyMap map)
    {
        var height = map.Layer<float>("height");
        var (best, lowest) = (default(LandformPin), double.PositiveInfinity);
        for (var k = 0; k < 12 * 36; k++)
        {
            LandformPin pin = new("it", LandformKind.Archipelago, -55 + (10 * (k % 12)), -180 + (10 * (k / 12)));
            var highest = double.NegativeInfinity;
            for (var beside = 0; beside < 24; beside++)
            {
                var away = beside / 8 * 5;
                var place = PlaceOf(pin with { LatitudeDegrees = pin.LatitudeDegrees + (away * Math.Sin(beside * Math.PI / 4)), LongitudeDegrees = pin.LongitudeDegrees + (away * Math.Cos(beside * Math.PI / 4)) });
                highest = Math.Max(highest, height[map.Grid.CellAt(place)]);
            }

            (best, lowest) = highest < lowest ? (pin, highest) : (best, lowest);
        }

        return best;
    }

    private static double3 PlaceOf(in LandformPin pin)
    {
        var (latitude, longitude) = (double.DegreesToRadians(pin.LatitudeDegrees), double.DegreesToRadians(pin.LongitudeDegrees));
        return new double3(Math.Cos(latitude) * Math.Cos(longitude), Math.Cos(latitude) * Math.Sin(longitude), Math.Sin(latitude));
    }

    private static double3 Unit(double3 v) => v * (1 / v.Length());
}
