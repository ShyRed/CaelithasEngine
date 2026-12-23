using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using System.Runtime.InteropServices;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Tests.Fixtures;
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

        // Grass blades too, from each Node's Grass Field, bare at the rocks (N6b).
        var fields = new GrassFieldGenerator().Generate(Field, new GenContext(new GenScratch(0)));
        var margin = scatter.WithMargin(fields.MarginFor(scatter));

        // The camera 20 m inside the last Node of face 1, looking over the edge onto face 2's Nodes.
        var node = new NodeId(1, scatter.Level, (1 << scatter.Level) - 1, 1_500);
        var side = 1 << scatter.Level;
        var direction = CubeSphere.Direction(1, (side - 0.25) / side, (node.Y + 0.5) / side);
        var ahead = CubeSphere.Direction(1, 1, (node.Y + 0.9) / side);
        var terrain = renderer.AddTerrain(Ground, centre, new TerrainOptions { PixelError = 2 });
        var walker = new GroundCamera(Ground, centre, direction, ahead - direction) { Pitch = -0.3 };
        walker.Camera.VerticalFieldOfView = 1.0;
        var view = renderer.AddView(walker.Camera);
        var blades = renderer.AddGrass(centre);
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
        var field = new GrassField();
        var twins = new Dictionary<NodeId, BladeTwin>();
        var covers = new List<CoverTwin>();
        foreach (var placed in nodes)
        {
            ground.Build(Ground, placed);
            var chunk = new ScatterChunk(scatter);
            scatter.PlaceMirror(ground, chunk);
            grass.Place(ground, chunk);
            mirror[placed] = Probes(chunk);
            var around = new ScatterChunk(margin);
            margin.Place(ground, around);
            fields.Build(ground, around, field);
            Assert.True(blades.Place(ground, around, field));
            twins[placed] = BladeTwin.Of(ground, around, field);
            covers.Add(CoverTwin.Of(ground, around, field));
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
                var settled = renderer.Scatter!.Pending == 0 && terrain.Stats is { Requested: 0, Integrated: 0 } && terrain.Pool.PendingCount == 0
                    && blades.Drawn == nodes.Count;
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
        // The blades grow in over their Nodes' first quarter second (GrassDraw's arrival), on the fake clock.
        host.Time.Advance(TimeSpan.FromSeconds(0.5));
        host.Client.RunFrame();
        CompareBlades(host, renderer, walker.Camera, centre, twins);
        var path = Shoot(host, folder, "scatter-grass");
        view.ShadingPreset = ShadingPreset.Anime;
        var anime = Shoot(host, folder, "scatter-grass-anime");
        view.ShadingPreset = ShadingPreset.Photoreal;

        // After the goldens, which it would move: the Ground Cover map against its twin, across a move and an anchor.
        CompareCover(host, renderer, walker, covers, blades, node, again =>
        {
            ground.Build(Ground, again);
            var around = new ScatterChunk(margin);
            margin.Place(ground, around);
            fields.Build(ground, around, field);
            return blades.Place(ground, around, field);
        });
        var driver = Goldens.RendererOf(renderer.Timings.Report().Driver);
        Assert.Multiple(
            () => Goldens.AssertMatches(path, driver, "scatter-grass"),
            () => Goldens.AssertMatches(anime, driver, "scatter-grass-anime"));

        // A Node placed again each Frame keeps drawing its earlier grass until the new counts are back.
        grass.Probing = false;
        var last = new ScatterChunk(scatter);
        scatter.PlaceMirror(ground, last);
        var fewest = int.MaxValue;
        // The walk redraws the Ground Cover map on most Frames, as it passes a step of its centre, which allocates nothing
        // either.
        Allocations.AssertNone(
            () =>
            {
                grass.Place(ground, last);
                walker.Walk(GroundCover.Texel * GroundCover.CentreStep, 0);
                host.Client.RunFrame();
                fewest = Math.Min(fewest, grass.Drawn);
            },
            runs: 10);
        Assert.Equal(nodes.Count, fewest);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
        Assert.True(renderer.RemoveScatter(grass));
        Assert.Equal(0, grass.Drawn);

        // The blades draw without foliage before them too (#311): most of the picture is theirs.
        var sward = PngImage.Read(Shoot(host, folder, "blades-alone"));
        Assert.True(renderer.RemoveGrass(blades));
        var bare = PngImage.Read(Shoot(host, folder, "bare"));
        var covered = 0;
        for (var i = 0; i < bare.Samples.Length; i += bare.Channels)
        {
            covered += sward.Samples.AsSpan(i, bare.Channels).SequenceEqual(bare.Samples.AsSpan(i, bare.Channels)) ? 0 : 1;
        }

        Assert.True(covered > 320 * 240 / 2, $"Without foliage, the blades cover {covered} pixels.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // The CPU layers' Stand-ins (ADR 0031): a placed Node, which fades in over its first quarter second on the GPU, draws
    // nothing while no rock of its species has a mesh; then
    // both variants draw the first mesh to arrive; then the variant whose own mesh arrives draws it and the Stand-in
    // together, on the two sides of the arrival's dither, until CpuScatterLayers.ArrivalSeconds have passed.
    // Meanwhile each keeps its own Anime outline.
    [Fact]
    public void CPU_Scatter_instances_draw_a_Stand_in_of_their_species_before_their_own_variant_exists_then_fade_over_to_it()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(folder);
        var renderer = host.Game.Rendering;
        var centre = new UniversePosition(new ReferenceFrames().Root, default);
        var recipe = new ScatterRecipe(Seed.From(7), Ground.Radius, [new ScatterLayer("rocks", 2) { Density = 0.3, Weights = [1, 1], MinScale = 1, MaxScale = 1 }]);
        var scatter = new ScatterGenerator().Generate(recipe, new GenContext(new GenScratch(0)));
        var layers = renderer.AddScatter(scatter, centre, [new ScatterVariant(0, VertexKind.Static), new ScatterVariant(0, VertexKind.Static)]);

        // Straight down from 300 m over the middle of a Node of face 1, which the View holds whole.
        var side = 1 << scatter.Level;
        var node = new NodeId(1, scatter.Level, side / 2, side / 2);
        var direction = CubeSphere.Direction(1, (node.X + 0.5) / side, (node.Y + 0.5) / side);
        var walker = new GroundCamera(Ground, centre, direction, CubeSphere.Direction(1, (node.X + 0.5) / side, (node.Y + 0.9) / side) - direction)
        {
            EyeHeight = 300,
            Pitch = -Math.PI / 2,
        };
        walker.Camera.VerticalFieldOfView = 1.2;
        renderer.AddView(walker.Camera);
        var ground = new ScatterGround();
        ground.Build(Ground, node);
        var chunk = new ScatterChunk(scatter);
        scatter.Place(ground, chunk);
        var first = 0;
        var second = 0;
        foreach (var rock in chunk.Layer(0))
        {
            first += rock.Variant == 0 ? 1 : 0;
            second += rock.Variant == 1 ? 1 : 0;
        }

        Assert.True(first > 0 && second > 0, $"{first} and {second} rocks of each variant.");
        layers.Place(chunk);
        Eventually.Until(() => Run(host, () => layers.Drawn == 1), "the Node reaches the GPU");
        Assert.False(layers.Showing);
        Assert.False(layers.Draws(0));
        Assert.Equal(0, Settled(host).ViewInstances);

        // The Node's own fade-in from its first Frame on the GPU ends first, so only the variants' arrivals fade below.
        host.Time.Advance(TimeSpan.FromSeconds(CpuScatterLayers.ArrivalSeconds));

        // The second variant's mesh: every rock draws it, the first variant's as its Stand-in.
        var small = Cubes(renderer, 1);
        var large = Cubes(renderer, 2);
        layers.SetVariant(1, large);
        Eventually.Until(() => Run(host, () => layers.Showing), "the Stand-in shows");
        Assert.Equal(first + second, Settled(host).ViewInstances);
        Assert.True(layers.Draws(0));
        Assert.True(layers.ShowsWithin(direction, 100), "the Node shows whole near the eye, its Stand-in still fading in on a clock that stands still");

        // The first variant's own mesh: fading in, both it and the Stand-in draw its rocks while the clock stands still.
        layers.SetVariant(0, small);
        Assert.Equal((2 * first) + second, Settled(host).ViewInstances);
        host.Time.Advance(TimeSpan.FromSeconds(CpuScatterLayers.ArrivalSeconds));
        var settled = Settled(host);
        Assert.Equal(first + second, settled.ViewInstances);
        Assert.Equal((first * 12L) + (second * 24L), settled.ViewTriangles);
        Assert.True(renderer.RemoveScatter(layers));

        // Trees under Anime from 38 m up: a trunk 1.2 m thick stands in, and has an outline; the first variant's own mesh
        // is a twig too thin for one. Halfway through the fade, half of the Stand-in's outline is there: it goes by the
        // trunk's radii (VertexRadii), not by the twig's.
        walker.EyeHeight = 38;
        walker.Walk(0, 0);
        renderer.PostEffects = PostEffects.None;
        renderer.Light = new DirectionalLight(centre.Frame, direction, new float3(1.3f), 0.3f);
        var view = renderer.Views[0];
        view.ShadingPreset = ShadingPreset.Anime;
        view.SkyColor = new float3(0.6f);
        layers = renderer.AddScatter(scatter, centre, [new ScatterVariant(0, VertexKind.Foliage), new ScatterVariant(0, VertexKind.Foliage)]);
        layers.Place(chunk);
        Eventually.Until(() => Run(host, () => layers.Drawn == 1), "the Node reaches the GPU again");
        layers.SetVariant(1, Tree(0.6f));
        Eventually.Until(() => Run(host, () => layers.Showing), "the trunk shows");
        host.Time.Advance(TimeSpan.FromSeconds(CpuScatterLayers.ArrivalSeconds));
        var before = Outline("swap-before");
        layers.SetVariant(0, Tree(0.01f));
        host.Client.RunFrame();
        host.Time.Advance(TimeSpan.FromSeconds(CpuScatterLayers.ArrivalSeconds / 2));
        var during = Outline("swap-during");
        host.Time.Advance(TimeSpan.FromSeconds(CpuScatterLayers.ArrivalSeconds));
        var after = Outline("swap-after");
        TestContext.Current.TestOutputHelper?.WriteLine($"Outline pixels: {before} before the swap, {during} during, {after} after");
        Assert.True(before > after + 200, $"{before} outline pixels before the swap and {after} after.");
        // 0.65 of the difference; the twig's radii leave 0.37 of it, dark dither between the two meshes.
        Assert.True(during - after > 0.5 * (before - after), $"{during} outline pixels halfway, from {before} to {after}.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);

        // A leaning tube, so that it shows its side from above.
        Mesh Tree(float radius)
        {
            var (vertices, indices) = FoliageTests.Branch(radius, length: 3, lean: 1);
            return renderer.CreateMesh(vertices, indices, [], new Material { BaseColor = new float4(0.9f, 0.9f, 0.9f, 1) }, VertexKind.Foliage);
        }

        // The pixels far darker than the sky and than a lit side with a line of the depth pass on it.
        int Outline(string name)
        {
            Settled(host);
            var png = PngImage.Read(Shoot(host, folder, name));
            double Brightness(int x, int y) => Enumerable.Range(0, 3).Sum(c => Math.Pow((double)png.Sample(x, y, c) / png.Max, 2.2));
            return Enumerable.Range(0, png.Width * png.Height).Count(i => Brightness(i % png.Width, i / png.Width) < 0.12 * 3 * 0.6);
        }
    }

    // The blades' Grass Field: N6a's meadow with the rocks' footprints bare.
    private static readonly GrassFieldRecipe Field = new()
    {
        Seed = Seed.From(9),
        // The rocks stand in for trees too: their crowns' shade lays litter, which the Ground Cover map carries whole.
        Layers = [new GrassFieldLayer(Footprint: 0.6f, Fade: 0.4f, Crown: 2, Opacity: 0.65f)],
    };

    // The blade diagnostic (N6b's plan: a diagnostic, not a gate): every blade the GPU drew on a Node is a candidate of
    // the CPU twin (BladePlacement), and on every tile where the GPU drew any, the twin's sure blades (rolls more than
    // 0.002 inside their threshold, taller than the GPU's 1 cm floor) are all there.
    private static void CompareBlades(TestHost host, Renderer renderer, Camera camera, UniversePosition centre, Dictionary<NodeId, BladeTwin> twins)
    {
        var draw = renderer.Grass!;
        draw.Probing = true;
        for (var i = 0; i < Swapchain.FramesInFlight + 2; i++)
        {
            host.Client.RunFrame();
        }

        draw.Probing = false;
        var probe = draw.Probe.ToArray();
        Assert.True(probe.Length > 1_000, $"Only {probe.Length} blades came back.");
        var eye = camera.Position.Offset;
        var compared = 0;
        foreach (var (node, twin) in twins)
        {
            var gpu = probe.Where(b => b.Node == node).Select(b => b.Root).ToArray();
            if (gpu.Length == 0)
            {
                continue;
            }

            var offset = eye - (centre.Offset + twin.Origin);
            var report = twin.Compare(gpu, new float3((float)offset.X, (float)offset.Y, (float)offset.Z), draw.Distances);
            // Float rounding may move a root across a 5 mm cell's edge: a thousandth of the blades may miss their cell.
            Assert.True(report.Unknown * 1_000 <= gpu.Length, $"{report.Unknown} of {gpu.Length} GPU blades on {node} are no candidate of the twin.");
            Assert.True(report.Missing * 1_000 <= report.Sure, $"{report.Missing} of the twin's {report.Sure} sure blades on {node}'s drawn tiles are missing.");
            compared += gpu.Length;
        }

        Assert.True(compared > 1_000, $"Only {compared} blades compared.");
    }

    // The Ground Cover map against its CPU twin (GroundCover.Twin): each drawn texel the GPU resolved holds what the twin
    // resolves from the same fields, and a whole-texel move of the camera shifts the map by whole texels and changes no
    // texel's ground, so the second drawing is the first moved. A move redraws only the band that enters, a Node's change
    // only its footprint, and the map holds exactly what a whole redraw at that centre draws. A walk past the anchor's
    // reach draws the next anchor's plane into the other layer, which fades in from the last over GroundCover.FadeSeconds
    // on the fake clock, and holds the twin's too. Float rounding may move a ground point across a texel's edge: a
    // hundredth of the texels may differ from the twin's.
    private static void CompareCover(TestHost host, Renderer renderer, GroundCamera walker, List<CoverTwin> twins, GrassLayer blades, NodeId under, Func<NodeId, bool> placeAgain)
    {
        var cover = renderer.GroundCover!;
        cover.Probing = true;
        // A walk, then its drawing; one that passes no new anchor redraws only bands.
        (uint[] Sward, uint[] Ground, GroundCover.MapFrame Frame) Draw(double metres, bool band = true)
        {
            var wholes = cover.WholeRedraws;
            walker.Walk(metres, 0);
            for (var i = 0; i < Swapchain.FramesInFlight + 2; i++)
            {
                host.Client.RunFrame();
            }

            renderer.Gpu.Device.WaitIdle();
            var (sward, ground) = cover.ReadProbe();
            if (band)
            {
                Assert.Equal(wholes, cover.WholeRedraws);
            }

            return (sward, ground, cover.ProbedFrame);
        }

        // Each walk passes a step of the map's centre (GroundCover.CentreStep texels, 4 m), which redraws it: 6 m projects
        // to at least 4.2 m on its east or north axis, whatever the heading.
        var splatted = cover.SplattedNodes;
        var first = Draw(6);
        var second = Draw(6);
        Assert.True(cover.SplattedNodes == splatted, $"The bands at the map's edge splatted {cover.SplattedNodes - splatted} Nodes, though no footprint meets them.");
        AsWhole(second);

        // A band enters at the map's edge, past these fields: 100 m away from them, then back, so the wide band that
        // enters crosses them.
        var away = Draw(-100);
        AsWhole(away);
        splatted = cover.SplattedNodes;
        var back = Draw(100);
        Assert.InRange(cover.SplattedNodes - splatted, 1, twins.Count - 1);
        var (bandA, bandB, _) = GroundCover.BandsOf(back.Frame.Shift - away.Frame.Shift);
        var fielded = 0;
        for (var y = 0; y < GroundCover.Side; y++)
        {
            for (var x = 0; x < GroundCover.Side; x++)
            {
                var inBand = (x >= bandA.X && y >= bandA.Y && x < bandA.Z && y < bandA.W) || (x >= bandB.X && y >= bandB.Y && x < bandB.Z && y < bandB.W);
                fielded += inBand && Unpack(back.Ground[(y * GroundCover.Side) + x]).Y > 0.5 ? 1 : 0;
            }
        }

        Assert.True(fielded > 1_000, $"Only {fielded} texels of the band hold a field.");
        AsWhole(back);

        // The Node under the camera leaves, comes back and grows in by quarters: each redraws only its footprint (#292).
        const int Middle = (GroundCover.Side / 2 * GroundCover.Side) + (GroundCover.Side / 2);
        Assert.True(blades.Remove(under));
        AsFootprint(redraws: 1, known: 0);
        Assert.True(placeAgain(under));
        AllDraw();
        for (var quarter = 1; quarter <= GroundCover.ArrivalSteps; quarter++)
        {
            host.Time.Advance(TimeSpan.FromSeconds(GrassDraw.GrowSeconds / GroundCover.ArrivalSteps));
            AsFootprint(redraws: 1, known: (float)quarter / GroundCover.ArrivalSteps);
        }

        // Three Nodes leave as the camera walks: a band, then a band and a footprint, then the two others, a Frame each.
        Assert.True(ScatterGround.TryGetNeighbour(under, 0, 1, out var ahead));
        Assert.True(ScatterGround.TryGetNeighbour(under, 0, -1, out var behind));
        var (wholeBefore, nodesBefore) = (cover.WholeRedraws, cover.RedrawsForNodes);
        foreach (var gone in (NodeId[])[under, ahead, behind])
        {
            Assert.True(blades.Remove(gone));
        }

        for (var i = 0; i < 2; i++)
        {
            walker.Walk(6, 0);
            host.Client.RunFrame();
            Assert.Equal(nodesBefore + i, cover.RedrawsForNodes);
        }

        var left = Draw(0);
        Assert.Equal((wholeBefore, nodesBefore + 3), (cover.WholeRedraws, cover.RedrawsForNodes));
        AsWhole(left);

        // They come back full grown while the camera walks home.
        foreach (var again in (NodeId[])[under, ahead, behind])
        {
            Assert.True(placeAgain(again));
        }

        AllDraw();
        host.Time.Advance(TimeSpan.FromSeconds(2 * GrassDraw.GrowSeconds));
        wholeBefore = cover.WholeRedraws;
        var home = Draw(-12);
        Assert.Equal(wholeBefore, cover.WholeRedraws);
        Assert.Equal(back.Frame, home.Frame);
        AsWhole(home);
        Assert.Equal(back.Sward, home.Sward);

        cover.Probing = false;
        Assert.True(Unpack(first.Ground[(GroundCover.Side / 2 * GroundCover.Side) + (GroundCover.Side / 2)]).Y > 0.9, "The map has no field under the camera.");

        Twin(first);
        Twin(second);

        // The second drawing is the first, moved by whole texels on the same plane.
        Assert.Equal(first.Frame.East, second.Frame.East);
        var step = second.Frame.Centre - first.Frame.Centre;
        var dx = (int)Math.Round(Dot(step, first.Frame.East) / GroundCover.Texel);
        var dy = (int)Math.Round(Dot(step, first.Frame.North) / GroundCover.Texel);
        Assert.True(dx != 0 || dy != 0, "The camera's walk did not move the map.");
        Assert.True(dx % GroundCover.CentreStep == 0 && dy % GroundCover.CentreStep == 0, $"The map moved by ({dx}, {dy}) texels, not whole steps.");
        var shifted = 0;
        var moved = 0;
        for (var y = 8; y < GroundCover.Side - 8; y += 2)
        {
            for (var x = 8; x < GroundCover.Side - 8; x += 2)
            {
                var (u, v) = (x + dx, y + dy);
                if (u < 0 || v < 0 || u >= GroundCover.Side || v >= GroundCover.Side || Unpack(second.Ground[(y * GroundCover.Side) + x]).Y < 0.5)
                {
                    continue;
                }

                shifted++;
                var a = (u + (v * GroundCover.Side), (y * GroundCover.Side) + x);
                moved += Close(Unpack(first.Sward[a.Item1]), Unpack(second.Sward[a.Item2])) && Close(Unpack(first.Ground[a.Item1]), Unpack(second.Ground[a.Item2])) ? 0 : 1;
            }
        }

        Assert.True(shifted > 5_000, $"Only {shifted} texels compared across the move.");
        Assert.True(moved * 100 <= shifted, $"{moved} of {shifted} texels changed their ground across a whole-texel move.");

        // A new anchor: the other layer, the last anchor's plane kept for the fade, which ends on the fake clock.
        cover.Probing = true;
        cover.AnchorReach = 1;
        var third = Draw(1.7, band: false);
        cover.AnchorReach = GroundCover.DefaultAnchorReach;
        cover.Probing = false;
        Assert.NotEqual(second.Frame.Layer, third.Frame.Layer);
        Assert.Equal(back.Frame.Centre, cover.Previous.Centre);
        Assert.True(cover.Fade < 1, $"The new anchor's map has faded in at once ({cover.Fade}).");
        host.Time.Advance(TimeSpan.FromSeconds(GroundCover.FadeSeconds + 0.1));
        host.Client.RunFrame();
        Assert.Equal(1f, cover.Fade);
        Twin(third);

        void AllDraw() => Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return blades.Drawn == twins.Count;
            },
            "the Nodes placed again to draw");

        // One Node's change redraws its footprint alone and leaves the map as a whole redraw would. known: the share
        // of a full field under the camera then.
        void AsFootprint(int redraws, float known)
        {
            var before = cover.RedrawsForNodes;
            var nodes = cover.SplattedNodes;
            var drawn = Draw(0);
            Assert.Equal(before + redraws, cover.RedrawsForNodes);
            Assert.InRange(cover.SplattedNodes - nodes, 1, 9);
            Assert.Equal(known, Unpack(drawn.Ground[Middle]).Y, 0.01f);
            AsWhole(drawn);
        }

        // The last walks redrew only their bands; the map holds, bit for bit, what a whole redraw at that centre draws.
        void AsWhole((uint[] Sward, uint[] Ground, GroundCover.MapFrame Frame) drawn)
        {
            var wholes = cover.WholeRedraws;
            cover.RedrawWhole();
            var whole = Draw(0, band: false);
            Assert.Equal(drawn.Frame, whole.Frame);
            Assert.Equal(wholes + 1, cover.WholeRedraws);
            Assert.True(drawn.Sward.AsSpan().SequenceEqual(whole.Sward), "The scrolled sward map differs from a whole redraw.");
            Assert.True(drawn.Ground.AsSpan().SequenceEqual(whole.Ground), "The scrolled ground map differs from a whole redraw.");
        }

        // The twin, from a drawing's plane, against that drawing.
        void Twin((uint[] Sward, uint[] Ground, GroundCover.MapFrame Frame) drawing)
        {
            var sums = new uint[GroundCover.Planes * GroundCover.Side * GroundCover.Side];
            var east = Narrow(drawing.Frame.East);
            var north = Narrow(drawing.Frame.North);
            foreach (var twin in twins)
            {
                GroundCover.Twin(twin.Texels, twin.Points, Narrow(twin.Origin - drawing.Frame.Anchor), east, north, 1, sums, shift: drawing.Frame.Shift);
            }

            var compared = 0;
            var differ = 0;
            var littered = 0;
            for (var y = 0; y < GroundCover.Side; y += 3)
            {
                for (var x = 0; x < GroundCover.Side; x += 3)
                {
                    var t = (y * GroundCover.Side) + x;
                    var (sward, ground) = GroundCover.TwinResolve(sums, x, y, drawing.Frame.Shift);
                    if (ground.Y < 0.5)
                    {
                        continue;
                    }

                    compared++;
                    littered += ground.X > 0.1f ? 1 : 0;
                    differ += Close(Unpack(drawing.Sward[t]), sward) && Close(Unpack(drawing.Ground[t]), ground) ? 0 : 1;
                }
            }

            Assert.True(compared > 5_000, $"Only {compared} map texels hold a field.");
            Assert.True(differ * 100 <= compared, $"{differ} of {compared} map texels differ from the twin's.");

            // The map carries the litter and the drifts' colour (N6c-2's critique: litter not stripped by the fallen
            // leaves, flowers past their heads), so both must be there to compare.
            Assert.True(littered * 20 >= compared, $"Only {littered} of {compared} map texels hold litter.");
            Assert.True(twins.Sum(t => t.Texels.Count(x => x.FlowersByte >= 64)) > 1_000, "The fields hold no flower drifts.");
        }

        static float4 Unpack(uint word) => new((word & 0xFF) / 255f, ((word >> 8) & 0xFF) / 255f, ((word >> 16) & 0xFF) / 255f, (word >> 24) / 255f);
        static bool Close(float4 a, float4 b) =>
            Math.Abs(a.X - b.X) <= 2.5f / 255 && Math.Abs(a.Y - b.Y) <= 2.5f / 255 && Math.Abs(a.Z - b.Z) <= 2.5f / 255 && Math.Abs(a.W - b.W) <= 2.5f / 255;
        static float3 Narrow(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);
        static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
    }

    // One Frame, then the condition.
    private static bool Run(TestHost host, Func<bool> condition)
    {
        host.Client.RunFrame();
        return condition();
    }

    // The draw counts once the GPU has finished the Frames recorded with what the CPU holds now.
    private static DrawCounts Settled(TestHost host)
    {
        for (var i = 0; i < 6; i++)
        {
            host.Client.RunFrame();
        }

        return host.Game.Rendering.DrawCounts;
    }

    // Cubes side by side, 1 m each, standing on the origin: 12 triangles a cube.
    private static Mesh Cubes(Renderer renderer, int cubes)
    {
        uint[] faces = [0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5];
        var vertices = new MeshVertex[cubes * 8];
        var indices = new uint[cubes * faces.Length];
        for (var c = 0; c < cubes; c++)
        {
            for (var i = 0; i < 8; i++)
            {
                vertices[(c * 8) + i] = new MeshVertex(new float3(c + (i & 1) - 0.5f, (i >> 1) & 1, ((i >> 2) & 1) - 0.5f), new float3(0, 1, 0));
            }

            for (var i = 0; i < faces.Length; i++)
            {
                indices[(c * faces.Length) + i] = faces[i] + (uint)(c * 8);
            }
        }

        return renderer.CreateMesh(vertices, indices);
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

    // The fixture meadow clump and flowering one, flat two-sided blades and petals.
    private static Mesh[] Clumps(Renderer renderer)
    {
        var blade = new Material { BaseColor = FixtureContent.Blade, Roughness = 0.75f, DoubleSided = true };
        var petals = new Material { BaseColor = FixtureContent.Petals, Roughness = 0.6f, DoubleSided = true };
        return
        [
            renderer.CreateMesh(FixtureContent.Grass("meadow"), [blade, petals], VertexKind.Foliage),
            renderer.CreateMesh(FixtureContent.Grass("flowers"), [blade, petals], VertexKind.Foliage),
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

// One Node's blades on the CPU (BladePlacement) for the diagnostic above: its field and drawn ground as GrassDraw uploads
// them, its candidates and, for a camera, the blades it keeps.
internal sealed class BladeTwin
{
    private readonly uint2[] _field;
    private readonly float3[] _ground;
    private readonly uint _hash;

    private BladeTwin(uint2[] field, float3[] ground, uint hash, double3 origin)
    {
        _field = field;
        _ground = ground;
        _hash = hash;
        Origin = origin;
    }

    public double3 Origin { get; }

    public static BladeTwin Of(ScatterGround ground, ScatterChunk placed, GrassField field)
    {
        Assert.True(ground.TryGetChunk(0, 0, out var chunk));
        var points = new float3[SurfaceChunk.Samples * SurfaceChunk.Samples];
        for (var j = 0; j < SurfaceChunk.Samples; j++)
        {
            for (var i = 0; i < SurfaceChunk.Samples; i++)
            {
                var p = chunk.Points[SurfaceChunk.IndexOf(i, j)] - placed.Origin;
                points[(j * SurfaceChunk.Samples) + i] = new float3((float)p.X, (float)p.Y, (float)p.Z);
            }
        }

        var node = placed.Node;
        var hash = BladePlacement.Hash(BladePlacement.Hash((uint)((node.Face << 8) | node.Level), (uint)node.X), (uint)node.Y);
        return new BladeTwin(MemoryMarshal.Cast<GrassFieldTexel, uint2>(field.Texels).ToArray(), points, hash, placed.Origin);
    }

    public (int Unknown, int Missing, int Sure) Compare(float3[] gpu, float3 camera, BladeDistances distances)
    {
        // Every candidate with grass under it, by a 5 mm cell, with its tile; then the blades the twin keeps for sure.
        var everyone = distances with { Full = 1e9f, Knee = 1e9f, Far = 1e9f };
        var buffer = new PlacedBlade[BladePlacement.MaxCandidates];
        var candidates = new Dictionary<(long, long, long), int>();
        var sure = new List<(float3 Root, int Tile)>();
        for (var y = 0; y < BladePlacement.Quads; y++)
        {
            for (var x = 0; x < BladePlacement.Quads; x++)
            {
                var tile = (y * BladePlacement.Quads) + x;
                var count = BladePlacement.Place(_field, _ground, everyone, _hash, x, y, camera, buffer);
                for (var b = 0; b < count; b++)
                {
                    candidates[Cell(buffer[b].Position)] = tile;
                }

                count = BladePlacement.Place(_field, _ground, distances, _hash, x, y, camera, buffer);
                for (var b = 0; b < count; b++)
                {
                    var blade = buffer[b];
                    var d = blade.Position - camera;
                    var share = distances.Share(MathF.Sqrt((d.X * d.X) + (d.Y * d.Y) + (d.Z * d.Z))) * blade.Density;
                    if (share - blade.Roll > 0.002f && blade.Height > 0.02f)
                    {
                        sure.Add((blade.Position, tile));
                    }
                }
            }
        }

        var drawnTiles = new HashSet<int>();
        var found = new HashSet<(long, long, long)>();
        var unknown = 0;
        foreach (var root in gpu)
        {
            var cell = Cell(root);
            if (candidates.TryGetValue(cell, out var tile))
            {
                drawnTiles.Add(tile);
                found.Add(cell);
            }
            else
            {
                unknown++;
            }
        }

        var inDrawn = sure.Where(s => drawnTiles.Contains(s.Tile)).ToArray();
        return (unknown, inDrawn.Count(s => !found.Contains(Cell(s.Root))), inDrawn.Length);
    }

    private static (long, long, long) Cell(float3 p) => ((long)MathF.Round(p.X * 200), (long)MathF.Round(p.Y * 200), (long)MathF.Round(p.Z * 200));
}

// One Node's Grass Field and ground as the Ground Cover map's twin needs them: its texels, its ground points from its
// origin, and that origin from the body's centre.
internal sealed class CoverTwin
{
    private CoverTwin(GrassFieldTexel[] texels, float3[] points, double3 origin)
    {
        Texels = texels;
        Points = points;
        Origin = origin;
    }

    public GrassFieldTexel[] Texels { get; }

    public float3[] Points { get; }

    public double3 Origin { get; }

    public static CoverTwin Of(ScatterGround ground, ScatterChunk placed, GrassField field)
    {
        Assert.True(ground.TryGetChunk(0, 0, out var chunk));
        var points = new float3[SurfaceChunk.Samples * SurfaceChunk.Samples];
        for (var j = 0; j < SurfaceChunk.Samples; j++)
        {
            for (var i = 0; i < SurfaceChunk.Samples; i++)
            {
                var p = chunk.Points[SurfaceChunk.IndexOf(i, j)] - placed.Origin;
                points[(j * SurfaceChunk.Samples) + i] = new float3((float)p.X, (float)p.Y, (float)p.Z);
            }
        }

        return new CoverTwin(field.Texels.ToArray(), points, placed.Origin);
    }
}
