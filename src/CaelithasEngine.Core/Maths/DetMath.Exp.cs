namespace CaelithasEngine.Core.Maths;

// Exponentials: fdlibm's e_exp.c, s_expm1.c, e_sinh.c and e_cosh.c. Expressions keep fdlibm's shape and order.
public static partial class DetMath
{
    private const double Huge = 1.0e300;
    private const double Tiny = 1.0e-300;

    private static readonly double ExpOverflow = Bits(0x40862E42FEFA39EF); // 709.78...
    private static readonly double ExpUnderflow = Bits(0xC0874910D52D3051); // -745.13...
    private static readonly double Ln2Hi = Bits(0x3FE62E42FEE00000);
    private static readonly double Ln2Lo = Bits(0x3DEA39EF35793C76);
    private static readonly double InvLn2 = Bits(0x3FF71547652B82FE);
    private static readonly double Twom1000 = Bits(0x0170000000000000); // 2^-1000

    private static readonly double P1 = Bits(0x3FC555555555553E);
    private static readonly double P2 = Bits(0xBF66C16C16BEBD93);
    private static readonly double P3 = Bits(0x3F11566AAF25DE2C);
    private static readonly double P4 = Bits(0xBEBBBD41C5D26BF1);
    private static readonly double P5 = Bits(0x3E66376972BEA4D0);

    private static readonly double Q1 = Bits(0xBFA11111111110F4);
    private static readonly double Q2 = Bits(0x3F5A01A019FE5585);
    private static readonly double Q3 = Bits(0xBF14CE199EAADBB7);
    private static readonly double Q4 = Bits(0x3ED0CFCA86E65239);
    private static readonly double Q5 = Bits(0xBE8AFDB76E09C32D);

    /// <summary>e raised to <paramref name="x"/>.</summary>
    public static double Exp(double x)
    {
        var hx = High(x);
        var negative = hx < 0;
        hx &= 0x7fffffff;

        if (hx >= 0x40862E42)
        {
            // |x| >= 709.78: non-finite, overflow or underflow.
            if (hx >= 0x7ff00000)
            {
                if (((hx & 0xfffff) | (int)Low(x)) != 0)
                {
                    return double.NaN;
                }

                return negative ? 0.0 : x; // exp(+-inf) = inf, 0
            }

            if (x > ExpOverflow)
            {
                return double.PositiveInfinity;
            }

            if (x < ExpUnderflow)
            {
                return 0.0;
            }
        }

        double hi = 0.0;
        double lo = 0.0;
        int k;
        if (hx > 0x3fd62e42)
        {
            // |x| > ln2/2: x = k*ln2 + r.
            if (hx < 0x3FF0A2B2)
            {
                // |x| < 1.5 ln2: k is +-1.
                hi = negative ? x + Ln2Hi : x - Ln2Hi;
                lo = negative ? -Ln2Lo : Ln2Lo;
                k = negative ? -1 : 1;
            }
            else
            {
                k = (int)((InvLn2 * x) + (negative ? -0.5 : 0.5));
                var t = (double)k;
                hi = x - (t * Ln2Hi); // exact
                lo = t * Ln2Lo;
            }

            x = hi - lo;
        }
        else if (hx < 0x3e300000)
        {
            return 1.0 + x; // |x| < 2^-28
        }
        else
        {
            k = 0;
        }

        var tt = x * x;
        var c = x - (tt * (P1 + (tt * (P2 + (tt * (P3 + (tt * (P4 + (tt * P5)))))))));
        if (k == 0)
        {
            return 1.0 - (((x * c) / (c - 2.0)) - x);
        }

        var y = 1.0 - ((lo - ((x * c) / (2.0 - c))) - hi);
        if (k >= -1021)
        {
            return WithHigh(y, High(y) + (k << 20));
        }

        return WithHigh(y, High(y) + ((k + 1000) << 20)) * Twom1000;
    }

    /// <summary>The hyperbolic sine of <paramref name="x"/>.</summary>
    public static double Sinh(double x)
    {
        const double Shuge = 1.0e307;
        var jx = High(x);
        var ix = jx & 0x7fffffff;
        if (ix >= 0x7ff00000)
        {
            return double.IsNaN(x) ? double.NaN : x; // +-inf
        }

        var h = jx < 0 ? -0.5 : 0.5;
        if (ix < 0x40360000)
        {
            // |x| < 22: sign(x) * 0.5 * (E + E/(E+1)), where E = expm1(|x|).
            if (ix < 0x3e300000)
            {
                return x; // |x| < 2^-28
            }

            var t = Expm1(Math.Abs(x));
            if (ix < 0x3ff00000)
            {
                return h * ((2.0 * t) - (t * t / (t + 1.0)));
            }

            return h * (t + (t / (t + 1.0)));
        }

        if (ix < 0x40862E42)
        {
            return h * Exp(Math.Abs(x)); // |x| in [22, log(maxdouble)]
        }

        if (ix < 0x408633CE || (ix == 0x408633ce && Low(x) <= 0x8fb9f87d))
        {
            // |x| up to the overflow threshold: exp(|x|/2)^2 / 2 without overflowing early.
            var w = Exp(0.5 * Math.Abs(x));
            var t = h * w;
            return t * w;
        }

        return x * Shuge; // overflow
    }

