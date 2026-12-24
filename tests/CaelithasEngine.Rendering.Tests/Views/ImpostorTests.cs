using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Procedural.Trees;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Tests.Fixtures;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Views;

// Gpu: the fixture tree's Impostor on the real device (lavapipe under Xvfb in the nightly job), under synchronization
// validation: baked from Level 0 with its materials, drawn past Level 3 at the switch distance, and kept in the Asset
// Cache, where a bake on one GPU is the same atlas every time.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class ImpostorTests : IDisposable
{
    private readonly RecordingLoggerProvider _log = new();

    private string ValidationErrors => string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message));

    public void Dispose() => _log.Dispose();

    // Four turns of one tree just past its switch: Level 3 while the bake waits, then the Impostor, which draws without
    // allocating, blended and plain; the plain one looks nearer to the blended one than Level 3 does. In the third cascade
    // their cards cast, and Low's plain ones shade nearly the same texels as the blended ones, each tree by its own frame.
    // A bush's far mesh, Levels 1 to 3 alike, is one level that switches to the Impostor at Level 3's height.
    [Fact]
    public void Trees_at_the_switch_distance_match_their_goldens_in_Level_3_and_as_Impostors_and_drawing_Impostors_allocates_nothing()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(folder, "cache");
        var renderer = host.Game.Rendering;
        var mesh = Forest(renderer);
        renderer.ViewPass!.Baker.Hold = true;
        WaitForMaps(host, mesh);

        var level3 = Shoot(host, folder, "impostor-trees-level-3");
        Assert.NotEqual(ImpostorState.Ready, mesh.Impostor!.State);
        renderer.ViewPass.Baker.Hold = false;
        WaitForImpostor(host, mesh);
        var impostor = Shoot(host, folder, "impostor-trees");
        var driver = Goldens.RendererOf(renderer.Timings.Report().Driver);
        Goldens.AssertMatches(level3, driver, "impostor-trees-level-3");
        Goldens.AssertMatches(impostor, driver, "impostor-trees");

        renderer.Settings = renderer.Settings with { PlainImpostors = true };
        var plainTrees = Shoot(host, folder, "impostor-trees-plain");
        var (off, unlike) = (ShareOff(plainTrees, impostor), ShareOff(level3, impostor));
        TestContext.Current.TestOutputHelper?.WriteLine($"Pixels off the blended Impostors: plain {off:P2}, Level 3 {unlike:P2}");
        Assert.InRange(off, 0.0001, 0.5 * unlike);
        Allocations.AssertNone(host.Client.RunFrame, runs: 10);
        renderer.Settings = renderer.Settings with { PlainImpostors = false };

        Allocations.AssertNone(host.Client.RunFrame, runs: 10);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);

        // From near the ground, up at the crowns, the sun lights a trunk as an Impostor as it does the mesh's Level 0: its
        // shadow is read where the trunk stands, not beside it in the tree's own shadow (#417).
        CastFar(host, plain: false);
        var camera = renderer.Views[0].Camera;
        var (position, orientation, near) = (camera.Position, camera.Orientation, DistanceOf(FixtureContent.Tree()) / 5);
        camera.Position = new UniversePosition(position.Frame, new double3(0, 1.7, near));
        camera.Orientation = Rotation.About(double3.UnitX, Math.Atan2(FixtureContent.Tree().Sphere.Y - 1.7, near));
        renderer.Settings = renderer.Settings with { DetailBias = -2 };
        var trunks = LitBark(Shoot(host, folder, "trunks-level-0"));
        Assert.True(trunks > 100, $"Level 0's trunks show only {trunks} sunlit pixels.");
        foreach (var plainCards in new[] { false, true })
        {
            renderer.Settings = renderer.Settings with { DetailBias = 3, PlainImpostors = plainCards };
            var lit = LitBark(Shoot(host, folder, $"trunks-impostor-{(plainCards ? "plain" : "blended")}"));
            TestContext.Current.TestOutputHelper?.WriteLine($"Sunlit bark: Level 0 {trunks}, Impostor {lit}, plain {plainCards}");
            // Within 3 of 162 on an RTX 5090; read beside the trunk, only 69.
            Assert.InRange(lit, 0.8 * trunks, 1.25 * trunks);
        }

        renderer.Settings = renderer.Settings with { DetailBias = 0, PlainImpostors = false };
        (camera.Position, camera.Orientation) = (position, orientation);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);

        CastFar(host, plain: false);
        using var readback = new ViewTests.ShadowReadback(renderer.Gpu, renderer.ViewPass.ShadowMaps, layer: 2);
        renderer.Graph.AddPass("shadow readback", RenderPhase.Capture, ViewTests.ShadowReadback.Record, readback).KeepAlive();
        host.Client.RunFrame();
        renderer.Gpu.Device.WaitIdle();
        var blended = readback.Read();
        CastFar(host, plain: true);
        var plain = readback.Read();
        var (both, either) = (0, 0);
        for (var i = 0; i < blended.Length; i++)
        {
            both += blended[i] > 0 && plain[i] > 0 ? 1 : 0;
            either += blended[i] > 0 || plain[i] > 0 ? 1 : 0;
        }

        Assert.True(either > 1000, $"The Impostors shade only {either} texels from {DistanceOf(FixtureContent.Tree()):F0} m.");
        // 77 and 79% on two GPUs, the rest being leaf fringes; the wrong frame gave 64% and an upside-down one 44%.
        Assert.True(both >= 0.72 * either, $"Plain and blended Impostor shadows share {both} of {either} texels.");
        Assert.Contains(Enumerable.Range(0, blended.Length), i => blended[i] != plain[i]);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);

        var bush = new BushGenerator().Generate(BushSpecies.Shrub(Seed.From(3)), new GenContext(new GenScratch(64 << 20))).Mesh;
        var bushMesh = renderer.CreateMesh(bush, [Material.Default, Material.Default], VertexKind.Foliage);
        Assert.Equal(
            [new MeshDetailLevel(0, bush.Levels[0].Indices.Length, bush.Levels[0].SwitchScreenHeight),
             new MeshDetailLevel(bush.Levels[0].Indices.Length, bush.Levels[3].Indices.Length, bush.Levels[3].SwitchScreenHeight)],
            bushMesh.DetailLevels.ToArray());
        Assert.Equal(bush.Levels[0].Indices.Length + bush.Levels[3].Indices.Length, bushMesh.IndexCount);
        bushMesh.Dispose();
    }

    // Two bakes into two caches without an atlas write the same bytes, also when the second one's fine material comes late
    // and a small, quick Impostor of the coarse one draws until then. On the first cache a third tree bakes nothing in
    // full: the cached atlas overtakes its quick bake, and the strip is free for the next tree's.
    [Fact]
    public void A_bake_is_the_same_atlas_every_time_on_one_GPU_also_after_a_quick_one_and_a_cached_atlas_skips_the_bake()
    {
        using var folder = new TemporaryFolder();
        var first = Bake(folder, "first");
        var second = Bake(folder, "second", mesh => mesh.Impostor!.Word != 0);
        Assert.Equal((1, 0), (first.Bakes, first.Quick));
        Assert.Equal((1, 1), (second.Bakes, second.Quick));
        Assert.Equal(first.Key, second.Key);
        Assert.True(first.Atlas.AsSpan().SequenceEqual(second.Atlas), "Two bakes of one tree on one GPU differ.");

        var cached = Bake(folder, "first", mesh => mesh.Impostor!.Quick == QuickState.Baking, next: true);
        Assert.Equal((0, 2), (cached.Bakes, cached.Quick));
    }

    // A tree disposed of during its quick bake gives the strip back: the next one still gets its quick Impostor.
    [Fact]
    public void A_mesh_disposed_during_its_quick_bake_lets_the_next_one_bake()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(folder, "cache");
        var renderer = host.Game.Rendering;
        var (gone, placed) = Place(renderer, coarse: true);
        RunUntil(host, () => gone.Impostor!.Quick == QuickState.Baking, "the first quick bake");
        foreach (var instance in placed)
        {
            renderer.RemoveMesh(instance);
        }

        gone.Dispose();
        var next = Forest(renderer, coarse: true);
        RunUntil(host, () => next.Impostor!.Word != 0, "the next tree's quick Impostor");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // The share of pixels with a channel more than 32/255 apart.
    private static double ShareOff(string path, string otherPath)
    {
        var (image, other) = (PngImage.Read(path), PngImage.Read(otherPath));
        var off = 0;
        for (var i = 0; i < image.Samples.Length; i += image.Channels)
        {
            var apart = 0;
            for (var c = 0; c < 3; c++)
            {
                apart = Math.Max(apart, Math.Abs(image.Samples[i + c] - other.Samples[i + c]) * 255 / image.Max);
            }

            off += apart > 32 ? 1 : 0;
        }

        return off / (double)(image.Width * image.Height);
    }

    // The sunlit pixels of bark in the rows between the crowns and the flare of the trunks: warmer than the sky and not dark.
    private static int LitBark(string path)
    {
        var image = PngImage.Read(path);
        var lit = 0;
        for (var i = image.Height * 9 / 16 * image.Width; i < image.Height * 41 / 64 * image.Width; i++)
        {
            var (red, blue) = (image.Samples[i * image.Channels], image.Samples[(i * image.Channels) + 2]);
            lit += red > blue && red * 255 / image.Max >= 80 ? 1 : 0;
        }

        return lit;
    }

    // Shadows of three cascades, drawn whole, with the trees' Impostors cast blended or plain in the third.
    private static void CastFar(TestHost host, bool plain)
    {
        var renderer = host.Game.Rendering;
        renderer.ViewPass!.ShadowOverride = new ShadowSettings(3, 2048, DistanceOf(FixtureContent.Tree()) * 1.2, 1, ShadowSettings.LastLevel, PlainImpostors: plain);
        for (var f = 0; f < 4; f++)
        {
            // One at a time, so no two readbacks are in flight together.
            host.Client.RunFrame();
            renderer.Gpu.Device.WaitIdle();
        }
    }

    // quickUntil: the tree starts with a coarse material, and gets its fine one once this holds. next: another tree with a
    // coarse one follows, and gets its quick Impostor.
    private (int Bakes, int Quick, AssetCacheKey Key, byte[] Atlas) Bake(TemporaryFolder folder, string cache, Func<Mesh, bool>? quickUntil = null, bool next = false)
    {
        using var host = Start(folder, cache);
        var renderer = host.Game.Rendering;
        var mesh = Forest(renderer, coarse: quickUntil is not null);
        var impostor = mesh.Impostor!;
        var (quick, full) = (ImpostorFrames.Word(impostor.Request with { AtlasSize = impostor.Request.AtlasSize / 4 }), ImpostorFrames.Word(impostor.Request));
        if (quickUntil is not null)
        {
            RunUntil(host, () => quickUntil(mesh), "the quick Impostor");
            Assert.Contains(impostor.Word, new[] { 0u, quick });
            Assert.False(mesh.IsImpostorSettled);
            mesh.SetMaterials(Materials(renderer, coarse: false));
        }

        // What draws never goes back: nothing, the quick one, the full one.
        var drawn = impostor.Word;
        RunUntil(
            host,
            () =>
            {
                Assert.Contains(impostor.Word, drawn == 0 && quickUntil is not null ? new[] { 0u, quick, full } : [drawn, full]);
                drawn = impostor.Word;
                return impostor.State == ImpostorState.Ready;
            },
            "the Impostor");
        Assert.Equal(full, impostor.Word);
        if (next)
        {
            var following = Forest(renderer, coarse: true);
            RunUntil(host, () => following.Impostor!.Word != 0, "the next tree's quick Impostor");
            Assert.Equal(full, impostor.Word);
        }

        var key = impostor.Key;
        Assert.True(host.Game.Assets.Cache.TryRead(key, out var atlas), "The atlas is not in the Asset Cache.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
        return (renderer.ViewPass!.Baker.GpuBakes, renderer.ViewPass.Baker.QuickBakes, key, atlas);
    }

    private TestHost Start(TemporaryFolder folder, string cache)
    {
        var host = TestHost.Start(builder => builder
            .ConfigureLogging(logging => logging.AddProvider(_log))
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache(cache) })
            .UseRendering(new RenderingOptions
            {
                NoBrutalSplash = "Engine test, not distributed",
                MainWindow = new WindowOptions { Title = nameof(ImpostorTests), Size = new int2(320, 320) },
                Validation = true,
            }));
        host.Game.Rendering.Hdr = HdrMode.Sdr;
        return host;
    }

    // The fixture broadleaf tree, four times in a row and each turned a further 50 degrees, a little past the distance
    // where its Impostor takes over, seen from slightly above.
    private static Mesh Forest(Renderer renderer, bool coarse = false) => Place(renderer, coarse).Mesh;

    private static (Mesh Mesh, List<MeshInstance> Placed) Place(Renderer renderer, bool coarse)
    {
        var frame = new ReferenceFrames().Root;
        renderer.Light = new DirectionalLight(frame, new double3(-0.5, 0.8, 0.6), new float3(1.4f, 1.35f, 1.3f), 0.2f);
        var bundle = FixtureContent.Tree();
        var mesh = renderer.CreateMesh(bundle, Materials(renderer, coarse), VertexKind.Foliage);

        var sphere = bundle.Sphere;
        var distance = DistanceOf(bundle);
        var pitch = 0.15;
        renderer.AddView(new Camera
        {
            Position = new UniversePosition(frame, new double3(0, sphere.Y + (distance * Math.Sin(pitch)), distance * Math.Cos(pitch))),
            Orientation = Rotation.About(double3.UnitX, -pitch),
            VerticalFieldOfView = FieldOfView,
        });
        var placed = new List<MeshInstance>();
        for (var i = 0; i < 4; i++)
        {
            var instance = renderer.AddMesh(mesh, new UniversePosition(frame, new double3((i - 1.5) * sphere.W * 2.1, 0, 0)));
            instance.Rotation = Rotation.About(double3.UnitY, i * 50 * Math.PI / 180);
            placed.Add(instance);
        }

        return (mesh, placed);
    }

    private const double FieldOfView = 0.6;

    // Height on screen is projection.y * radius / distance: 5% under the switch, inside no fade band.
    private static double DistanceOf(MeshBundle bundle) => 1.05 * bundle.Sphere.W / (Math.Tan(FieldOfView / 2) * bundle.Levels[^1].SwitchScreenHeight);

    private static Material[] Materials(Renderer renderer, bool coarse) =>
    [
        new Material { BaseColor = FixtureContent.Bark, Roughness = 0.9f },
        new Material
        {
            BaseColorTexture = renderer.CreateTexture(FixtureContent.Map("twig-albedo")),
            NormalTexture = renderer.CreateTexture(FixtureContent.Map("twig-normal")),
            AlphaMode = AlphaMode.Mask,
            DoubleSided = true,
            Coarse = coarse,
        },
    ];

    private static void RunUntil(TestHost host, Func<bool> done, string what) => Eventually.Until(
        () =>
        {
            host.Client.RunFrame();
            return done();
        },
        what);

    private static void WaitForMaps(TestHost host, Mesh mesh) => Eventually.Until(
        () =>
        {
            host.Client.RunFrame();
            return mesh.MaterialSlots.All(material => Whole(material.BaseColorTexture) && Whole(material.NormalTexture));
        },
        "every map at full detail");

    private static bool Whole(MaterialTexture slot) => !slot.Exists || slot.Current is { ResidentLevel: 0 };

    private static void WaitForImpostor(TestHost host, Mesh mesh) => Eventually.Until(
        () =>
        {
            host.Client.RunFrame();
            Assert.NotEqual(ImpostorState.Failed, mesh.Impostor!.State);
            return mesh.Impostor.State == ImpostorState.Ready;
        },
        "the Impostor");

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
