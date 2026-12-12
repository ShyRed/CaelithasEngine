using CaelithasEngine.Core.Analysis;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Universe.Rails;

/// <summary>Solves Kepler's equation for the eccentric anomaly of a bound orbit or the hyperbolic anomaly of an open one.</summary>
/// <remarks>
/// <para>
/// Danby's quartic iteration (Danby 1987, <i>Celest. Mech.</i> 40, 303), from his start <c>E0 = M + 0.85 e·sign(sin M)</c>.
/// It stops once a step is under 1e-12 rad, which leaves a residual of a few ulp, and gives up after 12 steps for a
/// bisection that cannot fail. A step that leaves the bracket the root is known to lie in halves the bracket instead.
/// Up to e = 0.999 it takes 2 to 4 steps on average and at most 9 (<c>docs/research/rails.md</c>). Hyperbolic orbits start from
/// <c>asinh(M / e)</c>. Every transcendental is <see cref="DetMath"/>, so every machine gets the same bits.
/// </para>
/// <para>
/// Eccentricities between 0.999 and 1.001 are refused: there <c>dE/dM</c> reaches 1,000 and more, so no double holds
/// the answer. Cost: about 70 ns a solve (Bench <c>Universe.Kepler</c>). Research: <c>docs/research/rails.md</c>.
/// </para>
/// </remarks>
[Deterministic]
public static class KeplerSolver
{
    /// <summary>The largest eccentricity of a bound orbit the solver accepts.</summary>
    public const double MaxBoundEccentricity = 0.999;

    /// <summary>The smallest eccentricity of an open orbit the solver accepts.</summary>
    public const double MinOpenEccentricity = 1.001;

    private const double Tau = 2 * Math.PI;
    private const double LastStep = 1e-12; // a step this small is the last: the next would be below the rounding
    private const int MaxSteps = 12;
    private const double Ln2 = 0.693_147_180_559_945_309_4;

    /// <summary>
    /// The eccentric anomaly <c>E</c> with <c>M = E − e·sin E</c> when <paramref name="eccentricity"/> is at most 0.999,
    /// or the hyperbolic anomaly <c>H</c> with <c>M = e·sinh H − H</c> when it is at least 1.001.
    /// </summary>
    /// <remarks>A bound orbit's <c>E</c> is in the same turn as <paramref name="meanAnomaly"/>: within <c>e</c> of it.</remarks>
    /// <param name="meanAnomaly">The mean anomaly in radians; any finite value.</param>
    /// <param name="eccentricity">From 0 to 0.999, or from 1.001 up.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The eccentricity is negative, near-parabolic or not finite, or the mean anomaly is not finite, or so large for an
    /// open orbit that <c>sinh H</c> would overflow.
    /// </exception>
    public static double Solve(double meanAnomaly, double eccentricity)
    {
        if (!(eccentricity >= 0) || double.IsPositiveInfinity(eccentricity) || (eccentricity > MaxBoundEccentricity && eccentricity < MinOpenEccentricity))
        {
            throw new ArgumentOutOfRangeException(nameof(eccentricity), eccentricity, "Eccentricity must be from 0 to 0.999, or from 1.001 up.");
        }

        if (!double.IsFinite(meanAnomaly))
        {
            throw new ArgumentOutOfRangeException(nameof(meanAnomaly), meanAnomaly, "The mean anomaly must be finite.");
        }

        return eccentricity < 1 ? Bound(meanAnomaly, eccentricity) : Open(meanAnomaly, eccentricity);
    }

