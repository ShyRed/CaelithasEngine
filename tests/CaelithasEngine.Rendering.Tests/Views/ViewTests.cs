using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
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
        Assert.Equal(["scene clear", "views", "bloom", "output", "screenshot"], renderer.Plan.Passes.Select(p => p.Pass.Name));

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

        using var readback = new DepthReadback(renderer.Gpu, size);
        renderer.Graph.AddPass("depth readback", RenderPhase.Capture, DepthReadback.Record, readback)
            .Use(renderer.DepthTarget, ResourceAccess.TransferSource)
            .KeepAlive();
        host.Client.RunFrame();
        renderer.Gpu.Device.WaitIdle();
        var depth = readback.Read();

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

    private TestHost Start(string title, TemporaryFolder folder, int2 size) => TestHost.Start(builder => builder
        .ConfigureLogging(logging => logging.AddProvider(_log))
        .UseClient()
        .UsePlatform()
        .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.Combine("cache") })
        .UseRendering(new RenderingOptions
        {
            NoBrutalSplash = "Engine test, not distributed",
            MainWindow = new WindowOptions { Title = title, Size = size },
            Validation = true,
        }));

    // Copies the whole depth target into a host-visible buffer each Frame, made visible to the host after the copy.
    private sealed class DepthReadback : IDisposable
    {
        private readonly GpuDevice _gpu;
        private readonly int2 _size;
        private readonly VkBuffer _buffer;
        private readonly VmaAllocation _memory;
        private readonly float* _mapped;

        public DepthReadback(GpuDevice gpu, int2 size)
        {
            _gpu = gpu;
            _size = size;
            var bytes = size.X * size.Y * sizeof(float);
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
            var readback = (DepthReadback)pass.State!;
            var depth = pass.Pass.Uses[0].Resource;
            ref var table = ref pass.Device!.PInvoke;
            var region = new VkBufferImageCopy
            {
                ImageSubresource = new VkImageSubresourceLayers { AspectMask = pass.Images.Aspect(depth), LayerCount = 1 },
                ImageExtent = new VkExtent3D(readback._size.X, readback._size.Y, 1),
            };
            table.vkCmdCopyImageToBuffer.Invoke(pass.Commands, pass.Images.Image(depth), VkImageLayout.TransferSrcOptimal, readback._buffer, 1, &region);
            var barrier = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.CopyBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
                DstStageMask = VkPipelineStageFlags2.HostBit, DstAccessMask = VkAccessFlags2.HostReadBit,
            };
            var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &barrier };
            table.vkCmdPipelineBarrier2.Invoke(pass.Commands, &dependency);
        }

        public float[] Read()
        {
            var count = _size.X * _size.Y;
            GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_memory, (Brutal.ByteSize)0, (Brutal.ByteSize)(count * sizeof(float))), "vmaInvalidateAllocation");
            return new ReadOnlySpan<float>(_mapped, count).ToArray();
        }

        public void Dispose() => _gpu.Allocator.DestroyBuffer(_buffer, _memory);
    }
}
