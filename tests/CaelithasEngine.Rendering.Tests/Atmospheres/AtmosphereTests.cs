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
using CaelithasEngine.Universe.Galaxy;
using CaelithasEngine.Universe.Rails;
using CaelithasEngine.Core.Generation;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Atmospheres;

// Gpu: the Atmosphere on the real device (lavapipe under Xvfb in the nightly job), under synchronization validation.
// Three tests: the tables against the CPU reference, the dawn golden and the night golden, each with a steady Frame. The passes' GPU time is
// logged, not asserted: budgets belong in Bench (docs/design/testing-and-ci.md).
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

        // Floors 14 dB or more under lavapipe's 139.8, 78.2, 64.6, 77.6 and 71.1 dB (RTX 5090: 140, 78, 77, 78, 71): float
        // shaders against the double reference.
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
        Assert.Equal(["scene clear", "atmosphere", "cull", "shadows", "views", "sky", "sky objects", "glare", "bloom", "output", "screenshot"], renderer.Plan.Passes.Select(p => p.Pass.Name));
        // A splitscreen player joining and leaving keeps the pass set, so the graph is not rebuilt.
        var version = renderer.Graph.Version;
        renderer.RemoveView(renderer.AddView(new Camera { Position = front.Position }, new ViewArea(0, 0, 0.25f, 0.25f)));
        Assert.Equal(version, renderer.Graph.Version);

        Allocations.AssertNone(host.Client.RunFrame, runs: 20);
        var report = renderer.Timings.Report();
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{report.Gpu} ({report.Driver}), {report.Frames} Frames: " + string.Join(", ", report.Passes.Select(p => $"{p.Pass} {p.Mean:F3} ms")));
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    [Fact]
    public void A_night_with_the_moon_stars_and_galaxy_glow_matches_its_golden_and_a_Frame_allocates_nothing()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(AtmosphereTests) + " night", folder, new int2(320, 160));
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        var earth = AtmosphereDesc.Earth;

        // The sample's sky from slice 4's Rails: a home like Earth's and a pinned moon 5 degrees across, at 40 degrees
        // north, the first hour from day 3 with the sun 15 degrees down, the moon 15 to 35 degrees up and a crescent (phase
        // angle 92 to 126 degrees).
        var orbit = Orbit.Physical(1.989e30, 5.97e24, 1.496e11, new OrbitElements { Eccentricity = 0.0167 });
        var moonOrbit = Orbit.Pinned(4e7, 2_360_591_500_000, new OrbitElements { Inclination = 0.09 });
        var home = new HomeSky
        {
            Orbit = orbit, Spin = Spin.FromOrbit(orbit, 0.41, 86_164_090_500, 0), Radius = earth.GroundRadius, SunRadius = 6.96e8,
            MoonOrbit = moonOrbit, MoonRadius = 4e7 * Math.Tan(2.5 * Math.PI / 180), Refraction = HomeSky.StandardRefraction,
        };
        var point = home.SurfacePoint(40, 0);
        var time = new UniverseTime(3 * 86_400_000_000L);
        while (!(home.At(SkyBody.Sun, point, time).Altitude < -0.26 && home.At(SkyBody.Moon, point, time).Altitude is > 0.26 and < 0.61 &&
            home.MoonPhaseAngle(time) is > 1.6 and < 2.2))
        {
            time = new UniverseTime(time.Microseconds + 3_600_000_000L);
        }

        var sun = home.At(SkyBody.Sun, point, time);
        var moon = home.At(SkyBody.Moon, point, time);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"day {time.Microseconds / 86_400e6:F2}: sun {sun.Altitude * 180 / Math.PI:F1} deg, moon {moon.Altitude * 180 / Math.PI:F1} deg up, phase {home.MoonPhaseAngle(time) * 180 / Math.PI:F0} deg");

        // The zone's axes are east (x), up (y) and south (z), turned about up so the moon stands north.
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        // The turn puts the galactic plane through the View's centre at 50 degrees, its centre 25 degrees from the middle.
        var tilt = Rotation.Normalize(new doubleQuat(0.6235, 0.0733, 0.5769, 0.5226));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(new long3(3343, 0, 10), default, tilt));
        var zone = frames.Add(FrameKind.Zone, system, FramePlacement.At(new double3(0, earth.GroundRadius, 0)));
        renderer.Frames = frames;
        renderer.AddAtmosphere(earth, new UniversePosition(system, default));
        renderer.Light = new DirectionalLight(zone, InZone(sun, moon.Azimuth), new float3(1), 0.05f);
        renderer.Exposure = new Exposure(-4);

        var sky = new GalaxySky(new GalaxyRecipe(Seed.From(42), GalaxyShape.MilkyWay), SkyParameters.Physical);
        var objects = new SkyObject[GalaxySky.GlowTileCount + 16_000];
        var counts = sky.Query(new UniversePosition(galaxy, new long3(3343, 0, 10), default), objects);
        var skyObjects = renderer.SkyObjects;
        skyObjects.SetStars(objects.AsSpan(0, counts.Glow + counts.Stars), galaxy);
        skyObjects.Moon = new SkyMoon(zone, InZone(moon, moon.Azimuth), moon.SemiDiameter)
        {
            HomeAngularRadius = Math.Asin(home.Radius / moonOrbit.PositionAt(time).Length()),
        };
        // Multipliers as a game would choose them (ADR 0023): the physical stars and glow are too faint for 160 pixels at
        // this exposure, and a moon this close, sunlit and earthlit alike, would be a white disc.
        skyObjects.Brightness = new SkyBrightness(0.002, 10, 20);
        skyObjects.Twinkle = 0;

        var camera = new Camera { Orientation = Rotation.About(double3.UnitX, moon.Altitude - 0.12), VerticalFieldOfView = 0.8, Position = new UniversePosition(zone, new double3(0, 2.5, 9)) };
        renderer.AddView(camera);
        ViewTests.AddTestScene(renderer, zone);

        var path = folder.Combine("out", "sky-night.png");
        var shot = renderer.TakeScreenshot(path);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return shot.IsFinished;
            },
            "the night screenshot");
        Assert.True(shot.IsWritten, shot.Failure);

        Goldens.AssertMatches(path, Goldens.RendererOf(renderer.Timings.Report().Driver), "sky-night");

        // A worker's query handed over every Frame, as the guidance on SkyObjects has it: copied and uploaded, allocating nothing.
        var handedOver = objects.AsMemory(0, counts.Glow + counts.Stars);
        Allocations.AssertNone(
            () =>
            {
                skyObjects.SetStars(handedOver.Span, galaxy);
                host.Client.RunFrame();
            },
            runs: 20);
        var report = renderer.Timings.Report();
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{counts.Stars} stars. {report.Gpu} ({report.Driver}), {report.Frames} Frames: " + string.Join(", ", report.Passes.Select(p => $"{p.Pass} {p.Mean:F3} ms")));
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // A body's place in the zone's axes (x east, y up, z south), turned about up so that the given azimuth is north.
    private static double3 InZone(HorizontalPosition position, double northAzimuth)
    {
        var azimuth = position.Azimuth - northAzimuth;
        var flat = Math.Cos(position.Altitude);
        return new double3(flat * Math.Sin(azimuth), Math.Sin(position.Altitude), -flat * Math.Cos(azimuth));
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
