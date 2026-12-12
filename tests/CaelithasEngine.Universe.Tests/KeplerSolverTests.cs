using CaelithasEngine.Universe.Rails;
using CsCheck;

namespace CaelithasEngine.Universe.Tests;

/// <summary>
/// Kepler's equation is solved to the last few bits for every bound eccentricity up to 0.999 and for hyperbolic
/// orbits, and the near-parabolic band, where no double can hold the answer, is refused, as is a hyperbolic mean anomaly
/// whose answer would overflow.
/// </summary>
public sealed class KeplerSolverTests
{
    // Mean anomalies near zero are where e = 0.999 is hardest (f' = 1 − e cos E is 0.001 there), so half the samples land
    // within a milliradian of periapsis; the rest cover a whole turn, as Rails pass them.
    private static readonly Gen<double> MeanAnomaly = Gen.OneOf(Gen.Double[0, 2 * Math.PI], Gen.Double[0, 1e-3], Gen.Double[(2 * Math.PI) - 1e-3, 2 * Math.PI]);

    // Bound rows take mean anomalies over a turn and near periapsis; open rows take |M| up to 100. The residual is
    // relative to max(1, |M|), which for a bound orbit is the absolute residual.
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.1)]
    [InlineData(0.5)]
    [InlineData(0.9)]
    [InlineData(0.99)]
    [InlineData(0.999)]
    [InlineData(1.001)]
    [InlineData(1.5)]
    [InlineData(5.0)]
    public void Residual_IsUnderOneE14(double eccentricity)
    {
        var bound = eccentricity < 1;
        var worst = 0.0;
        Gen.Select(bound ? MeanAnomaly : Gen.Double[-100, 100], Gen.Double[0, 1]).Sample((meanAnomaly, wobble) =>
        {
            var e = bound ? eccentricity * (1 - (wobble * 1e-3)) : eccentricity; // a little below each bound row too
            var anomaly = KeplerSolver.Solve(meanAnomaly, e);

            var residual = bound
                ? Math.Abs(anomaly - (e * Math.Sin(anomaly)) - meanAnomaly)
                : Math.Abs((e * Math.Sinh(anomaly)) - anomaly - meanAnomaly) / Math.Max(1, Math.Abs(meanAnomaly));
            worst = Math.Max(worst, residual);
            Assert.True(residual < 1e-14, $"M = {meanAnomaly:R}, e = {e:R}: anomaly {anomaly:R} leaves {residual:e2}.");
        }, iter: 20_000);

        TestContext.Current.TestOutputHelper?.WriteLine($"Worst residual at e = {eccentricity}: {worst:e2}");
    }

    [Theory]
    [InlineData(1.0, 0.9991)]
    [InlineData(1.0, 1.0)]
    [InlineData(1.0, 1.0009)]
    [InlineData(1.0, -0.1)]
    [InlineData(1.0, double.NaN)]
    [InlineData(double.NaN, 0.5)]
    [InlineData(double.MaxValue, 1.5)] // sinh H would overflow
    public void NearParabolicOrInvalidInput_IsRefused(double meanAnomaly, double eccentricity) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => KeplerSolver.Solve(meanAnomaly, eccentricity));
}
