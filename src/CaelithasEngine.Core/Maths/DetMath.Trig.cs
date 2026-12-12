namespace CaelithasEngine.Core.Maths;

// Sine and cosine kernels and the reduction of an angle to [-pi/4, pi/4]: fdlibm's k_sin.c, k_cos.c, e_rem_pio2.c and
// k_rem_pio2.c. Expressions keep fdlibm's shape and order: reordering them changes the last bit.
public static partial class DetMath
{
    private static readonly double S1 = Bits(0xBFC5555555555549);
    private static readonly double S2 = Bits(0x3F8111111110F8A6);
    private static readonly double S3 = Bits(0xBF2A01A019C161D5);
    private static readonly double S4 = Bits(0x3EC71DE357B1FE7D);
    private static readonly double S5 = Bits(0xBE5AE5E68A2B9CEB);
    private static readonly double S6 = Bits(0x3DE5D93A5ACFD57C);

    private static readonly double C1 = Bits(0x3FA555555555554C);
    private static readonly double C2 = Bits(0xBF56C16C16C15177);
    private static readonly double C3 = Bits(0x3EFA01A019CB1590);
    private static readonly double C4 = Bits(0xBE927E4F809C52AD);
    private static readonly double C5 = Bits(0x3E21EE9EBDB4B1C4);
    private static readonly double C6 = Bits(0xBDA8FAE9BE8838D4);

    private static readonly double InvPio2 = Bits(0x3FE45F306DC9C883); // 53 bits of 2/pi
    private static readonly double Pio2_1 = Bits(0x3FF921FB54400000); // first 33 bits of pi/2
    private static readonly double Pio2_1t = Bits(0x3DD0B4611A626331); // pi/2 - Pio2_1
    private static readonly double Pio2_2 = Bits(0x3DD0B4611A600000); // second 33 bits of pi/2
    private static readonly double Pio2_2t = Bits(0x3BA3198A2E037073); // pi/2 - (Pio2_1 + Pio2_2)
    private static readonly double Pio2_3 = Bits(0x3BA3198A2E000000); // third 33 bits of pi/2
    private static readonly double Pio2_3t = Bits(0x397B839A252049C1); // pi/2 - (Pio2_1 + Pio2_2 + Pio2_3)

    // Tables are static arrays, not ReadOnlySpan properties: a Debug build allocates a span property's collection
    // expression on every read (DetMathAllocationTests).

    // 396 hex digits of 2/pi in 24-bit chunks, for the Payne-Hanek reduction of huge arguments.
    private static readonly int[] TwoOverPi =
    [
        0xA2F983, 0x6E4E44, 0x1529FC, 0x2757D1, 0xF534DD, 0xC0DB62,
        0x95993C, 0x439041, 0xFE5163, 0xABDEBB, 0xC561B7, 0x246E3A,
        0x424DD2, 0xE00649, 0x2EEA09, 0xD1921C, 0xFE1DEB, 0x1CB129,
        0xA73EE8, 0x8235F5, 0x2EBB44, 0x84E99C, 0x7026B4, 0x5F7E41,
        0x3991D6, 0x398353, 0x39F49C, 0x845F8B, 0xBDF928, 0x3B1FF8,
        0x97FFDE, 0x05980F, 0xEF2F11, 0x8B5A0A, 0x6D1F6D, 0x367ECF,
        0x27CB09, 0xB74F46, 0x3F669E, 0x5FEA2D, 0x7527BA, 0xC7EBE5,
        0xF17B3D, 0x0739F7, 0x8A5292, 0xEA6BFB, 0x5FB11F, 0x8D5D08,
        0x560330, 0x46FC7B, 0x6BABF0, 0xCFBC20, 0x9AF436, 0x1DA9E3,
        0x91615E, 0xE61B08, 0x659985, 0x5F14A0, 0x68408D, 0xFFD880,
        0x4D7327, 0x310606, 0x1556CA, 0x73A8C9, 0x60E27B, 0xC08C6B,
    ];

