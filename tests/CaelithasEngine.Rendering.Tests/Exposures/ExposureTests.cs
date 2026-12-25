using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Clouds;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Rendering.Atmospheres;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Tests.Views;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using CaelithasEngine.Universe.Galaxy;
using CaelithasEngine.Universe.Rails;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Exposures;

// Gpu: auto exposure end to end on the real device (lavapipe under Xvfb in the nightly job), under synchronization
// validation: the histogram pass, its readback two Frames late and the adaptation, on fake time.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class ExposureTests : IDisposable
{
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(0.1);

    private readonly RecordingLoggerProvider _log = new();

    // Noon over slice 12's test scene, then the sun 256 times dimmer and back. Everything in view is lit by the sun, so
    // the metered exposure moves by 8 EV each way. At 10 Frames a second of fake time, darker takes 9.2 s to come within
    // 0.25 EV and lighter 3.1 s (ExposureMeter.Adapt with the default speeds), plus the readback's Frames. A compensation
    // curve reads the scene against the Atmosphere's open light from the same readback (N9c): one of slope 1 everywhere
    // exposes by that light alone, as an incident meter does, so a grey card under noon's 60 to 150 klx of sun and sky
    // shows at grey (EV100 13.96 to 15.28 at the meter's 0.18 · 1.2), and turning the camera to the sky moves nothing.
    // The sky's weight (#248): it moves the exposure of a view of sky and ground, the default lies between the two ends,
    // and without any a view of nothing but sky keeps the exposure it had, but for the Frames already in flight.
    [Fact]
    public void Auto_exposure_follows_an_eight_stop_light_step_within_a_set_number_of_Frames_and_a_Frame_allocates_nothing()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ExposureTests) + " light step", folder, new int2(96, 48));
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        var earth = AtmosphereDesc.Earth;
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var system = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(default, default));
        var zone = frames.Add(FrameKind.Zone, system, FramePlacement.At(new double3(0, earth.GroundRadius, 0)));
        renderer.Frames = frames;
        var sun = renderer.AddAtmosphere(earth, new UniversePosition(system, default));
        renderer.Light = new DirectionalLight(zone, new double3(-0.5, 0.8, -0.3), new float3(1), 0.1f);
        var camera = new Camera { Orientation = Rotation.About(double3.UnitX, 0.05), Position = new UniversePosition(zone, new double3(0, 2.5, 9)) };
        renderer.AddView(camera);
        ViewTests.AddTestScene(renderer, zone);
        renderer.AutoExposure = new AutoExposure();

        var day = Settle(host);
        Assert.Equal(["scene clear", "atmosphere", "clouds", "ground cover", "grass interaction", "cull", "shadows", "views", "sky", "sky objects", "scene copy", "exposure", "glare", "bloom", "output"], renderer.Plan.Passes.Select(p => p.Pass.Name));
        sun.SunIlluminance /= 256;
        var darker = FramesUntilWithin(host, day - 8);
        var night = Settle(host);
        sun.SunIlluminance *= 256;
        var lighter = FramesUntilWithin(host, day);

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"day EV100 {day:F2}, dimmed {night:F2}: darker in {darker} Frames, lighter in {lighter}, at {1 / Step.TotalSeconds} Frames a second");
        Assert.Equal(day - 8, night, 0.25);
        Assert.InRange(darker, 90, 100);
        Assert.InRange(lighter, 30, 36);
        renderer.AutoExposure = new AutoExposure { CompensationCurve = [new(-12, -12), new(12, 12)] };
        var incident = Settle(host);
        camera.Orientation = Rotation.About(double3.UnitX, 1.2);
        var skyward = Settle(host);
        TestContext.Current.TestOutputHelper?.WriteLine($"by the open light alone EV100 {incident:F2}, looking at the sky {skyward:F2}");
        Assert.InRange(incident, 13.96, 15.28);
        Assert.Equal(incident, skyward, 0.1);
        renderer.AutoExposure = new AutoExposure { SkyWeight = 0 };
        var skyOnly = Settle(host);
        camera.Orientation = Rotation.About(double3.UnitX, 0.05);
        var ground = Settle(host);
        renderer.AutoExposure = new AutoExposure { SkyWeight = 1 };
        var both = Settle(host);
        TestContext.Current.TestOutputHelper?.WriteLine($"by the ground alone EV100 {ground:F2}, by default {day:F2}, alike {both:F2}; nothing but sky keeps {skyOnly:F2}");
        Assert.Equal(skyward, skyOnly, 0.25);
        Assert.True(Math.Abs(both - ground) > 0.2, $"The sky's weight moves the exposure by only {both - ground:F2} EV.");
        Assert.InRange(day, Math.Min(ground, both), Math.Max(ground, both));

        Allocations.AssertNone(
            () =>
            {
                host.Advance(Step);
                host.Client.RunFrame();
            },
            runs: 20);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    // The Dawn sample's morning over a generated terrain, auto exposed: the rise search's place at 40 degrees north, where a
    // 5-degree moon rises at least three hours before the sun. Night is an hour before moonrise, looking where the moon
    // will rise: the stars and the glow over a black ground. Moonrise is 40 minutes after it, the moon clear of the ridges.
    // Sunrise is 8 minutes after the sun's limb clears the horizon. Night and moonrise start on the EV100 -4 clamp and stay
    // there, so the meter asks for -4 or less: those goldens show the clamp, not a metered value, as the night golden does.
    // Sunrise meters from 10 to 12.98. "The sun not clipping" is read as: only the sun's splat clips, inside a 17 px box,
    // and AgX keeps every other pixel below paper white's clip. Far ridges come out paler than near ones (aerial
    // perspective); only the goldens show that. The Post Effects are Photoreal's, so night is tinted blue and the sun
    // glares; "photopic" is the night without night vision and "anime" the sunrise with Anime's thresholded bloom.
    [Theory]
    [InlineData("night", "")]
    [InlineData("night", "photopic")]
    [InlineData("moonrise", "")]
    [InlineData("sunrise", "")]
    [InlineData("sunrise", "anime")]
    public void From_night_to_sunrise_over_terrain_the_auto_exposed_sky_matches_its_golden_and_a_Frame_allocates_nothing(string scene, string effects)
    {
        var name = effects.Length == 0 ? $"dawn-{scene}" : $"dawn-{scene}-{effects}";
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ExposureTests) + " " + name, folder, new int2(192, 108));
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.PostEffects = effects switch
        {
            "photopic" => PostEffects.Photoreal with { NightVision = 0 },
            "anime" => PostEffects.Anime,
            _ => PostEffects.Photoreal,
        };
        var earth = AtmosphereDesc.Earth;
        var orbit = Orbit.Physical(1.989e30, 5.97e24, 1.496e11, new OrbitElements { Eccentricity = 0.0167 });
        var moonOrbit = Orbit.Pinned(4e7, 2_360_591_500_000, new OrbitElements { Inclination = 0.09 });
        var home = new HomeSky
        {
            Orbit = orbit, Spin = Spin.FromOrbit(orbit, 0.41, 86_164_090_500, 0), Radius = earth.GroundRadius, SunRadius = 6.96e8,
            MoonOrbit = moonOrbit, MoonRadius = 4e7 * Math.Tan(2.5 * Math.PI / 180), Refraction = HomeSky.StandardRefraction,
        };
        const long Hour = 3_600_000_000L;
        Assert.True(home.TryFindMoonriseBeforeSunrise(40, 3 * Hour, default, 40 * 24 * Hour, out var plan));
        var point = home.SurfacePoint(plan.LatitudeDegrees, plan.LongitudeDegrees);
        var (time, look, pitch) = scene switch
        {
            "night" => (new UniverseTime(plan.Moonrise.Microseconds - Hour), SkyBody.Moon, 0.3),
            "moonrise" => (new UniverseTime(plan.Moonrise.Microseconds + (2 * Hour / 3)), SkyBody.Moon, 0.15),
            _ => (new UniverseTime(plan.Sunrise.Microseconds + (8 * Hour / 60)), SkyBody.Sun, 0.15),
        };
        var sun = home.At(SkyBody.Sun, point, time);
        var moon = home.At(SkyBody.Moon, point, time);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{scene}: {plan.LongitudeDegrees:F1} deg east, sun {sun.Altitude * 180 / Math.PI:F1} deg, moon {moon.Altitude * 180 / Math.PI:F1} deg up, phase {home.MoonPhaseAngle(time) * 180 / Math.PI:F0} deg");

        // The body-fixed frame is the Star System's, turned as the night golden turns it so the galaxy crosses the sky.
        var frames = new ReferenceFrames();
        var galaxy = frames.Add(FrameKind.Galaxy, frames.Root, FramePlacement.InSector(default, default));
        var tilt = Rotation.Normalize(new doubleQuat(0.6235, 0.0733, 0.5769, 0.5226));
        var body = frames.Add(FrameKind.StarSystem, galaxy, FramePlacement.InSector(new long3(3343, 0, 10), default, tilt));
        renderer.Frames = frames;
        var centre = new UniversePosition(body, default);
        var atmosphere = renderer.AddAtmosphere(earth, centre);
        if (scene == "sunrise")
        {
            // Fair-weather cumulus at sunrise, every cloud pixel traced each Frame so the golden does not depend on the
            // Frame it is taken on.
            atmosphere.Clouds = CloudRecipe.FairWeather with { Seed = new Seed(5) };
            renderer.AtmospherePass!.CloudsEveryPixel = true;
        }
        renderer.Light = new DirectionalLight(body, BodyFixed(point, sun), new float3(1), 0.05f);
        var sky = new GalaxySky(new GalaxyRecipe(Seed.From(42), GalaxyShape.MilkyWay), SkyParameters.Physical);
        var objects = new SkyObject[GalaxySky.GlowTileCount + 16_000];
        var counts = sky.Query(new UniversePosition(galaxy, new long3(3343, 0, 10), default), objects);
        var skyObjects = renderer.SkyObjects;
        skyObjects.SetStars(objects.AsSpan(0, counts.Glow + counts.Stars), galaxy);
        skyObjects.Moon = new SkyMoon(body, BodyFixed(point, moon), moon.SemiDiameter)
        {
            HomeAngularRadius = Math.Asin(home.Radius / moonOrbit.PositionAt(time).Length()),
        };
        skyObjects.Brightness = new SkyBrightness(0.002, 10, 20);
        skyObjects.Twinkle = 0;

        // The terrain test's Surface on the Atmosphere's ground, settled at full detail before the exposure is.
        var surface = new TerrainGenerator().Generate(
            new TerrainRecipe { Seed = new Seed(15), Radius = earth.GroundRadius, ContinentOctaves = 3, DetailOctaves = 10, DetailHeight = 5_000 },
            new GenContext(new GenScratch(0)));
        var terrain = renderer.AddTerrain(surface, centre, new TerrainOptions { PixelError = 1, PoolSlots = 2048 });
        var walker = new GroundCamera(surface, centre, point, BodyFixed(point, scene == "sunrise" ? sun : moon)) { Pitch = pitch };
        walker.Camera.VerticalFieldOfView = 0.8;
        renderer.AddView(walker.Camera);
        renderer.Exposure = new Exposure(scene == "sunrise" ? 10 : -4);
        renderer.AutoExposure = AutoExposure.Landscape with { MinEv100 = -4, MaxEv100 = 15 };
        var quiet = 0;
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                quiet = terrain.Stats is { Requested: 0, Integrated: 0 } && terrain.Pool.PendingCount == 0 ? quiet + 1 : 0;
                return quiet >= 3;
            },
            "terrain streaming to settle");
        var settled = Settle(host, TimeSpan.FromSeconds(0.5));
        TestContext.Current.TestOutputHelper?.WriteLine($"{scene}: settled at EV100 {settled:F2}");

        PngImage Shot(string path)
        {
            var shot = renderer.TakeScreenshot(path);
            Eventually.Until(
                () =>
                {
                    host.Client.RunFrame();
                    return shot.IsFinished;
                },
                "the screenshot");
            Assert.True(shot.IsWritten, shot.Failure);
            return PngImage.Read(path);
        }

        var path = folder.Combine("out", name + ".png");
        var png = Shot(path);
        Goldens.AssertMatches(path, Goldens.RendererOf(renderer.Timings.Report().Driver), name);

        // White, all three channels clipped, only in the sun's splat: a Gaussian of at most 2.5 px over a 17 px block.
        var clip = 250 * png.Max / 255;
        var (white, left, top, right, bottom) = (0, png.Width, png.Height, -1, -1);
        for (var y = 0; y < png.Height; y++)
        {
            for (var x = 0; x < png.Width; x++)
            {
                if (png.Sample(x, y, 0) >= clip && png.Sample(x, y, 1) >= clip && png.Sample(x, y, 2) >= clip)
                {
                    (white, left, top, right, bottom) = (white + 1, Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
                }
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"{scene}: {white} white pixels in {right - left + 1} x {bottom - top + 1}");
        Assert.True(white == 0 || (scene == "sunrise" && right - left < 17 && bottom - top < 17), $"{white} white pixels from ({left}, {top}) to ({right}, {bottom}).");

        // The bloom alone, at strength 1: its first two down steps, from 192 x 108 and 96 x 54, share their taps between
        // texels, and the picture is the one where each texel takes its own.
        if (scene == "sunrise")
        {
            var mixed = renderer.PostEffects;
            renderer.PostEffects = mixed with { BloomStrength = 1 };
            var shared = Shot(folder.Combine("out", name + "-shared.png"));
            Assert.Equal(2, renderer.BloomPass!.SharedSteps);
            renderer.BloomPass.Unshared = true;
            var unshared = Shot(folder.Combine("out", name + "-unshared.png"));
            Assert.Equal(0, renderer.BloomPass.SharedSteps);
            renderer.BloomPass.Unshared = false;
            renderer.PostEffects = mixed;
            var most = 0;
            for (var i = 0; i < 3 * png.Width * png.Height; i++)
            {
                var (x, y, c) = (i / 3 % png.Width, i / 3 / png.Width, i % 3);
                most = Math.Max(most, Math.Abs(shared.Sample(x, y, c) - unshared.Sample(x, y, c)));
            }

            TestContext.Current.TestOutputHelper?.WriteLine($"{scene}: bloom with shared taps differs by at most {most} of {png.Max}");
            Assert.True(most * 255 <= png.Max, $"Bloom with shared taps differs by up to {most} of {png.Max}.");
        }

        Allocations.AssertNone(
            () =>
            {
                host.Advance(Step);
                host.Client.RunFrame();
            },
            runs: 20);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
    }

    public void Dispose() => _log.Dispose();

    // A body's direction from the point, in the body-fixed frame (HomeSky's east and north there).
    private static double3 BodyFixed(double3 point, HorizontalPosition position)
    {
        var up = point / point.Length();
        var east = new double3(-up.Y, up.X, 0);
        east /= east.Length();
        var north = new double3((up.Y * east.Z) - (up.Z * east.Y), (up.Z * east.X) - (up.X * east.Z), (up.X * east.Y) - (up.Y * east.X));
        var flat = Math.Cos(position.Altitude);
        return (east * (flat * Math.Sin(position.Azimuth))) + (north * (flat * Math.Cos(position.Azimuth))) + (up * Math.Sin(position.Altitude));
    }

    // Frames on fake time until the exposure moves less than 0.005 EV a Frame for five Frames; returns where it settled.
    private static double Settle(TestHost host) => Settle(host, Step);

    private static double Settle(TestHost host, TimeSpan step)
    {
        var renderer = host.Game.Rendering;
        var still = 0;
        var last = double.NaN;
        Eventually.Until(
            () =>
            {
                host.Advance(step);
                host.Client.RunFrame();
                var ev = renderer.Exposure.Ev100;
                still = Math.Abs(ev - last) < 0.005 ? still + 1 : 0;
                last = ev;
                return still >= 5;
            },
            "the exposure to settle",
            maxSpins: 2_000);
        return last;
    }

    private static int FramesUntilWithin(TestHost host, double target)
    {
        var frames = 0;
        Eventually.Until(
            () =>
            {
                host.Advance(Step);
                host.Client.RunFrame();
                frames++;
                return Math.Abs(host.Game.Rendering.Exposure.Ev100 - target) <= 0.25;
            },
            $"the exposure to reach EV100 {target:F2}",
            maxSpins: 1_000);
        return frames;
    }

    private string ValidationErrors => string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message));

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
}
