using System.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Animation;

/// <summary>Bends a limb of three bones, such as a deer's hind leg from hip over knee and hock to the fetlock, so that its end reaches a point.</summary>
/// <remarks>
/// Three bones reach a point in many ways. This takes the one an animal's leg has: its two joints bend against each other, and they
/// fold and stretch together from where they are at rest, much as tendons couple knee and hock of a horse: by the same angle, or the second by a share of the first's. With a share it folds no further than where that would make it longer again,
/// and a share that would do so from rest on is held just short of that.
/// As a target moves off the limb opens without a jump.
/// </remarks>
/// <example>
/// <code>
/// var (knee, hock, fetlock) = ThreeBoneIk.Solve(hip, target, pole: Vector3.UnitZ, 0.28f, 0.33f, 0.27f, firstBend: 1.4f, secondBend: 0.9f);
/// </code>
/// </example>
public static class ThreeBoneIk
{
    // How far a joint folds at most, in radians: beyond, the bones would lie in each other.
    private const double MostBend = 2.7;

    // How fast a limb gets shorter at least as it begins to fold unevenly from rest, as a part of how fast it would with both joints alike.
    private const double Shortens = 0.02;

    /// <summary>Where the two middle joints and the end go.</summary>
    /// <remarks>All bones keep their lengths. A target out of reach is pointed at with the limb stretched straight, and one too close
    /// with it as short as it folds.</remarks>
    /// <param name="root">The first joint, such as the hip.</param>
    /// <param name="target">Where the end should be.</param>
    /// <param name="pole">The direction the first middle joint bends towards; the second one bends the other way. Any length but zero.</param>
    /// <param name="upper">The first bone's length, above 0.</param>
    /// <param name="middle">The second bone's length, above 0.</param>
    /// <param name="lower">The third bone's length, above 0.</param>
    /// <param name="firstBend">How far the first middle joint is from straight at rest, 0 to 2.7 radians.</param>
    /// <param name="secondBend">How far the second one is, 0 to 2.7 radians.</param>
    /// <param name="share">How far the second one folds for each radian the first does, above 0: 1, the default, for both alike.</param>
    /// <returns>The two middle joints and the end.</returns>
    [HotPath]
    public static (Vector3 First, Vector3 Second, Vector3 End) Solve(
        Vector3 root, Vector3 target, Vector3 pole, float upper, float middle, float lower, float firstBend, float secondBend, float share = 1)
    {
        var (along, bend, distance) = TwoBoneIk.Towards(root, target, pole);
        var (first, second) = Bends(distance, upper, middle, lower, Math.Clamp(firstBend, 0, MostBend), Math.Clamp(secondBend, 0, MostBend), share);

        // The limb laid out with its first bone along x and its first joint turning it towards y, then turned until its end is on
        // the line to the target.
        var (sin1, cos1) = Math.SinCos(first);
        var (sin2, cos2) = Math.SinCos(first - second);
        var (x, y) = (upper + (middle * cos1) + (lower * cos2), (middle * sin1) + (lower * sin2));
        var turn = Math.Atan2(y, x);
        var knee = root + At(turn, upper);
        return (knee, knee + At(turn - first, middle), root + (along * (float)Math.Sqrt((x * x) + (y * y))));

        Vector3 At(double angle, double length)
        {
            var (sin, cos) = Math.SinCos(angle);
            return (along * (float)(cos * length)) + (bend * (float)(sin * length));
        }
    }

    // How far both joints bend for the end to be this far from the root. They change by s and by share · s from rest, until one is
    // straight. For equal ones the square of the distance is a sum of cosines that share s, so s has a closed form.
    private static (double First, double Second) Bends(double distance, double a, double b, double c, double first, double second, double share)
    {
        if (share != 1)
        {
            return Uneven(distance, a, b, c, first, second, share);
        }

        var least = Math.Min(first, second);
        if (Squared(first - least, second - least) < distance * distance)
        {
            // Longer than with one joint straight: that one stays so, and the other opens.
            var (whole, rest) = first <= second ? (a + b, c) : (a, b + c);
            var open = Math.Acos(Math.Clamp(((distance * distance) - (whole * whole) - (rest * rest)) / (2 * whole * rest), -1, 1));
            return first <= second ? (0, Math.Min(open, second - least)) : (Math.Min(open, first - least), 0);
        }

        var ab = 2 * a * b;
        var bc = 2 * b * c;
        var (even, odd) = ((ab * Math.Cos(first)) + (bc * Math.Cos(second)), (ab * Math.Sin(first)) + (bc * Math.Sin(second)));
        var want = (distance * distance) - (a * a) - (b * b) - (c * c) - (2 * a * c * Math.Cos(first - second));
        var s = Math.Acos(Math.Clamp(want / Math.Sqrt((even * even) + (odd * odd)), -1, 1)) - Math.Atan2(odd, even);
        s = Math.Clamp(s, -least, MostBend - Math.Max(first, second));
        return (first + s, second + s);

        double Squared(double one, double two) =>
            (a * a) + (b * b) + (c * c) + (2 * a * b * Math.Cos(one)) + (2 * b * c * Math.Cos(two)) + (2 * a * c * Math.Cos(one - two));
    }

