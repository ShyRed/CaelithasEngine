using System.Globalization;
using Brutal.Numerics;
using Brutal.VulkanApi;
using Brutal.VulkanApi.Vma;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Atmospheres;
using CaelithasEngine.Procedural.Effects;
using CaelithasEngine.Procedural.Clouds;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Rendering.Atmospheres;
using CaelithasEngine.Rendering.Materials;
using CaelithasEngine.Rendering.Devices;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Output;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Tests.Views;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using CaelithasEngine.Universe.Galaxy;
using CaelithasEngine.Universe.Rails;
using CaelithasEngine.Universe.Surfaces;
using CaelithasEngine.Core.Generation;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Atmospheres;

// Gpu: the Atmosphere on the real device (lavapipe under Xvfb in the nightly job), under synchronization validation.
// Six tests: the tables and the sky light against the CPU reference, the dawn golden and the night golden, each with a
// steady Frame, the moonlit pixel, Aerial Perspective on patches, and occlusion of the sky's light. The passes' GPU time is
// logged, not asserted: budgets belong in Bench (docs/design/testing-and-ci.md).
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed unsafe class AtmosphereTests : IDisposable
{
    private const double SunAboveAtmosphere = 128_000;

    [Theory]
    [InlineData(300)]
    [InlineData(400_000)]
    public void The_GPU_tables_match_the_CPU_reference_within_a_PSNR_floor(double altitude)
    {
        // A camera 300 m up, and one in orbit, looking at the horizon, the sun 30 degrees high on its right: +Y is up, so the viewer's
        // local axes are x = +X (towards the sun), y = -Z, z = +Y.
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
        renderer.Gpu.WaitIdle();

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

        // The sky light: the GPU's harmonics of its own sky-view table against SkyIrradiance's of the same table, with
        // the ground lit by the sun on level ground, through all the air for the eye in orbit, and the night floor, at every
        // normal within 1% of the brightest.
        var sunOnGround = Transmittance(earth, Math.Min(viewRadius, earth.GroundRadius + (altitude > 40_000 ? 0 : altitude)), sunCosZenith) * (SunAboveAtmosphere * exposure * sunCosZenith / Math.PI);
        var cpu = new double3[SkyIrradiance.Coefficients];
        SkyIrradiance.FromSkyView(earth, readback.SkyViewTile(), viewRadius, earth.GroundAlbedo, sunOnGround, AtmospherePass.NightFloor * exposure / Math.PI, cpu);
        var gpu = readback.Harmonics();
        var (worst, brightest) = (0.0, 0.0);
        for (var i = 0; i < 64; i++)
        {
            var z = 1 - ((2 * (i + 0.5)) / 64);
            var r = Math.Sqrt(1 - (z * z));
            var n = new double3(r * Math.Cos(i * 2.39996), r * Math.Sin(i * 2.39996), z);
            var expected = SkyIrradiance.Evaluate(cpu, n);
            var difference = SkyIrradiance.Evaluate(gpu, n) - expected;
            brightest = Math.Max(brightest, Math.Max(expected.X, Math.Max(expected.Y, expected.Z)));
            worst = Math.Max(worst, Math.Max(Math.Abs(difference.X), Math.Max(Math.Abs(difference.Y), Math.Abs(difference.Z))));
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"sky light: worst {worst / brightest:P3} of the brightest");
        Assert.True(worst <= 0.01 * brightest, $"the GPU's sky light is off by {worst / brightest:P2} of the brightest");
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
        // up to the left, and a far block 6 km away, behind 6 km of Aerial Perspective, under sparse fair-weather cumulus
        // traced in full each Frame: sparse, so the sun disc shows at 3 degrees and the blocks keep their long shadows (a
        // low sun's light follows its disc, N10b; the maintainer's choice for this scene).
        var atmosphere = renderer.AddAtmosphere(earth, new UniversePosition(system, default));
        atmosphere.Clouds = CloudRecipe.FairWeather with { Seed = new Seed(5), Coverage = 0.12 };
        renderer.AtmospherePass!.CloudsEveryPixel = true;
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
        Assert.Equal(["scene clear", "atmosphere", "clouds", "ground cover", "grass interaction", "cull", "shadows", "views", "sky", "sky objects", "scene copy", "glare", "bloom", "output", "screenshot"], renderer.Plan.Passes.Select(p => p.Pass.Name));

        // Sent one pass at a time, each named before it goes, the Frame shows the same.
        renderer.CarefulSubmits = true;
        var carefulPath = folder.Combine("out", "sky-dawn-careful.png");
        var careful = renderer.TakeScreenshot(carefulPath);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return careful.IsFinished;
            },
            "the careful screenshot");
        renderer.CarefulSubmits = false;
        Assert.True(careful.IsWritten, careful.Failure);
        Goldens.AssertAlike(carefulPath, path, "careful submits against one submit");
        var sent = _log.Entries.Select(e => e.Message).Where(m => m.StartsWith("Careful submits: sending ", StringComparison.Ordinal)).ToArray();
        var frame = sent[^1][sent[^1].LastIndexOf(" of Frame ", StringComparison.Ordinal)..];
        Assert.Equal(
            ["uploads", .. renderer.Plan.Passes.Select(p => "pass " + p.Pass.Name), "the barriers after the last pass"],
            sent.Where(m => m.EndsWith(frame, StringComparison.Ordinal)).Select(m => m["Careful submits: sending ".Length..^frame.Length]));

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
        var atmosphere = renderer.AddAtmosphere(earth, new UniversePosition(system, default));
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

        // From 5,000 km up, looking past the body: the stars are there. An AMD integrated GPU lost the device
        // at the first star seen from above the air (#494).
        camera.Position = new UniversePosition(zone, new double3(0, 5_000_000, 0));
        camera.Orientation = Rotation.About(double3.UnitX, -0.6);
        path = folder.Combine("out", "sky-space.png");
        var space = renderer.TakeScreenshot(path);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return space.IsFinished;
            },
            "the screenshot from space");
        Assert.True(space.IsWritten, space.Failure);
        var picture = PngImage.Read(path);
        var bright = 0;
        for (var n = 0; n < picture.Width * picture.Height / 4; n++)
        {
            bright += picture.Sample(n % picture.Width, n / picture.Width, 1) > picture.Max / 4 ? 1 : 0;
        }

        Assert.True(bright > 50, $"Only {bright} bright pixels in the top quarter.");

        // By day on a body without air: the sky is black, what the sun reaches is lit, and in the shade is what the ground gives
        // back, some hundredths of that.
        atmosphere.Description = AtmosphereDesc.Empty(earth.GroundRadius);
        renderer.Light = new DirectionalLight(zone, new double3(0.4, 0.7, 0.5), new float3(1), 0.05f);
        renderer.Exposure = new Exposure(14);
        skyObjects.ClearStars();
        skyObjects.Moon = null;
        camera.Position = new UniversePosition(zone, new double3(0, 2.5, 9));
        camera.Orientation = Rotation.About(double3.UnitX, -0.1);
        path = folder.Combine("out", "sky-airless.png");
        var airless = renderer.TakeScreenshot(path);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                return airless.IsFinished;
            },
            "the screenshot without air");
        Assert.True(airless.IsWritten, airless.Failure);
        picture = PngImage.Read(path);
        var greens = Enumerable.Range(0, picture.Width * picture.Height).Select(n => picture.Sample(n % picture.Width, n / picture.Width, 1) * 255 / picture.Max).ToArray();
        var ground = greens.Skip(greens.Length * 3 / 4).ToArray();
        TestContext.Current.TestOutputHelper?.WriteLine($"Without air: sky up to {greens.Take(greens.Length / 8).Max()}, ground {ground.Min()} to {ground.Max()} of 255.");
        Assert.Equal(0, greens.Take(greens.Length / 8).Max());
        Assert.True(ground.Max() > 60 && ground.Min() is > 0 and < 40);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // The clouds cover the share of the sky their Recipe asks for, seen from below: a View looking straight up, its
    // history restarted at each of 16 places on a 4 x 4 grid across one weather tile (every cloud pixel traced), the
    // share of the cloud buffer at transmittance under one half, averaged. Flat clouds (Type 0), so their sides add little.
    // N10c tuned the coverage's widening on this Seed at 0.3 and 0.6, so 0.85 is the coverage it was not tuned on. The
    // flat layer (#266) holds to the same. Turning the other layer on and back leaves the clouds as they were, so neither
    // draws from what the other left.
    [Theory]
    [InlineData(CloudQuality.High)]
    [InlineData(CloudQuality.Flat)]
    public void Clouds_cover_the_share_of_the_sky_their_Recipe_asks_for_and_a_Frame_allocates_nothing(CloudQuality quality)
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(AtmosphereTests) + " clouds", folder, new int2(64, 64));
        var renderer = host.Game.Rendering;
        renderer.Settings = renderer.Settings with { Clouds = quality };
        var earth = AtmosphereDesc.Earth;
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var zone = frames.Add(FrameKind.Zone, system, FramePlacement.At(new double3(0, earth.GroundRadius, 0)));
        renderer.Frames = frames;
        var atmosphere = renderer.AddAtmosphere(earth, new UniversePosition(system, default));
        renderer.Light = new DirectionalLight(zone, new double3(0.5, 0.8, 0.3), new float3(1), 0.05f);
        var camera = new Camera { Orientation = Rotation.About(double3.UnitX, Math.PI / 2), VerticalFieldOfView = Math.PI / 2, Position = new UniversePosition(zone, new double3(0, 2, 0)) };
        renderer.AddView(camera, ViewArea.Full);
        renderer.AtmospherePass!.FlatFieldSide = FlatFieldSide;
        using var readback = new CloudReadback(renderer);

        var shares = new List<string>();
        foreach (var coverage in (double[])[0, 0.3, 0.6, 0.85, 1])
        {
            atmosphere.Clouds = CloudRecipe.FairWeather with { Seed = new Seed(9), Coverage = coverage, Type = 0 };
            var share = 0.0;
            for (var i = 0; i < 16; i++)
            {
                // 9.6 km apart, past the 200 m a Frame that restarts the history.
                camera.Position = new UniversePosition(zone, new double3(((i % 4) * 9_600) + 1_000, 2, ((i / 4) * 9_600) + 1_000));
                share += readback.CloudyShare(host) / 16;
            }

            shares.Add($"{coverage:F1} -> {share:F3}");
            if (coverage == 0.6)
            {
                // Every pixel traced with a fixed jitter, so a pixel that differs shows something the other layer left.
                renderer.AtmospherePass!.CloudsEveryPixel = true;
                var here = readback.Transmittances(host);
                renderer.Settings = renderer.Settings with { Clouds = quality == CloudQuality.High ? CloudQuality.Flat : CloudQuality.High };
                Assert.InRange(readback.CloudyShare(host), 0.01, 1);
                renderer.Settings = renderer.Settings with { Clouds = quality };
                Assert.Equal(here, readback.Transmittances(host));

                // An inset over the View, its camera looking at the ground, leaves the View's clouds as they were: each
                // View traces into a tile of its own. Neither read holds history, so only the inset differs: a still
                // camera's history keeps blending.
                var alone = readback.CloudyShare(host);
                var inset = renderer.AddView(new Camera { Position = camera.Position }, new ViewArea(0, 0, 0.5f, 0.5f));
                var under = readback.CloudyShare(host);
                renderer.RemoveView(inset);
                renderer.AtmospherePass.CloudsEveryPixel = false;
                Assert.Equal(alone, under, 3);
            }

            if (coverage == 0)
            {
                Assert.Equal(0, share);
            }
            else if (coverage == 1)
            {
                Assert.True(share >= 0.95, $"Coverage 1 covers {share:P1} of the sky.");
            }
            else
            {
                Assert.True(Math.Abs(share - coverage) <= 0.1, $"Coverage {coverage} covers {share:P1} of the sky.");
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{quality}: coverage -> cloudy share: " + string.Join(", ", shares));
        Allocations.AssertNone(host.Client.RunFrame, runs: 20);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // The clouds' shadows on the ground (N10b): seen straight down from 600 m, under a 1,200 m base, the sun 70 degrees up,
    // at 16 places 9.6 km apart, a Frame with clouds against one without them gives each pixel's share of the clear sky's
    // light. Clouds of Recipe coverage 0.3 shade 0.3 of the ground within 0.1, as from below they cover that share of the
    // sky; shaded ground keeps about the sky's light alone, 0.08 to 0.35 of the sunlit (the Reference Set's grass: 0.14,
    // docs/research/nature-cloud-shadows.md; 0.26 on the laptop's GPU, the clouds' own light in the sky light lifting the
    // shade from 0.13 with a clear one). The shadows travel with the clouds: a wind that carries them four pixels
    // shifts the shading four pixels downwind, within 0.05 on average. A window the camera moves 1 km traces only the
    // bands it uncovers, a quarter of them in view, which shade the ground within 2% of a fresh trace. With the sun 3
    // degrees up, where the map keeps 0.16 of the light's dimming and the rest follows the sun disc: shown (clouds of
    // coverage 0), a sun-facing wall is lit as with no clouds, within 5%, and a block's shadow on it shows; hidden behind
    // full cover, the wall takes no direct light, so the block's shadow is gone, within 5% (the coverage dimming this
    // replaced kept a quarter of the direct light there). A small map keeps lavapipe's full traces short, and a
    // Recipe's change traces it afresh, so each capture settles one Frame. The flat layer (#266) holds to the same, its
    // map's texels four times as wide.
    [Theory]
    [InlineData(CloudQuality.High)]
    [InlineData(CloudQuality.Flat)]
    public void Clouds_shade_the_share_of_the_ground_they_cover_their_shadows_travel_with_the_wind_and_a_low_sun_shows_with_its_disc(CloudQuality quality)
    {
        using var folder = new TemporaryFolder();
        var size = new int2(64, 64);
        using var host = Start(nameof(AtmosphereTests) + " cloud shadows", folder, size);
        var renderer = host.Game.Rendering;
        renderer.Settings = renderer.Settings with { AmbientOcclusion = OcclusionQuality.Off, Clouds = quality };
        var (zone, atmosphere) = EarthZone(renderer, AtmosphereDesc.Earth);
        renderer.AtmospherePass!.CloudShadowTexels = 128;
        renderer.AtmospherePass.FlatFieldSide = FlatFieldSide;
        renderer.Light = new DirectionalLight(zone, new double3(0.25, 0.94, 0.2), new float3(1), 0.05f);
        renderer.Exposure = new Exposure(12);
        var (vertices, indices) = ViewTests.Cube();
        var ground = renderer.AddMesh(renderer.CreateMesh(vertices, indices), new UniversePosition(zone, new double3(0, -2_000, 0)));
        ground.Scale = 4_000;
        ground.Albedo = new float3(0.3f);
        const double Altitude = 600;
        var camera = new Camera { Orientation = Rotation.About(double3.UnitX, -Math.PI / 2), VerticalFieldOfView = Math.PI / 2 };
        renderer.AddView(camera, ViewArea.Full);
        renderer.ViewPass!.WindSeconds = 0;
        using var readback = new SceneReadback(renderer, size);
        var clouds = CloudRecipe.FairWeather with { Seed = new Seed(9), Coverage = 0.3, Type = 0 };

        // Each pixel's luminance with the clouds over that without them.
        double[] Shading()
        {
            atmosphere.Clouds = clouds with { Coverage = 0 };
            readback.Capture(host, settle: 1);
            var clear = Luminances();
            atmosphere.Clouds = clouds;
            readback.Capture(host, settle: 1);
            return [.. Luminances().Zip(clear, (shaded, open) => shaded / open)];
        }

        double[] Luminances() =>
            [.. Enumerable.Range(0, size.X * size.Y).Select(i => AtmosphereReference.Luminance(readback.Mean(i % size.X, i / size.X)))];

        var share = 0.0;
        var depths = new List<double>();
        for (var i = 0; i < 16; i++)
        {
            var place = new double3(((i % 4) * 9_600) + 1_000, 0, ((i / 4) * 9_600) + 1_000);
            camera.Position = new UniversePosition(zone, place + new double3(0, Altitude, 0));
            ground.Position = new UniversePosition(zone, place + new double3(0, -2_000, 0));
            var shading = Shading();
            share += shading.Count(s => s < 0.6) / (double)shading.Length / 16;
            depths.AddRange(shading.Where(s => s < 0.6));
        }

        depths.Sort();
        var depth = depths.Count == 0 ? 1 : depths[depths.Count / 2];

        // A wind east at 5 m/s, 10 aloft, for 7.5 s: 75 m, four pixels of the 1,200 m the View sees across.
        var before = Shading();
        renderer.Wind = new Wind(zone, new double3(1, 0, 0), 5, 0);
        renderer.ViewPass.WindSeconds += 7.5;
        var after = Shading();
        double Moved(int by)
        {
            var sum = 0.0;
            for (var y = 0; y < size.Y; y++)
            {
                for (var x = 0; x + 4 < size.X; x++)
                {
                    sum += Math.Abs(after[(y * size.X) + x + by] - before[(y * size.X) + x]);
                }
            }

            return sum / (size.Y * (size.X - 4));
        }

        var shift = Moved(4);

        // The camera and ground 1 km east, the clouds as they were: the ring's bands only (50 of the window's 128 texels,
        // the View seeing about a quarter of them), against a fresh trace that a new window size forces.
        var moved = camera.Position.Offset + new double3(1_000, 0, 0);
        camera.Position = new UniversePosition(zone, moved);
        ground.Position = new UniversePosition(zone, moved - new double3(0, 2_000 + Altitude, 0));
        readback.Capture(host, settle: 2);
        var banded = Luminances();
        renderer.AtmospherePass.CloudShadowTexels = 120;
        readback.Capture(host, settle: 1);
        var traced = Luminances();
        var bands = banded.Zip(traced, (a, b) => Math.Abs(a - b)).Sum() / traced.Sum();
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{quality}: shaded share {share:P1}, median shade {depth:F3} of the sunlit, after the wind {shift:F3} four pixels downwind and {Moved(0):F3} in place, "
            + $"a moved window's bands {bands:P2} from a fresh trace");
        Assert.True(Math.Abs(share - 0.3) <= 0.1, $"Coverage 0.3 shades {share:P1} of the ground.");
        Assert.InRange(depth, 0.08, 0.35);
        Assert.True(shift <= 0.05, $"Four pixels downwind the shading differs by {shift:F3} on average.");
        Assert.True(bands <= 0.02, $"A moved window's bands shade the ground {bands:P2} away from a fresh trace.");

        // The sun 3 degrees up in the east, a 20 m wall facing it and an 8 m block 20 m in front casting its shadow onto
        // the wall's north half, wider than the samples; the camera sees both halves past the block.
        var sunrise = Math.PI * 3 / 180;
        renderer.Light = new DirectionalLight(zone, new double3(Math.Cos(sunrise), Math.Sin(sunrise), 0), new float3(1), 0.05f);
        renderer.Exposure = new Exposure(9);
        var at = new double3(60_000, 0, 1_000);
        ground.Position = new UniversePosition(zone, at - new double3(0, 2_000, 0));
        var wall = renderer.AddMesh(renderer.CreateMesh(vertices, indices), new UniversePosition(zone, at + new double3(0, 10, 0)));
        wall.Scale = 20;
        var block = renderer.AddMesh(renderer.CreateMesh(vertices, indices), new UniversePosition(zone, at + new double3(30, 10, -5)));
        block.Scale = 8;
        camera.Position = new UniversePosition(zone, at + new double3(60, 10, 16));
        camera.Orientation = Rotation.About(double3.UnitY, Math.PI / 2);
        var view = new CameraView(camera, 1);
        double Wall(double z)
        {
            var d = new double3(10.01, 10, z) + at - camera.Position.Offset;
            var (vx, vy, vz) = (Dot(d, Widen(view.ViewRow0)), Dot(d, Widen(view.ViewRow1)), Dot(d, Widen(view.ViewRow2)));
            var pixel = new int2((int)(((view.Projection.X * vx / -vz) + 1) / 2 * size.X), (int)(((-view.Projection.Y * vy / -vz) + 1) / 2 * size.Y));
            return AtmosphereReference.Luminance(readback.Mean(pixel.X, pixel.Y));
        }

        (double Lit, double Shaded) Sunrise(CloudRecipe? recipe)
        {
            atmosphere.Clouds = recipe;
            readback.Capture(host, settle: 2);
            return (Wall(5), Wall(-5));
        }

        var open = Sunrise(null);
        var shown = Sunrise(clouds with { Coverage = 0 });
        var hidden = Sunrise(clouds with { Coverage = 1 });
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"at 3 degrees: no clouds lit {open.Lit:F4} shaded {open.Shaded:F4}; the sun shown lit {shown.Lit:F4} shaded {shown.Shaded:F4}; hidden lit {hidden.Lit:F4} shaded {hidden.Shaded:F4}");
        Assert.Equal(1, shown.Lit / open.Lit, 0.05);
        Assert.True(shown.Shaded / shown.Lit < 0.7, $"With the sun shown the block's shadow keeps {shown.Shaded / shown.Lit:P0} of the lit wall.");
        Assert.Equal(1, hidden.Shaded / hidden.Lit, 0.05);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // The sky's light sees the clouds (N10b). Under a full cover a white surface facing up shows the cloud base above
    // it: the harmonics' up-facing light within 10% of the mean luminance of a View looking straight up at that base,
    // 90 degrees wide, which a white Lambertian under a uniform sky would show (1.04 of it on the laptop's GPU; the clear
    // sky's light was 0.17 of it). A Recipe of coverage 0 leaves the sky light as no clouds do, within 0.1% of its band
    // 0. A Frame refreshes one direction of the sky light's lattice in 8: a wind that carries half-covering clouds 150 m
    // leaves it stale, and one cycle later it is within a tenth of that distance of a full trace.
    [Fact]
    public void The_sky_light_sees_the_clouds_and_a_clear_Recipe_leaves_it_as_no_clouds_do()
    {
        using var folder = new TemporaryFolder();
        var size = new int2(64, 64);
        using var host = Start(nameof(AtmosphereTests) + " cloudy sky light", folder, size);
        var renderer = host.Game.Rendering;
        var (zone, atmosphere) = EarthZone(renderer, AtmosphereDesc.Earth);
        renderer.Light = new DirectionalLight(zone, new double3(0.6, 0.77, 0.2), new float3(1), 0.05f);
        renderer.Exposure = new Exposure(12);
        var camera = new Camera
        {
            Orientation = Rotation.About(double3.UnitX, Math.PI / 2), VerticalFieldOfView = Math.PI / 2, Position = new UniversePosition(zone, new double3(1_000, 2, 1_000)),
        };
        renderer.AddView(camera, ViewArea.Full);
        renderer.AtmospherePass!.CloudsEveryPixel = true;
        using var tables = new TableReadback(renderer, atmosphere);
        using var scene = new SceneReadback(renderer, size);
        double3[] Harmonics()
        {
            var pass = renderer.Graph.AddPass("table readback", RenderPhase.Capture, TableReadback.Record, tables)
                .Use(tables.SkyView, ResourceAccess.TransferSource)
                .Use(tables.Aerial, ResourceAccess.TransferSource)
                .KeepAlive();
            host.Client.RunFrame();
            renderer.Gpu.WaitIdle();
            renderer.Graph.Remove(pass);
            return tables.Harmonics();
        }

        var clouds = CloudRecipe.FairWeather with { Seed = new Seed(9), Type = 0 };
        atmosphere.Clouds = null;
        host.Client.RunFrame();
        var none = Harmonics();
        atmosphere.Clouds = clouds with { Coverage = 0 };
        host.Client.RunFrame();
        var clear = Harmonics();
        var band0 = Mean(none[0]);
        var change = none.Zip(clear, (a, b) => Math.Max(Math.Abs(a.X - b.X), Math.Max(Math.Abs(a.Y - b.Y), Math.Abs(a.Z - b.Z)))).Max() / band0;

        atmosphere.Clouds = clouds with { Coverage = 1 };
        scene.Capture(host);
        var cloudy = Harmonics();
        var shown = 0.0;
        for (var i = 0; i < size.X * size.Y; i++)
        {
            shown += AtmosphereReference.Luminance(scene.Mean(i % size.X, i / size.X)) / (size.X * size.Y);
        }

        var up = AtmosphereReference.Luminance(SkyIrradiance.Evaluate(cloudy, double3.UnitZ));
        var open = AtmosphereReference.Luminance(SkyIrradiance.Evaluate(none, double3.UnitZ));
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"coverage 0 changes the harmonics by {change:P3} of band 0; under full cover a white surface facing up shows {up:F4}, the cloud base {shown:F4}, the clear sky {open:F4}");
        Assert.True(change <= 0.001, $"A clear Recipe changes the sky light by {change:P3} of its band 0.");
        Assert.Equal(1, up / shown, 0.1);

        // Half cover, traced in full, then refreshed one direction in 8 a Frame while the wind moves the clouds 150 m,
        // short of the 200 m that restarts their history.
        renderer.ViewPass!.WindSeconds = 0;
        renderer.Wind = new Wind(zone, new double3(1, 0, 0), 10, 0);
        atmosphere.Clouds = clouds with { Coverage = 0.5 };
        scene.Capture(host, settle: 2);
        renderer.AtmospherePass.CloudsEveryPixel = false;
        host.Client.RunFrame();
        renderer.ViewPass.WindSeconds += 7.5;
        var stale = Harmonics();

        // The stale Frame refreshed one direction in 8 and Harmonics runs one more: 6 between, so a longer cycle fails.
        for (var i = 0; i < 6; i++)
        {
            host.Client.RunFrame();
        }

        var amortised = Harmonics();
        renderer.AtmospherePass.CloudsEveryPixel = true;
        var full = Harmonics();
        double Apart(double3[] a, double3[] b) => a.Zip(b, (x, y) => Math.Abs(x.X - y.X) + Math.Abs(x.Y - y.Y) + Math.Abs(x.Z - y.Z)).Sum();
        var (staleApart, amortisedApart) = (Apart(stale, full), Apart(amortised, full));
        TestContext.Current.TestOutputHelper?.WriteLine($"after a 150 m drift the sky light is {staleApart:F4} from a full trace, a cycle later {amortisedApart:F4}");
        Assert.True(staleApart > 0, "The drift left the sky light as it was.");
        Assert.True(amortisedApart <= 0.1 * staleApart, $"A cycle after the drift the sky light is {amortisedApart:F4} from a full trace, from {staleApart:F4}.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // The clouds' own history: while the camera turns 0.3 degrees a Frame and a strong wind carries the clouds 40 m a
    // Frame, the reprojected buffer (one pixel in 16 traced) stays within a small mean error of a full trace of the same
    // Frame. The rest is the resampling's blur over the 16-Frame cycle: 0.08 on the laptop's GPU, where a wrong wind sign
    // gave 0.15 and more and a still camera 0.004.
    [Fact]
    public void Reprojected_clouds_match_a_full_trace_while_the_camera_turns_and_the_wind_blows()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(AtmosphereTests) + " cloud history", folder, new int2(96, 64));
        var renderer = host.Game.Rendering;
        var earth = AtmosphereDesc.Earth;
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var zone = frames.Add(FrameKind.Zone, system, FramePlacement.At(new double3(0, earth.GroundRadius, 0)));
        renderer.Frames = frames;
        var atmosphere = renderer.AddAtmosphere(earth, new UniversePosition(system, default));
        atmosphere.Clouds = CloudRecipe.FairWeather with { Seed = new Seed(3), Coverage = 0.5 };
        renderer.Light = new DirectionalLight(zone, new double3(0.5, 0.8, 0.3), new float3(1), 0.05f);
        renderer.Wind = new Wind(zone, new double3(1, 0, 0.4), 10, 0);
        var camera = new Camera { VerticalFieldOfView = 1.2, Position = new UniversePosition(zone, new double3(0, 2, 0)) };
        renderer.AddView(camera, ViewArea.Full);
        renderer.ViewPass!.WindSeconds = 0;
        using var readback = new CloudReadback(renderer);
        var heading = 0.0;
        for (var i = 0; i < 40; i++)
        {
            heading += 0.3 * Math.PI / 180;
            camera.Orientation = Rotation.About(double3.UnitY, heading) * Rotation.About(double3.UnitX, 0.6);
            renderer.ViewPass.WindSeconds += 2;
            host.Client.RunFrame();
        }

        var reprojected = readback.Transmittances(host);
        renderer.AtmospherePass!.CloudsEveryPixel = true;
        var traced = readback.Transmittances(host);
        var error = reprojected.Zip(traced, (a, b) => Math.Abs(a - b)).Average();
        var cloudy = traced.Count(t => t < 0.5) / (double)traced.Length;
        TestContext.Current.TestOutputHelper?.WriteLine($"mean |T reprojected - T traced| {error:F4}, cloudy share {cloudy:P1}");
        Assert.InRange(cloudy, 0.1, 0.9);
        Assert.True(error < 0.11, $"The reprojected clouds differ from a full trace by {error:F3} in transmittance on average.");

        // Another Atmosphere coming and going re-anchors the clouds' noise, dropping the wind's 800 m of drift: their
        // history restarts on that Frame, so the still camera's clouds match a full trace at once.
        renderer.AtmospherePass.CloudsEveryPixel = false;
        host.Client.RunFrame();
        renderer.RemoveAtmosphere(renderer.AddAtmosphere(earth, new UniversePosition(galaxy, default)));
        var anchored = readback.Transmittances(host);
        renderer.AtmospherePass.CloudsEveryPixel = true;
        var moved = readback.Transmittances(host).Zip(anchored, (a, b) => Math.Abs(a - b)).Average();
        TestContext.Current.TestOutputHelper?.WriteLine($"after a new anchor {moved:F4}");
        Assert.True(moved < 0.02, $"After a new anchor the clouds differ from a full trace by {moved:F3} in transmittance on average.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // An eye that falls 90 m a Frame towards the clouds, as from orbit: the pixels not traced this Frame are as near as a full
    // trace finds them. While they kept the distance of the Frame that traced them, they lay behind the ground at last, and
    // the clouds showed as a grid of dots. The flat layer keeps pixels the same way (#266), on a slower fall too.
    [Theory]
    [InlineData(CloudQuality.High, 90)]
    [InlineData(CloudQuality.Flat, 4)]
    public void Reprojected_clouds_come_as_near_as_a_falling_eye_does(CloudQuality quality, double step)
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(AtmosphereTests) + " cloud fall", folder, new int2(96, 64));
        var renderer = host.Game.Rendering;
        renderer.Settings = renderer.Settings with { Clouds = quality };
        var earth = AtmosphereDesc.Earth;
        var root = new ReferenceFrames().Root;
        var atmosphere = renderer.AddAtmosphere(earth, new UniversePosition(root, new double3(0, -earth.GroundRadius, 0)));
        atmosphere.Clouds = CloudRecipe.FairWeather with { Seed = new Seed(3), Coverage = 0.8 };
        renderer.Light = new DirectionalLight(root, new double3(0.5, 0.8, 0.3), new float3(1), 0.05f);
        var camera = new Camera { VerticalFieldOfView = 1.2, Orientation = Rotation.About(double3.UnitX, -Math.PI / 2) };
        using var readback = new CloudReadback(renderer);
        for (var i = 0; i <= 32; i++)
        {
            camera.Position = new UniversePosition(root, new double3(0, 7_000 - (step * i), 0));
            if (i == 0)
            {
                renderer.AddView(camera, ViewArea.Full);
                renderer.ViewPass!.WindSeconds = 0;
                renderer.AtmospherePass!.FlatFieldSide = FlatFieldSide;
            }

            if (i < 32)
            {
                host.Client.RunFrame();
            }
        }

        var kept = readback.Distances(host);
        renderer.AtmospherePass!.CloudsEveryPixel = true;
        var traced = readback.Distances(host);
        var error = kept.Zip(traced, (a, b) => Math.Abs(a - b)).Average();
        var behind = kept.Average() - traced.Average();
        TestContext.Current.TestOutputHelper?.WriteLine($"mean distance {traced.Average():F0} m, mean error {error:F0} m, {behind:F0} m too far");
        Assert.InRange(behind, -50, 50);
        Assert.True(error < 150, $"The clouds' distance is {error:F0} m from a full trace's on average, with the clouds {traced.Average():F0} m away.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // A still camera's traced pixels send their rays through each of their 3 x 3 Scene Target pixels in turn and blend
    // them (#249, E2), so a buffer pixel holds the average over its footprint, not one ray through its centre: closer to a
    // reference that traces every Scene Target pixel (a host three times the size with every pixel traced, averaged in
    // 3 x 3 blocks) than the same View's centre rays are, after 160 Frames and still after 232, past the blend's ninth
    // visit (the centre rays: 1.01 before E2, 0.19 with it, laptop RTX 3070). Under wind the history drifts and is
    // resampled each Frame, which keeps N10a's written-whole history about 1.3 times the centre rays' distance from the
    // reference (0.060 against 0.046 at about 2 buffer pixels a cycle): within 1.5 times it, at a light breeze, where the
    // blend runs (about half a buffer pixel a cycle), and at that breeze, where it must stop (2.3 times with it on).
    // LocalGpu: 232 Frames are too many for lavapipe.
    [Theory]
    [Trait("Category", "LocalGpu")]
    [InlineData(0.0)]
    [InlineData(0.25)]
    [InlineData(1.0)]
    public void A_still_cameras_clouds_converge_to_the_average_over_each_buffer_pixels_footprint(double windSecondsPerFrame)
    {
        double[][] Clouds(int2 size, bool everyPixel, int[] reads, double windSeconds, out int2 buffer, out double[] centre)
        {
            using var folder = new TemporaryFolder();
            using var host = Start(nameof(AtmosphereTests) + " cloud footprint", folder, size);
            var renderer = host.Game.Rendering;
            var earth = AtmosphereDesc.Earth;
            var universe = new ReferenceFrames();
            var galaxy = universe.Add(FrameKind.Galaxy, universe.Root, FramePlacement.InSector(default, default));
            var system = universe.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
            var zone = universe.Add(FrameKind.Zone, system, FramePlacement.At(new double3(0, earth.GroundRadius, 0)));
            renderer.Frames = universe;
            var atmosphere = renderer.AddAtmosphere(earth, new UniversePosition(system, default));
            atmosphere.Clouds = CloudRecipe.FairWeather with { Seed = new Seed(3), Coverage = 0.5 };
            renderer.Light = new DirectionalLight(zone, new double3(0.5, 0.8, 0.3), new float3(1), 0.05f);
            renderer.Wind = new Wind(zone, new double3(1, 0, 0.4), 10, 0);
            var camera = new Camera { VerticalFieldOfView = 1.2, Orientation = Rotation.About(double3.UnitX, 0.6), Position = new UniversePosition(zone, new double3(0, 2, 0)) };
            renderer.AddView(camera, ViewArea.Full);
            renderer.ViewPass!.WindSeconds = 0;
            using var readback = new CloudReadback(renderer);
            renderer.AtmospherePass!.CloudsEveryPixel = everyPixel;
            var results = new double[reads.Length][];
            var frame = 0;
            for (var r = 0; r < reads.Length; r++)
            {
                for (; frame < reads[r]; frame++)
                {
                    renderer.ViewPass.WindSeconds += windSeconds;
                    host.Client.RunFrame();
                }

                results[r] = readback.Transmittances(host);
                frame++;
            }

            renderer.AtmospherePass.CloudsEveryPixel = true;
            centre = readback.Transmittances(host);
            buffer = renderer.AtmospherePass.CloudBufferSize;
            Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
            return results;
        }

        // The wind's clock moves only between the reads, so each read and the reference see the clouds at one time.
        var still = windSecondsPerFrame == 0;
        var reads = still ? (int[])[160, 232] : [160];
        var converged = Clouds(new int2(96, 64), everyPixel: false, reads, windSecondsPerFrame, out var size, out var centred);
        var fine = Clouds(new int2(288, 192), everyPixel: true, still ? [0] : [160], windSecondsPerFrame, out var fineSize, out _)[0];

        for (var r = 0; r < reads.Length; r++)
        {
            double blended = 0;
            double centres = 0;
            var count = 0;
            for (var y = 0; y < fineSize.Y / 3; y++)
            {
                for (var x = 0; x < size.X; x++)
                {
                    var reference = 0.0;
                    for (var j = 0; j < 3; j++)
                    {
                        for (var i = 0; i < 3; i++)
                        {
                            reference += fine[(((3 * y) + j) * fineSize.X) + (3 * x) + i] / 9;
                        }
                    }

                    blended += Math.Abs(converged[r][(y * size.X) + x] - reference);
                    centres += Math.Abs(centred[(y * size.X) + x] - reference);
                    count++;
                }
            }

            blended /= count;
            centres /= count;
            TestContext.Current.TestOutputHelper?.WriteLine($"wind {windSecondsPerFrame} s a Frame, Frame {reads[r]}: mean |T - footprint average| blended {blended:F4}, centre rays {centres:F4}");
            Assert.True(
                still ? blended < centres * 0.5 : blended < centres * 1.5,
                $"After {reads[r]} Frames at {windSecondsPerFrame} wind seconds a Frame the clouds are {blended:F4} from their footprints' average, the centre rays {centres:F4}.");
        }
    }

    // Slice 21's moonlit pixel: level grey ground straight below the camera, under a full moon 30 degrees up with the sun
    // 30 degrees down, so the moon is the one light and casts the shadows. The ground shows albedo / π times the moon's
    // light on level ground after the air's transmittance, plus the night floor (0.002 lux), within 10%: the sky's own
    // light is nil this far past dusk, and specular, from a moon well off the mirror direction, adds little. Before the moon
    // is there nothing casts, so no caster is drawn; once it is, the shadows are back.
    [Fact]
    public void A_moonlit_pixel_shows_the_moons_light_through_the_air_within_ten_percent()
    {
        using var folder = new TemporaryFolder();
        var size = new int2(64, 64);
        using var host = Start(nameof(AtmosphereTests) + " moonlit", folder, size);
        var renderer = host.Game.Rendering;
        var earth = AtmosphereDesc.Earth;
        var (zone, atmosphere) = EarthZone(renderer, earth);
        var altitude = Math.PI / 6;
        renderer.Light = new DirectionalLight(zone, new double3(-Math.Cos(altitude), -Math.Sin(altitude), 0), new float3(1), 0.05f);
        var moon = new SkyMoon(zone, new double3(Math.Cos(altitude), Math.Sin(altitude), 0), 0.0045);
        renderer.Exposure = new Exposure(-4);
        var (vertices, indices) = ViewTests.Cube();
        var ground = renderer.AddMesh(renderer.CreateMesh(vertices, indices), new UniversePosition(zone, new double3(0, -10, 0)));
        ground.Scale = 20;
        ground.Albedo = new float3(0.5f);
        renderer.AddView(new Camera { Orientation = Rotation.About(double3.UnitX, -Math.PI / 2), Position = new UniversePosition(zone, new double3(0, 3, 0)) });
        using var readback = new SceneReadback(renderer, size);
        readback.Capture(host);
        Assert.Equal(0, renderer.DrawCounts.ShadowInstances);
        renderer.SkyObjects.Moon = moon;
        readback.Capture(host);
        Assert.True(renderer.DrawCounts.ShadowInstances > 0, "The moon is up and no caster was drawn.");
        var shown = AtmosphereReference.Luminance(readback.Mean(size.X / 2, size.Y / 2)) / renderer.Exposure.Scale;

        // The moon's light above the air (full: phase 0, so no earthshine), then through the air from 3 m up.
        var top = SkyObjectLight.MoonIlluminance(atmosphere.SunIlluminance, moon.Albedo, moon.AngularRadius, 0) * renderer.SkyObjects.Brightness.Moonlight;
        var through = AtmosphereReference.Luminance(Transmittance(earth, earth.GroundRadius + 3, Math.Sin(altitude)));
        var level = (top * through * Math.Sin(altitude)) + (AtmospherePass.NightFloor * renderer.SkyObjects.Brightness.Airglow);
        var expected = 0.5 / Math.PI * level;
        TestContext.Current.TestOutputHelper?.WriteLine($"moonlit ground: {shown:E3} cd/m², expected {expected:E3} ({top:F4} lux above the air, {through:F3} through it)");
        Assert.Equal(1, shown / expected, 0.1);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // A torch over level grey ground on a night with nothing else: albedo / π times candela over the distance squared, by the
    // angle it falls at, within 10%, though 80 faint lights are there too, more than a View takes. Out of its reach, or behind
    // its cone, or with every light gone, the ground is as dark as before it; and it is in the shadow of a block between them.
    [Fact]
    public void A_pixel_lit_by_a_local_light_shows_its_candela_by_distance_and_angle_within_ten_percent()
    {
        using var folder = new TemporaryFolder();
        var size = new int2(64, 64);
        using var host = Start(nameof(AtmosphereTests) + " torch", folder, size);
        var renderer = host.Game.Rendering;
        var (zone, _) = EarthZone(renderer, AtmosphereDesc.Earth);
        renderer.Light = new DirectionalLight(zone, new double3(0, -1, 0), new float3(1), 0.05f);
        renderer.Exposure = new Exposure(4);
        var (vertices, indices) = ViewTests.Cube();
        var ground = renderer.AddMesh(renderer.CreateMesh(vertices, indices), new UniversePosition(zone, new double3(0, -10, 0)));
        ground.Scale = 20;
        ground.Albedo = new float3(0.5f);
        renderer.AddView(new Camera { Orientation = Rotation.About(double3.UnitX, -Math.PI / 2), Position = new UniversePosition(zone, new double3(0, 3, 0)) });
        using var readback = new SceneReadback(renderer, size);
        var dark = Shown();

        var faint = new LocalLight[80];
        for (var i = 0; i < faint.Length; i++)
        {
            faint[i] = renderer.AddLight(new UniversePosition(zone, new double3(6 + (0.05 * i), 1, 5)));
            faint[i].Candela = 1e-6;
        }

        var torch = renderer.AddLight(new UniversePosition(zone, new double3(1, 2, 0)));
        (torch.Candela, torch.Reach) = (10, 20);
        var lit = Shown();
        var expected = 0.5 / Math.PI * 10 * (2 / Math.Sqrt(5)) / 5;
        TestContext.Current.TestOutputHelper?.WriteLine($"torchlit ground: {lit:E3} cd/m², expected {expected:E3}, {dark:E3} without it");
        Assert.Equal(1, (lit - dark) / expected, 0.1);

        // Seen from a night, where its colour is held: near the torch coal stays as much darker than bark as it is, and what is paler
        // than dark soil is pressed together. Between them it goes over without a step. The darkest gains a little less, by the sheen
        // every surface has.
        renderer.Exposure = new Exposure(-6);
        var (before, rises) = (0.0, new List<double>());
        foreach (var albedo in (float[])[0.01f, 0.02f, 0.04f, 0.08f, 0.16f, 0.32f])
        {
            ground.Albedo = new float3(albedo);
            var held = Shown();
            rises.Add(held / before);
            before = held;
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"twice as pale shows as many times brighter: {string.Join(", ", rises.Skip(1).Select(r => r.ToString("F2", CultureInfo.InvariantCulture)))}");
        Assert.InRange(rises[1], 1.75, 2.05);
        Assert.InRange(rises[^1], 1.1, 1.3);
        Assert.All(rises.Skip(3).Zip(rises.Skip(2)), pair => Assert.True(pair.First < pair.Second, "A paler surface gains more than a darker one."));
        (ground.Albedo, renderer.Exposure) = (new float3(0.5f), new Exposure(4));

        // A block halfway between the torch and the ground takes its light, from whichever side it comes; one beside the way
        // takes none.
        renderer.ViewPass!.LocalShadowOverride = new LocalShadowSettings(1, 256, 4, OnlyStanding: false, Faces: 6, CasterLevels: false, FadeSeconds: 0);
        var block = renderer.AddMesh(renderer.CreateMesh(vertices, indices), new UniversePosition(zone, new double3(0, 50, 0)));
        block.Scale = 0.3f;
        foreach (var at in (double3[])[new(1, 2, 0.8), new(2, 0.9, 0), new(-2, 0.9, 0), new(0, 0.9, 2), new(0, 0.9, -2)])
        {
            torch.Position = new UniversePosition(zone, at);
            block.Position = new UniversePosition(zone, new double3(0, 50, 0));
            var open = Shown() - dark;
            block.Position = new UniversePosition(zone, at * 0.5);
            var shaded = Shown() - dark;
            block.Position = new UniversePosition(zone, (at * 0.5) + new double3(0, 1, 0));
            var beside = Shown() - dark;
            TestContext.Current.TestOutputHelper?.WriteLine($"torch at {at}: {open:E3} open, {shaded:E3} behind the block, {beside:E3} beside it");
            Assert.InRange(shaded, -1e-3 * open, 0.02 * open);
            Assert.InRange(beside, 0.97 * open, 1.03 * open);
        }

        Assert.True(renderer.RemoveMesh(block));
        torch.Position = new UniversePosition(zone, new double3(1, 2, 0));
        torch.Reach = 2;
        Assert.InRange(Shown() - dark, -1e-4 * expected, 1e-4 * expected);
        (torch.Reach, torch.Cone) = (20, new LightCone(new double3(0, 1, 0), 0.3, 0.6));
        Assert.InRange(Shown() - dark, -1e-4 * expected, 1e-4 * expected);

        // A lamp with a beam instead, turned at the ground: as bright inside its beam as a light all around.
        torch.Cone = new LightCone(new double3(-1, -2, 0), 0.3, 0.6);
        Assert.Equal(1, (Shown() - dark) / (lit - dark), 0.02);
        torch.Cone = null;
        Assert.True(renderer.RemoveLight(torch));
        foreach (var light in faint)
        {
            Assert.True(renderer.RemoveLight(light));
        }

        Assert.Equal(dark, Shown(), 1e-9);

        // An Effect's light that shines upwards alone, as coals do, leaves the ground beneath it dark.
        foreach (var cone in (float[])[0, 1.5f])
        {
            var recipe = new EffectRecipe
            {
                Parts = [new("unseen") { Births = Births.Lasting(1) }],
                Lights = [new(Candela: 10, Reach: 20) { Height = 1, Cone = cone, CastsShadows = false }],
            };
            var coals = renderer.AddEffect(recipe, new UniversePosition(zone, new double3(0, 0, 0)));
            coals.Up = new double3(0, 1, 0);
            Assert.InRange((Shown() - dark) / (0.5 / Math.PI * 10), cone > 0 ? -1e-6 : 0.9, cone > 0 ? 1e-6 : 1.1);
            Assert.True(renderer.RemoveEffect(coals));
        }

        Assert.Equal(dark, Shown(), 1e-9);

        // A plate that glows by itself shows its cd/m² where the picture is exposed for it, and what it is changed to while it is drawn.
        // Seen from a night it is held as a flame is, so ten times the glow shows hardly brighter and stays red:
        // unheld it would run to white.
        var embers = new Material { BaseColor = new float4(0, 0, 0, 1), Metallic = 1, Emissive = Red(1) };
        var plate = renderer.AddMesh(renderer.CreateMesh(vertices, indices, [], embers), new UniversePosition(zone, new double3(0, 0, 0)));
        Assert.Equal(1, Shown(), 0.03);
        embers.Emissive = Red(0.5f);
        Assert.Equal(0.5, Shown(), 0.015);
        renderer.Exposure = new Exposure(-6);
        embers.Emissive = Red(10);
        var ten = Shown();
        embers.Emissive = Red(100);
        var hundred = Shown();
        TestContext.Current.TestOutputHelper?.WriteLine($"10 and 100 cd/m² from the dark: held to {ten:E3} and {hundred:E3}");
        Assert.InRange(hundred / ten, 1.1, 1.5);
        embers.Emissive = default;
        Assert.InRange(Shown(), 0, dark);
        Assert.True(renderer.RemoveMesh(plate));
        renderer.Exposure = new Exposure(4);

        // A lamp on the other side of the planet, or one that is out, doesn't touch the exposure of the night here, though
        // it is the darkest a night can be; the torch does.
        renderer.AutoExposure = new AutoExposure { MinEv100 = -30, LightAdaptationSpeed = 1e6, DarkAdaptationSpeed = 1e6 };
        var night = Metered();
        Assert.True(night < -5, $"The dark ground is metered at EV {night:F2}, no night.");
        var far = renderer.AddLight(new UniversePosition(zone, new double3(0, -12_000_000, 0)));
        far.Candela = 1e6;
        var off = renderer.AddLight(new UniversePosition(zone, new double3(1, 2, 0)));
        off.Candela = 0;
        Assert.Equal(night, Metered(), 0.02);
        off.Candela = 10;
        Assert.True(Metered() > night + 5, "The torch lights the ground and the exposure stayed as it was.");
        Assert.Throws<ArgumentOutOfRangeException>(() => off.Color = new float3(1, float.NaN, 0));
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);

        double Metered()
        {
            for (var i = 0; i < 16; i++)
            {
                host.Advance(TimeSpan.FromSeconds(0.1));
                host.Client.RunFrame();
            }

            TestContext.Current.TestOutputHelper?.WriteLine($"metered: EV {renderer.Exposure.Ev100:F2}");
            return renderer.Exposure.Ev100;
        }

        double Shown()
        {
            readback.Capture(host);
            return AtmosphereReference.Luminance(readback.Mean(size.X / 2, size.Y / 2)) / renderer.Exposure.Scale;
        }

        // The colour of coals, this many cd/m² bright.
        static float3 Red(float luminance) => new float3(1, 0.15f, 0) * (luminance / (0.2126f + (0.7152f * 0.15f)));
    }

    // An Effect in the picture: what glows shows its cd/m² in the middle and adds to what is behind it; what hides does; a wall before
    // it hides it; a torch lights a puff at night by its candela and distance. With TAA, at half the Render Scale and in Anime too it draws without a validation error, and once it
    // is over the picture is the one before it.
    [Fact]
    public void An_Effect_glows_hides_and_takes_the_light_that_is_there()
    {
        using var folder = new TemporaryFolder();
        var size = new int2(64, 64);
        using var host = Start(nameof(AtmosphereTests) + " effects", folder, size);
        var renderer = host.Game.Rendering;
        var (zone, atmosphere) = EarthZone(renderer, AtmosphereDesc.Earth);
        renderer.Light = new DirectionalLight(zone, new double3(0, -1, 0), new float3(1), 0.05f);
        renderer.Exposure = new Exposure(-2);
        var (vertices, indices) = ViewTests.Cube();
        var cube = renderer.CreateMesh(vertices, indices);
        var wall = renderer.AddMesh(cube, new UniversePosition(zone, new double3(0, 0, -20)));
        (wall.Scale, wall.Albedo) = (10, new float3(0.5f));
        var view = renderer.AddView(new Camera { Position = new UniversePosition(zone, default) });
        using var readback = new SceneReadback(renderer, size);
        var empty = Shown();

        // Round, 4 m across and 5 m off, and dim: what glows brighter against its surroundings holds its colour instead of its light.
        var place = new UniversePosition(zone, new double3(0, 0, -5));
        var glowing = new EffectRecipe { Parts = [new("light") { Births = Births.Lasting(1), Image = EffectImage.Dot, Width = 4, Glow = Glow.Of(new(1, 1, 1), 0.015) }] };
        var glow = renderer.AddEffect(glowing, place);
        Assert.Equal(1, (Shown() - empty) / 0.015, 0.05);
        glow.Position = new UniversePosition(zone, new double3(0, 0, -20));
        Assert.Equal(empty, Shown(), 1e-6);
        Assert.True(renderer.RemoveEffect(glow));
        Assert.False(renderer.RemoveEffect(glow));

        // A crowd of puffs is as good as solid: it hides a bright wall, and a torch a metre before it lights it like a white wall, or up
        // to twice that where its light goes on through the edges.
        var solid = new EffectRecipe
        {
            Parts = [new("fog") { Births = Births.Lasting(40), From = BirthPlace.Disc(0.3), Width = 1.5, Opacity = 0.9 }],
        };
        var lamp = renderer.AddLight(new UniversePosition(zone, new double3(0, 0, -14)));
        (lamp.Candela, lamp.Reach) = (1_000, 4);
        var bright = Shown();
        Assert.True(bright > 10 * empty, "The lamp lights no wall.");
        var fog = renderer.AddEffect(solid, place);
        var hidden = Shown();
        Assert.True(hidden < 0.1 * bright, $"The puffs show {hidden}, the wall behind them {bright}.");
        lamp.Candela = 0;
        var dark = Shown();
        var torch = renderer.AddLight(new UniversePosition(zone, new double3(0, 0, -3)));
        (torch.Candela, torch.Reach) = (0.04, 20);
        var white = 0.04 / Math.PI / 4;
        var lit = Shown() - dark;
        TestContext.Current.TestOutputHelper?.WriteLine($"empty {empty:E3}, wall {bright:E3}, hidden {hidden:E3}, dark {dark:E3}, lit {lit:E3} of a white wall's {white:E3} cd/m²");
        Assert.InRange(lit / white, 0.4, 2);

        var changed = false;
        atmosphere.Mist = new MistLayer(0.01, 30, 0);
        foreach (var (anime, taa, scale) in ((bool, bool, float)[])[(false, true, 1), (true, true, 0.5f), (true, false, 1)])
        {
            view.ShadingPreset = anime ? ShadingPreset.Anime : ShadingPreset.Photoreal;
            renderer.Settings = renderer.Settings with { TemporalAa = taa, RenderScale = scale, Effects = anime ? EffectQuality.Low : EffectQuality.Ultra, Mist = anime ? MistQuality.Off : MistQuality.Medium };
            host.Client.RunFrame();
            host.Client.RunFrame();
            changed |= renderer.Plan.Passes.Any(p => p.Pass.Name == "taa" && p.Uses.Any(u => u.Resource == renderer.FleetingMask.Target));
        }

        Assert.True(changed, "TAA doesn't read the Effects' share.");
        atmosphere.Mist = null;
        view.ShadingPreset = ShadingPreset.Photoreal;
        renderer.Settings = renderer.Settings with { TemporalAa = false, RenderScale = 1, Mist = MistQuality.Off };
        renderer.RemoveLight(torch);
        renderer.RemoveLight(lamp);
        fog.Stop();
        for (var i = 0; i < 30; i++)
        {
            host.Advance(TimeSpan.FromSeconds(0.1));
            host.Client.RunFrame();
        }

        Assert.True(fog.IsOver);
        Assert.Equal(empty, Shown(), 1e-6);

        // A flame shines in the dark, and however it wavers it never darkens the lit wall behind it.
        var fire = renderer.AddEffect(EffectRecipes.Campfire(2) with { Lights = [] }, new UniversePosition(zone, new double3(0, -0.6, -5)));
        var inTheDark = Dimmest();
        lamp = renderer.AddLight(new UniversePosition(zone, new double3(0, 0, -14)));
        (lamp.Candela, lamp.Reach) = (1_000, 4);
        var beforeTheWall = Dimmest();
        TestContext.Current.TestOutputHelper?.WriteLine($"a flame's dimmest moment: {inTheDark:E3} in the dark, {beforeTheWall:E3} before the wall of {bright:E3} cd/m²");
        Assert.True(inTheDark > 10 * empty, "The flame doesn't show.");
        Assert.True(beforeTheWall > 0.98 * bright, "The flame darkens the wall.");
        Assert.True(renderer.RemoveEffect(fire));
        renderer.RemoveLight(lamp);
        Assert.Equal(empty, Shown(), 1e-6);

        // One that leans away from the eye goes into a block with its tip, and its foot still shows before it.
        var block = renderer.AddMesh(cube, new UniversePosition(zone, new double3(0, 0, -7.7)));
        (block.Scale, block.Albedo) = (4, new float3(0.05f));
        var leaning = renderer.AddEffect(
            new EffectRecipe { Parts = [new("flame") { Births = Births.Lasting(1), Image = EffectImage.Flame, Width = 1, Height = 2, Motion = new() { Speed = 1 }, Glow = Glow.Body(1_850, 2_000) }] },
            new UniversePosition(zone, new double3(0, 0.18, -5)));
        leaning.Way = new double3(0, 0.2, -1);
        var foot = Dimmest();
        TestContext.Current.TestOutputHelper?.WriteLine($"the foot of a leaning flame: {foot:E3} cd/m²");
        Assert.True(foot > 10 * empty, "The block hides the foot of a flame that stands before it.");
        Assert.True(renderer.RemoveEffect(leaning) && renderer.RemoveMesh(block));
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);

        double Shown()
        {
            readback.Capture(host);
            return AtmosphereReference.Luminance(readback.Mean(size.X / 2, size.Y / 2)) / renderer.Exposure.Scale;
        }

        double Dimmest()
        {
            var least = double.MaxValue;
            for (var i = 0; i < 8; i++)
            {
                host.Advance(TimeSpan.FromSeconds(0.13));
                host.Client.RunFrame();
                least = Math.Min(least, Shown());
            }

            return least;
        }
    }

    // The carried-over Aerial Perspective test: black and white patches at 1, 8 and 64 km and a pair 100 m out, all
    // facing the camera's way and sunlit alike from behind it. A white patch less its black twin is the near pair's
    // difference times the transmittance; the black one is the near black's light times the transmittance plus the
    // in-scattered light. Both match AtmosphereReference's march along the patch's ray, read between slices as the
    // composite reads them: in-scatter within 5% and transmittance within 0.02 (measured on the RTX 5090: in-scatter
    // within 1%). Terrain and meshes share the composite, which reads only depth. From 400 km straight above, past the Aerial
    // Perspective's reach, a black patch and a glowing one show the reference's sky-view table and the air's transmittance.
    [Fact]
    public void Aerial_Perspective_on_black_and_white_patches_matches_the_reference_at_1_8_and_64_km()
    {
        using var folder = new TemporaryFolder();
        var size = new int2(256, 128);
        using var host = Start(nameof(AtmosphereTests) + " aerial", folder, size);
        var renderer = host.Game.Rendering;
        var earth = AtmosphereDesc.Earth;
        var (zone, atmosphere) = EarthZone(renderer, earth);
        var sun = new double3(0, 0.6, 0.8);
        renderer.Light = new DirectionalLight(zone, sun, new float3(1), 0.05f);
        renderer.Exposure = new Exposure(13);
        var camera = new Camera { VerticalFieldOfView = 0.2, Position = new UniversePosition(zone, new double3(0, 2, 0)) };
        renderer.AddView(camera);

        // Pairs on headings 6 degrees apart, black left and white right, cubes 0.05 rad across standing on the plane.
        var (vertices, indices) = ViewTests.Cube();
        var cube = renderer.CreateMesh(vertices, indices);
        double[] distances = [100, 1_000, 8_000, 64_000];
        double[] headings = [-9, -3, 3, 9];
        var faces = new double3[distances.Length * 2];
        for (var p = 0; p < distances.Length; p++)
        {
            for (var s = 0; s < 2; s++)
            {
                var heading = (headings[p] + (s == 0 ? -1.5 : 1.5)) * Math.PI / 180;
                var edge = distances[p] * 0.05;
                var centre = new double3(distances[p] * Math.Sin(heading), edge / 2, -distances[p] * Math.Cos(heading));
                var patch = renderer.AddMesh(cube, new UniversePosition(zone, centre));
                patch.Scale = edge;
                patch.Albedo = new float3(s);
                faces[(p * 2) + s] = centre + new double3(0, -2, edge / 2);
            }
        }

        using var readback = new SceneReadback(renderer, size);
        readback.Capture(host);
        var projection = new CameraView(camera, size.X / (double)size.Y).Projection;
        var shown = new double[faces.Length];
        for (var f = 0; f < faces.Length; f++)
        {
            var d = faces[f];
            var x = (int)(((projection.X * d.X / -d.Z) + 1) / 2 * size.X);
            var y = (int)(((-projection.Y * d.Y / -d.Z) + 1) / 2 * size.Y);
            shown[f] = AtmosphereReference.Luminance(readback.Mean(x, y));
        }

        // The reference along each face's ray, in the viewer's local axes: z up, x towards the sun.
        var transmittance = new double3[AtmosphereReference.TransmittanceWidth * AtmosphereReference.TransmittanceHeight];
        var multiScattering = new double3[AtmosphereReference.MultiScatteringSize * AtmosphereReference.MultiScatteringSize];
        AtmosphereReference.Transmittance(earth, transmittance);
        AtmosphereReference.MultiScattering(earth, transmittance, multiScattering);
        var light = new double3[AtmosphereReference.AerialPerspectiveSlices];
        var through = new double3[AtmosphereReference.AerialPerspectiveSlices];
        (double InScatter, double Transmittance) Reference(double3 face)
        {
            var distance = Math.Sqrt(Dot(face, face));
            var ray = face * (1 / distance);
            AtmosphereReference.AerialPerspective(
                earth, transmittance, multiScattering, earth.GroundRadius + 2, new double3(ray.Z, ray.X, ray.Y), sun.Y, atmosphere.SunIlluminance * renderer.Exposure.Scale, light, through);
            var slice = (Math.Sqrt(distance / AtmosphereReference.AerialPerspectiveDistance) * AtmosphereReference.AerialPerspectiveSlices) - 0.5;
            var k = Math.Clamp((int)slice, 0, AtmosphereReference.AerialPerspectiveSlices - 2);
            var t = Math.Clamp(slice - k, 0, 1);
            return ((AtmosphereReference.Luminance(light[k]) * (1 - t)) + (AtmosphereReference.Luminance(light[k + 1]) * t), (Mean(through[k]) * (1 - t)) + (Mean(through[k + 1]) * t));
        }

        var (nearLight, nearThrough) = Reference(faces[0]);
        var black = (shown[0] - nearLight) / nearThrough;
        var difference = (shown[1] - shown[0]) / nearThrough;
        var rows = new List<(double Light, double ExpectedLight, double Through, double ExpectedThrough)>();
        for (var p = 1; p < distances.Length; p++)
        {
            var (expectedLight, expectedThrough) = Reference(faces[p * 2]);
            var measuredThrough = (shown[(p * 2) + 1] - shown[p * 2]) / difference;
            rows.Add((shown[p * 2] - (black * measuredThrough), expectedLight, measuredThrough, expectedThrough));
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"{distances[p] / 1000} km: in-scatter {rows[^1].Light:F3} against {expectedLight:F3}, transmittance {measuredThrough:F3} against {expectedThrough:F3}");
        }

        Assert.All(rows, row => Assert.Equal(1, row.Light / row.ExpectedLight, 0.05));
        Assert.All(rows, row => Assert.Equal(row.ExpectedThrough, row.Through, 0.02));

        // From orbit: two patches 400 m across with their tops on the ground, 600 m apart, the second giving its own light, too
        // little for its colour to be held. A black metal reflects nothing.
        const double Height = 400_000;
        const double Glow = 500;
        for (var s = 0; s < 2; s++)
        {
            var glowing = new Material { BaseColor = new float4(0, 0, 0, 1), Metallic = 1, Emissive = new float3((float)(s * Glow)) };
            var patch = renderer.AddMesh(renderer.CreateMesh(vertices, indices, [], glowing), new UniversePosition(zone, new double3((s * 600) - 300, -200, 0)));
            patch.Scale = 400;
        }

        camera.Position = new UniversePosition(zone, new double3(0, Height, 0));
        camera.Orientation = Rotation.About(double3.UnitX, -Math.PI / 2);
        camera.VerticalFieldOfView = 0.003;
        readback.Capture(host);
        var pixels = size.Y / (2 * Math.Tan(camera.VerticalFieldOfView / 2) * Height);
        var (dark, bright) = (Seen(-300), Seen(300));
        double Seen(double x) => AtmosphereReference.Luminance(readback.Mean((int)((size.X / 2) + (x * pixels)), size.Y / 2));
        var sky = new double3[AtmosphereReference.SkyViewWidth * AtmosphereReference.SkyViewHeight];
        AtmosphereReference.SkyView(earth, transmittance, multiScattering, earth.GroundRadius + Height, sun.Y, atmosphere.SunIlluminance * renderer.Exposure.Scale, sky);
        var haze = AtmosphereReference.Luminance(AtmosphereReference.SampleSkyView(earth, sky, earth.GroundRadius + Height, -1, 1));
        var clear = Mean(Transmittance(earth, earth.GroundRadius, 1));
        var passed = (bright - dark) / (Glow * renderer.Exposure.Scale);
        TestContext.Current.TestOutputHelper?.WriteLine($"400 km: in-scatter {dark:F3} against {haze:F3}, transmittance {passed:F3} against {clear:F3}");
        Assert.Equal(1, dark / haze, 0.05);
        Assert.Equal(clear, passed, 0.02);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // Slice 21's occlusion: under a flat sky light and no direct light, the ground 15 cm from a block's foot, seen from
    // 2 m up and 4 m back, is darker than open ground with ambient occlusion on and alike with it off. GTAO reads the
    // same Frame's pre-pass (N1b), so in the very Frame the block moves 2.5 m west, its new crease is as dark as once
    // settled. The ground beneath a closed beech crown's full cover sees its measured floor light, 0.013 of the open sky
    // (Hagemeier and Leuschner 2019), within 0.001: the measured light holds its own bounces, so GTAO's multi-bounce at the
    // ground's albedo of 0.5 does not lift it (N9c).
    [Fact]
    public void Ambient_occlusion_and_a_canopy_shade_the_ground_from_the_sky()
    {
        using var folder = new TemporaryFolder();
        var size = new int2(256, 256);
        using var host = Start(nameof(AtmosphereTests) + " occlusion", folder, size);
        var renderer = host.Game.Rendering;
        var zone = new ReferenceFrames().Root;
        renderer.Light = new DirectionalLight(zone, new double3(0, -1, 0), new float3(1), 1f);
        renderer.Exposure = new Exposure(0);
        var (vertices, indices) = ViewTests.Cube();
        var cube = renderer.CreateMesh(vertices, indices);
        var ground = renderer.AddMesh(cube, new UniversePosition(zone, new double3(0, -100, 0)));
        ground.Scale = 200;
        ground.Albedo = new float3(0.5f);
        var block = renderer.AddMesh(cube, new UniversePosition(zone, new double3(0, 1, -2)));
        block.Scale = 2;

        // One crown 20 m across with its top 10 m up, 60 m east, on a body whose centre is 6,400 km down: a closed beech
        // stand's, which lets 1.3% of the sky through.
        const double Radius = 6_400_000;
        const float Beech = 0.013f;
        var canopy = renderer.AddCanopy(new UniversePosition(zone, new double3(0, -Radius, 0)), [new CanopyShape(20, 10, Beech)]);
        // A Node without trees first, as a forest's edge places one: it has nothing to draw (M3 slice 23 crashed on it).
        canopy.PlaceCrowns(new NodeId(1, 0, 0, 0), new double3(0, Radius, 0), []);
        canopy.PlaceCrowns(new NodeId(0, 0, 0, 0), new double3(0, Radius, 0), [new CanopyCrown(new float3(60, 10, 0), 20, Beech)]);

        const double Pitch = -0.4;
        var camera = new Camera { Orientation = Rotation.About(double3.UnitX, Pitch), Position = new UniversePosition(zone, new double3(0, 2, 3)) };
        renderer.AddView(camera);
        using var readback = new SceneReadback(renderer, size);
        var projection = new CameraView(camera, 1).Projection;
        double At(double x, double z)
        {
            var eye = camera.Position.Offset;
            var (dx, dy, dz) = (x - eye.X, -eye.Y, z - eye.Z);
            var (vy, vz) = ((dy * Math.Cos(Pitch)) + (dz * Math.Sin(Pitch)), (-dy * Math.Sin(Pitch)) + (dz * Math.Cos(Pitch)));
            var pixel = new int2((int)(((projection.X * dx / -vz) + 1) / 2 * size.X), (int)(((-projection.Y * vy / -vz) + 1) / 2 * size.Y));
            return AtmosphereReference.Luminance(readback.Mean(pixel.X, pixel.Y));
        }

        readback.Capture(host);
        var (open, crease) = (At(-2.5, -0.85), At(0, -0.85));
        block.Position = new UniversePosition(zone, new double3(-2.5, 1, -2));
        readback.Capture(host, settle: 0);
        var (movedOpen, movedCrease) = (At(0, -0.85), At(-2.5, -0.85));
        readback.Capture(host);
        var (settledOpen, settledCrease) = (At(0, -0.85), At(-2.5, -0.85));
        renderer.Settings = renderer.Settings with { AmbientOcclusion = OcclusionQuality.Off };
        readback.Capture(host);
        var (openOff, creaseOff) = (At(-2.5, -0.85), At(0, -0.85));
        camera.Position = new UniversePosition(zone, new double3(60, 2, 3));
        readback.Capture(host);
        var covered = At(60, -0.85);

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"crease {crease / open:F3} of open ground with occlusion; moved, {movedCrease / movedOpen:F3} in its first Frame and "
            + $"{settledCrease / settledOpen:F3} settled; {creaseOff / openOff:F3} without; under the crown {covered / openOff:F3}");
        Assert.InRange(crease / open, 0.3, 0.9);
        Assert.Equal(settledCrease / settledOpen, movedCrease / movedOpen, 0.02);
        Assert.Equal(1, creaseOff / openOff, 0.02);
        Assert.Equal(Beech, covered / openOff, 0.001);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // Mist lights up the air before a black wall 30 m off, and where a block keeps the sun out of that air, it stays darker:
    // a shaft's edge. With TAA, whose Frames each sample other points of the air and blend with the last grid, it settles at
    // the same light. Without a layer the pass leaves the picture as it is. Switched off it leaves the plan and gives its
    // grids' memory back, and it comes back for a second View at another size without a validation error.
    [Fact]
    public void Mist_lights_the_air_and_a_blocks_shadow_shows_in_it()
    {
        using var folder = new TemporaryFolder();
        var size = new int2(128, 128);
        using var host = Start(nameof(AtmosphereTests) + " mist", folder, size);
        var renderer = host.Game.Rendering;
        var (zone, atmosphere) = EarthZone(renderer, AtmosphereDesc.Earth);
        renderer.Light = new DirectionalLight(zone, new double3(Math.Cos(0.6), Math.Sin(0.6), 0), new float3(1), 0.1f);
        renderer.Exposure = new Exposure(12);
        renderer.Settings = renderer.Settings with { Mist = MistQuality.Medium };
        var (vertices, indices) = ViewTests.Cube();
        var cube = renderer.CreateMesh(vertices, indices);
        var wall = renderer.AddMesh(cube, new UniversePosition(zone, new double3(0, 0, -80)));
        wall.Scale = 100;
        wall.Albedo = default;
        var block = renderer.AddMesh(cube, new UniversePosition(zone, new double3(16, 13, -15)));
        block.Scale = 26;
        renderer.AddView(new Camera { Position = new UniversePosition(zone, new double3(0, 4, 0)) });
        using var readback = new SceneReadback(renderer, size);
        double Air()
        {
            readback.Capture(host);
            return AtmosphereReference.Luminance(readback.Mean(size.X / 2, size.Y / 2));
        }

        var none = Air();
        atmosphere.Mist = new MistLayer(0, 30, 0);
        var empty = Air();
        atmosphere.Mist = new MistLayer(0.03, 30, 0);
        var shaded = Air();
        renderer.Settings = renderer.Settings with { TemporalAa = true };
        var followed = Air();
        renderer.Settings = renderer.Settings with { TemporalAa = false };
        block.Position = new UniversePosition(zone, new double3(0, 13, 200));
        var lit = Air();

        // The Render Scale changes the depth target's size while the mist is off, and a View joins as it comes back.
        var held = Allocated(renderer.Gpu);
        renderer.Settings = renderer.Settings with { Mist = MistQuality.Off };
        host.Client.RunFrame();
        const long Grids = 4L * 160 * 90 * 64 * 8;
        Assert.True(held - Allocated(renderer.Gpu) >= Grids, $"Switched off, the mist gave {held - Allocated(renderer.Gpu)} bytes back, not its grids' {Grids}.");
        Assert.DoesNotContain(renderer.Plan.Passes, p => p.Pass.Name.StartsWith("mist", StringComparison.Ordinal));
        renderer.Settings = renderer.Settings with { TemporalAa = true, RenderScale = 0.5f };
        host.Client.RunFrame();
        renderer.AddView(new Camera { Position = new UniversePosition(zone, new double3(0, 4, 0)) }).Area = ViewArea.RightHalf;
        renderer.Settings = renderer.Settings with { Mist = MistQuality.High };
        host.Client.RunFrame();
        host.Client.RunFrame();
        Assert.Contains(renderer.Plan.Passes, p => p.Pass.Name == "mist");

        TestContext.Current.TestOutputHelper?.WriteLine($"before the wall {none:F4} without mist, {lit:F4} in the sun, {shaded:F4} in the block's shadow, {followed:F4} there with TAA");
        Assert.Equal(none, empty);
        Assert.True(shaded > 2 * none, $"In the shadow the sky lights the mist to {shaded}, against {none} without it.");
        Assert.True(shaded < 0.8 * lit, $"The mist shows {shaded} in the block's shadow and {lit} in the sun: no shaft.");
        Assert.InRange(followed / shaded, 0.9, 1.1);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // A lamp glows in the mist of a dark night: before a black wall, on a line that passes it 3 m off, the air shows what it scatters of the
    // lamp's light, by strength, distance and angle, within 5%. A block beside the lamp takes the light from the air behind it: a dark
    // shaft, and a lamp with a beam glows only in it. Seen by an eye set for the night the glow is held as the lit ground is. A layer may take twice the light or none, and a lamp
    // that goes out takes its glow with it at once, though the mist's other light follows over many Frames.
    [Fact]
    public void A_lamp_glows_in_the_mist_and_a_block_beside_it_cuts_a_shaft()
    {
        using var folder = new TemporaryFolder();
        var size = new int2(128, 128);
        using var host = Start(nameof(AtmosphereTests) + " lamp in mist", folder, size);
        var renderer = host.Game.Rendering;
        var (zone, atmosphere) = EarthZone(renderer, AtmosphereDesc.Earth);
        renderer.Light = new DirectionalLight(zone, new double3(0, -1, 0), new float3(1), 0.05f);
        renderer.Exposure = new Exposure(6);
        renderer.Settings = renderer.Settings with { Mist = MistQuality.High, TemporalAa = true };
        var mist = new MistLayer(0.01, 10_000, 0);
        atmosphere.Mist = mist;
        var (vertices, indices) = ViewTests.Cube();
        var cube = renderer.CreateMesh(vertices, indices);
        var wall = renderer.AddMesh(cube, new UniversePosition(zone, new double3(0, 0, -80)));
        wall.Scale = 100;
        wall.Albedo = default;
        var block = renderer.AddMesh(cube, new UniversePosition(zone, new double3(0, 50, 0)));
        block.Scale = 1.5f;
        block.Albedo = default;
        renderer.AddView(new Camera { Position = new UniversePosition(zone, new double3(0, 4, 0)) });
        renderer.ViewPass!.LocalShadowOverride = new LocalShadowSettings(1, 256, 4, OnlyStanding: false, Faces: 6, CasterLevels: false, FadeSeconds: 0);
        using var readback = new SceneReadback(renderer, size);
        double Air(int settle = 4)
        {
            readback.Capture(host, settle);
            return AtmosphereReference.Luminance(readback.Mean(size.X / 2, size.Y / 2)) / renderer.Exposure.Scale;
        }

        var dark = Air(40);
        var lamp = renderer.AddLight(new UniversePosition(zone, new double3(3, 4, -10)));
        (lamp.Candela, lamp.Reach) = (100, 40);
        var glow = Air() - dark;
        var expected = MistTests.FineGlow(0.01, 10, 3, 40, 30, mist.LocalLightsNear) * lamp.Candela;
        // The block's near face, 0.75 m from the lamp and 1.5 m wide, hides the air up to 45° to both sides.
        block.Position = new UniversePosition(zone, new double3(1.5, 4, -10));
        var shaft = Air() - dark;
        var expectedShaft = MistTests.FineGlow(0.01, 10, 3, 40, 30, mist.LocalLightsNear, shaded: 3) * lamp.Candela;
        block.Position = new UniversePosition(zone, new double3(0, 50, 0));

        // A lamp with a beam: across the line it lights the same air, but only where the beam passes; turned away it lights none of it.
        lamp.Cone = new LightCone(new double3(-1, 0, 0), 0.6, 0.7);
        var beam = Air() - dark;
        lamp.Cone = new LightCone(new double3(1, 0, 0), 0.6, 0.7);
        var away = Air() - dark;
        lamp.Cone = null;

        atmosphere.Mist = mist with { LocalLights = 2 };
        var twice = Air() - dark;
        atmosphere.Mist = mist with { LocalLights = 0 };
        var none = Air() - dark;
        atmosphere.Mist = mist;

        // At EV100 -4 the glow lies some four stops over Middle Grey.
        renderer.Exposure = new Exposure(-4);
        var start = 0.18f * MathF.Pow(2, (float)renderer.PostEffects.HoldColorStops);
        var held = Air();
        var expectedHeld = OutputColor.HoldColor(new float3((float)(expected * renderer.Exposure.Scale)), start).X / renderer.Exposure.Scale;
        renderer.Exposure = new Exposure(6);

        // Without mist, as at every Quality below Ultra, the lamp costs neither a grid nor a dispatch.
        var bytes = Allocated(renderer.Gpu);
        renderer.Settings = renderer.Settings with { Mist = MistQuality.Off };
        Air();
        const long Grids = 4L * 160 * 90 * 128 * 8;
        Assert.True(bytes - Allocated(renderer.Gpu) >= Grids, $"Switched off beside a lamp, the mist gave {bytes - Allocated(renderer.Gpu)} bytes back, not its grids' {Grids}.");
        Assert.DoesNotContain(renderer.Plan.Passes, p => p.Pass.Name.StartsWith("mist", StringComparison.Ordinal));
        renderer.Settings = renderer.Settings with { Mist = MistQuality.High };
        Air(40);
        Assert.True(renderer.RemoveLight(lamp));
        var gone = Air(1) - dark;

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"beside the lamp {glow:E3} cd/m², expected {expected:E3}, {shaft:E3} behind the block, expected {expectedShaft:E3}, {dark:E3} without the lamp; {held:E3} at night, expected {expectedHeld:E3}; {beam:E3} from a beam across, {away:E3} from one turned away, {twice:E3} at twice the light, {none:E3} at none, {gone:E3} once it is out");
        Assert.Equal(1, glow / expected, 0.05);
        Assert.Equal(1, shaft / expectedShaft, 0.1);
        Assert.True(expectedShaft < 0.75 * expected, "The block hides too little of the air to test.");
        Assert.InRange(beam / glow, 0.2, 0.95);
        Assert.InRange(away / glow, -0.01, 0.01);
        Assert.Equal(2, twice / glow, 0.05);

        // The black wall has a sheen of the lamp, mist or not.
        Assert.InRange(none / glow, -0.01, 0.02);
        Assert.True(expected > 1.5 * expectedHeld, "The glow is too dim to be held.");
        Assert.Equal(1, held / expectedHeld, 0.1);
        Assert.InRange(gone / glow, -0.01, 0.2);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // The bytes the allocator has given out, on every heap.
    private static long Allocated(GpuDevice gpu)
    {
        Span<VmaBudget> budgets = stackalloc VmaBudget[16];
        budgets.Clear();
        gpu.Allocator.GetHeapBudgets(budgets);
        var bytes = 0L;
        foreach (ref readonly var budget in budgets)
        {
            bytes += (long)(ulong)budget.Statistics.AllocationBytes;
        }

        return bytes;
    }

    // A Zone on the ground of an Earth whose centre is in the Star System frame, with the Earth's Atmosphere: x east, y up.
    private static (FrameId Zone, AtmosphereInstance Atmosphere) EarthZone(Renderer renderer, AtmosphereDesc earth)
    {
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var zone = frames.Add(FrameKind.Zone, system, FramePlacement.At(new double3(0, earth.GroundRadius, 0)));
        renderer.Frames = frames;
        return (zone, renderer.AddAtmosphere(earth, new UniversePosition(system, default)));
    }

    // The air's transmittance from a radius to the top, along a ray with the given zenith cosine.
    private static double3 Transmittance(AtmosphereDesc atmosphere, double radius, double cosZenith)
    {
        var depth = AtmosphereReference.OpticalDepthToTop(atmosphere, radius, cosZenith, steps: 256);
        return new double3(Math.Exp(-depth.X), Math.Exp(-depth.Y), Math.Exp(-depth.Z));
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double3 Widen(float3 v) => new(v.X, v.Y, v.Z);

    private static double Mean(double3 v) => (v.X + v.Y + v.Z) / 3;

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

    // The flat cloud layer's field in tests: 75 m a texel, a sixteenth of the texels, so lavapipe's bakes stay short.
    private const int FlatFieldSide = 512;

    private TestHost Start(string title, TemporaryFolder folder, int2 size) => TestHost.Start(builder => builder
        .ConfigureLogging(logging => logging.AddProvider(_log))
        .UseClient()
        .UsePlatform()
        .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() })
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
        private readonly AtmospherePass _pass;
        private readonly Buffer[] _buffers;

        public TableReadback(Renderer renderer, AtmosphereInstance atmosphere)
        {
            _gpu = renderer.Gpu;
            _tables = atmosphere.Tables!;
            _pass = renderer.AtmospherePass!;
            var resources = renderer.Graph.Resources;
            SkyView = new GraphResource(resources.ToList().FindIndex(r => r.Name == "sky view"));
            Aerial = new GraphResource(resources.ToList().FindIndex(r => r.Name == "aerial perspective"));
            _buffers =
            [
                new(_gpu, AtmosphereReference.TransmittanceWidth * AtmosphereReference.TransmittanceHeight * 16),
                new(_gpu, AtmosphereReference.MultiScatteringSize * AtmosphereReference.MultiScatteringSize * 8),
                new(_gpu, AtmosphereReference.SkyViewWidth * AtmosphereReference.SkyViewHeight * AtmospherePass.MaxViews * 8),
                new(_gpu, AtmosphereReference.AerialPerspectiveSlices * AtmospherePass.MaxViews * 32 * 32 * 8),
                new(_gpu, AtmospherePass.MaxViews * sizeof(ViewPass.AmbientLight)),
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
            var lights = new VkBufferCopy { Size = (Brutal.ByteSize64)(AtmospherePass.MaxViews * sizeof(ViewPass.AmbientLight)) };
            table.vkCmdCopyBuffer.Invoke(commands, readback._pass.AmbientLights(pass.Slot), readback._buffers[4].Handle, 1, &lights);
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

        // View 0's sky light: its nine harmonics, the first float4s of its AmbientLight.
        public double3[] Harmonics() => _buffers[4].Floats(SkyIrradiance.Coefficients);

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

        internal static void Copy(in PassContext pass, VkImage image, VkImageLayout layout, int3 extent, Buffer buffer)
        {
            var region = new VkBufferImageCopy
            {
                ImageSubresource = new VkImageSubresourceLayers { AspectMask = VkImageAspectFlags.ColorBit, LayerCount = 1 },
                ImageExtent = new VkExtent3D(extent.X, extent.Y, extent.Z),
            };
            pass.Device!.PInvoke.vkCmdCopyImageToBuffer.Invoke(pass.Commands, image, layout, buffer.Handle, 1, &region);
        }
    }

    // Copies the Scene Target, linear light times the exposure, into a host-visible buffer each Frame.
    private sealed class SceneReadback : IDisposable
    {
        private readonly Renderer _renderer;
        private readonly Buffer _buffer;
        private readonly int2 _size;

        public SceneReadback(Renderer renderer, int2 size)
        {
            _renderer = renderer;
            _size = size;
            Scene = new GraphResource(renderer.Graph.Resources.ToList().FindIndex(r => r.Name == "scene"));
            _buffer = new Buffer(renderer.Gpu, size.X * size.Y * 8);
        }

        public GraphResource Scene { get; }

        // Frames until the shadows are in, then one more copied to the host.
        public void Capture(TestHost host, int settle = 4)
        {
            for (var i = 0; i < settle; i++)
            {
                host.Client.RunFrame();
            }

            var pass = _renderer.Graph.AddPass("scene readback", RenderPhase.Capture, Record, this).Use(Scene, ResourceAccess.TransferSource).KeepAlive();
            host.Client.RunFrame();
            _renderer.Gpu.WaitIdle();
            _renderer.Graph.Remove(pass);
            _buffer.Invalidate();
        }

        // The mean of the 3 × 3 pixels around (x, y).
        public double3 Mean(int x, int y)
        {
            var sum = default(double3);
            for (var j = -1; j <= 1; j++)
            {
                for (var i = -1; i <= 1; i++)
                {
                    var texel = _buffer.Half4((Math.Clamp(y + j, 0, _size.Y - 1) * _size.X) + Math.Clamp(x + i, 0, _size.X - 1));
                    sum += new double3(texel.X, texel.Y, texel.Z);
                }
            }

            return sum * (1.0 / 9);
        }

        public void Dispose() => _buffer.Dispose();

        private static void Record(in PassContext pass)
        {
            var readback = (SceneReadback)pass.State!;
            var extent = pass.Images.Extent(readback.Scene);
            if (extent.X != readback._size.X || extent.Y != readback._size.Y)
            {
                throw new InvalidOperationException($"The Scene Target is {extent.X} x {extent.Y}, not the window's {readback._size.X} x {readback._size.Y}.");
            }

            TableReadback.Copy(pass, pass.Images.Image(readback.Scene), VkImageLayout.TransferSrcOptimal, extent, readback._buffer);
            var after = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.CopyBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
                DstStageMask = VkPipelineStageFlags2.HostBit, DstAccessMask = VkAccessFlags2.HostReadBit,
            };
            var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &after };
            pass.Device!.PInvoke.vkCmdPipelineBarrier2.Invoke(pass.Commands, &dependency);
        }
    }

    // Copies the cloud buffer the clouds pass just wrote into a host-visible buffer, one Frame.
    private sealed class CloudReadback(Renderer renderer) : IDisposable
    {
        private readonly Renderer _renderer = renderer;
        private readonly Buffer _buffer = new(renderer.Gpu, 1024 * 1024 * 8);
        private bool _distances;

        // Runs one Frame with the copy, then the share of View 0's pixels whose transmittance is under one half.
        public double CloudyShare(TestHost host)
        {
            var transmittances = Transmittances(host);
            return transmittances.Count(t => t < 0.5) / (double)transmittances.Length;
        }

        // Runs one Frame with the copy, then View 0's transmittances, row by row.
        public double[] Transmittances(TestHost host)
        {
            _distances = false;
            Copied(host);
            var size = _renderer.AtmospherePass!.CloudBufferSize;
            return [.. Enumerable.Range(0, size.X * size.Y).Select(i => _buffer.Half4(i).W)];
        }

        // Runs one Frame with the copy, then View 0's distances to the clouds, in metres, row by row.
        public double[] Distances(TestHost host)
        {
            _distances = true;
            Copied(host);
            var size = _renderer.AtmospherePass!.CloudBufferSize;
            return [.. Enumerable.Range(0, size.X * size.Y).Select(HalfAt)];

            // Four half floats a time are how the buffer is read: this one is lane i % 4 of group i / 4.
            double HalfAt(int i)
            {
                var four = _buffer.Half4(i / 4);
                return (i % 4) switch { 0 => four.X, 1 => four.Y, 2 => four.Z, _ => four.W };
            }
        }

        private void Copied(TestHost host)
        {
            var pass = _renderer.Graph.AddPass("cloud readback", RenderPhase.Capture, Record, this).KeepAlive();
            host.Client.RunFrame();
            _renderer.Gpu.WaitIdle();
            _renderer.Graph.Remove(pass);
            _buffer.Invalidate();
        }

        public void Dispose() => _buffer.Dispose();

        private static void Record(in PassContext pass)
        {
            var readback = (CloudReadback)pass.State!;
            var clouds = readback._renderer.AtmospherePass!;
            var size = clouds.CloudBufferSize;
            ref var table = ref pass.Device!.PInvoke;
            var before = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.ComputeShaderBit, SrcAccessMask = VkAccessFlags2.ShaderStorageWriteBit,
                DstStageMask = VkPipelineStageFlags2.CopyBit, DstAccessMask = VkAccessFlags2.TransferReadBit,
            };
            var dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &before };
            table.vkCmdPipelineBarrier2.Invoke(pass.Commands, &dependency);
            TableReadback.Copy(pass, readback._distances ? clouds.CloudDistances : clouds.CloudBuffer, VkImageLayout.General, new int3(size.X, size.Y, 1), readback._buffer);
            var after = new VkMemoryBarrier2
            {
                SrcStageMask = VkPipelineStageFlags2.CopyBit, SrcAccessMask = VkAccessFlags2.TransferWriteBit,
                DstStageMask = VkPipelineStageFlags2.HostBit, DstAccessMask = VkAccessFlags2.HostReadBit,
            };
            dependency = new VkDependencyInfo { MemoryBarrierCount = 1, MemoryBarriers = &after };
            table.vkCmdPipelineBarrier2.Invoke(pass.Commands, &dependency);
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

        public void Invalidate() =>
            GpuDevice.Check(_gpu.Allocator.InvalidateAllocation(_memory, (Brutal.ByteSize)0, (Brutal.ByteSize)_bytes), "vmaInvalidateAllocation");
    }
}
