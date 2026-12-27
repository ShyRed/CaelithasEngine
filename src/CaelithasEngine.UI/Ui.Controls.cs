using System.Globalization;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.UI;

// The controls. Each is a full-width row built on ImGui's InvisibleButton with nav on, so ImGui's spatial nav, mouse
// activation on release and Back come with it; the kit draws it from the Skin and registers its focus twin.
public sealed unsafe partial class Ui
{
    private Dialog? _dialog;
    private bool _dialogOpening;
    private ImGuiID _dialogReturn;
    private bool _dragsTrack;

    /// <summary>A heading in the title size.</summary>
    [HotPath]
    public void Title(ReadOnlySpan<char> text)
    {
        UseWhileDrawing();
        ImGui.SetCursorPosX(_columnX);
        ImGui.PushFont(_font, _titleSize);
        ImGui.Text(text);
        ImGui.PopFont();
    }

    /// <summary>Body text, wrapped to the column.</summary>
    [HotPath]
    public void Text(ReadOnlySpan<char> text)
    {
        UseWhileDrawing();
        ImGui.SetCursorPosX(_columnX);
        ImGui.PushTextWrapPos(_columnX + _columnWidth);
        ImGui.Text(text);
        ImGui.PopTextWrapPos();
    }

    // Body text in room for so many lines, however many it takes, so that nothing below moves when it changes.
    [HotPath]
    internal void Text(ReadOnlySpan<char> text, int lines)
    {
        UseWhileDrawing();
        ImGui.SetCursorPosX(_columnX);
        var at = ImGui.GetCursorScreenPos();
        float4? clip = null;
        ImGui.GetWindowDrawList().AddText(_font, _bodySize, in at, Color(_skin.Palette.Text), text, _columnWidth, in clip);
        var size = new float2(_columnWidth, lines * _bodySize);
        ImGui.Dummy(in size);
    }

    // An empty block the width of the column and height (a Skin metric, scaled) tall, for something the renderer draws
    // there, such as a calibration pattern. Returns it as (left, top, right, bottom) fractions of the window.
    [HotPath]
    internal float4 Area(float height)
    {
        UseWhileDrawing();
        ImGui.SetCursorPosX(_columnX);
        var min = ImGui.GetCursorScreenPos();
        var size = new float2(_columnWidth, Px(height));
        ImGui.Dummy(in size);
        var viewport = ImGui.GetMainViewport();
        var from = min - viewport.Pos;
        var to = from + size;
        var window = viewport.Size;
        return new float4(from.X / window.X, from.Y / window.Y, to.X / window.X, to.Y / window.Y);
    }

    /// <summary>A button. Returns true in the Frame the player activates it: Confirm, Enter, or a click released on it.</summary>
    [HotPath]
    public bool Button(ReadOnlySpan<char> label)
    {
        UseWhileDrawing();
        var pressed = Row(label, VisibleText(label), ControlKind.Button, selected: false, out _, out _);
        return pressed;
    }

    /// <summary>An on/off switch. Activating it flips <paramref name="value"/>; returns whether it changed.</summary>
    [HotPath]
    public bool Toggle(ReadOnlySpan<char> label, ref bool value)
    {
        UseWhileDrawing();
        var pressed = Row(label, VisibleText(label), ControlKind.Toggle, selected: false, out var min, out var max);
        if (pressed)
        {
            value = !value;
        }

        // The switch: a track that fills with the accent when on, and a knob that moves to the side it names.
        var palette = _skin.Palette;
        var height = (max.Y - min.Y) * 0.5f;
        var right = max.X - Px(_skin.Metrics.Padding);
        var trackMin = new float2(right - (height * 2f), min.Y + (height / 2f));
        var trackMax = new float2(right, trackMin.Y + height);
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(in trackMin, in trackMax, Color(value ? palette.Accent : palette.Background), height / 2f, ImDrawFlags.None);
        var knob = new float2(value ? trackMax.X - (height / 2f) : trackMin.X + (height / 2f), trackMin.Y + (height / 2f));
        drawList.AddCircleFilled(in knob, height * 0.35f, Color(value ? palette.OnAccent : palette.Text), 0);
        return pressed;
    }

