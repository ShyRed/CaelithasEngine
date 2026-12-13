using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Atmospheres;
using CaelithasEngine.Rendering.Atmospheres;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Tests.Views;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Atmospheres;

// Gpu: the Atmosphere on the real device (lavapipe under Xvfb in the nightly job), under synchronization validation.
// Three tests for the slice's three GPU measurements: the tables against the CPU reference, the dawn golden, and the
// Atmosphere's GPU time.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed unsafe class AtmosphereTests : IDisposable
{
    private const double SunAboveAtmosphere = 128_000;

    [Fact]
    public void The_GPU_tables_match_the_CPU_reference_within_a_PSNR_floor()
    {
        // A camera 300 m up looking at the horizon, the sun 30 degrees high on its right: +Y is up, so the viewer's
        // local axes are x = +X (towards the sun), y = -Z, z = +Y.
        const double altitude = 300;
        const double sunCosZenith = 0.5;
        var earth = AtmosphereDesc.Earth;
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(AtmosphereTests) + " tables", folder, new int2(64, 64));
        var renderer = host.Game.Rendering;
        var frame = new ReferenceFrames().Root;
        var camera = new Camera { Position = new UniversePosition(frame, new double3(0, earth.GroundRadius + altitude, 0)) };
        renderer.AddView(camera);
        renderer.Light = new DirectionalLight(default, new double3(Math.Sqrt(1 - (sunCosZenith * sunCosZenith)), sunCosZenith, 0), new float3(1), 0.1f);
        renderer.Exposure = new Exposure(10);
        var atmosphere = renderer.AddAtmosphere(earth, new UniversePosition(frame, default));
        host.Client.RunFrame();

        using var readback = new TableReadback(renderer, atmosphere);
        renderer.Graph.AddPass("table readback", RenderPhase.Capture, TableReadback.Record, readback)
            .Use(readback.SkyView, ResourceAccess.TransferSource)
            .Use(readback.Aerial, ResourceAccess.TransferSource)
            .KeepAlive();
        host.Client.RunFrame();
        renderer.Gpu.Device.WaitIdle();

        var transmittance = new double3[AtmosphereReference.TransmittanceWidth * AtmosphereReference.TransmittanceHeight];
        var multiScattering = new double3[AtmosphereReference.MultiScatteringSize * AtmosphereReference.MultiScatteringSize];
        var skyView = new double3[AtmosphereReference.SkyViewWidth * AtmosphereReference.SkyViewHeight];
        AtmosphereReference.Transmittance(earth, transmittance);
        AtmosphereReference.MultiScattering(earth, transmittance, multiScattering);
        var exposure = renderer.Exposure.Scale;
        var viewRadius = earth.GroundRadius + altitude;
        AtmosphereReference.SkyView(earth, transmittance, multiScattering, viewRadius, sunCosZenith, SunAboveAtmosphere * exposure, skyView);

        // The froxels' columns: the View's rays, in the viewer's local axes.
        const int slices = AtmosphereReference.AerialPerspectiveSlices;
        var projection = new CameraView(camera, 1).Projection;
        var aerialLight = new List<double3>();
        var aerialThrough = new List<double>();
        var luminance = new double3[slices];
        var through = new double3[slices];
        for (var j = 0; j < slices; j++)
        {
            for (var i = 0; i < slices; i++)
            {
                var ndcX = (2 * (i + 0.5) / slices) - 1;
                var ndcY = (2 * (j + 0.5) / slices) - 1;
                var view = new double3(ndcX / projection.X, -ndcY / projection.Y, -1);
                var length = Math.Sqrt((view.X * view.X) + (view.Y * view.Y) + 1);
                var local = new double3(view.X / length, -view.Z / length, view.Y / length);
                AtmosphereReference.AerialPerspective(earth, transmittance, multiScattering, viewRadius, local, sunCosZenith, SunAboveAtmosphere * exposure, luminance, through);
                aerialLight.AddRange(luminance);
                aerialThrough.AddRange(through.Select(t => (t.X + t.Y + t.Z) / 3));
            }
        }

        // The GPU's froxels are stored by (x = column, y = row, z = slice); the reference lists slices per column.
        var gpuLight = new List<double3>();
        var gpuThrough = new List<double>();
        for (var j = 0; j < slices; j++)
        {
            for (var i = 0; i < slices; i++)
            {
                for (var k = 0; k < slices; k++)
                {
                    var texel = readback.Aerial3D(i, j, k);
                    gpuLight.Add(new double3(texel.X, texel.Y, texel.Z));
                    gpuThrough.Add(texel.W);
                }
            }
        }

        // Floors about 20 dB under an RTX 5090's 140, 78, 77, 78 and 71 dB: float shaders against the double reference.
        var report = new[]
        {
            ("transmittance", Psnr(readback.Transmittance(), transmittance), 80.0),
            ("multi-scattering", Psnr(readback.MultiScattering(), multiScattering), 50.0),
            ("sky-view", Psnr(readback.SkyViewTile(), skyView), 50.0),
            ("aerial perspective light", Psnr([.. gpuLight], [.. aerialLight]), 50.0),
            ("aerial perspective transmittance", Psnr([.. gpuThrough.Select(t => new double3(t))], [.. aerialThrough.Select(t => new double3(t))]), 50.0),
        };
        foreach (var (table, psnr, _) in report)
        {
            TestContext.Current.TestOutputHelper?.WriteLine($"{table}: {psnr:F1} dB");
        }

        Assert.All(report, row => Assert.True(row.Item2 >= row.Item3, $"{row.Item1}: {row.Item2:F1} dB, below the {row.Item3} dB floor"));
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    [Fact]
    public void A_dawn_over_the_test_scene_matches_its_golden_and_a_Frame_allocates_nothing()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(AtmosphereTests) + " dawn", folder, new int2(192, 96));
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        var earth = AtmosphereDesc.Earth;
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var zone = frames.Add(FrameKind.Zone, system, FramePlacement.At(new double3(0, earth.GroundRadius, 0)));
        renderer.Frames = frames;

        // Slice 12's test scene on the ground of an Earth whose centre is in the Star System frame, the sun 3 degrees
        // up to the left, and a far block 6 km away, behind 6 km of Aerial Perspective.
        renderer.AddAtmosphere(earth, new UniversePosition(system, default));
        renderer.Light = new DirectionalLight(zone, new double3(-0.9986, 0.0523, -0.2), new float3(1), 0.05f);
        renderer.Exposure = new Exposure(11);
        var front = new Camera { Orientation = Rotation.About(double3.UnitX, 0.05), Position = new UniversePosition(zone, new double3(0, 2.5, 9)) };
        var above = new Camera { Orientation = Rotation.About(double3.UnitX, -1.2), VerticalFieldOfView = 1.2, Position = new UniversePosition(zone, new double3(0, 12, 4)) };
        renderer.AddView(front, ViewArea.LeftHalf);
        renderer.AddView(above, ViewArea.RightHalf);
        ViewTests.AddTestScene(renderer, zone);
        var (vertices, indices) = ViewTests.Cube();
        var block = renderer.AddMesh(renderer.CreateMesh(vertices, indices), new UniversePosition(zone, new double3(1500, 0, -6000)));
        block.Scale = 600;
        block.Albedo = new float3(0.5f, 0.5f, 0.5f);

        var path = folder.Combine("out", "sky-dawn.png");
        var shot = renderer.TakeScreenshot(path);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return shot.IsFinished;
            },
            "the dawn screenshot");
        Assert.True(shot.IsWritten, shot.Failure);

        Goldens.AssertMatches(path, Goldens.RendererOf(renderer.Timings.Report().Driver), "sky-dawn");
        Assert.Equal(["scene clear", "atmosphere", "views", "sky", "output", "screenshot"], renderer.Plan.Passes.Select(p => p.Pass.Name));
        Allocations.AssertNone(host.Client.RunFrame, runs: 20);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    [Fact]
    public void The_Atmosphere_takes_under_0_3_ms_of_GPU_time_at_2560_x_1440_on_a_hardware_GPU()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(AtmosphereTests) + " time", folder, new int2(2560, 1440));
        var renderer = host.Game.Rendering;
        var earth = AtmosphereDesc.Earth;
        var frame = new ReferenceFrames().Root;
        renderer.AddAtmosphere(earth, new UniversePosition(frame, new double3(0, -earth.GroundRadius, 0)));
        renderer.Light = new DirectionalLight(default, new double3(-1, 0.05, -0.3), new float3(1), 0.2f);
        renderer.Exposure = new Exposure(12);
        renderer.AddView(new Camera { Position = new UniversePosition(frame, new double3(0, 1.7, 0)) });
        var (vertices, indices) = ViewTests.Cube();
        renderer.AddMesh(renderer.CreateMesh(vertices, indices), new UniversePosition(frame, new double3(0, 0, -5))).Scale = 2;
        for (var i = 0; i < 120; i++)
        {
            host.Client.RunFrame();
        }

        var report = renderer.Timings.Report();
        var atmosphere = report.Passes.Where(p => p.Pass is "atmosphere" or "sky").Sum(p => p.Mean);
        var size = renderer.MainSwapchain.Extent;
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{report.Gpu} ({report.Driver}) at {size.X} x {size.Y}: atmosphere + sky {atmosphere:F3} ms; " +
            string.Join(", ", report.Passes.Select(p => $"{p.Pass} {p.Mean:F3}")));
        Assert.True(report.Frames > 0, "no Frame was timed");
        if (Goldens.RendererOf(report.Driver) != "llvmpipe")
        {
            Assert.True(atmosphere < 0.3, $"The Atmosphere took {atmosphere:F3} ms at {size.X} x {size.Y}, over the 0.3 ms budget.");
        }

        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // PSNR over every channel, against the reference's brightest channel: 10 log10(peak² / mean squared error).
    private static double Psnr(double3[] actual, double3[] expected)
    {
        Assert.Equal(expected.Length, actual.Length);
        var peak = 0.0;
        var squared = 0.0;
        for (var i = 0; i < expected.Length; i++)
        {
            peak = Math.Max(peak, Math.Max(expected[i].X, Math.Max(expected[i].Y, expected[i].Z)));
            squared += Square(actual[i].X - expected[i].X) + Square(actual[i].Y - expected[i].Y) + Square(actual[i].Z - expected[i].Z);
        }

        var error = squared / (3.0 * expected.Length);
        return error == 0 ? double.PositiveInfinity : 10 * Math.Log10(peak * peak / error);
    }

    private static double Square(double x) => x * x;

    private readonly RecordingLoggerProvider _log = new();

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

    // Copies a body's two tables and the two per-View tables into host-visible buffers.
    private sealed class TableReadback : IDisposable
    {
        private readonly GpuDevice _gpu;
        private readonly AtmospherePass.BodyTables _tables;
        private readonly Buffer[] _buffers;

        public TableReadback(Renderer renderer, AtmosphereInstance atmosphere)
        {
            _gpu = renderer.Gpu;
            _tables = atmosphere.Tables!;
            var resources = renderer.Graph.Resources;
            SkyView = new GraphResource(resources.ToList().FindIndex(r => r.Name == "sky view"));
            Aerial = new GraphResource(resources.ToList().FindIndex(r => r.Name == "aerial perspective"));
            _buffers =
            [
                new(_gpu, AtmosphereReference.TransmittanceWidth * AtmosphereReference.TransmittanceHeight * 16),
                new(_gpu, AtmosphereReference.MultiScatteringSize * AtmosphereReference.MultiScatteringSize * 8),
                new(_gpu, AtmosphereReference.SkyViewWidth * AtmosphereReference.SkyViewHeight * AtmospherePass.MaxViews * 8),
                new(_gpu, AtmosphereReference.AerialPerspectiveSlices * AtmospherePass.MaxViews * 32 * 32 * 8),
            ];
        }

        public GraphResource SkyView { get; }

        public GraphResource Aerial { get; }

        public static void Record(in PassContext pass)
        {
            var readback = (TableReadback)pass.State!;
            var commands = pass.Commands;
            ref var table = ref pass.Device!.PInvoke;

            // The body's tables stay in GENERAL; the compute writes must be visible to the copy.
            var before = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit, SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
                DstStageMask = VkPipelineStageFlags2.CopyBit, DstAccessMask = VkAccessFlags2.TransferReadBit,
            };
            var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &before };
            table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
            Copy(pass, readback._tables.Transmittance.Image, VkImageLayout.General, new int3(AtmosphereReference.TransmittanceWidth, AtmosphereReference.TransmittanceHeight, 1), readback._buffers[0]);
            Copy(pass, readback._tables.MultiScattering.Image, VkImageLayout.General, new int3(AtmosphereReference.MultiScatteringSize, AtmosphereReference.MultiScatteringSize, 1), readback._buffers[1]);
            Copy(pass, pass.Images.Image(readback.SkyView), VkImageLayout.TransferSrcOptimal, pass.Images.Extent(readback.SkyView), readback._buffers[2]);
            Copy(pass, pass.Images.Image(readback.Aerial), VkImageLayout.TransferSrcOptimal, pass.Images.Extent(readback.Aerial), readback._buffers[3]);
            var after = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.CopyBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
                DstStageMask = VkPipelineStageFlags2.HostBit, DstAccessMask = VkAccessFlags2.HostReadBit,
            };
            dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &after };
            table.vkCmdPipelineBarrier2.Invoke(commands, &dependency);
        }

        public double3[] Transmittance() => _buffers[0].Floats(AtmosphereReference.TransmittanceWidth * AtmosphereReference.TransmittanceHeight);

        public double3[] MultiScattering() => _buffers[1].Halves(0, AtmosphereReference.MultiScatteringSize * AtmosphereReference.MultiScatteringSize);

        // View 0's tile: the first 108 rows.
        public double3[] SkyViewTile() => _buffers[2].Halves(0, AtmosphereReference.SkyViewWidth * AtmosphereReference.SkyViewHeight);

        // View 0's froxel at column x, row y and slice z: the volume is (32 × 8) wide.
        public double4 Aerial3D(int x, int y, int z)
        {
            const int width = AtmosphereReference.AerialPerspectiveSlices * AtmospherePass.MaxViews;
            var index = (((z * 32) + y) * width) + x;
            return _buffers[3].Half4(index);
        }

        public void Dispose()
        {
            foreach (var buffer in _buffers)
            {
                buffer.Dispose();
            }
        }

        private static void Copy(in PassContext pass, VkImage image, VkImageLayout layout, int3 extent, Buffer buffer)
        {
            var region = new VkBufferImageCopy
            {
                ImageSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, LayerCount = 1 },
                ImageExtent = new VkExtent3D(extent.X, extent.Y, extent.Z),
            };
            pass.Device!.PInvoke.vkCmdCopyImageToBuffer.Invoke(pass.Commands, image, layout, buffer.Handle, 1, &region);
        }
    }

    private sealed class Buffer : IDisposable
    {
        private readonly GpuDevice _gpu;
        private readonly VmaAllocation _memory;
        private readonly byte* _mapped;
        private readonly int _bytes;

        public Buffer(GpuDevice gpu, int bytes)
        {
            _gpu = gpu;
            _bytes = bytes;
            var info = new VkBufferCreateInfo { Size = (Brutal.ByteSize64)bytes, Usage = VkBufferUsageFlags.TransferDstBit, SharingMode = VkSharingMode.Exclusive };
            var allocation = new VmaAllocationCreateInfo
            {
                Usage = VmaMemoryUsage.Auto,
                Flags = VmaAllocationCreateFlags.HostAccessRandomBit | VmaAllocationCreateFlags.MappedBit,
            };
            GpuDevice.Check(gpu.Allocator.CreateBuffer(info, allocation, out var handle, out _memory, out var allocated), "vmaCreateBuffer");
            Handle = handle;
            _mapped = (byte*)allocated.PMappedData;
        }

        public VkBuffer Handle { get; }

        public double3[] Floats(int count)
        {
            Invalidate();
            var values = (float*)_mapped;
            return [.. Enumerable.Range(0, count).Select(i => new double3(values[i * 4], values[(i * 4) + 1], values[(i * 4) + 2]))];
        }

        public double3[] Halves(int first, int count)
        {
            Invalidate();
            return [.. Enumerable.Range(first, count).Select(i => Half4(i)).Select(h => new double3(h.X, h.Y, h.Z))];
        }

        public double4 Half4(int index)
        {
            var values = (Half*)_mapped + (index * 4);
            return new double4((double)values[0], (double)values[1], (double)values[2], (double)values[3]);
        }

        public void Dispose() => _gpu.Allocator.DestroyBuffer(Handle, _memory);

        private void Invalidate() =>
            GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_memory, (Brutal.ByteSize)0, (Brutal.ByteSize)_bytes), "vmaInvalidateAllocation");
    }
}
