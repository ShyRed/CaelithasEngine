namespace CaelithasEngine.UI;

// Contrast between two opaque sRGB colours, for the Skin tests and later the gallery.
internal static class Contrast
{
    // WCAG 2.2 contrast ratio, 1 to 21: (L1 + 0.05) / (L2 + 0.05) of relative luminance.
    // https://www.w3.org/TR/WCAG22/#dfn-contrast-ratio
    public static double Ratio(Srgb a, Srgb b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    // APCA-W3 0.0.98G-4g lightness contrast Lc of text on a background, about -108 to 106; its sign gives polarity.
    // A second opinion only: WCAG 3 is a draft. https://github.com/Myndex/apca-w3
    public static double Apca(Srgb text, Srgb background)
    {
        var textY = Clamp(ApcaY(text));
        var backY = Clamp(ApcaY(background));
        if (Math.Abs(backY - textY) < 0.0005)
        {
            return 0;
        }

        if (backY > textY)
        {
            var contrast = (Math.Pow(backY, 0.56) - Math.Pow(textY, 0.57)) * 1.14;
            return contrast < 0.1 ? 0 : (contrast - 0.027) * 100;
        }

        var reverse = (Math.Pow(backY, 0.65) - Math.Pow(textY, 0.62)) * 1.14;
        return reverse > -0.1 ? 0 : (reverse + 0.027) * 100;

        static double Clamp(double y) => y < 0.022 ? y + Math.Pow(0.022 - y, 1.414) : y;
    }

    private static double Luminance(Srgb color) =>
        (0.2126 * Linear(color.R)) + (0.7152 * Linear(color.G)) + (0.0722 * Linear(color.B));

    private static double Linear(byte channel)
    {
        var c = channel / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static double ApcaY(Srgb color) =>
        (0.2126729 * Math.Pow(color.R / 255.0, 2.4)) + (0.7151522 * Math.Pow(color.G / 255.0, 2.4)) + (0.0721750 * Math.Pow(color.B / 255.0, 2.4));
}
