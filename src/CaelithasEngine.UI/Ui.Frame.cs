using Brutal.ImGuiApi;
using Brutal.ImGuiApi.Internal;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.UI;

// One Frame of the kit: font, sizes and style from the Skin, the top Screen in a window over the whole display, then
// focus kept on a control, wrapping, Back and the details area.
public sealed unsafe partial class Ui
{
    // Every character a Skin bakes when it loads: printable ASCII and Latin-1. Other scripts rasterise on first use.
    private static readonly string WarmText = MakeWarmText();

    private SkinFont? _fontSource;
    private ImFontPtr _font;
    private float _glyphRatio;
    private float _bodySize;
    private float _titleSize;
    private float _unit;
    private Skin? _styledSkin;
    private float _styledUnit;
    private ImFontPtr _warmFont;
    private float _warmBody;
    private float _warmTitle;
    private float _measuredBody;

    private UiControl[] _controls = new UiControl[64];
    private UiControl[] _lastControls = new UiControl[64];
    private int _controlCount;
    private int _lastControlCount;
    private ImGuiID _focus;
    private ImGuiID _wantFocus;

    // Whether the control that takes the focus is to be scrolled into view: a press starts from what is in view.
    private bool _reveals;
    private bool _focusFirst;

    // Where a Screen that was just entered is scrolled to, or null. All Screens share a window, and one left as a taller Screen was
    // scrolled would jump in its second Frame, with a press in that Frame starting from where the focused row had been.
    private float? _wantScroll;
    private bool _takeFocus;
    private ImGuiWindowPtr _screenWindow;
    private float _columnX;
    private float _columnWidth;
    private bool _inPopup;
    private float _popupWidth;
    private bool _back;
    private bool _popupOpenLastFrame;
    private readonly char[] _details = new char[512];
    private int _detailsLength;
    private readonly char[] _focusedText = new char[128];
    private int _focusedTextLength;

    // The controls of the last Frame, in the order drawn, for tests and the gallery.
    internal ReadOnlySpan<UiControl> Controls => _lastControls.AsSpan(0, _lastControlCount);

    // The focused control after the last Frame.
    internal uint FocusedControl { get; private set; }

    // How many Frames drew a Screen: Scripted Run steps count them, so the splash doesn't use up their wait.
    internal long ScreenFrames { get; private set; }

    // Puts a Scripted Run's pointer on a control of the last Frame; the mouse becomes the Active Device. One that a low window doesn't show
    // is scrolled to its middle first, as a player's wheel would, and the next Frame has it elsewhere: point again.
    internal void PointAt(in UiControl control)
    {
        var middle = (control.Min + control.Max) / 2f;
        var (top, height) = (_screenWindow.Pos.Y, _screenWindow.Size.Y);
        if (control.Window.Ptr == _screenWindow.Ptr && (middle.Y < top || middle.Y > top + height))
        {
            _wantScroll = MathF.Max(0f, _screenWindow.Scroll.Y + middle.Y - top - (height / 2f));
        }

        _host.Input.PointAt(middle);
    }

    // The text the focused control showed when it was last drawn, for Scripted Run messages.
    internal ReadOnlySpan<char> FocusedText => _focusedText.AsSpan(0, _focusedTextLength);

    // The control under the mouse in the last Frame, or 0.
    internal uint HoveredControl { get; private set; }

    // The top of the details strip in the last Frame; the window's height without one.
    internal float DetailsTop { get; private set; }

    // Whether the last Frame drew a focus ring.
    internal bool FocusRingDrawn { get; private set; }

    // Body text height in pixels, measured from the baked glyphs: the top of 'd' to the bottom of 'p'.
    internal float MeasuredBodyHeight => _measuredBody;

    // Moves focus to a control in the next Frame, as a test's starting point.
    internal void FocusForTest(uint control)
    {
        _wantFocus = new ImGuiID(control);
        _focusFirst = false;
    }

    private float Px(float metric) => metric * _unit;

