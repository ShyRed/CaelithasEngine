using CaelithasEngine.Core.Maths;

namespace CaelithasEngine.Core.Tests.Maths;

/// <summary>DetMath allocates nothing on any path, in Debug builds too, where tests run.</summary>
[Collection(SerialTests.Name)]
public sealed class DetMathAllocationTests
{
    private static readonly double[] Arguments = [0.5, 2.0, 5.0, 1e5, 1e9, 1e300];
    private double _sink;

    // Small, Cody-Waite and Payne-Hanek arguments, and Atan's breakpoints. Constant tables read through a property
    // returning ReadOnlySpan<int> allocated an array per call in Debug.
    [Fact]
    public void EveryFunction_OnEveryReductionPath_AllocatesNothing()
    {
        Allocations.AssertNone(() =>
        {
            foreach (var x in Arguments)
            {
                _sink += DetMath.Sin(x) + DetMath.Cos(x) + DetMath.Atan(x) + DetMath.Atan2(1, x) + DetMath.Asin(1 / x)
                    + DetMath.Exp(1 / x) + DetMath.Log(x) + DetMath.Pow(x, 0.5) + DetMath.Sinh(1 / x) + DetMath.Cosh(1 / x);
            }
        });
    }
}
