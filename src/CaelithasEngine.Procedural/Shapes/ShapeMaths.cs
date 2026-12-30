using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Shapes;

[Deterministic]
internal static class ShapeMaths
{
    /// <summary>From 0 at 0 to 1 at 1, level at both ends, and no further.</summary>
    public static double Smooth(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - (2 * t));
    }

    /// <summary>How much a Blend of a width adds or takes where two fields are equal but for <paramref name="apart"/> (Quilez's quadratic).</summary>
    public static double Fillet(double apart, double width)
    {
        var h = width > 0 ? Math.Max(width - Math.Abs(apart), 0) / width : 0;
        return h * h * width * 0.25;
    }
}