    // High words of n*pi/2 for n = 1..32: a match means cancellation is likely.
    private static readonly int[] NPio2High =
    [
        0x3FF921FB, 0x400921FB, 0x4012D97C, 0x401921FB, 0x401F6A7A, 0x4022D97C,
        0x4025FDBB, 0x402921FB, 0x402C463A, 0x402F6A7A, 0x4031475C, 0x4032D97C,
        0x40346B9C, 0x4035FDBB, 0x40378FDB, 0x403921FB, 0x403AB41B, 0x403C463A,
        0x403DD85A, 0x403F6A7A, 0x40407E4C, 0x4041475C, 0x4042106C, 0x4042D97C,
        0x4043A28C, 0x40446B9C, 0x404534AC, 0x4045FDBB, 0x4046C6CB, 0x40478FDB,
        0x404858EB, 0x404921FB,
    ];

    // pi/2 in 24-bit pieces, for the Payne-Hanek reduction.
    private static readonly ulong[] Pio2Pieces =
    [
        0x3FF921FB40000000, 0x3E74442D00000000, 0x3CF8469880000000, 0x3B78CC5160000000,
        0x39F01B8380000000, 0x387A252040000000, 0x36E3822280000000, 0x3569F31D00000000,
    ];

    // sin(x + y) for |x| <= pi/4, where y is the tail of x; hasTail is false when y is known to be zero.
    private static double KernelSin(double x, double y, bool hasTail)
    {
        var ix = High(x) & 0x7fffffff;
        if (ix < 0x3e400000)
        {
            return x; // |x| < 2^-27
        }

        var z = x * x;
        var v = z * x;
        var r = S2 + (z * (S3 + (z * (S4 + (z * (S5 + (z * S6)))))));
        return hasTail
            ? x - ((((z * ((0.5 * y) - (v * r))) - y)) - (v * S1))
            : x + (v * (S1 + (z * r)));
    }

    // cos(x + y) for |x| <= pi/4, where y is the tail of x.
    private static double KernelCos(double x, double y)
    {
        var ix = High(x) & 0x7fffffff;
        if (ix < 0x3e400000)
        {
            return 1.0; // |x| < 2^-27
        }

        var z = x * x;
        var r = z * (C1 + (z * (C2 + (z * (C3 + (z * (C4 + (z * (C5 + (z * C6))))))))));
        if (ix < 0x3FD33333)
        {
            return 1.0 - ((0.5 * z) - ((z * r) - (x * y))); // |x| < 0.3
        }

        var qx = ix > 0x3fe90000 ? 0.28125 : FromWords(ix - 0x00200000, 0); // x/4 when |x| <= 0.78125
        var hz = (0.5 * z) - qx;
        var a = 1.0 - qx;
        return a - (hz - ((z * r) - (x * y)));
    }

