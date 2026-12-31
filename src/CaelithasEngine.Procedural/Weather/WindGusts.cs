using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using static CaelithasEngine.Procedural.Weather.WeatherCurves;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>The gusts: eddies of 16 to 256 m that the wind carries along, for any place and time.</summary>
/// <remarks>
/// <para>
/// <b>They can't race.</b> A pattern that is read at the place less wind times time runs the faster the longer the clock has run, whenever the wind
/// changes. The right way, summing the wind up as it blew, has no formula where wind changes from place to place. So the pattern is made anew every
/// minute: two overlap, one growing while the other fades, and each drifts all its life with the one wind that blows in its middle. No pattern is ever
/// more than a minute's way from where it was made, so the clock's age doesn't matter, and neighbours, whose winds differ by a thousandth, drift alike.
/// </para>
/// <para>The strengths of the two add up in their squares, so gusts are as strong at any time. Sizes follow the law of turbulence: energy with the
/// power 5/3 of the length.</para>
/// </remarks>
[Deterministic]
internal static class WindGusts
{
    /// <summary>Microseconds from one pattern to the next.</summary>
    public const long Beat = 60_000_000;

    // Metres between the values of the largest eddies, and how many sizes, each half as large.
    private const double Largest = 256;
    private const int Sizes = 5;

    // The next size's strength, 2^(-1/3), and what brings the sum to a standard deviation of 1: a value between eight even ones from -1 to 1 has
    // 0.3697, and the strengths' squares add up to 1.8607 times the first.
    private const double Weaker = 0.7937005259840998;
    private const double First = 1 / (0.369_7 * 1.550_4);

    // Across the wind, and up and down, against along it; and metres from the ground over which air learns to rise.
    public const double Aside = 0.75;
    private const double Upward = 0.5;
    private const double Rises = 10;

    // Times as fast a day up to which gusts are as ever, and from which on there are none.
    private const double Fast = 30;
    private const double TooFast = 60;

    /// <summary>The two instants of the weather whose wind carries the patterns of a time.</summary>
    [HotPath]
    public static (UniverseTime Old, UniverseTime New) CarriedFrom(WindTime time)
    {
        BeatOf(time.Gusts, Beat, out var into);
        return (new UniverseTime(time.Time.Microseconds - (long)Math.Round(into * time.Rate)), new UniverseTime(time.Time.Microseconds + (long)Math.Round((Beat - into) * time.Rate)));
    }

    /// <summary>How much of the gusts is left where days are so many times as fast.</summary>
    [HotPath]
    public static double ShareAt(double rate) => 1 - Rise((rate - Fast) / (TooFast - Fast));

    /// <summary>The gusts round a spot.</summary>
    /// <param name="seed">Picks the patterns.</param>
    /// <param name="altitude">Metres above the ground.</param>
    /// <param name="time">The gusts' own time.</param>
    /// <param name="old">The wind that carries eddies at the first instant of <see cref="CarriedFrom"/>, m/s.</param>
    /// <param name="next">And at the second.</param>
    /// <param name="mean">The mean wind at the spot.</param>
    /// <param name="spread">From <see cref="GroundWind.At"/>.</param>
    [HotPath]
    public static GustPatterns At(Seed seed, double altitude, UniverseTime time, double3 old, double3 next, double3 mean, double3 spread)
    {
        var beat = BeatOf(time, Beat, out var into);
        var grown = Rise(into / (double)Beat);
        var strength = 1 / Math.Sqrt((grown * grown) + ((1 - grown) * (1 - grown)));
        var seconds = into / (double)UniverseTime.MicrosecondsPerSecond;
        return new(
            new GustPattern(seed.At((ulong)(beat - 1)), old, old * seconds),
            new GustPattern(seed.At((ulong)beat), next, next * (seconds - ((double)Beat / UniverseTime.MicrosecondsPerSecond))),
            (1 - grown) * strength,
            grown * strength,
            mean,
            spread,
            Upward * Math.Sqrt(double3.Dot(spread, spread)) * altitude / (altitude + Rises));
    }

    /// <summary>Which beat of a length a time lies in, and how many microseconds of it have passed.</summary>
    [HotPath]
    public static long BeatOf(UniverseTime time, long length, out long into)
    {
        var beat = Math.DivRem(time.Microseconds, length, out into);
        if (into < 0)
        {
            (beat, into) = (beat - 1, into + length);
        }

        return beat;
    }

    /// <summary>A pattern's three numbers at a place, each with a mean of 0 and a standard deviation of 1.</summary>
    [HotPath]
    public static double3 Pattern(Seed seed, double3 place)
    {
        var sum = default(double3);
        var (per, strength) = (1 / Largest, First);
        for (var size = 0; size < Sizes; size++)
        {
            sum += Values(seed.Value + ((ulong)size * 0x9E37_79B9_7F4A_7C15), place * per) * strength;
            per *= 2;
            strength *= Weaker;
        }

        return sum;
    }

    private static double3 Values(ulong seed, double3 at)
    {
        var (fx, fy, fz) = (Math.Floor(at.X), Math.Floor(at.Y), Math.Floor(at.Z));
        var (x, y, z) = (Rise(at.X - fx), Rise(at.Y - fy), Rise(at.Z - fz));
        var (ax, ay, az) = ((ulong)(long)fx * 0xD6E8_FEB8_6659_FD93, (ulong)(long)fy * 0xA076_1D64_78BD_642F, (ulong)(long)fz * 0xE703_7ED1_A0B4_28DB);
        var (bx, by, bz) = (ax + 0xD6E8_FEB8_6659_FD93, ay + 0xA076_1D64_78BD_642F, az + 0xE703_7ED1_A0B4_28DB);
        var low = Between(Between(Value(seed, ax, ay, az), Value(seed, bx, ay, az), x), Between(Value(seed, ax, by, az), Value(seed, bx, by, az), x), y);
        var high = Between(Between(Value(seed, ax, ay, bz), Value(seed, bx, ay, bz), x), Between(Value(seed, ax, by, bz), Value(seed, bx, by, bz), x), y);
        return Between(low, high, z);
    }

    /// <summary>63 even bits for a cell of a lattice.</summary>
    [HotPath]
    public static ulong HashOf(ulong seed, ulong x, ulong y, ulong z)
    {
        (x, y, z) = (x * 0xD6E8_FEB8_6659_FD93, y * 0xA076_1D64_78BD_642F, z * 0xE703_7ED1_A0B4_28DB);
        return Mixed(seed ^ (x + (y ^ (z >> 29)) + z));
    }

    private static ulong Mixed(ulong h)
    {
        h = (h ^ (h >> 30)) * 0xBF58_476D_1CE4_E5B9;
        h = (h ^ (h >> 27)) * 0x94D0_49BB_1331_11EB;
        return h ^ (h >> 31);
    }

    private static double3 Between(double3 a, double3 b, double share) => a + ((b - a) * share);

    // Three even numbers from -1 to 1 for a corner, from one hash: SplitMix64's finaliser.
    private static double3 Value(ulong seed, ulong x, ulong y, ulong z)
    {
        const double Unit = 1.0 / (1 << 20);
        var h = Mixed(seed ^ (x + (y ^ (z >> 29)) + z));
        return new double3(((h & 0x1F_FFFF) * Unit) - 1, (((h >> 21) & 0x1F_FFFF) * Unit) - 1, ((h >> 43) * Unit) - 1);
    }
}
