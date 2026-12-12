using Brutal.ImGuiApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.UI;

// LongText: text too long for a Screen, wrapped to the column once and drawn a screenful at a time.
public sealed unsafe partial class Ui
{
    // The wrapped lines of the last LongText, as ranges of its text; wrapped again only when the text, font or width changes.
    private readonly List<(int Start, int Length)> _wrappedLines = [];
    private string? _wrappedText;
    private float _wrappedWidth;
    private float _wrappedSize;
    private ImFontPtr _wrappedFont;

    // Whether the last Frame's LongText was scrolled to its end, and how many lines it wrapped to, for tests.
    internal bool LongTextAtEnd { get; private set; }

    internal int LongTextLineCount => _wrappedLines.Count;

    /// <summary>
    /// Text too long for the Screen, such as a licence, in a scrolling area that fills the rest of the column but one
    /// row, which a Back button can use, since the mouse has no Back of its own. The
    /// area is one control: focused, up and down scroll it a line at a time, the right stick and Page Up and Page
    /// Down a page, and the mouse wheel scrolls it too.
    /// </summary>
    /// <remarks>
    /// Draw it once, last on its Screen or before one button: up and down move focus away only from the top or the end. The text is
    /// wrapped to the column again whenever it, the Skin or the UI scale changes, which allocates; a Frame that only
    /// scrolls allocates nothing.
    /// </remarks>
    [HotPath]
    public void LongText(ReadOnlySpan<char> label, string text)
    {
        UseWhileDrawing();
        ArgumentNullException.ThrowIfNull(text);
        var padding = Px(_skin.Metrics.Padding);
        var lineHeight = ImGui.GetTextLineHeightWithSpacing();
        WrapLongText(text, _columnWidth - (2f * padding));

        ImGui.SetCursorPosX(_columnX);
        var cursor = ImGui.GetCursorPos();
        var below = Px(_skin.Metrics.RowHeight) + Px(_skin.Metrics.Spacing);
        var height = MathF.Max(ImGui.GetWindowHeight() - cursor.Y - padding - below, 3f * lineHeight);
        var size = new float2(_columnWidth, height);

        // The focus twin is an invisible button under the area, so pads and keys reach it like any control.
        ImGui.InvisibleButton(label, in size, ImGuiButtonFlags.EnableNav);
        var focused = Register(ControlKind.LongText, VisibleText(label), out var min, out var max);
        var palette = _skin.Palette;
        var rounding = Px(_skin.Metrics.Rounding);
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(in min, in max, Color(palette.Panel), rounding, ImDrawFlags.None);
        if (focused)
        {
            var ring = Px(_skin.Metrics.FocusWidth);
            var ringMin = min - new float2(ring, ring);
            var ringMax = max + new float2(ring, ring);
            drawList.AddRect(in ringMin, in ringMax, Color(palette.Focus), rounding + ring, ImDrawFlags.None, ring);
            FocusRingDrawn = true;
        }

        ImGui.SetCursorPos(in cursor);
        var windowPadding = new float2(padding, padding);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, in windowPadding);
        var childSize = (float2?)size;
        ImGui.PushID(label);
        if (ImGui.BeginChild("##text"u8, in childSize, ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.NoNavInputs | ImGuiWindowFlags.NoNavFocus | ImGuiWindowFlags.NoBackground))
        {
            var scroll = ImGui.GetScrollY();
            if (focused)
            {
                ScrollLongText(scroll, ImGui.GetScrollMaxY(), lineHeight, height - (2f * padding));
            }

            // Only the lines in view are drawn; the dummy gives the area its full height to scroll.
            var total = _wrappedLines.Count * lineHeight;
            var top = ImGui.GetCursorPosY();
            var extent = new float2(1f, total);
            ImGui.Dummy(in extent);
            var first = Math.Max((int)(scroll / lineHeight), 0);
            var last = Math.Min(first + (int)(height / lineHeight) + 2, _wrappedLines.Count);
            for (var i = first; i < last; i++)
            {
                var (start, length) = _wrappedLines[i];
                ImGui.SetCursorPosY(top + (i * lineHeight));
                ImGui.Text(text.AsSpan(start, length));
            }

            LongTextAtEnd = scroll >= ImGui.GetScrollMaxY() - 0.5f;
        }

