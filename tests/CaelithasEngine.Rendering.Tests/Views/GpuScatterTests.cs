using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Views;

// Gpu: grass placed by the GPU Scatter on the real device (lavapipe under Xvfb in the nightly job), under
// synchronization validation, on the Nodes around a face edge of a small body, with rocks from the CPU Scatter that
// the grass keeps clear of.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class GpuScatterTests : IDisposable
{
    private const int GrassLayer = 1;

    // The Procedural Scatter tests' hilly body: level 12, 77 m Nodes.
    private static readonly TerrainSurface Ground = new TerrainGenerator().Generate(
        new TerrainRecipe { Seed = Seed.From(5), Radius = 200_000, BaseHeight = 400, ContinentWavelength = 200_000, DetailWavelength = 3_000, DetailHeight = 200, DetailOctaves = 8 },
        new GenContext(new GenScratch(0)));

    private static readonly ScatterRecipe Meadow = new(Seed.From(7), Ground.Radius,
    [
        new ScatterLayer("rocks", 2) { Density = 0.05, MinScale = 0.5f, MaxScale = 2 },
        new ScatterLayer("grass", 0.35) { Clearance = 1.5, MaxSlope = 40, Weights = [4, 1], MinScale = 0.8f, MaxScale = 1.3f, Gpu = true },
    ]);

    private readonly RecordingLoggerProvider _log = new();

    private string ValidationErrors => string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message));

    public void Dispose() => _log.Dispose();

    // The parity probe: on every Node, across a face edge and around a cube corner too, the GPU keeps the cells the CPU
    // mirror keeps, with the same priorities and variants, though Frames that never began (a minimised window) came
    // first. Then the meadow matches its golden, and placing a Node again each Frame never blanks it and allocates
    // nothing.
    [Fact]
    public void Grass_keeps_the_CPU_mirrors_cells_and_priorities_across_a_face_edge_and_a_corner_matches_its_golden_and_allocates_nothing()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(folder);
        var renderer = host.Game.Rendering;
        var frame = new ReferenceFrames().Root;
        var centre = new UniversePosition(frame, default);
        var scatter = new ScatterGenerator().Generate(Meadow, new GenContext(new GenScratch(0)));
        var grass = renderer.AddScatter(scatter, GrassLayer, centre, Clumps(renderer));
        grass.Probing = true;

        // The camera 20 m inside the last Node of face 1, looking over the edge onto face 2's Nodes.
        var node = new NodeId(1, scatter.Level, (1 << scatter.Level) - 1, 1_500);
        var side = 1 << scatter.Level;
        var direction = CubeSphere.Direction(1, (side - 0.25) / side, (node.Y + 0.5) / side);
        var ahead = CubeSphere.Direction(1, 1, (node.Y + 0.9) / side);
        var terrain = renderer.AddTerrain(Ground, centre, new TerrainOptions { PixelError = 2, Threads = 4, Priority = ThreadPriority.Normal });
        var walker = new GroundCamera(Ground, centre, direction, ahead - direction) { Pitch = -0.3 };
        walker.Camera.VerticalFieldOfView = 1.0;
        renderer.AddView(walker.Camera);
        renderer.Light = new DirectionalLight(frame, direction + ((ahead - direction) * -3e3), new float3(1.3f, 1.25f, 1.2f), 0.25f);

        // The 3 × 3 Nodes there, and those around the corner where faces 4, 0 and 2 meet, the third face's too.
        var corner = new NodeId(4, scatter.Level, 0, side - 1);
        var nodes = new List<NodeId>();
        foreach (var middle in new[] { node, corner })
        {
            for (var dy = -1; dy <= 1; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (ScatterGround.TryGetNeighbour(middle, dx, dy, out var neighbour))
                    {
                        nodes.Add(neighbour);
                    }
                }
            }
        }

        ScatterGround.TryGetNeighbour(new NodeId(4, scatter.Level, 0, side - 2), 1, 0, out var across);
        Assert.True(ScatterGround.TryGetNeighbour(across, 0, 1, out var third));
        nodes.Add(third);
        nodes = [.. nodes.Distinct()];
        Assert.Contains(nodes, n => n.Face != node.Face && n.Face != corner.Face);

        var ground = new ScatterGround();
        var mirror = new Dictionary<NodeId, ScatterProbe[]>();
        foreach (var placed in nodes)
        {
            ground.Build(Ground, placed);
            var chunk = new ScatterChunk(scatter);
            scatter.PlaceMirror(ground, chunk);
            grass.Place(ground, chunk);
            mirror[placed] = Probes(chunk);
        }

        // Frames that never begin still prepare, so each would start more Nodes than the next recorded Frame takes.
        for (var i = 0; i < 6; i++)
        {
            renderer.ViewPass!.Prepare(new int2(320, 240));
        }

        var quiet = 0;
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                var settled = renderer.Scatter!.Pending == 0 && terrain.Stats is { Requested: 0, Integrated: 0 } && terrain.Pool.PendingCount == 0;
                quiet = settled ? quiet + 1 : 0;
                return quiet >= 3;
            },
            "the GPU Scatter and terrain streaming to settle");

        foreach (var placed in nodes)
        {
            var expected = mirror[placed];
            Assert.True(expected.Length > 1_000, $"Only {expected.Length} grass clumps on {placed}.");
            Assert.True(grass.Probes.TryGetValue(placed, out var actual), $"The GPU placed nothing on {placed}.");
            Assert.Equal(expected, actual.OrderBy(probe => probe.Key).ToArray());
        }

        Assert.Equal(nodes.Count, grass.Drawn);
        Assert.Equal(mirror.Values.Sum(probes => probes.Length), grass.Instances);
        var path = Shoot(host, folder, "scatter-grass");
        Goldens.AssertMatches(path, Goldens.RendererOf(renderer.Timings.Report().Driver), "scatter-grass");

        // A Node placed again each Frame keeps drawing its earlier grass until the new counts are back.
        grass.Probing = false;
        var last = new ScatterChunk(scatter);
        scatter.PlaceMirror(ground, last);
        var fewest = int.MaxValue;
        Allocations.AssertNone(
            () =>
            {
                grass.Place(ground, last);
                host.Client.RunFrame();
                fewest = Math.Min(fewest, grass.Drawn);
            },
            runs: 10);
        Assert.Equal(nodes.Count, fewest);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
        Assert.True(renderer.RemoveScatter(grass));
        Assert.Equal(0, grass.Drawn);
    }

    // The mirror's grass as the GPU probe reports it: each cell's key, its priority from the layer's Seed, and the
    // variant, in key order.
    private static ScatterProbe[] Probes(ScatterChunk chunk)
    {
        var seed = Meadow.Seed.Derive(Meadow.Layers[GrassLayer].Name);
        var keys = chunk.Keys(GrassLayer);
        var instances = chunk.Layer(GrassLayer);
        var probes = new ScatterProbe[keys.Length];
        for (var i = 0; i < keys.Length; i++)
        {
            probes[i] = new ScatterProbe(keys[i], (int)((seed.At(keys[i]).Value >> 12) & 0xFFF), instances[i].Variant);
        }

        return [.. probes.OrderBy(probe => probe.Key)];
    }

    // A meadow clump and a flowering one, two-sided blades and petals.
    private static Mesh[] Clumps(Renderer renderer)
    {
        var context = new GenContext(new GenScratch(64 << 20));
        var generator = new MaterialTextureGenerator();
        var blade = new Material
        {
            BaseColorTexture = renderer.CreateTexture(generator.Generate(GrassMaterials.Blade(Seed.From(41)), context).Albedo),
            DoubleSided = true,
        };
        var petals = new Material
        {
            BaseColorTexture = renderer.CreateTexture(generator.Generate(GrassMaterials.Petals(Seed.From(42), 236, 196, 40), context).Albedo),
            DoubleSided = true,
        };
        var grass = new GrassGenerator();
        return
        [
            renderer.CreateMesh(grass.Generate(GrassSpecies.Meadow(Seed.From(3)), context), [blade, petals], VertexKind.Foliage),
            renderer.CreateMesh(grass.Generate(GrassSpecies.Flowers(Seed.From(4)), context), [blade, petals], VertexKind.Foliage),
        ];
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
                MainWindow = new WindowOptions { Title = nameof(GpuScatterTests), Size = new int2(320, 240) },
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
            "the screenshot");
        Assert.True(shot.IsWritten, shot.Failure);
        return path;
    }
}
