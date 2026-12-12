using System.Runtime.InteropServices;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.UI;

// The BRUTAL splash (BRUTAL License v1.0, 2.2; ADR 0001): BRUTAL's logo, scaled but otherwise unaltered, on the Skin's
// background before any Screen. It fades in, holds, and fades out by itself; after a 1.5 s hold any press skips it.
// Decoding and scaling the logo run on a worker, which gets the Asset's bytes and hands back the pixels; the texture is
// an ImGui user texture, created and destroyed through the same texture protocol as the font atlas.
public sealed unsafe partial class Ui
{
    internal const float SplashFade = 0.25f;
    internal const float SplashSkippableAfter = 1.5f;
    internal const float SplashHold = 2.5f;

    // The logo fills half the window's width, and at most this share of its height.
    private const float SplashWidthShare = 0.5f;
    private const float SplashHeightShare = 0.4f;

    // A long Frame (a hitch, a debugger) must not eat the hold.
    private const float SplashMaxStep = 0.1f;

    private SplashPhase _splashPhase;
    private Task<SplashImage>? _splashDecode;
    private ImTextureDataPtr _splashTexture;
    private float _splashTime;
    private float _splashAspect;

    private enum SplashPhase
    {
        Waiting,
        Loading,
        Showing,
        Releasing,
        Done,
    }

    /// <summary>Whether the BRUTAL splash is on screen. Screens shown meanwhile appear once it ends; gameplay should wait for it too.</summary>
    /// <remarks>
    /// The BRUTAL License v1.0 asks for BRUTAL's logo before gameplay, and the kit shows it on every launch. To leave it
    /// out, name the written permission from Ahwoo Limited in <see cref="UiOptions.BrutalSplashPermission"/>.
    /// </remarks>
    public bool IsSplashShowing => _splashPhase is SplashPhase.Waiting or SplashPhase.Loading or SplashPhase.Showing;

    // The logo's opacity in the last Frame: 0 while it loads, then fading in to 1 and out to 0.
    internal float SplashOpacity { get; private set; }

    // Where the last Frame drew the logo, in UI coordinates.
    internal (float2 Min, float2 Max) SplashLogoRect { get; private set; }

    // Draws the splash instead of the Screens while it shows; afterwards frees its texture. Returns whether it drew.
    [HotPath]
    private bool DrawSplash()
    {
        switch (_splashPhase)
        {
            case SplashPhase.Done:
                return false;
            case SplashPhase.Releasing:
                ReleaseSplash();
                return false;
            case SplashPhase.Waiting:
                StartSplash();
                break;
            case SplashPhase.Loading when _splashDecode!.IsCompleted:
                UploadSplash();
                break;
            case SplashPhase.Showing:
                Advance();
                break;
        }

        if (_splashPhase == SplashPhase.Releasing)
        {
            SplashOpacity = 0f;
            return false;
        }

        var viewport = ImGui.GetMainViewport();
        var drawList = ImGui.GetForegroundDrawList(viewport);
        var min = viewport.Pos;
        var max = min + viewport.Size;
        drawList.AddRectFilled(in min, in max, Color(_skin.Palette.Background), 0f, ImDrawFlags.None);
        SplashOpacity = Opacity(_splashTime);
        if (_splashPhase == SplashPhase.Showing)
        {
            var size = LogoSize(viewport.Size);
            var logoMin = min + ((viewport.Size - size) / 2f);
            var logoMax = logoMin + size;
            float2? uvMin = null;
            float2? uvMax = null;
            var tint = new ImColor8(255, 255, 255, (byte)MathF.Round(SplashOpacity * 255f));
            // Built by hand: the binding's GetTexRef() hands back a reference that draws with a garbage texture id.
            drawList.AddImage(new ImTextureRef { _TexData = _splashTexture }, in logoMin, in logoMax, in uvMin, in uvMax, tint);
            SplashLogoRect = (logoMin, logoMax);
        }

        return true;
    }

