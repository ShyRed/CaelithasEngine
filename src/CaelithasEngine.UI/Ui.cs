using Brutal.ImGuiApi;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Settings;

namespace CaelithasEngine.UI;

/// <summary>The UI kit: the Screens a game shows and the controls they draw with, styled only by the <see cref="Skin"/>.</summary>
/// <remarks>
/// <para>
/// <c>UseImGui()</c> creates it on the main thread, which owns it; reach it as <c>game.Ui</c>. Each Frame it draws the
/// top Screen over the whole window, in one column, and calls <see cref="IScreen.Draw"/> with itself. Controls are
/// immediate-mode: a Screen calls them every Frame and they report what the player did.
/// </para>
/// <para>
/// The kit keeps the usability rules (ui-and-input.md): every control is reachable with a pad, the keyboard or the
/// mouse; focus is always on a control and always drawn; Back closes the Screen or dialog and focus returns to the
/// control that opened it; the cursor hides while a pad or keys are in use; text is at least 18 px tall.
/// </para>
/// <para>
/// A Frame allocates nothing: pass labels as constants or cached strings, never strings built per Frame. Text after
/// <c>##</c> in a label is hidden and only tells two controls with the same text apart.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// sealed class MainMenu : IScreen
/// {
///     static readonly Dialog Quit = new("Quit the game?") { Confirm = "Quit", IsDestructive = true };
///     readonly SettingsScreen _settings = new();
///
///     public void Draw(Ui ui)
///     {
///         ui.Title("Main menu");
///         if (ui.Button("Play")) StartGame();
///         if (ui.Button("Settings")) ui.Show(_settings);
///         if (ui.Button("Quit")) ui.Open(Quit);
///         if (ui.Dialog(Quit) == DialogAnswer.Confirmed) QuitGame();
///     }
/// }
///
/// game.Ui.Show(new MainMenu());
/// </code>
/// </example>
public sealed unsafe partial class Ui
{
    // Rule 7 (research/ui-accessibility.md, section 2): body text is never under 18 px, and is at least this share of
    // the window height at a desk, or on the couch once a pad has been used.
    private const float MinimumBodyHeight = 18f;
    private const float DeskShare = 0.017f;
    private const float CouchShare = 0.024f;

    // SkinMetrics are in pixels at this body height.
    private const float ReferenceBodyHeight = 18f;

    private readonly ImGuiHost _host;
    private readonly PromptCache _prompts;
    private readonly List<ScreenEntry> _screens = [];
    private readonly Dictionary<SkinFont, LoadedFont> _fonts = [];
    private readonly IReadOnlyList<Skin> _skins;
    private readonly SettingsSection<UiSettings>? _settings;
    private Skin _skin;
    private float _scale = 1f;
    private bool _swapConfirmAndBack;
    private bool _reducedMotion;
    private Change _pending;
    private IScreen? _pendingScreen;
    private bool _drawing;

    // The splash is off where the kit is built by hand (tests, the benchmark tool); UseImGui() turns it on. With
    // settings, the kit starts from the player's UiSettings section and writes every change back into it.
    internal Ui(ImGuiHost host, bool brutalSplash = false, UiOptions? options = null, AppSettings? settings = null)
    {
        _host = host;
        _prompts = new PromptCache(host.Actions, host.Input.Platform);
        _splashPhase = brutalSplash ? SplashPhase.Waiting : SplashPhase.Done;
        _skins = (options ?? new UiOptions()).Skins;
        _skin = _skins[0];
        if (settings is not null)
        {
            _settings = settings.Section(UiSettingsJson.Default.UiSettings);
            Apply(_settings.Value);
        }

        host.Add(new Drawer(this));
    }

    private enum Change
    {
        None,
        Show,
        Back,
        Close,
    }

    /// <summary>The Screen on top, which the kit draws; null before the first <see cref="Show"/>.</summary>
    public IScreen? Current => _screens.Count == 0 ? null : _screens[^1].Screen;

    /// <summary>The look of every Screen. Setting it bakes the new font sizes in the next Frame. Default: the first of <see cref="Skins"/>.</summary>
    /// <remarks>Saved by name in <see cref="UiSettings.Skin"/>, like the kit's other settings.</remarks>
    public Skin Skin
    {
        get => _skin;
        set
        {
            _skin = value ?? throw new ArgumentNullException(nameof(value));
            Save();
        }
    }

    /// <summary>The Skins the player can pick, from <see cref="UiOptions.Skins"/>; the first is the default.</summary>
    public IReadOnlyList<Skin> Skins => _skins;

    /// <summary>The player's UI scale on top of the automatic size, from 0.75 to 2. Text never drops below 18 px.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 0.75 to 2.</exception>
    public float Scale
    {
        get => _scale;
        set
        {
            if (!(value is >= 0.75f and <= 2f))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "UI scale goes from 0.75 (75%) to 2 (200%).");
            }