    /// <summary>The hyperbolic cosine of <paramref name="x"/>.</summary>
    public static double Cosh(double x)
    {
        var ix = High(x) & 0x7fffffff;
        if (ix >= 0x7ff00000)
        {
            return double.IsNaN(x) ? double.NaN : double.PositiveInfinity;
        }

        if (ix < 0x3fd62e43)
        {
            // |x| < ln2/2: 1 + expm1(|x|)^2 / (2 exp(|x|)).
            var t = Expm1(Math.Abs(x));
            var w = 1.0 + t;
            if (ix < 0x3c800000)
            {
                return w; // cosh(tiny) = 1
            }

            return 1.0 + (t * t / (w + w));
        }

        if (ix < 0x40360000)
        {
            var t = Exp(Math.Abs(x)); // |x| < 22: (exp(|x|) + 1/exp(|x|)) / 2
            return (0.5 * t) + (0.5 / t);
        }

        if (ix < 0x40862E42)
        {
            return 0.5 * Exp(Math.Abs(x)); // |x| in [22, log(maxdouble)]
        }

        if (ix < 0x408633CE || (ix == 0x408633ce && Low(x) <= 0x8fb9f87d))
        {
            var w = Exp(0.5 * Math.Abs(x));
            var t = 0.5 * w;
            return t * w;
        }

        return double.PositiveInfinity; // overflow
    }

    // e^x - 1, accurate near zero. Only for finite x, as Sinh and Cosh call it.
    private static double Expm1(double x)
    {
        var hx = High(x);
        var negative = hx < 0;
        hx &= 0x7fffffff;

        if (hx >= 0x4043687A)
        {
            // |x| >= 56 ln2
            if (hx >= 0x40862E42 && x > ExpOverflow)
            {
                return double.PositiveInfinity;
            }

            if (negative)
            {
                return Tiny - 1.0; // x < -56 ln2: -1
            }
        }

        double c = 0.0;
        int k;
        if (hx > 0x3fd62e42)
        {
            // |x| > ln2/2
            double hi;
            double lo;
            if (hx < 0x3FF0A2B2)
            {
                if (!negative)
                {
                    hi = x - Ln2Hi;
                    lo = Ln2Lo;
                    k = 1;
                }
                else
                {
                    hi = x + Ln2Hi;
                    lo = -Ln2Lo;
                    k = -1;
                }
            }
            else
            {
                k = (int)((InvLn2 * x) + (negative ? -0.5 : 0.5));
                var t = (double)k;
                hi = x - (t * Ln2Hi); // exact
                lo = t * Ln2Lo;
            }

            x = hi - lo;
            c = (hi - x) - lo;
        }
        else if (hx < 0x3c900000)
        {
            return x; // |x| < 2^-54
        }
        else
        {
            k = 0;
        }

        var hfx = 0.5 * x;
        var hxs = x * hfx;
        var r1 = 1.0 + (hxs * (Q1 + (hxs * (Q2 + (hxs * (Q3 + (hxs * (Q4 + (hxs * Q5)))))))));
        var tt = 3.0 - (r1 * hfx);
        var e = hxs * ((r1 - tt) / (6.0 - (x * tt)));
        if (k == 0)
        {
            return x - ((x * e) - hxs); // c is 0
        }

        e = (x * (e - c)) - c;
        e -= hxs;
        if (k == -1)
        {
            return (0.5 * (x - e)) - 0.5;
        }

        if (k == 1)
        {
            return x < -0.25 ? -2.0 * (e - (x + 0.5)) : 1.0 + (2.0 * (x - e));
        }

        double y;
        if (k <= -2 || k > 56)
        {
            y = 1.0 - (e - x); // exp(x) - 1 is good enough
            y = WithHigh(y, High(y) + (k << 20));
            return y - 1.0;
        }

        if (k < 20)
        {
            var t = FromWords(0x3ff00000 - (0x200000 >> k), 0); // 1 - 2^-k
            y = t - (e - x);
            return WithHigh(y, High(y) + (k << 20));
        }

        var u = FromWords((0x3ff - k) << 20, 0); // 2^-k
        y = x - (e + u);
        y += 1.0;
        return WithHigh(y, High(y) + (k << 20));
    }
}
