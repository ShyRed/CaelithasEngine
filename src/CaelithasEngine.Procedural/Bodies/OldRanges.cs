using Brutal.Numerics;
using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;
using CaelithasEngine.Procedural.Noise;
using static CaelithasEngine.Procedural.Bodies.SphereWays;

namespace CaelithasEngine.Procedural.Bodies;

/// <summary>Worn mountain ranges inside continents, far from today's plate borders: where plates met long ago.</summary>
/// <remarks>
/// <para>
/// Each comes from its own number and looks for land without young mountains, away from those before it. So more of them move none
/// that is there.
/// Where two cross, the higher one counts, so their order can't matter.
/// </para>
/// <para>
/// This is the ground before rivers: erosion takes a third or so of it and makes the valleys. Numbers are from
/// docs/research/volcanoes-and-old-ranges.md.
/// </para>
/// </remarks>
[Deterministic]
internal sealed class OldRanges
{
    /// <summary>The layer of the hard rock that old ranges still stand for: 0 on all other ground. Only a body with ranges has it.</summary>
    public const string Core = "core";

    /// <summary>The most they add to a body's highest ground, in metres before its scale.</summary>
    public const double Most = 1.2 * (1 + MostLift) * MostPush;

    // So many are Earth's, the clear ones: Urals, Appalachians, Scandinavia, the Great Divide and their like.
    private const int Earths = 8;

    // Metres the crust is pushed up along the crest.
    private const double LeastPush = 800;
    private const double MostPush = 1_650;

    // How hard their rock is along the crest, from as elsewhere to the hardest. Without it rivers cut them into separate hills.
    private const double Hard = 0.4;

    /// <summary>The largest value of <see cref="Core"/>, along a crest.</summary>
    public const double Hardest = 255 * Hard;

    private const double Step = 60 * Km;

    // Enough for a pinned one as long as the radius.
    private const int MostPoints = 108;

    private const double LeastLength = 700 * Km;
    private const double MostLength = 2_500 * Km;

    // Ground that plates raise more than this is a young belt, in metres.
    private const double YoungBelt = 250;

    // The land under a range rises and falls along its way. So much of that is made even, by no more than these shares of its push up and
    // down: or its crest would lie in clumps.
    private const double Even = 0.85;
    private const double MostLift = 0.6;
    private const double LeastLift = -0.4;

    // From one range's crest to another's.
    private const double Apart = 550 * Km;

    // Folds that run along a range, from crest to crest.
    private const double Fold = 135 * Km;

    private readonly List<Range> _all = [];
    private readonly Fbm _bend;
    private readonly Fbm _swell;

    /// <param name="seed">The body's.</param>
    public OldRanges(Seed seed)
    {
        seed = seed.Derive("old-ranges");
        _bend = PlateModel.Fields.Octaves(seed.Derive("bend"), 9, 1, 3, 256);
        _swell = PlateModel.Fields.Octaves(seed.Derive("swell"), 14, 1, 3, 256);
    }

