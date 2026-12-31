using System.Numerics;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Animation;

/// <summary>Bends a limb of three bones, such as a deer's hind leg from hip over knee and hock to the fetlock, so that its end reaches a point.</summary>
/// <remarks>
/// Three bones reach a point in many ways. This takes the one an animal's leg has: its two joints bend against each other, and they
/// fold and stretch together from where they are at rest, much as tendons couple knee and hock of a horse: by the same angle, or the second by a share of the first's.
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

    /// <summary>Where the two middle joints and the end go.</summary>
    /// <remarks>All bones keep their lengths. A target out of reach is pointed at with the limb stretched straight, and one too close
    /// with it folded.</remarks>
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

    // The same with a second joint that folds by a share of the first's angle: s is looked for between the limb as straight as both joints
    // together make it and as folded, by steps of Newton's that never leave what is known to hold it. Some five are enough.
    private static (double First, double Second) Uneven(double distance, double a, double b, double c, double first, double second, double share)
    {
        var least = Math.Min(first, second / share);
        var most = Math.Min(MostBend - first, (MostBend - second) / share);
        var want = ((distance * distance) - (a * a) - (b * b) - (c * c)) / 2;
        if (At(-least).Value < want)
        {
            // Longer than with one joint straight: that one stays so, and the other opens.
            var isFirst = first <= second / share;
            var (whole, rest) = isFirst ? (a + b, c) : (a, b + c);
            var open = Math.Acos(Math.Clamp(((distance * distance) - (whole * whole) - (rest * rest)) / (2 * whole * rest), -1, 1));
            return isFirst ? (0, Math.Min(open, second - (share * least))) : (Math.Min(open, first - least), 0);
        }

        var (low, high, s) = (-least, most, 0.0);
        for (var step = 0; step < 40 && high - low > 1e-9; step++)
        {
            var (value, slope) = At(s);
            (low, high) = value > want ? (s, high) : (low, s);
            var next = s - ((value - want) / slope);
            next = next > low && next < high ? next : (low + high) / 2;
            if (Math.Abs(next - s) < 1e-9)
            {
                break;
            }

            s = next;
        }

        return (first + s, second + (share * s));

        // Half the square of the distance, without what doesn't change, and how it goes on with s.
        (double Value, double Slope) At(double s)
        {
            var (sin1, cos1) = Math.SinCos(first + s);
            var (sin2, cos2) = Math.SinCos(second + (share * s));
            var (sin3, cos3) = Math.SinCos(first - second + ((1 - share) * s));
            return ((a * b * cos1) + (b * c * cos2) + (a * c * cos3), -((a * b * sin1) + (share * b * c * sin2) + ((1 - share) * a * c * sin3)));
        }
    }
}