    private static double Bound(double meanAnomaly, double e)
    {
        // Solve on [0, π] and mirror. There E − M = e·sin E is from 0 to min(e, e·E), so E is in [M, min(M + e, M / (1 − e), π)].
        // Danby's start is clamped into that bracket, which near periapsis puts it close to M / (1 − e).
        var turns = Math.Round(meanAnomaly / Tau);
        var reduced = meanAnomaly - (turns * Tau);
        var m = Math.Abs(reduced);
        if (e == 0 || m == 0)
        {
            return meanAnomaly;
        }

        var low = m;
        var high = Math.Min(Math.Min(m + e, m / (1 - e)), Math.PI);
        var anomaly = Math.Min(m + (0.85 * e), high);
        var solved = false;
        for (var step = 0; step < MaxSteps && !solved; step++)
        {
            var sin = DetMath.Sin(anomaly);
            var cos = DetMath.Cos(anomaly);
            var f = anomaly - (e * sin) - m;
            if (f < 0)
            {
                low = anomaly;
            }
            else
            {
                high = anomaly;
            }

            var delta = Danby(f, 1 - (e * cos), e * sin, e * cos);
            var next = anomaly + delta;
            solved = Math.Abs(delta) < LastStep;
            if (!solved && !(next > low && next < high))
            {
                next = 0.5 * (low + high); // a step out of the bracket halves it instead
            }

            anomaly = next;
        }

        if (!solved)
        {
            anomaly = BisectBound(m, e, low, high);
        }

        return (reduced < 0 ? -anomaly : anomaly) + (turns * Tau);
    }

    private static double Open(double meanAnomaly, double e)
    {
        // Solve for |M| and mirror. e·sinh H − H ≥ (e − 1)·sinh H, so H ≤ asinh(|M| / (e − 1)).
        var m = Math.Abs(meanAnomaly);
        if (m == 0)
        {
            return meanAnomaly;
        }

        // f stays below e·|M| / (e − 1) on the bracket, so that must be finite for every step and the bisection.
        if (!double.IsFinite(m / (e - 1) * e))
        {
            throw new ArgumentOutOfRangeException(nameof(meanAnomaly), meanAnomaly, "The mean anomaly is too large for this eccentricity: sinh H would overflow.");
        }

        var low = 0.0;
        var high = Asinh(m / (e - 1));
        var anomaly = Math.Min(Asinh(m / e), high);
        var solved = false;
        for (var step = 0; step < MaxSteps && !solved; step++)
        {
            var sinh = DetMath.Sinh(anomaly);
            var cosh = DetMath.Cosh(anomaly);
            var f = (e * sinh) - anomaly - m;
            if (f < 0)
            {
                low = anomaly;
            }
            else
            {
                high = anomaly;
            }

            var delta = Danby(f, (e * cosh) - 1, e * sinh, e * cosh);
            var next = anomaly + delta;
            solved = Math.Abs(delta) < LastStep * Math.Max(1, anomaly);
            if (!solved && !(next > low && next < high))
            {
                next = 0.5 * (low + high); // a step out of the bracket halves it instead
            }

            anomaly = next;
        }

        if (!solved)
        {
            anomaly = BisectOpen(m, e, low, high);
        }

        return meanAnomaly < 0 ? -anomaly : anomaly;
    }

    // Danby's quartic step from f and its first three derivatives: Newton, then Halley, then the cubic correction.
    private static double Danby(double f, double f1, double f2, double f3)
    {
        var d1 = -f / f1;
        var d2 = -f / (f1 + (0.5 * d1 * f2));
        return -f / (f1 + (0.5 * d2 * f2) + (d2 * d2 * f3 / 6));
    }

    private static double BisectBound(double m, double e, double low, double high)
    {
        while (true)
        {
            var middle = 0.5 * (low + high);
            if (middle <= low || middle >= high)
            {
                return middle;
            }

            if (middle - (e * DetMath.Sin(middle)) - m < 0)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }
    }

    private static double BisectOpen(double m, double e, double low, double high)
    {
        while (true)
        {
            var middle = 0.5 * (low + high);
            if (middle <= low || middle >= high)
            {
                return middle;
            }

            if ((e * DetMath.Sinh(middle)) - middle - m < 0)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }
    }

    // asinh for x ≥ 0 from the exact log; past 1e8 the 1 under the root is below an ulp of x², and ln 2x = ln x + ln 2
    // does not overflow.
    private static double Asinh(double x) => x > 1e8 ? DetMath.Log(x) + Ln2 : DetMath.Log(x + Math.Sqrt((x * x) + 1));
}
