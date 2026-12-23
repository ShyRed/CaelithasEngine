using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasKingdoms.Game;

namespace CaelithasKingdoms.Tests;

// Gpu: the forest on its own. It waits for the near forest to stream in, more than the single-digit Frames of the other
// CI Gpu tests, but its View, which the grass needs, is a planet's radius away, so lavapipe adds little.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class ForestTests
{
    // #299: the near forest waited for every tree's Generator, so one broken tree Recipe kept it from ever being Placed,
    // and its Assets ahead of the far terrain for the whole run.
    [Fact]
    public void A_tree_whose_Generator_fails_does_not_keep_the_near_forest_from_being_Placed()
    {
        using var folder = new TemporaryFolder();
        using var host = TestHost.Start(builder => builder
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.Combine("cache") })
            .UseRendering(new RenderingOptions
            {
                NoBrutalSplash = "Engine test, not distributed",
                MainWindow = new WindowOptions { Title = nameof(ForestTests), Size = new int2(64, 48) },
                Validation = true,
            }));
        var world = DawnWorld.Generate(DawnRecipe.Sample);
        var trees = ForestRecipe.Sample.Trees;
        var recipe = ForestRecipe.Sample with { Trees = trees.SetItem(0, trees[0] with { TrunkRadius = -1 }) };
        var centre = new UniversePosition(new ReferenceFrames().Root, default);
        host.Game.Rendering.AddView(new Camera { Position = centre with { Offset = world.Point * 2 } });
        using var forest = new Forest(
            host.Game.Rendering, host.Game.Assets.Cache, host.Game.Generation, world.Ground, centre, recipe,
            QualityLevel.Of(GraphicsQuality.Lavapipe), verticalFieldOfView: Math.PI / 3, TimeProvider.System);
        var eye = world.Point / world.Point.Length();

        Eventually.Until(
            () =>
            {
                forest.Frame(eye);
                host.Client.RunFrame();
                return forest.Readiness >= Readiness.Placed;
            },
            "the near forest Placed");

        Assert.Equal(0, host.Game.Rendering.Gpu.ValidationErrorCount);
    }
}
