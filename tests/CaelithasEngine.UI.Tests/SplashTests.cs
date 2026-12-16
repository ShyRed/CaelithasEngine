using Brutal.Numerics;
using CaelithasEngine.Core.Actions;
using CaelithasEngine.Core.Assets;
using CaelithasEngine.Core.Hosting;
using CaelithasEngine.Platform;
using CaelithasEngine.Rendering;

namespace CaelithasEngine.UI.Tests;

// The BRUTAL splash (BRUTAL License v1.0, 2.2; ADR 0001), driven headless: shown before any Screen, legible on the
// Skin, skippable only after its hold, and gone with its texture afterwards.
[Collection(SerialTests.Name)]
public sealed class SplashTests
{
    private const float Skippable = Ui.SplashFade + Ui.SplashSkippableAfter;
    private const float Ends = Ui.SplashFade + Ui.SplashHold + Ui.SplashFade;

    public enum Press
    {
        Key,
        PadConfirm,
        Click,
    }

    [Theory]
    [InlineData(Press.Key)]
    [InlineData(Press.PadConfirm)]
    [InlineData(Press.Click)]
    public void Splash_PressedBeforeTheHoldEnds_StaysThenSkipsOnceItHasHeld(Press press)
    {
        using var host = new UiTestHost(splash: true);
        host.Platform.ConnectPad(PadType.Xbox360);
        host.Ui.Show(new Menu());
        var time = ShowLogo(host);

        time += RunUntil(host, time, 1f);
        time += Do(host, press);
        Assert.True(host.Ui.IsSplashShowing, "A press before the hold ended skipped the splash.");
        Assert.Equal(1f, host.Ui.SplashOpacity);
        Assert.Empty(host.Ui.Controls.ToArray());

        time += RunUntil(host, time, Skippable);
        time += Do(host, press);
        time += RunWhileShowing(host);

        Assert.True(time < Ends - (Ui.SplashFade / 2f), $"The splash ended after {time:F2} s, as if the press after the hold did nothing.");
        host.RunFrame();
        Assert.NotEmpty(host.Ui.Controls.ToArray());
    }

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void Splash_LeftAlone_ShowsALegibleLogoThenEndsAndFreesItsTexture(string skin)
    {
        using var host = new UiTestHost(splash: true);
        host.Ui.Skin = skin == "Light" ? Skin.Light : Skin.Dark;
        host.Recorder.KeepPixels = true;
        host.Ui.Show(new Menu());
        var time = ShowLogo(host);
        var (_, logo, size) = host.Recorder.Created[^1];
        var (min, max) = host.Ui.SplashLogoRect;
        var drawn = max - min;

        // Scaled, not altered: the logo keeps its aspect, is drawn no larger than its texture, and fills a quarter of the
        // window's width at least. Most of it (the wordmark) stands out from the Skin's background by 3:1 or more.
        Assert.Equal(SplashImage.Aspect, (float)size.X / size.Y, 0.01f);
        Assert.Equal(SplashImage.Aspect, drawn.X / drawn.Y, 0.01f);
        Assert.InRange(drawn.X, 1280f / 4f, size.X);
        Assert.True(ContrastingShare(host.Recorder.Pixels[logo], host.Ui.Skin.Palette.Background) > 0.5, "The logo is hard to see on this Skin.");
        host.Recorder.KeepPixels = false;
        Allocations.AssertNone(host.RunFrame, runs: 20);
        time += 30 * UiTestHost.FrameSeconds;

        time += RunWhileShowing(host);
        host.RunFrames(10);

        Assert.Equal(Ends, time, 0.05f);
        Assert.Contains(host.Recorder.Destroyed, destroyed => destroyed.Texture == logo);
        Assert.Empty(host.Recorder.Problems);
    }

