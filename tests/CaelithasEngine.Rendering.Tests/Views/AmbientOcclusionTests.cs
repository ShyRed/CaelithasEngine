using Brutal.Numerics;
using Brutal.VulkanApi;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering.Graph;
using CaelithasEngine.Rendering.Swapchains;
using CaelithasEngine.Rendering.Views;
using CaelithasEngine.Universe;
using Microsoft.Extensions.Logging;
using TargetReadback = CaelithasEngine.Rendering.Tests.Views.ViewTests.TargetReadback;

namespace CaelithasEngine.Rendering.Tests.Views;

// Gpu: GTAO (AmbientOcclusion, gtao.slang) on the real device (lavapipe under Xvfb in CI), under synchronization validation,
// as TAA's history shows it.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class AmbientOcclusionTests : IDisposable
{
    private static readonly int2 Size = new(256, 256);

    private readonly RecordingLoggerProvider _log = new();

    public void Dispose() => _log.Dispose();

    // Issue 645: where something has just moved off a surface, TAA has no history to average the occlusion's noise with, and where it is about
    // to arrive the occlusion changes faster than that history. An arm passes 6 cm before pleated cloth 3 m away at 2 m/s; a hand, 1 cm thick,
    // almost on it; and a camera passes a bar as it would a trunk, which then uncovers the cloth by parallax alone. What was uncovered in the
    // last four Frames, and what the next two would hide, is as near the same Frames with 64 slices as the row allows, of its brightness.
    // With two slices it was 4.5% and 7.7% off for the arm, 2.3% and 2.5% for the hand and 1.3% by parallax (RTX 5090); with eight it is 1.6% and
    // 1.9%, 0.8% and 1.0%, and 0.5%.
    // gap: how far its back is from the cloth, and thick, in metres; step: how far it goes a Frame, or by parallax the camera.
    [Theory]
    [InlineData(0.06, 0.08, 0.0333, false, 0.025)]
    [InlineData(0.005, 0.01, 0.0333, false, 0.013)]
    [InlineData(1.5, 0.08, 0.03, true, 0.009)]
    public void What_something_passes_shows_no_more_grain_than_the_rest(double gap, double thick, double step, bool parallax, double most)
    {
        using var folder = new TemporaryFolder();
        using var host = TestHost.Start(builder => builder
            .ConfigureLogging(logging => logging.AddProvider(_log))
            .UseClient()
            .UsePlatform()
            .UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() })
            .UseRendering(new RenderingOptions
            {
                NoBrutalSplash = "Engine test, not distributed",
                MainWindow = new WindowOptions { Title = nameof(AmbientOcclusionTests), Size = Size },
                Validation = true,
            }));
        var renderer = host.Game.Rendering;
        renderer.Hdr = HdrMode.Sdr;
        renderer.Settings = renderer.Settings with
        {
            TemporalAa = true, RenderScale = 0.67f, Sharpness = 0, Shadows = ShadowQuality.Off, ContactShadows = false, AmbientOcclusion = OcclusionQuality.High, VSync = false,
        };
        var frame = new ReferenceFrames().Root;
        renderer.Light = new DirectionalLight(frame, new double3(0, 0, -1), new float3(1, 1, 1), 1f);
        const double Distance = 3;
        const double Fov = 0.25;
        const double Width = 0.1;
        const double Tall = 0.3;
        const int Steps = 12;

        // Cloth: a flat back, pleats 6 cm apart standing 2 cm out of it, and a shelf 20 cm deep over it.
        void Box(double3 at, float3 size, double turn = 0)
        {
            var box = renderer.AddMesh(Mesh(renderer, size), new UniversePosition(frame, at));
            box.Albedo = new float3(0.5f);
            box.Rotation = Rotation.About(double3.UnitY, turn);
        }

        Box(new double3(0, 0, -Distance - 0.5), new float3(6, 4, 1));
        for (var i = -24; i <= 24; i++)
        {
            Box(new double3(i * 0.06, 0, -Distance), new float3(0.03f, 4, 0.03f), Math.PI / 4);
        }

        Box(new double3(0, 0.35, -Distance + 0.1), new float3(6, 0.2f, 0.2f));
        var camera = new Camera { VerticalFieldOfView = Fov };
        var view = renderer.AddView(camera);
        var bar = renderer.AddMesh(Mesh(renderer, new float3((float)Width, (float)Tall, (float)thick)), new UniversePosition(frame, default));
        bar.Albedo = new float3(0.5f);
        using var readback = new TargetReadback(renderer.Gpu, Size, 4 * sizeof(ushort), VkImageAspectFlags.ColorBit, onArm: true);
        renderer.Graph.AddPass("post readback", RenderPhase.Capture, TargetReadback.Record, readback)
            .Use(renderer.PostTarget, ResourceAccess.TransferSource)
            .KeepAlive();
        var occlusion = renderer.ViewPass!.Occlusion;
        var back = Distance - 0.02 - gap;
        double Eye(int i) => parallax ? (i - (Steps / 2)) * step : 0;
        double Bar(int i) => parallax ? 0 : (i - (Steps / 2)) * step;
        void At(int i)
        {
            camera.Position = new UniversePosition(frame, new double3(Eye(i), 0, 0));
            bar.Position = new UniversePosition(frame, new double3(Bar(i), 0, -back + (thick / 2)));
        }

        At(0);
        host.Client.RunFrame();

        float[] Run(uint? slices)
        {
            occlusion.HeldSlices = slices;
            At(0);
            view.Cut();
            for (var f = 0; f < 40; f++)
            {
                host.Client.RunFrame();
            }

            for (var i = 1; i < Steps; i++)
            {
                At(i);
                host.Client.RunFrame();
            }

            At(Steps);
            readback.Arm();
            host.Client.RunFrame();
            renderer.Gpu.WaitIdle();
            var halves = readback.Read<ushort>();
            return [.. Enumerable.Range(0, Size.X * Size.Y).Select(i => (float)BitConverter.UInt16BitsToHalf(halves[(4 * i) + 1]))];
        }

        // Whether the cloth at a column of the last Frame was hidden after i steps.
        var half = Math.Tan(Fov / 2);
        bool Hidden(double column, int i)
        {
            var x = (Eye(Steps) + (((2 * column / Size.X) - 1) * half * Distance) - Eye(i)) / Distance;
            var (left, right) = (Bar(i) - (Width / 2) - Eye(i), Bar(i) + (Width / 2) - Eye(i));
            return x >= Math.Min(left / back, left / (back - thick)) && x <= Math.Max(right / back, right / (back - thick));
        }

        // Columns it doesn't hide now, less those at its edges, but did within the last four Frames, or would within the next two; and the rows
        // it passes, less its ends.
        int[] Columns(int first, int last) => [.. Enumerable.Range(4, Size.X - 8)
            .Where(x => ((double[])[x - 1.5, x + 2.5]).All(c => !Hidden(c, Steps) && Enumerable.Range(first, last - first + 1).Any(i => Hidden(c, i))))];
        var rows = (int)(Tall / 2 / (Distance * half) * (Size.Y / 2)) - 8;
        var (shown, reference) = (Run(null), Run(64));
        foreach (var (name, columns) in ((string, int[])[])[("just uncovered", Columns(Steps - 4, Steps - 1)), ("about to be hidden", Columns(Steps + 1, Steps + 2))])
        {
            if (parallax && columns.Length == 0)
            {
                // What the bar would hide next lies outside the View.
                continue;
            }

            Assert.True(columns.Length >= 10, $"Only {columns.Length} columns are {name}: the scene doesn't show what it should.");
            var (squares, brightness) = (0.0, 0.0);
            for (var y = (Size.Y / 2) - rows; y < (Size.Y / 2) + rows; y++)
            {
                foreach (var x in columns)
                {
                    var off = shown[(y * Size.X) + x] - reference[(y * Size.X) + x];
                    squares += off * off;
                    brightness += reference[(y * Size.X) + x];
                }
            }

            var count = 2 * rows * columns.Length;
            var error = Math.Sqrt(squares / count) / (brightness / count);
            TestContext.Current.TestOutputHelper?.WriteLine($"{name}: {error:P2} off the same Frames with 64 slices, over {columns.Length} columns");
            Assert.True(error < most, $"What is {name} is {error:P2} off the same Frames with 64 slices, over {most:P1}: it shows grain.");
        }

        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
    }

    private static Mesh Mesh(Renderer renderer, float3 size)
    {
        var (vertices, indices) = ViewTests.Cube();
        return renderer.CreateMesh([.. vertices.Select(v => new MeshVertex(new float3(v.Position.X * size.X, v.Position.Y * size.Y, v.Position.Z * size.Z), v.Normal))], indices);
    }
}