    /// <summary>Finds where they lie on ground without them.</summary>
    /// <param name="amount">In times Earth's.</param>
    /// <param name="pins">Those placed by hand, among pins of other kinds.</param>
    /// <param name="radius">The body's, as pins are given in metres.</param>
    /// <param name="scale">What all heights are multiplied by afterwards.</param>
    /// <param name="seed">The body's.</param>
    /// <param name="land">Metres over the sea at a place.</param>
    /// <param name="belts">What plates raise there, in metres.</param>
    /// <param name="usual">The mean height of land over the sea: they rise from low country, or nobody would see them.</param>
    public void Place(double amount, LandformPins pins, double radius, double scale, Seed seed, Func<double3, double> land, Func<double3, double> belts, double usual)
    {
        const int Attempts = 48;
        seed = seed.Derive("old-ranges");
        for (var k = 0; k < (int)(Earths * amount); k++)
        {
            var own = seed.At((ulong)k);
            var push = LeastPush + ((MostPush - LeastPush) * own.At(0).ToUnitDouble());
            var half = (125 + (125 * own.At(1).ToUnitDouble())) * Km;
            var length = LeastLength + ((MostLength - LeastLength) * own.At(2).ToUnitDouble());
            List<double3> longest = [];
            for (var attempt = 0; attempt < Attempts && (longest.Count - 1) * Step < 0.8 * length; attempt++)
            {
                var draw = own.Derive("place").At((ulong)attempt);
                var middle = Anywhere(draw);
                if (!IsQuiet(middle))
                {
                    continue;
                }

                var heading = 2 * Math.PI * draw.At(2).ToUnitDouble();
                var bow = (draw.At(3).ToUnitDouble() - 0.5) * 1.6;
                var points = Way(middle, heading, bow, length, IsQuiet);
                longest = points.Count > longest.Count ? points : longest;
            }

            if ((longest.Count - 1) * Step >= LeastLength)
            {
                Add(longest, push, half, land);
            }
        }

        foreach (var pin in pins)
        {
            if (pin.Kind == LandformKind.OldRange && scale > 0)
            {
                var own = Seed.From(0).Derive(pin.Name);
                var points = Way(PlaceAt(pin.LatitudeDegrees, pin.LongitudeDegrees), (pin.HeadingDegrees ?? (360 * own.At(0).ToUnitDouble())) * Math.PI / 180, (own.At(1).ToUnitDouble() - 0.5) * 0.8, pin.Length / radius ?? (1_500 * Km), static _ => true);
                Add(points, pin.Height / scale ?? 1_200, pin.Width / (2 * radius) ?? (190 * Km), static _ => 0);
            }
        }

        // Land, and not on the shore: the crest's own foot is some way off.
        // And not near one that is there: two that cross look like a mistake. Those before never move for one that comes later.
        bool IsQuiet(double3 place)
        {
            var height = land(place);
            if (!(height > 60 && height < (1.2 * usual) + 150 && belts(place) < YoungBelt))
            {
                return false;
            }

            foreach (var range in _all)
            {
                foreach (var point in range.Points)
                {
                    if (Square(place - point) < Apart * Apart)
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }

    /// <summary>Raises the ground by them.</summary>
    /// <returns>Layer <see cref="Core"/>.</returns>
    public byte[] Raise(BodyGrid grid, float[] height, float[] uplift, GenContext context)
    {
        var parts = Math.Max(1, 256 / grid.Size);
        var reach = 2.0 / grid.Size;
        var core = new byte[grid.Count];
        context.For(grid.Count, 512, (from, to) =>
        {
            for (var cell = from; cell < to; cell++)
            {
                var place = grid.Direction(cell);
                var (rise, hard) = (0.0, 0.0);
                foreach (var range in _all)
                {
                    var far = range.Around + reach;
                    if (Square(place - range.Middle) < far * far)
                    {
                        var own = parts == 1 ? RiseAt(range, place) : MeanOver(range, grid, cell, parts);
                        (rise, hard) = (Math.Max(rise, own), Math.Max(hard, Math.Min(1, 1.6 * own / range.Push)));
                    }
                }

                height[cell] += (float)rise;
                uplift[cell] += (float)rise;
                core[cell] = (byte)Math.Round(Hardest * hard);
            }
        });
        return core;
    }

    // From the middle both ways, as far as the ground allows, bent like a bow.
    private static List<double3> Way(double3 middle, double heading, double bow, double length, Func<double3, bool> isGround)
    {
        var steps = Math.Min(MostPoints / 2, (int)Math.Ceiling(length / (2 * Step)));
        var points = new List<double3>();
        for (var side = -1; side <= 1; side += 2)
        {
            var (place, axis) = (middle, AxisTowards(middle, heading) * side);
            for (var k = 1; k <= steps; k++)
            {
                // The bow turns the way a little with each step, to the same side of the range on both arms.
                axis = Unit(Turned(place, side * bow * Step / (0.5 * MostLength), axis));
                place = Unit(Turned(axis, Step, place));
                if (!isGround(place))
                {
                    break;
                }

                points.Add(place);
            }

            if (side < 0)
            {
                points.Reverse();
                points.Add(middle);
            }
        }

        return points;
    }

    private void Add(List<double3> points, double push, double half, Func<double3, double> land)
    {
        if (points.Count < 2)
        {
            return;
        }

        var (middle, around) = (points[points.Count / 2], 0.0);
        foreach (var point in points)
        {
            around = Math.Max(around, Math.Sqrt(Square(point - middle)));
        }

        var (lift, mean) = (new double[points.Count], 0.0);
        for (var k = 0; k < lift.Length; k++)
        {
            lift[k] = land(points[k]);
            mean += lift[k] / lift.Length;
        }

        for (var k = 0; k < lift.Length; k++)
        {
            lift[k] = Math.Clamp(Even * (mean - lift[k]), LeastLift * push, MostLift * push);
        }

        _all.Add(new Range([.. points], lift, push, half, middle, around + (1.4 * half)));
    }

    private double MeanOver(in Range range, BodyGrid grid, int cell, int parts)
    {
        var (face, x, y) = grid.Place(cell);
        var step = 1.0 / (grid.Size * parts);
        var sum = 0.0;
        for (var k = 0; k < parts * parts; k++)
        {
            sum += RiseAt(range, Universe.Surfaces.CubeSphere.Direction(face, ((x * parts) + (k % parts) + 0.5) * step, ((y * parts) + (k / parts) + 0.5) * step));
        }

        return sum / (parts * parts);
    }

    // How far the crust is pushed up at a place.
    private double RiseAt(in Range range, double3 place)
    {
        var points = range.Points;
        var (nearest, along, side) = (double.MaxValue, 0.0, 0.0);
        for (var k = 0; k + 1 < points.Length; k++)
        {
            var (way, from) = (points[k + 1] - points[k], place - points[k]);
            var t = Math.Clamp(double3.Dot(from, way) / Square(way), 0, 1);
            var square = Square(from - (way * t));
            if (square < nearest)
            {
                (nearest, along, side) = (square, k + t, double3.Dot(double3.Cross(way, from), place));
            }
        }

        // Neither foot runs straight.
        var away = Math.Sqrt(nearest) / (range.Half * (1 + Math.Clamp(0.9 * _bend.Sample(place), -0.35, 0.35)));
        if (away >= 1)
        {
            return 0;
        }

        // It ends in low hills, swells and thins along its way, and lies in long folds.
        var end = Math.Clamp(Math.Min(along, points.Length - 1 - along) * Step / (220 * Km), 0, 1);
        var crest = (end * (2 - end) * 0.85) + 0.15;
        crest *= Math.Clamp(0.92 + (0.9 * _swell.Sample(place)), 0.6, 1.2);
        var across = (side < 0 ? -1 : 1) * Math.Sqrt(nearest);
        var folds = 1 - (0.3 * (0.5 - (0.5 * DetMath.Cos(2 * Math.PI * ((across / Fold) + (0.8 * _bend.Sample(place)))))));
        var shape = (1 - (away * away)) * (1 - (away * away));
        var before = Math.Min((int)along, points.Length - 2);
        var push = range.Push + range.Lift[before] + ((along - before) * (range.Lift[before + 1] - range.Lift[before]));
        return push * crest * folds * shape;
    }

    /// <param name="Points">Along the crest, <see cref="Step"/> apart.</param>
    /// <param name="Lift">Metres more or less than its push at each of them.</param>
    /// <param name="Push">Metres along the crest at most, but where it swells.</param>
    /// <param name="Half">From the crest to the foot, as a chord.</param>
    /// <param name="Middle">Of its way.</param>
    /// <param name="Around">From there to the farthest ground it raises.</param>
    private readonly record struct Range(double3[] Points, double[] Lift, double Push, double Half, double3 Middle, double Around);
}