    [HotPath]
    private void DrawFrame()
    {
        // The BRUTAL splash comes before every Screen (Ui.Splash.cs); Screens shown meanwhile wait.
        if (DrawSplash())
        {
            _lastControlCount = 0;
            return;
        }

        if (Curtain > 0f)
        {
            var screen = ImGui.GetMainViewport();
            var (low, high) = (screen.Pos, screen.Pos + screen.Size);
            ImGui.GetBackgroundDrawList(screen).AddRectFilled(in low, in high, new ImColor8(0, 0, 0, (byte)MathF.Round(Curtain * 255f)), 0f, ImDrawFlags.None);
        }

        if (_screens.Count == 0)
        {
            _lastControlCount = 0;
            return;
        }

        var io = ImGui.GetIO();
        io.ConfigNavSwapGamepadButtons = _swapConfirmAndBack;
        UseFont();
        var viewport = ImGui.GetMainViewport();
        SizeText(viewport.Size.Y);
        StyleFromSkin();
        Prewarm();

        // A dropdown open last Frame took this Back itself (ImGui closes it in NewFrame); a dialog handles its own.
        _back = !_popupOpenLastFrame && BackPressed();
        _controlCount = 0;
        _detailsLength = 0;
        HoveredControl = 0;
        FocusRingDrawn = false;
        _hasRows = false;

        var position = viewport.Pos;
        var size = viewport.Size;
        ImGui.SetNextWindowPos(in position, ImGuiCond.Always, null);
        ImGui.SetNextWindowSize(in size, ImGuiCond.Always);
        if (_wantScroll is { } scroll)
        {
            var place = new float2(0f, scroll);
            ImGui.SetNextWindowScroll(in place);
            _wantScroll = null;
        }

        ImGui.Begin("##screen"u8, ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoBringToFrontOnFocus);
        ImGui.PushFont(_font, _bodySize);
        _screenWindow = ImGui.Internal.GetCurrentWindow();
        _columnWidth = MathF.Min(Px(_skin.Metrics.ColumnWidth), size.X - (2f * Px(_skin.Metrics.Padding)));
        _columnX = (size.X - _columnWidth) / 2f;

        // Screens are numbered by depth, so two Screens with a "Back" button never share an id.
        ImGui.PushID(_screens.Count);
        _drawing = true;
        try
        {
            _screens[^1].Screen.Draw(this);
        }
        finally
        {
            _drawing = false;
            EndRows(_columnX, _columnWidth);
            ImGui.PopID();
        }

        var popupOpen = ImGui.IsPopupOpen(""u8, ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);
        if (!popupOpen)
        {
            KeepFocus();
            Wrap();
        }

        DrawDetails(size);
        ImGui.PopFont();
        ImGui.End();

        _popupOpenLastFrame = popupOpen;
        if (_back && _pending == Change.None)
        {
            _pending = Change.Back;
        }

        ApplyPending();
        (_lastControls, _controls) = (_controls, _lastControls);
        _lastControlCount = _controlCount;
        FocusedControl = ImGui.Internal.GetFocusID();
        ScreenFrames++;
    }

    // Focus is always on a control: the wanted one, else the last one focused, else the first. ImGui drops focus
    // when the player clicks empty space or the focused control goes away.
    [HotPath]
    private void KeepFocus()
    {
        var focused = ImGui.Internal.GetFocusID();
        var index = Find(focused);
        if (index < 0)
        {
            var target = Find(_wantFocus != default ? _wantFocus : _focus);
            if (target < 0)
            {
                target = First();
            }

            if (target >= 0)
            {
                ref readonly var control = ref _controls[target];
                ImGui.Internal.SetFocusID(control.ImGuiId, control.Window);
                ImGui.Internal.SetNavCursorVisibleAfterMove();
                index = target;
            }
        }

        _wantFocus = default;
        _focusFirst = false;
        if (index >= 0)
        {
            _focus = _controls[index].ImGuiId;
            if (_focus != focused && _controls[index].Window.Ptr != _screenWindow.Ptr)
            {
                // It took the place of a control that is gone, and may be out of its area's view: again next Frame, which scrolls.
                _wantFocus = _focus;
            }
        }
    }

