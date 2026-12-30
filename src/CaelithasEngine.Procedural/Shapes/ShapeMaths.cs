using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Shapes;

[Deterministic]
internal static class ShapeMaths
{
    /// <summary>How much room a field leaves around a point, in metres: never more than there is, 0 inside.</summary>
    public static double Clear(IShapeField field, double x, double y, double z) =>
        Math.Max(field is IShapeClearance form ? form.Clear(x, y, z) : field.Distance(x, y, z) / 2, 0);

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
