using Brutal.Numerics;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Universe.Surfaces;

namespace CaelithasKingdoms.Tests;

public sealed class HomeWallTests
{
    // The wall's pinned place keeps the rules it was found by, on the exact ground and at the Scatter's full density, of
    // which every Graphics Quality draws a part: gentle ground all along, and no tree, shrub or rock in it.
    [Fact]
    public void Sample_StandsOnGentleGroundClearOfTheForest()
    {
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var start = world.Point * (1 / world.Point.Length());
        var place = HomeWall.Sample.On(world.Ground, start);

        var line = place.Pieces.SelectMany(p => p.Line).ToArray();
        var points = line.Select(p => place.Site.Origin + (place.Site.X * p.Position.X) + (place.Site.Y * p.Position.Y) + (place.Site.Z * p.Position.Z)).ToArray();
        for (var i = 0; i < points.Length; i++)
        {
            Assert.InRange(Math.Abs(line[i].Across), 0, HomeWall.Steepest);
            Assert.True(i == 0 || (points[i] - points[i - 1]).Length() > 1.5 || Math.Abs(line[i].Position.Y - line[i - 1].Position.Y) <= HomeWall.Steepest * (points[i] - points[i - 1]).Length(), $"The ground is too steep at {i} m.");
            Assert.Equal(world.Ground.Radius + world.Ground.Sample(points[i] * (1 / points[i].Length())).Height, points[i].Length(), 0.01);
        }

        AssertClear(world, points, HomeWall.Clear, "wall");
    }

    // No tree, shrub or rock at the Scatter's full density stands nearer to any of the points.
    internal static void AssertClear(DawnWorld world, double3[] points, double clear, string what)
    {
        var scatter = new ScatterGenerator().Generate(ForestRecipe.Sample.Scatter(world.Ground.Radius), new GenContext(new GenScratch(0))).WithMargin(8);
        var layers = ForestRecipe.Sample.GrassField.Layers;
        var ground = new ScatterGround();
        var placed = new ScatterChunk(scatter);
        foreach (var node in points.Select(p => CubeSphere.NodeAt(p * (1 / p.Length()), scatter.Level)).Distinct())
        {
            ground.Build(world.Ground, node);
            scatter.Place(ground, placed);
            for (var layer = 0; layer < scatter.CpuLayers; layer++)
            {
                foreach (var instance in (ScatterInstance[])[.. placed.Layer(layer), .. placed.Around(layer)])
                {
                    var at = placed.Origin + new double3(instance.Position.X, instance.Position.Y, instance.Position.Z);
                    var nearest = points.Min(p => (p - at).Length()) - (layers[layer].Footprint * instance.Scale);
                    Assert.True(nearest > clear, $"{scatter.Recipe.Layers[layer].Name} stands {nearest:F1} m from the {what}.");
                }
            }
        }
    }
}
