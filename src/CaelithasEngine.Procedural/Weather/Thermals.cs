using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Universe;
using CaelithasEngine.Universe.Atmospheres;
using static CaelithasEngine.Procedural.Weather.WeatherCurves;

namespace CaelithasEngine.Procedural.Weather;

/// <summary>Thermals: columns of warm air that rise from sunlit ground, each with air that sinks slowly far round it.</summary>
/// <remarks>
/// <para>
/// <b>Where to look.</b> Each has one place that it rises from, and asks the ground there: dark dry ground, a slope towards the sun and the lee of a wood
/// make it strong, wood and wet ground weak, water and shade none. The Seed only says where one may be.
/// </para>
/// <para>
/// <b>What sinks.</b> Far round its core, to some four times as wide, each takes down what it brings up: slowly, as pilots find it between thermals. So at any
/// height the mean over an area is 0, whatever ground lies below.
/// </para>
/// <para>
/// <b>Drift.</b> As the gusts have it (<see cref="WindGusts"/>): two patterns overlap in time, each carried all its life by the one wind in its middle, so
/// none can race. In them each lives eight to fifteen minutes with a beginning of its own. These are minutes of the Ticks, as a pilot has them, however fast the day.
/// </para>
/// <para>A pattern is a cube lattice through the whole body with one point a cell, of which those close to the ground count: so there is no pole and no
/// seam, and none is nearer to another than chance has it.</para>
/// </remarks>
[Deterministic]
internal static class Thermals
{
    /// <summary>Microseconds from one pattern to the next.</summary>
    public const long Beat = 480_000_000;

    // Metres: a cell's side, how far round the widest one air sinks, and how far from the ground a point may lie. A side is more than both together.
    private const double Side = 1_000;
    private const double Widest = 880;
    private const double Shell = 250;

    // The core's area against all of it, and so how fast air sinks at most against how fast it rises.
    private const double Core = 0.0676;

    /// <summary>Metres above the ground at which they begin. Below it air only gathers, so grass and trees feel wind and gusts alone.</summary>
    public const double Lowest = 30;
    private const double Grown = 200;

    // Metres of depth for each kelvin that the land's day swings by, and the depth that others are measured by.
    private const double PerKelvin = 120;
    private const double Deep = 2_000;

    // Kelvin: a sea's day swings by no more, and it has none.
    private const double Shallow = 3;

    // A mean one's strongest rise over the best ground, m/s; the share of the light that ground needs before it gives any; the light of high noon in spring.
    private const double Strongest = 5;
    private const double Needs = 0.2;
    private const double FullLight = 0.75;

    // Metres upwind at which a wood shelters, and how much more its lee gives.
    private const double Sheltered = 300;
    private const double Lee = 0.6;

    // Metres a second at 10 m from which on wind tears them, and over which it leaves none.
    private const double Tears = 7;

    /// <summary>What the wind at 10 m over open land is a few hundred metres up, where they drift.</summary>
    private const double Aloft = 1.56;

    /// <summary>How high they may reach by the day's swing and the light on level ground; 0 for none.</summary>
    [HotPath]
    public static double DepthOf(double swing, double light) => PerKelvin * Math.Max(0, swing - Shallow) * Rise(light / FullLight * 1.2);

    /// <summary>The two instants of the weather whose wind carries the patterns of a time.</summary>
    [HotPath]
    public static (UniverseTime Old, UniverseTime New) CarriedFrom(WindTime time)
    {
        WindGusts.BeatOf(time.Gusts, Beat, out var into);
        return (new UniverseTime(time.Time.Microseconds - (long)Math.Round(into * time.Rate)), new UniverseTime(time.Time.Microseconds + (long)Math.Round((Beat - into) * time.Rate)));
    }