    /// <summary>A value from <paramref name="min"/> to <paramref name="max"/>. Left and right step it while focused; the mouse drags it.</summary>
    /// <param name="label">What the value is.</param>
    /// <param name="value">The value. Input keeps it within the range and on a step from <paramref name="min"/>, or at <paramref name="max"/>; a value set off a step stays until the player changes it.</param>
    /// <param name="min">The smallest value.</param>
    /// <param name="max">The largest value.</param>
    /// <param name="step">How far one press of left or right moves it; 0 for a twentieth of the range.</param>
    /// <returns>Whether the value changed this Frame.</returns>
    [HotPath]
    public bool Slider(ReadOnlySpan<char> label, ref float value, float min, float max, float step = 0f)
    {
        UseWhileDrawing();
        if (!(max > min))
        {
            throw new ArgumentOutOfRangeException(nameof(max), max, $"A slider's max must be above its min ({min}).");
        }

        var before = value;
        Row(label, VisibleText(label), ControlKind.Slider, selected: false, out var rowMin, out var rowMax);
        var track = TrackOf(rowMin, rowMax);
        MoveSlider(ref value, min, max, step, track, isDragged: ImGui.IsItemActive() && ActiveDevice == ActiveDevice.Mouse);
        DrawTrack(track, (value - min) / (max - min), isSet: true);
        Span<char> number = stackalloc char[24];
        var written = value.TryFormat(number, out var length, "0.##", CultureInfo.InvariantCulture) ? length : 0;
        DrawBeside(track, number[..written]);
        return value != before;
    }

    /// <summary>A value the player may set or leave open, when something else decides it.</summary>
    /// <remarks>
    /// Set, it looks like any slider; open, a ring marks <see cref="OpenValue.Own"/>. Left, right and a drag on the track set it,
    /// starting from what shows. Confirm, or a click on the row's name, opens a set value, and brings it back when pressed
    /// again, so a press too many costs nothing. A value that was never set, it sets to <see cref="OpenValue.Own"/>.
    /// </remarks>
    /// <param name="label">What the value is.</param>
    /// <param name="value">The value, set or open.</param>
    /// <param name="range">How far it goes, and by which steps.</param>
    /// <param name="text">Stands beside the track: the value with its unit, and in words whether it is set, as the mark alone is easy to miss.</param>
    /// <returns>Whether the value changed this Frame, was opened or was set.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="range"/>'s max isn't above its min.</exception>
    /// <example>
    /// <code>
    /// if (ui.Slider("Sea", ref _sea, new SliderRange(0, 100, 5), _seaText)) { _seaText = _sea.IsSet ? $"{_sea.Value} %, set" : $"{_sea.Value} %"; }
    /// </code>
    /// </example>
    [HotPath]
    public bool Slider(ReadOnlySpan<char> label, ref OpenValue value, in SliderRange range, ReadOnlySpan<char> text)
    {
        UseWhileDrawing();
        var (min, max, step) = range;
        if (!(max > min))
        {
            throw new ArgumentOutOfRangeException(nameof(range), max, $"A slider's max must be above its min ({min}).");
        }

        // What isn't known yet stands at the start.
        value = float.IsNaN(value.Own) ? value with { Own = min } : value;
        var before = value;
        var pressed = Row(label, VisibleText(label), ControlKind.Slider, selected: false, out var rowMin, out var rowMax);
        var track = TrackOf(rowMin, rowMax);
        var byMouse = ActiveDevice == ActiveDevice.Mouse;
        if (ImGui.IsItemActivated())
        {
            // A drag that began on the track goes on wherever the pointer is.
            _dragsTrack = byMouse && ImGui.GetIO().MousePos.X >= track.Min.X - Px(_skin.Metrics.Padding);
        }

        if (pressed && !(byMouse && _dragsTrack))
        {
            value = value.IsSet ? value.Open() : value.SetTo(Math.Clamp(value.Last ?? value.Own, min, max));
        }
        else
        {
            var shown = value.Value;
            if (MoveSlider(ref shown, min, max, step, track, isDragged: byMouse && _dragsTrack && ImGui.IsItemActive()))
            {
                value = value.SetTo(shown);
            }
        }

        DrawTrack(track, Math.Clamp((value.Value - min) / (max - min), 0f, 1f), value.IsSet);
        DrawBeside(track, text);
        return value != before;
    }