    // A window that starts with no size, then goes fullscreen while the logo shows: the logo waits for a size, is
    // scaled again for the larger window instead of drawn magnified, and every texture it used is freed.
    [Fact]
    public void Splash_WindowSizedLateThenEnlarged_RedrawsFromAWideEnoughTextureAndFreesEveryOne()
    {
        using var host = new UiTestHost(splash: true);
        host.Platform.Resize(host.Window, new int2(0, 0));
        host.RunFrames(5);
        Assert.Equal(0, host.Ui.SplashTextureWidth);
        Assert.True(host.Ui.IsSplashShowing);

        // The recorder flags the Frames with no display, which the UI pass skips.
        host.Recorder.Problems.Clear();
        host.Platform.Resize(host.Window, new int2(1280, 800));
        ShowLogo(host);
        var small = host.Ui.SplashTextureWidth;
        Assert.InRange(small, 640, 1279);

        // Frames move the splash's fake time at once, but the worker scales the logo in real time: wait for it between
        // Frames, or a slow machine runs the splash out before the new texture arrives.
        host.Platform.Resize(host.Window, new int2(3840, 2160));
        Eventually.Until(
            () =>
            {
                host.RunFrame();
                return host.Ui.SplashDecode is not null;
            },
            "a worker starts scaling the logo for the larger window");
        Eventually.Until(() => host.Ui.SplashDecode!.IsCompleted, "the worker has scaled the logo");
        Eventually.Until(
            () =>
            {
                host.RunFrame();
                return host.Ui.SplashTextureWidth > small || !host.Ui.IsSplashShowing;
            },
            "the logo is scaled again for the larger window, or the splash ends");
        Assert.True(host.Ui.IsSplashShowing, "The splash ended still drawing the logo from the texture for the smaller window.");
        host.RunFrame();
        var (min, max) = host.Ui.SplashLogoRect;
        Assert.InRange(max.X - min.X, 1920f * 0.99f, host.Ui.SplashTextureWidth);

        RunWhileShowing(host);
        host.RunFrames(10);

        var logos = host.Recorder.Created.Where(created => MathF.Abs(((float)created.Size.X / created.Size.Y) - SplashImage.Aspect) < 0.01f).ToArray();
        Assert.Equal(2, logos.Length);
        Assert.All(logos, logo => Assert.Contains(host.Recorder.Destroyed, destroyed => destroyed.Texture == logo.Texture));
        Assert.Empty(host.Recorder.Problems);
    }

    // An app that renders without UseImGui() would show no splash: Build() fails before any window opens.
    [Fact]
    public void Build_RenderingWithoutTheSplash_FailsNamingUseImGuiAndTheOptOut()
    {
        using var platform = new FakePlatform();
        var builder = EngineApp.CreateBuilder([]).UseClient().UsePlatform(platform).UseAssets().UseRendering();

        var error = Assert.Throws<InvalidOperationException>(() => builder.Build());

        Assert.Contains("builder.UseImGui()", error.Message, StringComparison.Ordinal);
        Assert.Contains("UiOptions.BrutalSplashPermission", error.Message, StringComparison.Ordinal);
    }

    // Runs Frames until the logo is visible, while a worker decodes it; returns the splash's time so far.
    private static float ShowLogo(UiTestHost host)
    {
        Eventually.Until(
            () =>
            {
                host.RunFrame();
                return host.Ui.SplashOpacity > 0f;
            },
            "the BRUTAL logo shows");
        return UiTestHost.FrameSeconds;
    }

    private static float RunUntil(UiTestHost host, float time, float until)
    {
        var frames = (int)MathF.Ceiling((until - time) / UiTestHost.FrameSeconds);
        host.RunFrames(frames);
        return frames * UiTestHost.FrameSeconds;
    }

    private static float RunWhileShowing(UiTestHost host)
    {
        var frames = 0;
        while (host.Ui.IsSplashShowing && frames < 1000)
        {
            host.RunFrame();
            frames++;
        }

        return frames * UiTestHost.FrameSeconds;
    }

    // Presses, and returns the time the Frames for it took.
    private static float Do(UiTestHost host, Press press)
    {
        switch (press)
        {
            case Press.Key:
                host.Tap(Key.Space);
                return 3 * UiTestHost.FrameSeconds;
            case Press.PadConfirm:
                host.Tap(PadButton.South);
                return 3 * UiTestHost.FrameSeconds;
            default:
                host.Click(new float2(640f, 400f));
                return 4 * UiTestHost.FrameSeconds;
        }
    }

    // The share of the logo's opaque pixels that reach 3:1 against the background.
    private static double ContrastingShare(byte[] pixels, Srgb background)
    {
        var (opaque, contrasting) = (0, 0);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 128)
            {
                continue;
            }

            opaque++;
            if (Contrast.Ratio(new Srgb(pixels[i], pixels[i + 1], pixels[i + 2]), background) >= 3.0)
            {
                contrasting++;
            }
        }

        return (double)contrasting / opaque;
    }

    private sealed class Menu : IScreen
    {
        public void Draw(Ui ui)
        {
            ui.Title("Main menu");
            ui.Button("Play");
        }
    }
}
