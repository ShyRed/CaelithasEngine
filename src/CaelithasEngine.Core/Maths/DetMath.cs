using System.Runtime.CompilerServices;
using CaelithasEngine.Core.Analysis;

namespace CaelithasEngine.Core.Maths;

/// <summary>
/// Exact maths for Generators and gameplay rules: the same bits on every machine, unlike <see cref="Math.Sin"/> and
/// its relatives (ADR 0006).
/// </summary>
/// <remarks>
/// <para>
/// A port of Sun's fdlibm 5.3 (<c>notices/fdlibm-NOTICE.txt</c>). Every function uses only <c>+ - * /</c>,
/// <see cref="Math.Sqrt(double)"/>, <see cref="Math.Floor(double)"/> and bit operations, in fdlibm's order, so results
/// are bit-identical wherever IEEE 754 doubles are. The JIT never fuses <c>a*b+c</c> or reassociates doubles
/// (<c>docs/research/deterministic-maths.md</c>); a golden test over a million inputs per function pins that on
/// every CI OS. Results are within one ulp of the correctly rounded value, and two for <see cref="Sinh"/> and
/// <see cref="Cosh"/> of arguments past 709.78, the log of the largest double.
/// </para>
/// <para>
/// Cost: a few to a few tens of nanoseconds per call (Bench <c>DetMath.*</c>). Trigonometric arguments above about
/// 1.6e6 rad take the slower Payne–Hanek reduction; keep angles small by reducing in integer time first. Special
/// values (NaN, infinities, signed zeros) follow fdlibm, except that <see cref="Pow"/> follows C99 as
/// <see cref="Math.Pow"/> does; every NaN result is <see cref="double.NaN"/>. <see cref="Pow"/> also splits one
/// product that fdlibm rounds, which cost it up to 250 ulp for a huge exponent of a base near 1.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [Deterministic]
/// static double Elevation(double latitude, double declination, double hourAngle) =>
///     DetMath.Asin(DetMath.Sin(latitude) * DetMath.Sin(declination)
///                  + DetMath.Cos(latitude) * DetMath.Cos(declination) * DetMath.Cos(hourAngle));
/// </code>
/// </example>
[Deterministic]
public static partial class DetMath
{
    /// <summary>The sine of an angle in radians.</summary>
    public static double Sin(double x)
    {
        var ix = High(x) & 0x7fffffff;
        if (ix <= 0x3fe921fb)
        {
            return KernelSin(x, 0.0, false); // |x| <= pi/4
        }

        if (ix >= 0x7ff00000)
        {
            return double.NaN;
        }

        var n = RemPio2(x, out var y0, out var y1);
        return (n & 3) switch
        {
            0 => KernelSin(y0, y1, true),
            1 => KernelCos(y0, y1),
            2 => -KernelSin(y0, y1, true),
            _ => -KernelCos(y0, y1),
        };
    }

    /// <summary>The cosine of an angle in radians.</summary>
    public static double Cos(double x)
    {
        var ix = High(x) & 0x7fffffff;
        if (ix <= 0x3fe921fb)
        {
            return KernelCos(x, 0.0);
        }

        if (ix >= 0x7ff00000)
        {
            return double.NaN;
        }

        var n = RemPio2(x, out var y0, out var y1);
        return (n & 3) switch
        {
            0 => KernelCos(y0, y1),
            1 => -KernelSin(y0, y1, true),
            2 => -KernelCos(y0, y1),
            _ => KernelSin(y0, y1, true),
        };
    }

    // The high 32 bits of a double: sign, exponent and the top 20 bits of the mantissa (fdlibm's __HI).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int High(double x) => (int)(BitConverter.DoubleToInt64Bits(x) >> 32);

    // The low 32 bits of the mantissa (fdlibm's __LO).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Low(double x) => (uint)BitConverter.DoubleToInt64Bits(x);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double FromWords(int high, uint low) => BitConverter.Int64BitsToDouble(((long)high << 32) | low);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double WithHigh(double x, int high) => FromWords(high, Low(x));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static double WithLowZero(double x) => BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(x) & unchecked((long)0xffffffff00000000));

    // A constant from its IEEE bits, as fdlibm states them, so no decimal parsing stands between source and value.
    private static double Bits(ulong bits) => BitConverter.Int64BitsToDouble(unchecked((long)bits));

    // x * 2^n with one rounding, including subnormal results (fdlibm's scalbn).
    private static double ScaleB(double x, int n)
    {
        const double Twom54 = 5.55111512312578270212e-17;

        var hx = High(x);
        var k = (hx & 0x7ff00000) >> 20;
        if (k == 0)
        {
            if (((hx & 0x7fffffff) | (int)Low(x)) == 0)
            {
                return x; // +-0
            }

            x *= Two54;
            hx = High(x);
            k = ((hx & 0x7ff00000) >> 20) - 54;
        }

        if (k == 0x7ff)
        {
            return x + x; // NaN or infinity
        }

        if (n > 50000 || k + n > 0x7fe)
        {
            return Huge * Math.CopySign(Huge, x); // overflow
        }

        if (n < -50000)
        {
            return Tiny * Math.CopySign(Tiny, x); // underflow
        }

        k += n;
        if (k > 0)
        {
            return WithHigh(x, (hx & unchecked((int)0x800fffff)) | (k << 20));
        }

        if (k <= -54)
        {
            return Tiny * Math.CopySign(Tiny, x);
        }

        k += 54; // subnormal result
        return WithHigh(x, (hx & unchecked((int)0x800fffff)) | (k << 20)) * Twom54;
    }
}