    // The right part of a slider's row.
    private (float2 Min, float2 Max) TrackOf(float2 rowMin, float2 rowMax)
    {
        var height = (rowMax.Y - rowMin.Y) * 0.2f;
        var min = new float2(rowMin.X + ((rowMax.X - rowMin.X) * 0.55f), ((rowMin.Y + rowMax.Y) / 2f) - (height / 2f));
        return (min, new float2(rowMax.X - Px(_skin.Metrics.Padding), min.Y + height));
    }

    // Moves a slider's value by the pointer, or by left and right while its row, drawn just before, has focus. Returns whether
    // that was asked for, also where the value is at its end.
    [HotPath]
    private static bool MoveSlider(ref float value, float min, float max, float step, (float2 Min, float2 Max) track, bool isDragged)
    {
        step = step > 0f ? step : (max - min) / 20f;
        if (isDragged)
        {
            // The nearest step to the pointer, or max when that is nearer: the range need not be whole steps.
            var t = Math.Clamp((ImGui.GetIO().MousePos.X - track.Min.X) / (track.Max.X - track.Min.X), 0f, 1f);
            var raw = min + (t * (max - min));
            var snapped = Math.Clamp(min + (MathF.Round((raw - min) / step) * step), min, max);
            value = max - raw < MathF.Abs(snapped - raw) ? max : snapped;
            return true;
        }

        if (!ImGui.IsItemFocused() || Side() is not (var side and not 0))
        {
            return false;
        }

        // To the next step in that direction; from an off-step value, the nearest step beyond it. Clamping makes
        // the ends reachable.
        const float Slack = 1e-4f;
        var steps = (value - min) / step;
        var next = side > 0 ? MathF.Floor(steps + Slack) + 1f : MathF.Ceiling(steps - Slack) - 1f;
        value = Math.Clamp(min + (next * step), min, max);
        return true;
    }

    // Filled up to a value that is set; a ring at one that isn't.
    [HotPath]
    private void DrawTrack((float2 Min, float2 Max) track, float part, bool isSet)
    {
        var palette = _skin.Palette;
        var drawList = ImGui.GetWindowDrawList();
        var height = track.Max.Y - track.Min.Y;
        drawList.AddRectFilled(in track.Min, in track.Max, Color(palette.Background), height / 2f, ImDrawFlags.None);
        var at = track.Min.X + ((track.Max.X - track.Min.X) * part);
        if (isSet)
        {
            // At least a dot, so that the smallest value shows as one too.
            var fillMax = new float2(MathF.Max(at, track.Min.X + height), track.Max.Y);
            drawList.AddRectFilled(in track.Min, in fillMax, Color(palette.Accent), height / 2f, ImDrawFlags.None);
            return;
        }

        var middle = new float2(at, (track.Min.Y + track.Max.Y) / 2f);
        drawList.AddCircleFilled(in middle, height * 0.85f, Color(palette.Background), 0);
        drawList.AddCircle(in middle, height * 0.85f, Color(palette.Accent), 0, Px(2.5f));
    }

    private void DrawBeside((float2 Min, float2 Max) track, ReadOnlySpan<char> text)
    {
        var width = ImGui.CalcTextSize(text, false, -1f).X;
        var at = new float2(track.Min.X - Px(_skin.Metrics.Padding) - width, (track.Min.Y + track.Max.Y - _bodySize) / 2f);
        ImGui.GetWindowDrawList().AddText(in at, Color(_skin.Palette.Text), text);
    }