    /// <summary>How fast the air rises at a spot, m/s; less than 0 where it sinks.</summary>
    /// <param name="seed">Picks them.</param>
    /// <param name="weather">Whose ground they rise from.</param>
    /// <param name="direction">The unit direction.</param>
    /// <param name="radius">The body's, in metres.</param>
    /// <param name="altitude">Metres above the ground.</param>
    /// <param name="time">The Ticks' own time.</param>
    /// <param name="air">What the weather has for them.</param>
    [HotPath]
    public static double RiseAt(Seed seed, BodyWeather weather, double3 direction, double radius, double altitude, UniverseTime time, in ThermalAir air)
    {
        var up = altitude / air.Depth;
        var share = air.Share * (1 - Rise((Math.Sqrt(double3.Dot(air.Wind, air.Wind)) - Tears) / Tears));
        if (up >= 1.1 || share <= 0 || altitude <= Lowest)
        {
            return 0;
        }

        // None by the ground, most at a third of the depth, none over it.
        share *= Strongest * Math.Sqrt(air.Depth / Deep) * up * 1.4 / (up + 0.1) * Rise((1.1 - up) / 0.8) * Rise((altitude - Lowest) / (Grown - Lowest));
        var beat = WindGusts.BeatOf(time, Beat, out var into);
        return share * (Of(seed.At((ulong)(beat - 1)), air.Old * Aloft, into + Beat, air) + Of(seed.At((ulong)beat), air.Next * Aloft, into, air));

        // One pattern: so many microseconds of its two beats have passed, and in the middle it lies where the lattice does.
        double Of(Seed own, double3 carries, long passed, in ThermalAir air)
        {
            var middle = (direction * radius) - (carries * ((passed - Beat) / (double)UniverseTime.MicrosecondsPerSecond));
            middle *= radius / Math.Sqrt(double3.Dot(middle, middle));
            var (x, y, z) = (Math.Floor(middle.X / Side) - 1, Math.Floor(middle.Y / Side) - 1, Math.Floor(middle.Z / Side) - 1);
            var sum = 0.0;
            for (var k = 0; k < 27; k++)
            {
                var (cx, cy, cz) = (x + (k % 3), y + (k / 3 % 3), z + (k / 9));
                var hash = WindGusts.HashOf(own.Value, (ulong)(long)cx, (ulong)(long)cy, (ulong)(long)cz);
                const double Unit = 1.0 / (1 << 21);
                var point = new double3(cx + ((hash & 0x1F_FFFF) * Unit), cy + (((hash >> 21) & 0x1F_FFFF) * Unit), cz + ((hash >> 43) * Unit)) * Side;
                var away = point - middle;
                var far = double3.Dot(away, away);
                if (far >= (Widest * Widest) + (Shell * Shell))
                {
                    continue;
                }

                var out2 = double3.Dot(point, point);
                if (out2 <= (radius - Shell) * (radius - Shell) || out2 >= (radius + Shell) * (radius + Shell))
                {
                    continue;
                }

                var down = double3.Dot(away, middle) / radius;
                var off = (far - (down * down)) / (Widest * Widest);
                if (off < 1)
                {
                    sum += One(new Seed(hash).At(1), point, off, carries, passed, air);
                }
            }

            return sum;
        }

        double One(Seed own, double3 point, double off, double3 carries, long passed, in ThermalAir air)
        {
            // Its size, its life within the two beats, and how strong it is against others.
            var size = 0.6 + (0.4 * own.At(0).ToUnitDouble());
            off /= size * size;
            var life = 0.5 + (0.44 * own.At(1).ToUnitDouble());
            var start = (1 - life) * own.At(2).ToUnitDouble();
            var age = ((passed / (2.0 * Beat)) - start) / life;
            if (off >= 1 || age <= 0 || age >= 1)
            {
                return 0;
            }

            // Where it rose from as it began.
            var source = point + (carries * (((2 * start) - 1) * Beat / UniverseTime.MicrosecondsPerSecond));
            source *= 1 / Math.Sqrt(double3.Dot(source, source));
            var gives = weather.WarmsAt(source, air);

            // A core that rises less a wide disc that sinks. Over the square of the distance, (1 - x / c)² of the one adds up to c times (1 - x)² of the other.
            var core = Math.Max(0, 1 - (off / Core));
            return gives * (0.5 + own.At(3).ToUnitDouble()) * Rise(4 * age) * Rise(4 * (1 - age)) * ((core * core) - (Core * (1 - off) * (1 - off)));
        }
    }

    /// <summary>What the ground gives a thermal, 0 for nothing and 1 for the best level ground at noon.</summary>
    /// <param name="direction">Where it rises from.</param>
    /// <param name="ground">The ground there.</param>
    /// <param name="roughUpwind">The roughness of the ground upwind, or 0.</param>
    /// <param name="sun">The late sun, <see cref="WeatherSun.Late"/>.</param>
    [HotPath]
    public static double GivenBy(double3 direction, in WindGround ground, double roughUpwind, double3 sun)
    {
        // The light on the slope as it lies.
        var light = Math.Max(0, double3.Dot(direction, sun) - double3.Dot(ground.Slope, sun)) / Math.Sqrt(1 + double3.Dot(ground.Slope, ground.Slope));
        var lee = roughUpwind > ground.Roughness ? 1 + (Lee * Rise(DetMath.Log(roughUpwind / ground.Roughness) / 3)) : 1;
        return Math.Clamp(((ground.Heats * light / FullLight) - Needs) / (1 - Needs), 0, 1.5) * lee;
    }

    /// <summary>The place upwind of a source whose roughness counts.</summary>
    [HotPath]
    public static double3 UpwindOf(double3 direction, double3 wind, double radius)
    {
        var place = direction - (wind * (Sheltered / (radius * (0.1 + Math.Sqrt(double3.Dot(wind, wind))))));
        return place * (1 / Math.Sqrt(double3.Dot(place, place)));
    }
}

/// <summary>What the weather over a spot has for thermals.</summary>
/// <param name="Wind">The wind now, at 10 m over open land.</param>
/// <param name="Old">The same in the middle of the older pattern.</param>
/// <param name="Next">And of the newer.</param>
/// <param name="Sun">The late sun.</param>
/// <param name="Depth">Metres that they reach up.</param>
/// <param name="Share">Times as strong as the recipe, the clouds and the day's pace leave them; 0 for none.</param>
internal readonly record struct ThermalAir(double3 Wind, double3 Old, double3 Next, double3 Sun, double Depth, double Share);
