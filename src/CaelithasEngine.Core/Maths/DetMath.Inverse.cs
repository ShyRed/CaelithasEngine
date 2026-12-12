namespace CaelithasEngine.Core.Maths;

// Inverse trigonometry: fdlibm's e_asin.c, s_atan.c and e_atan2.c. Expressions keep fdlibm's shape and order.
public static partial class DetMath
{
    private static readonly double Pio2Hi = Bits(0x3FF921FB54442D18);
    private static readonly double Pio2Lo = Bits(0x3C91A62633145C07);
    private static readonly double Pio4Hi = Bits(0x3FE921FB54442D18);
    private static readonly double PiHi = Bits(0x400921FB54442D18);
    private static readonly double PiLo = Bits(0x3CA1A62633145C07);

    private static readonly double PS0 = Bits(0x3FC5555555555555);
    private static readonly double PS1 = Bits(0xBFD4D61203EB6F7D);
    private static readonly double PS2 = Bits(0x3FC9C1550E884455);
    private static readonly double PS3 = Bits(0xBFA48228B5688F3B);
    private static readonly double PS4 = Bits(0x3F49EFE07501B288);
    private static readonly double PS5 = Bits(0x3F023DE10DFDF709);
    private static readonly double QS1 = Bits(0xC0033A271C8A2D4B);
    private static readonly double QS2 = Bits(0x40002AE59C598AC8);
    private static readonly double QS3 = Bits(0xBFE6066C1B8D0159);
    private static readonly double QS4 = Bits(0x3FB3B8C5B12E9282);

    private static readonly double AT0 = Bits(0x3FD555555555550D);
    private static readonly double AT1 = Bits(0xBFC999999998EBC4);
    private static readonly double AT2 = Bits(0x3FC24924920083FF);
    private static readonly double AT3 = Bits(0xBFBC71C6FE231671);
    private static readonly double AT4 = Bits(0x3FB745CDC54C206E);
    private static readonly double AT5 = Bits(0xBFB3B0F2AF749A6D);
    private static readonly double AT6 = Bits(0x3FB10D66A0D03D51);
    private static readonly double AT7 = Bits(0xBFADDE2D52DEFD9A);
    private static readonly double AT8 = Bits(0x3FA97B4B24760DEB);
    private static readonly double AT9 = Bits(0xBFA2B4442C6A6C2F);
    private static readonly double AT10 = Bits(0x3F90AD3AE322DA11);

    // atan(0.5), atan(1), atan(1.5) and atan(inf), each as a high and a low part.
    private static ReadOnlySpan<ulong> AtanHi => [0x3FDDAC670561BB4F, 0x3FE921FB54442D18, 0x3FEF730BD281F69B, 0x3FF921FB54442D18];

    private static ReadOnlySpan<ulong> AtanLo => [0x3C7A2B7F222F65E2, 0x3C81A62633145C07, 0x3C7007887AF0CBBD, 0x3C91A62633145C07];

    /// <summary>The angle in [-pi/2, pi/2] whose sine is <paramref name="x"/>.</summary>
    /// <remarks>Outside [-1, 1] the result is <see cref="double.NaN"/>.</remarks>
    public static double Asin(double x)
    {
        var hx = High(x);
        var ix = hx & 0x7fffffff;
        double t;
        double w;
        double p;
        double q;
        if (ix >= 0x3ff00000)
        {
            // |x| >= 1
            if (((ix - 0x3ff00000) | (int)Low(x)) == 0)
            {
                return (x * Pio2Hi) + (x * Pio2Lo); // asin(+-1) = +-pi/2
            }

            return double.NaN; // |x| > 1
        }

        if (ix < 0x3fe00000)
        {
            // |x| < 0.5
            if (ix < 0x3e400000)
            {
                return x; // |x| < 2^-27
            }

            t = x * x;
            p = t * (PS0 + (t * (PS1 + (t * (PS2 + (t * (PS3 + (t * (PS4 + (t * PS5))))))))));
            q = 1.0 + (t * (QS1 + (t * (QS2 + (t * (QS3 + (t * QS4)))))));
            w = p / q;
            return x + (x * w);
        }

        // 1 > |x| >= 0.5
        w = 1.0 - Math.Abs(x);
        t = w * 0.5;
        p = t * (PS0 + (t * (PS1 + (t * (PS2 + (t * (PS3 + (t * (PS4 + (t * PS5))))))))));
        q = 1.0 + (t * (QS1 + (t * (QS2 + (t * (QS3 + (t * QS4)))))));
        var s = Math.Sqrt(t);
        if (ix >= 0x3FEF3333)
        {
            // |x| > 0.975
            w = p / q;
            t = Pio2Hi - ((2.0 * (s + (s * w))) - Pio2Lo);
        }
        else
        {
            w = WithLowZero(s);
            var c = (t - (w * w)) / (s + w);
            var r = p / q;
            p = (2.0 * s * r) - (Pio2Lo - (2.0 * c));
            q = Pio4Hi - (2.0 * w);
            t = Pio4Hi - (p - q);
        }

        return hx > 0 ? t : -t;
    }