    // Reduces a finite x to y0 + y1 in [-pi/4, pi/4] and returns n, where x = n*pi/2 + y0 + y1.
    private static int RemPio2(double x, out double y0, out double y1)
    {
        var hx = High(x);
        var ix = hx & 0x7fffffff;
        double z;
        if (ix <= 0x3fe921fb)
        {
            y0 = x; // |x| <= pi/4: nothing to reduce
            y1 = 0;
            return 0;
        }

        if (ix < 0x4002d97c)
        {
            // |x| < 3pi/4: n is +-1.
            if (hx > 0)
            {
                z = x - Pio2_1;
                if (ix != 0x3ff921fb)
                {
                    y0 = z - Pio2_1t; // 33 + 53 bits of pi are enough
                    y1 = (z - y0) - Pio2_1t;
                }
                else
                {
                    z -= Pio2_2; // near pi/2: 33 + 33 + 53 bits
                    y0 = z - Pio2_2t;
                    y1 = (z - y0) - Pio2_2t;
                }

                return 1;
            }

            z = x + Pio2_1;
            if (ix != 0x3ff921fb)
            {
                y0 = z + Pio2_1t;
                y1 = (z - y0) + Pio2_1t;
            }
            else
            {
                z += Pio2_2;
                y0 = z + Pio2_2t;
                y1 = (z - y0) + Pio2_2t;
            }

            return -1;
        }

        if (ix <= 0x413921fb)
        {
            // Medium |x| (up to about 2^19 pi/2): Cody-Waite with up to three pieces of pi/2.
            var t = Math.Abs(x);
            var n = (int)((t * InvPio2) + 0.5);
            var fn = (double)n;
            var r = t - (fn * Pio2_1);
            var w = fn * Pio2_1t; // good to 85 bits
            if (n < 32 && ix != NPio2High[n - 1])
            {
                y0 = r - w; // no cancellation
            }
            else
            {
                var j = ix >> 20;
                y0 = r - w;
                var i = j - ((High(y0) >> 20) & 0x7ff);
                if (i > 16)
                {
                    t = r; // second piece: good to 118 bits
                    w = fn * Pio2_2;
                    r = t - w;
                    w = (fn * Pio2_2t) - ((t - r) - w);
                    y0 = r - w;
                    i = j - ((High(y0) >> 20) & 0x7ff);
                    if (i > 49)
                    {
                        t = r; // third piece: 151 bits, enough for every double
                        w = fn * Pio2_3;
                        r = t - w;
                        w = (fn * Pio2_3t) - ((t - r) - w);
                        y0 = r - w;
                    }
                }
            }

            y1 = (r - y0) - w;
            if (hx < 0)
            {
                y0 = -y0;
                y1 = -y1;
                return -n;
            }

            return n;
        }

        // Huge |x|: split it into three 24-bit pieces, scaled by 2^-e0, and run Payne-Hanek.
        const double Two24 = 1.67772160000000000000e+07;
        var e0 = (ix >> 20) - 1046; // ilogb(x) - 23
        z = FromWords(ix - (e0 << 20), Low(x));
        Span<double> tx = stackalloc double[3];
        for (var i = 0; i < 2; i++)
        {
            tx[i] = (int)z;
            z = (z - tx[i]) * Two24;
        }

        tx[2] = z;
        var nx = 3;
        while (tx[nx - 1] == 0.0)
        {
            nx--; // skip zero pieces
        }

        var q = KernelRemPio2(tx[..nx], e0, out y0, out y1);
        if (hx < 0)
        {
            y0 = -y0;
            y1 = -y1;
            return -q;
        }

        return q;
    }

