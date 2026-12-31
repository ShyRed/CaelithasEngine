using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>Smooth steps and humps without a root or an angle.</summary>
[Deterministic]
internal static class WeatherCurves
{
    /// <summary>From 0 at 0 and below to 1 at 1 and above.</summary>
    [HotPath]
    public static double Rise(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - (2 * x));
    }

    /// <summary>1 in the middle, 0 from -1 and 1 on.</summary>
    [HotPath]
    public static double Hump(double x)
    {
        var left = Math.Max(0, 1 - (x * x));
        return left * left;
    }
}
