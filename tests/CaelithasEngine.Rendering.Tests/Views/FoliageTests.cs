using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Procedural.Trees;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Views;

// Gpu: foliage on the real device (lavapipe under Xvfb in the nightly job), under synchronization validation: a tree
// whose leaves the low sun shines through, swayed by a wind held at one moment, then under MSAA, where its cut-outs
// cover samples, under the Anime preset, and under MSAA against an Atmosphere's sky, which must fill the share of each
// edge pixel the leaves leave open.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class FoliageTests : IDisposable
{
    private readonly RecordingLoggerProvider _log = new();

    private string ValidationErrors => string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message));

    public void Dispose() => _log.Dispose();

    // The tree matches its golden still and, at a held moment, in the wind, which moves it; 4x MSAA, the Anime preset and
    // 4x MSAA under an Atmosphere match theirs; a swaying, multisampled Frame allocates nothing.
    [Fact]
    public void A_backlit_tree_in_a_held_wind_matches_its_goldens_still_and_under_MSAA_Anime_and_a_sky_and_allocates_nothing()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(folder);
        var renderer = host.Game.Rendering;
        var (mesh, view, frame) = Tree(renderer);
        renderer.ViewPass!.WindSeconds = 10;
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return mesh.MaterialSlots.All(material => Whole(material.BaseColorTexture) && Whole(material.NormalTexture));
            },
            "every map at full detail");

        var still = Shoot(host, folder, "foliage-still");
        renderer.Wind = new Wind(frame, new double3(1, 0, 0.3), 14, 0.5f);
        var windy = Shoot(host, folder, "foliage-wind");
        Assert.True(Differing(still, windy) > 200, "The wind moved fewer than 200 pixels of the tree.");

        renderer.Settings = renderer.Settings with { Msaa = Msaa.X4 };
        var msaa = Shoot(host, folder, "foliage-msaa");
        Assert.Equal(4, renderer.ViewPass.Samples);
        TestContext.Current.TestOutputHelper?.WriteLine($"{renderer.Gpu.Info.Name}: MSAA {renderer.ViewPass.Samples}x, depth resolves to the {renderer.ViewPass.DepthResolve}");
        view.ShadingPreset = ShadingPreset.Anime;
        var anime = Shoot(host, folder, "foliage-anime");

        // The Earth's ground at the tree's root.
        view.ShadingPreset = ShadingPreset.Photoreal;
        var earth = AtmosphereDesc.Earth;
        renderer.AddAtmosphere(earth, new UniversePosition(frame, new double3(0, -earth.GroundRadius, 0)));
        var sky = Shoot(host, folder, "foliage-msaa-sky");

        // Every golden is checked, so one run saves every screenshot that misses.
        var driver = Goldens.RendererOf(renderer.Timings.Report().Driver);
        Assert.Multiple(
            () => Goldens.AssertMatches(still, driver, "foliage-still"),
            () => Goldens.AssertMatches(windy, driver, "foliage-wind"),
            () => Goldens.AssertMatches(msaa, driver, "foliage-msaa"),
            () => Goldens.AssertMatches(anime, driver, "foliage-anime"),
            () => Goldens.AssertMatches(sky, driver, "foliage-msaa-sky"));

        // The Impostor's bake allocates on its workers; it waits for this mesh's first use.
        renderer.ViewPass.WindSeconds = null;
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                Assert.NotEqual(ImpostorState.Failed, mesh.Impostor!.State);
                return mesh.Impostor.State == ImpostorState.Ready;
            },
            "the Impostor");
        Allocations.AssertNone(host.Client.RunFrame, runs: 10);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // A broadleaf tree at Level 0 with foliage leaves, seen from below its crown towards a low sun behind it.
    internal static (Mesh Mesh, View View, FrameId Frame) Tree(Renderer renderer)
    {
        var frame = new ReferenceFrames().Root;
        renderer.Light = new DirectionalLight(frame, new double3(0.15, 0.3, -1), new float3(1.4f, 1.35f, 1.3f), 0.2f);
        var context = new GenContext(new GenScratch(64 << 20));
        var tree = new TreeGenerator().Generate(TreeSpecies.Broadleaf(Seed.From(3)), context);
        var generator = new MaterialTextureGenerator();
        var bark = renderer.CreateMaterial(generator.Generate(MaterialRecipe.From(MaterialTemplate.Bark, Seed.From(3), 64), context), textureScale: new float2(1, 4));
        var leafMaps = generator.Generate(MaterialRecipe.From(MaterialTemplate.Twig, Seed.From(3), 256), context);
        var leaf = new Material
        {
            BaseColorTexture = renderer.CreateTexture(leafMaps.Albedo),
            NormalTexture = renderer.CreateTexture(leafMaps.Normal),
            AlphaMode = AlphaMode.Mask,
            DoubleSided = true,
            Foliage = true,
        };
        var mesh = renderer.CreateMesh(tree, [bark, leaf]);
        var sphere = tree.Mesh.Sphere;
        var view = renderer.AddView(new Camera
        {
            Position = new UniversePosition(frame, new double3(0, sphere.Y * 0.5, sphere.W * 1.1)),
            Orientation = Rotation.About(double3.UnitX, 0.35),
            VerticalFieldOfView = 1.0,
        });
        view.SkyColor = new float3(0.5f, 0.6f, 0.75f);
        renderer.AddMesh(mesh, new UniversePosition(frame, default));
        return (mesh, view, frame);
    }

    internal static bool Whole(MaterialTexture slot) => !slot.Exists || slot.Current is { ResidentLevel: 0 };

    // How many pixels of two screenshots differ by more than 2/255 in any channel.
    private static int Differing(string first, string second)
    {
        var a = PngImage.Read(first);
        var b = PngImage.Read(second);
        var near = 2 * (a.Max / 255);
        var count = 0;
        for (var y = 0; y < a.Height; y++)
        {
            for (var x = 0; x < a.Width; x++)
            {
                var off = false;
                for (var c = 0; c < a.Channels; c++)
                {
                    off |= Math.Abs(a.Sample(x, y, c) - b.Sample(x, y, c)) > near;
                }

                count += off ? 1 : 0;
            }
        }

        return count;
    }

    private TestHost Start(TemporaryFolder folder)
    {
        var host = TestHost.Start(builder => builder
            .ConfigureLogging(logging => logging.AddProvider(_log))
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.Combine("cache") })
            .UseRendering(new RenderingOptions
            {
                NoBrutalSplash = "Engine test, not distributed",
                MainWindow = new WindowOptions { Title = nameof(FoliageTests), Size = new int2(320, 320) },
                Validation = true,
            }));
        host.Game.Rendering.Hdr = HdrMode.Sdr;
        return host;
    }

    private static string Shoot(TestHost host, TemporaryFolder folder, string name)
    {
        // Two Frames first, so the cull has the state Prepare saw.
        host.Client.RunFrame();
        host.Client.RunFrame();
        var path = folder.Combine("out", name + ".png");
        var shot = host.Game.Rendering.TakeScreenshot(path);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return shot.IsFinished;
            },
            name);
        Assert.True(shot.IsWritten, shot.Failure);
        return path;
    }
}
