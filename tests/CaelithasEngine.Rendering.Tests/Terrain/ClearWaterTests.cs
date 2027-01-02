using Brutal.Numerics;
using Brutal.SdlApi;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.Rendering.Tests.Swapchains;
using CaelithasEngine.Rendering.Terrain;
using CaelithasEngine.Rendering.Timings;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Surfaces;
using Microsoft.Extensions.Logging;

namespace CaelithasEngine.Rendering.Tests.Terrain;

// Gpu: liquid one sees into (RenderingSettings.ClearWater), water and an acid that is nothing like it, against its formula on the CPU. The pictures are linear
// light: no post effects and no tone curve. Everything stands still, the ripples too (ViewPass.WindSeconds).
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class ClearWaterTests : IDisposable
{
    private const double Radius = 20_000;
    private static readonly double3 Up = Unit(new double3(0.4, 0.7, 0.6));
    private static readonly double3 East = Unit(double3.Cross(new double3(0, 0, 1), Up));
    private static readonly double3 North = double3.Cross(Up, East);

    // Green, heavy and sour: red and blue are gone within decimetres, and hardly anything in it scatters.
    private static readonly LiquidKind Acid = new()
    {
        Density = 1_830, Viscosity = 0.026, RefractiveIndex = 1.42, Absorption = new double3(7, 0.12, 9), Backscatter = new double3(0.002, 0.02, 0.002), BackscatterShare = 0.2, FreezingPoint = 283,
    };

    // White, and nothing is seen a centimetre under it.
    private static readonly LiquidKind Milk = LiquidKind.Water with { Backscatter = new double3(5, 5, 5), BackscatterShare = 0.02 };

    // Where the plates on each step lie, in metres to the east: the last so far on that the eye looks at it through water as deep.
    private static readonly double[] Columns = [-6, -2, 2, 10];

    private const double High = 5;

    private readonly RecordingLoggerProvider _log = new();

    private string Errors => string.Join('\n', _log.Entries.Where(static entry => entry.Level >= LogLevel.Warning).Select(static entry => entry.Message));

    public void Dispose() => _log.Dispose();

    // White and black plates lie on a bed of four steps. By how much they differ, as a share of the same without the liquid, is what the liquid leaves of an image: the
    // formula's, for each channel, whether it is blended or bent. Deeper than one sees into the kind there is nothing left of them, and no bed is drawn.
    // And where the bed looks as the opaque liquid reckons it, both look the same: along a beach that goes from dry to deep no edge or step comes in.
    [Theory]
    [InlineData("water")]
    [InlineData("acid")]
    public void An_image_fades_with_depth_by_its_liquids_own_values_and_a_bed_of_the_reckoned_colour_looks_as_before(string name)
    {
        var kind = name == "acid" ? Acid : LiquidKind.Water;
        double[] depths = [0.4, 1.2, 2.5, 7];
        var sight = ClearWaterRules.SightDepth(kind);
        using var folder = new TemporaryFolder();
        using var host = Start(nameof(ClearWaterTests) + " " + name, folder);
        var renderer = host.Game.Rendering;
        var root = new ReferenceFrames().Root;

        // Steps of 4 m from west to east.
        var steps = new BedSurface(Radius, Up, East, (east, _) => -depths[(int)Math.Clamp(Math.Floor(east / 4) + 2, 0, 3)], new HeightRange(-depths[^1], -depths[0]), kind);
        var options = new TerrainOptions { PixelError = 2, PoolSlots = 2048 };
        var camera = new GroundCamera(steps, new UniversePosition(root, default), Up, North) { EyeHeight = 14, Pitch = -1.5707 };
        var view = renderer.AddView(camera.Camera);
        renderer.ViewPass!.WindSeconds = 3;
        var terrain = renderer.AddTerrain(steps, camera.Centre, options);
        var plates = new List<MeshInstance>();
        foreach (var (column, depth) in depths.Index())
        {
            foreach (var isWhite in (bool[])[true, false])
            {
                plates.Add(Plate(renderer, root, Columns[column], isWhite ? 1.5 : -1.5, 0.02 - depth, isWhite));
            }
        }

        // And a pair high over the third step: bent, one sees how deep it lies itself.
        plates.Add(Plate(renderer, root, Columns[2], High + 1.5, -depths[0], isWhite: true));
        plates.Add(Plate(renderer, root, Columns[2], High - 1.5, -depths[0], isWhite: false));
        terrain.LiquidVisible = false;
        var dry = Shoot(host, terrain, folder, "dry", ClearWater.Off);
        terrain.LiquidVisible = true;
        var opaque = Shoot(host, terrain, folder, "opaque", ClearWater.Off);
        foreach (var water in (ClearWater[])[ClearWater.Blended, ClearWater.Bent])
        {
            var seen = Shoot(host, terrain, folder, water.ToString(), water);
            foreach (var (column, depth) in depths.Index())
            {
                var was = Contrast(dry, column, depth, view.Camera);

                // Less what the ripples mirror, which is the same in both.
                var now = Contrast(seen, column, depth, view.Camera) - Contrast(opaque, column, depth, view.Camera);
                var left = Left(kind, depth, depth);
                for (var channel = 0; channel < 3; channel++)
                {
                    // Deeper than one sees, the Node beside it may still be one that one sees into: no more than the formula leaves.
                    var drawn = now[channel] / was[channel];
                    var reckoned = depth < sight ? left[channel] : Math.Clamp(drawn, 0, left[channel]);
                    TestContext.Current.TestOutputHelper?.WriteLine($"{name} {water} {depth} m, channel {channel}: {drawn:F4} drawn, {reckoned:F4} reckoned");
                    Assert.True(Math.Abs(drawn - reckoned) < 0.012 + (0.06 * reckoned), $"{name}, {water}: at {depth} m channel {channel} keeps {drawn:F3} of the plates' contrast, not {reckoned:F3}.");
                }
            }

            var high = (Contrast(seen, 2, depths[0], view.Camera, High) - Contrast(opaque, 2, depths[0], view.Camera, High)).Y / Contrast(dry, 2, depths[0], view.Camera, High).Y;
            var itsOwn = Left(kind, water == ClearWater.Bent ? depths[0] : depths[2], depths[2]).Y;
            Assert.True(Math.Abs(high - itsOwn) < 0.012 + (0.06 * itsOwn), $"{name}, {water}: {depths[0]} m deep over a bed at {depths[2]} m keeps {high:F3} of the plates' contrast, not {itsOwn:F3}.");
        }

        foreach (var plate in plates)
        {
            renderer.RemoveMesh(plate);
        }

        // A beach of one in ten, its edge across the picture, looked at from 5 m up. And one that breaks off 1.5 m deep, where a straight look goes on to a bed too deep to see, which
        // must be there all the same: blended, as a bent look meets the edge where it is, and the opaque liquid doesn't know of that.
        foreach (var breaksOff in (bool[])[false, true])
        {
            terrain.Visible = false;
            var beach = new BedSurface(
                Radius, Up, East, (_, north) => north < 21 || !breaksOff ? Math.Clamp(-0.1 * (north - 6), -9, 2) : Math.Max(-1.5 - (2 * (north - 21)), -9), new HeightRange(-9, 2), kind);
            var walker = new GroundCamera(beach, camera.Centre, Up, North) { EyeHeight = 5, Pitch = -0.6 };
            view.Camera.Position = walker.Camera.Position;
            view.Camera.Orientation = walker.Camera.Orientation;
            terrain = renderer.AddTerrain(beach, camera.Centre, options);
            var reckoned = Shoot(host, terrain, folder, "beach " + breaksOff, ClearWater.Off);
            foreach (var water in breaksOff ? (ClearWater[])[ClearWater.Blended] : [ClearWater.Blended, ClearWater.Bent])
            {
                var (mean, most, where) = Difference(reckoned, Shoot(host, terrain, folder, $"beach {breaksOff} {water}", water));
                TestContext.Current.TestOutputHelper?.WriteLine($"{name} {water} beach, breaks off {breaksOff}: {mean:F2} of 255 off in the mean, {most} at most, at {where}");
                Assert.True(mean < 1.5 && most <= (breaksOff ? 20 : 12), $"{name}, {water}: a bed of the reckoned colour, {(breaksOff ? "breaking off" : "even")}, looks {mean:F2} of 255 unlike the opaque liquid in the mean and {most} at most, at {where}.");
            }
        }

        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);
    }

    // High over a sea too deep to see into the setting changes no bit and copies nothing, and neither does it in Anime. Close to that sea what swims in it shows by its own depth. And a View laid over another one shows through its
    // water what it has drawn itself, as when it is alone.
    [Fact]
    public void A_View_without_anything_to_see_into_is_as_before_and_one_over_another_sees_only_its_own()
    {
        using var folder = new TemporaryFolder();
        const string Title = nameof(ClearWaterTests) + " views";
        using var host = Start(Title, folder);
        var renderer = host.Game.Rendering;
        var root = new ReferenceFrames().Root;
        var options = new TerrainOptions { PixelError = 2, PoolSlots = 2048 };

        // Deep to the west, and a shoal to the east, past the picture's edge.
        var sea = new BedSurface(Radius, Up, East, static (east, _) => east < 4_000 ? -40 : -1, new HeightRange(-40, -1), LiquidKind.Water);
        var high = new GroundCamera(sea, new UniversePosition(root, default), Up, North) { EyeHeight = 400, Pitch = -0.9 };
        var view = renderer.AddView(high.Camera);
        renderer.ViewPass!.WindSeconds = 3;
        var terrain = renderer.AddTerrain(sea, high.Centre, options);
        var deep = Shoot(host, terrain, folder, "deep off", ClearWater.Off);
        Assert.Equal(deep.Samples, Shoot(host, terrain, folder, "deep", ClearWater.Bent).Samples);
        Assert.Equal(0, renderer.ViewPass.Behind!.Copies);

        // A plate half a metre down over 40 m of water and no bed, where the middle of the picture shows it: from above, at a slant, and so flat that the image already goes over into the
        // reflection. White and black differ by what its own depth leaves of them, and the light without an image is the deep water's, not that of a floor there.
        foreach (var (height, sine, half, isFlat) in ((double, double, float, bool)[])[(14, 1, 1.2f, false), (4, 0.56, 1.2f, false), (3, 0.088, 10, true)])
        {
            var low = new GroundCamera(sea, high.Centre, Up, North) { EyeHeight = height, Pitch = -Math.Min(Math.Asin(sine), 1.5707) };
            view.Camera.Position = low.Camera.Position;
            view.Camera.Orientation = low.Camera.Orientation;
            var across = Math.Sqrt(1 - (sine * sine));
            var below = across / LiquidKind.Water.RefractiveIndex;
            var swimmer = Plate(renderer, root, 0, (height * across / sine) + (0.5 * below / Math.Sqrt(1 - (below * below))), -0.5, isWhite: true, half);
            var (bare, seen) = (new double[2], new double[2]);
            var hidden = 0.0;
            foreach (var (i, grey) in ((float[])[0.05f, 0.8f]).Index())
            {
                swimmer.Albedo = new float3(grey, grey, grey);
                terrain.LiquidVisible = false;
                bare[i] = Middle(Shoot(host, terrain, folder, $"swimmer {sine} {grey} dry", ClearWater.Off));
                terrain.LiquidVisible = true;
                hidden = Middle(Shoot(host, terrain, folder, $"swimmer {sine} {grey} hidden", ClearWater.Off));
                seen[i] = Middle(Shoot(host, terrain, folder, $"swimmer {sine} {grey}", ClearWater.Bent));
            }

            renderer.RemoveMesh(swimmer);
            var shown = (seen[1] - seen[0]) / (bare[1] - bare[0]);
            var reckoned = Left(LiquidKind.Water, 0.5, 40, sine).Y;
            TestContext.Current.TestOutputHelper?.WriteLine($"swimmer at a sine of {sine}: {shown:F3} drawn, {reckoned:F3} reckoned; black {seen[0]:F4}, opaque {hidden:F4}");

            // Seen flat, ripples that lean to the eye mirror less than level water does: between that and nothing mirrored.
            var (least, greatest) = isFlat ? (0.9 * reckoned, reckoned / (1 - Mirrored(LiquidKind.Water, sine))) : ((0.92 * reckoned) - 0.012, (1.08 * reckoned) + 0.012);
            Assert.True(shown > least && shown < greatest, $"Half a metre down over deep water, at a sine of {sine}, {shown:F3} of the contrast is left, not {least:F3} to {greatest:F3}.");

            // The black plate is about as dark as deep water.
            Assert.True(Math.Abs(seen[0] - hidden) < 0.015, $"At a sine of {sine} a black plate half a metre down sends {seen[0]:F3} of green light and the deep water around it {hidden:F3}.");
        }

        // From high up, where only the shoal counts, its picture is a late one whether the eye looks to it or turns away.
        foreach (var heading in (double3[])[East, -East])
        {
            var turned = new GroundCamera(sea, high.Centre, Unit((Up * Radius) + (East * 3_500)), heading) { EyeHeight = 400, Pitch = -0.9 };
            view.Camera.Position = turned.Camera.Position;
            view.Camera.Orientation = turned.Camera.Orientation;
            var ago = renderer.ViewPass.Behind.Copies;
            Shoot(host, terrain, folder, "turned", ClearWater.Bent);
            Assert.True(renderer.ViewPass.Behind.Copies > ago, "Whether a View sees into its water depends on which way the eye looks.");
        }

        var copied = renderer.ViewPass.Behind.Copies;
        var shoal = new GroundCamera(sea, high.Centre, Unit((Up * Radius) + (East * 4_020)), North) { EyeHeight = 6, Pitch = -0.9 };
        view.Camera.Position = shoal.Camera.Position;
        view.Camera.Orientation = shoal.Camera.Orientation;
        view.ShadingPreset = ShadingPreset.Anime;
        var anime = Shoot(host, terrain, folder, "anime", ClearWater.Bent);
        Assert.Equal(anime.Samples, Shoot(host, terrain, folder, "anime off", ClearWater.Off).Samples);
        Assert.Equal(copied, renderer.ViewPass.Behind.Copies);
        view.ShadingPreset = ShadingPreset.Photoreal;

        foreach (var water in (ClearWater[])[ClearWater.Bent, ClearWater.Blended])
        {
            view.Area = new ViewArea(0.5f, 0.25f, 0.5f, 0.5f);
            var alone = Shoot(host, terrain, folder, "alone " + water, water);
            renderer.RemoveView(view);
            var under = renderer.AddView(high.Camera);
            var over = renderer.AddView(shoal.Camera);
            over.Area = view.Area;
            var both = Shoot(host, terrain, folder, "over " + water, water);
            var most = 0;
            for (var y = alone.Height / 4; y < 3 * alone.Height / 4; y++)
            {
                for (var x = alone.Width / 2; x < alone.Width; x++)
                {
                    for (var channel = 0; channel < 3; channel++)
                    {
                        most = Math.Max(most, Math.Abs(alone.Sample(x, y, channel) - both.Sample(x, y, channel)));
                    }
                }
            }

            Assert.True(most <= 1, $"{water}: a View over another one is {most} of 255 unlike itself alone.");
            renderer.RemoveView(under);
            renderer.RemoveView(over);
            view = renderer.AddView(shoal.Camera);
        }

        Assert.True(renderer.ViewPass.Behind.Copies > copied);

        // A steady Frame of it allocates nothing and its time can be read, as can every other part's. Whatever else changes meanwhile, it comes back as it was.
        var before = Shoot(host, terrain, folder, "before", ClearWater.Bent);
        renderer.Timings.MeasureViewParts = true;
        Allocations.AssertNone(host.Client.RunFrame, runs: 10);
        Assert.All(Enum.GetValues<ViewPart>(), part => Assert.True(renderer.Timings.LastViewPartMilliseconds(part) >= 0));
        Assert.True(!renderer.Timings.IsSupported || renderer.Timings.LastViewPartMilliseconds(ViewPart.ClearWater) > 0);
        var settings = renderer.Settings;
        foreach (var other in (RenderingSettings[])[settings with { Msaa = Msaa.X4 }, settings with { TemporalAa = true, RenderScale = 0.5f }, settings with { ClearWater = ClearWater.Blended }])
        {
            renderer.Settings = other;
            host.Client.RunFrame();
            host.Client.RunFrame();
        }

        // The window grows and shrinks again with it on: in the Frame of a new size the copy and its images have that size too.
        renderer.Settings = settings;
        foreach (var size in (int2[])[new int2(400, 300), new int2(200, 120), new int2(256, 144)])
        {
            // Asked for until it is there, as a desktop may pass over a single wish.
            Eventually.Until(
                () =>
                {
                    Sdl.Video.SetWindowSize(PresentTests.FindWindow(Title), size.X, size.Y);
                    host.Client.RunFrame();
                    return renderer.MainSwapchain.Extent == size;
                },
                "the swapchain follows the window's new size");
            Assert.Equal(size, renderer.ViewPass.Behind.Size);
        }

        Assert.Equal(before.Samples, Shoot(host, terrain, folder, "after", ClearWater.Bent).Samples);

        // Milk over a floor 5 cm down, and boards 30 cm above it that stand for a pier: their contact shadows and occlusion fall on the floor, of which nothing shows, and the milk
        // takes none for its own. So near under it, as the occlusion counts only for what is nearly as far away as the pixel it was made for; and a Mesh, as the milk's own bed isn't
        // drawn where it is deeper than one sees.
        terrain.Visible = false;
        renderer.RemoveView(view);
        var pool = new BedSurface(Radius, Up, East, static (_, north) => north < -3 ? 0.5 : -0.5, new HeightRange(-0.5, 0.5), Milk);
        var above = new GroundCamera(pool, high.Centre, Up, North) { EyeHeight = 6, Pitch = -1.5707 };
        renderer.AddView(above.Camera);
        terrain = renderer.AddTerrain(pool, high.Centre, options);
        Plate(renderer, root, 0, 4, -0.05, isWhite: true, half: 6);
        foreach (var (east, north) in ((double, double)[])[(-3, 1.5), (0, 2), (3, 1)])
        {
            Plate(renderer, root, east, north, 0.3, isWhite: true, half: 0.5f);
        }

        renderer.Light = new DirectionalLight(default, (Up * 0.5) + (East * 0.85), new float3(0.9f), 0.8f);
        renderer.Settings = renderer.Settings with { Shadows = ShadowQuality.Minimal };
        var without = Shoot(host, terrain, folder, "milk", ClearWater.Bent);
        renderer.Settings = renderer.Settings with { AmbientOcclusion = OcclusionQuality.High, ContactShadows = true };
        var copies = renderer.ViewPass.Behind.Copies;
        var with = Shoot(host, terrain, folder, "milk with both", ClearWater.Bent);
        Assert.True(renderer.ViewPass.Behind.Copies > copies, "No milk was drawn as liquid one sees into.");
        var off = 0;
        for (var y = 0; y < with.Height / 2; y++)
        {
            for (var x = 0; x < with.Width; x++)
            {
                // The boards, nearly white, are solid and have occlusion of their own at their edges.
                off = without.Sample(x, y, 1) < 200 ? Math.Max(off, Math.Abs(with.Sample(x, y, 1) - without.Sample(x, y, 1))) : off;
            }
        }

        Assert.True(off <= 1, $"Milk takes the occlusion or the contact shadows of what lies in it for its own: {off} of 255.");
        Assert.True(renderer.Gpu.ValidationErrorCount == 0, Errors);
    }

    // What the liquid leaves of a difference in light under it: water.slang's CLEAR. hit: how deep what is seen lies; bed: the bed there; sine: of the eye's angle to the level, 1 from
    // straight above.
    private static double3 Left(LiquidKind kind, double hit, double bed, double sine = 1)
    {
        var rules = ClearWaterRules.Of(ClearWater.Bent);
        var mirrored = Mirrored(kind, sine);
        var visible = Smooth(Math.Clamp((sine - rules.Flattest) / (rules.Steepest - rules.Flattest), 0, 1));
        var up = 1 / Math.Sqrt(1 - ((1 - (sine * sine)) / (kind.RefractiveIndex * kind.RefractiveIndex)));
        double3 left = default;
        for (var channel = 0; channel < 3; channel++)
        {
            var (a, b) = (kind.Absorption[channel], kind.Backscatter[channel]);
            var floor = double.Lerp(Seabed[channel], Sand[channel], Smooth(Math.Clamp((30 - bed) / 30, 0, 1)));
            var deep = 0.33 * b / (a + b);
            var whole = deep + ((floor - deep) * Math.Exp(-(a + b) * (1.18 + up) * bed));
            left[channel] = visible * 0.51 / (1 - (0.48 * whole)) * (1 - mirrored) * Math.Exp(-(((a + b) * 1.18) + ((a + (b / kind.BackscatterShare)) * up)) * hit);
        }

        return left;
    }

    // How much of the light level liquid mirrors, by Schlick.
    private static double Mirrored(LiquidKind kind, double sine)
    {
        var least = Math.Pow((kind.RefractiveIndex - 1) / (kind.RefractiveIndex + 1), 2);
        return least + ((1 - least) * Math.Pow(1 - sine, 5));
    }

    // terrain-nodes.slang's groundAlbedo of level ground under the sea.
    private static readonly double3 Seabed = new(0.10, 0.11, 0.10);
    private static readonly double3 Sand = new(0.40, 0.36, 0.26);

    private static double Smooth(double x) => x * x * (3 - (2 * x));

    // How much more light the white plate of a step sends than the black one, around the middle of each.
    private static double3 Contrast(PngImage image, int column, double depth, Camera camera, double north = 0)
    {
        // From 14 m over the level, without the bend, which moves them by less than they are wide.
        var metre = image.Height / (2 * Math.Tan(camera.VerticalFieldOfView / 2) * (14 + depth));
        var x = (image.Width / 2.0) + (Columns[column] * metre);
        double3 sum = default;
        foreach (var sign in (int[])[1, -1])
        {
            var y = (image.Height / 2.0) - ((north + (sign * 1.5)) * metre);
            for (var j = -2; j <= 2; j++)
            {
                for (var i = -2; i <= 2; i++)
                {
                    for (var channel = 0; channel < 3; channel++)
                    {
                        sum[channel] += sign * Linear(image.Sample((int)x + i, (int)y + j, channel) / 255.0) / 25;
                    }
                }
            }
        }

        return sum;
    }

    // The green light around the picture's middle, a few pixels wide and one high, as a flat look makes things low.
    private static double Middle(PngImage image)
    {
        var sum = 0.0;
        for (var x = -6; x < 6; x++)
        {
            sum += (Linear(image.Sample((image.Width / 2) + x, (image.Height / 2) - 1, 1) / 255.0) + Linear(image.Sample((image.Width / 2) + x, image.Height / 2, 1) / 255.0)) / 24;
        }

        return sum;
    }

    private static double Linear(double encoded) => encoded <= 0.04045 ? encoded / 12.92 : Math.Pow((encoded + 0.055) / 1.055, 2.4);

    private static (double Mean, int Most, int2 Where) Difference(PngImage a, PngImage b)
    {
        var (sum, most, where) = (0.0, 0, default(int2));
        for (var y = 0; y < a.Height; y++)
        {
            for (var x = 0; x < a.Width; x++)
            {
                for (var channel = 0; channel < 3; channel++)
                {
                    var off = Math.Abs(a.Sample(x, y, channel) - b.Sample(x, y, channel));
                    sum += off;
                    (most, where) = off > most ? (off, new int2(x, y)) : (most, where);
                }
            }
        }

        return (sum / (3.0 * a.Width * a.Height), most, where);
    }

    // A level square, of 2.4 m unless half says otherwise, its middle so many metres to the east and north of the place and so high.
    private static MeshInstance Plate(Renderer renderer, FrameId root, double east, double north, double height, bool isWhite, float half = 1.2f)
    {
        var (e, n, up) = (ToFloat(East) * half, ToFloat(North) * half, ToFloat(Up));
        var mesh = renderer.CreateMesh([new MeshVertex(-e - n, up), new MeshVertex(e - n, up), new MeshVertex(e + n, up), new MeshVertex(-e + n, up)], [0, 1, 2, 0, 2, 3]);
        var instance = renderer.AddMesh(mesh, new UniversePosition(root, (Unit((Up * Radius) + (East * east) + (North * north)) * (Radius + height))));
        instance.Albedo = isWhite ? new float3(0.8f, 0.8f, 0.8f) : new float3(0.05f, 0.05f, 0.05f);
        return instance;
    }

    private static float3 ToFloat(double3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    private static double3 Unit(double3 v) => v * (1 / Math.Sqrt(double3.Dot(v, v)));

    private static PngImage Shoot(TestHost host, TerrainInstance terrain, TemporaryFolder folder, string name, ClearWater water)
    {
        var renderer = host.Game.Rendering;
        renderer.Settings = renderer.Settings with { ClearWater = water };
        var quiet = 0;
        Eventually.Until(
            () =>
            {
                host.Client.RunFrame();
                quiet = terrain.Stats is { Requested: 0, Integrated: 0 } && terrain.Pool.PendingCount == 0 ? quiet + 1 : 0;
                return quiet >= 3;
            },
            "the terrain to settle");
        var path = folder.Combine("out", name + ".png");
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

    private TestHost Start(string title, TemporaryFolder folder)
    {
        var host = TestHost.Start(
            builder => builder
                .ConfigureLogging(logging => logging.AddProvider(_log))
                .UseClient()
                .UsePlatform()
                .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() })
                .UseRendering(new RenderingOptions { NoBrutalSplash = "Engine test, not distributed", MainWindow = new WindowOptions { Title = title, Size = new int2(256, 144) }, Validation = true }),
            []);
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.PostEffects = PostEffects.None with { Tonemapper = Rendering.Output.Tonemapper.Clip };
        renderer.Settings = renderer.Settings with { Shadows = ShadowQuality.Off, AmbientOcclusion = OcclusionQuality.Off, ContactShadows = false, TemporalAa = false };
        renderer.Light = new DirectionalLight(default, Up, new float3(0.9f), 0.15f);
        return host;
    }
}
