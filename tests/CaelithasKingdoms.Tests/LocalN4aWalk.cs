using System.Globalization;
using Brutal.Numerics;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Core.Settings;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Fsr;
using CaelithasEngine.UI;
using CaelithasKingdoms.Game;

namespace CaelithasKingdoms.Tests;

// THROWAWAY: N4a's walk, never committed. Slice 23's 60 s walk with --measure 0 right after Play for start-up (the
// committed MeasureStep records the terrain), then the walk. Photoreal, SDR, the Quality's own settings.
// Env: N4A_OUT (required), N4A_CACHE (N4A_OUT/cache; delete it for a cold run), N4A_QUALITY (High), N4A_WALK (60),
// N4A_SIZE (1920x1080), N4A_SETTINGS (extra RenderingSettings JSON, e.g. `, "Device": "Radeon"`),
// N4A_GRAPHICS (extra KingdomsGraphics JSON, e.g. `, "RenderScale": 1`).
[Trait("Category", "LocalMeasure")]
[Collection(SerialTests.Name)]
public sealed class LocalN4aWalk
{
    [Fact]
    public void Measure()
    {
        var root = Environment.GetEnvironmentVariable("N4A_OUT") ?? throw new InvalidOperationException("N4A_OUT");
        var cache = Environment.GetEnvironmentVariable("N4A_CACHE") ?? Path.Combine(root, "cache");
        var quality = Environment.GetEnvironmentVariable("N4A_QUALITY") ?? "High";
        var walk = Environment.GetEnvironmentVariable("N4A_WALK") ?? "60";
        var extra = Environment.GetEnvironmentVariable("N4A_SETTINGS") ?? "";
        var graphics = Environment.GetEnvironmentVariable("N4A_GRAPHICS") ?? "";
        var size = Environment.GetEnvironmentVariable("N4A_SIZE") is { } s ? new int2(int.Parse(s.Split('x')[0], CultureInfo.InvariantCulture), int.Parse(s.Split('x')[1], CultureInfo.InvariantCulture)) : new int2(1920, 1080);
        var store = new InMemorySettingsStore { Text = $$"""{ "RenderingSettings": { "Hdr": "Sdr" {{extra}} }, "KingdomsGraphics": { "Quality": "{{quality}}", "Shading": "Photoreal" {{graphics}} } }""" };
        string[] args =
        [
            "--expect-focus", "Play", "--press", "Key/Enter",
            "--measure", "0:" + Path.Combine(root, "start.json"),
            "--press", "Key/T", "--until", "sunrise+150m", "--press", "Key/T",
            "--settle", "--screenshot", Path.Combine(root, "meadow.png"),
            "--face", "255", "--settle", "--screenshot", Path.Combine(root, "edge.png"),
            "--hold", "Key/W", "--hold", "Key/ShiftLeft",
            "--measure", walk + ":" + Path.Combine(root, "walk.json"),
            "--release", "Key/ShiftLeft", "--release", "Key/W",
            "--settle", "--screenshot", Path.Combine(root, "interior.png"),
            "--quit", "--timeout", "3600",
        ];
        var pack = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "packs"));
        var dawn = new DawnFeature();
        var builder = EngineApp.CreateBuilder(args)
            .SettingsFile(FileSettingsStore.DefaultPath(KingdomsInfo.Title))
            .UseClient(KingdomsActions.OnFoot)
            .Use(dawn)
            .UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = KingdomsInfo.Title } })
            .UseGameDefaults()
            .UseFsr();
        builder.SettingsStore = store;
        builder.UseRendering(new RenderingOptions { MainWindow = new WindowOptions { Title = "Forest", Size = size } });
        builder.UseAssets(new AssetOptions { AssetsDirectory = Path.Combine(root, "assets"), PacksDirectory = pack, CacheDirectory = cache });
        using var app = builder.Build();
        var scene = dawn.Scene!;
        scene.Menu = new MainMenuScreen(app.Context, scene);
        app.Context.Ui.Show(scene.Menu);
        Assert.Equal(ExitCode.Passed, (ExitCode)KingdomsGame.Run(app));
    }
}
