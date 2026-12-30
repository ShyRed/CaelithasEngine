using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Tests.Fixtures;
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
    // 4x MSAA under an Atmosphere match theirs; a swaying, multisampled Frame allocates nothing. The cull places the tree
    // once for all its vertices; where it has no room left each vertex places itself, and the pictures are the same, but
    // under MSAA, whose sample masks turn with the depth's last bits.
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
        AssertPlacedAlike(windy, "foliage-wind-by-vertex");
        AssertGustsByPlace(renderer, frame);
        view.ShadingPreset = ShadingPreset.Anime;
        AssertPlacedAlike(Shoot(host, folder, "foliage-outlined"), "foliage-outlined-by-vertex");
        view.ShadingPreset = ShadingPreset.Photoreal;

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

        void AssertPlacedAlike(string placed, string name)
        {
            renderer.ViewPass!.PlacementLimit = 0;
            var differing = Differing(placed, Shoot(host, folder, name));
            renderer.ViewPass.PlacementLimit = ViewPass.MaxPlacements;
            TestContext.Current.TestOutputHelper?.WriteLine($"{name}: {differing} pixels differ");
            Assert.True(differing < 20, $"{name}: {differing} pixels differ from the tree the cull placed.");
        }
    }

    // A branch 30 cm thick on a mesh 10 m across, once 12 m and once 60 m away, against the sky under Anime, and one of
    // 1.2 m at 38 m. Near, its outline is a pixel on each side, and so is the thick one's, a quarter of whose radius is a
    // pixel. Far, it is under a pixel thick itself, and an outline held to a pixel or to a share
    // of the mesh's sphere made it a black stick three pixels wide (#324). The depth-only lines darken every branch's
    // edges to a fifth, which is still far brighter than the outline.
    [Fact]
    public void Anime_outlines_a_near_and_a_thick_branch_and_leaves_a_far_thin_one_without_a_dark_stick()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(folder);
        var renderer = host.Game.Rendering;
        renderer.PostEffects = PostEffects.None;
        var frame = new ReferenceFrames().Root;
        renderer.Light = new DirectionalLight(frame, new double3(0, 0, 1), new float3(1.3f), 0.3f);
        var view = renderer.AddView(new Camera { Position = new UniversePosition(frame, default), VerticalFieldOfView = 1.0 });
        view.ShadingPreset = ShadingPreset.Anime;
        view.SkyColor = new float3(0.6f);
        var (vertices, indices) = Branch(radius: 0.15f, length: 10, lean: 0.2f);
        var branch = renderer.CreateMesh(vertices, indices, [], new Material { BaseColor = new float4(0.9f, 0.9f, 0.9f, 1) }, VertexKind.Foliage);
        renderer.AddMesh(branch, new UniversePosition(frame, new double3(-4, -5, -12)));
        renderer.AddMesh(branch, new UniversePosition(frame, new double3(15, -5, -60)));
        (vertices, indices) = Branch(radius: 0.6f, length: 10, lean: 0.2f);
        var trunk = renderer.CreateMesh(vertices, indices, [], new Material { BaseColor = new float4(0.9f, 0.9f, 0.9f, 1) }, VertexKind.Foliage);
        renderer.AddMesh(trunk, new UniversePosition(frame, new double3(2, -5, -38)));

        var png = PngImage.Read(Shoot(host, folder, "branches-anime"));
        double Brightness(int x, int y) => Enumerable.Range(0, 3).Sum(c => Math.Pow((double)png.Sample(x, y, c) / png.Max, 2.2));
        var sky = Brightness(png.Width / 2, 2);
        (int Rows, int Dark) Count(int left, int right)
        {
            var (rows, dark) = (0, 0);
            for (var y = 0; y < png.Height; y++)
            {
                var row = Enumerable.Range(left, right - left).Select(x => Brightness(x, y) / sky).ToArray();
                rows += row.Any(b => Math.Abs(b - 1) > 0.05) ? 1 : 0;
                dark += row.Count(b => b < 0.12);
            }

            return (rows, dark);
        }

        var near = Count(0, 140);
        var thick = Count(140, 212);
        var far = Count(212, png.Width);
        TestContext.Current.TestOutputHelper?.WriteLine($"Near: {near.Dark} dark pixels in {near.Rows} rows; thick: {thick.Dark} in {thick.Rows}; far: {far.Dark} in {far.Rows}");
        Assert.True(far.Rows >= 15, $"The far branch shows in only {far.Rows} rows.");
        Assert.True(near.Dark >= near.Rows, $"The near branch has only {near.Dark} dark pixels in {near.Rows} rows.");
        Assert.True(thick.Rows >= 40 && thick.Dark >= thick.Rows, $"The thick branch has only {thick.Dark} dark pixels in {thick.Rows} rows.");
        Assert.True(far.Dark <= far.Rows / 2, $"The far branch has {far.Dark} dark pixels in {far.Rows} rows.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // An open tube of eight sides from the origin up, leaning along +x, with a branch's smooth normals and a still Wind Word.
    internal static (MeshVertex[] Vertices, uint[] Indices) Branch(float radius, float length, float lean)
    {
        const int sides = 8;
        var vertices = new MeshVertex[2 * sides];
        var indices = new uint[6 * sides];
        for (var i = 0; i < sides; i++)
        {
            var (sin, cos) = MathF.SinCos(2 * MathF.PI * i / sides);
            var outward = new float3(cos, 0, sin);
            vertices[2 * i] = new MeshVertex(outward * radius, outward, Color: 0);
            vertices[(2 * i) + 1] = new MeshVertex((outward * radius) + new float3(lean * length, length, 0), outward, Color: 0);
            var (low, next) = ((uint)(2 * i), (uint)(2 * ((i + 1) % sides)));
            ReadOnlySpan<uint> quad = [low, low + 1, next, next, low + 1, next + 1];
            quad.CopyTo(indices.AsSpan(6 * i));
        }

        return (vertices, indices);
    }

    // The fixture broadleaf tree at Level 0, flat bark and foliage leaves from the frozen twig atlas, seen from below its
    // crown towards a low sun behind it, too near for its Impostor to draw.
    internal static (Mesh Mesh, View View, FrameId Frame) Tree(Renderer renderer)
    {
        var frame = new ReferenceFrames().Root;
        renderer.Light = new DirectionalLight(frame, new double3(0.15, 0.3, -1), new float3(1.4f, 1.35f, 1.3f), 0.2f);
        var tree = FixtureContent.WithSmallImpostor(FixtureContent.Tree());
        var bark = new Material { BaseColor = FixtureContent.Bark, Roughness = 0.9f };
        var leaf = new Material
        {
            BaseColorTexture = renderer.CreateTexture(FixtureContent.Map("twig-albedo")),
            NormalTexture = renderer.CreateTexture(FixtureContent.Map("twig-normal")),
            AlphaMode = AlphaMode.Mask,
            DoubleSided = true,
            Foliage = true,
        };
        var mesh = renderer.CreateMesh(tree, [bark, leaf], VertexKind.Foliage);
        var sphere = tree.Sphere;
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

    // What a game asks for something that hangs in this wind (Renderer.WindAt): the wind's way and half to one and a half times its speed, another
    // one a few metres on, and still air once there is none.
    private static void AssertGustsByPlace(Renderer renderer, FrameId frame)
    {
        var (wind, slowest, fastest) = (renderer.Wind, double.MaxValue, 0.0);
        for (var metres = 0; metres < 200; metres += 3)
        {
            var air = renderer.WindAt(new UniversePosition(frame, new double3(metres, 0, metres * 0.4)));
            var speed = air.Length();
            Assert.Equal(1, double3.Dot(air, wind.Direction) / (speed * wind.Direction.Length()), 1e-9);
            (slowest, fastest) = (Math.Min(slowest, speed), Math.Max(fastest, speed));
        }

        Assert.InRange(slowest, 7, 13);
        Assert.InRange(fastest, 15, 21);
        renderer.Wind = wind with { Speed = 0 };
        Assert.Equal(default, renderer.WindAt(new UniversePosition(frame, default)));
        renderer.Wind = wind;
    }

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
            .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() })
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
