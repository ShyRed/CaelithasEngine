using CaelithasEngine.Core.Assets;

namespace CaelithasEngine.UI;

/// <summary>A complete visual theme for the UI kit: colours, sizes and font. The kit draws from it and nothing else.</summary>
/// <remarks>
/// <para>
/// Screens never pick colours or sizes, so swapping the Skin restyles every Screen. The engine ships
/// <see cref="Light"/> and <see cref="Dark"/>; a game makes its own with a <c>with</c> expression or a new object.
/// Body text in both reaches 7:1 contrast on every surface it sits on, and focus, toggle and slider marks 3:1.
/// </para>
/// <para>
/// Setting <see cref="Ui.Skin"/> loads the font once and bakes the Skin's text sizes for the next Frame, so later
/// Frames rasterise nothing for Latin text.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// game.Ui.Skin = Skin.Light;
/// game.Ui.Skin = Skin.Dark with { Palette = Skin.Dark.Palette with { Accent = Srgb.Hex(0xFFB86C) } };
/// </code>
/// </example>
public sealed record Skin
{
    /// <summary>Dark text on light surfaces, for bright rooms.</summary>
    public static Skin Light { get; } = new()
    {
        Name = "Light",
        Palette = new SkinPalette
        {
            Background = Srgb.Hex(0xF4F5F7),
            Panel = Srgb.Hex(0xFFFFFF),
            Control = Srgb.Hex(0xE4E7EC),
            ControlFocused = Srgb.Hex(0xD3D8E0),
            Text = Srgb.Hex(0x11151B),
            Accent = Srgb.Hex(0x1A4FA0),
            OnAccent = Srgb.Hex(0xFFFFFF),
            Focus = Srgb.Hex(0xC24E00),
            Dim = new Srgb(0, 0, 0, 140),
        },
    };

    /// <summary>Light text on dark surfaces, the default.</summary>
    public static Skin Dark { get; } = new()
    {
        Name = "Dark",
        Palette = new SkinPalette
        {
            Background = Srgb.Hex(0x14171C),
            Panel = Srgb.Hex(0x1E232B),
            Control = Srgb.Hex(0x2A313C),
            ControlFocused = Srgb.Hex(0x3A4352),
            Text = Srgb.Hex(0xF2F4F7),
            Accent = Srgb.Hex(0x8CC4FF),
            OnAccent = Srgb.Hex(0x0B1220),
            Focus = Srgb.Hex(0xFFD166),
            Dim = new Srgb(0, 0, 0, 160),
        },
    };

    /// <summary>The name players see in settings, such as "Dark".</summary>
    public required string Name { get; init; }

    /// <summary>The colours, in sRGB as authored.</summary>
    public required SkinPalette Palette { get; init; }

    /// <summary>Text sizes and spacing.</summary>
    public SkinMetrics Metrics { get; init; } = new();

    /// <summary>The font for all text.</summary>
    public SkinFont Font { get; init; } = SkinFont.Default;
}

/// <summary>A Skin's colours. sRGB as authored: the UI target stays sRGB and the final pass shows white at paper white.</summary>
/// <remarks>
/// Pairs the kit draws: <see cref="Text"/> on <see cref="Background"/>, <see cref="Panel"/>, <see cref="Control"/> and
/// <see cref="ControlFocused"/>; <see cref="OnAccent"/> on <see cref="Accent"/>; <see cref="Accent"/> marks on
/// <see cref="Control"/>; the <see cref="Focus"/> ring on <see cref="Background"/> and <see cref="Panel"/>.
/// </remarks>
public sealed record SkinPalette
{
    /// <summary>Behind a Screen.</summary>
    public required Srgb Background { get; init; }

    /// <summary>Behind dialogs, dropdowns, tooltips and the details area.</summary>
    public required Srgb Panel { get; init; }

    /// <summary>The fill of a control at rest.</summary>
    public required Srgb Control { get; init; }

    /// <summary>The fill of the focused or hovered control, the second focus cue beside the ring.</summary>
    public required Srgb ControlFocused { get; init; }