    /// <summary>The angle in [-pi/2, pi/2] whose tangent is <paramref name="x"/>.</summary>
    public static double Atan(double x)
    {
        var hx = High(x);
        var ix = hx & 0x7fffffff;
        int id;
        if (ix >= 0x44100000)
        {
            // |x| >= 2^66
            if (ix > 0x7ff00000 || (ix == 0x7ff00000 && Low(x) != 0))
            {
                return double.NaN;
            }

            var atanInf = Bits(AtanHi[3]) + Bits(AtanLo[3]);
            return hx > 0 ? atanInf : -atanInf;
        }

        if (ix < 0x3fdc0000)
        {
            // |x| < 0.4375
            if (ix < 0x3e200000)
            {
                return x; // |x| < 2^-29
            }

            id = -1;
        }
        else
        {
            x = Math.Abs(x);
            if (ix < 0x3ff30000)
            {
                // |x| < 1.1875
                if (ix < 0x3fe60000)
                {
                    id = 0; // 7/16 <= |x| < 11/16
                    x = ((2.0 * x) - 1.0) / (2.0 + x);
                }
                else
                {
                    id = 1; // 11/16 <= |x| < 19/16
                    x = (x - 1.0) / (x + 1.0);
                }
            }
            else if (ix < 0x40038000)
            {
                id = 2; // |x| < 2.4375
                x = (x - 1.5) / (1.0 + (1.5 * x));
            }
            else
            {
                id = 3; // 2.4375 <= |x| < 2^66
                x = -1.0 / x;
            }
        }

        // Odd and even halves of the series sum aT[i] z^(i+1).
        var z = x * x;
        var w = z * z;
        var s1 = z * (AT0 + (w * (AT2 + (w * (AT4 + (w * (AT6 + (w * (AT8 + (w * AT10))))))))));
        var s2 = w * (AT1 + (w * (AT3 + (w * (AT5 + (w * (AT7 + (w * AT9))))))));
        if (id < 0)
        {
            return x - (x * (s1 + s2));
        }

        z = Bits(AtanHi[id]) - (((x * (s1 + s2)) - Bits(AtanLo[id])) - x);
        return hx < 0 ? -z : z;
    }

    /// <summary>The angle in [-pi, pi] of the point (<paramref name="x"/>, <paramref name="y"/>) from the positive x axis.</summary>
    /// <remarks>Arguments are in <see cref="Math.Atan2"/>'s order: y first.</remarks>
    public static double Atan2(double y, double x)
    {
        var hx = High(x);
        var ix = hx & 0x7fffffff;
        var lx = Low(x);
        var hy = High(y);
        var iy = hy & 0x7fffffff;
        var ly = Low(y);

        if ((uint)(ix | (int)((lx | (0u - lx)) >> 31)) > 0x7ff00000u || (uint)(iy | (int)((ly | (0u - ly)) >> 31)) > 0x7ff00000u)
        {
            return double.NaN; // x or y is NaN
        }

        if (((hx - 0x3ff00000) | (int)lx) == 0)
        {
            return Atan(y); // x = 1
        }

        var m = ((hy >> 31) & 1) | ((hx >> 30) & 2); // 2*sign(x) + sign(y)

        if ((iy | (int)ly) == 0)
        {
            // y = 0
            return m switch
            {
                0 or 1 => y, // atan(+-0, +anything) = +-0
                2 => PiHi + Tiny, // atan(+0, -anything) = pi
                _ => -PiHi - Tiny, // atan(-0, -anything) = -pi
            };
        }

        if ((ix | (int)lx) == 0)
        {
            return hy < 0 ? -Pio2Hi - Tiny : Pio2Hi + Tiny; // x = 0
        }

        if (ix == 0x7ff00000)
        {
            // x is infinite
            if (iy == 0x7ff00000)
            {
                return m switch
                {
                    0 => Pio4Hi + Tiny,
                    1 => -Pio4Hi - Tiny,
                    2 => (3.0 * Pio4Hi) + Tiny,
                    _ => (-3.0 * Pio4Hi) - Tiny,
                };
            }

            return m switch
            {
                0 => 0.0,
                1 => -0.0,
                2 => PiHi + Tiny,
                _ => -PiHi - Tiny,
            };
        }

        if (iy == 0x7ff00000)
        {
            return hy < 0 ? -Pio2Hi - Tiny : Pio2Hi + Tiny; // y is infinite
        }

        // y/x
        var k = (iy - ix) >> 20;
        double z;
        if (k > 60)
        {
            z = Pio2Hi + (0.5 * PiLo); // |y/x| > 2^60
        }
        else if (hx < 0 && k < -60)
        {
            z = 0.0; // |y|/x < -2^60
        }
        else
        {
            z = Atan(Math.Abs(y / x));
        }

        return m switch
        {
            0 => z, // atan(+, +)
            1 => -z, // atan(-, +)
            2 => PiHi - (z - PiLo), // atan(+, -)
            _ => (z - PiLo) - PiHi, // atan(-, -)
        };
    }
}