    /// <summary>One choice of <paramref name="options"/>. Confirm opens the list; left and right step through it while focused.</summary>
    /// <returns>Whether <paramref name="selected"/> changed this Frame.</returns>
    /// <exception cref="ArgumentException"><paramref name="options"/> is empty.</exception>
    [HotPath]
    public bool Dropdown(ReadOnlySpan<char> label, ref int selected, ReadOnlySpan<string> options)
    {
        UseWhileDrawing();
        if (options.IsEmpty)
        {
            throw new ArgumentException($"Dropdown '{label}' has no options. Pass at least one.", nameof(options));
        }

        var before = selected;
        selected = Math.Clamp(selected, 0, options.Length - 1);
        var pressed = Row(label, VisibleText(label), ControlKind.Dropdown, selected: false, out var min, out var max);
        if (ImGui.IsItemFocused())
        {
            selected = (selected + Side() + options.Length) % options.Length;
        }

        // The choice on the right, then a chevron.
        var padding = Px(_skin.Metrics.Padding);
        var palette = _skin.Palette;
        var drawList = ImGui.GetWindowDrawList();
        var chevron = _bodySize * 0.3f;
        var middle = (min.Y + max.Y) / 2f;
        var tip = new float2(max.X - padding - chevron, middle + (chevron / 2f));
        var left = new float2(tip.X - chevron, middle - (chevron / 2f));
        var right = new float2(tip.X + chevron, middle - (chevron / 2f));
        drawList.AddTriangleFilled(in left, in right, in tip, Color(palette.Text));
        var choice = options[selected].AsSpan();
        var at = new float2(left.X - padding - ImGui.CalcTextSize(choice, false, -1f).X, middle - (_bodySize / 2f));
        drawList.AddText(in at, Color(palette.Text), choice);

        ImGui.PushID(label);
        if (pressed)
        {
            ImGui.OpenPopup("##options"u8, ImGuiPopupFlags.None);
        }

        // Under the row, or over it where the options would leave the screen; where neither side holds them, as low as
        // they fit, so the pointer reaches every option of a list no taller than the screen.
        var style = ImGui.GetStyle();
        var height = (options.Length * (Px(_skin.Metrics.RowHeight) + style.ItemSpacing.Y)) - style.ItemSpacing.Y + (2f * style.WindowPadding.Y);
        var screen = ImGui.GetMainViewport().Size.Y;
        var lowest = Math.Max(0f, screen - height);
        var top = max.Y <= lowest ? max.Y : min.Y >= height ? Math.Min(min.Y - height, lowest) : lowest;
        var popupAt = new float2(min.X, top);
        var popupSize = new float2(max.X - min.X, 0f);
        ImGui.SetNextWindowPos(in popupAt, ImGuiCond.Always, null);
        ImGui.SetNextWindowSize(in popupSize, ImGuiCond.Always);
        if (ImGui.BeginPopup("##options"u8, ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings))
        {
            var opening = ImGui.IsWindowAppearing();
            BeginPopupRows();
            for (var i = 0; i < options.Length; i++)
            {
                ImGui.PushID(i);
                _takeFocus = opening && i == selected;
                if (Row("##option", options[i], ControlKind.Option, selected: i == selected, out _, out _))
                {
                    selected = i;
                    ImGui.CloseCurrentPopup();
                }

                ImGui.PopID();
            }

            _inPopup = false;
            ImGui.EndPopup();
        }

        ImGui.PopID();
        return selected != before;
    }

    /// <summary>A list of <paramref name="items"/> with one selected, <paramref name="rows"/> tall; Confirm or a click selects.</summary>
    /// <returns>Whether <paramref name="selected"/> changed this Frame.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rows"/> isn't above 0.</exception>
    /// <exception cref="InvalidOperationException">It lies in <see cref="Rows"/>: a list scrolls by itself.</exception>
    [HotPath]
    public bool List(ReadOnlySpan<char> label, ref int selected, ReadOnlySpan<string> items, int rows = 5)
    {
        var before = selected;
        using (Rows(label, rows))
        {
            for (var i = 0; i < items.Length; i++)
            {
                if (Item(i, items[i], i == selected))
                {
                    selected = i;
                }
            }
        }

        return selected != before;
    }

    // One item of a list, by itself. Unlike List it says so when the selected one is confirmed again.
    [HotPath]
    internal bool Item(int index, ReadOnlySpan<char> text, bool isSelected)
    {
        UseWhileDrawing();
        ImGui.PushID(index);
        var pressed = Row("##item", text, ControlKind.ListItem, isSelected, out _, out _);
        ImGui.PopID();
        return pressed;
    }

