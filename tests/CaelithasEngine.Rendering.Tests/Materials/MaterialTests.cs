using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Textures;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Streaming;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Materials;

// Gpu: materials in each Shading Preset on the real device (lavapipe under Xvfb in the nightly job), under
// synchronization validation: a roughness sweep of a dielectric and a metal, generated rock and bark maps through the
// bindless set, a cut-out leaf card seen from both sides, and an emissive sphere.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class MaterialTests : IDisposable
{
    private static readonly float[] Roughness = [0.05f, 0.25f, 0.5f, 0.75f, 1f];

    private readonly RecordingLoggerProvider _log = new();

    private string ValidationErrors => string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message));

    public void Dispose() => _log.Dispose();

    [Theory]
    [InlineData("Photoreal", "materials-spheres")]
    [InlineData("Anime", "materials-spheres-anime")]
    public void The_material_spheres_match_their_golden_in_each_shading_preset_switching_presets_allocates_and_compiles_nothing_and_an_inset_keeps_its_own_lines(string presetName, string golden)
    {
        var preset = presetName == "Anime" ? ShadingPreset.Anime : ShadingPreset.Photoreal;
        var other = preset == ShadingPreset.Anime ? ShadingPreset.Photoreal : ShadingPreset.Anime;
        using var folder = new TemporaryFolder();
        using var host = TestHost.Start(builder => builder
            .ConfigureLogging(logging => logging.AddProvider(_log))
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.Combine("cache") })
            .UseRendering(new RenderingOptions
            {
                NoBrutalSplash = "Engine test, not distributed",
                MainWindow = new WindowOptions { Title = nameof(MaterialTests), Size = new int2(256, 160) },
                Validation = true,
            }));
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        var frame = new ReferenceFrames().Root;
        renderer.Light = new DirectionalLight(frame, new double3(-0.4, 0.7, 0.6), new float3(1.4f, 1.35f, 1.3f), 0.15f);
        var view = renderer.AddView(new Camera { Position = new UniversePosition(frame, new double3(0, 0, 7.5)), VerticalFieldOfView = 0.8 });
        view.ShadingPreset = preset;
        renderer.PostEffects = preset.PostEffects;

        var (vertices, indices) = Sphere(24, 16);
        for (var row = 0; row < 2; row++)
        {
            for (var column = 0; column < Roughness.Length; column++)
            {
                var material = row == 0
                    ? new Material { BaseColor = new float4(0.8f, 0.1f, 0.1f, 1), Roughness = Roughness[column] }
                    : new Material { BaseColor = new float4(1f, 0.78f, 0.34f, 1), Metallic = 1, Roughness = Roughness[column] };
                var instance = renderer.AddMesh(renderer.CreateMesh(vertices, indices, [], material), At(frame, column - 2, 1.6 - (row * 1.2)));
                instance.Scale = 1.05;
            }
        }

        var context = new GenContext(new GenScratch(0));
        var generator = new MaterialTextureGenerator();
        var rock = renderer.CreateMaterial(generator.Generate(MaterialRecipe.From(MaterialTemplate.Rock, Seed.From(5), 64), context));
        var bark = renderer.CreateMaterial(generator.Generate(MaterialRecipe.From(MaterialTemplate.Bark, Seed.From(5), 64), context), textureScale: new float2(2, 1));
        var leafMaps = generator.Generate(MaterialRecipe.From(MaterialTemplate.Leaf, Seed.From(5), 64), context);
        var leaf = new Material
        {
            BaseColorTexture = renderer.CreateTexture(leafMaps.Albedo),
            NormalTexture = renderer.CreateTexture(leafMaps.Normal),
            AlphaMode = AlphaMode.Mask,
            DoubleSided = true,
        };
        var glow = new Material { BaseColor = new float4(0.1f, 0.1f, 0.1f, 1), Emissive = new float3(30000, 20000, 8000) };
        renderer.AddMesh(renderer.CreateMesh(vertices, indices, [], rock), At(frame, -2, -0.8)).Scale = 1.05;
        renderer.AddMesh(renderer.CreateMesh(vertices, indices, [], bark), At(frame, -1, -0.8)).Scale = 1.05;
        renderer.AddMesh(renderer.CreateMesh(vertices, indices, [], glow), At(frame, 2, -0.8)).Scale = 1.05;

        // The card faces the camera at 0 and away at 1, so its back face draws only because the material is double-sided.
        var card = renderer.CreateMesh(QuadVertices, [0, 1, 2, 0, 2, 3], [], leaf);
        renderer.AddMesh(card, At(frame, 0, -0.8));
        renderer.AddMesh(card, At(frame, 1, -0.8)).Rotation = Rotation.About(double3.UnitY, Math.PI);

        Texture[] maps = [.. Maps(rock), .. Maps(bark), .. Maps(leaf)];
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return maps.All(map => map.ResidentLevel == 0);
            },
            "every map at full detail");

        var path = folder.Combine("out", golden + ".png");
        var shot = renderer.TakeScreenshot(path);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return shot.IsFinished;
            },
            "the screenshot");
        Assert.True(shot.IsWritten, shot.Failure);
        Goldens.AssertMatches(path, Goldens.RendererOf(renderer.Timings.Report().Driver), golden);

        // Every preset's pipelines exist from the start, so a View and the Post Effects change style for free.
        var graph = renderer.Graph.Version;
        Allocations.AssertNone(
            () =>
            {
                view.ShadingPreset = other;
                renderer.PostEffects = other.PostEffects;
                host.Client.RunFrame();
                view.ShadingPreset = preset;
                renderer.PostEffects = preset.PostEffects;
                host.Client.RunFrame();
            },
            runs: 10);
        Assert.Equal(graph, renderer.Graph.Version);

        // An inset in the other preset, over the top right: the main View's lines and ambient occlusion come from its
        // own depth before the inset draws, so its pixels around the inset stay as they were, and the inset's pixels do
        // not depend on the main View's preset. No Post Effects, so every step after the Views pass works per pixel.
        // The inset's left and bottom edges are off the occlusion's grid of 8 half-resolution texels, just past the
        // spheres' creases, which the grid's band beside the inset covers. The main View's pixels next to the inset's
        // edge are left out: their occlusion's bilinear taps reach a texel under the inset, which is the inset's.
        renderer.PostEffects = PostEffects.None;
        var alone = Shoot("alone");
        var inset = renderer.AddView(new Camera { Position = view.Camera.Position, VerticalFieldOfView = 0.4 }, new ViewArea(0.555f, 0f, 0.445f, 0.5125f));
        inset.ShadingPreset = other;
        // A new View's ambient occlusion is its last Frame's, so it has none in its first: let it draw one first.
        host.Client.RunFrame();
        var over = Shoot("inset");
        view.ShadingPreset = other;
        var swapped = Shoot("inset under the other preset");
        var (offset, size) = inset.Area.Pixels(new int2(over.Width, over.Height));
        Assert.Equal(0, Differing(alone, over, offset - new int2(1, 1), size + new int2(2, 2), inside: false));
        Assert.Equal(0, Differing(over, swapped, offset, size, inside: true));
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);

        PngImage Shoot(string name)
        {
            var file = folder.Combine("out", name + ".png");
            var taken = renderer.TakeScreenshot(file);
            Eventually.Until(
                () =>
                {
                    host.Client.RunFrame();
                    return taken.IsFinished;
                },
                name);
            Assert.True(taken.IsWritten, taken.Failure);
            return PngImage.Read(file);
        }
    }

    // Parallax occlusion mapping on a generated rock slab seen at about 20 degrees: close up, the height map moves the
    // textures against the same slab without one, and the golden shows it; 30 m away through a narrow lens, where the
    // map is as finely sampled, parallax is off and the two draw the same.
    [Fact]
    public void Parallax_moves_a_near_slab_matches_its_golden_and_is_off_beyond_fifteen_metres()
    {
        using var folder = new TemporaryFolder();
        using var host = TestHost.Start(builder => builder
            .ConfigureLogging(logging => logging.AddProvider(_log))
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.Combine("cache") })
            .UseRendering(new RenderingOptions
            {
                NoBrutalSplash = "Engine test, not distributed",
                MainWindow = new WindowOptions { Title = nameof(MaterialTests), Size = new int2(256, 160) },
                Validation = true,
            }));
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.PostEffects = PostEffects.None;
        var frame = new ReferenceFrames().Root;
        renderer.Light = new DirectionalLight(frame, new double3(-0.3, 0.8, 0.5), new float3(1.4f, 1.35f, 1.3f), 0.15f);
        var view = renderer.AddView(new Camera { Position = new UniversePosition(frame, new double3(0, 0, 3)), VerticalFieldOfView = 0.8 });

        var context = new GenContext(new GenScratch(0));
        var maps = renderer.CreateMaterial(new MaterialTextureGenerator().Generate(MaterialRecipe.From(MaterialTemplate.Rock, Seed.From(5), 256), context), textureScale: new float2(3, 3));
        var deep = Copy(maps, heightScale: 0.03f);
        var flat = Copy(maps, heightScale: 0);
        var slab = new MeshVertex[QuadVertices.Length];
        for (var i = 0; i < slab.Length; i++)
        {
            slab[i] = QuadVertices[i] with { Position = QuadVertices[i].Position * 6 };
        }

        uint[] indices = [0, 1, 2, 0, 2, 3];
        var deepMesh = renderer.CreateMesh(slab, indices, [], deep);
        var flatMesh = renderer.CreateMesh(slab, indices, [], flat);
        var tilt = Rotation.About(double3.UnitX, -1.2);
        var instance = renderer.AddMesh(deepMesh, new UniversePosition(frame, default));
        instance.Rotation = tilt;
        Texture[] textures = [.. Maps(maps), (Texture)maps.HeightTexture.Current!];
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return textures.All(map => map.ResidentLevel == 0);
            },
            "every map at full detail");

        var near = Shoot(renderer, host, folder, "materials-parallax");
        Goldens.AssertMatches(folder.Combine("out", "materials-parallax.png"), Goldens.RendererOf(renderer.Timings.Report().Driver), "materials-parallax");
        renderer.RemoveMesh(instance);
        instance = renderer.AddMesh(flatMesh, new UniversePosition(frame, default));
        instance.Rotation = tilt;
        var nearFlat = Shoot(renderer, host, folder, "near without height");
        var (nearDiffering, covered) = (Differing(near, nearFlat, default, new int2(near.Width, near.Height), inside: true), near.Width * near.Height / 4);
        Assert.True(nearDiffering > covered / 4, $"Parallax moved {nearDiffering} pixels of the near slab, about {covered} covered.");

        view.Camera.Position = new UniversePosition(frame, new double3(0, 0, 30));
        view.Camera.VerticalFieldOfView = 0.08;
        var farFlat = Shoot(renderer, host, folder, "far without height");
        renderer.RemoveMesh(instance);
        instance = renderer.AddMesh(deepMesh, new UniversePosition(frame, default));
        instance.Rotation = tilt;
        var far = Shoot(renderer, host, folder, "far");
        Assert.Equal(0, Differing(far, farFlat, default, new int2(far.Width, far.Height), inside: true));
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);

        static Material Copy(Material m, float heightScale) => new()
        {
            BaseColorTexture = m.BaseColorTexture,
            NormalTexture = m.NormalTexture,
            MetallicRoughnessTexture = m.MetallicRoughnessTexture,
            OcclusionTexture = m.OcclusionTexture,
            HeightTexture = m.HeightTexture,
            Metallic = m.Metallic,
            TextureScale = m.TextureScale,
            HeightScale = heightScale,
        };
    }

    // Regression: material rows lived on the Material, so a second Renderer in the process reused Material.Default's
    // stale row, which its own table then gave to another material.
    [Fact]
    public void Each_Renderer_in_a_process_shades_the_default_material_as_itself()
    {
        for (var run = 0; run < 2; run++)
        {
            using var folder = new TemporaryFolder();
            using var host = TestHost.Start(builder => builder
                .ConfigureLogging(logging => logging.AddProvider(_log))
                .UseClient()
                .UsePlatform()
                .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.Combine("cache") })
                .UseRendering(new RenderingOptions
                {
                    NoBrutalSplash = "Engine test, not distributed",
                    MainWindow = new WindowOptions { Title = nameof(MaterialTests), Size = new int2(96, 48) },
                    Validation = true,
                }));
            var renderer = host.Game.Rendering;
            renderer.Hdr = HdrMode.Sdr;
            var frame = new ReferenceFrames().Root;
            renderer.Light = new DirectionalLight(frame, new double3(0, 0, 1), new float3(1, 1, 1), 0.2f);
            renderer.AddView(new Camera { Position = new UniversePosition(frame, new double3(0, 0, 4)), VerticalFieldOfView = 0.8 });
            var (vertices, indices) = Sphere(16, 12);
            renderer.AddMesh(renderer.CreateMesh(vertices, indices), new UniversePosition(frame, new double3(-0.8, 0, 0)));
            var red = new Material { BaseColor = new float4(0.9f, 0.05f, 0.05f, 1) };
            renderer.AddMesh(renderer.CreateMesh(vertices, indices, [], red), new UniversePosition(frame, new double3(0.8, 0, 0)));

            var path = folder.Combine("out", "default.png");
            var shot = renderer.TakeScreenshot(path);
            Eventually.Until(
                () =>
                {
                    host.Client.RunFrame();
                    return shot.IsFinished;
                },
                "the screenshot");
            Assert.True(shot.IsWritten, shot.Failure);
            var image = PngImage.Read(path);
            // The default sphere's centre: 0.8 left of the axis, 4 away, the half-width tan(0.4) * 4 * aspect.
            var (x, y) = ((int)(image.Width / 2.0 * (1 - (0.8 / (Math.Tan(0.4) * 4 * 2)))), image.Height / 2);
            var (r, g, b) = (image.Sample(x, y, 0), image.Sample(x, y, 1), image.Sample(x, y, 2));
            Assert.True(r > image.Max / 8 && Math.Abs(r - g) < image.Max / 16 && Math.Abs(r - b) < image.Max / 16, $"Renderer {run + 1} shaded the default material ({r}, {g}, {b}).");
            Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
        }
    }

    private static PngImage Shoot(Renderer renderer, TestHost host, TemporaryFolder folder, string name)
    {
        var file = folder.Combine("out", name + ".png");
        var taken = renderer.TakeScreenshot(file);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return taken.IsFinished;
            },
            name);
        Assert.True(taken.IsWritten, taken.Failure);
        return PngImage.Read(file);
    }

    // How many pixels inside or outside the area differ by more than 2/255 in a channel.
    private static int Differing(PngImage a, PngImage b, int2 offset, int2 size, bool inside)
    {
        var near = 2 * (a.Max / 255);
        var count = 0;
        for (var y = 0; y < a.Height; y++)
        {
            for (var x = 0; x < a.Width; x++)
            {
                var within = x >= offset.X && x < offset.X + size.X && y >= offset.Y && y < offset.Y + size.Y;
                if (within != inside)
                {
                    continue;
                }

                for (var c = 0; c < a.Channels; c++)
                {
                    if (Math.Abs(a.Sample(x, y, c) - b.Sample(x, y, c)) > near)
                    {
                        count++;
                        break;
                    }
                }
            }
        }

        return count;
    }

    private static readonly MeshVertex[] QuadVertices =
    [
        new(new float3(-0.5f, -0.5f, 0), new float3(0, 0, 1), new float4(1, 0, 0, 1), new float2(0, 1)),
        new(new float3(0.5f, -0.5f, 0), new float3(0, 0, 1), new float4(1, 0, 0, 1), new float2(1, 1)),
        new(new float3(0.5f, 0.5f, 0), new float3(0, 0, 1), new float4(1, 0, 0, 1), new float2(1, 0)),
        new(new float3(-0.5f, 0.5f, 0), new float3(0, 0, 1), new float4(1, 0, 0, 1), new float2(0, 0)),
    ];

    private static UniversePosition At(FrameId frame, double x, double y) => new(frame, new double3(x * 1.2, y, 0));

    private static IEnumerable<Texture> Maps(Material material)
    {
        foreach (var slot in (MaterialTexture[])[material.BaseColorTexture, material.NormalTexture, material.MetallicRoughnessTexture])
        {
            if (slot.Current is { } texture)
            {
                yield return texture;
            }
        }
    }

    // A unit-diameter UV sphere: u around from +x, v down from the north pole, the tangent along u and the bitangent
    // up the image, as glTF's.
    private static (MeshVertex[] Vertices, uint[] Indices) Sphere(int around, int down)
    {
        var vertices = new List<MeshVertex>();
        for (var j = 0; j <= down; j++)
        {
            var theta = Math.PI * j / down;
            for (var i = 0; i <= around; i++)
            {
                var phi = 2 * Math.PI * i / around;
                var n = new float3((float)(Math.Sin(theta) * Math.Cos(phi)), (float)Math.Cos(theta), (float)(-Math.Sin(theta) * Math.Sin(phi)));
                var t = new float3((float)-Math.Sin(phi), 0, (float)-Math.Cos(phi));
                vertices.Add(new MeshVertex(n * 0.5f, n, new float4(t, 1), new float2(i / (float)around, j / (float)down)));
            }
        }

        var indices = new List<uint>();
        for (var j = 0; j < down; j++)
        {
            for (var i = 0; i < around; i++)
            {
                var a = (uint)((j * (around + 1)) + i);
                var b = a + (uint)around + 1;
                indices.AddRange([a, b, a + 1, a + 1, b, b + 1]);
            }
        }

        return ([.. vertices], [.. indices]);
    }
}
