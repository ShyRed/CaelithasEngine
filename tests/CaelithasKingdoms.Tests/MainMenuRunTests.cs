using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Rendering;
using CaelithasEngine.Rendering.Tests.Screenshots;
using CaelithasEngine.UI;
using CaelithasKingdoms.Game;

namespace CaelithasKingdoms.Tests;

// Gpu: the game as shipped, splash included, driven by Scripted Runs on the real device (lavapipe under Xvfb in the
// nightly job) under validation. Each device alone reaches every main menu item and every setting, changes them, and
// quits through the menu. The settings come back from the settings file, and a menu Frame allocates nothing.
[Trait("Category", "Gpu")]
[Collection(SerialTests.Name)]
public sealed class MainMenuRunTests
{
    public enum Device
    {
        Gamepad,
        Keyboard,
        Mouse,
    }

    [Theory]
    [InlineData(Device.Gamepad)]
    [InlineData(Device.Keyboard)]
    [InlineData(Device.Mouse)]
    public void A_Scripted_Run_by_one_device_reaches_every_menu_item_and_setting_and_quits(Device device)
    {
        using var folder = new TemporaryFolder();
        var dark = folder.Combine("out", "dark.png");
        var light = folder.Combine("out", "light.png");
        // SDR, as on the nightly's lavapipe: with OS HDR on, Automatic would pick PQ, whose screenshots are 16-bit and
        // whose calibration Screen opens on its slider. The runs still switch the mode and back. Their
        // Quality is a chosen High, one step above the Medium they pick.
        var store = new InMemorySettingsStore { Text = """{ "RenderingSettings": { "Hdr": "Sdr" }, "KingdomsGraphics": { "Quality": "High" } }""" };
        string[] args = [.. Script(device, dark, light), "--validation", "--timeout", "300"];
        var started = TimeProvider.System.GetTimestamp();
        using var app = KingdomsGame.Build(args, builder =>
        {
            builder.SettingsStore = store;
            builder.UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() });
        });
        var renderer = app.Context.Rendering;

        var exitCode = (ExitCode)KingdomsGame.Run(app);
        var took = TimeProvider.System.GetElapsedTime(started);

        Assert.Equal(ExitCode.Passed, exitCode);
        Assert.True(renderer.Gpu.IsValidating, "The Khronos validation layer is not installed.");
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
        Assert.IsType<MainMenuScreen>(app.Context.Ui.Current);

        // What the run changed was saved when it left Settings.
        var saved = store.Text ?? string.Empty;
        Assert.Contains("\"Skin\": \"Light\"", saved, StringComparison.Ordinal);
        Assert.Contains("\"ReducedMotion\": true", saved, StringComparison.Ordinal);
        Assert.Contains("\"PadGlyphs\": \"Xbox\"", saved, StringComparison.Ordinal);
        Assert.Contains("\"Action\": \"OnFoot/Jump\"", saved, StringComparison.Ordinal);
        Assert.Contains("\"Shading\": \"Anime\"", saved, StringComparison.Ordinal);
        Assert.Contains("\"Quality\": \"Medium\"", saved, StringComparison.Ordinal);
        Assert.Contains("\"FieldOfViewDegrees\"", saved, StringComparison.Ordinal);

        // A screenshot in each Skin: the corner is the Skin's background. The nightly uploads them for a person to look at.
        AssertCorner(dark, Skin.Dark);
        AssertCorner(light, Skin.Light);
        Keep(dark, $"main-menu-{device}-dark".ToLowerInvariant());
        Keep(light, $"settings-{device}-light".ToLowerInvariant());

        // The main menu, steady: the Quit dialog closed, focus on Quit.
        app.Context.Client.RunFrame();
        Allocations.AssertNone(app.Context.Client.RunFrame, runs: 50);
        Assert.Equal(0, renderer.Gpu.ValidationErrorCount);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{renderer.Gpu.Info.Name}: the main menu Scripted Run by {device} took {took.TotalSeconds:F1} s, {app.Context.Client.FramesRun} Frames.");
    }

    // #271: a Scripted Run is not the player: what it does to the settings in memory never reaches their file. Only the
    // Settings screen's own save (above) does, and a run that never opens it leaves the file as it was. Under --settings
    // (#403) not even a save writes or creates it, and the game starts with what they name.
    [Theory]
    [InlineData("{\n  \"RenderingSettings\": { \"Hdr\": \"Sdr\" }\n}")]
    [InlineData(null, "--settings", "Quality=Low,Upscaler=fsr")]
    public void A_Scripted_Run_that_changes_RenderingSettings_leaves_the_settings_file_as_it_was(string? before, params string[] settings)
    {
        using var folder = new TemporaryFolder();
        var store = new InMemorySettingsStore { Text = before };
        using var app = KingdomsGame.Build([.. settings, "--wait", "3", "--quit", "--timeout", "60"], builder =>
        {
            builder.SettingsStore = store;
            builder.UseAssets(new AssetOptions { AssetsDirectory = folder.Combine("assets"), CacheDirectory = folder.GpuCache() });
        });
        var renderer = app.Context.Rendering;
        renderer.Settings = renderer.Settings with { Bloom = !renderer.Settings.Bloom };

        var exitCode = (ExitCode)KingdomsGame.Run(app);
        if (settings.Length > 0)
        {
            app.Context.Settings.Save();
            Assert.Equal(GraphicsQuality.Low, app.Context.Settings.Section(KingdomsGraphicsJson.Default.KingdomsGraphics).Value.Quality);
            Assert.Equal("fsr", renderer.Settings.Upscaler);
        }

        Assert.Equal(ExitCode.Passed, exitCode);
        Assert.Equal(before, store.Text);
    }

    private static void AssertCorner(string path, Skin skin)
    {
        var png = PngImage.Read(path);
        var background = skin.Palette.Background;
        int[] expected = [background.R, background.G, background.B];
        for (var c = 0; c < 3; c++)
        {
            Assert.True(Math.Abs(png.Sample(1, 1, c) - expected[c]) <= 2, $"{Path.GetFileName(path)}: channel {c} is {png.Sample(1, 1, c)}, the {skin.Name} background {expected[c]}.");
        }
    }

    // Copies a screenshot to artifacts/screenshots/kingdoms/, beside the renderer's goldens' mismatches.
    private static void Keep(string path, string name)
    {
        var folder = AppContext.BaseDirectory;
        while (folder is not null && Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)) != "artifacts")
        {
            folder = Path.GetDirectoryName(folder.TrimEnd(Path.DirectorySeparatorChar));
        }

        var target = Path.Combine(folder ?? Path.GetTempPath(), "screenshots", "kingdoms", name + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(path, target, overwrite: true);
    }

    // Every step names the control it expects focus on, or points at, by its text, so a failure says where the run got lost.
    private static string[] Script(Device device, string dark, string light) => device switch
    {
        Device.Gamepad =>
        [
            // The main menu after the splash, Play first (the dawn Scripted Run plays: DawnRunTests).
            "--expect-focus", "Play", "--screenshot", dark,

            // Settings, top to bottom.
            "--press", "PadButton/DPadDown", "--expect-focus", "Settings", "--press", "PadButton/South",
            "--expect-focus", "Skin", "--press", "PadButton/DPadRight", "--wait", "3", "--screenshot", light,
            "--press", "PadButton/DPadDown", "--expect-focus", "UI scale", "--press", "PadButton/DPadRight", "--press", "PadButton/DPadLeft",

            // Swapped, East confirms: it swaps them back.
            "--press", "PadButton/DPadDown", "--expect-focus", "Swap Confirm and Back on pads", "--press", "PadButton/South",
            "--press", "PadButton/East", "--expect-focus", "Swap Confirm and Back on pads",
            "--press", "PadButton/DPadDown", "--expect-focus", "Pad button glyphs", "--press", "PadButton/DPadRight",
            "--press", "PadButton/DPadDown", "--expect-focus", "Reduced motion", "--press", "PadButton/South",
            "--press", "PadButton/DPadDown", "--expect-focus", "HDR mode", "--press", "PadButton/DPadRight", "--press", "PadButton/DPadLeft",
            "--press", "PadButton/DPadDown", "--expect-focus", "Calibrate HDR", "--press", "PadButton/South",
            "--expect-focus", "Back", "--press", "PadButton/South", "--expect-focus", "Calibrate HDR",
            "--press", "PadButton/DPadDown", "--expect-focus", "Art style", "--press", "PadButton/DPadRight",
            "--press", "PadButton/DPadDown", "--expect-focus", "Graphics quality", "--press", "PadButton/DPadLeft",

            // The camera's own Screen, then Controls: rebind Jump's pad button, walk every row, cancel the reset.
            "--press", "PadButton/DPadDown", "--expect-focus", "Camera", "--press", "PadButton/South",
            "--expect-focus", "Field of view", "--press", "PadButton/DPadRight",
            .. Walk("PadButton/DPadDown", "Mouse speed", "Stick speed", "Invert the mouse up and down", "Invert the stick up and down", "Look from behind", "Back"),
            "--press", "PadButton/South", "--expect-focus", "Camera",
            "--press", "PadButton/DPadDown", "--expect-focus", "Controls", "--press", "PadButton/South",
            "--expect-focus", "Jump: keyboard", "--press", "PadButton/DPadDown", "--expect-focus", "Jump: pad",
            "--press", "PadButton/South", "--press", "PadButton/RightShoulder", "--expect-focus", "Jump: pad",
            .. Walk("PadButton/DPadDown", "Interact: keyboard", "Interact: pad", "Sprint: keyboard", "Sprint: pad", "Map: keyboard", "Map: pad", "Time warp: keyboard", "Time warp: pad", "Look from behind: keyboard", "Look from behind: pad", "Look around while riding: keyboard", "Look around while riding: pad", "Faster while riding: keyboard", "Slower while riding: keyboard", "Reset all controls"),
            "--press", "PadButton/South", "--expect-focus", "Cancel", "--press", "PadButton/East", "--expect-focus", "Reset all controls",
            "--press", "PadButton/DPadDown", "--expect-focus", "Back", "--press", "PadButton/South", "--expect-focus", "Controls",
            "--press", "PadButton/DPadDown", "--expect-focus", "Back", "--press", "PadButton/South", "--expect-focus", "Settings",

            // Credits: the engine's own entry, which is first, then back out.
            "--press", "PadButton/DPadDown", "--expect-focus", "Credits", "--press", "PadButton/South",
            "--expect-focus", "CaelithasEngine", "--press", "PadButton/South", "--expect-focus", "Licence texts",
            "--press", "PadButton/East", "--expect-focus", "CaelithasEngine", "--press", "PadButton/East",

            // Quit: the dialog opens on Cancel.
            "--press", "PadButton/DPadDown", "--expect-focus", "Quit", "--press", "PadButton/South",
            "--expect-focus", "Cancel", "--press", "PadButton/DPadUp", "--expect-focus", "Quit to desktop", "--press", "PadButton/South",
        ],
        Device.Keyboard =>
        [
            "--expect-focus", "Play", "--screenshot", dark,

            "--press", "Key/Down", "--expect-focus", "Settings", "--press", "Key/Enter",
            "--expect-focus", "Skin", "--press", "Key/Right", "--wait", "3", "--screenshot", light,
            "--press", "Key/Down", "--expect-focus", "UI scale", "--press", "Key/Right", "--press", "Key/Left",
            "--press", "Key/Down", "--expect-focus", "Swap Confirm and Back on pads", "--press", "Key/Enter", "--press", "Key/Enter",
            "--press", "Key/Down", "--expect-focus", "Pad button glyphs", "--press", "Key/Right",
            "--press", "Key/Down", "--expect-focus", "Reduced motion", "--press", "Key/Enter",
            "--press", "Key/Down", "--expect-focus", "HDR mode", "--press", "Key/Right", "--press", "Key/Left",
            "--press", "Key/Down", "--expect-focus", "Calibrate HDR", "--press", "Key/Enter",
            "--expect-focus", "Back", "--press", "Key/Enter", "--expect-focus", "Calibrate HDR",
            "--press", "Key/Down", "--expect-focus", "Art style", "--press", "Key/Right",
            "--press", "Key/Down", "--expect-focus", "Graphics quality", "--press", "Key/Left",

            "--press", "Key/Down", "--expect-focus", "Camera", "--press", "Key/Enter",
            "--expect-focus", "Field of view", "--press", "Key/Right",
            .. Walk("Key/Down", "Mouse speed", "Stick speed", "Invert the mouse up and down", "Invert the stick up and down", "Look from behind", "Back"),
            "--press", "Key/Enter", "--expect-focus", "Camera",
            "--press", "Key/Down", "--expect-focus", "Controls", "--press", "Key/Enter",
            "--expect-focus", "Jump: keyboard", "--press", "Key/Enter", "--press", "Key/J", "--expect-focus", "Jump: keyboard",
            .. Walk("Key/Down", "Jump: pad", "Interact: keyboard", "Interact: pad", "Sprint: keyboard", "Sprint: pad", "Map: keyboard", "Map: pad", "Time warp: keyboard", "Time warp: pad", "Look from behind: keyboard", "Look from behind: pad", "Look around while riding: keyboard", "Look around while riding: pad", "Faster while riding: keyboard", "Slower while riding: keyboard", "Reset all controls"),
            "--press", "Key/Enter", "--expect-focus", "Cancel", "--press", "Key/Escape", "--expect-focus", "Reset all controls",
            "--press", "Key/Down", "--expect-focus", "Back", "--press", "Key/Enter", "--expect-focus", "Controls",
            "--press", "Key/Escape", "--expect-focus", "Settings",

            "--press", "Key/Down", "--expect-focus", "Credits", "--press", "Key/Enter",
            "--expect-focus", "CaelithasEngine", "--press", "Key/Enter", "--expect-focus", "Licence texts",
            "--press", "Key/Escape", "--expect-focus", "CaelithasEngine", "--press", "Key/Escape",

            "--press", "Key/Down", "--expect-focus", "Quit", "--press", "Key/Enter",
            "--expect-focus", "Cancel", "--press", "Key/Up", "--expect-focus", "Quit to desktop", "--press", "Key/Enter",
        ],
        _ =>
        [
            // Dropdowns open on a click and take one on their options; a slider takes the click's position.
            "--point", "Play", "--screenshot", dark,

            .. Click("Settings"),
            .. Click("Skin"), .. Click("Light"), "--wait", "3", "--screenshot", light,
            .. Click("UI scale"),
            .. Click("Swap Confirm and Back on pads"), .. Click("Swap Confirm and Back on pads"),
            .. Click("Pad button glyphs"), .. Click("Xbox"),
            .. Click("Reduced motion"),
            .. Click("HDR mode"), .. Click("HDR10"), .. Click("HDR mode"), .. Click("Off (SDR)"),
            .. Click("Calibrate HDR"), .. Click("Back"),
            .. Click("Art style"), .. Click("Anime"),
            .. Click("Graphics quality"), .. Click("Medium"),

            .. Click("Camera"), .. Click("Field of view"), .. Click("Mouse speed"), .. Click("Stick speed"),
            .. Click("Invert the mouse up and down"), .. Click("Invert the stick up and down"), .. Click("Look from behind"), .. Click("Back"),

            // A click on a rebinding row listens; the middle button binds Jump.
            .. Click("Controls"),
            .. Click("Jump: keyboard"), "--press", "MouseButton/Middle", "--point", "Jump: keyboard",
            "--point", "Jump: pad", "--point", "Interact: keyboard", "--point", "Interact: pad", "--point", "Sprint: keyboard",
            "--point", "Sprint: pad", "--point", "Map: keyboard", "--point", "Map: pad",
            "--point", "Time warp: keyboard", "--point", "Time warp: pad", "--point", "Look from behind: keyboard", "--point", "Look from behind: pad",
            "--point", "Look around while riding: keyboard", "--point", "Look around while riding: pad", "--point", "Faster while riding: keyboard", "--point", "Slower while riding: keyboard",
            .. Click("Reset all controls"), .. Click("Cancel"),
            .. Click("Back"), .. Click("Back"),

            .. Click("Credits"), .. Click("CaelithasEngine"), "--point", "Licence texts", .. Click("Back"), .. Click("Back"),

            .. Click("Quit"), .. Click("Quit to desktop"),
        ],
    };

    private static string[] Click(string control) => ["--point", control, "--press", "MouseButton/Left"];

    private static IEnumerable<string> Walk(string press, params string[] controls) =>
        controls.SelectMany(control => new[] { "--press", press, "--expect-focus", control });
}