    // The same with a second joint that folds by a share of the first's angle. Folded unevenly a limb can get longer again: from where it does so the joints fold no further, and when it opens they go on to
    // straight by the same part of what is left of each, which makes any limb longer. So it only ever gets longer from folded to straight, and no target makes it jump.
    private static (double First, double Second) Uneven(double distance, double a, double b, double c, double first, double second, double share)
    {
        // How fast it gets shorter from rest: by one + share · other. With a share too far from 1 it would get longer, so that share is held.
        var both = a * c * Math.Sin(first - second);
        var (one, other) = ((a * b * Math.Sin(first)) + both, (b * c * Math.Sin(second)) - both);
        if (one + (share * other) < Shortens * (one + other))
        {
            share = ((Shortens * (one + other)) - one) / other;
        }

        var want = ((distance * distance) - (a * a) - (b * b) - (c * c)) / 2;
        if (At(first, 1, second, share, 0).Value >= want)
        {
            var most = Math.Min(MostBend - first, (MostBend - second) / share);
            var fold = Find(first, 1, second, share, 0, At(first, 1, second, share, most).Slope > 0 ? Turn(0, most, isLonger: false) : most, 0);
            return (first + fold, second + (share * fold));
        }

        var least = Math.Min(first, second / share);
        var stop = At(first, 1, second, share, -least).Slope > 0 ? Turn(-least, 0, isLonger: true) : -least;
        if (At(first, 1, second, share, stop).Value >= want)
        {
            var open = Find(first, 1, second, share, stop, 0, 0);
            return (first + open, second + (share * open));
        }

        if (stop == -least)
        {
            // Longer than with one joint straight: that one stays so, and the other opens.
            var isFirst = first <= second / share;
            var (whole, end) = isFirst ? (a + b, c) : (a, b + c);
            var bend = Math.Acos(Math.Clamp(((distance * distance) - (whole * whole) - (end * end)) / (2 * whole * end), -1, 1));
            return isFirst ? (0, Math.Min(bend, second - (share * least))) : (Math.Min(bend, first - least), 0);
        }

        var (left, right) = (first + stop, second + (share * stop));
        var part = Find(0, left, 0, right, 0, 1, 1);
        return (left * part, right * part);

        // Where the end is as far away as wanted, or nearest to that, with bends of from + by · s and two + byTwo · s: between low and high, where the limb gets shorter all the way. By steps of Newton's that never
        // leave what is known to hold it; some five are enough.
        double Find(double from, double by, double two, double byTwo, double low, double high, double s)
        {
            for (var step = 0; step < 40 && high - low > 1e-9; step++)
            {
                var (value, slope) = At(from, by, two, byTwo, s);
                (low, high) = value > want ? (s, high) : (low, s);
                var next = s - ((value - want) / slope);
                next = next > low && next < high ? next : (low + high) / 2;
                if (Math.Abs(next - s) < 1e-9)
                {
                    break;
                }

                s = next;
            }

            return s;
        }

        // Where between the two, both joints folding together, the limb turns from getting longer to getting shorter or the other way. It does so once at most on each side of rest. isLonger: whether it gets longer at low.
        double Turn(double low, double high, bool isLonger)
        {
            for (var step = 0; step < 40; step++)
            {
                var middle = (low + high) / 2;
                (low, high) = At(first, 1, second, share, middle).Slope > 0 == isLonger ? (middle, high) : (low, middle);
            }

            return (low + high) / 2;
        }

        // Half the square of the distance, without what doesn't change, and how it goes on with s.
        (double Value, double Slope) At(double from, double by, double two, double byTwo, double s)
        {
            var (sin1, cos1) = Math.SinCos(from + (by * s));
            var (sin2, cos2) = Math.SinCos(two + (byTwo * s));
            var (sin3, cos3) = Math.SinCos(from - two + ((by - byTwo) * s));
            return ((a * b * cos1) + (b * c * cos2) + (a * c * cos3), -((by * a * b * sin1) + (byTwo * b * c * sin2) + ((by - byTwo) * a * c * sin3)));
        }
    }
}