    /// <summary>A row of tabs with one selected. The bumpers (or Ctrl+Page Up and Page Down) page between them from anywhere on the Screen.</summary>
    /// <remarks>
    /// Each tab is a control of its own: left and right move focus along the row like any controls side by side, and
    /// Confirm or a click selects the focused tab. Draw the selected tab's controls after it.
    /// </remarks>
    /// <returns>Whether <paramref name="selected"/> changed this Frame.</returns>
    [HotPath]
    public bool Tabs(ref int selected, ReadOnlySpan<string> names)
    {
        UseWhileDrawing();
        if (names.IsEmpty)
        {
            throw new ArgumentException("Tabs need at least one name.", nameof(names));
        }

        var before = selected;
        selected = Math.Clamp(selected, 0, names.Length - 1);
        if (!_popupOpenLastFrame && _dialog is null)
        {
            var ctrl = ImGui.GetIO().KeyCtrl;
            var page = (ImGui.IsKeyPressed(ImGuiKey.GamepadR1, true) || (ctrl && ImGui.IsKeyPressed(ImGuiKey.PageDown, true)) ? 1 : 0)
                - (ImGui.IsKeyPressed(ImGuiKey.GamepadL1, true) || (ctrl && ImGui.IsKeyPressed(ImGuiKey.PageUp, true)) ? 1 : 0);
            selected = (selected + page + names.Length) % names.Length;
        }

        var padding = Px(_skin.Metrics.Padding);
        var rowHeight = Px(_skin.Metrics.RowHeight);
        ImGui.SetCursorPosX(_columnX);
        for (var i = 0; i < names.Length; i++)
        {
            if (i > 0)
            {
                ImGui.SameLine(0f, Px(_skin.Metrics.Spacing));
            }

            ImGui.PushID(i);
            var name = names[i].AsSpan();
            var size = new float2(ImGui.CalcTextSize(name, false, -1f).X + (2f * padding), rowHeight);
            if (Box("##tab", name, ControlKind.Tab, i == selected, size, out _, out _))
            {
                selected = i;
            }

            ImGui.PopID();
        }

        return selected != before;
    }

    /// <summary>Explains the control drawn just before: shown on mouse hover, and in the details area while it has focus.</summary>
    /// <exception cref="InvalidOperationException">No control was drawn before it this Frame.</exception>
    [HotPath]
    public void Tooltip(ReadOnlySpan<char> text)
    {
        UseWhileDrawing();
        if (_controlCount == 0)
        {
            throw new InvalidOperationException("Call Tooltip right after the control it explains.");
        }

        if (ImGui.IsItemFocused())
        {
            _detailsLength = Math.Min(text.Length, _details.Length);
            text[.._detailsLength].CopyTo(_details);
        }

        if (ActiveDevice == ActiveDevice.Mouse && ImGui.IsItemHovered(ImGuiHoveredFlags.ForTooltip))
        {
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(_columnWidth * 0.6f);
            ImGui.Text(text);
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }
    }

    /// <summary>Opens <paramref name="dialog"/> over the Screen; draw it each Frame with <see cref="Dialog(UI.Dialog)"/>.</summary>
    public void Open(Dialog dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        _dialog = dialog;
        _dialogOpening = true;
        _dialogReturn = _focus;
    }

    /// <summary>Draws <paramref name="dialog"/> if it is open and returns the player's answer in the Frame they give it.</summary>
    /// <remarks>Back answers <see cref="DialogAnswer.Cancelled"/>, also for a dialog without a Cancel button.</remarks>
    [HotPath]
    public DialogAnswer Dialog(Dialog dialog)
    {
        UseWhileDrawing();
        ArgumentNullException.ThrowIfNull(dialog);
        if (!ReferenceEquals(_dialog, dialog))
        {
            return DialogAnswer.None;
        }

        var opening = _dialogOpening;
        _dialogOpening = false;
        if (opening)
        {
            ImGui.OpenPopup("##dialog"u8, ImGuiPopupFlags.None);
        }

        var viewport = ImGui.GetMainViewport();
        var centre = viewport.Pos + (viewport.Size / 2f);
        var pivot = (float2?)new float2(0.5f, 0.5f);
        var size = new float2(_columnWidth, 0f);
        ImGui.SetNextWindowPos(in centre, ImGuiCond.Always, in pivot);
        ImGui.SetNextWindowSize(in size, ImGuiCond.Always);
        var answer = DialogAnswer.None;
        if (ImGui.BeginPopupModal("##dialog"u8, ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.AlwaysAutoResize))
        {
            BeginPopupRows();
            ImGui.PushFont(_font, _titleSize);
            ImGui.PushTextWrapPos(0f);
            ImGui.Text(dialog.Title);
            ImGui.PopFont();
            if (dialog.Message.Length > 0)
            {
                ImGui.Text(dialog.Message);
            }

            ImGui.PopTextWrapPos();
            var cancelFirst = dialog.IsDestructive && dialog.Cancel is not null;
            _takeFocus = opening && !cancelFirst;
            if (Row(dialog.Confirm, dialog.Confirm, ControlKind.DialogConfirm, selected: false, out _, out _))
            {
                answer = DialogAnswer.Confirmed;
            }

            _takeFocus = opening && cancelFirst;
            if (dialog.Cancel is not null && Row(dialog.Cancel, dialog.Cancel, ControlKind.DialogCancel, selected: false, out _, out _))
            {
                answer = DialogAnswer.Cancelled;
            }

            // A modal ignores ImGui's own Cancel, so the kit answers Back itself.
            _takeFocus = false;
            if (!opening && answer == DialogAnswer.None && BackPressed())
            {
                answer = DialogAnswer.Cancelled;
            }

            if (answer != DialogAnswer.None)
            {
                ImGui.CloseCurrentPopup();
                _dialog = null;
                _wantFocus = _dialogReturn;
            }

            _inPopup = false;
            ImGui.EndPopup();
        }

        return answer;
    }

