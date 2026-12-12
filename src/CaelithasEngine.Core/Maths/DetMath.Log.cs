namespace CaelithasEngine.Core.Maths;

// Logarithm and power: fdlibm's e_log.c and e_pow.c. Expressions keep fdlibm's shape and order.
public static partial class DetMath
{
    private const double Two54 = 1.80143985094819840000e+16;
    private const double Two53 = 9007199254740992.0;

    private static readonly double Lg1 = Bits(0x3FE5555555555593);
    private static readonly double Lg2 = Bits(0x3FD999999997FA04);
    private static readonly double Lg3 = Bits(0x3FD2492494229359);
    private static readonly double Lg4 = Bits(0x3FCC71C51D8E78AF);
    private static readonly double Lg5 = Bits(0x3FC7466496CB03DE);
    private static readonly double Lg6 = Bits(0x3FC39A09D078C69F);
    private static readonly double Lg7 = Bits(0x3FC2F112DF3E5244);

    private static readonly double DpH1 = Bits(0x3FE2B80340000000); // log2(1.5) high
    private static readonly double DpL1 = Bits(0x3E4CFDEB43CFD006); // log2(1.5) low
    private static readonly double L1 = Bits(0x3FE3333333333303);
    private static readonly double L2 = Bits(0x3FDB6DB6DB6FABFF);
    private static readonly double L3 = Bits(0x3FD55555518F264D);
    private static readonly double L4 = Bits(0x3FD17460A91D4101);
    private static readonly double L5 = Bits(0x3FCD864A93C9DB65);
    private static readonly double L6 = Bits(0x3FCA7E284A454EEF);
    private static readonly double Lg2Full = Bits(0x3FE62E42FEFA39EF);
    private static readonly double Lg2H = Bits(0x3FE62E4300000000);
    private static readonly double Lg2L = Bits(0xBE205C610CA86C39);
    private static readonly double Ovt = 8.0085662595372944372e-17; // -(1024 - log2(ovfl + .5ulp))
    private static readonly double Cp = Bits(0x3FEEC709DC3A03FD); // 2/(3 ln2)
    private static readonly double CpH = Bits(0x3FEEC709E0000000);
    private static readonly double CpL = Bits(0xBE3E2FE0145B01F5);
    private static readonly double IvLn2 = Bits(0x3FF71547652B82FE);
    private static readonly double IvLn2H = Bits(0x3FF7154760000000);
    private static readonly double IvLn2L = Bits(0x3E54AE0BF85DDF44);

    /// <summary>The natural logarithm of <paramref name="x"/>.</summary>
    /// <remarks><c>Log(0)</c> is negative infinity; a negative <paramref name="x"/> gives <see cref="double.NaN"/>.</remarks>
    public static double Log(double x)
    {
        var hx = High(x);
        var lx = Low(x);
        var k = 0;
        if (hx < 0x00100000)
        {
            // x < 2^-1022
            if (((hx & 0x7fffffff) | (int)lx) == 0)
            {
                return double.NegativeInfinity; // log(+-0)
            }

            if (hx < 0)
            {
                return double.NaN; // log(negative)
            }

            k -= 54; // subnormal: scale up
            x *= Two54;
            hx = High(x);
        }

        if (hx >= 0x7ff00000)
        {
            return double.IsNaN(x) ? double.NaN : x; // +inf
        }

        k += (hx >> 20) - 1023;
        hx &= 0x000fffff;
        var i = (hx + 0x95f64) & 0x100000;
        x = WithHigh(x, hx | (i ^ 0x3ff00000)); // normalise x or x/2
        k += i >> 20;
        var f = x - 1.0;
        double dk;
        double r;
        if ((0x000fffff & (2 + hx)) < 3)
        {
            // |f| < 2^-20
            if (f == 0.0)
            {
                if (k == 0)
                {
                    return 0.0;
                }

                dk = k;
                return (dk * Ln2Hi) + (dk * Ln2Lo);
            }

            r = f * f * (0.5 - (0.33333333333333333 * f));
            if (k == 0)
            {
                return f - r;
            }

            dk = k;
            return (dk * Ln2Hi) - ((r - (dk * Ln2Lo)) - f);
        }

        var s = f / (2.0 + f);
        dk = k;
        var z = s * s;
        i = hx - 0x6147a;
        var w = z * z;
        var j = 0x6b851 - hx;
        var t1 = w * (Lg2 + (w * (Lg4 + (w * Lg6))));
        var t2 = z * (Lg1 + (w * (Lg3 + (w * (Lg5 + (w * Lg7))))));
        i |= j;
        r = t2 + t1;
        if (i > 0)
        {
            var hfsq = 0.5 * f * f;
            if (k == 0)
            {
                return f - (hfsq - (s * (hfsq + r)));
            }

            return (dk * Ln2Hi) - ((hfsq - ((s * (hfsq + r)) + (dk * Ln2Lo))) - f);
        }

        if (k == 0)
        {
            return f - (s * (f - r));
        }

        return (dk * Ln2Hi) - (((s * (f - r)) - (dk * Ln2Lo)) - f);
    }

