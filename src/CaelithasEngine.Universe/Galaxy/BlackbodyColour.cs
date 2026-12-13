using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Universe.Galaxy;

/// <summary>The colour of a star by its temperature: 64 blackbody colours from 1,000 K to 40,000 K, in linear sRGB of unit luminance.</summary>
/// <remarks>
/// <para>
/// Entry <c>i</c> is a blackbody of <c>1,000 K · 40^(i/63)</c>, about 6% hotter per step. Each comes from Planck's law
/// integrated from 360 to 830 nm in 1 nm steps against the CIE 1931 2° colour-matching functions as Wyman, Sloan and
/// Shirley 2013 fit them (JCGT 2(2)), giving XYZ; then IEC 61966-2-1's matrix to linear sRGB (Rec. 709 primaries, D65
/// white), negative channels clamped to 0, and scaled to luminance <c>0.2126 R + 0.7152 G + 0.0722 B = 1</c>. Flux
/// carries the brightness; the colour only tints it. White is D65 (about 6,500 K), so the Sun comes out slightly warm.
/// </para>
/// <para>
/// The fit, not the CIE's own table (CC BY-SA 4.0), is used, so the data carries no share-alike terms; it puts Illuminant
/// A within 1.4e-3 of the CIE chromaticity. A test regenerates the table. Sources: <c>docs/research/galaxy-and-sky.md</c>.
/// Colour is visual only, so a Sky Object's colour may use it freely; the table is a GPU buffer for slice 18.
/// </para>
/// </remarks>
[Deterministic]
public static class BlackbodyColour
{
    /// <summary>The number of entries.</summary>
    public const int Count = 64;

    /// <summary>The coolest entry's temperature, in kelvin.</summary>
    public const double MinTemperature = 1_000;

    /// <summary>The hottest entry's temperature, in kelvin.</summary>
    public const double MaxTemperature = 40_000;

    private const double LnSpan = 3.688_879_454_113_936; // ln 40

    // R, G, B per entry, coolest first.
    private static readonly float[] Rgb =
    [
        4.28272f, 0.12513f, 0.00000f, // 1000 K
        4.12038f, 0.17339f, 0.00000f, // 1060 K
        3.95484f, 0.22260f, 0.00000f, // 1124 K
        3.78829f, 0.27211f, 0.00000f, // 1192 K
        3.62257f, 0.32137f, 0.00000f, // 1264 K
        3.45922f, 0.36992f, 0.00000f, // 1340 K
        3.29950f, 0.41740f, 0.00000f, // 1421 K
        3.14439f, 0.46351f, 0.00000f, // 1507 K
        2.99465f, 0.50802f, 0.00000f, // 1597 K
        2.85084f, 0.55077f, 0.00000f, // 1694 K
        2.71334f, 0.59165f, 0.00000f, // 1796 K
        2.58239f, 0.63057f, 0.00000f, // 1904 K
        2.45404f, 0.66641f, 0.02296f, // 2019 K
        2.33207f, 0.69992f, 0.05009f, // 2141 K
        2.21661f, 0.73117f, 0.08058f, // 2270 K
        2.10757f, 0.76016f, 0.11444f, // 2407 K
        2.00483f, 0.78695f, 0.15163f, // 2552 K
        1.90821f, 0.81159f, 0.19207f, // 2706 K
        1.81751f, 0.83415f, 0.23563f, // 2869 K
        1.73251f, 0.85472f, 0.28215f, // 3042 K
        1.65297f, 0.87339f, 0.33143f, // 3225 K
        1.57867f, 0.89025f, 0.38324f, // 3420 K
        1.50936f, 0.90539f, 0.43732f, // 3626 K
        1.44478f, 0.91893f, 0.49339f, // 3845 K
        1.38472f, 0.93095f, 0.55115f, // 4077 K
        1.32892f, 0.94157f, 0.61029f, // 4323 K
        1.27715f, 0.95088f, 0.67048f, // 4583 K
        1.22919f, 0.95899f, 0.73140f, // 4860 K
        1.18482f, 0.96598f, 0.79273f, // 5153 K
        1.14382f, 0.97197f, 0.85413f, // 5463 K
        1.10599f, 0.97704f, 0.91531f, // 5793 K
        1.07111f, 0.98129f, 0.97596f, // 6142 K
        1.03900f, 0.98479f, 1.03581f, // 6512 K
        1.00946f, 0.98764f, 1.09460f, // 6905 K
        0.98232f, 0.98990f, 1.15211f, // 7322 K
        0.95739f, 0.99166f, 1.20813f, // 7763 K
        0.93452f, 0.99297f, 1.26248f, // 8231 K
        0.91354f, 0.99390f, 1.31503f, // 8728 K
        0.89430f, 0.99451f, 1.36566f, // 9254 K
        0.87667f, 0.99484f, 1.41428f, // 9812 K
        0.86050f, 0.99494f, 1.46084f, // 10404 K
        0.84569f, 0.99486f, 1.50531f, // 11031 K
        0.83211f, 0.99462f, 1.54766f, // 11696 K
        0.81965f, 0.99426f, 1.58791f, // 12401 K
        0.80822f, 0.99380f, 1.62609f, // 13149 K
        0.79774f, 0.99327f, 1.66224f, // 13942 K
        0.78811f, 0.99268f, 1.69641f, // 14783 K
        0.77926f, 0.99206f, 1.72866f, // 15674 K
        0.77112f, 0.99141f, 1.75906f, // 16619 K
        0.76363f, 0.99074f, 1.78769f, // 17622 K
        0.75674f, 0.99008f, 1.81462f, // 18684 K
        0.75038f, 0.98941f, 1.83993f, // 19811 K
        0.74452f, 0.98875f, 1.86372f, // 21006 K
        0.73912f, 0.98810f, 1.88604f, // 22272 K
        0.73412f, 0.98747f, 1.90700f, // 23615 K
        0.72950f, 0.98686f, 1.92665f, // 25039 K
        0.72522f, 0.98627f, 1.94509f, // 26549 K
        0.72126f, 0.98570f, 1.96237f, // 28150 K
        0.71759f, 0.98516f, 1.97858f, // 29848 K
        0.71419f, 0.98464f, 1.99377f, // 31648 K
        0.71103f, 0.98414f, 2.00801f, // 33556 K
        0.70810f, 0.98366f, 2.02136f, // 35580 K
        0.70537f, 0.98321f, 2.03387f, // 37725 K
        0.70283f, 0.98278f, 2.04560f, // 40000 K
    ];

    /// <summary>Every entry's linear sRGB, three floats per entry, coolest first: upload this as the GPU's colour table.</summary>
    public static ReadOnlySpan<float> Table => Rgb;

    /// <summary>The entry nearest <paramref name="temperature"/> kelvin, in log temperature; outside the range, the end entry.</summary>
    public static int IndexOf(double temperature)
    {
        if (!(temperature > MinTemperature))
        {
            return 0;
        }

        var position = DetMath.Log(temperature / MinTemperature) / LnSpan * (Count - 1);
        return (int)Math.Min(Math.Floor(position + 0.5), Count - 1);
    }

    /// <summary>The temperature of entry <paramref name="index"/>, in kelvin.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The index is not from 0 to 63.</exception>
    public static double TemperatureOf(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        return MinTemperature * DetMath.Exp(index * LnSpan / (Count - 1));
    }

    /// <summary>The linear sRGB colour of entry <paramref name="index"/>, of unit luminance.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The index is not from 0 to 63.</exception>
    public static float3 Colour(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        return new float3(Rgb[3 * index], Rgb[(3 * index) + 1], Rgb[(3 * index) + 2]);
    }
}
