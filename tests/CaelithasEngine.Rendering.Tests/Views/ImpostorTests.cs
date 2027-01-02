using Brutal.Numerics;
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
    // A bush's far mesh, Levels 1 to 3 alike, is one level that switches to the Impostor at Level 3's height, and draws in
    // Level 0's place in a mesh made without it.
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
        renderer.Gpu.WaitIdle();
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

        // Without its finest level only the far mesh is on the GPU, and draws in its place: every switch, and so every far bias
        // and every shadow's level, stays the full mesh's.
        var far = renderer.CreateMesh(bush, [Material.Default, Material.Default], VertexKind.Foliage, finestLevel: 1);
        Assert.Equal(
            [new MeshDetailLevel(0, bush.Levels[3].Indices.Length, bush.Levels[0].SwitchScreenHeight), new MeshDetailLevel(0, bush.Levels[3].Indices.Length, bush.Levels[3].SwitchScreenHeight)],
            far.DetailLevels.ToArray());
        Assert.Equal(far.Draw(1, 0), far.Draw(0, 0));
        Assert.Equal(bush.Levels[3].Indices.Length, far.IndexCount);
        far.Dispose();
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

    // As a game does that makes its trees anew at every Play: a tree disposed of at each step of its Impostor, and its
    // materials given back. Nothing of it stays: no row, slot, texture or byte. After every other one the next tree comes in the
    // same Frame, takes over its mesh row and still gets its own Impostor, as a bake cut short gives the strip back.
    // A texture they share with a tile that stays isn't touched, goes with the last material that names it, and comes back for a new one.
    [Fact]
    public void Trees_disposed_of_at_any_moment_of_their_bake_leave_nothing_behind()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(folder, "cache");
        var renderer = host.Game.Rendering;
        var shared = renderer.CreateTexture(FixtureContent.Map("bark-albedo"));
        Material material = new() { BaseColorTexture = shared };
        var (tile, placed) = Tile(renderer, material);
        RunUntil(host, () => shared.ResidentLevel == 0, "the shared texture");
        var before = Held(renderer);
        (string What, bool Coarse, bool Swaps, Func<Mesh, bool> Until)[] moments =
        [
            ("drawn once", true, false, _ => true),
            ("in its quick bake", true, false, mesh => mesh.Impostor!.Quick == QuickState.Baking),
            ("with its quick one on its way", true, false, mesh => mesh.Impostor!.Quick == QuickState.Uploading),
            ("with its quick Impostor", true, false, mesh => mesh.Impostor!.Word != 0),
            ("while the cache is asked", false, false, mesh => mesh.Impostor!.State == ImpostorState.Probing),
            ("in its full bake", false, false, mesh => mesh.Impostor!.State == ImpostorState.Baking),
            ("while its full bake is finished", false, false, mesh => mesh.Impostor!.State == ImpostorState.Finishing),
            ("with the full one on its way", false, false, mesh => mesh.Impostor!.State == ImpostorState.Uploading),
            ("with the full one after a quick one", true, true, mesh => mesh.Impostor!.State == ImpostorState.Ready),
        ];
        var row = -1;
        for (var round = 0; round < moments.Length; round++)
        {
            var (what, coarse, swaps, until) = moments[round];
            Material bark = new() { BaseColor = FixtureContent.Bark, EmissiveTexture = shared };
            Material[] materials = [bark, Materials(renderer, coarse)[1]];
            var (tree, trees) = Place(renderer, materials);
            Assert.True(row < 0 || tree.Row == row, "The next tree didn't take over the mesh row.");
            row = tree.Row;
            if (swaps)
            {
                RunUntil(host, () => tree.Impostor!.Word != 0, "the quick Impostor");
                materials = [.. materials, Materials(renderer, coarse: false)[1]];
                tree.SetMaterials([bark, materials[2]]);
            }

            RunUntil(host, () => until(tree), what);
            Assert.Contains($"{tree}", Assert.Throws<InvalidOperationException>(() => renderer.RemoveMaterial(bark)).Message, StringComparison.Ordinal);

            // Rows and slots are given out again, not only counted down.
            var table = renderer.ViewPass!.Materials;
            Assert.InRange(table.RowOf(bark) - table.RowOf(material), 1, 20);
            Assert.InRange(materials[1].BaseColorTexture.Current!.BindlessSlot, 1, 20);

            foreach (var instance in trees)
            {
                renderer.RemoveMesh(instance);
            }

            tree.Dispose();
            renderer.RemoveView(renderer.Views[^1]);
            Assert.All(materials, gone => Assert.True(renderer.RemoveMaterial(gone)));
            if (round % 2 == 0)
            {
                RunUntil(host, () => Held(renderer) == before, $"nothing left of the trees up to the one disposed of {what}: {before} before");
            }
        }

        Assert.Equal(0, shared.ResidentLevel);

        // The next material names it before it left, though without a height scale it doesn't sample it: it stays.
        Material level = new() { HeightTexture = shared, HeightScale = 0 };
        Clear(material);
        (tile, placed) = Tile(renderer, level);
        for (var frame = 0; frame < 6; frame++)
        {
            host.Client.RunFrame();
            Assert.True(shared.IsResident, "The shared texture left although a material names it.");
        }

        Clear(level);
        RunUntil(host, () => !shared.IsResident, "the shared texture leaving with its last material");
        Tile(renderer, material);
        RunUntil(host, () => shared.ResidentLevel == 0, "the shared texture coming back");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);

        void Clear(Material gone)
        {
            renderer.RemoveMesh(placed);
            tile.Dispose();
            Assert.True(renderer.RemoveMaterial(gone));
        }
    }

    // What the renderer holds of materials.
    private static (int Rows, int Slots, int Textures, long Bytes) Held(Renderer renderer) =>
        (renderer.ViewPass!.Materials.RowCount, renderer.ViewPass.Materials.TextureCount, renderer.Streaming.Stats.Textures, renderer.Streaming.Stats.TextureBytes);

    // A triangle in front of a camera of its own.
    private static (Mesh Mesh, MeshInstance Placed) Tile(Renderer renderer, Material material)
    {
        var frame = new ReferenceFrames().Root;
        var up = new float3(0, 0, 1);
        var mesh = renderer.CreateMesh(
            [new MeshVertex(new float3(-1, -1, 0), up), new MeshVertex(new float3(1, -1, 0), up), new MeshVertex(new float3(0, 1, 0), up)], [0, 1, 2], [], material);
        renderer.AddView(new Camera { Position = new UniversePosition(frame, new double3(0, 0, 5)) });
        return (mesh, renderer.AddMesh(mesh, new UniversePosition(frame, default)));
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
            renderer.Gpu.WaitIdle();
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

        // What draws never goes back: nothing, the quick one, the full one. And what the Frame allocates in which the atlas arrives.
        var drawn = impostor.Word;
        var (state, bytes, arrival) = (impostor.State, GC.GetAllocatedBytesForCurrentThread(), 0L);
        RunUntil(
            host,
            () =>
            {
                Assert.Contains(impostor.Word, drawn == 0 && quickUntil is not null ? new[] { 0u, quick, full } : [drawn, full]);
                drawn = impostor.Word;
                var now = GC.GetAllocatedBytesForCurrentThread();
                arrival = state < ImpostorState.Uploading && impostor.State >= ImpostorState.Uploading ? now - bytes : arrival;
                (state, bytes) = (impostor.State, now);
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
        Assert.True(arrival < atlas.Length / 2, $"The Frame its atlas of {atlas.Length:N0} bytes arrived in allocated {arrival:N0}: a worker is to copy it.");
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
    private static Mesh Forest(Renderer renderer, bool coarse = false) => Place(renderer, Materials(renderer, coarse)).Mesh;

    private static (Mesh Mesh, List<MeshInstance> Placed) Place(Renderer renderer, Material[] materials)
    {
        var frame = new ReferenceFrames().Root;
        renderer.Light = new DirectionalLight(frame, new double3(-0.5, 0.8, 0.6), new float3(1.4f, 1.35f, 1.3f), 0.2f);
        var bundle = FixtureContent.Tree();
        var mesh = renderer.CreateMesh(bundle, materials, VertexKind.Foliage);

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