    private void BeginPopupRows()
    {
        _inPopup = true;
        _popupWidth = ImGui.GetContentRegionAvail().X;
    }

    // A full-width row: the column on a Screen, the popup's width inside one.
    [HotPath]
    private bool Row(ReadOnlySpan<char> id, ReadOnlySpan<char> text, ControlKind kind, bool selected, out float2 min, out float2 max)
    {
        if (!_inPopup)
        {
            ImGui.SetCursorPosX(_columnX);
        }

        var size = new float2(_inPopup ? _popupWidth : _columnWidth, Px(_skin.Metrics.RowHeight));
        return Box(id, text, kind, selected, size, out min, out max);
    }

    // One control: an InvisibleButton with nav, drawn from the Skin with the text at its left, and its focus twin.
    // Focus shows twice (XAG 113): a ring in the focus colour and the focused fill.
    [HotPath]
    private bool Box(ReadOnlySpan<char> id, ReadOnlySpan<char> text, ControlKind kind, bool selected, float2 size, out float2 min, out float2 max)
    {
        var pressed = ImGui.InvisibleButton(id, in size, ImGuiButtonFlags.EnableNav);
        var focused = Register(kind, text, out min, out max);
        var palette = _skin.Palette;
        var lit = focused || ImGui.IsItemHovered(ImGuiHoveredFlags.NoNavOverride) || ImGui.IsItemActive();
        var fill = selected ? palette.Accent : lit ? palette.ControlFocused : palette.Control;
        var rounding = Px(_skin.Metrics.Rounding);
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(in min, in max, Color(fill), rounding, ImDrawFlags.None);
        if (focused)
        {
            var ring = Px(_skin.Metrics.FocusWidth);
            var ringMin = min - new float2(ring, ring);
            var ringMax = max + new float2(ring, ring);
            drawList.AddRect(in ringMin, in ringMax, Color(palette.Focus), rounding + ring, ImDrawFlags.None, ring);
            FocusRingDrawn = true;
        }

        var at = new float2(min.X + Px(_skin.Metrics.Padding), (min.Y + max.Y - _bodySize) / 2f);
        drawList.AddText(in at, Color(selected ? palette.OnAccent : palette.Text), text);
        return pressed;
    }

    // -1, 0 or 1 from left and right on the D-pad, the left stick or the arrow keys, with key repeat. Taking them
    // also cancels ImGui's own move, so focus stays on the control.
    [HotPath]
    private static int Side()
    {
        var left = ImGui.IsKeyPressed(ImGuiKey.LeftArrow, true) || ImGui.IsKeyPressed(ImGuiKey.GamepadDpadLeft, true)
            || ImGui.IsKeyPressed(ImGuiKey.GamepadLStickLeft, true);
        var right = ImGui.IsKeyPressed(ImGuiKey.RightArrow, true) || ImGui.IsKeyPressed(ImGuiKey.GamepadDpadRight, true)
            || ImGui.IsKeyPressed(ImGuiKey.GamepadLStickRight, true);
        if (left || right)
        {
            ImGui.Internal.NavMoveRequestCancel();
        }

        return (right ? 1 : 0) - (left ? 1 : 0);
    }

    // The label's text up to "##", which only tells controls apart.
    private static ReadOnlySpan<char> VisibleText(ReadOnlySpan<char> label)
    {
        var hidden = label.IndexOf("##", StringComparison.Ordinal);
        return hidden < 0 ? label : label[..hidden];
    }

    private void UseWhileDrawing()
    {
        if (!_drawing)
        {
            throw new InvalidOperationException("Draw controls only inside IScreen.Draw, which the kit calls each Frame.");
        }
    }
}