    // Single-column Screens wrap from the last control to the first and back (XAG 112). Popups wrap on their own.
    private void Wrap()
    {
        var context = ImGui.GetCurrentContext();
        var navWindow = context.NavWindow;
        if (!WrapsFocus || navWindow.IsNull() || navWindow.RootWindow.Ptr != _screenWindow.Ptr)
        {
            return;
        }

        if (!_hasRows)
        {
            ImGui.Internal.NavMoveRequestTryWrapping(navWindow, ImGuiNavMoveFlags.LoopY);
        }
        else if (context.NavMoveDir is ImGuiDir.Up or ImGuiDir.Down && ImGui.Internal.NavMoveRequestButNoResultYet())
        {
            // Nothing lies that way, or only an area that a low window doesn't show. ImGui would wrap to the area's own other end,
            // or to the row in view there: go on into the area, or to the Screen's first or last control, which scrolls into view.
            var isUp = context.NavMoveDir == ImGuiDir.Up;
            var beyond = InNextArea(Find(_focus), isUp ? -1 : 1);
            var target = beyond >= 0 ? beyond : isUp ? Last() : First();
            ImGui.Internal.NavMoveRequestCancel();
            (_wantFocus, _reveals) = (target < 0 ? default : _controls[target].ImGuiId, true);
        }
    }

    // Rule 5: the focused control's tooltip also shows in a fixed area at the bottom, because pads cannot hover.
    private void DrawDetails(float2 size)
    {
        DetailsTop = size.Y;
        if (_detailsLength == 0)
        {
            return;
        }

        var padding = Px(_skin.Metrics.Padding);
        var text = _details.AsSpan(0, _detailsLength);
        var wrap = _columnWidth - (2f * padding);
        var textSize = ImGui.CalcTextSize(text, false, wrap);
        var origin = _screenWindow.Pos;
        var max = origin + new float2(_columnX + _columnWidth, size.Y - padding);
        var min = new float2(origin.X + _columnX, max.Y - textSize.Y - (2f * padding));
        DetailsTop = min.Y;
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(in min, in max, Color(_skin.Palette.Panel), Px(_skin.Metrics.Rounding), ImDrawFlags.None);
        var at = min + new float2(padding, padding);
        float4? clip = null;
        drawList.AddText(_font, _bodySize, in at, Color(_skin.Palette.Text), text, wrap, in clip);
    }

    private bool BackPressed() =>
        ImGui.IsKeyPressed(ImGuiKey.Escape, false)
        || ImGui.IsKeyPressed(_swapConfirmAndBack ? ImGuiKey.GamepadFaceDown : ImGuiKey.GamepadFaceRight, false);

    private void UseFont()
    {
        var source = _skin.Font;
        if (ReferenceEquals(source, _fontSource))
        {
            return;
        }

        if (!_fonts.TryGetValue(source, out var loaded))
        {
            // ImGui owns the copy and frees it with its context.
            var ttf = source.Ttf;
            var memory = ImGui.MemAlloc((nuint)ttf.Length);
            ttf.CopyTo(new Span<byte>((void*)(nint)memory, ttf.Length));
            var font = ImGui.GetIO().Fonts.AddFontFromMemoryTTF(memory, ttf.Length, ReferenceBodyHeight, new ImFontConfigPtr(null), default);
            loaded = new LoadedFont(font) { GlyphRatio = BodyHeightAt(font, 100f) / 100f };
            _fonts[source] = loaded;
        }

        _fontSource = source;
        _font = loaded.Font;
        _glyphRatio = loaded.GlyphRatio;
    }

    // Body text height from the font's own glyphs: XAG 101 measures from the highest ascender to the lowest descender.
    private static float BodyHeightAt(ImFontPtr font, float size)
    {
        var baked = font.GetFontBaked(size, -1f);
        var top = baked.FindGlyph('d');
        var bottom = baked.FindGlyph('p');
        return bottom.Y1 - top.Y0;
    }