    // Moves the splash along by this Frame's time; a press after the hold skips to the fade out.
    [HotPath]
    private void Advance()
    {
        var skippable = SplashFade + SplashSkippableAfter;
        var fadeOut = SplashFade + SplashHold;
        _splashTime += MathF.Min(ImGui.GetIO().DeltaTime, SplashMaxStep);
        if (_splashTime >= skippable && _splashTime < fadeOut && AnyPress())
        {
            _splashTime = fadeOut;
        }

        if (_splashTime >= fadeOut + SplashFade)
        {
            _splashPhase = SplashPhase.Releasing;
            _splashTexture.UnusedFrames = 0;
        }
    }

    private static float Opacity(float time) =>
        time < SplashFade ? time / SplashFade
        : time < SplashFade + SplashHold ? 1f
        : MathF.Max(0f, 1f - ((time - SplashFade - SplashHold) / SplashFade));

    // Any key, mouse button, wheel or pad input pressed this Frame.
    private static bool AnyPress()
    {
        for (var key = ImGuiKey.NamedKey_BEGIN; key < ImGuiKey.NamedKey_END; key++)
        {
            if (ImGui.IsKeyPressed(key, false))
            {
                return true;
            }
        }

        return false;
    }

    // The logo's size on screen: half the window's width, keeping its aspect.
    private float2 LogoSize(float2 window)
    {
        var width = MathF.Min(window.X * SplashWidthShare, window.Y * SplashHeightShare * _splashAspect);
        return new float2(width, width / _splashAspect);
    }

    // On the first Frame: the variant that stands out from the Skin's background, decoded at the size it will show.
    private void StartSplash()
    {
        var light = Contrast.Ratio(_skin.Palette.Background, new Srgb(255, 255, 255)) < Contrast.Ratio(_skin.Palette.Background, new Srgb(0, 0, 0));
        var asset = light ? SplashImage.BlackLogo : SplashImage.WhiteLogo;
        var viewport = ImGui.GetMainViewport();
        var scale = ImGui.GetIO().DisplayFramebufferScale.X;
        var width = (int)MathF.Ceiling(MathF.Min(viewport.Size.X * SplashWidthShare, viewport.Size.Y * SplashHeightShare * SplashImage.Aspect) * scale);
        _splashDecode = Task.Run(() => SplashImage.Decode(asset, Math.Max(width, 1)));
        _splashPhase = SplashPhase.Loading;
    }

    // Hands the decoded logo to ImGui as a user texture; the UI pass creates and uploads it this Frame.
    private void UploadSplash()
    {
        var image = _splashDecode!.IsCompletedSuccessfully
            ? _splashDecode.Result
            : throw new InvalidOperationException("The BRUTAL logo could not be decoded. Rebuild CaelithasEngine.UI.", _splashDecode.Exception);
        _splashDecode = null;

        // ImTextureData's constructor zeroes it and marks it destroyed; Create allocates the pixels.
        var data = (ImTextureData*)NativeMemory.AllocZeroed((nuint)sizeof(ImTextureData));
        data->Status = ImTextureStatus.Destroyed;
        data->TexID = ImTextureID.Invalid;
        _splashTexture = data;
        _splashTexture.Create(ImTextureFormat.RGBA32, image.Width, image.Height);
        image.Pixels.CopyTo(new Span<byte>((byte*)_splashTexture.GetPixels(), image.Pixels.Length));
        ImGui.Internal.RegisterUserTexture(_splashTexture);
        _splashAspect = (float)image.Width / image.Height;
        _splashTime = 0f;
        _splashPhase = SplashPhase.Showing;
    }

    // After the splash: once no Frame in flight samples the logo, asks the UI pass to destroy it, then frees it.
    [HotPath]
    private void ReleaseSplash()
    {
        if (_splashTexture.Status == ImTextureStatus.Destroyed)
        {
            ImGui.Internal.UnregisterUserTexture(_splashTexture);
            _splashTexture.DestroyPixels();
            NativeMemory.Free(_splashTexture.Ptr);
            _splashTexture = default;
            _splashPhase = SplashPhase.Done;
            return;
        }

        if (++_splashTexture.UnusedFrames >= ImGuiDrawData.DestroyAfterUnusedFrames)
        {
            _splashTexture.Status = ImTextureStatus.WantDestroy;
        }
    }
}
