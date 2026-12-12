using System.Globalization;
using System.Runtime.CompilerServices;
using CaelithasEngine.Core.Generation;
using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Core.Tests.Maths;

/// <summary>
/// DetMath gives the same bits on every OS (golden hashes over a million inputs per function, run by CI on Linux and
/// Windows), stays within an ulp or two of the correctly rounded result, and agrees with <see cref="Math"/> on special
/// values.
/// </summary>
public sealed class DetMathTests
{
    private const int Inputs = 1_000_000;

    // Pinned on Windows x64, equal in Debug (no JIT optimisation) and Release; CI checks them on Linux too (and on
    // Windows with the "windows" label).
    // A change here is a change in every Generator's output: it needs a reason and a version bump downstream.
    public static TheoryData<string, string> Goldens() => new()
    {
        { "Sin", "ed90b0cb1286749a8b6116c5301ec3f3" },
        { "Cos", "cf867ffb20a25b74888203e2a15dd22e" },
        { "Exp", "1f5009672b18031f0c7a9ac3cfb1b6e4" },
        { "Log", "73c6e8fab9ca4880f072f7a1ce40d879" },
        { "Pow", "1435ae8edd90cb5953b93e60f8387e88" },
        { "Asin", "ca4fd21b7ecd824cf4b6b381c318aba5" },
        { "Atan", "f0d8174b6684a32009a26f8be2138f2d" },
        { "Atan2", "fc79d824dfb7f56bad65548c0f64c3ae" },
        { "Sinh", "371012e785d4122e39231f31b8da7e85" },
        { "Cosh", "d1cd59c4737dd4fd0cedfb2ea630965b" },
    };

    // The functions both CI libms (glibc, UCRT) round within an ulp, so Math is a fair yardstick: DetMath's error under
    // an ulp plus theirs is under two. Not Sinh and Cosh: CI's glibc and Windows' UCRT were 1 ulp off in opposite
    // directions near overflow, so those check against correctly rounded values instead.
    public static TheoryData<string> Functions() => new(Goldens().Select(row => row.Data.Item1).Where(name => name is not ("Sinh" or "Cosh")));

