using Brutal.Numerics;
using CaelithasEngine.Procedural.Bodies;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasEngine.Procedural.Tests.Bodies;

/// <summary>A steep volcano as it is stood on: where its pin says, as high as asked, with a crater, and honest to who draws it.</summary>
public sealed class SteepGroundTests
{
    // Smaller than a cell of the map, so all of its shape comes from the ground. Its light must follow its heights, its Bounds hold for every
    // sample, and a grid miss no more than is said, or Nodes would be left out or drawn too coarse. A coarse grid shows its gullies only as sharp
    // as it can hold them, and up close the ground is what is drawn.
    [Theory]
    [InlineData(6_371_000, false)]
    [InlineData(660_000, false)] // things stand on as coarse a grid there, for its size, as anywhere
    [InlineData(6_371_000, false, 49_900, 14_900)] // as wide and as steep as a pin may be
    [InlineData(6_371_000, true)]
    [InlineData(1_000_000, true, Traits = ["Category", "Slow"])]
    public void SteepVolcano_OnTheGround_IsAsHighAsAsked_WithACrater_WithinWhatIsSaid(double radius, bool hasRivers, double width = 30_000, double height = 3_000)
    {
        var size = radius / 6_371_000;
        LandformPin pin = new("it", LandformKind.SteepVolcano, 48, 11) { Height = height * size, Width = width * size };
        var plain = new BodyRecipe { Seed = 5, Radius = radius, OceanShare = 0.3, MeanTemperature = 288, Valleys = hasRivers ? 1 : 0 };
        var recipe = plain with { Landforms = new Landforms { Pins = [pin] } };
        var (middle, reach) = (PlaceOf(pin), width / 2 * size / radius);
        using var launch = new BodyRegionsTests.Launch();
        var (surface, bare) = (Ground(recipe, 0), Ground(plain, 8));

        // It stands on the land as a whole, not on the one hill or hollow at its middle.
        var foot = Enumerable.Range(0, 400).Average(k => bare(NodeAt(8)).Sample(Beside(k * 2.4, reach * Math.Sqrt(k / 400.0))).Height);
        Assert.True(foot > 0, $"The pin lies in the sea, at {foot:F0} m.");
        var rim = Enumerable.Range(0, 720).Max(k => surface(NodeAt(8)).Sample(Beside(k * Math.PI / 36, reach * (0.02 + (0.03 * (k / 72) / 10)))).Height);
        Assert.InRange((rim - foot) / pin.Height.Value, 0.82, 1.08);
        Assert.InRange(rim - surface(NodeAt(8)).Sample(middle).Height, 30 * size, 400 * size);

        var random = new Random(3);
        var chunk = new SurfaceChunk();
        var (over, crooked, all) = (0, 0, 0);
        for (var n = 0; n < 60; n++)
        {
            var node = CubeSphere.NodeAt(Beside(random.NextDouble() * 6.28, reach * Math.Sqrt(random.NextDouble()) * 1.1), hasRivers ? 6 + (n % 13) : n % 19);
            var ground = surface(node);
            chunk.GridStep = 1 + (n / 19 % 2);
            ground.Build(node, chunk);
            var (bounds, error) = (ground.Bounds(node), ground.NodeError(node, node.Level));
            Assert.All(chunk.Heights.ToArray(), height => Assert.InRange(height, bounds.Min, bounds.Max));
            NodeBoundsLimit.Holds(node, radius, bounds);
            for (var m = 0; m < 100; m++)
            {
                var (i, j) = (random.Next(SurfaceChunk.Quads), random.Next(SurfaceChunk.Quads));
                var drawn = (chunk.Points[SurfaceChunk.IndexOf(i, j)] + chunk.Points[SurfaceChunk.IndexOf(i + 1, j + 1)]) * 0.5;
                var direction = CubeSphere.LatticeDirection(node, (2 * i) + 1, (2 * j) + 1, 2 * SurfaceChunk.Quads);
                if (node.Level >= Math.Min(15, SurfaceScatter.LevelFor(radius) + chunk.GridStep - 1))
                {
                    Assert.Equal((float)ground.Sample(CubeSphere.LatticeDirection(node, i, j, SurfaceChunk.Quads)).Height, chunk.Heights[SurfaceChunk.IndexOf(i, j)]);
                }

                if (chunk.GridStep > 1)
                {
                    continue;
                }

                over += double3.Distance(drawn, direction * (radius + ground.Sample(direction).Height)) <= error ? 0 : 1;
                all++;
                if (node.Level > 14)
                {
                    crooked += Tilt(ground, direction) < 0.03 ? 0 : 1;
                }
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"Of {all} points {over} lie farther off than said, and {crooked} have another slope than their heights.");
        Assert.True(over <= all / 1_000, $"{over} of {all} points lie farther off than their Node's error.");
        // Built for every second point, the points between say how far that grid lies from the ground it was given.
        var (held, missed) = (new List<double>(), new List<double>());
        chunk.GridStep = 2;
        Assert.True(surface(NodeAt(8)).FitsGrid);
        for (var n = 0; n < 24; n++)
        {
            var node = CubeSphere.NodeAt(Beside(n * 2.4, reach * (0.2 + (0.5 * n / 24))), radius < 6e6 ? 8 : 10);
            var ground = surface(node);
            ground.Build(node, chunk);
            for (var m = 0; m < 100; m++)
            {
                var (i, j) = (2 * random.Next(SurfaceChunk.Quads / 2), 2 * random.Next(SurfaceChunk.Quads / 2));
                var between = (chunk.Heights[SurfaceChunk.IndexOf(i, j)] + chunk.Heights[SurfaceChunk.IndexOf(i + 2, j + 2)]) / 2;
                held.Add(Math.Abs(between - chunk.Heights[SurfaceChunk.IndexOf(i + 1, j + 1)]));
                var exact = (double[])[Exact(i, j), Exact(i + 1, j + 1), Exact(i + 2, j + 2)];
                missed.Add(Math.Abs(((exact[0] + exact[2]) / 2) - exact[1]));
                double Exact(int x, int y) => ground.Sample(CubeSphere.LatticeDirection(node, x, y, SurfaceChunk.Quads)).Height;
            }
        }

        var (worst, was) = (held.Order().ElementAt(held.Count * 98 / 100), missed.Order().ElementAt(missed.Count * 98 / 100));
        TestContext.Current.TestOutputHelper?.WriteLine($"Between its points a coarse grid lies {worst:F2} m off its own ground, and would lie {was:F2} m off the exact one.");

        // On a small body with rivers their own hills are as narrow, and those stay as they are.
        var most = hasRivers && size < 1 ? 0.75 : 0.4;
        Assert.True(worst < most * was, $"Between its points a coarse grid lies {worst:F2} m off its own ground, and would lie {was:F2} m off the exact one.");
        Assert.True(crooked <= all / 100, $"{crooked} of {all} points have a normal that isn't their heights'.");

        NodeId NodeAt(int level) => CubeSphere.NodeAt(middle, level);

        double3 Beside(double angle, double away)
        {
            var east = Unit(double3.Cross(new double3(0, 0, 1), middle));
            return Unit(middle + (((east * Math.Cos(angle)) + (double3.Cross(middle, east) * Math.Sin(angle))) * away));
        }

        // How far the normal leans from that of the heights a metre to each side.
        double Tilt(ISurface ground, double3 place)
        {
            var east = Unit(double3.Cross(new double3(0, 0, 1), place)) * (1 / radius);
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
            var home = regions.Cut.NodeOf(regions.Cut.RegionOf(CubeSphere.NodeAt(PlaceOf(pin), 12)));
            launch.UntilExact(regions, least > home.Level ? NodeAt(least) : home);
            return node => regions.TryGround(node.Level < home.Level ? home : node, out var exact) ? exact : throw new InvalidOperationException($"{node} has no ground.");
        }
    }

    private static double3 PlaceOf(in LandformPin pin)
    {
        var (latitude, longitude) = (double.DegreesToRadians(pin.LatitudeDegrees), double.DegreesToRadians(pin.LongitudeDegrees));
        return new double3(Math.Cos(latitude) * Math.Cos(longitude), Math.Cos(latitude) * Math.Sin(longitude), Math.Sin(latitude));
    }

    private static double3 Unit(double3 v) => v * (1 / v.Length());
}