    /// <summary><paramref name="x"/> raised to <paramref name="y"/>.</summary>
    /// <remarks>
    /// Special values follow C99's <c>pow</c>, as <see cref="Math.Pow"/> does: <c>Pow(x, 0)</c> and <c>Pow(1, y)</c> are 1,
    /// and a negative <paramref name="x"/> with a non-integer <paramref name="y"/> gives <see cref="double.NaN"/>.
    /// </remarks>
    public static double Pow(double x, double y)
    {
        var hx = High(x);
        var lx = Low(x);
        var hy = High(y);
        var ly = Low(y);
        var ix = hx & 0x7fffffff;
        var iy = hy & 0x7fffffff;

        if ((iy | (int)ly) == 0 || (hx == 0x3ff00000 && lx == 0))
        {
            return 1.0; // x^0 and 1^y, even for a NaN (C99; fdlibm gives NaN for 1^NaN)
        }

        if (ix > 0x7ff00000 || (ix == 0x7ff00000 && lx != 0) || iy > 0x7ff00000 || (iy == 0x7ff00000 && ly != 0))
        {
            return double.NaN; // x or y is NaN
        }

        // yIsInt: 0 when y is not an integer, 1 when it is odd, 2 when it is even (only needed for x < 0).
        var yIsInt = 0;
        int k;
        if (hx < 0)
        {
            if (iy >= 0x43400000)
            {
                yIsInt = 2; // |y| >= 2^53: even
            }
            else if (iy >= 0x3ff00000)
            {
                k = (iy >> 20) - 0x3ff;
                if (k > 20)
                {
                    var jj = ly >> (52 - k);
                    if (jj << (52 - k) == ly)
                    {
                        yIsInt = 2 - (int)(jj & 1);
                    }
                }
                else if (ly == 0)
                {
                    var jj = iy >> (20 - k);
                    if (jj << (20 - k) == iy)
                    {
                        yIsInt = 2 - (jj & 1);
                    }
                }
            }
        }

        if (ly == 0)
        {
            if (iy == 0x7ff00000)
            {
                // y is +-inf
                if (((ix - 0x3ff00000) | (int)lx) == 0)
                {
                    return 1.0; // (-1)^+-inf (C99; fdlibm gives NaN)
                }

                if (ix >= 0x3ff00000)
                {
                    return hy >= 0 ? y : 0.0; // (|x| > 1)^+-inf = inf, 0
                }

                return hy < 0 ? -y : 0.0; // (|x| < 1)^-+inf = inf, 0
            }

            if (iy == 0x3ff00000)
            {
                return hy < 0 ? 1.0 / x : x; // y is +-1
            }

            if (hy == 0x40000000)
            {
                return x * x; // y is 2
            }

            if (hy == 0x3fe00000 && hx >= 0)
            {
                return Math.Sqrt(x); // y is 0.5 and x >= +0
            }
        }

        var ax = Math.Abs(x);
        double z;
        if (lx == 0 && (ix == 0x7ff00000 || ix == 0 || ix == 0x3ff00000))
        {
            // x is +-0, +-inf or +-1
            z = ax;
            if (hy < 0)
            {
                z = 1.0 / z;
            }

            if (hx < 0)
            {
                if (((ix - 0x3ff00000) | yIsInt) == 0)
                {
                    z = double.NaN; // (-1)^non-integer
                }
                else if (yIsInt == 1)
                {
                    z = -z; // (x < 0)^odd = -(|x|^odd)
                }
            }

            return z;
        }

        var n = (hx >> 31) + 1;
        if ((n | yIsInt) == 0)
        {
            return double.NaN; // (x < 0)^non-integer
        }

        var s = 1.0; // sign of the result
        if ((n | (yIsInt - 1)) == 0)
        {
            s = -1.0; // (x < 0)^odd
        }

        double t1;
        double t2;
        if (iy > 0x41e00000)
        {
            // |y| > 2^31
            if (iy > 0x43f00000)
            {
                // |y| > 2^64: overflow or underflow
                if (ix <= 0x3fefffff)
                {
                    return hy < 0 ? Huge * Huge : Tiny * Tiny;
                }

                if (ix >= 0x3ff00000)
                {
                    return hy > 0 ? Huge * Huge : Tiny * Tiny;
                }
            }

            // Overflow or underflow unless x is close to one.
            if (ix < 0x3fefffff)
            {
                return hy < 0 ? s * Huge * Huge : s * Tiny * Tiny;
            }

            if (ix > 0x3ff00000)
            {
                return hy > 0 ? s * Huge * Huge : s * Tiny * Tiny;
            }

            // |1 - x| <= 2^-20: log(x) by x - x^2/2 + x^3/3 - x^4/4.
            // Unlike fdlibm, t is split so that IvLn2H * tH is exact: t has up to 33 significant bits and IvLn2H has
            // 24, and fdlibm's rounded product cost up to 250 ulp for |y| near 2^32 and |1 - x| near 1e-7.
            var t = ax - 1.0;
            var w = t * t * (0.5 - (t * (0.3333333333333333333333 - (t * 0.25))));
            var tH = WithLowZero(t);
            var tL = t - tH;
            var u = IvLn2H * tH;
            var v = ((tL * IvLn2H) + (t * IvLn2L)) - (w * IvLn2);
            t1 = WithLowZero(u + v);
            t2 = v - (t1 - u);
        }
        else
        {
            n = 0;
            if (ix < 0x00100000)
            {
                ax *= Two53; // subnormal x
                n -= 53;
                ix = High(ax);
            }

            n += (ix >> 20) - 0x3ff;
            var j = ix & 0x000fffff;
            ix = j | 0x3ff00000; // normalise ix
            if (j <= 0x3988E)
            {
                k = 0; // |x| < sqrt(3/2)
            }
            else if (j < 0xBB67A)
            {
                k = 1; // |x| < sqrt(3)
            }
            else
            {
                k = 0;
                n += 1;
                ix -= 0x00100000;
            }

            ax = WithHigh(ax, ix);
            var bp = k == 0 ? 1.0 : 1.5;
            var dpH = k == 0 ? 0.0 : DpH1;
            var dpL = k == 0 ? 0.0 : DpL1;

            // ss = sH + sL = (x - 1)/(x + 1) or (x - 1.5)/(x + 1.5)
            var u = ax - bp;
            var v = 1.0 / (ax + bp);
            var ss = u * v;
            var sH = WithLowZero(ss);
            var tH = FromWords(((ix >> 1) | 0x20000000) + 0x00080000 + (k << 18), 0); // ax + bp, high part
            var tL = ax - (tH - bp);
            var sL = v * ((u - (sH * tH)) - (sH * tL));

            // log(ax)
            var s2 = ss * ss;
            var r = s2 * s2 * (L1 + (s2 * (L2 + (s2 * (L3 + (s2 * (L4 + (s2 * (L5 + (s2 * L6))))))))));
            r += sL * (sH + ss);
            s2 = sH * sH;
            tH = WithLowZero(3.0 + s2 + r);
            tL = r - ((tH - 3.0) - s2);

            // u + v = ss * (1 + ...)
            u = sH * tH;
            v = (sL * tH) + (tL * ss);

            // 2/(3 log2) * (ss + ...)
            var pH = WithLowZero(u + v);
            var pL = v - (pH - u);
            var zH = CpH * pH; // CpH + CpL = 2/(3 log2)
            var zL = (CpL * pH) + (pL * Cp) + dpL;

            // log2(ax) = (ss + ...) * 2/(3 log2) = n + dpH + zH + zL
            var tn = (double)n;
            t1 = WithLowZero(((zH + zL) + dpH) + tn);
            t2 = zL - (((t1 - tn) - dpH) - zH);
        }

        // (y1 + y2) * (t1 + t2), with y split into y1 + y2.
        var y1 = WithLowZero(y);
        var plo = ((y - y1) * t1) + (y * t2);
        var phi = y1 * t1;
        z = plo + phi;
        var jz = High(z);
        var iz = (int)Low(z);
        if (jz >= 0x40900000)
        {
            // z >= 1024
            if (((jz - 0x40900000) | iz) != 0)
            {
                return s * Huge * Huge; // overflow
            }

            if (plo + Ovt > z - phi)
            {
                return s * Huge * Huge;
            }
        }
        else if ((jz & 0x7fffffff) >= 0x4090cc00)
        {
            // z <= -1075
            if ((unchecked((uint)jz - 0xc090cc00u) | (uint)iz) != 0)
            {
                return s * Tiny * Tiny; // underflow
            }

            if (plo <= z - phi)
            {
                return s * Tiny * Tiny;
            }
        }

        // 2^(phi + plo)
        var i = jz & 0x7fffffff;
        k = (i >> 20) - 0x3ff;
        n = 0;
        if (i > 0x3fe00000)
        {
            // |z| > 0.5: n = [z + 0.5]
            n = jz + (0x00100000 >> (k + 1));
            k = ((n & 0x7fffffff) >> 20) - 0x3ff; // new k for n
            var tt = FromWords(n & ~(0x000fffff >> k), 0);
            n = ((n & 0x000fffff) | 0x00100000) >> (20 - k);
            if (jz < 0)
            {
                n = -n;
            }

            phi -= tt;
        }

        var t3 = WithLowZero(plo + phi);
        var u2 = t3 * Lg2H;
        var v2 = ((plo - (t3 - phi)) * Lg2Full) + (t3 * Lg2L);
        z = u2 + v2;
        var w2 = v2 - (z - u2);
        var t4 = z * z;
        var t5 = z - (t4 * (P1 + (t4 * (P2 + (t4 * (P3 + (t4 * (P4 + (t4 * P5)))))))));
        var r2 = ((z * t5) / (t5 - 2.0)) - (w2 + (z * w2));
        z = 1.0 - (r2 - z);
        var jr = High(z) + (n << 20);
        z = (jr >> 20) <= 0 ? ScaleB(z, n) : WithHigh(z, jr); // subnormal output
        return s * z;
    }
}
