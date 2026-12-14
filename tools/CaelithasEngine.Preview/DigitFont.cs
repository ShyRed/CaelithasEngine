namespace CaelithasEngine.Preview;

/// <summary>
/// The contact sheets' label font: 5 x 7 pixel digits, our own drawing, so the labels are exact on every OS and need
/// no font file or licence (docs/research/preview-tool.md, section 7).
/// </summary>
internal static class DigitFont
{
    public const int GlyphWidth = 5;
    public const int GlyphHeight = 7;

    // One byte a row, top row first; bit 4 is the left column.
    private static ReadOnlySpan<byte> Glyphs =>
    [
        0b01110, 0b10001, 0b10011, 0b10101, 0b11001, 0b10001, 0b01110, // 0
        0b00100, 0b01100, 0b00100, 0b00100, 0b00100, 0b00100, 0b01110, // 1
        0b01110, 0b10001, 0b00001, 0b00110, 0b01000, 0b10000, 0b11111, // 2
        0b11110, 0b00001, 0b00001, 0b01110, 0b00001, 0b00001, 0b11110, // 3
        0b00010, 0b00110, 0b01010, 0b10010, 0b11111, 0b00010, 0b00010, // 4
        0b11111, 0b10000, 0b11110, 0b00001, 0b00001, 0b10001, 0b01110, // 5
        0b00110, 0b01000, 0b10000, 0b11110, 0b10001, 0b10001, 0b01110, // 6
        0b11111, 0b00001, 0b00010, 0b00100, 0b01000, 0b01000, 0b01000, // 7
        0b01110, 0b10001, 0b10001, 0b01110, 0b10001, 0b10001, 0b01110, // 8
        0b01110, 0b10001, 0b10001, 0b01111, 0b00001, 0b00010, 0b01100, // 9
    ];

    /// <summary>
    /// Burns <paramref name="number"/> into <paramref name="image"/> on a dark box, its top-left at (x, y), with
    /// <paramref name="scale"/> pixels a font pixel: 2 gives 10 x 14 px digits.
    /// </summary>
    public static void DrawLabel(RgbaImage image, int x, int y, ulong number, int scale)
    {
        Span<char> digits = stackalloc char[20];
        number.TryFormat(digits, out var count, default, System.Globalization.CultureInfo.InvariantCulture);
        var advance = (GlyphWidth + 1) * scale;
        image.Fill(x, y, (count * advance) + scale, (GlyphHeight + 2) * scale, Rgba.LabelBack);
        for (var i = 0; i < count; i++)
        {
            var glyph = Glyphs.Slice((digits[i] - '0') * GlyphHeight, GlyphHeight);
            for (var row = 0; row < GlyphHeight; row++)
            {
                for (var column = 0; column < GlyphWidth; column++)
                {
                    if ((glyph[row] & (1 << (GlyphWidth - 1 - column))) != 0)
                    {
                        image.Fill(x + scale + (i * advance) + (column * scale), y + scale + (row * scale), scale, scale, Rgba.Label);
                    }
                }
            }
        }
    }
}
