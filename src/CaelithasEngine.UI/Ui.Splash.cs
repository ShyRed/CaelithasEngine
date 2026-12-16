using System.Runtime.InteropServices;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.UI;

// The BRUTAL splash (BRUTAL License v1.0, 2.2; ADR 0022): BRUTAL's logo, scaled but otherwise unaltered, on the Skin's
// background before any Screen. It fades in, holds, and fades out by itself; after a 1.5 s hold any press skips it.
// Decoding and scaling the logo run on a worker, which gets the Asset's name and a width and hands back the pixels.
// The texture is an ImGui user texture, created and destroyed through the same protocol as the font atlas. When the
// window grows past the texture, or shrinks to under half of it, a worker scales the logo again and the new texture
// replaces the old, which is freed once no Frame in flight samples it.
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
    private string? _splashAsset;
    private Task<SplashImage>? _splashDecode;
    private ImTextureDataPtr _splashTexture;
    private ImTextureDataPtr _splashRetired;
    private float _splashTime;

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

    // The worker scaling the logo, from the Frame that starts it until the Frame that uploads its result; null otherwise.
    internal Task? SplashDecode => _splashDecode;

    // The width of the texture the logo draws from; 0 before it loads.
    internal int SplashTextureWidth => _splashTexture.IsNull() ? 0 : _splashTexture.Width;

    // Draws the splash instead of the Screens while it shows; afterwards frees its textures. Returns whether it drew.
    [HotPath]
    private bool DrawSplash()
    {
        if (_splashPhase == SplashPhase.Done)
        {
            return false;
        }

        Retire();
        if (_splashPhase == SplashPhase.Releasing)
        {
            ReleaseSplash();
            return false;
        }

        var viewport = ImGui.GetMainViewport();
        var width = TextureWidthFor(viewport.Size);
        if (_splashDecode is { IsCompleted: true })
        {
            UploadSplash();
        }
        else if (_splashDecode is null && width > 0 && NeedsTexture(width))
        {
            StartDecode(width);
        }

        if (_splashPhase == SplashPhase.Showing)
        {
            Advance();
        }

        if (_splashPhase == SplashPhase.Releasing)
        {
            SplashOpacity = 0f;
            return false;
        }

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
    private static float2 LogoSize(float2 window)
    {
        var width = MathF.Max(MathF.Min(window.X * SplashWidthShare, window.Y * SplashHeightShare * SplashImage.Aspect), 0f);
        return new float2(width, width / SplashImage.Aspect);
    }

    // The texture width the logo needs in this window, in pixels; 0 while the window has no size.
    private static int TextureWidthFor(float2 window)
    {
        var scale = ImGui.GetIO().DisplayFramebufferScale.X;
        var width = (int)MathF.Ceiling(LogoSize(window).X * scale);
        return Math.Min(width, SplashImage.SourceWidth);
    }

    // A texture serves while it is at least as wide as the logo shows and at most twice as wide, so the GPU's bilinear
    // filter neither magnifies nor minifies by more than 2. A new one waits until the last one retired is freed.
    private bool NeedsTexture(int width) =>
        _splashTexture.IsNull()
        || (_splashRetired.IsNull() && (width > _splashTexture.Width || width * 2 <= _splashTexture.Width));

    // The variant that stands out from the Skin's background, chosen once, decoded at the width it will show at.
    private void StartDecode(int width)
    {
        if (_splashAsset is null)
        {
            var background = _skin.Palette.Background;
            var light = Contrast.Ratio(background, new Srgb(255, 255, 255)) < Contrast.Ratio(background, new Srgb(0, 0, 0));
            _splashAsset = light ? SplashImage.BlackLogo : SplashImage.WhiteLogo;
        }

        var asset = _splashAsset;
        _splashDecode = Task.Run(() => SplashImage.Decode(asset, width));
        if (_splashPhase == SplashPhase.Waiting)
        {
            _splashPhase = SplashPhase.Loading;
        }
    }

    // Hands the decoded logo to ImGui as a user texture; the UI pass creates and uploads it this Frame. A texture it
    // replaces is retired.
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
        ImTextureDataPtr texture = data;
        texture.Create(ImTextureFormat.RGBA32, image.Width, image.Height);
        image.Pixels.CopyTo(new Span<byte>((byte*)texture.GetPixels(), image.Pixels.Length));
        ImGui.Internal.RegisterUserTexture(texture);
        if (!_splashTexture.IsNull())
        {
            _splashRetired = _splashTexture;
            _splashRetired.UnusedFrames = 0;
        }

        _splashTexture = texture;
        if (_splashPhase == SplashPhase.Loading)
        {
            _splashTime = 0f;
            _splashPhase = SplashPhase.Showing;
        }
    }

    // After the splash: retires the last texture, drops a decode still running, and ends once nothing is left to free.
    [HotPath]
    private void ReleaseSplash()
    {
        if (_splashRetired.IsNull() && !_splashTexture.IsNull())
        {
            _splashRetired = _splashTexture;
            _splashRetired.UnusedFrames = 0;
            _splashTexture = default;
        }

        _splashDecode = null;
        if (_splashRetired.IsNull() && _splashTexture.IsNull())
        {
            _splashPhase = SplashPhase.Done;
        }
    }

    // A retired texture is no longer drawn: once no Frame in flight samples it, asks the UI pass to destroy it, then frees it.
    [HotPath]
    private void Retire()
    {
        if (_splashRetired.IsNull())
        {
            return;
        }

        if (_splashRetired.Status == ImTextureStatus.Destroyed)
        {
            ImGui.Internal.UnregisterUserTexture(_splashRetired);
            _splashRetired.DestroyPixels();
            NativeMemory.Free(_splashRetired.Ptr);
            _splashRetired = default;
            return;
        }

        if (++_splashRetired.UnusedFrames >= ImGuiDrawData.DestroyAfterUnusedFrames)
        {
            _splashRetired.Status = ImTextureStatus.WantDestroy;
        }
    }
}