    // Inputs where the exact result is representable or defined by IEEE 754 / C99: DetMath must equal Math bit for bit.
    public static TheoryData<string, double, double> SpecialValues()
    {
        double[] edges = [0.0, -0.0, double.PositiveInfinity, double.NegativeInfinity, double.NaN, 1.0, -1.0, 2.0, -2.0, 0.5, 3.0, -3.0];
        var rows = new TheoryData<string, double, double>();
        foreach (var x in edges)
        {
            if (x == 0.0 || !double.IsFinite(x))
            {
                rows.Add("Sin", x, 0);
                rows.Add("Cos", x, 0);
                rows.Add("Atan", x, 0);
                rows.Add("Sinh", x, 0);
                rows.Add("Cosh", x, 0);
            }

            if (x == 0.0 || !double.IsFinite(x) || Math.Abs(x) >= 1.0)
            {
                rows.Add("Asin", x, 0); // +-1 is +-pi/2, beyond is NaN
            }

            if (x == 0.0 || !double.IsFinite(x))
            {
                rows.Add("Exp", x, 0);
            }

            if (x == 0.0 || !double.IsFinite(x) || x is 1.0 or -1.0)
            {
                rows.Add("Log", x, 0);
            }

            foreach (var y in edges)
            {
                rows.Add("Pow", x, y);
                if (x == 0.0 || y == 0.0 || !double.IsFinite(x) || !double.IsFinite(y))
                {
                    rows.Add("Atan2", x, y);
                }
            }
        }

        rows.Add("Exp", 710.0, 0); // overflow
        rows.Add("Exp", -746.0, 0); // underflow
        rows.Add("Log", 4.9e-324, 0); // the smallest subnormal
        rows.Add("Pow", -8.0, 1.0 / 3.0); // negative base, non-integer power
        rows.Add("Pow", 10.0, 400.0); // overflow
        rows.Add("Pow", 10.0, -400.0); // underflow
        rows.Add("Sinh", 711.0, 0);
        rows.Add("Cosh", -711.0, 0);
        return rows;
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public void Function_OverAMillionInputs_GivesThePinnedBitsOnEveryOs(string function, string expected)
    {
        using var hash = new GoldenHash();
        for (var i = 0; i < Inputs; i++)
        {
            var (x, y) = Input(function, i);
            hash.Add(Det(function, x, y));
        }

        Assert.Equal(expected, hash.ToString());
    }

    [Theory]
    [MemberData(nameof(Functions))]
    public void Function_OverAMillionInputs_StaysWithinTwoUlpsOfMath(string function)
    {
        long worst = 0;
        var worstAt = (0.0, 0.0);
        for (var i = 0; i < Inputs; i++)
        {
            var (x, y) = Input(function, i);
            var ulps = Ulps(Det(function, x, y), Platform(function, x, y));
            if (ulps > worst)
            {
                worst = ulps;
                worstAt = (x, y);
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine(
            string.Create(CultureInfo.InvariantCulture, $"{function}: max {worst} ulp against Math on {Environment.OSVersion.Platform}, at ({worstAt.Item1:R}, {worstAt.Item2:R})"));
        Assert.True(worst <= 2, string.Create(CultureInfo.InvariantCulture, $"{function} is {worst} ulp from Math at ({worstAt.Item1:R}, {worstAt.Item2:R})"));
    }

    // fdlibm keeps sinh and cosh within an ulp, except past 709.78, where it squares exp(x/2) to dodge overflow: two.
    [Fact]
    public void SinhAndCosh_AgainstCorrectlyRoundedValues_StayWithinAnUlp_OrTwoNearOverflow()
    {
        var rows = SinhCoshReference.Rows;
        Assert.Equal(0, rows.Length % 3);
        for (var i = 0; i < rows.Length; i += 3)
        {
            var x = BitConverter.UInt64BitsToDouble(rows[i]);
            var bound = Math.Abs(x) > 709.78 ? 2 : 1;
            var sinh = Ulps(DetMath.Sinh(x), BitConverter.UInt64BitsToDouble(rows[i + 1]));
            var cosh = Ulps(DetMath.Cosh(x), BitConverter.UInt64BitsToDouble(rows[i + 2]));
            Assert.True(
                sinh <= bound && cosh <= bound,
                string.Create(CultureInfo.InvariantCulture, $"At {x:R}: Sinh is {sinh} ulp and Cosh {cosh} ulp from the correctly rounded value; the bound is {bound}"));
        }
    }

    [Theory]
    [MemberData(nameof(SpecialValues))]
    public void Function_OnSpecialValues_MatchesMathExactly(string function, double x, double y)
    {
        var det = Det(function, x, y);
        var platform = Platform(function, x, y);

        Assert.True(
            BitConverter.DoubleToInt64Bits(det) == BitConverter.DoubleToInt64Bits(platform) || (double.IsNaN(det) && double.IsNaN(platform)),
            string.Create(CultureInfo.InvariantCulture, $"{function}({x:R}, {y:R}): DetMath {det:R}, Math {platform:R}"));
    }

    [Fact]
    public void OptimisedCode_NeverFusesMultiplyAndAdd()
    {
        // (1 + 2^-30)(1 - 2^-30) = 1 - 2^-60, which rounds to 1, so a*b + c is 0. Fused, it would be -2^-60.
        var a = 1.0 + Math.ScaleB(1.0, -30);
        var b = 1.0 - Math.ScaleB(1.0, -30);
        double sum = 0;
        for (var i = 0; i < 10_000; i++)
        {
            sum += MultiplyAdd(a, b, -1.0); // enough calls for the optimising tier
        }

        Assert.Equal(0.0, sum);
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static double MultiplyAdd(double a, double b, double c) => (a * b) + c;

    private static double Det(string function, double x, double y) => function switch
    {
        "Sin" => DetMath.Sin(x),
        "Cos" => DetMath.Cos(x),
        "Exp" => DetMath.Exp(x),
        "Log" => DetMath.Log(x),
        "Pow" => DetMath.Pow(x, y),
        "Asin" => DetMath.Asin(x),
        "Atan" => DetMath.Atan(x),
        "Atan2" => DetMath.Atan2(x, y),
        "Sinh" => DetMath.Sinh(x),
        "Cosh" => DetMath.Cosh(x),
        _ => throw new ArgumentOutOfRangeException(nameof(function), function, "Not a DetMath function."),
    };

    private static double Platform(string function, double x, double y) => function switch
    {
        "Sin" => Math.Sin(x),
        "Cos" => Math.Cos(x),
        "Exp" => Math.Exp(x),
        "Log" => Math.Log(x),
        "Pow" => Math.Pow(x, y),
        "Asin" => Math.Asin(x),
        "Atan" => Math.Atan(x),
        "Atan2" => Math.Atan2(x, y),
        "Sinh" => Math.Sinh(x),
        "Cosh" => Math.Cosh(x),
        _ => throw new ArgumentOutOfRangeException(nameof(function), function, "Not a DetMath function."),
    };

    // Distance in representable doubles; two NaNs are equal, a NaN and a number are as far apart as can be.
    private static long Ulps(double a, double b)
    {
        if (double.IsNaN(a) || double.IsNaN(b))
        {
            return double.IsNaN(a) && double.IsNaN(b) ? 0 : long.MaxValue;
        }

        static long Ordered(double d)
        {
            var bits = BitConverter.DoubleToInt64Bits(d);
            return bits < 0 ? long.MinValue - bits : bits;
        }

        var distance = Ordered(a) - Ordered(b);
        return distance < 0 ? -distance : distance;
    }

    // Input i of a function's sweep: typical ranges plus every exponent, so each reduction path and kernel is hit.
    private static (double X, double Y) Input(string function, int i)
    {
        var seed = Seed.From(0x0DE7_4A7B).Derive(function).At((ulong)i);
        var a = seed.Derive("x");
        var b = seed.Derive("y");
        var pick = seed.Value & 3;
        return function switch
        {
            "Sin" or "Cos" => (pick switch
            {
                0 => Uniform(a, -10, 10),
                1 => Uniform(a, -1e6, 1e6), // Cody-Waite
                2 => Exponent(a, -30, 20),
                _ => Exponent(a, 20, 1023), // Payne-Hanek
            }, 0),
            "Exp" => (pick < 2 ? Uniform(a, -745.2, 709.8) : Exponent(a, -60, 9), 0),
            "Log" => (pick < 2 ? Uniform(a, 0, 4) : Math.Abs(Exponent(a, -1075, 1023)), 0),
            "Pow" => pick switch
            {
                0 => (Math.Abs(Exponent(a, -20, 20)), Uniform(b, -40, 40)),
                1 => (Uniform(a, -100, 0), Math.Floor(Uniform(b, -60, 60))), // negative base, integer power
                2 => (1.0 + Uniform(a, -1e-7, 1e-7), Uniform(b, -3e9, 3e9)), // |y| > 2^31
                _ => (Uniform(a, 0, 3), Exponent(b, -30, 10)),
            },
            "Asin" => (pick == 0 ? Exponent(a, -40, -1) : Uniform(a, -1, 1), 0),
            "Atan" => (pick == 0 ? Uniform(a, -3, 3) : Exponent(a, -40, 70), 0),
            "Atan2" => pick == 0 ? (Uniform(a, -10, 10), Uniform(b, -10, 10)) : (Exponent(a, -70, 70), Exponent(b, -70, 70)),
            "Sinh" or "Cosh" => (pick < 2 ? Uniform(a, -711, 711) : Exponent(a, -40, 5), 0),
            _ => throw new ArgumentOutOfRangeException(nameof(function), function, "Not a DetMath function."),
        };
    }

    private static double Uniform(Seed seed, double min, double max) => min + ((max - min) * seed.ToUnitDouble());

    // A random sign and mantissa with a binary exponent in [min, max]; -1075 and below give subnormals.
    private static double Exponent(Seed seed, int min, int max)
    {
        var bits = seed.Value;
        var exponent = min + (int)((bits >> 12) % (ulong)(max - min + 1));
        var field = Math.Max(0, exponent + 1023);
        var mantissa = bits & 0x000F_FFFF_FFFF_FFFF;
        var sign = bits & 0x8000_0000_0000_0000;
        return BitConverter.Int64BitsToDouble((long)(sign | ((ulong)field << 52) | mantissa));
    }
}