    // Payne-Hanek: x (24-bit pieces, scaled by 2^e0) times 2/pi from the bit table, keeping only the bits that matter.
    // Returns n mod 8 and the reduced angle as y0 + y1. fdlibm's __kernel_rem_pio2 at prec = 2 (53 + 53 bits).
    private static int KernelRemPio2(ReadOnlySpan<double> x, int e0, out double y0, out double y1)
    {
        const double Two24 = 1.67772160000000000000e+07;
        const double Twon24 = 5.96046447753906250000e-08;
        const int Jk = 4; // terms for prec = 2
        const int Jp = Jk;
        var nx = x.Length;
        var ipio2 = TwoOverPi;

        Span<int> iq = stackalloc int[20];
        Span<double> f = stackalloc double[20];
        Span<double> fq = stackalloc double[20];
        Span<double> q = stackalloc double[20];
        iq.Clear();
        f.Clear();
        fq.Clear();
        q.Clear();

        var jx = nx - 1;
        var jv = (e0 - 3) / 24;
        if (jv < 0)
        {
            jv = 0;
        }

        var q0 = e0 - (24 * (jv + 1));

        // f[0..jx+jk] = ipio2[jv-jx..jv+jk]
        var j = jv - jx;
        var m = jx + Jk;
        for (var i = 0; i <= m; i++, j++)
        {
            f[i] = j < 0 ? 0.0 : ipio2[j];
        }

        double fw;
        for (var i = 0; i <= Jk; i++)
        {
            fw = 0.0;
            for (j = 0; j <= jx; j++)
            {
                fw += x[j] * f[jx + i - j];
            }

            q[i] = fw;
        }

        var jz = Jk;
        double z;
        int n;
        int ih;
        while (true)
        {
            // Distill q[] into iq[], reversed.
            z = q[jz];
            for (int i = 0, k = jz; k > 0; i++, k--)
            {
                fw = (int)(Twon24 * z);
                iq[i] = (int)(z - (Two24 * fw));
                z = q[k - 1] + fw;
            }

            // n is the integer part, mod 8.
            z = ScaleB(z, q0);
            z -= 8.0 * Math.Floor(z * 0.125);
            n = (int)z;
            z -= n;
            ih = 0;
            if (q0 > 0)
            {
                var i = iq[jz - 1] >> (24 - q0); // iq[jz-1] holds bits of n
                n += i;
                iq[jz - 1] -= i << (24 - q0);
                ih = iq[jz - 1] >> (23 - q0);
            }
            else if (q0 == 0)
            {
                ih = iq[jz - 1] >> 23;
            }
            else if (z >= 0.5)
            {
                ih = 2;
            }

            if (ih > 0)
            {
                // The fraction is above 0.5: take n + 1 and the fraction 1 - q.
                n += 1;
                var carry = 0;
                for (var i = 0; i < jz; i++)
                {
                    var k = iq[i];
                    if (carry == 0)
                    {
                        if (k != 0)
                        {
                            carry = 1;
                            iq[i] = 0x1000000 - k;
                        }
                    }
                    else
                    {
                        iq[i] = 0xffffff - k;
                    }
                }

                if (q0 > 0)
                {
                    if (q0 == 1)
                    {
                        iq[jz - 1] &= 0x7fffff;
                    }
                    else if (q0 == 2)
                    {
                        iq[jz - 1] &= 0x3fffff;
                    }
                }

                if (ih == 2)
                {
                    z = 1.0 - z;
                    if (carry != 0)
                    {
                        z -= ScaleB(1.0, q0);
                    }
                }
            }

            // When every bit so far cancelled, take more terms of 2/pi and recompute.
            if (z != 0.0)
            {
                break;
            }

            var any = 0;
            for (var i = jz - 1; i >= Jk; i--)
            {
                any |= iq[i];
            }

            if (any != 0)
            {
                break;
            }

            var more = 1;
            while (iq[Jk - more] == 0)
            {
                more++;
            }

            for (var i = jz + 1; i <= jz + more; i++)
            {
                f[jx + i] = ipio2[jv + i];
                fw = 0.0;
                for (j = 0; j <= jx; j++)
                {
                    fw += x[j] * f[jx + i - j];
                }

                q[i] = fw;
            }

            jz += more;
        }

        // Chop off zero terms.
        if (z == 0.0)
        {
            jz -= 1;
            q0 -= 24;
            while (iq[jz] == 0)
            {
                jz--;
                q0 -= 24;
            }
        }
        else
        {
            // Break z into 24-bit pieces if needed.
            z = ScaleB(z, -q0);
            if (z >= Two24)
            {
                fw = (int)(Twon24 * z);
                iq[jz] = (int)(z - (Two24 * fw));
                jz += 1;
                q0 += 24;
                iq[jz] = (int)fw;
            }
            else
            {
                iq[jz] = (int)z;
            }
        }

        // Integer chunks to doubles.
        fw = ScaleB(1.0, q0);
        for (var i = jz; i >= 0; i--)
        {
            q[i] = fw * iq[i];
            fw *= Twon24;
        }

        // fq[] = pi/2 * q[]
        var pio2 = Pio2Pieces;
        for (var i = jz; i >= 0; i--)
        {
            fw = 0.0;
            for (var k = 0; k <= Jp && k <= jz - i; k++)
            {
                fw += Bits(pio2[k]) * q[i + k];
            }

            fq[jz - i] = fw;
        }

        // Compress fq[] into y0 + y1.
        fw = 0.0;
        for (var i = jz; i >= 0; i--)
        {
            fw += fq[i];
        }

        y0 = ih == 0 ? fw : -fw;
        fw = fq[0] - fw;
        for (var i = 1; i <= jz; i++)
        {
            fw += fq[i];
        }

        y1 = ih == 0 ? fw : -fw;
        return n & 7;
    }
}
