using Brutal.ImGuiApi;
using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.UI;

// Glyphs and prompts: the family in use, the formatter's cache, and the shapes, drawn from the Skin with ImGui draw
// lists. A Glyph is about 1.3 body heights tall; dark marks on a filled shape use the background colour, so every
// mark has the contrast of text on the background in both Skins.
public sealed unsafe partial class Ui
{
    private const float GlyphHeight = 1.3f;

    private GlyphFamily? _padGlyphs;

    /// <summary>The Glyphs prompts show now: keycaps while keys or the mouse are in use, else the family of the pad used last.</summary>
    /// <remarks>A pad's family comes from its type, which SDL3 reads from its ids, also behind Steam Input; <see cref="PadGlyphs"/> overrides it.</remarks>
    public GlyphFamily GlyphFamily => Glyphs.Family(ActiveDevice, _host.Input.LastPadType, _padGlyphs);

    /// <summary>The player's choice of pad Glyphs, or null to follow the pad's type. Default: null.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is <see cref="GlyphFamily.KeyboardMouse"/>, which follows the keys in use.</exception>
    public GlyphFamily? PadGlyphs
    {
        get => _padGlyphs;
        set
        {
            if (value is { } family && (family == GlyphFamily.KeyboardMouse || !Enum.IsDefined(family)))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Pick a pad family, or null to follow the pad's type.");
            }

            _padGlyphs = value;
            Save();
        }
    }

    /// <summary>A line of text with each <c>{Action}</c> marker drawn as that Action's Glyphs, as in <c>"{Interact} Open"</c>.</summary>
    /// <remarks>
    /// <para>
    /// A marker names an Action of the Local Player as <c>{Name}</c> or <c>{Map/Name}</c> and shows its first Binding
    /// for the <see cref="GlyphFamily"/>: every part of a composite, and a dash when unbound. <c>{Confirm}</c> and
    /// <c>{Back}</c> are the kit's own buttons, which <see cref="SwapConfirmAndBack"/> exchanges. <c>{{</c> and
    /// <c>}}</c> draw braces, and a marker that names no Action is drawn as written.
    /// </para>
    /// <para>
    /// The first use of a text in a family formats it; later Frames draw it from a cache and allocate nothing. Keycaps
    /// follow the keyboard layout and rebinds at once. Pass the translated text: each language's string is cached apart.
    /// </para>
    /// <para>
    /// Take prompt text from a fixed set, such as constants or a string table, never text built per Frame. The cache
    /// holds 1024 entries, one per text, family and swap setting; at that limit it clears, and every prompt formats
    /// and allocates again.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// ui.Prompt("{Confirm} Select   {Back} Back");
    /// </code>
    /// </example>
    [HotPath]
    public void Prompt(string text)
    {
        UseWhileDrawing();
        ArgumentNullException.ThrowIfNull(text);
        var prompt = Format(text);
        ImGui.SetCursorPosX(_columnX);
        var start = ImGui.GetCursorScreenPos();
        var height = _bodySize * GlyphHeight;
        var middle = start.Y + (height / 2f);
        var drawList = ImGui.GetWindowDrawList();
        var x = start.X;
        foreach (ref readonly var part in prompt.Parts)
        {
            if (part.Glyphs is null)
            {
                var at = new float2(x, middle - (_bodySize / 2f));
                drawList.AddText(in at, Color(_skin.Palette.Text), part.Text.AsSpan());
                x += ImGui.CalcTextSize(part.Text.AsSpan(), false, -1f).X;
                continue;
            }

            for (var i = 0; i < part.Glyphs.Length; i++)
            {
                x += DrawGlyph(drawList, part.Glyphs[i], new float2(x, start.Y), height) + (height * 0.1f);
            }
        }

        var size = new float2(MathF.Max(x - start.X, 1f), height);
        ImGui.Dummy(in size);
    }

    // The prompt for text in the current family, from the cache. Callable outside Draw, for tests.
    [HotPath]
    internal Prompt Format(string text)
    {
        return _prompts.Get(text, GlyphFamily, _swapConfirmAndBack, _host.Input.KeyLabelsVersion);
    }

    // Draws one Glyph with its top-left at min, height tall, and returns its width.
    [HotPath]
    private float DrawGlyph(ImDrawListPtr drawList, in Glyph glyph, float2 min, float height)
    {
        var palette = _skin.Palette;
        var ink = Color(glyph.Shape == GlyphShape.Unbound ? palette.Dim : palette.Text);
        var paper = Color(palette.Background);
        var stroke = MathF.Max(1.5f, height * 0.08f);
        var radius = height / 2f;
        var textSize = height * 0.6f;
        var textWidth = glyph.Text.Length == 0 ? 0f : ImGui.CalcTextSize(glyph.Text.AsSpan(), false, -1f).X * textSize / _bodySize;
        var width = glyph.Shape switch
        {
            GlyphShape.Bumper => MathF.Max(height * 1.6f, textWidth + (height * 0.7f)),
            GlyphShape.Trigger => MathF.Max(height * 1.2f, textWidth + (height * 0.6f)),
            GlyphShape.Keycap or GlyphShape.Unbound => MathF.Max(height, textWidth + (height * 0.6f)),
            GlyphShape.Centre => height * 1.3f,
            GlyphShape.Mouse => height * 0.75f,
            _ => height,
        };
        var max = min + new float2(width, height);
        var centre = (min + max) / 2f;
        var markColor = paper;
        switch (glyph.Shape)
        {
            case GlyphShape.Face:
                drawList.AddCircleFilled(in centre, radius, ink, 0);
                break;
            case GlyphShape.Bumper:
                var bumperMin = new float2(min.X, min.Y + (height * 0.2f));
                var bumperMax = new float2(max.X, max.Y - (height * 0.2f));
                drawList.AddRectFilled(in bumperMin, in bumperMax, ink, height * 0.3f, ImDrawFlags.None);
                break;
            case GlyphShape.Trigger:
                drawList.AddRectFilled(in min, in max, ink, height * 0.45f, ImDrawFlags.RoundCornersTop);
                break;
            case GlyphShape.Stick when glyph.Mark == GlyphMark.Press:
                drawList.AddCircleFilled(in centre, radius, ink, 0);
                break;
            case GlyphShape.Stick:
                drawList.AddCircle(in centre, radius - (stroke / 2f), ink, 0, stroke);
                markColor = ink;
                break;
            case GlyphShape.DPad:
                DrawDPad(drawList, centre, radius, ink, paper, glyph.Direction);
                return width;
            case GlyphShape.Centre:
                var pillMin = new float2(min.X, min.Y + (height * 0.15f));
                var pillMax = new float2(max.X, max.Y - (height * 0.15f));
                drawList.AddRectFilled(in pillMin, in pillMax, ink, height, ImDrawFlags.None);
                break;
            case GlyphShape.Mouse:
                DrawMouse(drawList, min, max, ink, stroke, glyph);
                return width;
            default:
                var capMin = min + new float2(stroke / 2f, stroke / 2f);
                var capMax = max - new float2(stroke / 2f, stroke / 2f);
                drawList.AddRect(in capMin, in capMax, ink, height * 0.2f, ImDrawFlags.None, stroke);
                markColor = ink;
                break;
        }

        DrawMark(drawList, glyph, centre, radius, markColor, stroke, textSize, textWidth);
        return width;
    }

    [HotPath]
    private void DrawMark(ImDrawListPtr drawList, in Glyph glyph, float2 centre, float radius, ImColor8 color, float stroke, float textSize, float textWidth)
    {
        var inner = radius * (glyph.Shape == GlyphShape.Centre ? 0.6f : 0.45f);
        switch (glyph.Mark)
        {
            case GlyphMark.Text:
                var at = centre - new float2(textWidth / 2f, textSize / 2f);
                float4? clip = null;
                drawList.AddText(_font, textSize, in at, color, glyph.Text.AsSpan(), 0f, in clip);
                break;
            case GlyphMark.Cross:
                var a = centre - new float2(inner, inner);
                var b = centre + new float2(inner, inner);
                var c = centre + new float2(-inner, inner);
                var d = centre + new float2(inner, -inner);
                drawList.AddLine(in a, in b, color, stroke);
                drawList.AddLine(in c, in d, color, stroke);
                break;
            case GlyphMark.Ring:
                drawList.AddCircle(in centre, inner, color, 0, stroke);
                break;
            case GlyphMark.Square:
                var squareMin = centre - new float2(inner * 0.85f, inner * 0.85f);
                var squareMax = centre + new float2(inner * 0.85f, inner * 0.85f);
                drawList.AddRect(in squareMin, in squareMax, color, 0f, ImDrawFlags.None, stroke);
                break;
            case GlyphMark.Triangle:
                var top = centre - new float2(0f, inner);
                var left = centre + new float2(-inner * 0.95f, inner * 0.65f);
                var right = centre + new float2(inner * 0.95f, inner * 0.65f);
                drawList.AddTriangle(in top, in left, in right, color, stroke);
                break;
            case GlyphMark.Dot:
                // A diamond of four positions with the button's own filled: no letters, so no layout is implied.
                for (byte direction = 0; direction < 4; direction++)
                {
                    var dot = centre + (Toward(direction) * (radius * 0.5f));
                    if (direction == glyph.Direction)
                    {
                        drawList.AddCircleFilled(in dot, radius * 0.24f, color, 0);
                    }
                    else
                    {
                        drawList.AddCircle(in dot, radius * 0.15f, color, 0, stroke * 0.6f);
                    }
                }

                break;
            case GlyphMark.Press:
                if (glyph.Text.Length > 0)
                {
                    goto case GlyphMark.Text;
                }

                drawList.AddCircle(in centre, inner, color, 0, stroke);
                break;
            case GlyphMark.Arrow:
                var letter = centre - new float2(textWidth * 0.4f, textSize * 0.4f);
                float4? noClip = null;
                drawList.AddText(_font, textSize * 0.8f, in letter, color, glyph.Text.AsSpan(), 0f, in noClip);
                Arrowhead(drawList, centre + (Toward(glyph.Direction) * (radius * 0.98f)), glyph.Direction, radius * 0.34f, color);
                break;
            case GlyphMark.Lines:
                for (var line = -1; line <= 1; line++)
                {
                    var from = centre + new float2(-inner * 0.8f, line * inner * 0.55f);
                    var to = centre + new float2(inner * 0.8f, line * inner * 0.55f);
                    drawList.AddLine(in from, in to, color, stroke * 0.7f);
                }

                break;
            case GlyphMark.Windows:
                var backMin = centre + new float2(-inner * 0.8f, -inner * 0.6f);
                var backMax = centre + new float2(inner * 0.3f, inner * 0.3f);
                var frontMin = centre + new float2(-inner * 0.3f, -inner * 0.3f);
                var frontMax = centre + new float2(inner * 0.8f, inner * 0.6f);
                drawList.AddRect(in backMin, in backMax, color, 0f, ImDrawFlags.None, stroke * 0.7f);
                drawList.AddRect(in frontMin, in frontMax, color, 0f, ImDrawFlags.None, stroke * 0.7f);
                break;
            case GlyphMark.Plus:
                var vTop = centre - new float2(0f, inner * 0.7f);
                var vBottom = centre + new float2(0f, inner * 0.7f);
                drawList.AddLine(in vTop, in vBottom, color, stroke);
                goto case GlyphMark.Minus;
            case GlyphMark.Minus:
                var hLeft = centre - new float2(inner * 0.7f, 0f);
                var hRight = centre + new float2(inner * 0.7f, 0f);
                drawList.AddLine(in hLeft, in hRight, color, stroke);
                break;
        }
    }

    // A plus of two arms in ink, with the pressed direction's arm marked by an arrowhead in paper.
    private static void DrawDPad(ImDrawListPtr drawList, float2 centre, float radius, ImColor8 ink, ImColor8 paper, byte direction)
    {
        var arm = radius * 0.36f;
        var wideMin = centre - new float2(radius, arm);
        var wideMax = centre + new float2(radius, arm);
        var tallMin = centre - new float2(arm, radius);
        var tallMax = centre + new float2(arm, radius);
        drawList.AddRectFilled(in wideMin, in wideMax, ink, arm * 0.4f, ImDrawFlags.None);
        drawList.AddRectFilled(in tallMin, in tallMax, ink, arm * 0.4f, ImDrawFlags.None);
        Arrowhead(drawList, centre + (Toward(direction) * (radius * 0.92f)), direction, arm * 0.9f, paper);
    }

    // A mouse outline split into two buttons, with the bound button, the wheel or a side-button number lit.
    [HotPath]
    private void DrawMouse(ImDrawListPtr drawList, float2 min, float2 max, ImColor8 ink, float stroke, in Glyph glyph)
    {
        var width = max.X - min.X;
        var split = min.Y + ((max.Y - min.Y) * 0.42f);
        var middleX = (min.X + max.X) / 2f;
        var rounding = width * 0.45f;
        if (glyph.Mark == GlyphMark.None && glyph.Direction is 1 or 3)
        {
            var left = glyph.Direction == 3;
            var litMin = new float2(left ? min.X : middleX, min.Y);
            var litMax = new float2(left ? middleX : max.X, split);
            drawList.AddRectFilled(in litMin, in litMax, ink, rounding, left ? ImDrawFlags.RoundCornersTopLeft : ImDrawFlags.RoundCornersTopRight);
        }

        drawList.AddRect(in min, in max, ink, rounding, ImDrawFlags.None, stroke);
        var splitLeft = new float2(min.X, split);
        var splitRight = new float2(max.X, split);
        var splitTop = new float2(middleX, min.Y);
        drawList.AddLine(in splitLeft, in splitRight, ink, stroke * 0.7f);
        var splitMiddle = new float2(middleX, split);
        drawList.AddLine(in splitTop, in splitMiddle, ink, stroke * 0.7f);

        if (glyph.Direction == 0 || glyph.Mark == GlyphMark.Dot)
        {
            var wheelMin = new float2(middleX - (width * 0.12f), min.Y + ((split - min.Y) * 0.2f));
            var wheelMax = new float2(middleX + (width * 0.12f), split - ((split - min.Y) * 0.15f));
            drawList.AddRectFilled(in wheelMin, in wheelMax, ink, width * 0.12f, ImDrawFlags.None);
        }

        if (glyph.Mark == GlyphMark.Text)
        {
            var size = (max.Y - split) * 0.8f;
            var textWidth = ImGui.CalcTextSize(glyph.Text.AsSpan(), false, -1f).X * size / _bodySize;
            var at = new float2(middleX - (textWidth / 2f), split + ((max.Y - split - size) / 2f));
            float4? clip = null;
            drawList.AddText(_font, size, in at, ink, glyph.Text.AsSpan(), 0f, in clip);
        }
    }

    private static void Arrowhead(ImDrawListPtr drawList, float2 tip, byte direction, float size, ImColor8 color)
    {
        var forward = Toward(direction);
        var side = new float2(-forward.Y, forward.X);
        var baseCentre = tip - (forward * size);
        var a = baseCentre + (side * size);
        var b = baseCentre - (side * size);
        drawList.AddTriangleFilled(in tip, in a, in b, color);
    }

    // The unit vector of a direction: 0 up, 1 right, 2 down, 3 left (screen y grows down).
    private static float2 Toward(byte direction) => direction switch
    {
        0 => new float2(0f, -1f),
        1 => new float2(1f, 0f),
        2 => new float2(0f, 1f),
        _ => new float2(-1f, 0f),
    };
}
