using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>What the ground makes of the wind that blows over open land: how fast it is at a height, how it gives way to slopes, and how much it
/// gusts.</summary>
/// <remarks>
/// <para>
/// <b>Height.</b> The logarithmic law. At some height the ground below no longer tells sea from forest, so all have the same wind there, and what is
/// left of it further down hangs on the roughness: 1.2 times the open land's wind at 10 m over a sea, 0.7 times over a forest.
/// </para>
/// <para>
/// <b>Relief.</b> Air would rather go round than over: the part of the wind that runs at a slope loses up to half. What is left of it climbs, which is
/// the lift along a ridge. A summit reaches into the faster wind higher up, a hollow is sheltered.
/// </para>
/// <para>All of it goes with the wind itself, so the years' mean wind stays the Climate's as this ground has it.</para>
/// </remarks>
[Deterministic]
internal static class GroundWind
{
    /// <summary>Metres at which wind is measured.</summary>
    public const double Measured = 10;

    /// <summary>What the wind has at the height at which eddies travel, some 100 m, against the measured one.</summary>
    public const double Carries = 1.43;

    // Metres of roughness of the open land that a weather's wind is told for; the height at which ground of any kind has the same wind; and the
    // one from which on none is felt.
    private const double Open = 0.05;
    private const double Alike = 200;
    private const double Unfelt = 1_000;

    // What a slope takes at most of the wind that runs at it, how steep it is for half of that, and metres over which that and the climb fade upwards.
    private const double Blocks = 0.5;
    private const double Steep = 0.05;
    private const double Reaches = 1_000;

    // How much of its height above the land a summit reaches into the wind there, and metres of depth that halve the wind.
    private const double Exposed = 0.3;
    private const double Shelters = 800;

    private static readonly double PerMeasured = 1 / DetMath.Log(1 + (Measured / Open));
    private static readonly double AtAlike = DetMath.Log(1 + (Alike / Open)) * PerMeasured;

    /// <summary>The mean wind and how strong its gusts are.</summary>
    /// <param name="open">The wind at 10 m over open level land, level with the ground.</param>
    /// <param name="direction">The unit direction.</param>
    /// <param name="altitude">Metres above the ground.</param>
    /// <param name="ground">The ground.</param>
    /// <param name="spread">Takes the wind that gusts are shares of: along it their standard deviation is its length.</param>
    [HotPath]
    public static double3 At(double3 open, double3 direction, double altitude, in WindGround ground, out double3 spread)
    {
        altitude = Math.Max(0, altitude);
        var wind = Around(open, ground, altitude, out var climbs);
        var rough = ground.Roughness;
        var perAlike = 1 / DetMath.Log(1 + (Alike / rough));

        // Eddies are as strong at any height near the ground, where the wind itself is not, and die down far above. None at the very bottom.
        spread = wind * (AtAlike * perAlike * DetMath.Exp(-altitude / Unfelt) * altitude / (altitude + 0.3));

        // A summit reaches up, but on its ground too there is no wind.
        var up = Exposed * Math.Max(0, ground.Above);
        var fast = up == 0 ? Fast(altitude) : altitude >= Measured ? Fast(altitude + up) : Fast(altitude) * Fast(Measured + up) / Fast(Measured);
        return (wind + (direction * climbs)) * fast;

        double Fast(double at) => at < Alike
            ? DetMath.Log(1 + (at / rough)) * perAlike * AtAlike
            : DetMath.Log(1 + (Math.Min(at, Unfelt) / Open)) * PerMeasured;
    }

    /// <summary>What is left of the weather's wind at a height, if so much of it is near the ground: evenly more upwards, and all of it from where no ground is
    /// felt.</summary>
    [HotPath]
    public static double LeftAt(double near, double altitude) => near + ((1 - near) * WeatherCurves.Rise(altitude / Unfelt));

    /// <summary>The wind that carries the eddies over a spot.</summary>
    [HotPath]
    public static double3 CarriesAt(double3 open, in WindGround ground) => Around(open, ground, Measured, out _) * Carries;

    private static double3 Around(double3 open, in WindGround ground, double altitude, out double climbs)
    {
        var slope = ground.Slope;
        var steep = double3.Dot(slope, slope);
        climbs = 0;
        if (steep > 0)
        {
            var near = DetMath.Exp(-altitude / Reaches);
            open -= slope * (double3.Dot(open, slope) * near * Blocks / (steep + (Steep * Steep)));
            climbs = double3.Dot(open, slope) * near;
        }

        var sheltered = ground.Above < 0 ? Shelters / (Shelters - ground.Above) : 1;
        climbs *= sheltered;
        return open * sheltered;
    }
}