    // Body text: the larger of 18 px and the window share, times the player's scale, never under 18 px. The ImGui
    // size is rounded up to a whole pixel so few sizes get baked.
    private void SizeText(float displayHeight)
    {
        var share = _host.Input.PadUsed ? CouchShare : DeskShare;
        var body = MathF.Max(MinimumBodyHeight, MathF.Max(MinimumBodyHeight, displayHeight * share) * _scale);
        _bodySize = MathF.Ceiling(body / _glyphRatio);
        _titleSize = MathF.Ceiling(body * _skin.Metrics.TitleScale / _glyphRatio);
        _unit = _bodySize * _glyphRatio / ReferenceBodyHeight;
    }

    // Bakes the Skin's two sizes for every warm character, so a size's first use never rasterises mid-menu. It looks up
    // each glyph rather than measuring text: at 128 px and up, ImGui's measuring loads only advances, not glyph images.
    private void Prewarm()
    {
        if (_warmFont.Ptr == _font.Ptr && _warmBody == _bodySize && _warmTitle == _titleSize)
        {
            return;
        }

        foreach (var size in (ReadOnlySpan<float>)[_bodySize, _titleSize])
        {
            var baked = _font.GetFontBaked(size, -1f);
            foreach (var c in WarmText)
            {
                baked.FindGlyph(c);
            }
        }

        _warmFont = _font;
        _warmBody = _bodySize;
        _warmTitle = _titleSize;
        _measuredBody = BodyHeightAt(_font, _bodySize);
    }

    private void StyleFromSkin()
    {
        if (ReferenceEquals(_styledSkin, _skin) && _styledUnit == _unit)
        {
            return;
        }

        var style = ImGui.GetStyle();
        var metrics = _skin.Metrics;
        var palette = _skin.Palette;
        var padding = Px(metrics.Padding);
        var spacing = Px(metrics.Spacing);
        style.WindowPadding = new float2(padding, padding);
        style.FramePadding = new float2(padding / 2f, spacing);
        style.ItemSpacing = new float2(spacing, spacing);
        style.ItemInnerSpacing = new float2(spacing, spacing);
        style.WindowRounding = 0f;
        style.ChildRounding = 0f;
        style.PopupRounding = Px(metrics.Rounding);
        style.FrameRounding = Px(metrics.Rounding);
        style.WindowBorderSize = 0f;
        style.ChildBorderSize = 0f;
        style.PopupBorderSize = 0f;
        style.ScrollbarSize = spacing * 1.5f;
        style.ScrollbarRounding = spacing;

        ref var colors = ref style.Colors;
        colors[(int)ImGuiCol.Text] = Float(palette.Text);
        colors[(int)ImGuiCol.WindowBg] = Float(palette.Background);
        colors[(int)ImGuiCol.ChildBg] = default;
        colors[(int)ImGuiCol.PopupBg] = Float(palette.Panel);
        colors[(int)ImGuiCol.Border] = Float(palette.Control);
        colors[(int)ImGuiCol.ModalWindowDimBg] = Float(palette.Dim);
        colors[(int)ImGuiCol.ScrollbarBg] = default;
        // The only sign that more follows, so it has a mark's contrast.
        colors[(int)ImGuiCol.ScrollbarGrab] = Float(palette.Accent);
        colors[(int)ImGuiCol.ScrollbarGrabHovered] = Float(palette.Accent);
        colors[(int)ImGuiCol.ScrollbarGrabActive] = Float(palette.Accent);

        // The kit draws its own focus ring from the Skin.
        colors[(int)ImGuiCol.NavCursor] = default;
        _styledSkin = _skin;
        _styledUnit = _unit;
    }

