using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Rendering.Bodies;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Terrain;

// Gpu: terrain on the real device (lavapipe under Xvfb in the nightly job), under synchronization validation: a
// Scripted Run that flies from orbit to the ground and walks, with its ground golden and a steady Frame; the wireframe
// Debug View over a magenta sky, where any hole between Nodes would show the sky; the ground casting into the sun's
// nearest cascade while the View looks away from it; generated ground layers meeting without a seam in each Shading
// Preset; and Anime's lines leaving the ground out. The Views pass's GPU time,
// which here is the terrain's, is logged, not asserted: budgets belong in Bench (docs/design/testing-and-ci.md).
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class TerrainRenderingTests : IDisposable
{
    private static readonly double3 Place = new(0.4, 0.7, 0.6);
    private static readonly double3 North = new(0, 0, 1);

    // The sun low over the place, so slopes shade.
    private static readonly DirectionalLight Sun = new(default, new double3(-0.7, 0.6, 0.4), new float3(1), 0.15f);

    private readonly RecordingLoggerProvider _log = new();

    [Fact]
    public void A_Scripted_Run_flies_from_orbit_to_the_ground_and_walks_then_matches_its_golden_and_a_Frame_allocates_nothing()
    {
        using var folder = new TemporaryFolder();
        var screenshot = folder.Combine("out", "terrain-ground.png");
        var timings = folder.Combine("out", "timings.json");
        using var host = Start(
            nameof(TerrainRenderingTests) + " run",
            folder,
            new int2(192, 108),
            builder => builder.Use(new FlightFeature()),
            ["--fly", "90", "--settle", "--walk", "60", "--settle", "--screenshot", screenshot, "--gpu-timing", timings, "--quit", "--timeout", "600"]);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;

        var exitCode = host.App.Run();

        Assert.True(ExitCode.Passed == (ExitCode)exitCode, $"The run ended with {(ExitCode)exitCode}.\n{Errors}");
        Goldens.AssertMatches(screenshot, Goldens.RendererOf(renderer.Timings.Report().Driver), "terrain-ground");
        host.Client.RunFrame();
        Allocations.AssertNone(host.Client.RunFrame, runs: 20);
        Report(host);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);
    }

    [Fact]
    public void The_wireframe_Debug_View_shows_no_sky_between_Nodes_and_matches_its_golden()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(TerrainRenderingTests) + " wireframe", folder, new int2(1024, 576), null, []);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.Light = Sun;
        var surface = Surface();
        var terrain = renderer.AddTerrain(surface, new UniversePosition(new ReferenceFrames().Root, default), new TerrainOptions { PixelError = 12 });
        terrain.Wireframe = true;

        // 300 km up, pitched down so the whole view is ground, the top edge 36 degrees down and the horizon 17: from
        // 350 km to 650 km out, across a level or two. A level's reach is at least one Node side, so a quad shows
        // at most a 64th of the projection scale: 21 px through a 24 degree lens at 576 px high, which keeps the lines apart.
        var walker = new GroundCamera(surface, terrain.Centre, Place, North) { EyeHeight = 300_000, Pitch = -0.838 };
        walker.Camera.VerticalFieldOfView = Math.PI * 24 / 180;
        var view = renderer.AddView(walker.Camera);
        view.SkyColor = new float3(1, 0, 1);
        Settle(host, terrain);

        var path = Shoot("terrain-wireframe");
        Goldens.AssertMatches(path, Goldens.RendererOf(renderer.Timings.Report().Driver), "terrain-wireframe");
        // From 300 km the relief hides some farther Nodes behind nearer ones: the GPU's Hi-Z cull leaves them out.
        TestContext.Current.TestOutputHelper?.WriteLine($"{terrain.Stats}");
        Assert.True(terrain.Stats.Occluded > 0, $"The Hi-Z cull hid no Node: {terrain.Stats}.");

        // At half the points, switched to while it runs: closed too, on fewer triangles. Not a quarter: through so
        // narrow a lens the error decides how far levels reach, and the half grid splits sooner to keep it.
        var full = renderer.DrawCounts.TerrainTriangles;
        renderer.Settings = renderer.Settings with { TerrainGrid = TerrainGrid.Half };
        Settle(host, terrain);
        Shoot("terrain-wireframe-half");
        Assert.InRange(renderer.DrawCounts.TerrainTriangles, 1, full - 1);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);

        // A screenshot without a pixel of sky: the only magenta, as ground and lines have as much green as red or blue, give
        // or take.
        string Shoot(string name)
        {
            var path = folder.Combine("out", name + ".png");
            var shot = renderer.TakeScreenshot(path);
            Eventually.Until(
                () =>
                {
                    host.Client.RunFrame();
                    return shot.IsFinished;
                },
                "the wireframe screenshot");
            Assert.True(shot.IsWritten, shot.Failure);
            var png = PngImage.Read(path);
            var margin = 40 * png.Max / 255;
            var sky = 0;
            for (var y = 0; y < png.Height; y++)
            {
                for (var x = 0; x < png.Width; x++)
                {
                    var green = png.Sample(x, y, 1);
                    sky += png.Sample(x, y, 0) > green + margin && png.Sample(x, y, 2) > green + margin ? 1 : 0;
                }
            }

            Assert.True(sky == 0, $"{sky} sky pixels show through the ground of {name}.");
            return path;
        }
    }

    // The sun's shadows come from all the ground the View selected, not only what it sees: looking up at the sky under
    // a sun overhead, the flat ground around the camera fills the nearest cascade's map. Casting only the Nodes in view
    // left 98% of it empty. The selection is the Scripted Run's, fine enough under the eye that the ground lies inside
    // the cascade's box.
    [Fact]
    public void Ground_out_of_view_still_fills_the_nearest_shadow_cascade()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(TerrainRenderingTests) + " casters", folder, new int2(128, 72), null, []);
        var renderer = host.Game.Rendering;
        var surface = new TerrainGenerator().Generate(
            new TerrainRecipe { Seed = new Seed(15), Radius = 6_371_000, ContinentOctaves = 3, DetailOctaves = 4, DetailHeight = 2 },
            new GenContext(new GenScratch(0)));
        var terrain = renderer.AddTerrain(
            surface, new UniversePosition(new ReferenceFrames().Root, default), new TerrainOptions { PixelError = 1, PoolSlots = 2048 });
        var walker = new GroundCamera(surface, terrain.Centre, Place, North) { Pitch = 1.3 };
        var view = renderer.AddView(walker.Camera);
        A_wall_in_the_sun_has_no_shadow_at_its_foot();
        view.Camera = walker.Camera;
        renderer.Light = new DirectionalLight(default, walker.Direction, new float3(1), 0.15f);
        Settle(host, terrain);

        // Another Terrain Grid moves the casters' vertices, so the Frame it comes in with redraws a cached cascade's ground
        // all over, that of Nodes which stay the same included.
        var views = renderer.ViewPass!;
        views.ShadowOverride = new ShadowSettings(2, 256, 400, 1, ShadowSettings.LastLevel);
        for (var f = 0; f < 4; f++)
        {
            host.Client.RunFrame();
        }

        Assert.False(RedrawnAllOver());
        renderer.Settings = renderer.Settings with { TerrainGrid = TerrainGrid.Half };
        host.Client.RunFrame();
        Assert.True(RedrawnAllOver(), "The cached cascade kept casters of the last grid.");
        renderer.Settings = renderer.Settings with { TerrainGrid = TerrainGrid.Full };

        // So does a body that jumps, to its mirror image in two coordinates too, whose signs once cancelled in its stamp.
        var home = terrain.Centre;
        terrain.Centre = home with { Offset = home.Offset + new double3(0, 1, 1) };
        Settle(host, terrain);
        Assert.False(RedrawnAllOver());
        terrain.Centre = home with { Offset = home.Offset - new double3(0, 1, 1) };
        host.Client.RunFrame();
        Assert.True(RedrawnAllOver(), "The cached cascade kept casters of a body that jumped to its mirror image.");
        terrain.Centre = home;
        views.ShadowOverride = null;
        Settle(host, terrain);

        using var readback = new Views.ViewTests.ShadowReadback(renderer.Gpu, renderer.ViewPass!.ShadowMaps);
        renderer.Graph.AddPass("shadow readback", RenderPhase.Capture, Views.ViewTests.ShadowReadback.Record, readback).KeepAlive();
        host.Client.RunFrame();
        renderer.Gpu.WaitIdle();
        var depth = readback.Read();

        var empty = depth.Count(d => d == 0);
        Assert.True(empty < depth.Length / 100, $"{empty} of {depth.Length} texels of the nearest cascade have no ground: {terrain.Stats}.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);

        // Shadows are cast by every second row and column of the ground. At the foot of a wall that grid cuts across the corner and stands out over what is drawn,
        // and dark spots lay along it, one at every second point. The sun shines straight at this wall, so nothing casts a shadow on it.
        void A_wall_in_the_sun_has_no_shadow_at_its_foot()
        {
            const double Radius = 100_000;
            var (hdr, effects, settings) = (renderer.Hdr, renderer.PostEffects, renderer.Settings);
            renderer.Hdr = HdrMode.Sdr;
            renderer.PostEffects = PostEffects.None;
            terrain.Visible = false;

            // Askew to the grid.
            var up = Place * (1 / Math.Sqrt(double3.Dot(Place, Place)));
            var north = double3.Cross(double3.Cross(up, North), up);
            north *= 1 / Math.Sqrt(double3.Dot(north, north));
            var back = (north * Math.Cos(0.4)) + (double3.Cross(north, up) * Math.Sin(0.4));
            var wall = new WallSurface(Radius, back, slope: 3, top: 60);
            var eye = up - (back * (45 / Radius));
            var camera = new GroundCamera(wall, terrain.Centre, eye * (1 / Math.Sqrt(double3.Dot(eye, eye))), back) { EyeHeight = 12, Pitch = -0.15 };
            renderer.Light = new DirectionalLight(default, (up * 0.6) - (back * 0.8), new float3(1.3f), 0.15f);
            view.Camera = camera.Camera;
            var ground = renderer.AddTerrain(wall, terrain.Centre, new TerrainOptions { MaxLevel = 10, ContactLevel = 0, PoolSlots = 2048 });
            foreach (var grid in (TerrainGrid[])[TerrainGrid.Full, TerrainGrid.Half])
            {
                renderer.Settings = renderer.Settings with { TerrainGrid = grid };
                Settle(host, ground);
                var picture = Picture(host, folder.Combine("out", $"wall-{grid}.png"));
                Assert.True(ground.Stats.Drawn > 6 && renderer.DrawCounts.ShadowTriangles > 0, $"There is no wall, or it casts no shadow: {ground.Stats}.");

                // The wall runs from left to right, so each row of the picture is about as bright all along.
                var (dark, worst) = (0, 1.0);
                for (var y = 0; y < picture.Height; y++)
                {
                    var row = Enumerable.Range(0, picture.Width).Select(x => picture.Sample(x, y, 1)).Order().ToArray();
                    worst = Math.Min(worst, row[0] / row[^(row.Length / 4)]);
                    dark += row.Count(one => one < 0.6 * row[^(row.Length / 4)]);
                }

                Assert.True(dark == 0, $"{grid} grid: {dark} pixels at the wall are dark, down to {worst:P0} of their row.");
            }

            renderer.RemoveTerrain(ground);
            terrain.Visible = true;
            (renderer.Hdr, renderer.PostEffects, renderer.Settings) = (hdr, effects, settings);
        }

        bool RedrawnAllOver()
        {
            var box = views.Sun[1].Box(256);
            var drawn = views.Sun.Rects(1).ToArray().Aggregate(default(CellRect), (all, rect) => all.IsEmpty ? rect : all.Union(rect));
            return views.Sun.Update(1).Full || drawn.Intersect(box) == box;
        }
    }

    // Slice 5's soil, grass, moss and rock as ground layers, triplanar in body-fixed axes, seen from 8 m above the point
    // where three cube faces meet: the face edges, where the grid's directions turn, show no seam, in either Shading
    // Preset, and a steady Frame with the textured ground allocates nothing, with a sward over it too (N6c).
    [Theory]
    [InlineData("Photoreal", "terrain-corner")]
    [InlineData("Anime", "terrain-corner-anime")]
    public void Generated_ground_layers_meet_without_a_seam_where_three_cube_faces_meet_in_each_shading_preset(string presetName, string golden)
    {
        var preset = presetName == "Anime" ? ShadingPreset.Anime : ShadingPreset.Photoreal;
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(TerrainRenderingTests) + " corner", folder, new int2(256, 160), null, []);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        var corner = new double3(1, 1, 1) / Math.Sqrt(3);
        renderer.Light = new DirectionalLight(default, new double3(0.9, 0.4, 0.8), new float3(1.3f), 0.15f);
        renderer.PostEffects = preset.PostEffects;
        var surface = Surface();
        // At a cube corner the one-side floor on every level's reach wants more than the default pool: with it, selection
        // would coarsen and never settle back to the error asked for.
        var terrain = renderer.AddTerrain(surface, new UniversePosition(new ReferenceFrames().Root, default), new TerrainOptions { PixelError = 4, PoolSlots = 2048 });
        var context = new GenContext(new GenScratch(0));
        var generator = new MaterialTextureGenerator();
        TerrainLayer Layer(MaterialTemplate template) => new(renderer.CreateMaterial(generator.Generate(MaterialRecipe.From(template, Seed.From(16), 256), context)));
        terrain.Material = new TerrainMaterial
        {
            Shore = Layer(MaterialTemplate.Soil),
            Flat = Layer(MaterialTemplate.Grass),
            Slope = Layer(MaterialTemplate.Moss),
            Steep = Layer(MaterialTemplate.Rock),
        };

        var walker = new GroundCamera(surface, terrain.Centre, corner, North) { EyeHeight = 8, Pitch = -1.2 };
        var view = renderer.AddView(walker.Camera);
        view.ShadingPreset = preset;
        Settle(host, terrain);
        var maps = terrain.Layers!
            .SelectMany(m => (MaterialTexture[])[m.BaseColorTexture, m.NormalTexture, m.MetallicRoughnessTexture, m.HeightTexture])
            .Select(slot => slot.Current!)
            .ToArray();
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return maps.All(map => map.ResidentLevel == 0);
            },
            "every layer's maps at full detail");

        var path = folder.Combine("out", golden + ".png");
        var shot = renderer.TakeScreenshot(path);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return shot.IsFinished;
            },
            "the corner screenshot");
        Assert.True(shot.IsWritten, shot.Failure);
        TestContext.Current.TestOutputHelper?.WriteLine($"Ground {surface.Sample(corner).Height:F1} m above the radius; {terrain.Stats}");
        Goldens.AssertMatches(path, Goldens.RendererOf(renderer.Timings.Report().Driver), golden);
        Allocations.AssertNone(host.Client.RunFrame, runs: 10);
        terrain.Material = terrain.Material with { Sward = new float3(0.105f, 0.185f, 0.033f) };
        host.Client.RunFrame();
        Allocations.AssertNone(host.Client.RunFrame, runs: 10);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);
    }

    // Hex Tiling (W5h): from above flat ground 28 m on, seven repeats of its textures and one of their broad tint, plain ground looks the
    // same again; read through hexagons it doesn't, and its colour stays what it was. After 448 repeats the coordinates start again near
    // the eye: a millimetre before and after that the ground is the same, or it would jump under a walker every 1.8 km.
    [Fact]
    public void Ground_read_through_hexagons_does_not_repeat_nor_jump_where_its_coordinates_start_again()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(TerrainRenderingTests) + " hexagons", folder, new int2(160, 120), null, []);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.Light = new DirectionalLight(default, new double3(0.9, 0.3, 0.3), new float3(1.3f), 0.15f);
        var context = new GenContext(new GenScratch(0));
        var surface = new TerrainGenerator().Generate(
            new TerrainRecipe { Radius = 6_371_000, BaseHeight = 1_000, ContinentOctaves = 1, ContinentHeight = 1e-3, DetailOctaves = 1, DetailHeight = 1e-3 }, context);
        var terrain = renderer.AddTerrain(surface, new UniversePosition(new ReferenceFrames().Root, default), new TerrainOptions { PoolSlots = 2048 });
        var generator = new MaterialTextureGenerator();
        var layer = new TerrainLayer(renderer.CreateMaterial(generator.Generate(MaterialRecipe.From(MaterialTemplate.Rock, Seed.From(16), 256), context)));
        terrain.Material = new TerrainMaterial { Shore = layer, Flat = layer, Steep = layer };
        var shots = 0;
        var (here, next) = (From(0), From(7));
        terrain.Material = terrain.Material with { HexTiled = true };
        const double Step = 0.001 / 4;
        var (hexHere, hexNext) = (From(0), From(7));
        var (hexBefore, hexAfter) = (From(TerrainDraw.HexRepeats - Step), From(TerrainDraw.HexRepeats + Step));

        TestContext.Current.TestOutputHelper?.WriteLine($"seven repeats {Difference(here, next):F2}, through hexagons {Difference(hexHere, hexNext):F2}, across their period {Difference(hexBefore, hexAfter):F2}");
        Assert.True(Difference(here, next) < 2, $"Plain ground differs by {Difference(here, next):F1} of 255 after seven repeats.");
        Assert.True(Difference(hexHere, hexNext) > 8, $"Read through hexagons it differs by only {Difference(hexHere, hexNext):F1} after seven repeats.");
        Assert.True(Difference(hexBefore, hexAfter) < 0.5, $"Read through hexagons it differs by {Difference(hexBefore, hexAfter):F1} across their period.");
        Assert.InRange(Mean(hexHere) / Mean(here), 0.93, 1.07);

        // Pale plates on dark ground have some grey at their edges. Where hexagons meet, a mix has more of it, and where the higher one shows most of that is gone.
        var g = new TextureGraphBuilder();
        var plates = g.Levels(g.Noise(NoiseKind.Fbm, 4, 1, 1), 0.49, 0.51);
        var recipe = new MaterialRecipe(Seed.From(1), g.Build(new MaterialChannels(g.Map(plates, [new ColourStop(0, 0.05, 0.05, 0.05), new ColourStop(1, 0.6, 0.6, 0.6)]), g.HeightToNormal(g.Constant(0), 0), plates, g.Constant(1), g.Constant(1), g.Constant(0))), 256);
        var maps = generator.Generate(recipe, context);
        var usual = terrain.Material;
        var (greyEdges, greyMixed, greyHigher) = (Grey(HexJoin.Mixed, hexTiled: false), Grey(HexJoin.Mixed), Grey(HexJoin.Higher));
        TestContext.Current.TestOutputHelper?.WriteLine($"grey {greyEdges:P1} without hexagons, {greyMixed:P1} mixed, {greyHigher:P1} by height");
        Assert.True(
            greyMixed > greyEdges + 0.05 && greyHigher - greyEdges < 0.5 * (greyMixed - greyEdges),
            $"{greyEdges:P1} of the pixels are grey without hexagons, {greyMixed:P1} with them mixed, {greyHigher:P1} where the higher one shows.");
        terrain.Material = usual;

        renderer.Settings = renderer.Settings with { HexTiling = false };
        Assert.True(Difference(here, From(0)) < 2, "A Quality without hexagons still draws them.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);

        // The share of pixels that are neither as dark nor as bright as nearly all are.
        double Grey(HexJoin join, bool hexTiled = true)
        {
            var plate = new TerrainLayer(renderer.CreateMaterial(maps, heightScale: 0, hexJoin: join));
            terrain.Material = new TerrainMaterial { Shore = plate, Flat = plate, Steep = plate, HexTiled = hexTiled };
            var shot = From(0);
            var light = Enumerable.Range(0, shot.Width * shot.Height).Select(k => (double)shot.Samples[(k * shot.Channels) + 1]).ToArray();
            var sorted = light.Order().ToArray();
            var (dark, bright) = (sorted[sorted.Length / 20], sorted[sorted.Length * 19 / 20]);
            return light.Count(one => one > dark + (0.25 * (bright - dark)) && one < bright - (0.25 * (bright - dark))) / (double)light.Length;
        }

        // Straight down from 12 m, so many repeats along an axis of the body from the middle of a face.
        PngImage From(double repeats)
        {
            // At the eye's own height, as its place is what the coordinates start from: counted 12 m below it would be 3 mm off after 448 repeats.
            var place = new double3(surface.Radius + 1_012, repeats * terrain.Material!.TileSize, 0);
            var walker = new GroundCamera(surface, terrain.Centre, place / place.Length(), North) { EyeHeight = 12, Pitch = -1.5 };
            var view = renderer.AddView(walker.Camera);
            Settle(host, terrain);
            Texture[] textures = [.. terrain.Layers!.SelectMany(m => new[] { m.BaseColorTexture, m.NormalTexture, m.MetallicRoughnessTexture, m.HeightTexture }).Select(slot => slot.Current).OfType<Texture>()];
            Eventually.Until(
                () =>
                {
                    host.Client.RunFrame();
                    return textures.All(map => map.ResidentLevel == 0);
                },
                "every map at full detail");
            var file = folder.Combine("out", $"{shots++}.png");
            var shot = renderer.TakeScreenshot(file);
            Eventually.Until(
                () =>
                {
                    host.Client.RunFrame();
                    return shot.IsFinished;
                },
                "a screenshot");
            Assert.True(shot.IsWritten, shot.Failure);
            renderer.RemoveView(view);
            return PngImage.Read(file);
        }

        static double Difference(PngImage one, PngImage other) => one.Samples.Zip(other.Samples, (a, b) => Math.Abs(a - b)).Average();

        static double Mean(PngImage image) => image.Samples.Average(value => (double)value);
    }

    // Light Tiles: ribs with four points from one to the next, whose slopes a Node's own normals show a third too flat. By the same Nodes, lit by them, the
    // ribs stand out as they should: half as much again. Small, and one terrain for both pictures, as a software renderer takes a second for each large Frame.
    [Fact]
    public void Far_ribs_stand_out_once_they_are_lit_by_Light_Tiles()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(TerrainRenderingTests) + " light tiles", folder, new int2(192, 108), null, []);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.Light = Sun;
        renderer.Settings = renderer.Settings with { FineLight = false, Shadows = ShadowQuality.Off, AmbientOcclusion = OcclusionQuality.Off, ContactShadows = false };
        const double Radius = 6_371_000;
        const int Level = 13;
        var place = Place / Place.Length();
        var surface = new RibbedSurface(Radius, place, 3_000, 4 * DetailView.Spacing(Radius, Level), 0.5);
        var terrain = renderer.AddTerrain(surface, new UniversePosition(new ReferenceFrames().Root, default), new TerrainOptions { MaxLevel = Level, ContactLevel = Level, PixelError = 100, MaxIntegrations = 64, Chunks = 256 });
        var layer = new TerrainLayer(renderer.CreateMaterial(new MaterialTextureGenerator().Generate(MaterialRecipe.From(MaterialTemplate.Rock, Seed.From(16), 64), new GenContext(new GenScratch(0)))));
        terrain.Material = new TerrainMaterial { Shore = layer, Flat = layer, Steep = layer };

        // Straight down on them, some fifteen across the picture.
        var walker = new GroundCamera(surface, terrain.Centre, place, North) { EyeHeight = 900, Pitch = -1.5 };
        renderer.AddView(walker.Camera);
        Settle(host, terrain);
        var plain = Contrast(Shoot("plain"));
        Assert.Equal(0, terrain.Stats.LightTiles);

        renderer.Settings = renderer.Settings with { FineLight = true };
        host.Client.RunFrame();
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return terrain.Stats is { LightTiles: > 0, LightTilesRequested: 0 };
            },
            "the Light Tiles to be there in full");
        Allocations.AssertNone(host.Client.RunFrame, runs: 5);
        var lit = Contrast(Shoot("lit"));
        TestContext.Current.TestOutputHelper?.WriteLine($"{terrain.Stats.LightTiles} Light Tiles; the ribs vary the picture by {plain:P1} without them and {lit:P1} with them");
        Assert.True(terrain.Stats.LightTiles > 0 && lit > 1.25 * plain, $"With {terrain.Stats.LightTiles} Light Tiles the ribs vary the picture by {lit:P1}, and by {plain:P1} without.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);

        PngImage Shoot(string name)
        {
            var file = folder.Combine("out", name + ".png");
            var shot = renderer.TakeScreenshot(file);
            Eventually.Until(
                () =>
                {
                    host.Client.RunFrame();
                    return shot.IsFinished;
                },
                "a screenshot");
            Assert.True(shot.IsWritten, shot.Failure);
            return PngImage.Read(file);
        }

        static double Contrast(PngImage image)
        {
            var mean = image.Samples.Average(value => (double)value);
            return Math.Sqrt(image.Samples.Average(value => (value - mean) * (value - mean))) / mean;
        }
    }

    // The far field (N8a): hills to the skyline from 60 m up, their meadow in patches past 128 m and forest on them past
    // 900 m, on the heights and slopes it grows on; a steady Frame with it allocates nothing; and it leaves ground the
    // Ground Cover map knows alone, however far the eye.
    [Fact]
    public void Far_hills_show_a_patched_meadow_and_forest_where_trees_grow_past_their_reach()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(TerrainRenderingTests) + " far field", folder, new int2(256, 144), null, []);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.Light = Sun;
        var surface = new TerrainGenerator().Generate(
            new TerrainRecipe
            {
                Seed = new Seed(15), Radius = 6_371_000, BaseHeight = 400, ContinentOctaves = 1, ContinentHeight = 1, DetailWavelength = 3_000, DetailOctaves = 6, DetailHeight = 250,
            },
            new GenContext(new GenScratch(0)));
        var terrain = renderer.AddTerrain(surface, new UniversePosition(new ReferenceFrames().Root, default), new TerrainOptions { PixelError = 2, PoolSlots = 2048 });
        var context = new GenContext(new GenScratch(0));
        var generator = new MaterialTextureGenerator();
        TerrainLayer Layer(MaterialTemplate template) => new(renderer.CreateMaterial(generator.Generate(MaterialRecipe.From(template, Seed.From(16), 64), context)));
        terrain.Material = new TerrainMaterial
        {
            Shore = Layer(MaterialTemplate.Soil),
            Flat = Layer(MaterialTemplate.Grass),
            Steep = Layer(MaterialTemplate.Rock),
            Sward = new float3(0.105f, 0.185f, 0.033f),
            FarField = new TerrainFarField { Seed = new Seed(8), Forest = new TerrainForest { MinAltitude = 400, Reach = 1_000 } },
        };
        var walker = new GroundCamera(surface, terrain.Centre, Place, North) { EyeHeight = 60, Pitch = -0.08 };
        renderer.AddView(walker.Camera);
        Settle(host, terrain);
        var maps = terrain.Layers!
            .SelectMany(m => (MaterialTexture[])[m.BaseColorTexture, m.NormalTexture, m.MetallicRoughnessTexture, m.HeightTexture])
            .Select(slot => slot.Current!)
            .ToArray();
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return maps.All(map => map.ResidentLevel == 0);
            },
            "every layer's maps at full detail");

        var path = Shoot("terrain-far-field");
        Goldens.AssertMatches(path, Goldens.RendererOf(renderer.Timings.Report().Driver), "terrain-far-field");
        Allocations.AssertNone(host.Client.RunFrame, runs: 10);

        // The patches turn the meadow between dry and wet on every GPU, those without a golden too: an AMD driver read the far field from
        // elsewhere, and the meadow kept one colour, went dark or glowed (#533).
        Assert.InRange(Spread(PngImage.Read(path)), 0.045, 0.062);

        // From 320 m up the far field covers all the ground, but the Ground Cover map lies under the camera, on Nodes
        // whose Grass Field is bare: there the layers show, as without a far field.
        var scatter = new ScatterGenerator().Generate(new ScatterRecipe(new Seed(7), surface.Radius, [new ScatterLayer("rocks", 3)]), context);
        var fields = new GrassFieldGenerator().Generate(new GrassFieldRecipe { Layers = [new GrassFieldLayer(Footprint: 8, Fade: 0.1f, Crown: 0, Opacity: 0)] }, context);
        var margin = scatter.WithMargin(fields.MarginFor(scatter));
        var blades = renderer.AddGrass(terrain.Centre);
        var (ground, field) = (new ScatterGround(), new GrassField());
        var below = CubeSphere.NodeAt(walker.Direction, scatter.Level);
        for (var n = 0; n < 9; n++)
        {
            Assert.True(ScatterGround.TryGetNeighbour(below, (n % 3) - 1, (n / 3) - 1, out var node));
            ground.Build(surface, node);
            var rocks = new ScatterChunk(margin);
            margin.Place(ground, rocks);
            fields.Build(ground, rocks, field);
            Assert.True(field.Texels.ToArray().All(texel => texel.DensityByte == 0), "The field is not bare.");
            Assert.True(blades.Place(ground, rocks, field));
        }

        walker.EyeHeight = 320;
        walker.Pitch = -1.5;
        Settle(host, terrain);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return blades.Drawn == 9;
            },
            "the Grass Fields to draw");
        host.Time.Advance(TimeSpan.FromSeconds(GroundCover.FadeSeconds + 0.1));
        host.Client.RunFrame();
        var far = PngImage.Read(Shoot("bare-far-field"));
        terrain.Material = terrain.Material with { FarField = null };
        var plain = PngImage.Read(Shoot("bare-plain"));
        for (var channel = 0; channel < 3; channel++)
        {
            Assert.InRange(Middle(far, channel) / Middle(plain, channel), 0.95, 1.05);
        }

        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);

        string Shoot(string name)
        {
            var file = folder.Combine("out", name + ".png");
            var shot = renderer.TakeScreenshot(file);
            Eventually.Until(
                () =>
                {
                    host.Client.RunFrame();
                    return shot.IsFinished;
                },
                "a screenshot");
            Assert.True(shot.IsWritten, shot.Failure);
            return file;
        }

        // The mean of a channel over the 20 x 20 pixels at the middle.
        static double Middle(PngImage image, int channel)
        {
            var sum = 0.0;
            for (var p = 0; p < 400; p++)
            {
                sum += image.Sample((image.Width / 2) - 10 + (p % 20), (image.Height / 2) - 10 + (p / 20), channel);
            }

            return sum / 400;
        }
    }

    // Two Surface Classes side by side: each shows its own ground from 60 m up and from so far off that no texture does. A class without a ground of
    // its own shows the other one, a new ground for one class leaves the other as it is, and without any both halves look alike. A steady Frame
    // allocates nothing.
    // On CI's software renderer it takes some two minutes, and fewer Nodes don't shorten it: 40 s to start, with every shader compiled anew as it has a
    // process of its own, 13 s for the pipelines of its first Frames, 36 s from 60 m up, 26 s for the step to the other table, 8 s for the rest.
    [Fact]
    public void Each_Surface_Class_shows_its_own_ground_near_by_and_from_far()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(TerrainRenderingTests) + " classes", folder, new int2(256, 144), null, []);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.PostEffects = PostEffects.None;
        renderer.Light = Sun with { Direction = Place };
        var surface = new HalvedSurface(Hills(), Place);
        var terrain = renderer.AddTerrain(surface, new UniversePosition(new ReferenceFrames().Root, default), new TerrainOptions { PixelError = 24, PoolSlots = 2048, CanChange = true, ChangeSeconds = 0.05 });
        var context = new GenContext(new GenScratch(0));
        TerrainLayer Layer(MaterialTemplate template) =>
            new(renderer.CreateMaterial(new MaterialTextureGenerator().Generate(MaterialRecipe.From(template, Seed.From(16), 64), context)));
        var (soil, rock) = (Layer(MaterialTemplate.Soil), Layer(MaterialTemplate.Rock));
        var red = new ClassGround(soil, new float3(0.5f, 0.05f, 0.05f)) { IsTinted = true };
        var usual = new TerrainMaterial { Shore = soil, Flat = soil, Steep = rock };
        terrain.Material = usual with { Classes = new GroundByClass(other: red).With("east", new ClassGround(rock, new float3(0.05f, 0.05f, 0.5f)) { IsTinted = true }) };
        var walker = new GroundCamera(surface, terrain.Centre, Place, North) { EyeHeight = 60, Pitch = -1.5 };
        renderer.AddView(walker.Camera);
        foreach (var height in (double[])[60, 20_000])
        {
            walker.EyeHeight = height;
            Settle(host, terrain);
            var image = PngImage.Read(Shoot($"classes-{height}"));
            var (west, east) = (Half(image, 0), Half(image, 1));
            Assert.True(west.X > 2 * west.Z && east.Z > 2 * east.X, $"From {height} m the west is {west}, the east {east}.");
        }

        Allocations.AssertNone(host.Client.RunFrame, runs: 10);

        // The same ground with its table the other way round. While Nodes of both are in use each keeps its look.
        terrain.ChangeTo(new WholeStep(surface, new HalvedSurface(Hills(), Place, isTurned: true)));
        for (var shot = 0; terrain.IsChanging; shot++)
        {
            host.Time.Advance(TimeSpan.FromSeconds(0.02));
            var image = PngImage.Read(Shoot($"classes-turned-{shot}"));
            var (west, east) = (Half(image, 0), Half(image, 1));
            Assert.True(west.X > 2 * west.Z && east.Z > 2 * east.X, $"With {terrain.Streamer.BuiltAgain} Nodes built again the west is {west}, the east {east}.");
        }

        // A meadow's sward in place of the blue, and then no classes at all.
        terrain.Material = terrain.Material with { Classes = terrain.Material.Classes!.With("east", new ClassGround(soil, new float3(0.05f, 0.4f, 0.05f)) { Grows = true }) };
        var meadow = PngImage.Read(Shoot("classes-meadow"));
        Assert.True(Half(meadow, 0).X > 2 * Half(meadow, 0).Z && Half(meadow, 1).Y > 2 * Half(meadow, 1).X, $"The west is {Half(meadow, 0)}, the meadow {Half(meadow, 1)}.");

        // With the ground patterns a weathered rock gets lighter and darker around what it was, bushes cover as much of a rock as asked, and the ground of a class
        // that asks for neither stays the same.
        var patterns = new GroundPatternGenerator().Generate(new GroundPatternRecipe(Seed.From(16), Size: 256), context);
        var texture = renderer.CreateTexture(patterns.Texture);
        var grey = new ClassGround(soil, new float3(0.2f, 0.2f, 0.2f)) { IsTinted = true, Relief = 0 };
        var bare = new GroundByClass(grey).WithPatterns(texture, patterns.Metres);
        walker.EyeHeight = 140;
        terrain.Material = usual with { Classes = bare };
        Settle(host, terrain);
        var before = PngImage.Read(Shoot("patterns-none"));
        terrain.Material = usual with
        {
            Classes = bare.With("west", grey with { Weathering = new RockWeathering() }).With("east", grey with { Plants = new RockPlants(new float3(0.02f, 0.3f, 0.02f)) { Foot = 0, Share = 0.5f } }),
        };
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return texture.ResidentLevel == 0;
            },
            "the ground patterns");
        var lively = PngImage.Read(Shoot("patterns"));
        Assert.InRange(Half(lively, 0).Y / Half(before, 0).Y, 0.8, 1.2);
        Assert.True(Spread(lively) > 3 * Spread(before), $"Weathered rock varies by {Spread(lively):P0}, plain rock by {Spread(before):P0}.");
        Assert.InRange(Green(lively), 0.35, 0.65);
        Assert.Equal(0, Green(before));
        Assert.Equal(before.Sample(before.Width / 4, before.Height / 2, 1), PngImage.Read(ShootWith(bare, "patterns-gone")).Sample(before.Width / 4, before.Height / 2, 1), 0.02);
        terrain.Material = usual;
        walker.EyeHeight = 20_000;
        Settle(host, terrain);
        var plain = PngImage.Read(Shoot("classes-none"));
        Assert.InRange(Half(plain, 0).X / Half(plain, 1).X, 0.9, 1.1);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);

        string ShootWith(GroundByClass classes, string name)
        {
            terrain.Material = usual with { Classes = classes };
            return Shoot(name);
        }

        string Shoot(string name)
        {
            var file = folder.Combine("out", name + ".png");
            host.Client.RunFrame();
            var shot = renderer.TakeScreenshot(file);
            Eventually.Until(
                () =>
                {
                    host.Client.RunFrame();
                    return shot.IsFinished;
                },
                "a screenshot");
            Assert.True(shot.IsWritten, shot.Failure);
            return file;
        }

        // By how much of its mean the west's brightness is off it, usually.
        static double Spread(PngImage image)
        {
            var (count, sum, squares) = (0, 0.0, 0.0);
            for (var y = 0; y < image.Height; y++)
            {
                for (var x = image.Width / 10; x < 4 * image.Width / 10; x++)
                {
                    var one = (double)image.Sample(x, y, 1);
                    (count, sum, squares) = (count + 1, sum + one, squares + (one * one));
                }
            }

            return Math.Sqrt(Math.Max(0, (squares / count) - (sum / count * (sum / count)))) / (sum / count);
        }

        // How much of the east is green.
        static double Green(PngImage image)
        {
            var (count, green) = (0, 0);
            for (var y = 0; y < image.Height; y++)
            {
                for (var x = 6 * image.Width / 10; x < 9 * image.Width / 10; x++)
                {
                    (count, green) = (count + 1, green + (image.Sample(x, y, 1) > 1.4 * image.Sample(x, y, 0) ? 1 : 0));
                }
            }

            return green / (double)count;
        }

        // The mean colour of a half, but for a tenth of the width at the border and at the picture's edge.
        static double3 Half(PngImage image, int half)
        {
            var (sum, tenth) = (default(double3), image.Width / 10);
            for (var y = 0; y < image.Height; y += 2)
            {
                for (var x = tenth; x < 4 * tenth; x += 2)
                {
                    var at = (half * image.Width / 2) + x;
                    sum += new double3(image.Sample(at, y, 0), image.Sample(at, y, 1), image.Sample(at, y, 2));
                }
            }

            return sum;
        }
    }

    // A sea among hills 20 m high, from the beach: foam at its edge, its floor through the shallows, the sky on it and the
    // sun's path across, in either Shading Preset. A steady Frame with it allocates nothing. A second body, whose sea lies
    // under all its ground, draws no water; and the first one's draws none once it is turned off.
    // Where the shoreline lies is MotionTests' to check, against its CPU twin.
    [Theory]
    [InlineData("Photoreal", "water-coast")]
    [InlineData("Anime", "water-coast-anime")]
    public void A_sea_meets_the_beach_under_the_sky_and_the_sun_in_each_shading_preset_and_a_dry_body_draws_none(string presetName, string golden)
    {
        var preset = presetName == "Anime" ? ShadingPreset.Anime : ShadingPreset.Photoreal;
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(TerrainRenderingTests) + " water", folder, new int2(256, 144), null, []);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.PostEffects = preset.PostEffects;
        var hills = Hills();
        var root = new ReferenceFrames().Root;
        var options = new TerrainOptions { PixelError = 2, PoolSlots = 2048 };
        var dry = renderer.AddTerrain(new SeaSurface(hills, -20_000), new UniversePosition(root, default), options);

        // Down the slope at the place, with the sea's edge a few metres ahead.
        var probe = new GroundCamera(hills, dry.Centre, Place, North);
        var (heading, least) = (0.0, double.MaxValue);
        for (var turn = 0.0; turn < Math.Tau; turn += Math.Tau / 32)
        {
            var ahead = new GroundCamera(hills, dry.Centre, Place, North);
            ahead.Turn(turn);
            ahead.Walk(25, 0);
            (heading, least) = ahead.GroundHeight < least ? (turn, ahead.GroundHeight) : (heading, least);
        }

        var level = probe.GroundHeight + ((least - probe.GroundHeight) * 0.2);
        var walker = new GroundCamera(hills, dry.Centre, Place, North) { Pitch = -0.15 };
        walker.Turn(heading);
        renderer.Light = new DirectionalLight(default, (walker.Direction * 0.45) + (walker.Heading * 0.9), new float3(1.3f), 0.15f);
        var view = renderer.AddView(walker.Camera);
        view.ShadingPreset = preset;
        view.SkyColor = new float3(0.25f, 0.4f, 0.7f);
        Settle(host, dry);
        Assert.Equal(0, renderer.DrawCounts.LiquidTriangles);

        var sea = renderer.AddTerrain(new SeaSurface(hills, level), new UniversePosition(root, default), options);
        dry.Visible = false;
        Settle(host, sea);
        var path = folder.Combine("out", golden + ".png");
        var shot = renderer.TakeScreenshot(path);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return shot.IsFinished;
            },
            "the sea's screenshot");
        Assert.True(shot.IsWritten, shot.Failure);
        TestContext.Current.TestOutputHelper?.WriteLine($"Sea at {level:F2} m, {renderer.DrawCounts.LiquidTriangles} triangles; {sea.Stats}");
        Assert.True(renderer.DrawCounts.LiquidTriangles > 0, "No water was drawn.");
        Goldens.AssertMatches(path, Goldens.RendererOf(renderer.Timings.Report().Driver), golden);
        Allocations.AssertNone(host.Client.RunFrame, runs: 10);

        sea.LiquidVisible = false;
        Settle(host, sea);
        Assert.Equal(0, renderer.DrawCounts.LiquidTriangles);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);
    }

    // From 3 km up their beds lie between the grid's samples, 153 m apart, and hardly any of them finds one: the rivers are whole all the same, and
    // no wider than they are. Between two rivers the nearest one changes from sample to sample: there is no water there. And a bend sharper
    // than the grid breaks none. One that joins another at a sharp angle goes on right into its water, and neither breaks. One thinner than a
    // pixel is a line a pixel wide, without a gap, and one far thinner is none.
    [Fact]
    public void Rivers_too_narrow_for_the_grid_are_whole()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(TerrainRenderingTests) + " narrow rivers", folder, new int2(256, 144), null, []);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.PostEffects = PostEffects.None;
        const double Radius = 100_000;
        const double Width = 60;

        // Askew to the grid, and from left to right in the picture: three straight ones, 3 and 5 samples apart, over them one that winds, and
        // under them two that join the lowest at one place.
        var up = Place * (1 / Math.Sqrt(double3.Dot(Place, Place)));
        var north = double3.Cross(double3.Cross(up, North), up);
        north *= 1 / Math.Sqrt(double3.Dot(north, north));
        var left = (north * Math.Cos(0.4)) + (double3.Cross(north, up) * Math.Sin(0.4));
        var ahead = double3.Cross(left, up);
        var apart = DetailView.Spacing(Radius, 4);
        const double Lowest = -1_300;
        const double Winding = 1_000;
        const double Swing = 120;
        const double Joint = -900;
        var slopes = (First: 0.3, Second: 0.7);
        (double, double)[] rivers = [(Lowest, 0), (Lowest + (3 * apart), 0), (Lowest + (8 * apart), 0), (Winding, Swing)];
        var surface = new RiverSurface(Radius, ahead, left, Width, rivers, Joint, slopes);
        var camera = new GroundCamera(surface, new UniversePosition(new ReferenceFrames().Root, default), up, left) { EyeHeight = 3_000, Pitch = -1.55 };
        renderer.Light = new DirectionalLight(default, up, new float3(1.3f), 0.15f);
        renderer.AddView(camera.Camera);
        var terrain = renderer.AddTerrain(surface, camera.Centre, new TerrainOptions { MaxLevel = 4, ContactLevel = 0 });
        foreach (var grid in (TerrainGrid[])[TerrainGrid.Full, TerrainGrid.Half])
        {
            renderer.Settings = renderer.Settings with { TerrainGrid = grid };
            var (broken, lacking, other, wide) = Look(terrain, grid.ToString());
            Assert.True((broken, lacking, other, wide) == (0, 0, 0, 0), $"{grid} grid: of 256 columns of the picture {broken} lack a river and {lacking} one of those that join another; {other} times water shows beside one, and {wide} pixels make one too wide.");
        }

        // Elsewhere more Nodes in view have a third river than this Tile Pool has room for: which of them go without stays the same. Back at the joint
        // the room is all taken by Nodes out of view, and it shows its third river all the same.
        terrain.Visible = false;
        // Room for both views' Nodes at once, so none of the first go when the second come.
        var slots = 3 * terrain.Stats.Selected;
        const double Elsewhere = 60_000;
        var crowded = renderer.AddTerrain(
            new RiverSurface(Radius, ahead, left, Width, rivers, Joint, slopes) { CrowdedFrom = Elsewhere / 2 },
            camera.Centre,
            new TerrainOptions { MaxLevel = 4, ContactLevel = 0, PoolSlots = slots });
        camera.StandAt((up * Math.Cos(Elsewhere / Radius)) + (ahead * Math.Sin(Elsewhere / Radius)), left);
        Settle(host, crowded);
        Assert.True(crowded.Stats.Selected > slots / 8, $"Too few Nodes to fill the room for third rivers of {slots} slots: {crowded.Stats}.");
        var early = Picture(host, folder.Combine("out", "crowded-early.png"));
        for (var frame = 0; frame < 5; frame++)
        {
            host.Client.RunFrame();
        }

        Assert.Equal(early.Samples, Picture(host, folder.Combine("out", "crowded-late.png")).Samples);
        camera.StandAt(up, left);
        Assert.Equal((0, 0, 0, 0), Look(crowded, "crowded"));
        crowded.Visible = false;
        foreach (var (share, lines) in ((double, int)[])[(0.3, 3), (0.1, 0)])
        {
            // The straight ones alone: those that join begin out of view.
            var thin = renderer.AddTerrain(
                new RiverSurface(Radius, ahead, left, share * Metres(144), rivers[..3], 60_000, slopes), camera.Centre, new TerrainOptions { MaxLevel = 4, ContactLevel = 0 });
            Settle(host, thin);
            var with = Picture(host, folder.Combine("out", $"thin-{share}.png"));
            thin.LiquidVisible = false;
            Settle(host, thin);
            var without = Picture(host, folder.Combine("out", $"thin-{share}-dry.png"));
            thin.Visible = false;
            for (var x = 0; x < with.Width; x++)
            {
                var wet = Enumerable.Range(0, with.Height).Where(y => IsWet(with, without, x, y)).ToArray();
                Assert.True(wet.Where((y, i) => i == 0 || y - wet[i - 1] > 1).Count() == lines && wet.Length <= 2 * lines, $"{share} of a pixel, column {x}: water in rows {string.Join(", ", wet)}.");
            }
        }

        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);

        // How wide a pixel is on the ground.
        double Metres(int height) => 2 * 3_000 * Math.Tan(camera.Camera.VerticalFieldOfView / 2) / height;

        static bool IsWet(PngImage with, PngImage without, int x, int y) => Enumerable.Range(0, 3).Any(channel => Math.Abs(with.Sample(x, y, channel) - without.Sample(x, y, channel)) > 0.02);

        (int Broken, int Lacking, int Other, int Wide) Look(TerrainInstance terrain, string name)
        {
            terrain.LiquidVisible = true;
            Settle(host, terrain);
            var with = Picture(host, folder.Combine("out", $"rivers-{name}.png"));
            Assert.True(renderer.DrawCounts.LiquidTriangles > 0 && terrain.Stats.Selected > 6, $"No water was drawn, or only by the coarsest Nodes: {terrain.Stats}.");
            terrain.LiquidVisible = false;
            Settle(host, terrain);
            var without = Picture(host, folder.Combine("out", $"dry-{name}.png"));

            // Each column of the picture crosses the straight rivers once and the winding one, which lies above the row where it may begin, at least once.
            var metres = Metres(with.Height);
            // Those that join run from the lowest river's middle down and out of the picture.
            var begins = RowOf(Winding - Swing - (2 * Width));
            var ends = RowOf(Lowest - (Width / 2)) + 1.5;
            var (broken, other, wide, lacking) = (0, 0, 0, 0);
            double RowOf(double aside) => (with.Height / 2.0) - ((aside - (3_000 * Math.Tan((Math.PI / 2) + camera.Pitch))) / metres);
            for (var x = 0; x < with.Width; x++)
            {
                var (winds, straight, from, last) = (false, 0, 0, -9);
                var past = ((x + 0.5 - (with.Width / 2.0)) * metres) - Joint;
                var (one, two) = (RowOf(Lowest - (slopes.First * past)), RowOf(Lowest - (slopes.Second * past)));
                var (isOne, isTwo) = (false, false);
                for (var y = 0; y < with.Height; y++)
                {
                    if (!IsWet(with, without, x, y))
                    {
                        continue;
                    }

                    if (y < begins)
                    {
                        winds = true;
                        continue;
                    }

                    if (y > ends)
                    {
                        var (offOne, offTwo) = (Math.Abs(y + 0.5 - one), Math.Abs(y + 0.5 - two));
                        isOne |= offOne <= 1;
                        isTwo |= offTwo <= 1;
                        var off = Math.Min(offOne, offTwo);
                        other += past < -Width || off > (0.65 * Width / metres) + 1.5 ? 1 : 0;
                        continue;
                    }

                    (straight, from) = y - last > 2 ? (straight + 1, y) : (straight, from);
                    last = y;
                    wide += (y - from) * metres > (Width * 1.3) + (2 * metres) ? 1 : 0;
                }

                lacking += IsLacking(one, isOne) || IsLacking(two, isTwo) ? 1 : 0;
                broken += straight < 3 || !winds ? 1 : 0;
                other += straight > 3 ? 1 : 0;

                bool IsLacking(double row, bool isThere) => past > 0 && row > ends + 1 && row < with.Height - 1 && !isThere;
            }

            return (broken, lacking, other, wide);
        }
    }

    // Ground that rises by 5 m with the eye on it hardly changes the picture, but for its textures, which are fixed to the
    // body: early in the fade it still carries those of its place before, instead of sliding over them. Then back down under
    // the half grid, which swaps them out of focus instead of dissolving them.
    [Fact]
    public void Textures_stay_on_ground_that_rises_with_the_eye()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(TerrainRenderingTests) + " held textures", folder, new int2(128, 72), null, []);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.PostEffects = PostEffects.None;
        renderer.Light = Sun;
        var hills = Hills(radius: 100_000);
        var walker = new GroundCamera(hills, new UniversePosition(new ReferenceFrames().Root, default), Place, North) { EyeHeight = 2, Pitch = -0.6 };
        renderer.AddView(walker.Camera);
        var terrain = renderer.AddTerrain(hills, walker.Centre, new TerrainOptions { PixelError = 16, ContactLevel = 0, PoolSlots = 1024, CanChange = true, ChangeSeconds = 1 });
        var grass = new TerrainLayer(renderer.CreateMaterial(new MaterialTextureGenerator().Generate(
            MaterialRecipe.From(MaterialTemplate.Grass, Seed.From(16), 64), new GenContext(new GenScratch(0)))));
        terrain.Material = new TerrainMaterial { Shore = grass, Flat = grass, Steep = grass };
        using var up = new RaisedStep(hills, walker.Direction, 5_000 / hills.Radius, 5.3);
        using var down = new RaisedStep(up.After, walker.Direction, 5_000 / hills.Radius, -5.3);
        foreach (var step in (RaisedStep[])[up, down])
        {
            renderer.Settings = renderer.Settings with { TerrainGrid = step == up ? TerrainGrid.Full : TerrainGrid.Half };
            Settle(host, terrain);
            var before = Shoot("before");
            terrain.ChangeTo(step);
            Ride(() => terrain.Streamer.ToCome < 0.9);
            Assert.InRange(terrain.Streamer.ToCome, 0.8, 0.9);
            var early = Shoot("early");
            Ride(() => !terrain.IsChanging);
            Settle(host, terrain);
            var after = Shoot("after");
            TestContext.Current.TestOutputHelper?.WriteLine($"{renderer.Settings.TerrainGrid}: early {Off(before, early):F2}, after {Off(before, after):F2}");
            Assert.InRange(Off(before, after), 2, 255);
            Assert.InRange(Off(before, early), 0, 0.4 * Off(before, after));
        }

        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);

        void Ride(Func<bool> until) => Eventually.Until(
            () =>
            {
                host.Time.Advance(TimeSpan.FromSeconds(0.05));
                host.Client.RunFrame();
                walker.Surface = terrain.Surface;
                return until();
            },
            "the fade");

        PngImage Shoot(string name) => Picture(host, folder.Combine("out", name + ".png"));
    }

    // Ground that changes, a hill that rises out of a shallow sea: while Nodes are built again, some of them done and drawn
    // from their new slots, the picture is the one from before, hills, colours, shading, sea and shore; half way through the
    // fade it is nearly that of a hill half as high, whose colours are half way between those from before and after; and
    // afterwards it is the one a terrain made from the new ground gives.
    [Fact]
    public void Ground_that_changes_looks_as_it_did_until_all_of_it_looks_as_it_does_now()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(TerrainRenderingTests) + " step", folder, new int2(128, 72), null, []);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.PostEffects = PostEffects.None;
        var hills = Hills(radius: 100_000);
        var root = new UniversePosition(new ReferenceFrames().Root, default);
        var walker = new GroundCamera(hills, root, Place, North) { EyeHeight = 60, Pitch = -0.25 };
        var middle = new GroundCamera(hills, root, Place, North);
        middle.Walk(250, 0);
        renderer.Light = new DirectionalLight(default, (walker.Direction * 0.2) + (walker.Heading * 0.9), new float3(1.3f), 0.15f);
        renderer.AddView(walker.Camera).SkyColor = new float3(0.25f, 0.4f, 0.7f);

        // Every cascade cached, as on Low.
        renderer.ViewPass!.ShadowOverride = new ShadowSettings(3, 512, 600, 1, ShadowSettings.LastLevel, StillNear: true);
        var sea = new SeaSurface(hills, walker.GroundHeight + 4);
        using var step = new RaisedStep(sea, middle.Direction, 200 / hills.Radius, 35) { Free = 24 };
        step.Gate.Reset();
        var options = new TerrainOptions { PixelError = 6, ContactLevel = 0, PoolSlots = 1024 };
        var terrain = renderer.AddTerrain(sea, root, options with { CanChange = true, ChangeSeconds = 0.5 });
        Settle(host, terrain);
        var before = Shoot("before");

        terrain.ChangeTo(step);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return terrain.Streamer.BuiltAgain >= 20;
            },
            "some Nodes to be built again");
        var meanwhile = Shoot("meanwhile");
        Assert.True(terrain.IsChanging);
        Assert.Same(sea, terrain.Surface);

        step.Gate.Set();
        FadeTo(0.5);
        var halfway = Shoot("halfway");
        Assert.Equal(0.5, terrain.Streamer.ToCome, 0.001);

        // On the way no other step may begin.
        using var next = new RaisedStep(step.After, middle.Direction, 200 / hills.Radius, 5);
        Assert.Throws<InvalidOperationException>(() => terrain.ChangeTo(next));

        // Frames that move the ground allocate nothing. Counted around the Frame alone, as the clock the test sets allocates.
        var allocated = 0L;
        for (var n = 0; n < 15; n++)
        {
            host.Time.Advance(TimeSpan.FromSeconds(0.001));
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            host.Client.RunFrame();
            allocated += n < 10 ? 0 : GC.GetAllocatedBytesForCurrentThread() - bytes;
        }

        Assert.Equal(0, allocated);
        Assert.InRange(terrain.Streamer.ToCome, 0.001, 1);
        Eventually.Until(
            () =>
            {
                host.Time.Advance(TimeSpan.FromSeconds(0.1));
                host.Client.RunFrame();
                return !terrain.IsChanging;
            },
            "the step to end");
        Settle(host, terrain);
        var after = Shoot("after");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);
        terrain.Visible = false;
        var fresh = renderer.AddTerrain(step.After, root, options);
        Settle(host, fresh);
        var expected = Shoot("expected");
        fresh.Visible = false;
        using var half = new RaisedStep(sea, middle.Direction, 200 / hills.Radius, 17.5);
        var lower = renderer.AddTerrain(half.After, root, options);
        Settle(host, lower);
        var expectedHalfway = Shoot("expected-halfway");
        lower.Visible = false;

        // And back down. Ten metres in one Frame, for which only one cascade was drawn: looked up where it was, the ground
        // doesn't lie in the shadow of what the others still hold.
        terrain.Visible = true;
        Settle(host, terrain);
        using var down = new RaisedStep(step.After, middle.Direction, 200 / hills.Radius, -35);
        terrain.ChangeTo(down);
        FadeTo(0.5);
        host.Time.Advance(TimeSpan.FromSeconds(0.1));
        host.Client.RunFrame();
        Assert.InRange(terrain.Streamer.ToCome, 0.01, 0.3);
        var shadowsLate = Slope(Shoot("shadows-late"));
        host.Client.RunFrame();
        host.Client.RunFrame();
        var shadowsThere = Slope(Shoot("shadows-there"));

        TestContext.Current.TestOutputHelper?.WriteLine($"meanwhile {Off(before, meanwhile):F3}, half way {Off(expectedHalfway, halfway):F3} (from before {Off(before, halfway):F3}, from after {Off(after, halfway):F3}), after {Off(expected, after):F3}, slope {shadowsLate:F1} then {shadowsThere:F1}, between {Off(before, after):F3}; {terrain.Stats}");
        Assert.InRange(Off(before, meanwhile), 0, 0.15);
        Assert.InRange(Off(expected, after), 0, 0.15);
        Assert.InRange(shadowsLate / shadowsThere, 0.9, 1.1);
        Assert.InRange(Off(before, after), 5, 255);
        Assert.InRange(Off(expectedHalfway, halfway), 0, 3);
        Assert.InRange(Math.Min(Off(before, halfway), Off(after, halfway)), 5, 255);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);

        void FadeTo(double toCome) => Eventually.Until(
            () =>
            {
                // Its clock runs once all is built, by a twentieth of the fade a Frame.
                host.Time.Advance(TimeSpan.FromSeconds(0.025));
                host.Client.RunFrame();
                return terrain.Streamer.ToCome < toCome + 0.001;
            },
            "the fade to be so far");

        PngImage Shoot(string name) => Picture(host, folder.Combine("out", name + ".png"));

        // The mean green of the sunk hill's far side, land in both pictures of the way down, of 255.
        static double Slope(PngImage picture)
        {
            var sum = 0.0;
            for (var y = 35; y < 43; y++)
            {
                for (var x = 55; x < 90; x++)
                {
                    sum += picture.Sample(x, y, 1);
                }
            }

            return sum / (8 * 35) * 255 / picture.Max;
        }
    }

    // Anime draws no lines on ground: the hills' brows within the lines' 60 m drew dark strokes across the screen.
    // A mesh standing on it keeps its silhouette, which lies on the mesh's own pixels. The cube is a cut-out, so it has
    // no hull, and the sun is behind the camera, so every face the camera sees is lit. A line leaves a fifth of the light,
    // so a pixel with under a third of its surroundings' is one. No Post Effects, so the lines reach the screen as
    // the Views pass drew them. Solid cubes a pixel or two tall in the sky, past the hull's fade, are not
    // black dots (#303), as a hull held to a pixel's width all round made them.
    [Fact]
    public void Anime_lines_skip_the_ground_and_far_small_meshes_and_keep_the_silhouette_of_a_mesh_standing_on_the_ground()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(TerrainRenderingTests) + " lines", folder, new int2(256, 160), null, []);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.PostEffects = PostEffects.None;
        var surface = Hills();
        var terrain = renderer.AddTerrain(surface, new UniversePosition(new ReferenceFrames().Root, default), new TerrainOptions { PixelError = 2, PoolSlots = 2048 });
        var walker = new GroundCamera(surface, terrain.Centre, Place, North) { Pitch = -0.15 };
        renderer.Light = new DirectionalLight(default, (walker.Direction * 0.8) - (walker.Heading * 0.6), new float3(1.3f), 0.15f);
        var view = renderer.AddView(walker.Camera);
        view.ShadingPreset = ShadingPreset.Anime;
        view.SkyColor = new float3(0.6f);

        // A 1.5 m cube 8 m ahead, sunk 0.3 m into the ground.
        var spot = new GroundCamera(surface, terrain.Centre, Place, North);
        spot.Walk(8, 0);
        var red = new Material { BaseColor = new float4(0.9f, 0.05f, 0.05f, 1), AlphaMode = AlphaMode.Mask };
        var cube = renderer.AddMesh(
            renderer.CreateMesh(MeshLoader.CubeVertices(), MeshLoader.CubeIndices(), [], red),
            new UniversePosition(new ReferenceFrames().Root, spot.Direction * (surface.Radius + spot.GroundHeight + 0.45)));
        cube.Scale = 1.5;

        // White cubes 130 m out and 25 m up, against the sky, with a rock's smooth normals, so their hulls would be whole.
        var smooth = MeshLoader.CubeVertices().Select(v => v with { Normal = v.Position * (2 / MathF.Sqrt(3)) }).ToArray();
        var white = renderer.CreateMesh(smooth, MeshLoader.CubeIndices(), [], new Material { BaseColor = new float4(0.9f, 0.9f, 0.9f, 1) });
        for (var i = -2; i <= 2; i++)
        {
            var away = new GroundCamera(surface, terrain.Centre, Place, North);
            away.Walk(130, i * 20);
            renderer.AddMesh(white, new UniversePosition(new ReferenceFrames().Root, away.Direction * (surface.Radius + away.GroundHeight + 25)));
        }

        Settle(host, terrain);

        var path = folder.Combine("out", "terrain-lines-anime.png");
        var shot = renderer.TakeScreenshot(path);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return shot.IsFinished;
            },
            "the lines screenshot");
        Assert.True(shot.IsWritten, shot.Failure);

        var png = PngImage.Read(path);
        bool Red(int x, int y) => png.Sample(x, y, 0) > 2 * png.Sample(x, y, 1) && png.Sample(x, y, 0) > 2 * png.Sample(x, y, 2);
        double Linear(int x, int y, int channel) => Math.Pow((double)png.Sample(x, y, channel) / png.Max, 2.2);
        double Brightness(int x, int y) => Linear(x, y, 0) + Linear(x, y, 1) + Linear(x, y, 2);
        bool Line(int x, int y, int dx, int dy) =>
            3 * Brightness(x, y) < Math.Min(Brightness(x - (2 * dx), y - (2 * dy)), Brightness(x + (2 * dx), y + (2 * dy)));

        // The cube's box on screen, with room for its line's far neighbours, and its brightest pixel.
        int left = png.Width, top = png.Height, right = 0, bottom = 0;
        var lit = 0.0;
        for (var y = 0; y < png.Height; y++)
        {
            for (var x = 0; x < png.Width; x++)
            {
                if (Red(x, y))
                {
                    (left, top, right, bottom) = (Math.Min(left, x - 3), Math.Min(top, y - 3), Math.Max(right, x + 3), Math.Max(bottom, y + 3));
                    lit = Math.Max(lit, Brightness(x, y));
                }
            }
        }

        // A ground line is darker than the ground on both sides. The cube's silhouette line lies on its own edge pixels,
        // whose outer neighbours are ground in shade, so it is measured against the cube's lit faces.
        var ground = 0;
        var silhouette = 0;
        for (var y = 2; y < png.Height - 2; y++)
        {
            for (var x = 2; x < png.Width - 2; x++)
            {
                if (Red(x, y))
                {
                    var edge = !(Red(x - 1, y) && Red(x + 1, y) && Red(x, y - 1) && Red(x, y + 1));
                    silhouette += edge && 3 * Brightness(x, y) < lit ? 1 : 0;
                }
                else if ((x < left || x > right || y < top || y > bottom) && (Line(x, y, 1, 0) || Line(x, y, 0, 1)))
                {
                    ground++;
                }
            }
        }

        // The far cubes' pixels: grey, unlike a hill's crest, with sky on both sides. Lit, they are brighter than the
        // sky; an outline has 0.15 of their light, 0.37 of the sky's.
        var sky = Brightness(0, 0);
        bool Sky(int x, int y) => Math.Abs(Brightness(x, y) - sky) < 0.02 * sky;
        var far = 0;
        var dots = 0;
        for (var y = 0; y < png.Height; y++)
        {
            for (var x = 4; x < png.Width - 4; x++)
            {
                if (!Sky(x, y) && Linear(x, y, 1) < 1.2 * Linear(x, y, 0) && Sky(x - 4, y) && Sky(x + 4, y))
                {
                    far++;
                    dots += 2 * Brightness(x, y) < sky ? 1 : 0;
                }
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Cube at ({left}, {top})-({right}, {bottom}); line pixels: {ground} on the ground, {silhouette} on the cube's silhouette, {dots} of {far} on the far cubes; {terrain.Stats}");
        Assert.True(right > left, "The cube is not on screen.");
        Assert.True(ground == 0, $"{ground} ground pixels have a line.");
        Assert.True(silhouette >= 10, $"Only {silhouette} pixels of the cube's silhouette have a line.");
        Assert.True(far >= 5, $"Only {far} pixels show the far cubes.");
        Assert.True(dots == 0, $"{dots} of the far cubes' {far} pixels are dark.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);
    }

    public void Dispose() => _log.Dispose();

    private static PngImage Picture(TestHost host, string file)
    {
        var shot = host.Game.Rendering.TakeScreenshot(file);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return shot.IsFinished;
            },
            "a screenshot");
        Assert.True(shot.IsWritten, shot.Failure);
        return PngImage.Read(file);
    }

    // How far red over green varies over a picture's lower half, its ground: the standard deviation.
    private static double Spread(PngImage image)
    {
        double count = 0, sum = 0, squares = 0;
        for (var y = image.Height / 2; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                var ratio = image.Sample(x, y, 0) / Math.Max(1.0, image.Sample(x, y, 1));
                (count, sum, squares) = (count + 1, sum + ratio, squares + (ratio * ratio));
            }
        }

        return Math.Sqrt((squares / count) - (sum / count * (sum / count)));
    }

    // How far two pictures are apart on average, of 255.
    private static double Off(PngImage a, PngImage b)
    {
        var sum = 0.0;
        for (var n = 0; n < a.Width * a.Height * 3; n++)
        {
            sum += Math.Abs(a.Sample(n / 3 % a.Width, n / 3 / a.Width, n % 3) - (double)b.Sample(n / 3 % a.Width, n / 3 / a.Width, n % 3));
        }

        return sum / (a.Width * a.Height * 3) * 255 / a.Max;
    }

    private string Errors => string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message));

    // Runs Frames until streaming has nothing left to request or integrate for three Frames in a row.
    private static void Settle(TestHost host, TerrainInstance terrain)
    {
        var quiet = 0;
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                quiet = Settled(terrain) ? quiet + 1 : 0;
                return quiet >= 3;
            },
            "terrain streaming to settle");
    }

    // Nothing left to request or integrate, at the pixel error asked for: what is drawn no longer depends on timing.
    private static bool Settled(TerrainInstance terrain) =>
        terrain.Stats is { Requested: 0, Integrated: 0 } && terrain.Stats.PixelError == terrain.Options.PixelError && terrain.Pool.PendingCount == 0;

    // The terrain's GPU time: the Views pass over 20 Frames with it, less 20 without it.
    private static void Report(TestHost host)
    {
        var renderer = host.Game.Rendering;
        var terrain = renderer.Terrains[0];
        var stats = terrain.Stats;
        var with = ViewsPass(host);
        terrain.Visible = false;
        var without = ViewsPass(host);
        terrain.Visible = true;
        var report = renderer.Timings.Report();
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{report.Gpu} ({report.Driver}), {host.Client.FramesRun} Frames in all, {stats}, Tile Pool {terrain.Pool.Bytes >> 20} MiB: " +
            $"terrain {with - without:F3} ms (views pass {with:F3} ms with it, {without:F3} ms without)");
    }

    private static double ViewsPass(TestHost host)
    {
        var timings = host.Game.Rendering.Timings;
        var pass = timings.Passes.ToList().IndexOf("views");
        var sum = 0.0;
        for (var i = 0; i < 20; i++)
        {
            host.Client.RunFrame();
            sum += timings.LastPassMilliseconds(pass);
        }

        return sum / 20;
    }

    // Steeper and rougher than the streaming tests' Surface, so the ground shades and the golden shows it.
    private static TerrainSurface Surface() => new TerrainGenerator().Generate(
        new TerrainRecipe { Seed = new Seed(15), Radius = 6_371_000, ContinentOctaves = 3, DetailOctaves = 10, DetailHeight = 5_000 },
        new GenContext(new GenScratch(0)));

    // Hills 200 m across and about 20 m high, so brows and creases lie inside the Anime lines' 60 m. A
    // smaller body has as many Nodes near the eye, but fewer levels above them to stream and draw.
    private static TerrainSurface Hills(double radius = 6_371_000) => new TerrainGenerator().Generate(
        new TerrainRecipe
        {
            Seed = new Seed(15), Radius = radius, BaseHeight = 100, ContinentOctaves = 1, ContinentHeight = 1, DetailWavelength = 200, DetailOctaves = 6, DetailHeight = 20,
        },
        new GenContext(new GenScratch(0)));

    private TestHost Start(string title, TemporaryFolder folder, int2 size, Func<EngineAppBuilder, EngineAppBuilder>? more, string[] args) => TestHost.Start(
        builder =>
        {
            builder
                .ConfigureLogging(logging => logging.AddProvider(_log))
                .UseClient()
                .UsePlatform()
                .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() })
                .UseRendering(new RenderingOptions
                {
                    NoBrutalSplash = "Engine test, not distributed",
                    MainWindow = new WindowOptions { Title = title, Size = size },
                    Validation = true,
                });
            more?.Invoke(builder);
        },
        args);

    // The run's scene and its steps: --fly N (from 2,000 km above the ground down to eye height over N Frames, from
    // looking straight down to looking ahead), --walk N (1.5 m a Frame, turning slowly) and --settle (until streaming
    // has settled; fails after 5,000 Frames).
    private sealed class FlightFeature : Feature
    {
        public override string UseCall => "Use(new FlightFeature())";

        public override ProcessRoles Roles => ProcessRoles.Client;

        protected override void Validate(FeatureCheck check) => check.Require<RenderingFeature>("UseRendering()");

        protected override void Start(GameContext game)
        {
            // 1 px at 108 px high asks as much as 8 px at 864 px, so the golden shows ground about as fine as the
            // default draws it. The pool is large enough that selection never coarsens, which would make
            // what is drawn depend on how fast the Generation threads ran. Lavapipe takes the CPU too, so the Generation
            // threads run at normal priority, four of them.
            var renderer = game.Rendering;
            renderer.Light = Sun;
            var surface = Surface();
            var terrain = renderer.AddTerrain(
                surface, new UniversePosition(new ReferenceFrames().Root, default), new TerrainOptions { PixelError = 1, PoolSlots = 2048 });
            var walker = new GroundCamera(surface, terrain.Centre, Place, North);
            renderer.AddView(walker.Camera);
            game.ScriptedRun.AddStep("--fly", frames => new FlyStep(walker, int.Parse(frames, System.Globalization.CultureInfo.InvariantCulture)), example: "90");
            game.ScriptedRun.AddStep("--walk", frames => new WalkStep(walker, int.Parse(frames, System.Globalization.CultureInfo.InvariantCulture)), example: "60");
            game.ScriptedRun.AddStep("--settle", () => new SettleStep(terrain));
        }
    }

    private sealed class FlyStep(GroundCamera walker, int frames) : IScriptedStep
    {
        private const double Orbit = 2_000_000;
        private const double Eye = 1.7;
        private int _frame;

        public StepStatus Advance()
        {
            var t = Math.Min(1, (double)_frame / frames);
            walker.EyeHeight = Math.Exp(Math.Log(Orbit) + ((Math.Log(Eye) - Math.Log(Orbit)) * t));
            walker.Pitch = (-Math.PI / 2) + (((Math.PI / 2) - 0.12) * t);
            return _frame++ < frames ? StepStatus.Running : StepStatus.Done;
        }
    }

    private sealed class WalkStep(GroundCamera walker, int frames) : IScriptedStep
    {
        private int _frame;

        public StepStatus Advance()
        {
            walker.Walk(1.5, 0);
            walker.Turn(0.004);
            return ++_frame < frames ? StepStatus.Running : StepStatus.Done;
        }
    }

    private sealed class SettleStep(TerrainInstance terrain) : IScriptedStep
    {
        private int _quiet;
        private int _frames;

        public StepStatus Advance()
        {
            _quiet = Settled(terrain) ? _quiet + 1 : 0;
            if (_quiet >= 3)
            {
                return StepStatus.Done;
            }

            return ++_frames < 5_000 ? StepStatus.Running : StepStatus.Failed($"Terrain streaming did not settle in 5,000 Frames: {terrain.Stats}.");
        }
    }
}