            _scale = value;
            Save();
        }
    }

    /// <summary>Whether the pad's East button confirms and South goes back, as some players expect. Default: false.</summary>
    /// <remarks>Keys and the mouse never swap: Enter confirms and Escape goes back.</remarks>
    public bool SwapConfirmAndBack
    {
        get => _swapConfirmAndBack;
        set
        {
            _swapConfirmAndBack = value;
            Save();
        }
    }

    /// <summary>Whether the player asked for less motion. Default: false.</summary>
    /// <remarks>
    /// The game reads it to turn off camera shake, parallax, slides and other movement it adds. Fades in opacity stay
    /// (ui-kit.md): the kit's only motion is the splash's fade, so it changes nothing in the kit itself.
    /// </remarks>
    public bool ReducedMotion
    {
        get => _reducedMotion;
        set
        {
            _reducedMotion = value;
            Save();
        }
    }

    /// <summary>How much of the scene black covers, from 0, the default, to 1: for a cut to another place, which needs some Frames
    /// to stream in. Screens are drawn over it.</summary>
    /// <remarks>The game moves it, such as down over a quarter of a second, and up again once the place is there. It stays at
    /// <see cref="ReducedMotion"/> too, as fades do.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside 0 to 1.</exception>
    public float Curtain
    {
        get;
        set => field = value is >= 0f and <= 1f ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "The curtain goes from 0 (open) to 1 (black).");
    }

    /// <summary>Whether moving past the last control of a Screen's column goes to the first, and back. Default: true.</summary>
    public bool WrapsFocus { get; set; } = true;

    /// <summary>The kind of device the player used last. While a Screen is shown and it is not the mouse, the cursor hides and hover is off.</summary>
    public ActiveDevice ActiveDevice => _host.Input.ActiveDevice;

    /// <summary>Shows <paramref name="screen"/> on top, with focus on its first control. Back returns to the one below.</summary>
    /// <remarks>Called while a Screen draws, it takes effect after this Frame's Screen is drawn.</remarks>
    public void Show(IScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        _pending = Change.Show;
        _pendingScreen = screen;
        if (!_drawing)
        {
            ApplyPending();
        }
    }

    /// <summary>Closes the Screen on top and returns focus to the control that showed it. The first Screen stays.</summary>
    /// <remarks>The kit calls it when the player presses Back (B or Escape) with no dialog or dropdown open.</remarks>
    public void Back()
    {
        _pending = Change.Back;
        if (!_drawing)
        {
            ApplyPending();
        }
    }

    /// <summary>Closes every Screen, for gameplay. The kit draws nothing and gives the cursor back to the game as it was before the first Screen.</summary>
    /// <remarks>Called while a Screen draws, it takes effect after this Frame's Screen is drawn.</remarks>
    public void Close()
    {
        _pending = Change.Close;
        if (!_drawing)
        {
            ApplyPending();
        }
    }

    private void ApplyPending()
    {
        switch (_pending)
        {
            case Change.Show:
                if (_screens.Count > 0)
                {
                    _screens[^1] = _screens[^1] with { Focus = _focus, Scroll = _screenWindow.IsNull() ? 0f : _screenWindow.Scroll.Y };
                }

                _screens.Add(new ScreenEntry(_pendingScreen!, default, 0f));
                EnterScreen(default, 0f);
                break;
            case Change.Back when _screens.Count > 1:
                _screens.RemoveAt(_screens.Count - 1);
                EnterScreen(_screens[^1].Focus, _screens[^1].Scroll);
                break;
            case Change.Close:
                _screens.Clear();
                EnterScreen(default, 0f);
                break;
        }

        _host.Input.OwnsPointer = _screens.Count > 0;

        _pending = Change.None;
        _pendingScreen = null;
    }

    private void EnterScreen(ImGuiID focus, float scroll)
    {
        _wantScroll = scroll;
        (_wantFocus, _reveals) = (focus, true);
        _focusFirst = true;
        _focus = default;
        _dialog = null;
    }

    // The saved settings over the defaults: a Skin by name, else the first; a value out of range keeps its default.
    private void Apply(UiSettings saved)
    {
        foreach (var skin in _skins)
        {
            if (skin.Name == saved.Skin)
            {
                _skin = skin;
            }
        }

        _scale = saved.Scale is >= 0.75f and <= 2f ? saved.Scale : 1f;
        _swapConfirmAndBack = saved.SwapConfirmAndBack;
        _reducedMotion = saved.ReducedMotion;
        _padGlyphs = saved.PadGlyphs is { } family && family != GlyphFamily.KeyboardMouse && Enum.IsDefined(family) ? family : null;
    }

    // Writes the kit's settings into the section, for the next AppSettings.Save. Only setters call it, never a Frame.
    private void Save()
    {
        if (_settings is null)
        {
            return;
        }

        _settings.Value = new UiSettings
        {
            // The default Skin is saved as none, so the file holds only what the player changed (app-host.md).
            Skin = ReferenceEquals(_skin, _skins[0]) ? string.Empty : _skin.Name,
            Scale = _scale,
            SwapConfirmAndBack = _swapConfirmAndBack,
            ReducedMotion = _reducedMotion,
            PadGlyphs = _padGlyphs,
        };
    }

    private readonly record struct ScreenEntry(IScreen Screen, ImGuiID Focus, float Scroll);

    private readonly record struct LoadedFont(ImFontPtr Font)
    {
        // Body text height per pixel of ImGui font size, measured from the glyphs once the font is first used.
        public float GlyphRatio { get; init; }
    }

    // Draws the kit first among the host's drawers, inside the UI pass.
    private sealed class Drawer(Ui ui) : IImGuiDrawer
    {
        [HotPath]
        public void Draw() => ui.DrawFrame();
    }
}
