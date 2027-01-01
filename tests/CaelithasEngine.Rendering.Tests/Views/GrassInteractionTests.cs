using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Procedural.Grass;
using CaelithasEngine.Procedural.Scatter;
using CaelithasEngine.Procedural.Terrain;
using CaelithasEngine.Procedural.Weather;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Views;

// Gpu: Grass Contacts on a small body's meadow, on a fake clock: what they press, how it rises again, and the grass drawn
// over it.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class GrassInteractionTests : IDisposable
{
    private const float Radius = 0.4f;
    private const double Speed = 1.4;
    private const double Step = 1.0 / 30;

    private static readonly TerrainSurface Ground = new TerrainGenerator().Generate(
        new TerrainRecipe { Seed = Seed.From(5), Radius = 200_000, BaseHeight = 400, ContinentWavelength = 200_000, DetailWavelength = 3_000, DetailHeight = 200, DetailOctaves = 8 },
        new GenContext(new GenScratch(0)));

    private readonly RecordingLoggerProvider _log = new();
    private int _frames;

    private string ValidationErrors => string.Join('\n', _log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message));

    public void Dispose() => _log.Dispose();

    // One contact, one long rise and few Frames, for CI: it lays the grass flat along its way and outwards at its rim, the
    // grass rises as InteractionField.Risen says until it draws as if it had never been touched, with no pass left to pay
    // for, and a full list takes no more.
    [Fact]
    public void A_contact_lays_the_grass_along_its_way_and_it_rises_until_it_draws_as_before()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(folder);
        var renderer = host.Game.Rendering;
        var centre = new UniversePosition(new ReferenceFrames().Root, default);
        var walker = Meadow(host, renderer, centre);
        var field = renderer.Interaction!;
        var contacts = renderer.GrassContacts;
        field.Probing = true;
        _frames = 0;
        var untouched = Shoot(host, folder, "untouched");
        Assert.Equal(0, field.Passes);

        // A metre across the view in one Frame, 3 m ahead of the camera.
        var way = Normalize(Cross(walker.Heading, walker.Direction));
        var middle = Foot(walker.Direction * Ground.Radius + (walker.Heading * 3));
        var outwards = walker.Heading;

        // Someone on a bridge over it and someone in a cave below it leave it standing.
        foreach (var above in new[] { 1.5, -1.5 })
        {
            Assert.True(contacts.TryAdd(new GrassContact(centre with { Offset = middle + (walker.Direction * above) }, default, Radius)));
        }

        host.Client.RunFrame();
        Assert.Equal((0, 0), (field.Contacts, field.Passes));
        Assert.True(contacts.TryAdd(new GrassContact(centre with { Offset = Foot(middle + (way * 0.5)) }, way * 4, Radius)));
        host.Time.Advance(TimeSpan.FromSeconds(0.25));
        var pressed = Shoot(host, folder, "grass-contact");
        var trail = Read(renderer, field, middle);
        Assert.True(trail.Press > 0.9, $"The trail is pressed to {trail.Press}.");
        Assert.True(Dot(trail.Lay, way) > 0.8, $"The trail lies along {trail.Lay}, not the way {way}.");
        foreach (var side in new[] { -1, 1 })
        {
            var rim = Read(renderer, field, middle + (outwards * (side * 1.2 * Radius)));
            Assert.InRange(rim.Press, 0.05, 0.7);
            Assert.True(Dot(rim.Lay, outwards) * side > 0.5, $"The rim on side {side} lies along {rim.Lay}, not outwards.");
        }

        Assert.Equal(0f, Read(renderer, field, middle + (outwards * (3 * Radius))).Press);
        var changed = Changed(PngImage.Read(untouched), PngImage.Read(pressed));
        Assert.True(changed > 2_000, $"The contact changed {changed} pixels.");

        Tick(host, 8);
        _frames++;
        Assert.Equal(InteractionField.Risen(trail.Press, 8), Read(renderer, field, middle).Press, 0.02);
        var passes = field.Passes;
        host.Time.Advance(TimeSpan.FromSeconds(InteractionField.RiseSeconds));
        var risen = Shoot(host, folder, "risen");
        Assert.Equal(passes, field.Passes);
        Goldens.AssertAlike(risen, untouched, "Risen grass against untouched grass");
        TestContext.Current.TestOutputHelper?.WriteLine($"{_frames} Frames after the meadow settled.");

        // A game's air bends it, with that air's own gust for whoever hangs there, and leaves no trace once it is gone.
        var air = new SteadyWind(AtmosphereDesc.Earth with { GroundRadius = Ground.Radius }) { Mean = way * 14, Seed = 3 };
        var time = WindTime.AtRealPace(new UniverseTime(20 * UniverseTime.MicrosecondsPerSecond));
        renderer.Air = new AirField(centre.Frame, air, time);
        var blown = Changed(PngImage.Read(risen), PngImage.Read(Shoot(host, folder, "blown")));
        Assert.True(blown > 2_000, $"The air changed {blown} pixels.");
        Assert.InRange((renderer.WindAt(centre with { Offset = walker.Direction * (Ground.Radius + 10) }) - air.Wind(walker.Direction, 10, time)).Length(), 0, 1e-6);
        renderer.Air = null;
        Goldens.AssertAlike(Shoot(host, folder, "calm"), untouched, "Grass after the wind against untouched grass");

        field.Probing = false;
        var foot = new GrassContact(centre with { Offset = middle + (walker.Direction * 0.2) }, way, Radius);
        var full = 0;
        Allocations.AssertNone(
            () =>
            {
                while (contacts.TryAdd(foot))
                {
                }

                full = contacts.Count;
                host.Client.RunFrame();
            },
            runs: 10);
        Assert.Equal(GrassContacts.Capacity, full);
        Assert.Equal(GrassContacts.Capacity, field.Contacts);
        Assert.Equal(0, contacts.Count);
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);
        Goldens.AssertMatches(pressed, Goldens.RendererOf(renderer.Timings.Report().Driver), "grass-contact");
    }

    // A walk leaves a trail behind it that rises on its own ground while the camera walks; the blades are drawn lying each
    // way they were pressed; a hitch and a jump leave no wrong mark. LocalGpu: some 200 Frames are too many for lavapipe.
    [Fact]
    [Trait("Category", "LocalGpu")]
    public void A_trail_lies_each_way_it_was_walked_and_rises_on_its_own_ground()
    {
        using var folder = new TemporaryFolder();
        using var host = Start(folder);
        var renderer = host.Game.Rendering;
        var centre = new UniversePosition(new ReferenceFrames().Root, default);
        var walker = Meadow(host, renderer, centre);
        var field = renderer.Interaction!;
        var contacts = renderer.GrassContacts;
        field.Probing = true;

        host.Client.RunFrame();
        Assert.Equal(0, field.Passes);
        var untouched = Shoot(host, folder, "untouched");

        // Across the view, 3 m ahead of the camera.
        var way = Normalize(Cross(walker.Heading, walker.Direction));
        var middle = Foot(walker.Direction * Ground.Radius + (walker.Heading * 3));
        var outwards = walker.Heading;
        for (var along = -1.5; along <= 1.5; along += Speed * Step)
        {
            Press(middle + (way * along), way * Speed);
            Tick(Step);
        }

        var trail = Read(middle);
        Assert.True(trail.Press > 0.8, $"The trail is pressed to {trail.Press} a second after the contact passed.");
        Assert.True(Dot(trail.Lay, way) > 0.8, $"The trail lies along {trail.Lay}, not the way {way}.");
        foreach (var side in new[] { -1, 1 })
        {
            var rim = Read(middle + (outwards * (side * 1.2 * Radius)));
            Assert.InRange(rim.Press, 0.05, 0.7);
            Assert.True(Dot(rim.Lay, outwards) * side > 0.5, $"The rim on side {side} lies along {rim.Lay}, not outwards.");
        }

        Assert.Equal(0f, Read(middle + (outwards * (3 * Radius))).Press);
        var pressed = Shoot(host, folder, "trail");
        var changed = Changed(PngImage.Read(untouched), PngImage.Read(pressed));
        Assert.True(changed > 2_000, $"The contact changed {changed} pixels.");

        // Second by second until it has risen, it draws as if never touched, and no pass is left to pay for.
        var left = (double)Read(middle).Press;
        for (var past = 0.0; past < InteractionField.RiseSeconds; past++)
        {
            Tick(1);
            left = InteractionField.Risen(left, 1);
            Assert.Equal(left, Read(middle).Press, 0.01);
        }

        Assert.Equal(0f, Read(middle).Press);
        var passes = field.Passes;
        Goldens.AssertAlike(Shoot(host, folder, "risen"), untouched, "Risen grass against untouched grass");
        Assert.Equal(passes, field.Passes);

        // The blades are drawn lying each way, not only the field: pressed on the spot along four ways a quarter turn apart,
        // the grass lies that way from the ground it laid bare. Ways that were packed alike would draw alike.
        var ways = new[] { 0.4, 0.4 + (Math.PI / 2), 0.4 + Math.PI, 0.4 + (1.5 * Math.PI) };
        var pictures = new PngImage[ways.Length];
        for (var i = 0; i < ways.Length; i++)
        {
            var going = (way * Math.Cos(ways[i])) + (walker.Heading * Math.Sin(ways[i]));
            for (var frame = 0; frame < 10; frame++)
            {
                Press(middle, going * 0.5);
                Tick(Step);
            }

            pictures[i] = PngImage.Read(Shoot(host, folder, $"way-{i}"));
            Tick(InteractionField.RiseSeconds + 0.01);
        }

        // 10 to 13 pixels on an RTX 3070, and 2 to 5 with an undefined conversion that packed half the ways as one there.
        var alongs = ways.Select((angle, i) => FromBareToGrass(pictures, i, new double2(Math.Cos(angle), -Math.Sin(angle)))).ToArray();
        Assert.True(alongs.Min() > 7, $"Pressed along four ways, the grass lies {string.Join("; ", alongs)} pixels along each from the ground laid bare.");

        // One that stands presses too, and the spot stays on its ground while the camera walks 20 m and the clock stands
        // still; then it rises in one step or two alike.
        for (var i = 0; i < 20; i++)
        {
            Press(middle, default);
            Tick(Step);
        }

        var stood = Read(middle).Press;
        Assert.True(stood > 0.9, $"A standing contact pressed the grass to {stood}.");
        for (var i = 0; i < 20; i++)
        {
            walker.Walk(1, 0.3);
            Tick(0);
        }

        Assert.Equal(stood, Read(middle).Press, 0.02);
        Tick(1);
        Assert.Equal(InteractionField.Risen(stood, 1), Read(middle).Press, 0.02);
        var before = Read(middle).Press;
        Tick(0.4);
        Tick(0.6);
        Assert.Equal(InteractionField.Risen(before, 1), Read(middle).Press, 1e-4);
        walker.Walk(-20, -6);

        // A hitch longer than the recovery, a walk and a new contact in one Frame: only the new one shows.
        Press(middle, default);
        Tick(Step);
        Assert.True(Read(middle).Press > 0.2);
        walker.Walk(10, 0);
        var next = middle + (walker.Heading * 6);
        Press(next, default);
        Tick(InteractionField.RiseSeconds + 1);
        Assert.Equal(0f, Read(middle).Press);
        Assert.True(Read(next).Press > 0.9);

        // Off the map and back: the grass there was forgotten.
        walker.Walk(100, 0);
        Tick(0);
        walker.Walk(-100, 0);
        Tick(0);
        Assert.Equal(0f, Read(next).Press);

        Assert.True(renderer.Gpu.ValidationErrorCount == 0, ValidationErrors);

        void Press(double3 point, double3 velocity) => Assert.True(contacts.TryAdd(new GrassContact(centre with { Offset = Foot(point) }, velocity, Radius)));

        void Tick(double seconds) => GrassInteractionTests.Tick(host, seconds);

        (float Press, double3 Lay) Read(double3 point) => GrassInteractionTests.Read(renderer, field, point);
    }

    private static void Tick(TestHost host, double seconds)
    {
        host.Time.Advance(TimeSpan.FromSeconds(seconds));
        host.Client.RunFrame();
    }

    private static (float Press, double3 Lay) Read(Renderer renderer, InteractionField field, double3 point)
    {
        renderer.Gpu.WaitIdle();
        var (press, lay) = field.ReadProbe(Foot(point));
        return (press, (field.Lattice.East * lay.X) + (field.Lattice.North * lay.Y));
    }

    private static double3 Foot(double3 point)
    {
        var direction = Normalize(point);
        return direction * (Ground.Radius + Ground.Sample(direction).Height);
    }

    // Grass on the Nodes around the scatter tests' meadow at an edge of face 1, the camera on it looking down at the ground ahead, still air.
    private static GroundCamera Meadow(TestHost host, Renderer renderer, UniversePosition centre)
    {
        var scatter = new ScatterGenerator().Generate(
            new ScatterRecipe(Seed.From(7), Ground.Radius, [new ScatterLayer("rocks", 2) { Density = 0.001, MinScale = 0.5f, MaxScale = 2 }]), new GenContext(new GenScratch(0)));
        var fields = new GrassFieldGenerator().Generate(
            new GrassFieldRecipe { Seed = Seed.From(9), Layers = [new GrassFieldLayer(Footprint: 0.6f, Fade: 0.4f, Crown: 2, Opacity: 0.65f)] }, new GenContext(new GenScratch(0)));
        var margin = scatter.WithMargin(fields.MarginFor(scatter));
        var side = 1 << scatter.Level;
        var node = new NodeId(1, scatter.Level, side - 1, 1_500);
        var direction = CubeSphere.Direction(1, (side - 0.25) / side, (node.Y + 0.5) / side);
        var ahead = CubeSphere.Direction(1, (side - 0.25) / side, (node.Y + 0.9) / side);
        var terrain = renderer.AddTerrain(Ground, centre, new TerrainOptions { PixelError = 2 });
        var walker = new GroundCamera(Ground, centre, direction, ahead - direction) { EyeHeight = 3, Pitch = -0.75 };
        walker.Camera.VerticalFieldOfView = 1.0;
        renderer.AddView(walker.Camera);
        renderer.Light = new DirectionalLight(centre.Frame, direction + ((ahead - direction) * -3e3), new float3(1.3f, 1.25f, 1.2f), 0.25f);
        var blades = renderer.AddGrass(centre);
        var ground = new ScatterGround();
        var around = new ScatterChunk(margin);
        var field = new GrassField();
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 0; dx++)
            {
                ground.Build(Ground, new NodeId(1, scatter.Level, node.X + dx, node.Y + dy));
                margin.Place(ground, around);
                fields.Build(ground, around, field);
                Assert.True(blades.Place(ground, around, field));
            }
        }

        var quiet = 0;
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                quiet = terrain.Stats is { Requested: 0, Integrated: 0 } && terrain.Pool.PendingCount == 0 && blades.Drawn == 6 ? quiet + 1 : 0;
                return quiet >= 3;
            },
            "the grass and terrain streaming to settle");

        // The blades grow in over their Nodes' first quarter second.
        host.Time.Advance(TimeSpan.FromSeconds(0.5));
        host.Client.RunFrame();
        return walker;
    }

    private TestHost Start(TemporaryFolder folder)
    {
        var host = TestHost.Start(builder => builder
            .ConfigureLogging(logging => logging.AddProvider(_log))
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() })
            .UseRendering(new RenderingOptions
            {
                NoBrutalSplash = "Engine test, not distributed",
                MainWindow = new WindowOptions { Title = nameof(GrassInteractionTests), Size = new int2(320, 240) },
                Validation = true,
            }));
        host.Game.Rendering.Hdr = HdrMode.Sdr;
        return host;
    }

    private string Shoot(TestHost host, TemporaryFolder folder, string name)
    {
        var path = folder.Combine("out", name + ".png");
        var shot = host.Game.Rendering.TakeScreenshot(path);
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                _frames++;
                return shot.IsFinished;
            },
            "the screenshot");
        Assert.True(shot.IsWritten, shot.Failure);
        return path;
    }

    private static int Changed(PngImage a, PngImage b)
    {
        var changed = 0;
        for (var i = 0; i < a.Samples.Length; i += a.Channels)
        {
            changed += a.Samples.AsSpan(i, a.Channels).SequenceEqual(b.Samples.AsSpan(i, a.Channels)) ? 0 : 1;
        }

        return changed;
    }

    // How far along a way of the picture, x right and y down, the middle of what one picture draws brighter than the mean of
    // them all, the grass laid there, is from the middle of what it draws darker, the ground laid bare.
    private static double FromBareToGrass(PngImage[] pictures, int one, double2 along)
    {
        var (grass, bare) = (0.0, 0.0);
        var (grassAt, bareAt) = (0.0, 0.0);
        for (var y = 0; y < pictures[one].Height; y++)
        {
            for (var x = 0; x < pictures[one].Width; x++)
            {
                var brighter = pictures[one].Sample(x, y, 1) - pictures.Average(picture => (double)picture.Sample(x, y, 1));
                var at = (x * along.X) + (y * along.Y);
                grass += Math.Max(brighter, 0);
                grassAt += Math.Max(brighter, 0) * at;
                bare += Math.Max(-brighter, 0);
                bareAt += Math.Max(-brighter, 0) * at;
            }
        }

        Assert.True(grass > 0 && bare > 0, "The pictures are all alike.");
        return (grassAt / grass) - (bareAt / bare);
    }

    private static double Dot(double3 a, double3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double3 Normalize(double3 a) => a * (1 / Math.Sqrt(Dot(a, a)));

    private static double3 Cross(double3 a, double3 b) => new((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));
}
