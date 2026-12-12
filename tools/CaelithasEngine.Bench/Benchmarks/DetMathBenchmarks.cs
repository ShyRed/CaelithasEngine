using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Bench.Benchmarks;

/// <summary>
/// One call of an exact <see cref="DetMath"/> function, or of the platform's <see cref="Math"/> one for comparison, over
/// 1,024 inputs in its typical range. Names read <c>DetMath.Sin</c> and <c>Math.Sin</c>; <c>SinHuge</c> takes
/// arguments from 1e10 to 1e300 rad, where DetMath reduces with Payne–Hanek. The functions are called directly, through
/// a struct the JIT specialises, so no delegate cost hides the difference.
/// </summary>
internal sealed class MathCall<TFunction>(bool exact) : Benchmark
    where TFunction : struct, IMathFunction
{
    private const int Inputs = 1024;

    private double[] _x = [];
    private double[] _y = [];
    private double _sum;

    public override string Name => (exact ? "DetMath." : "Math.") + TFunction.Name;

    public override int OperationsPerInvoke => Inputs;

    public override void Setup(BenchContext context)
    {
        var random = context.Random();
        _x = new double[Inputs];
        _y = new double[Inputs];
        for (var i = 0; i < Inputs; i++)
        {
            (_x[i], _y[i]) = TFunction.Input(random);
        }
    }

    public override void Invoke()
    {
        var sum = 0.0;
        var x = _x;
        var y = _y;
        if (exact)
        {
            for (var i = 0; i < x.Length; i++)
            {
                sum += TFunction.Exact(x[i], y[i]);
            }
        }
        else
        {
            for (var i = 0; i < x.Length; i++)
            {
                sum += TFunction.Platform(x[i], y[i]);
            }
        }

        _sum = sum; // kept, so the JIT cannot drop the calls
    }
}

/// <summary>A maths function to time: its exact and platform forms and an input in its typical range.</summary>
internal interface IMathFunction
{
    static abstract string Name { get; }

    static abstract (double X, double Y) Input(Random random);

    static abstract double Exact(double x, double y);

    static abstract double Platform(double x, double y);
}

internal static class MathFunctions
{
    /// <summary>Both forms of every function, exact first.</summary>
    public static IEnumerable<Benchmark> All()
    {
        foreach (var exact in (bool[])[true, false])
        {
            yield return new MathCall<SinF>(exact);
            yield return new MathCall<SinHugeF>(exact);
            yield return new MathCall<CosF>(exact);
            yield return new MathCall<ExpF>(exact);
            yield return new MathCall<LogF>(exact);
            yield return new MathCall<PowF>(exact);
            yield return new MathCall<AsinF>(exact);
            yield return new MathCall<Atan2F>(exact);
            yield return new MathCall<SinhF>(exact);
            yield return new MathCall<CoshF>(exact);
        }
    }

    private static double Between(Random random, double min, double max) => min + ((max - min) * random.NextDouble());

    private readonly struct SinF : IMathFunction
    {
        public static string Name => "Sin";

        public static (double X, double Y) Input(Random random) => (Between(random, -4 * Math.PI, 4 * Math.PI), 0);

        public static double Exact(double x, double y) => DetMath.Sin(x);

        public static double Platform(double x, double y) => Math.Sin(x);
    }

    private readonly struct SinHugeF : IMathFunction
    {
        public static string Name => "SinHuge";

        public static (double X, double Y) Input(Random random) => (Math.Pow(10, Between(random, 10, 300)), 0);

        public static double Exact(double x, double y) => DetMath.Sin(x);

        public static double Platform(double x, double y) => Math.Sin(x);
    }

    private readonly struct CosF : IMathFunction
    {
        public static string Name => "Cos";

        public static (double X, double Y) Input(Random random) => (Between(random, -4 * Math.PI, 4 * Math.PI), 0);

        public static double Exact(double x, double y) => DetMath.Cos(x);

        public static double Platform(double x, double y) => Math.Cos(x);
    }

    private readonly struct ExpF : IMathFunction
    {
        public static string Name => "Exp";

        public static (double X, double Y) Input(Random random) => (Between(random, -20, 20), 0);

        public static double Exact(double x, double y) => DetMath.Exp(x);

        public static double Platform(double x, double y) => Math.Exp(x);
    }

    private readonly struct LogF : IMathFunction
    {
        public static string Name => "Log";

        public static (double X, double Y) Input(Random random) => (Between(random, 1e-6, 1e6), 0);

        public static double Exact(double x, double y) => DetMath.Log(x);

        public static double Platform(double x, double y) => Math.Log(x);
    }

    private readonly struct PowF : IMathFunction
    {
        public static string Name => "Pow";

        public static (double X, double Y) Input(Random random) => (Between(random, 0, 100), Between(random, -4, 4));

        public static double Exact(double x, double y) => DetMath.Pow(x, y);

        public static double Platform(double x, double y) => Math.Pow(x, y);
    }

    private readonly struct AsinF : IMathFunction
    {
        public static string Name => "Asin";

        public static (double X, double Y) Input(Random random) => (Between(random, -1, 1), 0);

        public static double Exact(double x, double y) => DetMath.Asin(x);

        public static double Platform(double x, double y) => Math.Asin(x);
    }

    private readonly struct Atan2F : IMathFunction
    {
        public static string Name => "Atan2";

        public static (double X, double Y) Input(Random random) => (Between(random, -10, 10), Between(random, -10, 10));

        public static double Exact(double x, double y) => DetMath.Atan2(x, y);

        public static double Platform(double x, double y) => Math.Atan2(x, y);
    }

    private readonly struct SinhF : IMathFunction
    {
        public static string Name => "Sinh";

        public static (double X, double Y) Input(Random random) => (Between(random, -5, 5), 0);

        public static double Exact(double x, double y) => DetMath.Sinh(x);

        public static double Platform(double x, double y) => Math.Sinh(x);
    }

    private readonly struct CoshF : IMathFunction
    {
        public static string Name => "Cosh";

        public static (double X, double Y) Input(Random random) => (Between(random, -5, 5), 0);

        public static double Exact(double x, double y) => DetMath.Cosh(x);

        public static double Platform(double x, double y) => Math.Cosh(x);
    }
}