        ImGui.EndChild();
        ImGui.PopID();
        ImGui.PopStyleVar(1);
    }

    // Up and down by a line, a page with the right stick or the page keys; at the top or the end they move focus instead.
    [HotPath]
    private static void ScrollLongText(float scroll, float maxScroll, float line, float page)
    {
        var up = ImGui.IsKeyPressed(ImGuiKey.UpArrow, true) || ImGui.IsKeyPressed(ImGuiKey.GamepadDpadUp, true)
            || ImGui.IsKeyPressed(ImGuiKey.GamepadLStickUp, true);
        var down = ImGui.IsKeyPressed(ImGuiKey.DownArrow, true) || ImGui.IsKeyPressed(ImGuiKey.GamepadDpadDown, true)
            || ImGui.IsKeyPressed(ImGuiKey.GamepadLStickDown, true);
        var pageUp = ImGui.IsKeyPressed(ImGuiKey.PageUp, true) || ImGui.IsKeyPressed(ImGuiKey.GamepadRStickUp, true);
        var pageDown = ImGui.IsKeyPressed(ImGuiKey.PageDown, true) || ImGui.IsKeyPressed(ImGuiKey.GamepadRStickDown, true);
        var delta = ((down ? 1f : 0f) - (up ? 1f : 0f)) * line;
        delta += ((pageDown ? 1f : 0f) - (pageUp ? 1f : 0f)) * MathF.Max(page - line, line);
        var canScroll = (delta < 0f && scroll > 0f) || (delta > 0f && scroll < maxScroll);
        if (canScroll)
        {
            // Taking the press keeps focus here; ImGui would otherwise move it to a control above or below.
            ImGui.Internal.NavMoveRequestCancel();
            ImGui.SetScrollY(Math.Clamp(scroll + delta, 0f, maxScroll));
        }
    }

    // Splits the text at its line breaks and wraps each line at word boundaries to the width; a word wider than the
    // width breaks between characters.
    private void WrapLongText(string text, float width)
    {
        var size = ImGui.GetFontSize();
        var font = ImGui.GetFont();
        if (ReferenceEquals(text, _wrappedText) && width == _wrappedWidth && size == _wrappedSize && font.Ptr == _wrappedFont.Ptr)
        {
            return;
        }

        _wrappedLines.Clear();
        var start = 0;
        while (start <= text.Length)
        {
            var end = text.IndexOf('\n', start);
            end = end < 0 ? text.Length : end;
            WrapLine(text, start, end, width);
            start = end + 1;
        }

        (_wrappedText, _wrappedWidth, _wrappedSize, _wrappedFont) = (text, width, size, font);
    }

    private void WrapLine(string text, int start, int end, float width)
    {
        var lineStart = start;
        var lineWidth = 0f;
        var word = start;
        while (word < end)
        {
            // A word with the spaces after it.
            var wordEnd = word;
            while (wordEnd < end && text[wordEnd] != ' ')
            {
                wordEnd++;
            }

            while (wordEnd < end && text[wordEnd] == ' ')
            {
                wordEnd++;
            }

            var wordWidth = ImGui.CalcTextSize(text.AsSpan(word, wordEnd - word), false, -1f).X;
            if (lineWidth + wordWidth > width && word > lineStart)
            {
                _wrappedLines.Add((lineStart, word - lineStart));
                (lineStart, lineWidth) = (word, 0f);
            }

            if (wordWidth > width)
            {
                // Too wide for a line of its own: break it where it fills one.
                for (var c = word; c < wordEnd; c++)
                {
                    var charWidth = ImGui.CalcTextSize(text.AsSpan(c, 1), false, -1f).X;
                    if (lineWidth + charWidth > width && c > lineStart)
                    {
                        _wrappedLines.Add((lineStart, c - lineStart));
                        (lineStart, lineWidth) = (c, 0f);
                    }

                    lineWidth += charWidth;
                }
            }
            else
            {
                lineWidth += wordWidth;
            }

            word = wordEnd;
        }

        _wrappedLines.Add((lineStart, end - lineStart));
    }
}