    // Records a control the kit just added to ImGui: its focus twin. Takes focus if it is the one wanted.
    [HotPath]
    private bool Register(ControlKind kind, ReadOnlySpan<char> text, out float2 min, out float2 max)
    {
        var id = ImGui.GetItemID();
        min = ImGui.GetItemRectMin();
        max = ImGui.GetItemRectMax();
        var window = ImGui.Internal.GetCurrentWindow();
        if (_controlCount == _controls.Length)
        {
            Array.Resize(ref _controls, _controls.Length * 2);
            Array.Resize(ref _lastControls, _controls.Length);
        }

        _controls[_controlCount++] = new UiControl(id, kind, min, max, _inPopup, window, string.GetHashCode(text));
        var take = _takeFocus
            || (!_inPopup && _wantFocus != default && _wantFocus == id)
            || (!_inPopup && _wantFocus == default && _focusFirst);
        if (take)
        {
            ImGui.Internal.SetFocusID(id, window);
            ImGui.Internal.SetNavCursorVisibleAfterMove();

            if (_inRows || _reveals)
            {
                // The area may have scrolled away from it, or the Screen of a low window.
                _reveals = false;
                ImGui.Internal.ScrollToItem(default);
            }

            // A popup that appears runs ImGui's own nav init next Frame, which would pick its first item instead.
            ImGui.SetItemDefaultFocus();
            _takeFocus = false;
            if (!_inPopup)
            {
                _wantFocus = default;
                _focusFirst = false;
            }
        }

        // ImGui counts the nav-focused item as hovered unless asked not to. LongText's scrolling child lies over its own
        // focus twin, so the pointer is on the child's window and the twin counts as hovered through it.
        var hover = kind == ControlKind.LongText
            ? ImGuiHoveredFlags.NoNavOverride | ImGuiHoveredFlags.AllowWhenOverlappedByWindow
            : ImGuiHoveredFlags.NoNavOverride;
        if (ImGui.IsItemHovered(hover))
        {
            HoveredControl = (uint)id;
        }

        var focused = ImGui.IsItemFocused();
        if (focused)
        {
            _focusedTextLength = Math.Min(text.Length, _focusedText.Length);
            text[.._focusedTextLength].CopyTo(_focusedText);
        }

        return focused;
    }

    private int Find(ImGuiID id)
    {
        if (id == default)
        {
            return -1;
        }

        for (var i = 0; i < _controlCount; i++)
        {
            if (!_controls[i].InPopup && _controls[i].ImGuiId == id)
            {
                return i;
            }
        }

        return -1;
    }

    private int First()
    {
        for (var i = 0; i < _controlCount; i++)
        {
            if (!_controls[i].InPopup)
            {
                return i;
            }
        }

        return -1;
    }

    // The nearest control before or after one that lies in another window, an area's, where that has it in view; -1 if the next one
    // is in the same window.
    private int InNextArea(int from, int step)
    {
        if (from < 0)
        {
            return -1;
        }

        for (var i = from + step; i >= 0 && i < _controlCount; i += step)
        {
            ref readonly var control = ref _controls[i];
            if (control.InPopup)
            {
                continue;
            }

            if (control.Window.Ptr == _controls[from].Window.Ptr)
            {
                return -1;
            }

            var middle = (control.Min.Y + control.Max.Y) / 2f;
            var view = control.Window.InnerRect;
            if (middle > view.Min.Y && middle < view.Max.Y)
            {
                return i;
            }
        }

        return -1;
    }

    private int Last()
    {
        for (var i = _controlCount - 1; i >= 0; i--)
        {
            if (!_controls[i].InPopup)
            {
                return i;
            }
        }

        return -1;
    }

    private static ImColor8 Color(Srgb color) => new(color.R, color.G, color.B, color.A);

    private static float4 Float(Srgb color) => new(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);

    private static string MakeWarmText()
    {
        var chars = new char[(127 - 32) + (256 - 160)];
        var count = 0;
        for (var c = 32; c < 127; c++)
        {
            chars[count++] = (char)c;
        }

        for (var c = 160; c < 256; c++)
        {
            chars[count++] = (char)c;
        }

        return new string(chars);
    }
}

/// <summary>What kind of control a <see cref="UiControl"/> is.</summary>
internal enum ControlKind
{
    Button,
    Toggle,
    Slider,
    Dropdown,
    Option,
    ListItem,
    Tab,
    DialogConfirm,
    DialogCancel,
    LongText,
    Rebinding,
}

/// <summary>One control drawn in a Frame: its focus twin in ImGui's nav, where it is, whether it sits in a popup, and the hash of the text it shows, by which a Scripted Run names it.</summary>
internal readonly record struct UiControl(ImGuiID ImGuiId, ControlKind Kind, float2 Min, float2 Max, bool InPopup, ImGuiWindowPtr Window, int TextHash = 0)
{
    public uint Id => (uint)ImGuiId;
}