    /// <summary>All text.</summary>
    public required Srgb Text { get; init; }

    /// <summary>Selected rows and tabs, a toggle that is on, a slider's filled part.</summary>
    public required Srgb Accent { get; init; }

    /// <summary>Text and marks on <see cref="Accent"/>.</summary>
    public required Srgb OnAccent { get; init; }

    /// <summary>The ring around the focused control.</summary>
    public required Srgb Focus { get; init; }

    /// <summary>Laid over a Screen behind a dialog; usually black with some alpha.</summary>
    public required Srgb Dim { get; init; }
}

/// <summary>A Skin's sizes, in pixels at a body text height of 18. The kit scales them all with the body text.</summary>
public sealed record SkinMetrics
{
    /// <summary>Title text height as a multiple of the body text height.</summary>
    public float TitleScale { get; init; } = 1.5f;

    /// <summary>The height of one control row.</summary>
    public float RowHeight { get; init; } = 46f;

    /// <summary>The gap between rows.</summary>
    public float Spacing { get; init; } = 8f;

    /// <summary>The margin inside rows, panels and the Screen.</summary>
    public float Padding { get; init; } = 18f;

    /// <summary>The corner radius of controls and panels.</summary>
    public float Rounding { get; init; } = 6f;

    /// <summary>The width of the focus ring.</summary>
    public float FocusWidth { get; init; } = 3f;

    /// <summary>The widest a Screen's column of controls gets.</summary>
    public float ColumnWidth { get; init; } = 640f;
}

/// <summary>A TrueType font for a Skin. Its bytes stay loaded for as long as the kit runs.</summary>
public sealed class SkinFont
{
    private const string DefaultAsset = "engine/fonts/notosans-regular.ttf";
    private static SkinFont? s_default;
    private readonly byte[] _ttf;

    private SkinFont(string name, byte[] ttf)
    {
        Name = name;
        _ttf = ttf;
    }

    /// <summary>Noto Sans Regular (SIL OFL 1.1): Latin, Greek and Cyrillic with fixed-width digits.</summary>
    /// <remarks>Embedded in this package as the Asset <c>engine/fonts/notosans-regular.ttf</c>; its notice is <c>engine/fonts/notosans-ofl.txt</c>.</remarks>
    public static SkinFont Default => s_default ??= new SkinFont("Noto Sans", ReadEmbedded(DefaultAsset));

    /// <summary>The font's name, for logs.</summary>
    public string Name { get; }

    internal ReadOnlySpan<byte> Ttf => _ttf;

    /// <summary>A font from the bytes of a TTF or OTF file, such as an Asset the game ships.</summary>
    /// <exception cref="ArgumentException"><paramref name="ttf"/> is empty.</exception>
    public static SkinFont FromBytes(string name, ReadOnlySpan<byte> ttf)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (ttf.IsEmpty)
        {
            throw new ArgumentException($"Font '{name}' has no bytes. Pass the whole TTF or OTF file.", nameof(ttf));
        }

        return new SkinFont(name, ttf.ToArray());
    }

    private static byte[] ReadEmbedded(string asset) =>
        new EmbeddedAssetSource(typeof(SkinFont).Assembly).TryRead(AssetName.Parse(asset), out var bytes)
            ? bytes
            : throw new InvalidOperationException($"The UI package lost its embedded Asset '{asset}'. Rebuild CaelithasEngine.UI.");
}

/// <summary>An 8-bit sRGB colour with straight alpha, as authored.</summary>
/// <param name="R">Red, 0 to 255.</param>
/// <param name="G">Green, 0 to 255.</param>
/// <param name="B">Blue, 0 to 255.</param>
/// <param name="A">Alpha, 0 (clear) to 255 (opaque).</param>
public readonly record struct Srgb(byte R, byte G, byte B, byte A = 255)
{
    /// <summary>An opaque colour from <c>0xRRGGBB</c>.</summary>
    public static Srgb Hex(uint rgb) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    // ImGui's packed colour: 0xAABBGGRR.
    internal uint Packed => R | ((uint)G << 8) | ((uint)B << 16) | ((uint)A << 24);
}
