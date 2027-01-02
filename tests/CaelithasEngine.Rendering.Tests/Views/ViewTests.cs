using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Animation;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Creatures;
using CaelithasEngine.Procedural.Meshes;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Views;

// Gpu: two Views on the real device (lavapipe under Xvfb in the nightly job), under synchronization validation. The
// test scene is lit cubes on a ground slab seen by two cameras side by side; slice 17 composites the sky over it.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed unsafe class ViewTests : IDisposable
{
    private const double Au = 1.495978707e11;

    private static readonly double3 Away = new(0.6, 0.48, 0.64);

    [Fact]
    public void The_test_scene_looks_the_same_1_m_6400_km_and_1_AU_from_its_frame_origin_and_a_Frame_allocates_nothing()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ViewTests) + " scene", folder, new int2(192, 96));
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var zone = frames.Add(FrameKind.Zone, system, FramePlacement.At(default));
        renderer.Frames = frames;
        renderer.Light = new DirectionalLight(zone, new double3(0.5, 1, 0.3), new float3(1.2f, 1.1f, 1f), 0.2f);

        // The cameras live in the Star System frame, the meshes in a Zone placed Away from its origin: every draw goes
        // through a frame transform and a double subtraction at the scene's distance.
        var front = new Camera { Orientation = Rotation.About(double3.UnitX, -0.25) };
        var above = new Camera { Orientation = Rotation.About(double3.UnitX, -1.2), VerticalFieldOfView = 1.2 };
        renderer.AddView(front, ViewArea.LeftHalf);
        renderer.AddView(above, ViewArea.RightHalf).SkyColor = new float3(0.6f, 0.3f, 0.2f);
        AddTestScene(renderer, zone);

        var shots = new List<string>();
        foreach (var distance in (double[])[1, 6.4e6, Au])
        {
            var origin = Away * distance;
            frames.Place(zone, FramePlacement.At(origin));
            front.Position = new UniversePosition(system, origin + new double3(0, 2.5, 9));
            above.Position = new UniversePosition(system, origin + new double3(0, 12, 4));
            var path = folder.Combine("out", $"views-depth-{distance:E0}.png");
            var shot = renderer.TakeScreenshot(path);
            Eventually.Until(
                () =>
                {
                    host.Client.RunFrame();
                    return shot.IsFinished;
                },
                $"the screenshot at {distance} m");
            Assert.True(shot.IsWritten, shot.Failure);
            shots.Add(path);
        }

        Goldens.AssertMatches(shots[0], Goldens.RendererOf(renderer.Timings.Report().Driver), "views-depth");
        Goldens.AssertAlike(shots[1], shots[0], "6,400 km against 1 m");
        Goldens.AssertAlike(shots[2], shots[0], "1 AU against 1 m");
        Assert.Equal(["scene clear", "ground cover", "grass interaction", "cull", "shadows", "views", "scene copy", "bloom", "output", "screenshot"], renderer.Plan.Passes.Select(p => p.Pass.Name));

        Allocations.AssertNone(host.Client.RunFrame, runs: 20);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // A user error must throw before the Frame acquires an image and resets its fence: thrown while recording, it left
    // the frame slot's fence unsignalled, and the next Frame on that slot, or disposing the renderer, waited forever.
    [Theory]
    [InlineData("no Frames")]
    [InlineData("a disposed mesh")]
    [InlineData("a camera in a Sector")]
    [InlineData("a removed frame")]
    public void A_View_that_cannot_draw_throws_and_once_mended_the_next_Frames_draw(string mistake)
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ViewTests) + " mistake", folder, new int2(32, 32));
        var renderer = host.Game.Rendering;
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var zone = frames.Add(FrameKind.Zone, system, FramePlacement.At(default));
        renderer.Frames = frames;
        var camera = new Camera { Position = new UniversePosition(system, new double3(0, 0, 5)) };
        renderer.AddView(camera);
        var (vertices, indices) = Cube();
        var cube = renderer.CreateMesh(vertices, indices);
        var instance = renderer.AddMesh(cube, new UniversePosition(zone, default));
        host.Client.RunFrame();

        Action mend = () => renderer.RemoveMesh(instance);
        switch (mistake)
        {
            case "no Frames":
                renderer.Frames = null;
                mend = () => renderer.Frames = frames;
                break;
            case "a disposed mesh":
                cube.Dispose();
                break;
            case "a camera in a Sector":
                var position = camera.Position;
                camera.Position = new UniversePosition(galaxy, new long3(1, 0, 0), default);
                mend = () => camera.Position = position;
                break;
            case "a removed frame":
                var lost = frames.Add(FrameKind.Zone, system, FramePlacement.At(default));
                var stray = renderer.AddMesh(cube, new UniversePosition(lost, default));
                frames.Remove(lost);
                mend = () => renderer.RemoveMesh(stray);
                break;
        }

        var thrown = Record.Exception(host.Client.RunFrame);
        Assert.True(thrown is InvalidOperationException or ArgumentException, $"{mistake}: {thrown}");

        mend();
        var presented = renderer.FramesPresented;
        for (var i = 0; i < Swapchain.FramesInFlight + 1; i++)
        {
            host.Client.RunFrame();
        }

        Assert.Equal(presented + Swapchain.FramesInFlight + 1, renderer.FramesPresented);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    [Fact]
    public void Depth_keeps_the_nearer_of_two_surfaces_1e_5_apart_from_20_cm_to_1_AU_whatever_the_draw_order_and_each_View_starts_clear()
    {
        // Bands of two overlapping quads facing the camera, the second 1e-5 farther; even bands draw the near one first.
        double[] distances = [0.2, 1, 30, 1e3, 6.4e4, 6.4e6, 3.84e8, Au];
        const double separation = 1e-5;
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ViewTests) + " depth", folder, new int2(64, 64));
        var renderer = host.Game.Rendering;
        host.Client.RunFrame();
        var size = renderer.MainSwapchain.Extent;
        var frame = new ReferenceFrames().Root;
        var camera = new Camera { Position = new UniversePosition(frame, new double3(6.4e6, 0, 0)) };
        renderer.AddView(camera);

        // An inset View over the left end of the farthest band, looking away from every quad: it must start from clear
        // depth, not test against the View drawn under it.
        var away = new Camera { Position = camera.Position, Orientation = Rotation.About(double3.UnitY, Math.PI) };
        renderer.AddView(away, new ViewArea(0, 0.875f, 0.125f, 0.125f));
        var quad = renderer.CreateMesh(QuadVertices, QuadIndices);
        var band = size.Y / distances.Length;
        var tan = Math.Tan(camera.VerticalFieldOfView / 2);
        for (var b = 0; b < distances.Length; b++)
        {
            // A 6 x 1 quad scaled to 3/4 of a band; the near one spans columns 1/16 to 10/16, the far one 6/16 to 15/16.
            var rows = band * 3 / 4;
            var centreY = (b * band) + (band / 2.0);
            var near = (Distance: distances[b], CentreX: size.X * 5.5 / 16);
            var far = (Distance: distances[b] * (1 + separation), CentreX: size.X * 10.5 / 16);
            foreach (var (distance, centreX) in b % 2 == 0 ? (ValueTuple<double, double>[])[near, far] : [far, near])
            {
                var metresPerPixel = 2 * distance * tan / size.Y;
                var x = ((centreX * 2 / size.X) - 1) * distance * tan * size.X / size.Y;
                var y = -((centreY * 2 / size.Y) - 1) * distance * tan;
                var instance = renderer.AddMesh(quad, new UniversePosition(frame, camera.Position.Offset + new double3(x, y, -distance)));
                instance.Scale = metresPerPixel * rows;
            }
        }

        using var readback = new TargetReadback(renderer.Gpu, size);
        renderer.Graph.AddPass("depth readback", RenderPhase.Capture, TargetReadback.Record, readback)
            .Use(renderer.DepthTarget, ResourceAccess.TransferSource)
            .KeepAlive();
        host.Client.RunFrame();
        renderer.Gpu.WaitIdle();
        var depth = readback.Read<float>();

        var problems = new List<string>();
        var previous = float.PositiveInfinity;
        for (var b = 0; b < distances.Length; b++)
        {
            var row = (b * band) + (band / 2);
            var near = depth[(row * size.X) + (size.X * 3 / 16)];
            var both = depth[(row * size.X) + (size.X * 8 / 16)];
            var far = depth[(row * size.X) + (size.X * 13 / 16)];
            var expected = (float)(camera.Near / distances[b]);
            if (Math.Abs(near - expected) > expected * 1e-6 || both != near || !(far < near) || !(near < previous))
            {
                problems.Add($"{distances[b]} m: near {near:E9} (expected {expected:E9}), overlap {both:E9}, far {far:E9}, nearer band {previous:E9}");
            }

            previous = near;
            if (depth[(row * size.X) + 1] != 0 || depth[(b * band * size.X) + (size.X / 2)] != 0)
            {
                problems.Add($"{distances[b]} m: a pixel no quad covers holds depth {depth[(row * size.X) + 1]:E9}, not the clear value 0.");
            }
        }

        var inset = depth[((((distances.Length - 1) * band) + (band / 2)) * size.X) + (size.X * 3 / 32)];
        if (inset != 0)
        {
            problems.Add($"The inset View holds depth {inset:E9} from the View under it, not the clear value 0.");
        }

        Assert.Empty(problems);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // A Detail Level fade shades each pixel once (docs/design/depth-prepass.md): two levels of the same quad, the finer
    // red and the coarser green, halfway up their fade band, so their triangles coincide. The pre-pass keeps each pixel
    // in one level by the fade's dither, and the shading must shade it in that level alone: the red pixels are exactly
    // those whose dither lies below one threshold, and each colour holds a fair share. Without TAA the dither takes no
    // offset; under TAA, the Frame just after a cut in jitter phase 3 takes that phase's. With a blue level between them that
    // FarDetailBias leaves no distance, the red one still fades into the green.
    [Fact]
    public void In_a_Detail_Level_fade_each_pixel_shades_only_the_level_its_dither_keeps_with_and_without_TAA_and_past_a_skipped_level()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ViewTests) + " fade", folder, new int2(96, 96));
        var renderer = host.Game.Rendering;
        const uint Red = 0xFF0000FF;
        const uint Green = 0xFF00FF00;
        MeshVertex[] vertices =
        [
            new(new float3(-1, -1, 0), float3.UnitZ, Color: Red), new(new float3(1, -1, 0), float3.UnitZ, Color: Red),
            new(new float3(1, 1, 0), float3.UnitZ, Color: Red), new(new float3(-1, 1, 0), float3.UnitZ, Color: Red),
            new(new float3(-1, -1, 0), float3.UnitZ, Color: Green), new(new float3(1, -1, 0), float3.UnitZ, Color: Green),
            new(new float3(1, 1, 0), float3.UnitZ, Color: Green), new(new float3(-1, 1, 0), float3.UnitZ, Color: Green),
        ];
        uint[] indices = [0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7];
        var between = Array.ConvertAll(vertices[..4], v => v with { Color = 0xFFFF0000 });
        const float Switch = 0.5f;
        var mesh = renderer.CreateMesh(vertices, indices, [new MeshDetailLevel(0, 6, Switch), new MeshDetailLevel(6, 6, 0.1f)]);
        var frame = new ReferenceFrames().Root;
        var camera = new Camera { Position = new UniversePosition(frame, default), VerticalFieldOfView = 1.0 };
        var view = renderer.AddView(camera);
        view.SkyColor = new float3(0, 0, 0.5f);

        // The cull's measure, focal * radius / distance, halfway between the switch and the band's top.
        var distance = mesh.Sphere.W / Math.Tan(camera.VerticalFieldOfView / 2) / (Switch * (1 + (InstanceCull.FadeBand / 2)));
        var instance = renderer.AddMesh(mesh, new UniversePosition(frame, new double3(0, 0, -distance)));
        host.Client.RunFrame();
        host.Client.RunFrame();

        var size = renderer.MainSwapchain.Extent;
        using var readback = new TargetReadback(renderer.Gpu, size, 4 * sizeof(ushort), VkImageAspectFlags.ColorBit, onArm: true);
        renderer.Graph.AddPass("scene readback", RenderPhase.Capture, TargetReadback.Record, readback)
            .Use(renderer.SceneTarget, ResourceAccess.TransferSource)
            .KeepAlive();
        host.Client.RunFrame();

        string? Check(string label, uint offset)
        {
            readback.Arm();
            host.Client.RunFrame();
            renderer.Gpu.WaitIdle();
            var halves = readback.Read<ushort>();
            var (red, green) = (0, 0);
            var (redHighest, greenLowest) = (-1, 128);
            for (var y = 0; y < size.Y; y++)
            {
                for (var x = 0; x < size.X; x++)
                {
                    var i = 4 * ((y * size.X) + x);
                    var (r, g, b) = ((float)BitConverter.UInt16BitsToHalf(halves[i]), (float)BitConverter.UInt16BitsToHalf(halves[i + 1]), (float)BitConverter.UInt16BitsToHalf(halves[i + 2]));
                    var dither = (int)InstanceCull.Dither((uint)x, (uint)y, offset);
                    if (r > g && r > b)
                    {
                        (red, redHighest) = (red + 1, Math.Max(redHighest, dither));
                    }
                    else if (g > r && g > b)
                    {
                        (green, greenLowest) = (green + 1, Math.Min(greenLowest, dither));
                    }
                }
            }

            var total = red + green;
            return total < 400 || red < total / 4 || green < total / 4 || redHighest >= greenLowest
                ? $"{label}: {red} red and {green} green pixels, red dither up to {redHighest}, green from {greenLowest}: a pixel shaded in a level the dither did not keep."
                : null;
        }

        var off = Check("Without TAA", 0);
        renderer.Settings = renderer.Settings with { TemporalAa = true };
        renderer.ViewPass!.HeldJitter = 3;
        host.Client.RunFrame();
        view.Cut();
        var on = Check("Under TAA", TemporalAa.FadeOffset(3));
        renderer.RemoveMesh(instance);
        renderer.Settings = renderer.Settings with { TemporalAa = false, FarDetailBias = 1 };
        var skipping = renderer.CreateMesh([.. vertices, .. between], [.. indices, 8, 9, 10, 8, 10, 11], [new MeshDetailLevel(0, 6, Switch), new MeshDetailLevel(12, 6, 0.3f), new MeshDetailLevel(6, 6, 0.1f)]);
        renderer.AddMesh(skipping, new UniversePosition(frame, new double3(0, 0, -distance)));
        host.Client.RunFrame();
        host.Client.RunFrame();
        var skipped = Check("Past a skipped level", 0);
        Assert.Multiple(() => Assert.Null(off), () => Assert.Null(on), () => Assert.Null(skipped));
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // Three of one shape side by side at a size where it draws its coarse level, green: one with a detail bias keeps the finer red one, rigid or posed, and the one without draws to the bit as it does
    // beside them without any. The bias can go again, and with it what it took.
    [Fact]
    public void An_instance_with_a_detail_bias_keeps_its_finer_level_rigid_or_posed_and_the_others_draw_as_before()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ViewTests) + " bias", folder, new int2(96, 96));
        var renderer = host.Game.Rendering;
        MeshVertex[] vertices = [.. Quad(0xFF0000FF), .. Quad(0xFF00FF00)];
        uint[] indices = [0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7];
        MeshDetailLevel[] levels = [new(0, 6, 0.5f), new(6, 6, 0.1f)];
        var mesh = renderer.CreateMesh(vertices, indices, levels);
        var bending = renderer.CreateMesh(vertices, indices, levels, Material.Default, new MeshBones([default], [.. Enumerable.Repeat(BoneWeights.On(0), vertices.Length)]));
        var frame = new ReferenceFrames().Root;
        var camera = new Camera { Position = new UniversePosition(frame, default), VerticalFieldOfView = 1.0 };
        renderer.AddView(camera).SkyColor = new float3(0, 0, 0.5f);
        var distance = mesh.Sphere.W / Math.Tan(0.5) / 0.4;
        MeshInstance[] instances = [Add(mesh, -2.2), Add(mesh, 0), Add(bending, 2.2)];
        instances[2].SetPose([new BoneTransform(default, System.Numerics.Quaternion.Identity)]);
        host.Client.RunFrame();
        host.Client.RunFrame();

        var size = renderer.MainSwapchain.Extent;
        using var readback = new TargetReadback(renderer.Gpu, size, 4 * sizeof(ushort), VkImageAspectFlags.ColorBit, onArm: true);
        renderer.Graph.AddPass("scene readback", RenderPhase.Capture, TargetReadback.Record, readback)
            .Use(renderer.SceneTarget, ResourceAccess.TransferSource)
            .KeepAlive();
        host.Client.RunFrame();

        var (none, before) = Shoot();
        (instances[1].DetailBias, instances[2].DetailBias) = (-1, -1);
        var (two, biased) = Shoot();
        (instances[1].DetailBias, instances[2].DetailBias) = (0, 0);
        var (gone, after) = Shoot();

        Assert.Equal(("green green green", "green red red", "green green green"), (none, two, gone));
        Assert.Equal(before, after);
        Assert.Equal(Left(before), Left(biased));
        Assert.Equal(0, renderer.ViewPass!.BiasedRows);

        // Each Frame another bias, and no Frame allocates once the first rows are there.
        var turn = 0;
        Allocations.AssertNone(
            () =>
            {
                instances[1].DetailBias = -1 - (0.01f * (turn++ % 50));
                host.Client.RunFrame();
            },
            runs: 10);
        Assert.Equal(1, renderer.ViewPass!.BiasedRows);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);

        MeshInstance Add(Mesh mesh, double x) => renderer.AddMesh(mesh, new UniversePosition(frame, new double3(x, 0, -distance)));

        (string Colours, ushort[] Picture) Shoot()
        {
            host.Client.RunFrame();
            readback.Arm();
            host.Client.RunFrame();
            renderer.Gpu.WaitIdle();
            var halves = readback.Read<ushort>().ToArray();
            return (string.Join(' ', new[] { -2.2, 0, 2.2 }.Select(x =>
            {
                var at = 4 * ((size.Y / 2 * size.X) + (int)((0.5 + (x / (2 * distance * Math.Tan(0.5)))) * size.X));
                return (float)BitConverter.UInt16BitsToHalf(halves[at]) > (float)BitConverter.UInt16BitsToHalf(halves[at + 1]) ? "red" : "green";
            })), halves);
        }

        // The columns of the first one.
        ushort[] Left(ushort[] picture) => [.. picture.Where((_, i) => i / 4 % size.X < size.X / 3)];

        static MeshVertex[] Quad(uint colour) =>
        [
            new(new float3(-1, -1, 0), float3.UnitZ, Color: colour), new(new float3(1, -1, 0), float3.UnitZ, Color: colour),
            new(new float3(1, 1, 0), float3.UnitZ, Color: colour), new(new float3(-1, 1, 0), float3.UnitZ, Color: colour),
        ];
    }

    // The depth pre-pass's thin G-buffer against a CPU ray cast: a cube turned off every axis, seen by a camera turned too,
    // under Photoreal single-sampled and under Anime with 4x MSAA, resolved to sample 0. Each pixel whose neighbours see
    // the same face holds that face's normal in the camera's axes, the material's roughness and a solid surface's
    // material byte with the View's preset; each pixel with nothing near it holds 0, no surface.
    [Fact]
    public void The_pre_pass_writes_each_pixels_view_normal_roughness_and_material_byte_single_sampled_and_under_MSAA()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ViewTests) + " pre-pass", folder, new int2(96, 64));
        var renderer = host.Game.Rendering;
        host.Client.RunFrame();
        var size = renderer.MainSwapchain.Extent;
        var frame = new ReferenceFrames().Root;
        var camera = new Camera
        {
            Position = new UniversePosition(frame, new double3(0.4, 0.3, 4)),
            Orientation = Rotation.Compose(Rotation.About(double3.UnitY, 0.12), Rotation.About(double3.UnitX, -0.08)),
        };
        var view = renderer.AddView(camera);
        var (vertices, indices) = Cube();
        var material = new Material { Roughness = 0.4f };
        var cube = renderer.AddMesh(renderer.CreateMesh(vertices, indices, [new MeshDetailLevel(0, indices.Length, 0)], material), new UniversePosition(frame, default));
        cube.Scale = 1.6;
        cube.Rotation = Rotation.About(Normalize(new double3(1, 2, 0.5)), 0.8);

        using var normals = new TargetReadback(renderer.Gpu, size, sizeof(uint), VkImageAspectFlags.ColorBit, onArm: true);
        using var materials = new TargetReadback(renderer.Gpu, size, sizeof(ushort), VkImageAspectFlags.ColorBit, onArm: true);
        renderer.Graph.AddPass("normal readback", RenderPhase.Capture, TargetReadback.Record, normals)
            .Use(renderer.GBuffer.Normals, ResourceAccess.TransferSource)
            .KeepAlive();
        renderer.Graph.AddPass("material readback", RenderPhase.Capture, TargetReadback.Record, materials)
            .Use(renderer.GBuffer.Materials, ResourceAccess.TransferSource)
            .KeepAlive();

        // Per pixel the face the ray through its centre enters, 0 to 5, or -1.
        var faces = new int[size.X * size.Y];
        var focal = 1 / Math.Tan(camera.VerticalFieldOfView / 2);
        var aspect = (double)size.X / size.Y;
        for (var y = 0; y < size.Y; y++)
        {
            for (var x = 0; x < size.X; x++)
            {
                var ndcX = (((x + 0.5) / size.X) * 2) - 1;
                var ndcY = (((y + 0.5) / size.Y) * 2) - 1;
                var ray = Turn(camera.Orientation, new double3(ndcX * aspect / focal, -ndcY / focal, -1));
                faces[(y * size.X) + x] = Entered(cube, Unturn(cube.Rotation, camera.Position.Offset) / cube.Scale, Unturn(cube.Rotation, ray));
            }
        }

        var problems = new List<string>();
        var roughness = (int)MathF.Round(material.Roughness * 255);
        foreach (var (preset, msaa) in ((ShadingPreset, Msaa)[])[(ShadingPreset.Photoreal, Msaa.Off), (ShadingPreset.Anime, Msaa.X4)])
        {
            view.ShadingPreset = preset;
            renderer.Settings = renderer.Settings with { Msaa = msaa };
            host.Client.RunFrame();
            normals.Arm();
            materials.Arm();
            host.Client.RunFrame();
            renderer.Gpu.WaitIdle();
            var normal = normals.Read<uint>();
            var surface = materials.Read<ushort>();
            var expected = ThinGBuffer.MaterialByte(Surface.Solid, preset.Index);
            var (seen, empty) = (new HashSet<int>(), 0);
            for (var y = 3; y < size.Y - 3; y++)
            {
                for (var x = 3; x < size.X - 3; x++)
                {
                    var i = (y * size.X) + x;
                    var face = faces[i];
                    if (!Alike(faces, size, x, y, face == -1 ? 3 : 1))
                    {
                        continue;
                    }

                    var (r, m) = (surface[i] & 0xFF, surface[i] >> 8);
                    if (face == -1)
                    {
                        empty++;
                        if (normal[i] != 0 || surface[i] != 0)
                        {
                            problems.Add($"{preset.Name}, {msaa}: ({x}, {y}) sees nothing but holds normal {normal[i]:X8}, material {surface[i]:X4}.");
                        }

                        continue;
                    }

                    seen.Add(face);
                    var want = Unturn(camera.Orientation, Turn(cube.Rotation, FaceNormal(face)));
                    var got = ThinGBuffer.DecodeNormal(new uint2(normal[i] & 0xFFFF, normal[i] >> 16));
                    var cosine = (got.X * want.X) + (got.Y * want.Y) + (got.Z * want.Z);
                    if (cosine < 0.99995 || r != roughness || m != expected)
                    {
                        problems.Add($"{preset.Name}, {msaa}: ({x}, {y}) on face {face} holds normal {got} for {want}, roughness {r} for {roughness}, material {m} for {expected}.");
                    }
                }
            }

            Assert.True(seen.Count == 3 && empty > 1000, $"{preset.Name}, {msaa}: the camera sees {seen.Count} faces and {empty} empty pixels, not 3 and the background.");
        }

        Assert.True(problems.Count == 0, string.Join('\n', problems.Take(20)));
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // Whether every pixel within reach of (x, y) sees the same face of the cube, or nothing.
    private static bool Alike(int[] faces, int2 size, int x, int y, int reach)
    {
        for (var dy = -reach; dy <= reach; dy++)
        {
            for (var dx = -reach; dx <= reach; dx++)
            {
                if (faces[((y + dy) * size.X) + x + dx] != faces[(y * size.X) + x])
                {
                    return false;
                }
            }
        }

        return true;
    }

    // The face of a unit cube scaled by the instance's scale at the origin that a ray from origin along direction, both
    // in the cube's axes, enters: Cube()'s faces +X, -X, +Y, -Y, +Z, -Z, 0 to 5; -1 when it misses.
    private static int Entered(MeshInstance cube, double3 origin, double3 direction)
    {
        double[] o = [origin.X, origin.Y, origin.Z];
        double[] d = [direction.X / cube.Scale, direction.Y / cube.Scale, direction.Z / cube.Scale];
        var (near, far, face) = (double.NegativeInfinity, double.PositiveInfinity, -1);
        for (var axis = 0; axis < 3; axis++)
        {
            var a = (-0.5 - o[axis]) / d[axis];
            var b = (0.5 - o[axis]) / d[axis];
            var entry = Math.Min(a, b);
            if (entry > near)
            {
                near = entry;
                face = (axis * 2) + (d[axis] < 0 ? 0 : 1);
            }

            far = Math.Min(far, Math.Max(a, b));
        }

        return near <= far && near > 0 ? face : -1;
    }

    private static double3 FaceNormal(int face)
    {
        var n = new double3(face / 2 == 0 ? 1 : 0, face / 2 == 1 ? 1 : 0, face / 2 == 2 ? 1 : 0);
        return face % 2 == 0 ? n : -n;
    }

    // A unit quaternion turning v, and its inverse.
    private static double3 Turn(doubleQuat q, double3 v)
    {
        var u = new double3(q.X, q.Y, q.Z);
        var t = Cross(u, v) * 2;
        return v + (t * q.W) + Cross(u, t);
    }

    private static double3 Unturn(doubleQuat q, double3 v) => Turn(new doubleQuat(-q.X, -q.Y, -q.Z, q.W), v);

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    // The GPU cull against its CPU mirror: a 3-level cube drawn by 20,000 instances in one Instance Group and by 64
    // MeshInstances, 100 km from the frame origin, which hide some of each other. Every drawn instance must be in the
    // visible run of the Detail Level InstanceCull.Pick picks, with its fade, and in the next level's while it fades;
    // every instance the mirror keeps but the GPU left out must be hidden by the Frame's final depth, which is nearer
    // everywhere than the pyramid the late phase tested against; and the phases' compacted commands must split each
    // command's instances among them, each in its pipeline bucket's run with its material's row. A third of the group
    // draws the cube with a cut-out, double-sided material, so its commands compact into a bucket of their own. An instance whose pick changes when its scale moves by 1e-4 is on a boundary,
    // where the GPU's rounding may differ, and is not compared. Then the shadow cascades' cull against theirs
    // (AssertCascadesHoldEveryCaster).
    [Fact]
    public void The_GPU_cull_draws_each_instance_in_the_Detail_Level_and_fade_the_CPU_mirror_picks_unless_the_depth_hides_it()
    {
        const int count = 20_000;
        const int single = 64;
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ViewTests) + " cull", folder, new int2(160, 96));
        var renderer = host.Game.Rendering;
        host.Client.RunFrame();
        var size = renderer.MainSwapchain.Extent;
        var frame = new ReferenceFrames().Root;
        var camera = new Camera
        {
            Position = new UniversePosition(frame, new double3(1e5, 0, 0)),
            Orientation = Rotation.About(Normalize(new double3(0.3, 1, 0.1)), 0.4),
            VerticalFieldOfView = 0.9,
        };
        renderer.AddView(camera);

        var (vertices, indices) = Cube();
        uint[] tripled = [.. indices, .. indices, .. indices];
        MeshDetailLevel[] levels = [new(0, 36, 0.3f), new(36, 36, 0.1f), new(72, 36, 0.03f)];
        var cube = renderer.CreateMesh(vertices, tripled, levels);
        var cutOut = renderer.CreateMesh(vertices, tripled, levels, new Material { AlphaMode = AlphaMode.Mask, DoubleSided = true });
        Mesh[] meshes = [cube, cutOut];

        var random = new Random(11);
        var origin = new UniversePosition(frame, camera.Position.Offset + new double3(20, -10, -60));
        var records = new InstanceRecord[count];
        for (var i = 0; i < count; i++)
        {
            var position = new float3((float)((random.NextDouble() * 400) - 200), (float)((random.NextDouble() * 300) - 150), (float)((random.NextDouble() * 700) - 450));
            var turn = Normalize(new double3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5));
            var scale = (float)Math.Exp((random.NextDouble() * 6) - 3);
            records[i] = new InstanceRecord(position, Rotation.About(turn, random.NextDouble() * 6.3), scale, meshes[i % 3 / 2].Row, new float3(0.5f, 0.5f, 0.5f));
        }

        var group = renderer.AddInstances(origin, records);
        var instances = new MeshInstance[single];
        for (var i = 0; i < single; i++)
        {
            instances[i] = renderer.AddMesh(cube, new UniversePosition(frame, camera.Position.Offset + new double3((random.NextDouble() * 80) - 40, (random.NextDouble() * 60) - 30, -random.NextDouble() * 120)));
            instances[i].Scale = Math.Exp((random.NextDouble() * 5) - 3);
            instances[i].Rotation = Rotation.About(double3.UnitY, random.NextDouble() * 6.3);
        }

        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return group.Uploaded;
            },
            "the Instance Group's upload");

        // The visible list then names pool slots, not placements.
        renderer.ViewPass!.PlacementLimit = 0;

        // A few Frames, so the visibility bits settle, then the one read back.
        for (var f = 0; f < 4; f++)
        {
            host.Client.RunFrame();
        }

        var views = renderer.ViewPass!;
        var work = views.CullWork(0, 0);
        using var readback = new CullReadback(renderer.Gpu, work.Bytes, views);
        renderer.Graph.AddPass("cull readback", RenderPhase.Capture, CullReadback.Record, readback).KeepAlive();
        using var depthReadback = new TargetReadback(renderer.Gpu, size);
        renderer.Graph.AddPass("depth readback", RenderPhase.Capture, TargetReadback.Record, depthReadback)
            .Use(renderer.DepthTarget, ResourceAccess.TransferSource)
            .KeepAlive();
        host.Client.RunFrame();
        renderer.Gpu.WaitIdle();
        var bytes = readback.Read();
        var depth = depthReadback.Read<float>();
        var pyramid = new float[HiZ.Length(size)];
        HiZ.Build(depth, size, pyramid);

        // What the mirror picks for each pool slot, and which slots sit on a boundary.
        var view = new CameraView(camera, size.X / (double)size.Y);
        var cull = new CullView(view);
        var row = new MeshRow { Sphere = cube.Sphere, SwitchHeight = new float4(0.3f, 0.1f, 0.03f, 0), Levels = 3 };
        var expected = new Dictionary<long, Expected>();
        var groupView = new GroupView(view.Relative(FrameTransform.Identity, origin.Offset, doubleQuat.Identity, 1), 1);
        for (var i = 0; i < count; i++)
        {
            expected[group.Start + i] = Pick(cull, groupView, records[i], row, (uint)single);
        }

        for (var i = 0; i < single; i++)
        {
            var instance = instances[i];
            var relative = view.Relative(FrameTransform.Identity, instance.Position.Offset, instance.Rotation, instance.Scale);
            expected[instance.Slot] = Pick(cull, new GroupView(relative, (float)instance.Scale), instance.Written, row, (uint)i);
        }

        // Each mesh's level's command: its run of the visible list holds the instances that do not fade from the front
        // and those that do from the back.
        var commands = MemoryMarshal.Cast<byte, DrawCommand>(bytes.AsSpan(0, (views.CommandCount + 1) * sizeof(DrawCommand)));
        var faded = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan((int)work.Faded, views.CommandCount * sizeof(uint)));
        var visible = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan((int)work.Visible));
        var seen = new Dictionary<long, List<(int Level, byte Fade)>>();
        var problems = new List<string>();
        for (var c = 0; c < meshes.Length * levels.Length; c++)
        {
            var level = c % levels.Length;
            var index = views.FirstCommand(meshes[c / levels.Length].Row) + level;
            foreach (var at in Entries(commands, faded, index))
            {
                var slot = visible[(int)at * 2];
                var packed = visible[((int)at * 2) + 1];
                if (((packed >> InstanceCull.FadeShift) == 0) != (at < commands[index].FirstInstance + commands[index].InstanceCount))
                {
                    problems.Add($"Slot {slot} sits at the wrong end of its command's run for its fade.");
                }

                var drawnGroup = packed & InstanceRecord.IndexMask;
                if (!expected.TryGetValue(slot, out var pick) || pick.Group != drawnGroup)
                {
                    problems.Add($"Slot {slot} is drawn with group {drawnGroup}, which is not its own.");
                    continue;
                }

                if (!seen.TryGetValue(slot, out var draws))
                {
                    seen[slot] = draws = [];
                }

                draws.Add((level, (byte)(packed >> InstanceCull.FadeShift)));
            }
        }

        var boundary = 0;
        var drawn = 0;
        var hidden = 0;
        foreach (var (slot, pick) in expected)
        {
            var draws = seen.TryGetValue(slot, out var d) ? d.Order().ToArray() : [];
            drawn += draws.Length > 0 ? 1 : 0;
            (int, byte)[] wanted = pick.Level < 0 ? []
                : pick.Fade == 0 || pick.Level + 1 >= levels.Length ? [(pick.Level, pick.Fade)]
                : [(pick.Level, pick.Fade), (pick.Level + 1, (byte)(pick.Fade | InstanceCull.FadeCoarser))];
            if (pick.Boundary)
            {
                boundary++;
            }
            else if (draws.Length == 0 && wanted.Length > 0)
            {
                // Left out: hidden behind the final depth, tested a hair smaller so the mirror's rounding cannot save it.
                hidden++;
                if (!HiZ.Occluded(cull, pick.Centre, pick.Radius * (1 - 1e-3f), size, pyramid))
                {
                    problems.Add($"Slot {slot}: the GPU left out an instance that the final depth does not hide.");
                }
            }
            else if (!draws.SequenceEqual(wanted))
            {
                problems.Add($"Slot {slot}: the GPU drew {string.Join(", ", draws)}, the mirror picks {string.Join(", ", wanted)}.");
            }
        }

        // The phases' compacted commands split each end of each command's run into consecutive runs, the front's in its
        // command's bucket and the back's in its faded bucket, each with its material's row, and say how many per bucket.
        var info = new Dictionary<uint, (CommandInfo Info, int Index)>();
        for (var c = 0; c < views.CommandCount; c++)
        {
            info[commands[c].FirstIndex] = (views.Info(c), c);
        }

        var runs = new List<(uint FirstIndex, uint FirstInstance, uint Count)>();
        var buckets = new HashSet<uint>();
        foreach (var phase in (ReadOnlySpan<CullMode>)[CullMode.Early, CullMode.Late, CullMode.Foliage])
        {
            var (at, countAt, materialsAt) = views.CullPhase(phase);
            var compact = MemoryMarshal.Cast<byte, DrawCommand>(bytes.AsSpan((int)at, views.CommandCount * 2 * sizeof(DrawCommand))).ToArray();
            var drawMaterials = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan((int)materialsAt, views.CommandCount * 2 * sizeof(uint))).ToArray();
            for (var b = 0; b < ViewPass.Buckets; b++)
            {
                var (start, length) = views.Bucket(b);
                var drawCount = (int)MemoryMarshal.Read<uint>(bytes.AsSpan((int)countAt + (b * sizeof(uint))));
                if (drawCount > length)
                {
                    problems.Add($"Bucket {b} of the {phase} phase compacted {drawCount} commands into a run of {length}.");
                    continue;
                }

                for (var k = start; k < start + drawCount; k++)
                {
                    var (command, index) = info[compact[k].FirstIndex];
                    var back = compact[k].FirstInstance >= commands[index].FirstInstance + commands[index].InstanceCount;
                    var bucket = back ? ViewPass.FadedBucket((int)command.Bucket) : (int)command.Bucket;
                    if (bucket != b || command.Material != drawMaterials[k])
                    {
                        problems.Add($"Command {compact[k].FirstIndex} compacted into bucket {b} with material {drawMaterials[k]}, not {bucket} and {command.Material}.");
                    }

                    buckets.Add((uint)b);
                    runs.Add((compact[k].FirstIndex, compact[k].FirstInstance, compact[k].InstanceCount));
                }
            }
        }

        for (var c = 0; c < views.CommandCount; c++)
        {
            var command = commands[c];
            var front = command.FirstInstance + command.InstanceCount;
            var next = command.FirstInstance;
            foreach (var run in runs.Where(r => r.FirstIndex == command.FirstIndex).OrderBy(r => r.FirstInstance))
            {
                if (next == front)
                {
                    // The back's runs start where the fading instances do.
                    next = commands[c + 1].FirstInstance - faded[c];
                }

                if (run.FirstInstance != next)
                {
                    problems.Add($"A compacted run of command {command.FirstIndex} starts at {run.FirstInstance}, not {next}.");
                }

                next += run.Count;
            }

            var end = faded[c] == 0 ? front : commands[c + 1].FirstInstance;
            if (next != end)
            {
                problems.Add($"The compacted runs of command {command.FirstIndex} end at {next}, not {end}.");
            }
        }

        Assert.Empty(problems.Take(20));
        Assert.Equal([0u, 2u, 5u], buckets.Order());
        Assert.True(boundary < count / 200, $"{boundary} of {count + single} instances sit on a boundary.");
        Assert.True(drawn > 1000 && hidden > 10 && commands[..views.CommandCount].ToArray().Count(c => c.InstanceCount > 0) == meshes.Length * levels.Length, $"Only {drawn} instances in all levels are drawn and {hidden} hidden: the scene tests too little.");
        AssertCascadesHoldEveryCaster(host, camera, frame);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);

        static Expected Pick(in CullView cull, in GroupView group, in InstanceRecord record, in MeshRow row, uint index)
        {
            var pick = InstanceCull.Pick(cull, group, record, row);
            var smaller = InstanceCull.Pick(cull, group, Scaled(record, 1 - 1e-4f), row);
            var larger = InstanceCull.Pick(cull, group, Scaled(record, 1 + 1e-4f), row);
            var boundary = smaller.Level != pick.Level || larger.Level != pick.Level || smaller.Fade != pick.Fade || larger.Fade != pick.Fade
                || (smaller.Fade == 0) != (larger.Fade == 0);
            return new Expected(pick.Level, pick.Fade, index, boundary, pick.Centre, pick.Radius);
        }

        static InstanceRecord Scaled(in InstanceRecord record, float factor) =>
            new(record.Position, Quat(record.Rotation()), record.Scale * factor, record.MeshRow, default);

        static doubleQuat Quat(float4 q) => new(q.X, q.Y, q.Z, q.W);
    }

    // Prepare leaves out the groups that cast into nothing a cascade draws, by a sphere around each, and the cull must
    // still list every instance that casts, by its own sphere. Swaying trunks 8 m tall, in groups of two, stand around
    // each cascade's box, from well inside to past where the wind still leans them in, and up to 1.5 km towards a
    // low sun, so their shadows alone reach it. The nearest cascade holds them all in the very Frame their upload ends,
    // which comes after Prepare, and as the camera moves the box over them; the cached one, drawn whole, holds them at rest.
    // MeshInstances jump there from their mirror image in the frame's y axis, which once left their sphere behind.
    private static void AssertCascadesHoldEveryCaster(TestHost host, Camera camera, FrameId frame)
    {
        var renderer = host.Game.Rendering;
        var views = renderer.ViewPass!;
        renderer.Light = new DirectionalLight(frame, new double3(1, 0.15, 0.2), new float3(1), 0.2f);
        renderer.Wind = new Wind(frame, new double3(0.2, 0, 1), 25, 0.5f);
        views.ShadowOverride = new ShadowSettings(2, 256, 60, 1, ShadowSettings.LastLevel);
        Frame();

        var (vertices, indices) = FoliageTests.Branch(radius: 0.2f, length: 8, lean: 0);
        var trunk = renderer.CreateMesh(vertices, indices, [], new Material(), VertexKind.Foliage);
        Eventually.Until(
            () =>
            {
                Frame();
                return trunk.IsResident;
            },
            "the trunk's upload");
        var margin = FoliageWind.Margin(renderer.Wind.Strength, renderer.Wind.GustShare, FoliageWind.Response(trunk.WindStiffness), trunk.WindHeight);
        var reach = trunk.Sphere.W + margin;
        var random = new Random(7);
        var casters = new List<(InstanceGroup Group, UniversePosition Origin, InstanceRecord[] Records)>();
        for (var g = 0; g < 600; g++)
        {
            var box = views.Sun[g % 2];
            var side = box.Extent(256);
            var edge = side + (((random.NextDouble() * 2) - 1) * reach * 1.3);
            var (across, up) = g % 4 < 2 ? (edge, ((random.NextDouble() * 2) - 1) * side) : (((random.NextDouble() * 2) - 1) * side, edge);
            var sign = g % 8 < 4 ? 1 : -1;
            var centre = box.Centre + (box.AxisX * (across * sign)) + (box.AxisY * (up * sign)) + (box.AxisZ * (random.NextDouble() * 1500));
            InstanceRecord[] records =
            [
                new(new float3(0, -4, 0), doubleQuat.Identity, 1, trunk.Row, new float3(0.5f), foliage: true),
                new(new float3(0.5f, -4, 0.5f), Rotation.About(double3.UnitY, random.NextDouble() * 6.3), 0.7f, trunk.Row, new float3(0.5f), foliage: true),
            ];
            var origin = new UniversePosition(frame, centre);
            casters.Add((renderer.AddInstances(origin, records), origin, records));
        }

        var movers = new List<(MeshInstance Instance, double3 Target)>();
        for (var m = 0; m < 20; m++)
        {
            var target = views.Sun[0].Centre + (views.Sun[0].AxisZ * (300 + (50 * m)));
            movers.Add((renderer.AddMesh(trunk, new UniversePosition(frame, new double3(-target.X, target.Y, -target.Z))), target));
        }

        // Large enough for the tables with the trunks in them, which only the next Frame builds.
        var bytes = (views.CullWork(0, 1).Bytes * 2) + (1 << 20);
        using var nearestReadback = new CullReadback(renderer.Gpu, bytes, views, 1);
        using var cachedReadback = new CullReadback(renderer.Gpu, bytes, views, 2);
        renderer.Graph.AddPass("cascade 0 readback", RenderPhase.Capture, CullReadback.Record, nearestReadback).KeepAlive();
        renderer.Graph.AddPass("cascade 1 readback", RenderPhase.Capture, CullReadback.Record, cachedReadback).KeepAlive();
        Assert.All(casters, c => Assert.False(c.Group.Uploaded));
        Frame();
        Assert.All(casters, c => Assert.True(c.Group.Uploaded));
        var (all, onlySwaying) = Compare(nearestReadback, 0, margin);
        Assert.True(all > 100 && onlySwaying > 20, $"{all} trunks cast into the nearest cascade, {onlySwaying} only by the wind: the scene tests too little.");

        views.Sun.RedrawCached();
        Frame();
        Assert.True(views.Sun.Update(1).Full);
        Compare(nearestReadback, 0, margin);
        Assert.True(Compare(cachedReadback, 1, 0).All > 200);

        var start = camera.Position.Offset;
        for (var f = 1; f <= 3; f++)
        {
            camera.Position = new UniversePosition(frame, start + (new double3(3.6, 1.2, -2.8) * f));
            foreach (var (instance, target) in movers)
            {
                instance.Position = new UniversePosition(frame, target);
            }

            Frame();
            Compare(nearestReadback, 0, margin);
        }

        // One Frame at a time: the readbacks above stay in the graph, and no two copies into one buffer may be in flight.
        void Frame()
        {
            renderer.Gpu.WaitIdle();
            host.Client.RunFrame();
        }

        // The trunks whose sphere, grown by the wind, meets the cascade's box, by the cull's own test (cull.slang's
        // castShadow, castCached), against the slots in the GPU's lists. A millimetre from the edge either may be right.
        (int All, int OnlySwaying) Compare(CullReadback readback, int cascade, float sway)
        {
            renderer.Gpu.WaitIdle();
            var read = readback.Read();
            var work = views.CullWork(0, 1 + cascade);
            Assert.True(work.Bytes <= bytes, "The readback is too small.");
            var commands = MemoryMarshal.Cast<byte, DrawCommand>(read.AsSpan(0, (views.CommandCount + 1) * sizeof(DrawCommand))).ToArray();
            var faded = MemoryMarshal.Cast<byte, uint>(read.AsSpan((int)work.Faded, views.CommandCount * sizeof(uint))).ToArray();
            var visible = MemoryMarshal.Cast<byte, uint>(read.AsSpan((int)work.Visible)).ToArray();
            var listed = Enumerable.Range(0, views.CommandCount).SelectMany(c => Entries(commands, faded, c)).Select(at => (long)visible[(int)at * 2]).ToHashSet();
            var sun = views.Sun;
            var view = sun.ViewOf(cascade);
            var extent = sun[cascade].Extent(256);
            var (count, swaying) = (0, 0);
            var wrong = new List<string>();
            foreach (var (group, origin, records) in casters)
            {
                var placed = new GroupView(view.Relative(FrameTransform.Identity, origin.Offset, doubleQuat.Identity, 1), 1);
                for (var i = 0; i < records.Length; i++)
                {
                    Check(group.Start + i, placed, records[i]);
                }
            }

            foreach (var (instance, _) in movers)
            {
                Check(instance.Slot, new GroupView(view.Relative(FrameTransform.Identity, instance.Position.Offset, instance.Rotation, instance.Scale), 1), instance.Written);
            }

            Assert.Empty(wrong.Take(10));
            return (count, swaying);

            void Check(long slot, in GroupView placed, in InstanceRecord record)
            {
                var relative = placed.Place(record, new float3(trunk.Sphere.X, trunk.Sphere.Y, trunk.Sphere.Z));
                double Along(float3 axis) => (axis.X * relative.X) + (axis.Y * relative.Y) + (axis.Z * relative.Z);
                var (x, y, z) = (Math.Abs(Along(view.ViewRow0)), Math.Abs(Along(view.ViewRow1)), Along(view.ViewRow2));

                // How far inside the box the sphere reaches, at its nearest side; below 0 it casts nothing.
                double Inside(double radius) => Math.Min(extent + radius - Math.Max(x, y), Math.Min(z + radius + extent + sun[cascade].Slack, extent + SunShadows.Toward + radius - z));
                var inside = Inside((trunk.Sphere.W + sway) * record.Scale);
                count += inside > 0 ? 1 : 0;
                swaying += inside > 0 && Inside(trunk.Sphere.W * record.Scale) < 0 ? 1 : 0;
                if (Math.Abs(inside) > 1e-3 && inside > 0 != listed.Contains(slot))
                {
                    wrong.Add($"Cascade {cascade}, slot {slot}: {(inside > 0 ? "left out" : "drawn")}, its sphere {inside:F3} m inside.");
                }
            }
        }
    }

    // Two Hi-Z behaviours on the GPU: a solid wall hides the forest behind it, so its instances are culled, while
    // foliage (alpha-tested, animated) never enters the pyramid, so the same forest behind a foliage wall still draws.
    // The left half of the View has the solid wall, the right half the foliage one.
    // The foliage wall is a Static mesh's instance, which the cull places for its vertices like a tree's: vertices that
    // took the placement's name for a pool slot read 64 GiB past the pool, which faults on lavapipe only.
    [Fact]
    public void Instances_behind_a_solid_wall_are_culled_and_behind_foliage_are_drawn()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ViewTests) + " walls", folder, new int2(128, 72));
        var renderer = host.Game.Rendering;
        host.Client.RunFrame();
        var frame = new ReferenceFrames().Root;
        var camera = new Camera { Position = new UniversePosition(frame, new double3(0, 0, 0)), VerticalFieldOfView = 1.0 };
        renderer.AddView(camera);
        var (vertices, indices) = Cube();
        var cube = renderer.CreateMesh(vertices, indices);

        // Walls 4 m away, each a flattened cube covering its half of the View and more; trees 30 to 80 m behind them.
        var wall = new InstanceRecord(new float3(-6, 0, 0), doubleQuat.Identity, 12, cube.Row, new float3(0.5f, 0.5f, 0.5f));
        var leaves = new InstanceRecord(new float3(6, 0, 0), doubleQuat.Identity, 12, cube.Row, new float3(0.2f, 0.6f, 0.2f), foliage: true);
        var walls = renderer.AddInstances(new UniversePosition(frame, new double3(0, 0, -10)), [wall, leaves]);
        // One tree per cell of a grid on screen, 0.1 apart in clip space, at random depths: far enough apart that none
        // hides another, each spanning at most 0.06.
        var size = renderer.MainSwapchain.Extent;
        var cull = new CullView(new CameraView(camera, size.X / (double)size.Y));
        var random = new Random(5);
        var trees = new List<InstanceRecord>();
        var clips = new List<(float X, float Y)>();
        for (var cx = -0.85f; cx < 0.9f; cx += 0.1f)
        {
            for (var cy = -0.85f; cy < 0.9f; cy += 0.1f)
            {
                var depth = (float)(30 + (random.NextDouble() * 50));
                var position = new float3(cx * depth / cull.Projection.X, -cy * depth / cull.Projection.Y, -depth);
                trees.Add(new InstanceRecord(position, doubleQuat.Identity, 1, cube.Row, new float3(0.3f, 0.4f, 0.2f)));
                clips.Add((cx, cy));
            }
        }

        var forest = renderer.AddInstances(new UniversePosition(frame, default), [.. trees]);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return walls.Uploaded && forest.Uploaded;
            },
            "the groups' upload");

        // The visible list then names pool slots, not placements.
        renderer.ViewPass!.PlacementLimit = 0;
        for (var f = 0; f < 4; f++)
        {
            host.Client.RunFrame();
        }

        var views = renderer.ViewPass!;
        using var readback = new CullReadback(renderer.Gpu, views.CullWork(0, 0).Bytes, views);
        renderer.Graph.AddPass("cull readback", RenderPhase.Capture, CullReadback.Record, readback).KeepAlive();
        host.Client.RunFrame();
        renderer.Gpu.WaitIdle();
        var bytes = readback.Read();
        var work = views.CullWork(0, 0);
        var commands = MemoryMarshal.Cast<byte, DrawCommand>(bytes.AsSpan(0, (views.CommandCount + 1) * sizeof(DrawCommand))).ToArray();
        var faded = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan((int)work.Faded, views.CommandCount * sizeof(uint))).ToArray();
        var visible = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan((int)work.Visible));
        var drawn = new HashSet<long>();
        foreach (var at in Entries(commands, faded, views.FirstCommand(cube.Row)))
        {
            drawn.Add(visible[(int)at * 2]);
        }

        // Trees in the middle column straddle both walls and are not counted.
        var (left, right, total) = (0, 0, 0);
        for (var i = 0; i < trees.Count; i++)
        {
            if (Math.Abs(clips[i].X) < 0.1f)
            {
                continue;
            }

            total++;
            var shown = drawn.Contains(forest.Start + i);
            left += clips[i].X < 0 && shown ? 1 : 0;
            right += clips[i].X > 0 && !shown ? 1 : 0;
        }

        Assert.True(drawn.Contains(walls.Start) && drawn.Contains(walls.Start + 1), "A wall is not drawn.");
        Assert.True(left == 0, $"{left} trees behind the solid wall are drawn.");
        Assert.True(right == 0, $"{right} trees behind the foliage wall are not drawn.");
        Assert.True(total > 100, $"Only {total} trees sit wholly behind a wall: the scene tests too little.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // Slice 20's GPU bar: two camera poses less than a texel of the nearest cascade apart, 6,400 km from the frame's
    // origin, draw the same nearest map bit for bit, as long as its snapped cell stays put.
    [Fact]
    public void Two_camera_poses_less_than_a_texel_apart_draw_the_same_shadow_map_6400_km_from_the_frame_origin()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ViewTests) + " shadows", folder, new int2(128, 72));
        var renderer = host.Game.Rendering;
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var origin = Away * 6.4e6;
        var zone = frames.Add(FrameKind.Zone, system, FramePlacement.At(origin));
        renderer.Frames = frames;
        renderer.Light = new DirectionalLight(zone, new double3(0.5, 1, 0.3), new float3(1, 1, 1), 0.2f);
        var camera = new Camera { Orientation = Rotation.About(double3.UnitX, -0.25), Position = new UniversePosition(system, origin + new double3(0, 2.5, 9)) };
        renderer.AddView(camera);
        AddTestScene(renderer, zone);
        for (var f = 0; f < 4; f++)
        {
            host.Client.RunFrame();
        }

        var views = renderer.ViewPass!;
        using var readback = new ShadowReadback(renderer.Gpu, views.ShadowMaps);
        renderer.Graph.AddPass("shadow readback", RenderPhase.Capture, ShadowReadback.Record, readback).KeepAlive();
        host.Client.RunFrame();
        renderer.Gpu.WaitIdle();
        var before = readback.Read();

        // Along the cascade's x axis to the far side of its cell's centre: 0.4 to 0.9 texels, the cell kept.
        var cascade = views.Sun[0];
        var extent = renderer.MainSwapchain.Extent;
        var view = new CameraView(camera, extent.X / (double)extent.Y);
        var tanY = Math.Tan(camera.VerticalFieldOfView / 2);
        Span<double> ends = stackalloc double[views.Sun.Settings.Cascades + 1];
        SunShadows.Splits(ShadowSettings.Near, views.Sun.Settings.Far, ShadowSettings.Lambda, ends);
        var (axial, _) = SunShadows.SliceSphere(tanY * extent.X / extent.Y, tanY, ends[0], ends[1]);
        var centre = view.Origin - (view.AxisZ * axial) - cascade.Anchor;
        var along = cascade.AxisX;
        var offset = ((centre.X * along.X) + (centre.Y * along.Y) + (centre.Z * along.Z)) / cascade.Texel - cascade.CellX;
        var step = along * (((offset > 0 ? -0.4 : 0.4) - offset) * cascade.Texel);
        camera.Position = new UniversePosition(system, camera.Position.Offset + step);
        host.Client.RunFrame();
        renderer.Gpu.WaitIdle();
        var after = readback.Read();

        Assert.Equal((cascade.CellX, cascade.CellY, cascade.CellZ), (views.Sun[0].CellX, views.Sun[0].CellY, views.Sun[0].CellZ));
        Assert.Contains(before, depth => depth > 0);
        Assert.True(before.AsSpan().SequenceEqual(after), "The nearest cascade's map changed under a sub-texel step.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // N9b's contact shadows on the GPU match their CPU mirror (ContactShadows.March, which ContactShadowsTests hold to
    // their bars) run on the same Frame's pre-pass depth and normals: the test scene under a low sun, first over the
    // whole target without TAA (the noise's phase 0), then in an inset View under TAA held at jitter phase 3, where the
    // march rebuilds points less the jitter and places samples with it, over the View's own pixels. Rounding may move a
    // ray's sample across a pixel edge, so a few pixels may differ; the cubes' feet must be shaded. The Frames allocate
    // nothing.
    [Fact]
    public void Contact_shadows_match_their_CPU_mirror_on_the_pre_pass_depth_with_and_without_TAA()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ViewTests) + " contact shadows", folder, new int2(160, 90));
        var renderer = host.Game.Rendering;
        var root = new ReferenceFrames().Root;
        var sun = Normalize(new double3(-0.8, 0.28, -0.5));
        renderer.Light = new DirectionalLight(default, sun, new float3(1, 1, 1), 0.2f);
        var camera = new Camera { Orientation = Rotation.About(double3.UnitX, -0.25), Position = new UniversePosition(root, new double3(0, 2.5, 9)) };
        var view = renderer.AddView(camera);
        AddTestScene(renderer, root);

        // A thin board a little before the red cube's face, which the sun grazes.
        var (vertices, indices) = Cube();
        var board = renderer.AddMesh(renderer.CreateMesh(vertices, indices, [new MeshDetailLevel(0, indices.Length, 0)], new Material { Thin = true }), new UniversePosition(root, new double3(-1.2, 0.6, 1.5)));
        board.Scale = 0.9;
        host.Client.RunFrame();
        var size = renderer.MainSwapchain.Extent;
        using var depth = new TargetReadback(renderer.Gpu, size, onArm: true);
        using var materials = new TargetReadback(renderer.Gpu, size, sizeof(ushort), VkImageAspectFlags.ColorBit, onArm: true);
        using var normals = new TargetReadback(renderer.Gpu, size, sizeof(uint), VkImageAspectFlags.ColorBit, onArm: true);
        using var contact = new ContactReadback(renderer.Gpu, renderer.ViewPass!.Contact, size);
        renderer.Graph.AddPass("depth readback", RenderPhase.Capture, TargetReadback.Record, depth)
            .Use(renderer.DepthTarget, ResourceAccess.TransferSource)
            .KeepAlive();
        renderer.Graph.AddPass("normal readback", RenderPhase.Capture, TargetReadback.Record, normals)
            .Use(renderer.GBuffer.Normals, ResourceAccess.TransferSource)
            .KeepAlive();
        renderer.Graph.AddPass("material readback", RenderPhase.Capture, TargetReadback.Record, materials)
            .Use(renderer.GBuffer.Materials, ResourceAccess.TransferSource)
            .KeepAlive();
        renderer.Graph.AddPass("contact readback", RenderPhase.Capture, ContactReadback.Record, contact).KeepAlive();
        foreach (var (area, phase) in ((ViewArea, int?)[])[(ViewArea.Full, null), (new ViewArea(0.2f, 0.25f, 0.7f, 0.7f), 3)])
        {
            view.Area = area;
            renderer.Settings = renderer.Settings with { TemporalAa = phase is not null };
            renderer.ViewPass.HeldJitter = phase;
            Allocations.AssertNone(host.Client.RunFrame, runs: 4);
            depth.Arm();
            normals.Arm();
            materials.Arm();
            contact.Arm();
            host.Client.RunFrame();
            renderer.Gpu.WaitIdle();

            // The View's own pixels, as an image of its own size, as the march sees them.
            var (offset, pixels) = area.Pixels(size);
            var z = Crop(depth.Read<float>(), size, offset, pixels);
            var packed = Crop(normals.Read<uint>(), size, offset, pixels);
            var bytes = Crop(materials.Read<ushort>(), size, offset, pixels).Select(static texel => (byte)(texel >> 8)).ToArray();
            var gpu = Crop(contact.Read(), size, offset, pixels);
            var cameraView = new CameraView(camera, pixels.X / (double)pixels.Y);
            var toLight = cameraView.Direction(FrameTransform.Identity, sun);
            var jitter = phase is { } p ? TemporalAa.NdcJitterOf(p, pixels) : default;
            var steps = renderer.ViewPass.ContactSteps;
            var (differ, shaded, softer) = (0, 0, 0);
            for (var y = 0; y < pixels.Y; y++)
            {
                for (var x = 0; x < pixels.X; x++)
                {
                    var i = (y * pixels.X) + x;
                    var normal = ThinGBuffer.DecodeNormal(new uint2(packed[i] & 0xFFFF, packed[i] >> 16));
                    var noise = ContactShadows.Noise(new int2(x, y) + offset, phase ?? 0);
                    var cpu = ContactShadows.March(z, pixels, new int2(x, y), normal, cameraView.Projection, jitter, toLight, steps, noise, bytes);
                    softer += cpu > ContactShadows.March(z, pixels, new int2(x, y), normal, cameraView.Projection, jitter, toLight, steps, noise) + 0.1f ? 1 : 0;
                    differ += Math.Abs(cpu - gpu[i]) > 0.01f ? 1 : 0;
                    shaded += gpu[i] < 0.75f ? 1 : 0;
                }
            }

            Assert.True(steps > 0, "Contact shadows did not draw at the default settings.");
            Assert.True(differ <= pixels.X * pixels.Y / 100, $"{area}: {differ} of {pixels.X * pixels.Y} pixels differ from the CPU mirror.");
            Assert.True(shaded >= 20, $"{area}: only {shaded} pixels are in contact shadow.");
            Assert.True(softer >= 10, $"{area}: the thin board softens only {softer} pixels.");
        }

        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // A game's first animal arrives in play. If the game said that it will, its pass and pipelines are there by then: the Frame keeps its
    // plan, and creating the mesh allocates for the mesh alone. Each pipeline takes two cut copies of the shader's module, several megabytes
    // together. If it didn't, nothing of it is there before. Either way its first Frame bends it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_first_mesh_with_bones_makes_no_pipeline_and_no_plan_in_a_game_that_asked_for_Posed_Meshes(bool asked)
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ViewTests) + " first posed mesh", folder, new int2(64, 64), posedMeshes: asked);
        var renderer = host.Game.Rendering;
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var zone = frames.Add(FrameKind.Zone, system, FramePlacement.At(default));
        renderer.Frames = frames;
        renderer.AddView(new Camera { Position = new UniversePosition(zone, new double3(0, 1, 5)) });
        host.Client.RunFrame();
        var plan = renderer.Plan;
        Assert.Equal(asked, plan.Passes.Any(static p => p.Pass.Name == "posing"));

        var tube = LimbMesh.Tube(bones: 3, length: 2, radius: 0.3f);
        var (vertices, indices, material) = (tube.Vertices, tube.Indices, new Material());
        var before = GC.GetAllocatedBytesForCurrentThread();
        var mesh = renderer.CreateMesh(vertices, indices, tube.Levels, material, tube.Bones);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var instance = renderer.AddMesh(mesh, new UniversePosition(zone, default));
        instance.SetPose(LimbMesh.Curl(tube, System.Numerics.Vector3.UnitZ, 0.2f));
        host.Client.RunFrame();

        Assert.True(renderer.ViewPass!.BentVertices > 0, "Its first Frame didn't bend it.");
        if (asked)
        {
            Assert.Same(plan, renderer.Plan);
            Assert.InRange(allocated, 0, 1 << 20);
        }

        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // The texels of a target inside an area, row by row.
    private static T[] Crop<T>(T[] texels, int2 size, int2 offset, int2 area)
    {
        var crop = new T[area.X * area.Y];
        for (var y = 0; y < area.Y; y++)
        {
            Array.Copy(texels, ((offset.Y + y) * size.X) + offset.X, crop, y * area.X, area.X);
        }

        return crop;
    }

    // N9a's cache: a cached cascade that a walk scrolled and a moving cube and a tube bending on the spot dirtied, redrawing
    // only its strips and their old and new bounds, holds the same map, texel for texel through its wrap, as the same cascade drawn whole at
    // the walk's end. The walk allocates nothing. The software renderer draws two 256² cascades here:
    // the second, cached at every Shadow Quality, and the nearest, where its casters stand still as at Low.
    [Theory]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public void A_cached_cascade_redrawn_by_its_dirty_rects_matches_the_same_cascade_drawn_whole(int layer, bool stillNear)
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ViewTests) + " shadow cache", folder, new int2(128, 72));
        var renderer = host.Game.Rendering;
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var origin = Away * 6.4e6;
        var zone = frames.Add(FrameKind.Zone, system, FramePlacement.At(origin));
        renderer.Frames = frames;
        renderer.Light = new DirectionalLight(zone, new double3(0.5, 1, 0.3), new float3(1, 1, 1), 0.2f);
        var camera = new Camera { Orientation = Rotation.About(double3.UnitX, -0.25), Position = new UniversePosition(system, origin + new double3(0, 2.5, 9)) };
        renderer.AddView(camera);
        AddTestScene(renderer, zone);
        var (vertices, indices) = Cube();
        var mover = renderer.AddMesh(renderer.CreateMesh(vertices, indices), new UniversePosition(zone, new double3(4, 1, -6)));
        mover.Scale = 1.5;

        // It stands still and only bends, so nothing but its pose says that its shadow moves.
        var tube = LimbMesh.Tube(bones: 5, length: 4, radius: 0.5f);
        var bending = renderer.AddMesh(renderer.CreateMesh(tube.Vertices, tube.Indices, tube.Levels, new Material(), tube.Bones), new UniversePosition(zone, new double3(-3, 0, -4)));
        var poses = Enumerable.Range(0, 8).Select(i => LimbMesh.Curl(tube, System.Numerics.Vector3.UnitZ, 0.35f * (float)Math.Sin(i * Math.PI / 4))).ToArray();

        // Now and then every bone lies far outside where the mesh is at rest, and after the walk it does.
        var far = LimbMesh.Curl(tube, System.Numerics.Vector3.UnitX, 0.9f).Select(static b => b with { Position = b.Position + new System.Numerics.Vector3(3, 1.5f, 5) }).ToArray();
        poses[5] = far;

        // Ground wider than the cached cascade's box, so its entering strips and its wrap's seam cross a caster.
        var slab = renderer.AddMesh(renderer.CreateMesh(vertices, indices), new UniversePosition(zone, new double3(0, -101, 0)));
        slab.Scale = 200;
        var views = renderer.ViewPass!;
        views.ShadowOverride = new ShadowSettings(2, 256, 60, 1, ShadowSettings.LastLevel, StillNear: stillNear);
        var cached = stillNear ? 2 : 1;
        for (var f = 0; f < 4; f++)
        {
            host.Client.RunFrame();
        }

        var size = views.Sun.Settings.Size;
        views.Sun.TakeFullRedraws();

        // Diagonally back and forth, about 1.7 texels of the cached cascade a Frame over up to 20, the cube circling:
        // scrolls both ways and rects, no reset, however many Frames the allocation check runs.
        var start = camera.Position.Offset;
        var step = new double3(0.7, 0, -0.5) * (views.Sun[layer].Texel * 2);
        var turn = 0;
        Allocations.AssertNone(
            () =>
            {
                turn++;
                camera.Position = new UniversePosition(system, start + (step * (10 - Math.Abs((turn % 40) - 20) + 10)));
                mover.Position = new UniversePosition(zone, new double3(4 + (3 * Math.Cos(turn * 0.3)), 1, -6 + (3 * Math.Sin(turn * 0.3))));
                bending.SetPose(poses[turn % poses.Length]);
                host.Client.RunFrame();
            },
            runs: 20);
        Assert.Equal(0, views.Sun.TakeFullRedraws());
        Assert.True(views.BentVertices > 0);
        Assert.True(views.Sun.IsSplit(layer), "What moved was not drawn over a Still Map.");

        // Read back once the walk is over, one Frame at a time, so no two copies are in flight together.
        using var readback = new ShadowReadback(renderer.Gpu, views.ShadowMaps, layer);
        renderer.Graph.AddPass("shadow readback", RenderPhase.Capture, ShadowReadback.Record, readback).KeepAlive();
        renderer.Gpu.WaitIdle();
        bending.SetPose(far);
        host.Client.RunFrame();
        renderer.Gpu.WaitIdle();
        var scrolled = readback.Read();
        var (ox, oy) = (views.Sun[layer].OffsetX(size), views.Sun[layer].OffsetY(size));
        var box = views.Sun[layer].Box(size);
        var scrolledCascade = views.Sun[layer];

        if (stillNear)
        {
            AssertARestingChainCostsNothing(host, views, bending, tube);
        }

        // Drawn whole with a rigid mesh in the bent one's place, so that a caster both draws would miss shows too.
        renderer.RemoveMesh(bending);
        renderer.AddMesh(renderer.CreateMesh(tube.Baked(far), tube.Indices, tube.Levels), new UniversePosition(zone, new double3(-3, 0, -4)));
        views.Sun.RedrawCached();
        for (var f = 0; f < cached; f++)
        {
            host.Client.RunFrame();
            renderer.Gpu.WaitIdle();
        }

        var whole = readback.Read();
        Assert.Equal(cached, views.Sun.TakeFullRedraws());
        Assert.Equal(box, views.Sun[layer].Box(size));
        var (wx, wy) = (views.Sun[layer].OffsetX(size), views.Sun[layer].OffsetY(size));

        Assert.True(ox != 0 || oy != 0, "The walk never scrolled the cached cascade.");
        Assert.Contains(whole, depth => depth > 0);

        // A whole redraw centres the cascade's depth again, so depths compare as heights along the light, in metres from
        // the anchor; a texel no caster covers holds 0 in both.
        var differ = 0;
        for (var j = 0; j < size; j++)
        {
            for (var i = 0; i < size; i++)
            {
                var a = scrolled[(((j + oy) % size) * size) + ((i + ox) % size)];
                var b = whole[(((j + wy) % size) * size) + ((i + wx) % size)];
                var same = a == 0 || b == 0 ? a == b : Math.Abs(Height(scrolledCascade, a) - Height(views.Sun[layer], b)) < 2e-3;
                differ += same ? 0 : 1;
            }
        }

        Assert.True(differ <= size * size / 1000, $"{differ} texels of the cached cascade differ from it drawn whole.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // The tube as a chain that hangs (SwingingChains). While the air moves it, it is bent every Frame and its shadow drawn anew. Once it has come
    // to rest in still air every Frame gives the same pose, to the bit: nothing is bent, and its shadow counts as one that stands still.
    private static void AssertARestingChainCostsNothing(TestHost host, ViewPass views, MeshInstance hanging, LimbMesh tube)
    {
        var joints = tube.Bones.Joints;
        var skeleton = new Skeleton([.. joints.Select(static (joint, i) => new Bone(i - 1, joint))], []);
        ImmutableArray<string> names = [.. joints.Select(static (_, i) => $"bone{i}")];
        var plan = new ChainPlan { Chains = [new Chain(names.RemoveAt(0))], Joint = new ChainJoint { Air = 1, Drag = 3 } };
        var chains = new SwingingChains(skeleton, new BoneNames(names), plan);
        var pose = new Pose(skeleton);
        for (var f = 0; f < 4; f++)
        {
            Swing(8 + f);
            Draw();
            Assert.True(views.BentVertices > 0, "The wind moved it, and it wasn't bent.");
        }

        Assert.True(hanging.CastMoves);
        for (var f = 0; f < 3_000 && !chains.IsAtRest; f++)
        {
            Swing(0);
        }

        Assert.True(chains.IsAtRest, "It never came to rest.");
        Draw();
        var still = pose.Bones.ToArray();
        for (var f = 0; f <= SunShadows.RestFrames; f++)
        {
            Swing(0);
            Assert.Equal(still, pose.Bones.ToArray());
            Draw();
            Assert.Equal(0, views.BentVertices);
        }

        Assert.False(hanging.CastMoves, "At rest its shadow is still drawn anew.");

        // One Frame at a time: each is read back into one buffer.
        void Draw()
        {
            host.Client.RunFrame();
            host.Game.Rendering.Gpu.WaitIdle();
        }

        // The tube stands on its foot, so this one falls upwards.
        void Swing(double wind)
        {
            chains.Apply(pose, new double3(0, 9.81, 0), new double3(wind, 0, 0), 1.0 / 60);
            hanging.SetPose(pose.Bones);
        }
    }

    // What moves is drawn over Still Maps, and the shadow maps come out the same as when all of a cascade's casters are drawn
    // wherever something moved: with the camera at rest to the bit; and while it walks, turns fast and leaps, but for rounding. The
    // sun turns by a little and by a lot meanwhile, and what stands still beside the movers is put elsewhere, comes, goes and
    // gives up its place in the list. The same without the memory for them, which is said once. They are there from the first
    // motion on, stay while a lone thing stops and goes on, and are gone some time after the last. A lamp's shadows follow what
    // moves all the same. As on Low, every cascade cached, and as on High. While nothing has moved there are none, and what is
    // drawn is the same.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Shadows_of_what_moves_are_the_same_with_Still_Maps_and_without(bool stillNear)
    {
        // The camera walks from the 40th on.
        const int Frames = 64;
        const int Walks = 40;
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ViewTests) + " still maps", folder, new int2(64, 36));
        var renderer = host.Game.Rendering;
        var frame = new ReferenceFrames().Root;
        var camera = new Camera();
        renderer.AddView(camera);
        AddTestScene(renderer, frame);
        var (vertices, indices) = Cube();
        var cube = renderer.CreateMesh(vertices, indices);
        var tree = renderer.AddMesh(cube, default);
        var tube = LimbMesh.Tube(bones: 5, length: 4, radius: 0.5f);
        var tubeMesh = renderer.CreateMesh(tube.Vertices, tube.Indices, tube.Levels, new Material(), tube.Bones);
        var (leaves, mover, lone, bending) = AddMovers();
        var slab = renderer.AddMesh(cube, At(0, -101, 0));
        slab.Scale = 200;
        var lamp = renderer.AddLight(At(1, 3, -5));
        (lamp.Candela, lamp.Reach) = (2_000, 12);
        var views = renderer.ViewPass!;
        var settings = new ShadowSettings(3, 128, 60, 1, ShadowSettings.LastLevel, StillNear: stillNear, ScrollStep: stillNear ? 4 : 1);
        views.ShadowOverride = settings;
        views.LocalShadowOverride = new LocalShadowSettings(1, 64, 1, OnlyStanding: false, Faces: 6, CasterLevels: false, FadeSeconds: 0);
        var bushes = default(InstanceGroup);
        Pose(0);
        Run();

        // Past things that stand still it draws what it did without, and makes no Still Map.
        views.ShadowOverride = settings with { Size = 16 };
        _ = Round(splits: false);
        var round = Round(splits: false);
        Assert.True(round.Sum(static drawn => drawn.Triangles) > 0);
        Assert.Equal(round, Round(splits: true));
        Assert.Equal((0, 0L), (views.StillMaps.Made, views.StillMaps.Bytes));
        views.ShadowOverride = settings;
        Pose(0);
        Run();
        var readbacks = new ShadowReadback[3];
        for (var layer = 0; layer < readbacks.Length; layer++)
        {
            readbacks[layer] = new ShadowReadback(renderer.Gpu, views.ShadowMaps, layer);
            renderer.Graph.AddPass($"shadow readback {layer}", RenderPhase.Capture, ShadowReadback.Record, readbacks[layer]).KeepAlive();
        }

        views.SplitsShadows = false;
        var without = Walk(Frames);
        views.SplitsShadows = true;
        views.StillMaps.Refuse = true;
        var refused = Walk(12);
        Assert.Equal((0, 0, 0), (without.Split, refused.Split, views.StillMaps.Made));
        Assert.Single(_log.Entries, static e => e.Level == LogLevel.Warning && e.Message.Contains("Still Maps", StringComparison.Ordinal));

        // There is memory again, for which it asks after a while.
        views.StillMaps.Refuse = false;
        host.Time.Advance(TimeSpan.FromSeconds(StillMaps.KeepSeconds + 1));
        var with = Walk(Frames);
        Assert.True(with.Split > Frames - 12, $"The far cascade was split in {with.Split} of {Frames} Frames.");
        Assert.True(views.StillMaps.Bytes >= (stillNear ? 3 : 2) * 128 * 128 * sizeof(float));
        Check("without the memory for Still Maps", refused.Maps);
        Check("with Still Maps", with.Maps);

        Assert.True(with.LampSides.Sum() >= Frames, "The lamp's shadows didn't follow the movers.");
        Assert.Equal(without.LampSides, with.LampSides);

        if (stillNear)
        {
            ComeAndGo();
        }

        foreach (var readback in readbacks)
        {
            readback.Dispose();
        }

        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);

        void ComeAndGo()
        {
            // All of it stops, and one goes on before the Still Maps' time is over.
            Rest();
            Go();
            Assert.Equal((true, 1), (views.Sun.IsSplit(2), views.StillMaps.Made));

            Rest();
            host.Time.Advance(TimeSpan.FromSeconds(StillMaps.KeepSeconds + 1));
            Run();
            Assert.Equal(0, views.StillMaps.Bytes);

            // A single change is no motion.
            lone.Position = At(1, 0.5, 4);
            for (var f = 0; f < 5; f++)
            {
                Run();
            }

            Assert.False(views.StillMaps.Exists);
            Go();
            Assert.Equal((true, 2), (views.Sun.IsSplit(2), views.StillMaps.Made));
        }

        // The cascades' draws in every Frame of a round the camera makes while all else stands still. It is back where it began when
        // the rolling refresh is too, over two cached cascades of 16 rows or three, so every round draws the same.
        List<DrawStats> Round(bool splits)
        {
            views.SplitsShadows = splits;
            var draws = new List<DrawStats>();
            for (var f = 0; f < 96; f++)
            {
                camera.Position = At(6 * Math.Sin(f * Math.Tau / 96), 2.5, 9);
                Run();
                draws.Add(views.LastShadowDraws);
            }

            return draws;
        }

        // Every cascade's map after every Frame, how many sides of the lamp's drew in it, and in how many the far cascade was
        // split. It starts at rest, with cascades as new.
        (List<(float[] Depth, double Scale)> Maps, List<int> LampSides, int Split) Walk(int frames)
        {
            // In the list anew, what goes away before what moves.
            foreach (var instance in (MeshInstance[])[leaves, mover, lone, bending])
            {
                Assert.True(renderer.RemoveMesh(instance));
            }

            (leaves, mover, lone, bending) = AddMovers();
            Pose(0);
            views.ShadowOverride = settings with { Far = 61 };
            Run();
            views.ShadowOverride = settings;
            for (var f = 0; f < 4; f++)
            {
                Run();
            }

            var (maps, sides, split) = (new List<(float[] Depth, double Scale)>(), new List<int>(), 0);
            var recorded = views.LocalShadows.FacesRecorded;
            for (var f = 0; f < frames; f++)
            {
                Pose(f);
                switch (f)
                {
                    case 10:
                        bushes = renderer.AddInstances(At(3, 0.6, -6), [Bush(0, 1.2f), Bush(2, 0.8f)]);
                        break;
                    case 14:
                        // Before the movers in the list, which move up.
                        Assert.True(renderer.RemoveMesh(leaves));
                        break;
                    case 45:
                        leaves = renderer.AddMesh(cube, At(6, 1, -2));
                        break;
                    case 52:
                        Assert.True(renderer.RemoveInstances(bushes!));
                        break;
                }

                Run();
                maps.AddRange(readbacks.Select((readback, layer) => (readback.Read(), views.Sun[layer].DepthScale(settings.Size))));
                sides.Add((int)(views.LocalShadows.FacesRecorded - recorded));
                recorded = views.LocalShadows.FacesRecorded;
                split += views.Sun.IsSplit(2) ? 1 : 0;
            }

            if (frames is > 10 and <= 52)
            {
                Assert.True(renderer.RemoveInstances(bushes!));
            }

            return (maps, sides, split);
        }

        (MeshInstance Leaves, MeshInstance Mover, MeshInstance Lone, MeshInstance Bending) AddMovers() =>
            (renderer.AddMesh(cube, At(6, 1, -2)), renderer.AddMesh(cube, default), renderer.AddMesh(cube, default), renderer.AddMesh(tubeMesh, At(-3, 0, -4)));

        // Where everything is in a Frame of the walk. 44 on: a fast turn; 50: a leap of most of a cascade's side.
        void Pose(int f)
        {
            var walked = Math.Max(0, f - Walks);
            camera.Orientation = Rotation.About(double3.UnitY, f is >= 44 and < 48 ? (f - 43) * 0.6 : 0);
            camera.Position = At((walked * 0.07) + (f == 50 ? 15 : 0), 2.5, 9 - (walked * 0.05));
            var turn = f < 20 ? 0 : f < 54 ? 0.0012 : 0.03;
            renderer.Light = new DirectionalLight(frame, new double3(0.5 + turn, 1, 0.3), new float3(1, 1, 1), 0.2f);
            tree.Position = f < 8 ? At(-5, 1.5, -7) : At(2, 1.5, -5);
            bending.SetPose(LimbMesh.Curl(tube, System.Numerics.Vector3.UnitZ, 0.35f * (float)Math.Sin(f * 0.7)));

            // One comes to rest in the 4th, stands still from the 35th on, is passed closely by the other in the 37th, and goes on.
            lone.Position = At(5 - (0.1 * Math.Max(0, 4 - f)) + (0.1 * Math.Max(0, f - 48)), 0.5, -2.6);
            var angle = (f - 37) * 0.3;
            mover.Position = At(4 - (3 * Math.Sin(angle)), 1, -6 + (3 * Math.Cos(angle)));
        }

        void Rest()
        {
            for (var f = 0; f < SunShadows.RestFrames + 2; f++)
            {
                Run();
            }

            Assert.False(views.Sun.IsSplit(2));
        }

        void Go()
        {
            for (var f = 0; f < 8; f++)
            {
                lone.Position = At(1 + (f * 0.1), 0.5, 3);
                Run();
            }
        }

        // One Frame at a time, so that no two copies of the maps are in flight together.
        void Run()
        {
            host.Client.RunFrame();
            renderer.Gpu.WaitIdle();
        }

        InstanceRecord Bush(float x, float scale) => new(new float3(x, 0, 0), doubleQuat.Identity, scale, cube.Row, new float3(1, 1, 1));

        UniversePosition At(double x, double y, double z) => new(frame, new double3(x, y, z));

        // At rest not a bit differs. While the camera walks, a texel that is kept was drawn from where the cascade stood then: a
        // corner may round to the next of the GPU's 256 steps a texel, which moves a slope by a millimetre or so. A shadow that is
        // missing or stale is off by far more.
        void Check(string how, List<(float[] Depth, double Scale)> maps)
        {
            var (most, bits) = (0.0, 0L);
            for (var i = 0; i < maps.Count; i++)
            {
                var ((a, scale), (b, _)) = (without.Maps[i], maps[i]);
                var (off, count) = (0.0, 0);
                for (var t = 0; t < a.Length; t++)
                {
                    count += BitConverter.SingleToInt32Bits(a[t]) == BitConverter.SingleToInt32Bits(b[t]) ? 0 : 1;
                    off = Math.Max(off, Math.Abs(a[t] - b[t]) / scale);
                }

                Assert.True(off < 2e-3, $"Cascade {i % 3} is up to {off:F3} m off in Frame {i / 3} {how}.");
                Assert.True(i / 3 >= Walks || count == 0, $"{count} texels of cascade {i % 3} differ in Frame {i / 3} {how}.");
                (most, bits) = (Math.Max(most, off), bits + count);
            }

            TestContext.Current.TestOutputHelper?.WriteLine($"near {stillNear}, {how}: {bits} texels of {maps.Count} maps differ, by up to {most * 100:F3} cm");
        }
    }

    // A cascade's stored depth as a height along the light, metres from the anchor.
    private static double Height(in ShadowCascade cascade, float depth) =>
        ((depth - cascade.DepthOffset(256)) / cascade.DepthScale(256)) + (cascade.CellZ * cascade.Texel);

    // A command's entries in the visible list: those that do not fade from its run's front, those that do from the back,
    // which ends where the next command's run (or the end marker) starts.
    private static IEnumerable<uint> Entries(ReadOnlySpan<DrawCommand> commands, ReadOnlySpan<uint> faded, int command)
    {
        var (first, count, end, back) = (commands[command].FirstInstance, commands[command].InstanceCount, commands[command + 1].FirstInstance, faded[command]);
        return Enumerable.Range(0, (int)count).Select(k => first + (uint)k).Concat(Enumerable.Range(0, (int)back).Select(k => end - back + (uint)k));
    }

    private readonly record struct Expected(int Level, byte Fade, uint Group, bool Boundary, float3 Centre, float Radius);

    private static readonly MeshVertex[] QuadVertices =
    [
        new(new float3(-3, -0.5f, 0), float3.UnitZ),
        new(new float3(3, -0.5f, 0), float3.UnitZ),
        new(new float3(3, 0.5f, 0), float3.UnitZ),
        new(new float3(-3, 0.5f, 0), float3.UnitZ),
    ];

    private static readonly uint[] QuadIndices = [0, 1, 2, 0, 2, 3];

    // A unit cube, 24 vertices so each face has its own normal, wound counter-clockwise seen from outside.
    internal static (MeshVertex[] Vertices, uint[] Indices) Cube()
    {
        var vertices = new List<MeshVertex>();
        var indices = new List<uint>();
        float3[] normals = [float3.UnitX, -float3.UnitX, float3.UnitY, -float3.UnitY, float3.UnitZ, -float3.UnitZ];
        foreach (var n in normals)
        {
            // Two axes across the face, with u × v = n, so (−u−v, u−v, u+v, −u+v) runs counter-clockwise about n.
            var u = MathF.Abs(n.Y) > 0.5f ? new float3(n.Y, 0, 0) : new float3(-n.Z, 0, n.X);
            var v = new float3((n.Y * u.Z) - (n.Z * u.Y), (n.Z * u.X) - (n.X * u.Z), (n.X * u.Y) - (n.Y * u.X));
            var first = (uint)vertices.Count;
            foreach (var (a, b) in ((float, float)[])[(-1, -1), (1, -1), (1, 1), (-1, 1)])
            {
                vertices.Add(new MeshVertex((n + (u * a) + (v * b)) * 0.5f, n));
            }

            indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
        }

        return ([.. vertices], [.. indices]);
    }

    internal static void AddTestScene(Renderer renderer, FrameId zone)
    {
        var (vertices, indices) = Cube();
        var cube = renderer.CreateMesh(vertices, indices);
        var ground = renderer.AddMesh(cube, new UniversePosition(zone, new double3(0, -10, 0)));
        ground.Scale = 20;
        ground.Albedo = new float3(0.35f, 0.45f, 0.3f);
        var red = renderer.AddMesh(cube, new UniversePosition(zone, new double3(-2.5, 0.75, 0)));
        red.Scale = 1.5;
        red.Albedo = new float3(0.8f, 0.15f, 0.1f);
        var blue = renderer.AddMesh(cube, new UniversePosition(zone, new double3(1.5, 1, -3)));
        blue.Scale = 2;
        blue.Rotation = Rotation.About(double3.UnitY, Math.PI / 5);
        blue.Albedo = new float3(0.15f, 0.3f, 0.85f);

        // Nearer than the near plane of the front camera, so it is clipped, not drawn.
        var clipped = renderer.AddMesh(cube, new UniversePosition(zone, new double3(0, 2.5, 8.95)));
        clipped.Scale = 0.05;
        var small = renderer.AddMesh(cube, new UniversePosition(zone, new double3(1, 0.25, 2)));
        small.Scale = 0.5;
        small.Rotation = Rotation.About(Normalize(new double3(1, 1, 0)), 0.7);
        small.Albedo = new float3(0.9f, 0.8f, 0.2f);
    }

    private static double3 Normalize(double3 v) => v * (1 / Math.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z)));

    private readonly RecordingLoggerProvider _log = new();

    // Every validation error the run logged, for the failure message.
    private string ValidationErrors => string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message));

    public void Dispose() => _log.Dispose();

    private TestHost Start(string title, TemporaryFolder folder, int2 size, bool posedMeshes = false) => TestHost.Start(builder => builder
        .ConfigureLogging(logging => logging.AddProvider(_log))
        .UseClient()
        .UsePlatform()
        .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() })
        .UseRendering(new RenderingOptions
        {
            NoBrutalSplash = "Engine test, not distributed",
            MainWindow = new WindowOptions { Title = title, Size = size },
            Validation = true,
            PosedMeshes = posedMeshes,
        }));

    // Copies the first View's part of the frame slot's cull work into a host-visible buffer each Frame.
    private sealed class CullReadback : IDisposable
    {
        private readonly GpuDevice _gpu;
        private readonly long _bytes;
        private readonly VkBuffer _buffer;
        private readonly VmaAllocation _memory;
        private readonly byte* _mapped;
        private readonly ViewPass _views;
        private readonly int _view;

        // view: a View, or past them the k-th cascade drawn.
        public CullReadback(GpuDevice gpu, long bytes, ViewPass views, int view = 0)
        {
            _view = view;
            _gpu = gpu;
            _bytes = bytes;
            _views = views;
            var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)bytes, Usage = VkBufferUsageFlags.TransferDstBit, SharingMode = VkSharingMode.Exclusive };
            var allocation = new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit,
            };
            GpuDevice.Check(gpu.Allocator.CreateBuffer(info, allocation, out _buffer, out _memory, out var allocated), "vmaCreateBuffer");
            _mapped = (byte*)allocated.PMappedData;
        }

        public static void Record(in PassContext pass)
        {
            var readback = (CullReadback)pass.State!;
            var work = readback._views.CullWork(pass.Slot, readback._view);
            ref var table = ref pass.Device!.PInvoke;
            var before = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit, SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
                DstStageMask = VkPipelineStageFlags2.CopyBit, DstAccessMask = VkAccessFlags2.TransferReadBit,
            };
            var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &before };
            table.vkCmdPipelineBarrier2.Invoke(pass.Commands, &dependency);
            var region = new VkBufferCopy { SrcOffset = (Brutal.ByteSize64)work.Start, Size = (Brutal.ByteSize64)Math.Min(work.Bytes, readback._bytes) };
            table.vkCmdCopyBuffer.Invoke(pass.Commands, work.Buffer, readback._buffer, 1, &region);
            var after = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.CopyBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
                DstStageMask = VkPipelineStageFlags2.HostBit, DstAccessMask = VkAccessFlags2.HostReadBit,
            };
            dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &after };
            table.vkCmdPipelineBarrier2.Invoke(pass.Commands, &dependency);
        }

        public byte[] Read()
        {
            GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_memory, (Brutal.ByteSize)0, (Brutal.ByteSize)_bytes), "vmaInvalidateAllocation");
            return new ReadOnlySpan<byte>(_mapped, (int)_bytes).ToArray();
        }

        public void Dispose() => _gpu.Allocator.DestroyBuffer(_buffer, _memory);
    }

    // Copies one cascade's shadow map, the nearest by default, into a host-visible buffer each Frame, after the Views
    // pass sampled it.
    internal sealed class ShadowReadback : IDisposable
    {
        private readonly GpuDevice _gpu;
        private readonly ShadowMaps _maps;
        private readonly int _size;
        private readonly int _layer;
        private readonly VkBuffer _buffer;
        private readonly VmaAllocation _memory;
        private readonly float* _mapped;

        public ShadowReadback(GpuDevice gpu, ShadowMaps maps, int layer = 0)
        {
            _gpu = gpu;
            _maps = maps;
            _layer = layer;
            _size = maps.Size;
            var bytes = _size * _size * sizeof(float);
            var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)bytes, Usage = VkBufferUsageFlags.TransferDstBit, SharingMode = VkSharingMode.Exclusive };
            var allocation = new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit,
            };
            GpuDevice.Check(gpu.Allocator.CreateBuffer(info, allocation, out _buffer, out _memory, out var allocated), "vmaCreateBuffer");
            _mapped = (float*)allocated.PMappedData;
        }

        public static void Record(in PassContext pass)
        {
            var readback = (ShadowReadback)pass.State!;
            ref var table = ref pass.Device!.PInvoke;
            var image = readback._maps.Image;
            var range = new VkImageSubresourceRange { AspectMask = VkImageAspectFlags.DepthBit, LevelCount = 1, BaseArrayLayer = readback._layer, LayerCount = 1 };
            var toCopy = new VkImageMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.FragmentShaderBit,
                DstStageMask = VkPipelineStageFlags2.CopyBit,
                DstAccessMask = VkAccessFlags2.TransferReadBit,
                OldLayout = VkImageLayout.ShaderReadOnlyOptimal,
                NewLayout = VkImageLayout.TransferSrcOptimal,
                SrcQueueFamilyIndex = -1,
                DstQueueFamilyIndex = -1,
                Image = image,
                SubresourceRange = range,
            };
            var dependency = new VkDependencyInfo { ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &toCopy };
            table.vkCmdPipelineBarrier2.Invoke(pass.Commands, &dependency);
            var region = new VkBufferImageCopy
            {
                ImageSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.DepthBit, BaseArrayLayer = readback._layer, LayerCount = 1 },
                ImageExtent = new VkExtent3D(readback._size, readback._size, 1),
            };
            table.vkCmdCopyImageToBuffer.Invoke(pass.Commands, image, VkImageLayout.TransferSrcOptimal, readback._buffer, 1, &region);
            var back = toCopy with
            {
                SrcStageMask = VkPipelineStageFlags2.CopyBit,
                SrcAccessMask = VkAccessFlags2.None,
                DstStageMask = VkPipelineStageFlags2.FragmentShaderBit,
                DstAccessMask = VkAccessFlags2.None,
                OldLayout = VkImageLayout.TransferSrcOptimal,
                NewLayout = VkImageLayout.ShaderReadOnlyOptimal,
            };
            var host = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.CopyBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
                DstStageMask = VkPipelineStageFlags2.HostBit, DstAccessMask = VkAccessFlags2.HostReadBit,
            };
            dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &host, ImageMemoryBarrierCount = 1, ImageMemoryBarriers = &back };
            table.vkCmdPipelineBarrier2.Invoke(pass.Commands, &dependency);
        }

        public float[] Read()
        {
            var count = _size * _size;
            GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_memory, (Brutal.ByteSize)0, (Brutal.ByteSize)(count * sizeof(float))), "vmaInvalidateAllocation");
            return new ReadOnlySpan<float>(_mapped, count).ToArray();
        }

        public void Dispose() => _gpu.Allocator.DestroyBuffer(_buffer, _memory);
    }

    // Copies the contact shadows' image into a host-visible buffer once armed, after the Views pass's shading read it.
    private sealed class ContactReadback : IDisposable
    {
        private readonly GpuDevice _gpu;
        private readonly ContactShadows _contact;
        private readonly int2 _size;
        private readonly VkBuffer _buffer;
        private readonly VmaAllocation _memory;
        private readonly float* _mapped;
        private bool _armed;

        public ContactReadback(GpuDevice gpu, ContactShadows contact, int2 size)
        {
            (_gpu, _contact, _size) = (gpu, contact, size);
            var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)(size.X * size.Y * sizeof(float)), Usage = VkBufferUsageFlags.TransferDstBit, SharingMode = VkSharingMode.Exclusive };
            var allocation = new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit,
            };
            GpuDevice.Check(gpu.Allocator.CreateBuffer(info, allocation, out _buffer, out _memory, out var allocated), "vmaCreateBuffer");
            _mapped = (float*)allocated.PMappedData;
        }

        public static void Record(in PassContext pass)
        {
            var readback = (ContactReadback)pass.State!;
            if (!readback._armed)
            {
                return;
            }

            readback._armed = false;
            ref var table = ref pass.Device!.PInvoke;
            var before = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit | VkPipelineStageFlags2.FragmentShaderBit,
                SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
                DstStageMask = VkPipelineStageFlags2.CopyBit,
                DstAccessMask = VkAccessFlags2.TransferReadBit,
            };
            var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &before };
            table.vkCmdPipelineBarrier2.Invoke(pass.Commands, &dependency);
            var region = new VkBufferImageCopy
            {
                ImageSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, LayerCount = 1 },
                ImageExtent = new VkExtent3D(readback._size.X, readback._size.Y, 1),
            };
            table.vkCmdCopyImageToBuffer.Invoke(pass.Commands, readback._contact.Image, VkImageLayout.General, readback._buffer, 1, &region);
            var after = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.CopyBit,
                SrcAccessMask = VkAccessFlags2.TransferWriteBit,
                DstStageMask = VkPipelineStageFlags2.HostBit | VkPipelineStageFlags2.ComputeShaderBit,
                DstAccessMask = VkAccessFlags2.HostReadBit,
            };
            dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &after };
            table.vkCmdPipelineBarrier2.Invoke(pass.Commands, &dependency);
        }

        public void Arm() => _armed = true;

        public float[] Read()
        {
            var count = _size.X * _size.Y;
            GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_memory, (Brutal.ByteSize)0, (Brutal.ByteSize)(count * sizeof(float))), "vmaInvalidateAllocation");
            return new ReadOnlySpan<float>(_mapped, count).ToArray();
        }

        public void Dispose() => _gpu.Allocator.DestroyBuffer(_buffer, _memory);
    }

    // Copies the whole of a target, the depth target's depth or a colour target, into a host-visible buffer each Frame,
    // or once armed only the next Frame, so Frames in flight never write the buffer together; made visible to the host
    // after the copy.
    internal sealed class TargetReadback : IDisposable
    {
        private readonly GpuDevice _gpu;
        private readonly int2 _size;
        private readonly int _texelBytes;
        private readonly VkImageAspectFlags _aspect;
        private readonly VkBuffer _buffer;
        private readonly VmaAllocation _memory;
        private readonly byte* _mapped;
        // Null: copies every Frame; otherwise whether the next Frame copies.
        private bool? _armed;

        public TargetReadback(GpuDevice gpu, int2 size, int texelBytes = sizeof(float), VkImageAspectFlags aspect = VkImageAspectFlags.DepthBit, bool onArm = false)
        {
            _armed = onArm ? false : null;
            _gpu = gpu;
            _size = size;
            _texelBytes = texelBytes;
            _aspect = aspect;
            var bytes = size.X * size.Y * texelBytes;
            var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)bytes, Usage = VkBufferUsageFlags.TransferDstBit, SharingMode = VkSharingMode.Exclusive };
            var allocation = new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit,
            };
            GpuDevice.Check(gpu.Allocator.CreateBuffer(info, allocation, out _buffer, out _memory, out var allocated), "vmaCreateBuffer");
            _mapped = (byte*)allocated.PMappedData;
        }

        public static void Record(in PassContext pass)
        {
            var readback = (TargetReadback)pass.State!;
            if (readback._armed == false)
            {
                return;
            }

            readback._armed = readback._armed is null ? null : false;
            var target = pass.Pass.Uses[0].Resource;
            ref var table = ref pass.Device!.PInvoke;
            var region = new VkBufferImageCopy
            {
                ImageSubresource = new VkImageSubresourceLayers { AspectMask = readback._aspect, LayerCount = 1 },
                ImageExtent = new VkExtent3D(readback._size.X, readback._size.Y, 1),
            };
            table.vkCmdCopyImageToBuffer.Invoke(pass.Commands, pass.Images.Image(target), VkImageLayout.TransferSrcOptimal, readback._buffer, 1, &region);
            var barrier = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.CopyBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
                DstStageMask = VkPipelineStageFlags2.HostBit, DstAccessMask = VkAccessFlags2.HostReadBit,
            };
            var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
            table.vkCmdPipelineBarrier2.Invoke(pass.Commands, &dependency);
        }

        // A readback made to copy on arming copies the next Frame recorded, once.
        public void Arm() => _armed = true;

        // The texels as T, a texel's size: float for depth.
        public T[] Read<T>()
            where T : unmanaged
        {
            var bytes = _size.X * _size.Y * _texelBytes;
            GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_memory, (Brutal.ByteSize)0, (Brutal.ByteSize)bytes), "vmaInvalidateAllocation");
            return new ReadOnlySpan<T>(_mapped, bytes / sizeof(T)).ToArray();
        }

        public void Dispose() => _gpu.Allocator.DestroyBuffer(_buffer, _memory);
    }
}
